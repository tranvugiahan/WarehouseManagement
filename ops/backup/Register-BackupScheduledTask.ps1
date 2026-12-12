<#
.SYNOPSIS
    Registers or updates a Windows Scheduled Task for periodic WarehouseManagement database backups.

.DESCRIPTION
    Recommended for IIS and multi-instance Windows deployments where in-app background services
    may recycle or duplicate work. Uses ops/backup/Invoke-DatabaseBackup.ps1 so backup policy,
    RESTORE VERIFYONLY, SHA-256 sidecars, and retention cleanup stay consistent.

    Supports -WhatIf to preview the task configuration without creating or modifying any OS task.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Register-BackupScheduledTask.ps1 -BackupDirectory "D:\Backups\WarehouseDb" -ScheduleTime "02:00" -WhatIf

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Register-BackupScheduledTask.ps1 -BackupDirectory "D:\Backups\WarehouseDb" -ScheduleTime "02:00" -DbSetupDllPath "C:\Apps\WarehouseManagement\DbSetup\WarehouseManagement.DbSetup.dll"
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [string]$BackupDirectory,

    [Parameter(Mandatory = $false)]
    [string]$TaskName = "WarehouseManagement-DatabaseBackup",

    [Parameter(Mandatory = $false)]
    [ValidatePattern("^\d{2}:\d{2}$")]
    [string]$ScheduleTime = "02:00",

    [Parameter(Mandatory = $false)]
    [ValidateRange(0, 168)]
    [int]$RepetitionIntervalHours = 0,

    [Parameter(Mandatory = $false)]
    [string]$ConnectionName = "",

    [Parameter(Mandatory = $false)]
    [string]$DbSetupDllPath = "",

    [Parameter(Mandatory = $false)]
    [string]$RunAsUser = "NT AUTHORITY\SYSTEM",

    [switch]$Compression
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not [System.IO.Path]::IsPathRooted($BackupDirectory)) {
    throw "BackupDirectory must be an absolute path (for example D:\Backups\WarehouseDb)."
}

if ($BackupDirectory -match '[`"'';\r\n]' -or ($BackupDirectory -split '[\\/]') -contains '..') {
    throw "BackupDirectory contains disallowed characters or parent traversal (..)."
}

$repoRoot = (Resolve-Path -Path (Join-Path $PSScriptRoot "..\..")).Path
$normalizedBackup = [System.IO.Path]::GetFullPath($BackupDirectory).TrimEnd('\', '/')
$normalizedRepo = [System.IO.Path]::GetFullPath($repoRoot).TrimEnd('\', '/')
if ($normalizedBackup.Equals($normalizedRepo, [System.StringComparison]::OrdinalIgnoreCase) -or
    $normalizedBackup.StartsWith($normalizedRepo + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refused: BackupDirectory must be outside the Git repository / solution folder."
}

$parsedTime = [DateTime]::ParseExact($ScheduleTime, "HH:mm", [System.Globalization.CultureInfo]::InvariantCulture)
$invokeScriptPath = (Resolve-Path -Path (Join-Path $PSScriptRoot "Invoke-DatabaseBackup.ps1")).Path

$argumentParts = New-Object System.Collections.Generic.List[string]
$argumentParts.Add("-NoProfile")
$argumentParts.Add("-NonInteractive")
$argumentParts.Add("-ExecutionPolicy Bypass")
$argumentParts.Add("-File `"$invokeScriptPath`"")
$argumentParts.Add("-BackupDirectory `"$normalizedBackup`"")
if (-not [string]::IsNullOrWhiteSpace($ConnectionName)) {
    $argumentParts.Add("-ConnectionName `"$ConnectionName`"")
}
if (-not [string]::IsNullOrWhiteSpace($DbSetupDllPath)) {
    $argumentParts.Add("-DbSetupDllPath `"$DbSetupDllPath`"")
}
if ($Compression) {
    $argumentParts.Add("-Compression")
}

$taskArguments = ($argumentParts -join " ")
$powerShellExe = Join-Path $env:WINDIR "System32\WindowsPowerShell\v1.0\powershell.exe"

Write-Output "TaskName      : $TaskName"
Write-Output "ScheduleTime  : $ScheduleTime (local server time; recommended GMT+7)"
Write-Output "RunAsUser     : $RunAsUser"
Write-Output "Executable    : $powerShellExe"
Write-Output "Arguments     : $taskArguments"

if ($PSCmdlet.ShouldProcess($TaskName, "Register Windows Scheduled Task for WarehouseManagement database backups")) {
    $action = New-ScheduledTaskAction -Execute $powerShellExe -Argument $taskArguments -WorkingDirectory $repoRoot
    if ($RepetitionIntervalHours -gt 0) {
        $trigger = New-ScheduledTaskTrigger -Once -At $parsedTime.ToString("HH:mm") `
            -RepetitionInterval (New-TimeSpan -Hours $RepetitionIntervalHours) `
            -RepetitionDuration ([TimeSpan]::MaxValue)
    } else {
        $trigger = New-ScheduledTaskTrigger -Daily -At $parsedTime.ToString("HH:mm")
    }

    $settings = New-ScheduledTaskSettingsSet `
        -StartWhenAvailable `
        -MultipleInstances IgnoreNew `
        -ExecutionTimeLimit (New-TimeSpan -Hours 2)

    $principal = New-ScheduledTaskPrincipal -UserId $RunAsUser -LogonType ServiceAccount -RunLevel Highest

    Register-ScheduledTask `
        -TaskName $TaskName `
        -Action $action `
        -Trigger $trigger `
        -Settings $settings `
        -Principal $principal `
        -Description "Automated periodic SQL Server backup and RESTORE VERIFYONLY for WarehouseManagement." `
        -Force | Out-Null

    Write-Output "PASS: Registered scheduled task '$TaskName'."
}
