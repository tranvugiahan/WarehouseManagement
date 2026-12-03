param(
    [string]$DatabaseName,
    [string]$OutputPath = (Join-Path $PSScriptRoot '../warehouse_db_sqlserver.sql'),
    [string]$SmoDirectory = 'C:\Program Files\Microsoft SQL Server Management Studio 21\Release\Common7\IDE'
)

# Maintenance tool: export structure only. Never export users, passwords, logins or row data.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    throw 'Run this SMO maintenance tool with Windows PowerShell 5.1 (powershell.exe), not PowerShell 7 (pwsh.exe).'
}
$projectRoot = Split-Path $PSScriptRoot -Parent
$connectionString = $null
foreach ($configPath in @(
    (Join-Path $projectRoot 'WarehouseManagement/appsettings.json'),
    (Join-Path $projectRoot 'WarehouseManagement/appsettings.Development.json'),
    (Join-Path $env:APPDATA 'Microsoft/UserSecrets/WarehouseManagement-local-development/secrets.json')
)) {
    if (Test-Path -LiteralPath $configPath) {
        $config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
        if ($config.ConnectionStrings.WarehouseDb) { $connectionString = $config.ConnectionStrings.WarehouseDb }
        if ($config.'ConnectionStrings:WarehouseDb') { $connectionString = $config.'ConnectionStrings:WarehouseDb' }
    }
}
if ($env:ConnectionStrings__WarehouseDb) { $connectionString = $env:ConnectionStrings__WarehouseDb }
if (-not $connectionString) { throw 'Configure ConnectionStrings:WarehouseDb before exporting.' }
if (-not (Test-Path -LiteralPath (Join-Path $SmoDirectory 'Microsoft.SqlServer.Smo.dll'))) {
    throw 'SMO was not found. Install SSMS or pass -SmoDirectory pointing to its IDE directory.'
}

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
public static class WarehouseSmoResolver {
    private static string root;
    public static void Register(string directory) {
        root = directory;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }
    private static Assembly Resolve(object sender, ResolveEventArgs args) {
        string name = new AssemblyName(args.Name).Name + ".dll";
        foreach (string subdirectory in new[] { "", "PublicAssemblies", "PrivateAssemblies", "PrivateAssemblies/AzureSDK/Storage" }) {
            string path = Path.Combine(root, subdirectory, name);
            if (File.Exists(path)) return Assembly.LoadFrom(path);
        }
        return null;
    }
}
'@
[WarehouseSmoResolver]::Register($SmoDirectory)

$connection = $null
try {
    foreach ($name in @('Microsoft.SqlServer.Management.Sdk.Sfc.dll', 'Microsoft.SqlServer.ConnectionInfo.dll', 'Microsoft.SqlServer.Smo.dll')) {
        $null = [Reflection.Assembly]::LoadFrom((Join-Path $SmoDirectory $name))
    }
    $connection = [Microsoft.SqlServer.Management.Common.ServerConnection]::new()
    $connection.ConnectionString = $connectionString
    $connection.StatementTimeout = 60
    $server = [Microsoft.SqlServer.Management.Smo.Server]::new($connection)
    foreach ($objectType in @([Microsoft.SqlServer.Management.Smo.Table], [Microsoft.SqlServer.Management.Smo.View],
        [Microsoft.SqlServer.Management.Smo.StoredProcedure], [Microsoft.SqlServer.Management.Smo.UserDefinedFunction])) {
        $server.SetDefaultInitFields($objectType, [string[]]@('IsSystemObject'))
    }
    if (-not $DatabaseName) {
        $settings = [System.Data.SqlClient.SqlConnectionStringBuilder]::new($connectionString)
        $DatabaseName = $settings['Initial Catalog']
    }
    $database = [Microsoft.SqlServer.Management.Smo.Database]::new($server, $DatabaseName)
    Write-Output 'Reading database schema metadata...'
    $database.Refresh()

    $scripter = [Microsoft.SqlServer.Management.Smo.Scripter]::new($server)
    $options = $scripter.Options
    $options.ScriptSchema = $true
    $options.ScriptData = $false
    $options.DriAll = $true
    $options.Indexes = $true
    $options.Triggers = $true
    $options.WithDependencies = $true
    $options.SchemaQualify = $true
    $options.IncludeDatabaseContext = $false
    $options.IncludeHeaders = $false
    $options.Permissions = $false
    $options.ScriptOwner = $false
    $options.NoFileGroup = $true
    $options.TargetServerVersion = [Microsoft.SqlServer.Management.Smo.SqlServerVersion]::Version160

    $objects = @($database.Tables | Where-Object { -not $_.IsSystemObject }) +
        @($database.Views | Where-Object { -not $_.IsSystemObject }) +
        @($database.StoredProcedures | Where-Object { -not $_.IsSystemObject }) +
        @($database.UserDefinedFunctions | Where-Object { -not $_.IsSystemObject })
    $urns = [Microsoft.SqlServer.Management.Sdk.Sfc.Urn[]]@($objects | ForEach-Object { $_.Urn })
    Write-Output ('Scripting {0} schema objects...' -f $objects.Count)
    $batches = @($scripter.Script($urns) | Where-Object {
        if ($_ -match 'Cannot script Unresolved Entities') {
            if ($_ -notmatch "UnresolvedEntity\[@Name='(inserted|deleted)'\]") {
                throw 'An unresolved database dependency needs review before exporting.'
            }
            return $false # SQL Server trigger pseudo-tables are not standalone objects.
        }
        return $true
    })
    $quotedName = '[' + $DatabaseName.Replace(']', ']]') + ']'
    $literalName = $DatabaseName.Replace("'", "''")
    $collation = $database.Collation
    # Keep upgrade logic in the one SQL file; re-exporting must not lose migrations.
    $sourcePath = Join-Path $projectRoot 'warehouse_db_sqlserver.sql'
    $sourceSql = Get-Content -LiteralPath $sourcePath -Raw
    $upgradeMatch = [regex]::Match($sourceSql, '(?s)-- WMS_UPGRADE_BEGIN\r?\n(.*?)\r?\n-- WMS_UPGRADE_END')
    if (-not $upgradeMatch.Success) { throw 'The unified SQL file is missing its upgrade section.' }
    $upgradeSql = $upgradeMatch.Groups[1].Value
    $freshBatches = @($batches | Where-Object { $_.Trim() -notmatch '^SET (ANSI_NULLS|QUOTED_IDENTIFIER) ON;?$' })
    $freshSql = ($freshBatches | ForEach-Object {
        '        EXEC sys.sp_executesql N''' + $_.Replace("'", "''").Trim() + "';"
    }) -join [Environment]::NewLine
    $header = @"
-- WarehouseManagement: create OR upgrade, SQL Server 2022 or newer.
-- One file for all team members. Stop the app and back up existing data before running.
-- New/empty database: create the complete schema. Existing database: apply MVC upgrades.
-- No row data or server logins included. Existing business/session data is preserved.
-- sqlcmd -S . -E -b -i warehouse_db_sqlserver.sql
-- SSMS: enable Query > SQLCMD Mode before executing (required for fail-fast behavior).
:ON ERROR EXIT
USE [master];
GO
IF DB_ID(N'$literalName') IS NULL
    EXEC(N'CREATE DATABASE $quotedName COLLATE $collation');
GO
USE $quotedName;
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.users', N'U') IS NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM sys.objects WHERE is_ms_shipped = 0
                   AND type IN ('U','V','P','FN','IF','TF','TT','TR','D','C'))
            THROW 50202, 'Database is partially initialized. Review existing objects before continuing.', 1;
        -- Fresh-install batches run separately because CREATE VIEW/FUNCTION/TRIGGER
        -- must start their own batch. This branch is skipped on existing databases.
$freshSql
        PRINT 'Created the complete MVC schema.';
    END;

-- WMS_UPGRADE_BEGIN
$upgradeSql
-- WMS_UPGRADE_END

    COMMIT TRANSACTION;
    PRINT 'Database is ready for MVC. Business data and cookie sessions preserved.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
"@
    $content = $header + [Environment]::NewLine
    $content = [regex]::Replace($content, '(?m)(PRIMARY KEY CLUSTERED|UNIQUE NONCLUSTERED)[ \t]+(?=\r?$)', '$1')
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath), $content, [Text.UTF8Encoding]::new($true))
    Write-Output ('Exported schema for {0}: {1} objects; no data included.' -f $DatabaseName, $objects.Count)
} catch {
    # SMO exceptions can contain connection details. Do not print the original exception.
    $failureLine = $_.InvocationInfo.ScriptLineNumber
    $failure = $_.Exception
    $failureTypes = @($failure.GetType().Name)
    while ($failure.InnerException) { $failure = $failure.InnerException; $failureTypes += $failure.GetType().Name }
    if ($failure -is [IO.FileNotFoundException]) { $failureTypes += $failure.FileName }
    if ($failure -is [TypeLoadException]) { $failureTypes += $failure.TypeName }
    throw ('Schema export failed at line {0} ({1}). Connection details suppressed.' -f $failureLine, ($failureTypes -join ' / '))
} finally {
    if ($connection) { $connection.Disconnect() }
}
