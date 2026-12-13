using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WarehouseManagement.Services;

internal static class DatabaseBackupChecks
{
    public static async Task RunAsync()
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        // 1. Options validation: safe disabled defaults pass, enabled requires valid rooted path, invalid fields rejected.
        var validator = new DatabaseBackupOptionsValidator();
        Require(validator.Validate(null, new DatabaseBackupOptions()).Succeeded,
            "Default disabled DatabaseBackupOptions should validate cleanly.");

        var enabledMissingDir = new DatabaseBackupOptions { Enabled = true, BackupDirectory = "" };
        Require(validator.Validate(null, enabledMissingDir).Failed,
            "Enabled backup without BackupDirectory must fail validation.");

        var relativeDir = new DatabaseBackupOptions { Enabled = true, BackupDirectory = @"backups\local" };
        Require(validator.Validate(null, relativeDir).Failed,
            "Relative BackupDirectory must fail validation.");

        var traversalDir = new DatabaseBackupOptions { Enabled = true, BackupDirectory = @"D:\Backups\..\Secrets" };
        Require(validator.Validate(null, traversalDir).Failed,
            "BackupDirectory containing parent traversal (..) must fail validation.");

        var unsafeCharsDir = new DatabaseBackupOptions { Enabled = true, BackupDirectory = @"D:\Backups\db';DROP" };
        Require(validator.Validate(null, unsafeCharsDir).Failed,
            "BackupDirectory with SQL/quote characters must fail validation.");

        var badPrefix = new DatabaseBackupOptions { FileNamePrefix = "bad prefix!" };
        Require(validator.Validate(null, badPrefix).Failed,
            "Invalid FileNamePrefix must fail validation.");

        var badTime = new DatabaseBackupOptions { ScheduleTimeGmt7 = "25:99" };
        Require(validator.Validate(null, badTime).Failed,
            "Invalid ScheduleTimeGmt7 must fail validation.");

        var badBounds = new DatabaseBackupOptions
        {
            IntervalHours = 0,
            RetentionDays = 0,
            MaxBackupFiles = 0,
            CommandTimeoutSeconds = 5,
            ConnectionStringName = ""
        };
        Require(validator.Validate(null, badBounds).Failed,
            "Out-of-range numeric backup options must fail validation.");

        var validEnabled = new DatabaseBackupOptions
        {
            Enabled = true,
            BackupDirectory = @"D:\Backups\WarehouseDb",
            FileNamePrefix = "warehouse_db",
            ScheduleTimeGmt7 = "02:30",
            IntervalHours = 24,
            RetentionDays = 14,
            MaxBackupFiles = 30
        };
        Require(validator.Validate(null, validEnabled).Succeeded,
            "Valid enabled DatabaseBackupOptions should succeed.");

        // 2. Database name safety and parameterized T-SQL generation.
        foreach (var sysDb in new[] { "master", "model", "msdb", "tempdb", "MASTER", "" })
        {
            Require(DatabaseBackupPolicy.ValidateDatabaseNameForBackup(sysDb) is not null,
                $"System or blank database '{sysDb}' must be rejected for backup.");
        }

        var defaultBackupSql = DatabaseBackupPolicy.BuildBackupSql("warehouse_db", validEnabled);
        Require(defaultBackupSql.Contains("BACKUP DATABASE [warehouse_db]", StringComparison.Ordinal) &&
                defaultBackupSql.Contains("TO DISK = @BackupPath", StringComparison.Ordinal) &&
                defaultBackupSql.Contains("COPY_ONLY", StringComparison.Ordinal) &&
                defaultBackupSql.Contains("CHECKSUM", StringComparison.Ordinal) &&
                !defaultBackupSql.Contains("COMPRESSION", StringComparison.Ordinal) &&
                !defaultBackupSql.Contains(@"D:\Backups", StringComparison.Ordinal),
            "Default backup SQL should be parameterized, COPY_ONLY + CHECKSUM, and Express-safe (no COMPRESSION).");

        var compressedOptions = new DatabaseBackupOptions { UseCompression = true, UseCopyOnly = false, UseChecksum = false };
        var compressedSql = DatabaseBackupPolicy.BuildBackupSql("db]name", compressedOptions);
        Require(compressedSql.Contains("BACKUP DATABASE [db]]name]", StringComparison.Ordinal) &&
                compressedSql.Contains("COMPRESSION", StringComparison.Ordinal) &&
                !compressedSql.Contains("COPY_ONLY", StringComparison.Ordinal),
            "Backup SQL must escape ']' in database names and honor UseCompression/UseCopyOnly flags.");

        Require(DatabaseBackupPolicy.BuildVerifyOnlySql(new DatabaseBackupOptions { UseChecksum = true })
                .Equals("RESTORE VERIFYONLY FROM DISK = @BackupPath WITH CHECKSUM;", StringComparison.Ordinal),
            "VerifyOnly SQL with checksum mismatch.");
        Require(DatabaseBackupPolicy.BuildVerifyOnlySql(new DatabaseBackupOptions { UseChecksum = false })
                .Equals("RESTORE VERIFYONLY FROM DISK = @BackupPath;", StringComparison.Ordinal),
            "VerifyOnly SQL without checksum mismatch.");

        // 3. GMT+7 scheduling calculations.
        var beforeDailyUtc = new DateTimeOffset(2026, 12, 12, 18, 30, 0, TimeSpan.Zero); // 2026-12-13 01:30 GMT+7
        var nextDaily = DatabaseBackupPolicy.GetNextRunUtc(beforeDailyUtc, new DatabaseBackupOptions { ScheduleTimeGmt7 = "02:00", IntervalHours = 24 });
        Require(nextDaily.ToOffset(DatabaseBackupPolicy.Gmt7Offset) == new DateTimeOffset(2026, 12, 13, 2, 0, 0, DatabaseBackupPolicy.Gmt7Offset),
            "Daily schedule before anchor should run at today's 02:00 GMT+7.");

        var afterDailyUtc = new DateTimeOffset(2026, 12, 12, 19, 30, 0, TimeSpan.Zero); // 2026-12-13 02:30 GMT+7
        var nextDayDaily = DatabaseBackupPolicy.GetNextRunUtc(afterDailyUtc, new DatabaseBackupOptions { ScheduleTimeGmt7 = "02:00", IntervalHours = 24 });
        Require(nextDayDaily.ToOffset(DatabaseBackupPolicy.Gmt7Offset) == new DateTimeOffset(2026, 12, 14, 2, 0, 0, DatabaseBackupPolicy.Gmt7Offset),
            "Daily schedule after anchor should advance to tomorrow's 02:00 GMT+7.");

        var sixHourNext = DatabaseBackupPolicy.GetNextRunUtc(afterDailyUtc, new DatabaseBackupOptions { ScheduleTimeGmt7 = "02:00", IntervalHours = 6 });
        Require(sixHourNext.ToOffset(DatabaseBackupPolicy.Gmt7Offset) == new DateTimeOffset(2026, 12, 13, 8, 0, 0, DatabaseBackupPolicy.Gmt7Offset),
            "6-hour schedule anchored at 02:00 GMT+7 should select 08:00 GMT+7.");

        // 4. Retention pruning policy: only managed files, respects age & max count, always preserves newest 1.
        var nowUtc = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var files = new[]
        {
            new ManagedBackupFile(@"D:\Backups\warehouse_db_20261212_020000_gmt7.bak", "warehouse_db_20261212_020000_gmt7.bak", nowUtc.AddDays(-1), 100),
            new ManagedBackupFile(@"D:\Backups\warehouse_db_20261210_020000_gmt7.bak", "warehouse_db_20261210_020000_gmt7.bak", nowUtc.AddDays(-3), 100),
            new ManagedBackupFile(@"D:\Backups\warehouse_db_20261205_020000_gmt7.bak", "warehouse_db_20261205_020000_gmt7.bak", nowUtc.AddDays(-8), 100),
            new ManagedBackupFile(@"D:\Backups\warehouse_db_20261120_020000_gmt7.bak", "warehouse_db_20261120_020000_gmt7.bak", nowUtc.AddDays(-22), 100),
            new ManagedBackupFile(@"D:\Backups\unrelated_manual_backup.bak", "unrelated_manual_backup.bak", nowUtc.AddDays(-90), 100)
        };
        var expired = DatabaseBackupPolicy.SelectExpiredBackupFiles(files, nowUtc, retentionDays: 14, maxBackupFiles: 2, prefix: "warehouse_db");
        Require(expired.Select(f => f.FileName).SequenceEqual([
            "warehouse_db_20261205_020000_gmt7.bak",
            "warehouse_db_20261120_020000_gmt7.bak"]),
            "Retention policy should prune backups exceeding MaxBackupFiles or RetentionDays while ignoring unrelated files.");

        var soleOldFile = new[]
        {
            new ManagedBackupFile(@"D:\Backups\warehouse_db_20260101_020000_gmt7.bak", "warehouse_db_20260101_020000_gmt7.bak", nowUtc.AddDays(-300), 100)
        };
        Require(DatabaseBackupPolicy.SelectExpiredBackupFiles(soleOldFile, nowUtc, retentionDays: 7, maxBackupFiles: 1, prefix: "warehouse_db").Count == 0,
            "Retention policy must never delete the sole remaining managed backup file.");

        // 5. Non-production restore verification safety guards.
        foreach (var forbiddenTarget in new[] { "warehouse_db", "warehousedb", "master", "msdb", "tempdb", "model", "custom_prod_db" })
        {
            Require(!DatabaseRestoreVerificationPolicy.IsSafeVerificationDatabaseName(forbiddenTarget, "warehouse_db"),
                $"Restore verification policy must reject '{forbiddenTarget}'.");
        }

        var safeVerifyDb = DatabaseRestoreVerificationPolicy.GenerateVerificationDatabaseName(nowUtc, "ab12cd");
        Require(DatabaseRestoreVerificationPolicy.IsSafeVerificationDatabaseName(safeVerifyDb, "warehouse_db"),
            "Generated verification database name should pass safety check.");

        var restoreSql = DatabaseRestoreVerificationPolicy.BuildRestoreMoveSql(
            safeVerifyDb,
            [
                new BackupLogicalFile("warehouse_db", @"C:\SQL\warehouse_db.mdf", "D"),
                new BackupLogicalFile("warehouse_db_log", @"C:\SQL\warehouse_db_log.ldf", "L")
            ],
            useChecksum: true,
            sourceDatabaseName: "warehouse_db");
        Require(restoreSql.Contains($"RESTORE DATABASE [{safeVerifyDb}]", StringComparison.Ordinal) &&
                restoreSql.Contains("MOVE @Logical0 TO @Physical0, MOVE @Logical1 TO @Physical1, RECOVERY, CHECKSUM", StringComparison.Ordinal) &&
                !restoreSql.Contains("REPLACE", StringComparison.Ordinal),
            "Restore verification SQL must use parameterized MOVE, RECOVERY, CHECKSUM, and no REPLACE.");

        var rejectedDrop = false;
        try { DatabaseRestoreVerificationPolicy.BuildDropVerificationDatabaseSql("warehouse_db"); }
        catch (InvalidOperationException) { rejectedDrop = true; }
        Require(rejectedDrop, "BuildDropVerificationDatabaseSql must refuse to generate DROP SQL for production database names.");

        // 6. DatabaseBackupService behavior: success, concurrency guard, failure preserves old backups, no secret leaks.
        var simulatedCredential = "credential-" + Guid.NewGuid().ToString("N");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:WarehouseDb"] = $"Server=localhost;Database=warehouse_db;User Id=backup_user;Password={simulatedCredential};Encrypt=True"
            })
            .Build();
        var optionsMonitor = new TestOptionsMonitor<DatabaseBackupOptions>(validEnabled);
        var fakeExecutor = new FakeDatabaseBackupExecutor();
        fakeExecutor.SimulatedCredential = simulatedCredential;
        var service = new DatabaseBackupService(
            config,
            optionsMonitor,
            fakeExecutor,
            NullLogger<DatabaseBackupService>.Instance,
            () => nowUtc);

        var successResult = await service.RunBackupAsync();
        Require(successResult.Succeeded &&
                successResult.Verified &&
                successResult.Sha256 == "abc123" &&
                successResult.DeletedFiles.SequenceEqual(["old_backup.bak"]) &&
                fakeExecutor.BackupCalls == 1 &&
                fakeExecutor.VerifyCalls == 1 &&
                fakeExecutor.CleanupCalls == 1,
            "Successful backup must execute backup, verify, checksum, and retention cleanup.");

        // Verify failure skips retention cleanup and suppresses secrets.
        fakeExecutor.Reset();
        fakeExecutor.FailOnVerify = true;
        var failedVerify = await service.RunBackupAsync();
        Require(!failedVerify.Succeeded &&
                !failedVerify.Verified &&
                fakeExecutor.BackupCalls == 1 &&
                fakeExecutor.VerifyCalls == 1 &&
                fakeExecutor.CleanupCalls == 0 &&
                failedVerify.ErrorMessage is not null &&
                !failedVerify.ErrorMessage.Contains(simulatedCredential, StringComparison.Ordinal),
            "Failed verification must skip retention cleanup and suppress credentials from error messages.");

        // Concurrency guard prevents overlapping backup runs.
        fakeExecutor.Reset();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fakeExecutor.HoldBackupGate = gate;
        var firstRun = service.RunBackupAsync();
        await fakeExecutor.BackupStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondRun = await service.RunBackupAsync();
        Require(!secondRun.Succeeded && secondRun.SkippedDueToConcurrency,
            "Overlapping backup invocation must be skipped safely.");
        gate.SetResult();
        var firstResult = await firstRun;
        Require(firstResult.Succeeded, "First backup run should complete cleanly once unblocked.");

        // 7. Hosted service exits cleanly without executing when disabled.
        var disabledExecutor = new FakeDatabaseBackupExecutor();
        var disabledOptions = new TestOptionsMonitor<DatabaseBackupOptions>(new DatabaseBackupOptions { Enabled = false });
        var disabledService = new DatabaseBackupService(config, disabledOptions, disabledExecutor, NullLogger<DatabaseBackupService>.Instance);
        var hostedService = new DatabaseBackupHostedService(
            disabledOptions,
            disabledService,
            NullLogger<DatabaseBackupHostedService>.Instance);
        await hostedService.StartAsync(CancellationToken.None);
        await hostedService.StopAsync(CancellationToken.None);
        Require(disabledExecutor.BackupCalls == 0, "Disabled DatabaseBackupHostedService must never execute backups.");

        Console.WriteLine("PASS: Database backup options, T-SQL policy, GMT+7 schedule, retention, restore guards, and service checks (TASK-BL47-03)");
    }

    private sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeDatabaseBackupExecutor : IDatabaseBackupExecutor
    {
        public int BackupCalls { get; private set; }
        public int VerifyCalls { get; private set; }
        public int CleanupCalls { get; private set; }
        public bool FailOnVerify { get; set; }
        public string SimulatedCredential { get; set; } = string.Empty;
        public TaskCompletionSource? HoldBackupGate { get; set; }
        public TaskCompletionSource BackupStarted { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Reset()
        {
            BackupCalls = 0;
            VerifyCalls = 0;
            CleanupCalls = 0;
            FailOnVerify = false;
            HoldBackupGate = null;
            BackupStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task ExecuteBackupAsync(string connectionString, string databaseName, string backupFilePath, DatabaseBackupOptions options, CancellationToken cancellationToken)
        {
            BackupCalls++;
            BackupStarted.TrySetResult();
            if (HoldBackupGate is not null)
                await HoldBackupGate.Task.WaitAsync(cancellationToken);
        }

        public Task VerifyBackupFileAsync(string connectionString, string backupFilePath, DatabaseBackupOptions options, CancellationToken cancellationToken)
        {
            VerifyCalls++;
            if (FailOnVerify)
                throw new InvalidOperationException($"Simulated verification failure with {SimulatedCredential} in raw detail");
            return Task.CompletedTask;
        }

        public Task<(long? SizeBytes, string? Sha256)> TryComputeChecksumAndWriteSidecarAsync(string backupFilePath, CancellationToken cancellationToken)
            => Task.FromResult<(long?, string?)>((2048L, "abc123"));

        public Task<IReadOnlyList<string>> TryCleanupOldBackupsAsync(string backupDirectory, string fileNamePrefix, DateTimeOffset nowUtc, int retentionDays, int maxBackupFiles, CancellationToken cancellationToken)
        {
            CleanupCalls++;
            return Task.FromResult<IReadOnlyList<string>>(["old_backup.bak"]);
        }
    }
}
