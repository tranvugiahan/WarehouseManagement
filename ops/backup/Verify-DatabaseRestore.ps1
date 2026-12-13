<#
.SYNOPSIS
    Verifies a SQL Server backup (.bak) by restoring it into an isolated non-production temporary database.

.DESCRIPTION
    Runs tools/WarehouseManagement.DbSetup -- verify-restore against a non-production SQL Server
    instance. The verifier restores ONLY into a freshly generated temporary database named
    warehouse_restore_verify_<timestamp>_<hex>, executes RESTORE VERIFYONLY, RESTORE DATABASE ...
    WITH MOVE, DBCC CHECKDB WITH NO_INFOMSGS, and EF Core read-only schema verification (all
    mapped tables/views), then drops the temporary verification database unless -KeepDatabase is set.

    Never run this script against a production SQL Server instance unless your DBA has explicitly
    approved isolated restore verification capacity on that host.

.EXAMPLE
    $env:ConnectionStrings__WarehouseDb = "Server=(localdb)\MSSQLLocalDB;Database=warehouse_restore_host;Integrated Security=True;Encrypt=False"
    powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Verify-DatabaseRestore.ps1 -BackupDirectory "D:\Backups\WarehouseDb"

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Verify-DatabaseRestore.ps1 -BackupFile "D:\Backups\WarehouseDb\warehouse_db_20261212_020000_gmt7.bak" -DataDirectory "D:\TempRestoreData"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$BackupFile = "",

    [Parameter(Mandatory = $false)]
    [string]$BackupDirectory = "",

    [Parameter(Mandatory = $false)]
    [string]$DataDirectory = "",

    [Parameter(Mandatory = $false)]
    [string]$ConnectionName = "",

    [Parameter(Mandatory = $false)]
    [string]$DbSetupDllPath = "",

    [Parameter(Mandatory = $false)]
    [string]$RepoRoot = "",

    [switch]$NoChecksum,
    [switch]$KeepDatabase,
    [switch]$SkipSchemaCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$resolvedRepoRoot = if (-not [string]::IsNullOrWhiteSpace($RepoRoot)) {
    (Resolve-Path -Path $RepoRoot).Path
} else {
    (Resolve-Path -Path (Join-Path $PSScriptRoot "..\..")).Path
}

$targetBackupFile = $BackupFile
if ([string]::IsNullOrWhiteSpace($targetBackupFile)) {
    if ([string]::IsNullOrWhiteSpace($BackupDirectory)) {
        Write-Error "Provide either -BackupFile or -BackupDirectory."
        exit 1
    }
    if (-not (Test-Path -Path $BackupDirectory)) {
        Write-Error "BackupDirectory '$BackupDirectory' was not found on this host."
        exit 1
    }
    $latest = Get-ChildItem -Path $BackupDirectory -Filter "*.bak" -File |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if ($null -eq $latest) {
        Write-Error "No .bak files found in '$BackupDirectory'."
        exit 1
    }
    $targetBackupFile = $latest.FullName
}

if (-not [System.IO.Path]::IsPathRooted($targetBackupFile)) {
    $targetBackupFile = [System.IO.Path]::GetFullPath($targetBackupFile)
}

$sidecarPath = "$targetBackupFile.sha256"
if ((Test-Path -Path $targetBackupFile) -and (Test-Path -Path $sidecarPath)) {
    $expectedLine = (Get-Content -Path $sidecarPath -TotalCount 1).Trim()
    $expectedHash = ($expectedLine -split '\s+')[0].ToLowerInvariant()
    $actualHash = (Get-FileHash -Path $targetBackupFile -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expectedHash -ne $actualHash) {
        Write-Error "SHA-256 checksum mismatch for '$targetBackupFile'. Expected '$expectedHash', got '$actualHash'."
        exit 1
    }
    Write-Output "PASS: Local SHA-256 sidecar verified ($actualHash)."
}

$cliArgs = New-Object System.Collections.Generic.List[string]
if (-not [string]::IsNullOrWhiteSpace($DbSetupDllPath)) {
    if (-not (Test-Path -Path $DbSetupDllPath)) {
        Write-Error "Published DbSetup assembly not found at '$DbSetupDllPath'."
        exit 1
    }
    $cliArgs.Add($DbSetupDllPath)
    $cliArgs.Add("verify-restore")
} else {
    $projectPath = Join-Path $resolvedRepoRoot "tools\WarehouseManagement.DbSetup\WarehouseManagement.DbSetup.csproj"
    if (-not (Test-Path -Path $projectPath)) {
        Write-Error "DbSetup project not found at '$projectPath'."
        exit 1
    }
    $cliArgs.Add("run")
    $cliArgs.Add("--project")
    $cliArgs.Add($projectPath)
    $cliArgs.Add("--")
    $cliArgs.Add("verify-restore")
}

$cliArgs.Add($targetBackupFile)

if (-not [string]::IsNullOrWhiteSpace($DataDirectory)) {
    $cliArgs.Add("--data-dir")
    $cliArgs.Add($DataDirectory)
}
if (-not [string]::IsNullOrWhiteSpace($ConnectionName)) {
    $cliArgs.Add("--connection-name")
    $cliArgs.Add($ConnectionName)
}
if ($NoChecksum) { $cliArgs.Add("--no-checksum") }
if ($KeepDatabase) { $cliArgs.Add("--keep-db") }
if ($SkipSchemaCheck) { $cliArgs.Add("--skip-schema-check") }

Push-Location $resolvedRepoRoot
try {
    & dotnet @cliArgs
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
