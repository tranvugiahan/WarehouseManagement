# Database Backup & Restore Verification (TASK-BL47-03)

This runbook documents the periodic SQL Server backup architecture, configuration, destination rules, and non-production restore verification procedure for **WarehouseManagement** (ASP.NET Core 8 MVC + SQL Server 2022 on Windows).

---

## 1. Architecture Overview

WarehouseManagement supports two complementary execution modes backed by the same `DatabaseBackupService`, `DatabaseBackupPolicy`, and `SqlDatabaseBackupExecutor` implementation:

| Mode | Entry Point | Recommended For | Notes |
| --- | --- | --- | --- |
| **Windows Task Scheduler (Recommended for Production / IIS)** | `ops/backup/Invoke-DatabaseBackup.ps1` → `tools/WarehouseManagement.DbSetup` (`backup`) | IIS hosting, multi-instance web farms, SQL Server Express (no SQL Agent) | Runs independently of IIS AppPool idle recycling and avoids duplicate runs across web nodes. Keep `DatabaseBackup:Enabled=false` in the web app when using Task Scheduler. |
| **In-App Periodic Hosted Service** | `DatabaseBackupHostedService` (registered in `WarehouseManagement/Program.cs`) | Single-instance always-on Kestrel / Windows Service deployments | Disabled by default (`DatabaseBackup:Enabled=false`). Opt-in via configuration when a single web instance manages its own schedule. |

### Safety & Integrity Defaults

- **Opt-in by default**: `DatabaseBackup:Enabled` is `false` in `appsettings.json` so local development, CI, and unconfigured deployments never trigger unexpected backups.
- **`COPY_ONLY` enabled by default**: `BACKUP DATABASE ... WITH INIT, NAME = @BackupName, COPY_ONLY, CHECKSUM` avoids breaking external differential or transaction-log backup chains if a DBA also manages SQL Server maintenance plans.
- **SQL Server Express compatible**: `UseCompression` defaults to `false` (SQL Server Express does not support `WITH COMPRESSION`). Set `DatabaseBackup:UseCompression=true` on SQL Server Standard/Enterprise/Developer.
- **Parameterized SQL & identifier quoting**: File paths are always passed as SQL parameters (`@BackupPath`), never string-concatenated; database identifiers are bracket-quoted and system databases (`master`, `model`, `msdb`, `tempdb`) are rejected.
- **Immediate backup verification**: Runs `RESTORE VERIFYONLY FROM DISK = @BackupPath WITH CHECKSUM` immediately after `BACKUP DATABASE`.
- **SHA-256 sidecar**: Writes `<backup-file>.bak.sha256` alongside the `.bak` file when the destination is accessible from the backup runner host.
- **Safe retention cleanup**: Deletes only managed files matching `<FileNamePrefix>_YYYYMMDD_HHmmss_gmt7.bak` (and their matching `.sha256` sidecar) after a **successful and verified** backup, and **always preserves at least 1 newest backup** even if older than `RetentionDays`. Retention never runs if backup or verification fails.
- **No secrets in Git or logs**: Connection strings and credentials are never logged or stored in source control.

---

## 2. Backup Destination Requirements

1. **Must be outside the Git repository and `wwwroot`**:
   - Never store `.bak` files inside the solution directory, source tree, or web-served folders (`WarehouseManagement/wwwroot`).
   - `WarehouseManagement.DbSetup -- backup` and `Register-BackupScheduledTask.ps1` explicitly refuse paths inside the repository root.
   - `.gitignore` ignores `*.bak`, `*.mdf`, and `*.ldf` as an additional safety net.
2. **Absolute path accessible to SQL Server**:
   - Local dedicated disk/volume (single-host deployment), e.g., `D:\Backups\WarehouseDb`.
   - Or UNC network share (shared/off-host storage), e.g., `\\fileserver\sql-backups\warehouse_db`.
3. **Permissions (NTFS & Share)**:
   - The **SQL Server service account** (for example `NT SERVICE\MSSQLSERVER` or domain service account) requires **Modify / Write** permissions on `BackupDirectory` so `BACKUP DATABASE` can create `.bak` files.
   - The **backup runner account** (Task Scheduler service account or IIS AppPool / Kestrel identity) requires **Read / Write / Delete** on `BackupDirectory` to write `.sha256` sidecars, write logs, and prune expired backups.
4. **Off-site / 3-2-1 Copy**:
   - Local disk backups protect against accidental deletion or corruption, not full host disk failure. Copy `BackupDirectory` periodically to off-host storage (NAS, Windows Backup, Robocopy to another server, or object storage).

---

## 3. Configuration Required from Deployer

### 3.1 Configuration Keys (`DatabaseBackup` section)

Defaults are defined in `WarehouseManagement/appsettings.json`:

```json
"DatabaseBackup": {
  "Enabled": false,
  "BackupDirectory": "",
  "FileNamePrefix": "warehouse_db",
  "ScheduleTimeGmt7": "02:00",
  "IntervalHours": 24,
  "RetentionDays": 14,
  "MaxBackupFiles": 30,
  "UseCopyOnly": true,
  "VerifyBackup": true,
  "UseChecksum": true,
  "UseCompression": false,
  "CommandTimeoutSeconds": 600,
  "ConnectionStringName": "WarehouseDb",
  "CleanupOldBackups": true
}
```

| Key | Default | Description |
| --- | --- | --- |
| `Enabled` | `false` | Enables in-app `DatabaseBackupHostedService`. Keep `false` when scheduling via Windows Task Scheduler. |
| `BackupDirectory` | `""` | **Required when enabled or running CLI backup.** Absolute local or UNC directory outside the repository. |
| `FileNamePrefix` | `"warehouse_db"` | Prefix for generated files (`{prefix}_{yyyyMMdd_HHmmss}_gmt7.bak`). Allowed: `[A-Za-z0-9_-]{1,50}`. |
| `ScheduleTimeGmt7` | `"02:00"` | Daily anchor time in GMT+7 (`HH:mm`, 24-hour format). |
| `IntervalHours` | `24` | Cadence in hours (`1..168`). `24` = once daily at `ScheduleTimeGmt7`. |
| `RetentionDays` | `14` | Maximum age in days before pruning managed backups (`1..3650`). Always keeps at least 1 newest backup. |
| `MaxBackupFiles` | `30` | Maximum number of managed `.bak` files to retain (`1..1000`). Always keeps at least 1 newest backup. |
| `UseCopyOnly` | `true` | Uses `WITH COPY_ONLY` to avoid disrupting external differential/log chains. |
| `VerifyBackup` | `true` | Runs `RESTORE VERIFYONLY` immediately after backup creation. |
| `UseChecksum` | `true` | Adds `CHECKSUM` to `BACKUP DATABASE` and `RESTORE VERIFYONLY`. |
| `UseCompression` | `false` | Adds `COMPRESSION` (set `true` only on SQL Server Standard/Enterprise/Developer, not Express). |
| `CommandTimeoutSeconds` | `600` | SQL timeout in seconds (`30..7200`). |
| `ConnectionStringName` | `"WarehouseDb"` | Key under `ConnectionStrings` used for backup. Point to `WarehouseDbBackup` for a dedicated least-privilege login. |
| `CleanupOldBackups` | `true` | Prunes expired managed backups after successful verified backup. |

### 3.2 Environment Variables / User Secrets (Recommended)

Never put credentials or machine-specific paths in `appsettings.json` committed to Git. Configure via environment variables or User Secrets:

```powershell
# Example: environment variables on a Windows deployment host
$env:ConnectionStrings__WarehouseDbBackup = "Server=SQLHOST;Database=warehouse_db;Integrated Security=True;Encrypt=True;TrustServerCertificate=False"
$env:DatabaseBackup__BackupDirectory = "D:\Backups\WarehouseDb"
$env:DatabaseBackup__ConnectionStringName = "WarehouseDbBackup"
$env:DatabaseBackup__RetentionDays = "14"
$env:DatabaseBackup__MaxBackupFiles = "30"
```

To enable the in-app hosted scheduler (single-instance Kestrel / Windows Service only):

```powershell
$env:DatabaseBackup__Enabled = "true"
$env:DatabaseBackup__ScheduleTimeGmt7 = "02:00"
```

### 3.3 Least-Privilege SQL Server Login (Recommended)

Grant the backup service account only the permission required to back up the target database (no `db_owner` or `sysadmin` needed for backups):

```sql
USE [warehouse_db];
CREATE USER [DOMAIN\svc_wms_backup] FOR LOGIN [DOMAIN\svc_wms_backup];
ALTER ROLE [db_backupoperator] ADD MEMBER [DOMAIN\svc_wms_backup];
```

> Note: Running **non-production restore verification** (`verify-restore`) on a **separate test/staging SQL Server instance** requires `dbcreator` (or `sysadmin`) on that non-production instance to create and drop the isolated `warehouse_restore_verify_*` database.

---

## 4. Setting Up Scheduled Backups on Windows (Task Scheduler)

1. Publish `tools/WarehouseManagement.DbSetup` to a deployment folder (for example `C:\Apps\WarehouseManagement\DbSetup`) or run from the deployment workspace:
   ```powershell
   dotnet publish tools/WarehouseManagement.DbSetup/WarehouseManagement.DbSetup.csproj -c Release -o C:\Apps\WarehouseManagement\DbSetup
   ```
2. Preview the Scheduled Task configuration safely with `-WhatIf` (no OS changes made):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Register-BackupScheduledTask.ps1 `
     -BackupDirectory "D:\Backups\WarehouseDb" `
     -ScheduleTime "02:00" `
     -DbSetupDllPath "C:\Apps\WarehouseManagement\DbSetup\WarehouseManagement.DbSetup.dll" `
     -WhatIf
   ```
3. Register the task (run from an elevated PowerShell prompt on the target host):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Register-BackupScheduledTask.ps1 `
     -BackupDirectory "D:\Backups\WarehouseDb" `
     -ScheduleTime "02:00" `
     -DbSetupDllPath "C:\Apps\WarehouseManagement\DbSetup\WarehouseManagement.DbSetup.dll" `
     -RunAsUser "NT AUTHORITY\SYSTEM"
   ```
4. Manual on-demand backup test (staging/non-production first):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Invoke-DatabaseBackup.ps1 `
     -BackupDirectory "D:\Backups\WarehouseDb"
   ```
5. Check logs under `<BackupDirectory>\logs\backup_YYYYMMDD.log` and confirm `.bak` + `.bak.sha256` files exist.

---

## 5. Non-Production Restore Verification Procedure

**Never execute restore verification against a production database (`warehouse_db`).** Always point restore verification to a dedicated non-production SQL Server instance (staging server, test VM, or SQL Server LocalDB).

### 5.1 Automated Non-Production Restore Verification (Recommended)

`ops/backup/Verify-DatabaseRestore.ps1` (and `WarehouseManagement.DbSetup -- verify-restore`) automates full restore verification safely:

1. Verifies the local `.sha256` sidecar file (if present).
2. Runs `RESTORE VERIFYONLY FROM DISK = @BackupPath WITH CHECKSUM`.
3. Runs `RESTORE FILELISTONLY` to inspect logical data/log file names.
4. Restores the `.bak` file into a freshly generated isolated database named `warehouse_restore_verify_YYYYMMDD_HHmmss_<hex>` using `WITH MOVE` to unique `.mdf`/`.ldf` file paths (refuses to overwrite any existing database and refuses `warehouse_db` / system DBs).
5. Runs `DBCC CHECKDB ([warehouse_restore_verify_...]) WITH NO_INFOMSGS`.
6. Runs EF Core's read-only schema check against all 24 mapped tables and views (`WarehouseDbContext`).
7. Drops the temporary `warehouse_restore_verify_*` database cleanly (unless `-KeepDatabase` is passed for manual data inspection).

Example using a non-production SQL Server / LocalDB instance:

```powershell
# Point ONLY to a non-production SQL Server instance
$env:ConnectionStrings__WarehouseDb = "Server=(localdb)\MSSQLLocalDB;Database=warehouse_restore_host;Integrated Security=True;Encrypt=False"

# Verify the latest .bak file in a backup directory
powershell -NoProfile -ExecutionPolicy Bypass -File ops/backup/Verify-DatabaseRestore.ps1 `
  -BackupDirectory "D:\Backups\WarehouseDb"

# Or verify a specific .bak file directly
dotnet run --project tools/WarehouseManagement.DbSetup -- verify-restore "D:\Backups\WarehouseDb\warehouse_db_20261212_020000_gmt7.bak"
```

### 5.2 Manual SSMS / T-SQL Restore Verification Fallback

If verifying manually on a non-production SQL Server instance:

```sql
-- 1. Verify backup media & checksum
RESTORE VERIFYONLY FROM DISK = N'D:\Backups\WarehouseDb\warehouse_db_20261212_020000_gmt7.bak' WITH CHECKSUM;

-- 2. Inspect logical file names
RESTORE FILELISTONLY FROM DISK = N'D:\Backups\WarehouseDb\warehouse_db_20261212_020000_gmt7.bak';

-- 3. Restore to an isolated non-production database name using WITH MOVE
RESTORE DATABASE [warehouse_restore_verify_manual]
FROM DISK = N'D:\Backups\WarehouseDb\warehouse_db_20261212_020000_gmt7.bak'
WITH
    MOVE N'warehouse_db' TO N'D:\TempRestore\warehouse_restore_verify_manual.mdf',
    MOVE N'warehouse_db_log' TO N'D:\TempRestore\warehouse_restore_verify_manual_log.ldf',
    RECOVERY,
    CHECKSUM;

-- 4. Run integrity check
DBCC CHECKDB ([warehouse_restore_verify_manual]) WITH NO_INFOMSGS;

-- 5. Spot-check row counts and drop temporary database when done
SELECT COUNT(*) AS UsersCount FROM [warehouse_restore_verify_manual].dbo.users;
SELECT COUNT(*) AS ProductsCount FROM [warehouse_restore_verify_manual].dbo.products;
DROP DATABASE [warehouse_restore_verify_manual];
```

### 5.3 Recommended Verification Cadence

- **Every backup run**: Automatic `RESTORE VERIFYONLY WITH CHECKSUM` + SHA-256 sidecar generation.
- **Monthly / before major upgrades**: Full non-production restore drill using `Verify-DatabaseRestore.ps1` (`RESTORE DATABASE` + `DBCC CHECKDB` + EF schema check) recorded in operational logs.

---

## 6. Production Disaster Recovery Outline (Manual Operator Action Only)

This repository intentionally does **not** automate destructive restores onto `warehouse_db`. When recovering production after an incident:

1. Stop the WarehouseManagement web application (IIS site / Kestrel service) to halt writes.
2. Verify the chosen `.bak` file on a non-production instance first (`Verify-DatabaseRestore.ps1`) if time permits.
3. Take a tail-log / emergency snapshot of the damaged database if possible.
4. Restore using SSMS or `sqlcmd` after explicit DBA/operator approval.
5. Run `dotnet run --project tools/WarehouseManagement.DbSetup -- verify` to verify all 24 mapped tables/views before restarting the web app.

---

## 7. Known Limitations

- **IIS AppPool Idle Timeout / Multi-Instance Web Farms**: If using the in-app `DatabaseBackupHostedService` under IIS, AppPool recycling or idle shutdown can delay or skip scheduled windows, and multiple web servers would trigger duplicate backups. Use Windows Task Scheduler (`ops/backup/Register-BackupScheduledTask.ps1`) with `DatabaseBackup:Enabled=false` in those topologies.
- **Remote SQL Server Local Path**: When SQL Server runs on a separate host and `BackupDirectory` is a path local to the SQL Server machine (not a shared UNC path), `BACKUP DATABASE` and `RESTORE VERIFYONLY` still succeed over TDS, while local `.sha256` sidecar creation and local retention pruning are skipped with a warning (run `Invoke-DatabaseBackup.ps1` on the SQL Server host or use a shared UNC path).
- **SQL Server Express**: Express Edition does not support backup compression (`UseCompression` must remain `false`) and has a 10 GB database size limit.
- **Off-site Replication & Alerting**: This setup handles local/UNC backup generation, verification, checksums, logging, and retention. External off-site sync (NAS/cloud) and failure alerting (Windows Event Log / Task Scheduler email / monitoring agent scraping non-zero exit codes or log files) remain deployer infrastructure responsibilities.
- **Point-in-Time Recovery (PITR)**: Default `COPY_ONLY` full backups provide recovery points at the configured backup interval (e.g., daily or every N hours), not per-second transaction-log point-in-time recovery.
