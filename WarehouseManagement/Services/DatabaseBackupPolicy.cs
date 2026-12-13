using System.Globalization;
using System.Text.RegularExpressions;

namespace WarehouseManagement.Services;

public sealed record ManagedBackupFile(
    string FullPath,
    string FileName,
    DateTimeOffset LastWriteTimeUtc,
    long SizeBytes);

public sealed record BackupLogicalFile(
    string LogicalName,
    string PhysicalName,
    string Type);

public static class DatabaseBackupPolicy
{
    public static readonly TimeSpan Gmt7Offset = TimeSpan.FromHours(7);

    private static readonly Regex PrefixPattern = new("^[A-Za-z0-9_-]{1,50}$", RegexOptions.Compiled);
    private static readonly HashSet<string> SystemDatabases = new(StringComparer.OrdinalIgnoreCase)
    {
        "master",
        "model",
        "msdb",
        "tempdb"
    };

    private static readonly char[] ForbiddenPathChars = ['\'', '"', ';', '\r', '\n', '\0'];

    public static IReadOnlyList<string> ValidateOptions(DatabaseBackupOptions options)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.FileNamePrefix) || !PrefixPattern.IsMatch(options.FileNamePrefix.Trim()))
            errors.Add("DatabaseBackup:FileNamePrefix must be 1-50 ASCII letters, digits, underscores, or hyphens.");

        if (!TryParseScheduleTime(options.ScheduleTimeGmt7, out _))
            errors.Add("DatabaseBackup:ScheduleTimeGmt7 must use 24-hour HH:mm format (for example 02:00).");

        if (options.IntervalHours < 1 || options.IntervalHours > 168)
            errors.Add("DatabaseBackup:IntervalHours must be between 1 and 168.");

        if (options.RetentionDays < 1 || options.RetentionDays > 3650)
            errors.Add("DatabaseBackup:RetentionDays must be between 1 and 3650.");

        if (options.MaxBackupFiles < 1 || options.MaxBackupFiles > 1000)
            errors.Add("DatabaseBackup:MaxBackupFiles must be between 1 and 1000.");

        if (options.CommandTimeoutSeconds < 30 || options.CommandTimeoutSeconds > 7200)
            errors.Add("DatabaseBackup:CommandTimeoutSeconds must be between 30 and 7200.");

        if (string.IsNullOrWhiteSpace(options.ConnectionStringName))
            errors.Add("DatabaseBackup:ConnectionStringName must not be empty.");

        var directoryError = ValidateBackupDirectory(options.BackupDirectory, required: options.Enabled);
        if (directoryError is not null)
            errors.Add(directoryError);

        return errors;
    }

    public static string? ValidateBackupDirectory(string? directory, bool required)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return required
                ? "DatabaseBackup:BackupDirectory must be configured with an absolute path when backups are enabled."
                : null;

        var trimmed = directory.Trim();
        if (trimmed.IndexOfAny(ForbiddenPathChars) >= 0)
            return "DatabaseBackup:BackupDirectory contains unsafe characters.";

        if (!Path.IsPathRooted(trimmed))
            return "DatabaseBackup:BackupDirectory must be an absolute path (for example D:\\Backups\\WarehouseDb or \\\\fileserver\\backups\\warehouse_db).";

        var segments = trimmed.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment == ".."))
            return "DatabaseBackup:BackupDirectory must not contain relative parent traversal (..).";

        return null;
    }

    public static bool IsSubPathOf(string candidatePath, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(baseDirectory))
            return false;

        var normalizedCandidate = Path.GetFullPath(candidatePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedBase = Path.GetFullPath(baseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.Equals(normalizedCandidate, normalizedBase, StringComparison.OrdinalIgnoreCase))
            return true;

        return normalizedCandidate.StartsWith(
            normalizedBase + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    public static string? ValidateDatabaseNameForBackup(string? databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
            return "Database name is missing from the configured SQL Server connection string.";

        var trimmed = databaseName.Trim();
        if (trimmed.Length > 128)
            return "Database name exceeds SQL Server's 128-character identifier limit.";

        if (trimmed.Any(char.IsControl))
            return "Database name contains invalid control characters.";

        if (SystemDatabases.Contains(trimmed))
            return $"Refusing to back up system database '{trimmed}'.";

        return null;
    }

    public static bool TryParseScheduleTime(string? value, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return TimeOnly.TryParseExact(
            value.Trim(),
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out time);
    }

    public static string QuoteSqlIdentifier(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("SQL identifier cannot be empty.", nameof(identifier));

        return "[" + identifier.Replace("]", "]]") + "]";
    }

    public static string BuildBackupFileName(string prefix, DateTimeOffset utcNow)
    {
        var normalizedPrefix = (prefix ?? string.Empty).Trim();
        if (!PrefixPattern.IsMatch(normalizedPrefix))
            throw new ArgumentException("Backup file prefix is invalid.", nameof(prefix));

        var gmt7 = utcNow.ToOffset(Gmt7Offset);
        return $"{normalizedPrefix}_{gmt7:yyyyMMdd_HHmmss}_gmt7.bak";
    }

    public static string BuildBackupFilePath(string backupDirectory, string prefix, DateTimeOffset utcNow)
    {
        var dirError = ValidateBackupDirectory(backupDirectory, required: true);
        if (dirError is not null)
            throw new ArgumentException(dirError, nameof(backupDirectory));

        return Path.Combine(backupDirectory.Trim(), BuildBackupFileName(prefix, utcNow));
    }

    public static string BuildBackupSql(string databaseName, DatabaseBackupOptions options)
    {
        var dbError = ValidateDatabaseNameForBackup(databaseName);
        if (dbError is not null)
            throw new ArgumentException(dbError, nameof(databaseName));

        var withClauses = new List<string>
        {
            "INIT",
            "NAME = @BackupName"
        };

        if (options.UseCopyOnly)
            withClauses.Add("COPY_ONLY");

        if (options.UseChecksum)
            withClauses.Add("CHECKSUM");

        if (options.UseCompression)
            withClauses.Add("COMPRESSION");

        return $"BACKUP DATABASE {QuoteSqlIdentifier(databaseName.Trim())} TO DISK = @BackupPath WITH {string.Join(", ", withClauses)};";
    }

    public static string BuildVerifyOnlySql(DatabaseBackupOptions options)
    {
        return options.UseChecksum
            ? "RESTORE VERIFYONLY FROM DISK = @BackupPath WITH CHECKSUM;"
            : "RESTORE VERIFYONLY FROM DISK = @BackupPath;";
    }

    public static DateTimeOffset GetNextRunUtc(DateTimeOffset nowUtc, DatabaseBackupOptions options)
    {
        if (!TryParseScheduleTime(options.ScheduleTimeGmt7, out var anchorTime))
            throw new ArgumentException("Invalid ScheduleTimeGmt7 format.", nameof(options));

        if (options.IntervalHours < 1 || options.IntervalHours > 168)
            throw new ArgumentOutOfRangeException(nameof(options), "IntervalHours must be between 1 and 168.");

        var nowGmt7 = nowUtc.ToOffset(Gmt7Offset);
        var anchorTodayGmt7 = new DateTimeOffset(
            nowGmt7.Year,
            nowGmt7.Month,
            nowGmt7.Day,
            anchorTime.Hour,
            anchorTime.Minute,
            0,
            Gmt7Offset);

        var interval = TimeSpan.FromHours(options.IntervalHours);
        if (options.IntervalHours == 24)
        {
            var nextDaily = anchorTodayGmt7 > nowGmt7
                ? anchorTodayGmt7
                : anchorTodayGmt7.AddDays(1);
            return nextDaily.ToUniversalTime();
        }

        // Anchor periodic runs to the configured GMT+7 time so schedules stay predictable across restarts.
        var candidate = anchorTodayGmt7;
        while (candidate > nowGmt7)
            candidate -= interval;
        while (candidate <= nowGmt7)
            candidate += interval;

        return candidate.ToUniversalTime();
    }

    public static bool IsManagedBackupFileName(string fileName, string prefix)
    {
        if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(prefix))
            return false;

        var normalizedPrefix = prefix.Trim();
        if (!PrefixPattern.IsMatch(normalizedPrefix))
            return false;

        var pattern = $"^{Regex.Escape(normalizedPrefix)}_\\d{{8}}_\\d{{6}}_gmt7\\.bak$";
        return Regex.IsMatch(fileName, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static IReadOnlyList<ManagedBackupFile> SelectExpiredBackupFiles(
        IEnumerable<ManagedBackupFile> files,
        DateTimeOffset nowUtc,
        int retentionDays,
        int maxBackupFiles,
        string prefix)
    {
        if (retentionDays < 1)
            throw new ArgumentOutOfRangeException(nameof(retentionDays));
        if (maxBackupFiles < 1)
            throw new ArgumentOutOfRangeException(nameof(maxBackupFiles));

        var managed = files
            .Where(file => IsManagedBackupFileName(file.FileName, prefix))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (managed.Count <= 1)
            return [];

        var cutoffUtc = nowUtc - TimeSpan.FromDays(retentionDays);
        var toDelete = new List<ManagedBackupFile>();

        // Index 0 is always preserved so retention cleanup can never remove the last surviving backup.
        for (var i = 1; i < managed.Count; i++)
        {
            var file = managed[i];
            var exceedsCount = i >= maxBackupFiles;
            var exceedsAge = file.LastWriteTimeUtc < cutoffUtc;
            if (exceedsCount || exceedsAge)
                toDelete.Add(file);
        }

        return toDelete;
    }
}

public static class DatabaseRestoreVerificationPolicy
{
    public const string VerificationDatabasePrefix = "warehouse_restore_verify_";

    private static readonly Regex SafeVerificationDbPattern =
        new("^warehouse_restore_verify_[a-z0-9_]{8,40}$", RegexOptions.Compiled);

    private static readonly HashSet<string> ProtectedDatabaseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "master",
        "model",
        "msdb",
        "tempdb",
        "warehouse_db",
        "warehousedb"
    };

    public static string GenerateVerificationDatabaseName(DateTimeOffset utcNow, string? suffix = null)
    {
        var gmt7 = utcNow.ToOffset(DatabaseBackupPolicy.Gmt7Offset);
        var token = string.IsNullOrWhiteSpace(suffix)
            ? Guid.NewGuid().ToString("N")[..6].ToLowerInvariant()
            : suffix.Trim().ToLowerInvariant();
        return $"{VerificationDatabasePrefix}{gmt7:yyyyMMdd_HHmmss}_{token}";
    }

    public static bool IsSafeVerificationDatabaseName(string? databaseName, string? sourceDatabaseName = null)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
            return false;

        var trimmed = databaseName.Trim();
        if (ProtectedDatabaseNames.Contains(trimmed))
            return false;

        if (!string.IsNullOrWhiteSpace(sourceDatabaseName) &&
            string.Equals(trimmed, sourceDatabaseName.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        return SafeVerificationDbPattern.IsMatch(trimmed);
    }

    public static string BuildFileListOnlySql() =>
        "RESTORE FILELISTONLY FROM DISK = @BackupPath;";

    public static string BuildRestoreMoveSql(
        string targetDatabaseName,
        IReadOnlyList<BackupLogicalFile> logicalFiles,
        bool useChecksum,
        string? sourceDatabaseName = null)
    {
        if (!IsSafeVerificationDatabaseName(targetDatabaseName, sourceDatabaseName))
            throw new InvalidOperationException(
                $"Refusing restore verification into non-isolated database '{targetDatabaseName}'.");

        if (logicalFiles.Count == 0)
            throw new ArgumentException("Backup file contains no logical files to relocate.", nameof(logicalFiles));

        var clauses = new List<string>(logicalFiles.Count + 2);
        for (var i = 0; i < logicalFiles.Count; i++)
        {
            clauses.Add($"MOVE @Logical{i} TO @Physical{i}");
        }

        clauses.Add("RECOVERY");
        if (useChecksum)
            clauses.Add("CHECKSUM");

        return $"RESTORE DATABASE {DatabaseBackupPolicy.QuoteSqlIdentifier(targetDatabaseName)} FROM DISK = @BackupPath WITH {string.Join(", ", clauses)};";
    }

    public static string BuildCheckDbSql(string targetDatabaseName, string? sourceDatabaseName = null)
    {
        if (!IsSafeVerificationDatabaseName(targetDatabaseName, sourceDatabaseName))
            throw new InvalidOperationException(
                $"Refusing DBCC CHECKDB on non-verification database '{targetDatabaseName}'.");

        return $"DBCC CHECKDB ({DatabaseBackupPolicy.QuoteSqlIdentifier(targetDatabaseName)}) WITH NO_INFOMSGS;";
    }

    public static string BuildDropVerificationDatabaseSql(string targetDatabaseName, string? sourceDatabaseName = null)
    {
        if (!IsSafeVerificationDatabaseName(targetDatabaseName, sourceDatabaseName))
            throw new InvalidOperationException(
                $"Refusing to drop non-verification database '{targetDatabaseName}'.");

        var quoted = DatabaseBackupPolicy.QuoteSqlIdentifier(targetDatabaseName);
        return $"""
            IF DB_ID(@TargetDb) IS NOT NULL
            BEGIN
                ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE {quoted};
            END
            """;
    }
}
