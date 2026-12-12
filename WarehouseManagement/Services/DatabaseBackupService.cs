using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace WarehouseManagement.Services;

public sealed record DatabaseBackupResult(
    bool Succeeded,
    string? BackupFilePath,
    bool Verified,
    string? Sha256,
    long? FileSizeBytes,
    IReadOnlyList<string> DeletedFiles,
    TimeSpan Duration,
    string? ErrorMessage,
    bool SkippedDueToConcurrency = false);

public sealed record DatabaseRestoreVerificationResult(
    bool Succeeded,
    string BackupFilePath,
    string? VerificationDatabaseName,
    bool VerifyOnlyPassed,
    bool RestorePassed,
    bool CheckDbPassed,
    int CheckedSchemaObjects,
    bool CleanedUp,
    TimeSpan Duration,
    string? ErrorMessage);

public interface IDatabaseBackupExecutor
{
    Task ExecuteBackupAsync(
        string connectionString,
        string databaseName,
        string backupFilePath,
        DatabaseBackupOptions options,
        CancellationToken cancellationToken);

    Task VerifyBackupFileAsync(
        string connectionString,
        string backupFilePath,
        DatabaseBackupOptions options,
        CancellationToken cancellationToken);

    Task<(long? SizeBytes, string? Sha256)> TryComputeChecksumAndWriteSidecarAsync(
        string backupFilePath,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> TryCleanupOldBackupsAsync(
        string backupDirectory,
        string fileNamePrefix,
        DateTimeOffset nowUtc,
        int retentionDays,
        int maxBackupFiles,
        CancellationToken cancellationToken);
}

public sealed class SqlDatabaseBackupExecutor(ILogger<SqlDatabaseBackupExecutor> logger) : IDatabaseBackupExecutor
{
    public async Task ExecuteBackupAsync(
        string connectionString,
        string databaseName,
        string backupFilePath,
        DatabaseBackupOptions options,
        CancellationToken cancellationToken)
    {
        TryEnsureLocalDirectory(Path.GetDirectoryName(backupFilePath));

        var masterConnectionString = BuildMasterConnectionString(connectionString);
        var backupSql = DatabaseBackupPolicy.BuildBackupSql(databaseName, options);
        var backupName = $"{databaseName} automated backup ({Path.GetFileName(backupFilePath)})";

        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(backupSql, connection)
        {
            CommandTimeout = options.CommandTimeoutSeconds
        };
        command.Parameters.AddWithValue("@BackupPath", backupFilePath);
        command.Parameters.AddWithValue("@BackupName", backupName);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task VerifyBackupFileAsync(
        string connectionString,
        string backupFilePath,
        DatabaseBackupOptions options,
        CancellationToken cancellationToken)
    {
        var masterConnectionString = BuildMasterConnectionString(connectionString);
        var verifySql = DatabaseBackupPolicy.BuildVerifyOnlySql(options);

        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(verifySql, connection)
        {
            CommandTimeout = options.CommandTimeoutSeconds
        };
        command.Parameters.AddWithValue("@BackupPath", backupFilePath);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<(long? SizeBytes, string? Sha256)> TryComputeChecksumAndWriteSidecarAsync(
        string backupFilePath,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(backupFilePath))
            {
                logger.LogWarning(
                    "Backup file '{FileName}' is not directly accessible from this host (likely written on a remote SQL Server host); skipping local SHA-256 sidecar.",
                    Path.GetFileName(backupFilePath));
                return (null, null);
            }

            var info = new FileInfo(backupFilePath);
            string hashHex;
            await using (var stream = new FileStream(
                backupFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true))
            {
                var hash = await SHA256.HashDataAsync(stream, cancellationToken);
                hashHex = Convert.ToHexString(hash).ToLowerInvariant();
            }

            var sidecarPath = backupFilePath + ".sha256";
            await File.WriteAllTextAsync(sidecarPath, $"{hashHex}  {Path.GetFileName(backupFilePath)}{Environment.NewLine}", cancellationToken);
            return (info.Length, hashHex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                ex,
                "Could not compute local SHA-256 checksum for '{FileName}'. Backup itself completed on SQL Server.",
                Path.GetFileName(backupFilePath));
            return (null, null);
        }
    }

    public Task<IReadOnlyList<string>> TryCleanupOldBackupsAsync(
        string backupDirectory,
        string fileNamePrefix,
        DateTimeOffset nowUtc,
        int retentionDays,
        int maxBackupFiles,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(backupDirectory))
        {
            logger.LogWarning(
                "Backup directory '{BackupDirectory}' is not locally accessible from this host; skipping local retention cleanup.",
                backupDirectory);
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var entries = new DirectoryInfo(backupDirectory)
            .EnumerateFiles("*.bak", SearchOption.TopDirectoryOnly)
            .Select(file => new ManagedBackupFile(
                file.FullName,
                file.Name,
                new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero),
                file.Length))
            .ToList();

        var expired = DatabaseBackupPolicy.SelectExpiredBackupFiles(
            entries,
            nowUtc,
            retentionDays,
            maxBackupFiles,
            fileNamePrefix);

        var deleted = new List<string>();
        foreach (var file in expired)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Delete(file.FullPath);
                deleted.Add(file.FileName);

                var sidecar = file.FullPath + ".sha256";
                if (File.Exists(sidecar))
                    File.Delete(sidecar);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Failed to delete expired backup file '{FileName}'.", file.FileName);
            }
        }

        return Task.FromResult<IReadOnlyList<string>>(deleted);
    }

    private void TryEnsureLocalDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return;

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                ex,
                "Could not pre-create backup directory '{BackupDirectory}' from this host; delegating path access to SQL Server.",
                directory);
        }
    }

    internal static string BuildMasterConnectionString(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master"
        };
        return builder.ConnectionString;
    }

    internal static string BuildTargetDatabaseConnectionString(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }
}

public sealed class DatabaseBackupService
{
    private readonly IConfiguration _configuration;
    private readonly IOptionsMonitor<DatabaseBackupOptions> _optionsMonitor;
    private readonly IDatabaseBackupExecutor _executor;
    private readonly ILogger<DatabaseBackupService> _logger;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly SemaphoreSlim _runLock = new(1, 1);

    [ActivatorUtilitiesConstructor]
    public DatabaseBackupService(
        IConfiguration configuration,
        IOptionsMonitor<DatabaseBackupOptions> optionsMonitor,
        IDatabaseBackupExecutor executor,
        ILogger<DatabaseBackupService> logger)
        : this(configuration, optionsMonitor, executor, logger, null)
    {
    }

    public DatabaseBackupService(
        IConfiguration configuration,
        IOptionsMonitor<DatabaseBackupOptions> optionsMonitor,
        IDatabaseBackupExecutor executor,
        ILogger<DatabaseBackupService> logger,
        Func<DateTimeOffset>? utcNowProvider)
    {
        _configuration = configuration;
        _optionsMonitor = optionsMonitor;
        _executor = executor;
        _logger = logger;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<DatabaseBackupResult> RunBackupAsync(
        DatabaseBackupOptions? overrideOptions = null,
        string? connectionStringOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (!await _runLock.WaitAsync(0, cancellationToken))
        {
            _logger.LogWarning("Skipping database backup run because another backup is already in progress.");
            return new DatabaseBackupResult(
                Succeeded: false,
                BackupFilePath: null,
                Verified: false,
                Sha256: null,
                FileSizeBytes: null,
                DeletedFiles: [],
                Duration: TimeSpan.Zero,
                ErrorMessage: "Another database backup is already in progress.",
                SkippedDueToConcurrency: true);
        }

        var stopwatch = Stopwatch.StartNew();
        string? backupFilePath = null;
        var verified = false;

        try
        {
            var options = overrideOptions ?? _optionsMonitor.CurrentValue;
            var effectiveOptions = new DatabaseBackupOptions
            {
                Enabled = true,
                BackupDirectory = options.BackupDirectory,
                FileNamePrefix = options.FileNamePrefix,
                ScheduleTimeGmt7 = options.ScheduleTimeGmt7,
                IntervalHours = options.IntervalHours,
                RetentionDays = options.RetentionDays,
                MaxBackupFiles = options.MaxBackupFiles,
                UseCopyOnly = options.UseCopyOnly,
                VerifyBackup = options.VerifyBackup,
                UseChecksum = options.UseChecksum,
                UseCompression = options.UseCompression,
                CommandTimeoutSeconds = options.CommandTimeoutSeconds,
                ConnectionStringName = options.ConnectionStringName,
                CleanupOldBackups = options.CleanupOldBackups
            };

            var validationErrors = DatabaseBackupPolicy.ValidateOptions(effectiveOptions);
            if (validationErrors.Count > 0)
            {
                var error = string.Join(" ", validationErrors);
                _logger.LogError("Database backup aborted due to invalid configuration: {Error}", error);
                return new DatabaseBackupResult(false, null, false, null, null, [], stopwatch.Elapsed, error);
            }

            var connectionString = connectionStringOverride
                ?? _configuration.GetConnectionString(effectiveOptions.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                var error = $"ConnectionStrings:{effectiveOptions.ConnectionStringName} is not configured.";
                _logger.LogError("Database backup aborted: {Error}", error);
                return new DatabaseBackupResult(false, null, false, null, null, [], stopwatch.Elapsed, error);
            }

            string databaseName;
            try
            {
                var parsed = new SqlConnectionStringBuilder(connectionString);
                databaseName = parsed.InitialCatalog;
            }
            catch (ArgumentException)
            {
                const string error = "Configured SQL Server connection string is malformed.";
                _logger.LogError("Database backup aborted: {Error}", error);
                return new DatabaseBackupResult(false, null, false, null, null, [], stopwatch.Elapsed, error);
            }

            var dbError = DatabaseBackupPolicy.ValidateDatabaseNameForBackup(databaseName);
            if (dbError is not null)
            {
                _logger.LogError("Database backup aborted: {Error}", dbError);
                return new DatabaseBackupResult(false, null, false, null, null, [], stopwatch.Elapsed, dbError);
            }

            var nowUtc = _utcNowProvider();
            backupFilePath = DatabaseBackupPolicy.BuildBackupFilePath(
                effectiveOptions.BackupDirectory,
                effectiveOptions.FileNamePrefix,
                nowUtc);

            _logger.LogInformation(
                "Starting SQL Server database backup for '{DatabaseName}' to '{FileName}' (copyOnly={CopyOnly}, checksum={Checksum}, compression={Compression}, verify={Verify}).",
                databaseName,
                Path.GetFileName(backupFilePath),
                effectiveOptions.UseCopyOnly,
                effectiveOptions.UseChecksum,
                effectiveOptions.UseCompression,
                effectiveOptions.VerifyBackup);

            await _executor.ExecuteBackupAsync(connectionString, databaseName, backupFilePath, effectiveOptions, cancellationToken);

            if (effectiveOptions.VerifyBackup)
            {
                await _executor.VerifyBackupFileAsync(connectionString, backupFilePath, effectiveOptions, cancellationToken);
                verified = true;
            }

            var (sizeBytes, sha256) = await _executor.TryComputeChecksumAndWriteSidecarAsync(backupFilePath, cancellationToken);

            IReadOnlyList<string> deletedFiles = [];
            if (effectiveOptions.CleanupOldBackups)
            {
                deletedFiles = await _executor.TryCleanupOldBackupsAsync(
                    effectiveOptions.BackupDirectory.Trim(),
                    effectiveOptions.FileNamePrefix.Trim(),
                    nowUtc,
                    effectiveOptions.RetentionDays,
                    effectiveOptions.MaxBackupFiles,
                    cancellationToken);
            }

            _logger.LogInformation(
                "Completed database backup '{FileName}' in {DurationMs} ms (verified={Verified}, sizeBytes={SizeBytes}, pruned={PrunedCount}).",
                Path.GetFileName(backupFilePath),
                (long)stopwatch.Elapsed.TotalMilliseconds,
                verified,
                sizeBytes,
                deletedFiles.Count);

            return new DatabaseBackupResult(
                Succeeded: true,
                BackupFilePath: backupFilePath,
                Verified: verified,
                Sha256: sha256,
                FileSizeBytes: sizeBytes,
                DeletedFiles: deletedFiles,
                Duration: stopwatch.Elapsed,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqlException ex)
        {
            var sanitized = $"SQL Server backup failed (SQL error {ex.Number}, state {ex.State}). Check SQL Server permissions, disk space, and backup destination.";
            _logger.LogError(
                "Database backup failed for '{FileName}' (SQL error {ErrorNumber}, state {State}, class {Class}). Connection details suppressed.",
                backupFilePath is null ? "(unassigned)" : Path.GetFileName(backupFilePath),
                ex.Number,
                ex.State,
                ex.Class);
            return new DatabaseBackupResult(false, backupFilePath, verified, null, null, [], stopwatch.Elapsed, sanitized);
        }
        catch (Exception ex)
        {
            var sanitized = $"Database backup failed ({ex.GetType().Name}). Check configuration and destination permissions.";
            _logger.LogError(
                "Database backup failed for '{FileName}' ({ExceptionType}). Connection details suppressed.",
                backupFilePath is null ? "(unassigned)" : Path.GetFileName(backupFilePath),
                ex.GetType().Name);
            return new DatabaseBackupResult(false, backupFilePath, verified, null, null, [], stopwatch.Elapsed, sanitized);
        }
        finally
        {
            _runLock.Release();
        }
    }
}

public sealed class SqlDatabaseRestoreVerifier
{
    public async Task<DatabaseRestoreVerificationResult> VerifyRestoreAsync(
        string connectionString,
        string backupFilePath,
        bool useChecksum = true,
        int commandTimeoutSeconds = 600,
        string? dataDirectoryOverride = null,
        bool keepDatabase = false,
        Func<string, CancellationToken, Task<int>>? verifySchemaAsync = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var verifyOnlyPassed = false;
        var restorePassed = false;
        var checkDbPassed = false;
        var checkedSchemaObjects = 0;
        var cleanedUp = false;
        string? verificationDbName = null;
        string? sourceDbName = null;

        try
        {
            if (string.IsNullOrWhiteSpace(backupFilePath))
                return new DatabaseRestoreVerificationResult(false, string.Empty, null, false, false, false, 0, false, stopwatch.Elapsed, "Backup file path is required.");

            var normalizedBackupPath = Path.GetFullPath(backupFilePath.Trim());
            if (normalizedBackupPath.IndexOfAny(['\'', '"', ';', '\r', '\n', '\0']) >= 0)
                return new DatabaseRestoreVerificationResult(false, normalizedBackupPath, null, false, false, false, 0, false, stopwatch.Elapsed, "Backup file path contains unsafe characters.");

            var parsedConnection = new SqlConnectionStringBuilder(connectionString);
            sourceDbName = parsedConnection.InitialCatalog;
            var masterConnectionString = SqlDatabaseBackupExecutor.BuildMasterConnectionString(connectionString);

            verificationDbName = DatabaseRestoreVerificationPolicy.GenerateVerificationDatabaseName(DateTimeOffset.UtcNow);
            if (!DatabaseRestoreVerificationPolicy.IsSafeVerificationDatabaseName(verificationDbName, sourceDbName))
                throw new InvalidOperationException("Generated verification database name failed safety validation.");

            await using var connection = new SqlConnection(masterConnectionString);
            await connection.OpenAsync(cancellationToken);

            // Safety guard: never overwrite an existing database.
            await using (var existsCmd = new SqlCommand("SELECT DB_ID(@TargetDb);", connection))
            {
                existsCmd.Parameters.AddWithValue("@TargetDb", verificationDbName);
                var existingId = await existsCmd.ExecuteScalarAsync(cancellationToken);
                if (existingId is not null && existingId != DBNull.Value)
                    throw new InvalidOperationException($"Temporary verification database '{verificationDbName}' already exists.");
            }

            // Step 1: RESTORE VERIFYONLY
            var verifySql = DatabaseBackupPolicy.BuildVerifyOnlySql(new DatabaseBackupOptions { UseChecksum = useChecksum });
            await using (var verifyCmd = new SqlCommand(verifySql, connection) { CommandTimeout = commandTimeoutSeconds })
            {
                verifyCmd.Parameters.AddWithValue("@BackupPath", normalizedBackupPath);
                await verifyCmd.ExecuteNonQueryAsync(cancellationToken);
            }
            verifyOnlyPassed = true;

            // Step 2: RESTORE FILELISTONLY
            var logicalFiles = new List<BackupLogicalFile>();
            await using (var fileListCmd = new SqlCommand(DatabaseRestoreVerificationPolicy.BuildFileListOnlySql(), connection) { CommandTimeout = commandTimeoutSeconds })
            {
                fileListCmd.Parameters.AddWithValue("@BackupPath", normalizedBackupPath);
                await using var reader = await fileListCmd.ExecuteReaderAsync(cancellationToken);
                var logicalOrdinal = reader.GetOrdinal("LogicalName");
                var physicalOrdinal = reader.GetOrdinal("PhysicalName");
                var typeOrdinal = reader.GetOrdinal("Type");
                while (await reader.ReadAsync(cancellationToken))
                {
                    logicalFiles.Add(new BackupLogicalFile(
                        reader.GetString(logicalOrdinal),
                        reader.GetString(physicalOrdinal),
                        reader.GetString(typeOrdinal)));
                }
            }

            if (logicalFiles.Count == 0)
                throw new InvalidOperationException("RESTORE FILELISTONLY returned no database files.");

            // Step 3: Resolve safe isolated data/log paths for temporary restore files.
            var (dataDir, logDir) = await ResolveDefaultPathsAsync(connection, dataDirectoryOverride, cancellationToken);

            // Step 4: RESTORE DATABASE [warehouse_restore_verify_*] WITH MOVE ...
            var restoreSql = DatabaseRestoreVerificationPolicy.BuildRestoreMoveSql(
                verificationDbName,
                logicalFiles,
                useChecksum,
                sourceDbName);

            await using (var restoreCmd = new SqlCommand(restoreSql, connection) { CommandTimeout = commandTimeoutSeconds })
            {
                restoreCmd.Parameters.AddWithValue("@BackupPath", normalizedBackupPath);
                for (var i = 0; i < logicalFiles.Count; i++)
                {
                    var file = logicalFiles[i];
                    var isLog = string.Equals(file.Type, "L", StringComparison.OrdinalIgnoreCase);
                    var targetDir = isLog ? logDir : dataDir;
                    var extension = isLog ? ".ldf" : (i == 0 ? ".mdf" : ".ndf");
                    var targetPhysical = Path.Combine(targetDir, $"{verificationDbName}_{i}{extension}");
                    restoreCmd.Parameters.AddWithValue($"@Logical{i}", file.LogicalName);
                    restoreCmd.Parameters.AddWithValue($"@Physical{i}", targetPhysical);
                }

                await restoreCmd.ExecuteNonQueryAsync(cancellationToken);
            }
            restorePassed = true;

            // Step 5: DBCC CHECKDB
            var checkDbSql = DatabaseRestoreVerificationPolicy.BuildCheckDbSql(verificationDbName, sourceDbName);
            await using (var checkCmd = new SqlCommand(checkDbSql, connection) { CommandTimeout = commandTimeoutSeconds })
            {
                await checkCmd.ExecuteNonQueryAsync(cancellationToken);
            }
            checkDbPassed = true;

            // Step 6: Optional read-only EF/schema verification against the restored temporary database.
            if (verifySchemaAsync is not null)
            {
                var targetConnectionString = SqlDatabaseBackupExecutor.BuildTargetDatabaseConnectionString(
                    connectionString,
                    verificationDbName);
                checkedSchemaObjects = await verifySchemaAsync(targetConnectionString, cancellationToken);
                SqlConnection.ClearAllPools();
            }

            return new DatabaseRestoreVerificationResult(
                Succeeded: true,
                BackupFilePath: normalizedBackupPath,
                VerificationDatabaseName: verificationDbName,
                VerifyOnlyPassed: verifyOnlyPassed,
                RestorePassed: restorePassed,
                CheckDbPassed: checkDbPassed,
                CheckedSchemaObjects: checkedSchemaObjects,
                CleanedUp: false,
                Duration: stopwatch.Elapsed,
                ErrorMessage: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SqlException ex)
        {
            return new DatabaseRestoreVerificationResult(
                Succeeded: false,
                BackupFilePath: backupFilePath,
                VerificationDatabaseName: verificationDbName,
                VerifyOnlyPassed: verifyOnlyPassed,
                RestorePassed: restorePassed,
                CheckDbPassed: checkDbPassed,
                CheckedSchemaObjects: checkedSchemaObjects,
                CleanedUp: cleanedUp,
                Duration: stopwatch.Elapsed,
                ErrorMessage: $"Restore verification failed (SQL error {ex.Number}, state {ex.State}): {ex.Message.Split(Environment.NewLine)[0]}");
        }
        catch (Exception ex)
        {
            return new DatabaseRestoreVerificationResult(
                Succeeded: false,
                BackupFilePath: backupFilePath,
                VerificationDatabaseName: verificationDbName,
                VerifyOnlyPassed: verifyOnlyPassed,
                RestorePassed: restorePassed,
                CheckDbPassed: checkDbPassed,
                CheckedSchemaObjects: checkedSchemaObjects,
                CleanedUp: cleanedUp,
                Duration: stopwatch.Elapsed,
                ErrorMessage: $"Restore verification failed ({ex.GetType().Name}): {ex.Message}");
        }
        finally
        {
            if (!keepDatabase &&
                restorePassed &&
                !string.IsNullOrWhiteSpace(verificationDbName) &&
                DatabaseRestoreVerificationPolicy.IsSafeVerificationDatabaseName(verificationDbName, sourceDbName))
            {
                cleanedUp = await TryDropVerificationDatabaseAsync(connectionString, verificationDbName, sourceDbName, commandTimeoutSeconds);
            }
        }
    }

    public async Task<DatabaseRestoreVerificationResult> VerifyRestoreAndReportCleanupAsync(
        string connectionString,
        string backupFilePath,
        bool useChecksum = true,
        int commandTimeoutSeconds = 600,
        string? dataDirectoryOverride = null,
        bool keepDatabase = false,
        Func<string, CancellationToken, Task<int>>? verifySchemaAsync = null,
        CancellationToken cancellationToken = default)
    {
        var result = await VerifyRestoreAsync(
            connectionString,
            backupFilePath,
            useChecksum,
            commandTimeoutSeconds,
            dataDirectoryOverride,
            keepDatabase,
            verifySchemaAsync,
            cancellationToken);

        if (keepDatabase || !result.RestorePassed || string.IsNullOrWhiteSpace(result.VerificationDatabaseName))
            return result;

        // Confirm whether temporary verification DB was dropped by checking master.
        try
        {
            var masterConnectionString = SqlDatabaseBackupExecutor.BuildMasterConnectionString(connectionString);
            await using var connection = new SqlConnection(masterConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var cmd = new SqlCommand("SELECT DB_ID(@TargetDb);", connection);
            cmd.Parameters.AddWithValue("@TargetDb", result.VerificationDatabaseName);
            var remaining = await cmd.ExecuteScalarAsync(cancellationToken);
            return result with { CleanedUp = remaining is null || remaining == DBNull.Value };
        }
        catch
        {
            return result;
        }
    }

    private static async Task<(string DataDir, string LogDir)> ResolveDefaultPathsAsync(
        SqlConnection masterConnection,
        string? dataDirectoryOverride,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(dataDirectoryOverride))
        {
            var normalized = Path.GetFullPath(dataDirectoryOverride.Trim());
            Directory.CreateDirectory(normalized);
            return (normalized, normalized);
        }

        string? dataDir = null;
        string? logDir = null;
        await using (var propCmd = new SqlCommand(
            "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000)), CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(4000));",
            masterConnection))
        await using (var reader = await propCmd.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                dataDir = reader.IsDBNull(0) ? null : reader.GetString(0);
                logDir = reader.IsDBNull(1) ? null : reader.GetString(1);
            }
        }

        if (string.IsNullOrWhiteSpace(dataDir) || string.IsNullOrWhiteSpace(logDir))
        {
            await using var fallbackCmd = new SqlCommand(
                "SELECT physical_name FROM sys.master_files WHERE database_id = 1 AND file_id = 1;",
                masterConnection);
            var masterPhysical = await fallbackCmd.ExecuteScalarAsync(cancellationToken) as string;
            var fallbackDir = string.IsNullOrWhiteSpace(masterPhysical) ? null : Path.GetDirectoryName(masterPhysical);
            dataDir ??= fallbackDir;
            logDir ??= fallbackDir;
        }

        if (string.IsNullOrWhiteSpace(dataDir) || string.IsNullOrWhiteSpace(logDir))
            throw new InvalidOperationException("Unable to determine SQL Server default data/log directory. Specify --data-dir explicitly.");

        return (dataDir.TrimEnd('\\', '/'), logDir.TrimEnd('\\', '/'));
    }

    private static async Task<bool> TryDropVerificationDatabaseAsync(
        string connectionString,
        string verificationDbName,
        string? sourceDbName,
        int commandTimeoutSeconds)
    {
        try
        {
            SqlConnection.ClearAllPools();
            var masterConnectionString = SqlDatabaseBackupExecutor.BuildMasterConnectionString(connectionString);
            var dropSql = DatabaseRestoreVerificationPolicy.BuildDropVerificationDatabaseSql(verificationDbName, sourceDbName);
            await using var connection = new SqlConnection(masterConnectionString);
            await connection.OpenAsync();
            await using var cmd = new SqlCommand(dropSql, connection) { CommandTimeout = commandTimeoutSeconds };
            cmd.Parameters.AddWithValue("@TargetDb", verificationDbName);
            await cmd.ExecuteNonQueryAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
