<#
.SYNOPSIS
    Executes a single safe SQL Server database backup for WarehouseManagement.

.DESCRIPTION
    Invokes tools/WarehouseManagement.DbSetup (or a published WarehouseManagement.DbSetup.dll)
    with the 'backup' subcommand so scheduled Windows Task Scheduler runs and manual operator
    backups share the exact same parameterized T-SQL, COPY_ONLY, CHECKSUM, RESTORE VERIFYONLY,
    SHA-256 sidecar, and retention logic as the ASP.NET Core backend.

    Connection credentials must be provided via Windows Authentication, User Secrets, or
    environment variables (for example ConnectionStrings__WarehouseDb or
    ConnectionStrings__WarehouseDbBackup). Do not pass passwords on the command line.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Invoke-DatabaseBackup.ps1 -BackupDirectory "D:\Backups\WarehouseDb"

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Invoke-DatabaseBackup.ps1 -BackupDirectory "\\fileserver\sql-backups\warehouse_db" -ConnectionName "WarehouseDbBackup"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$BackupDirectory = $env:DatabaseBackup__BackupDirectory,

    [Parameter(Mandatory = $false)]
    [string]$ConnectionName = "",

    [Parameter(Mandatory = $false)]
    [string]$LogDirectory = "",

    [Parameter(Mandatory = $false)]
    [string]$DbSetupDllPath = "",

    [Parameter(Mandatory = $false)]
    [string]$RepoRoot = "",

    [switch]$NoVerify,
    [switch]$NoCleanup,
    [switch]$Compression
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Get-Gmt7Timestamp {
    $utcNow = [DateTimeOffset]::UtcNow
    return $utcNow.ToOffset([TimeSpan]::FromHours(7)).ToString("yyyy-MM-dd HH:mm:ss 'GMT+7'")
}

function Write-LogLine {
    param(
        [string]$Message,
        [string]$LogFilePath
    )
    $line = "[$(Get-Gmt7Timestamp)] $Message"
    Write-Output $line
    if (-not [string]::IsNullOrWhiteSpace($LogFilePath)) {
        Add-Content -Path $LogFilePath -Value $line -Encoding UTF8
    }
}

$resolvedRepoRoot = if (-not [string]::IsNullOrWhiteSpace($RepoRoot)) {
    (Resolve-Path -Path $RepoRoot).Path
} else {
    (Resolve-Path -Path (Join-Path $PSScriptRoot "..\..")).Path
}

if ([string]::IsNullOrWhiteSpace($BackupDirectory)) {
    Write-Error "BackupDirectory is required. Pass -BackupDirectory or set DatabaseBackup__BackupDirectory."
    exit 1
}

if (-not [System.IO.Path]::IsPathRooted($BackupDirectory)) {
    Write-Error "BackupDirectory must be an absolute path outside the repository."
    exit 1
}

$logFile = ""
try {
    $effectiveLogDir = if (-not [string]::IsNullOrWhiteSpace($LogDirectory)) {
        $LogDirectory
    } else {
        Join-Path $BackupDirectory "logs"
    }
    if (-not (Test-Path -Path $effectiveLogDir)) {
        New-Item -ItemType Directory -Path $effectiveLogDir -Force | Out-Null
    }
    $dateStamp = [DateTimeOffset]::UtcNow.ToOffset([TimeSpan]::FromHours(7)).ToString("yyyyMMdd")
    $logFile = Join-Path $effectiveLogDir "backup_$dateStamp.log"
} catch {
    $fallbackLogDir = Join-Path $env:TEMP "WarehouseManagement-BackupLogs"
    New-Item -ItemType Directory -Path $fallbackLogDir -Force | Out-Null
    $dateStamp = [DateTimeOffset]::UtcNow.ToOffset([TimeSpan]::FromHours(7)).ToString("yyyyMMdd")
    $logFile = Join-Path $fallbackLogDir "backup_$dateStamp.log"
}

$cliArgs = New-Object System.Collections.Generic.List[string]
if (-not [string]::IsNullOrWhiteSpace($DbSetupDllPath)) {
    if (-not (Test-Path -Path $DbSetupDllPath)) {
        Write-LogLine -Message "FAIL: Published DbSetup assembly not found at '$DbSetupDllPath'." -LogFilePath $logFile
        exit 1
    }
    $cliArgs.Add($DbSetupDllPath)
    $cliArgs.Add("backup")
} else {
    $projectPath = Join-Path $resolvedRepoRoot "tools\WarehouseManagement.DbSetup\WarehouseManagement.DbSetup.csproj"
    if (-not (Test-Path -Path $projectPath)) {
        Write-LogLine -Message "FAIL: DbSetup project not found at '$projectPath'." -LogFilePath $logFile
        exit 1
    }
    $cliArgs.Add("run")
    $cliArgs.Add("--project")
    $cliArgs.Add($projectPath)
    $cliArgs.Add("--")
    $cliArgs.Add("backup")
}

$cliArgs.Add("--output-dir")
$cliArgs.Add($BackupDirectory)

if (-not [string]::IsNullOrWhiteSpace($ConnectionName)) {
    $cliArgs.Add("--connection-name")
    $cliArgs.Add($ConnectionName)
}
if ($NoVerify) { $cliArgs.Add("--no-verify") }
if ($NoCleanup) { $cliArgs.Add("--no-cleanup") }
if ($Compression) { $cliArgs.Add("--compression") }

Write-LogLine -Message "Starting scheduled backup to '$BackupDirectory'." -LogFilePath $logFile

Push-Location $resolvedRepoRoot
try {
    $output = & dotnet @cliArgs 2>&1
    $exitCode = $LASTEXITCODE
    foreach ($entry in $output) {
        Write-LogLine -Message ($entry.ToString()) -LogFilePath $logFile
    }
    if ($exitCode -ne 0) {
        Write-LogLine -Message "Backup process exited with code $exitCode." -LogFilePath $logFile
        exit $exitCode
    }
    Write-LogLine -Message "Backup process completed successfully." -LogFilePath $logFile
    exit 0
} finally {
    Pop-Location
}
