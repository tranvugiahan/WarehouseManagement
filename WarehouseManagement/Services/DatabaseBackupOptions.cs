using Microsoft.Extensions.Options;

namespace WarehouseManagement.Services;

public sealed class DatabaseBackupOptions
{
    public const string SectionName = "DatabaseBackup";
    public const string DefaultFileNamePrefix = "warehouse_db";
    public const string DefaultScheduleTimeGmt7 = "02:00";
    public const string DefaultConnectionStringName = "WarehouseDb";
    public const int DefaultIntervalHours = 24;
    public const int DefaultRetentionDays = 14;
    public const int DefaultMaxBackupFiles = 30;
    public const int DefaultCommandTimeoutSeconds = 600;

    /// <summary>
    /// Disabled by default so local development and unconfigured deployments never run unexpected backups.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Absolute directory path writable by the SQL Server service account (outside the Git repository and wwwroot).
    /// </summary>
    public string BackupDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Safe prefix for managed backup file names (letters, digits, underscore, hyphen).
    /// </summary>
    public string FileNamePrefix { get; set; } = DefaultFileNamePrefix;

    /// <summary>
    /// Daily anchor time in GMT+7 (HH:mm, 24-hour format). Default is 02:00 off-peak.
    /// </summary>
    public string ScheduleTimeGmt7 { get; set; } = DefaultScheduleTimeGmt7;

    /// <summary>
    /// Backup cadence in hours (1 to 168). Default is 24 (daily at ScheduleTimeGmt7).
    /// </summary>
    public int IntervalHours { get; set; } = DefaultIntervalHours;

    /// <summary>
    /// Number of days to retain managed backup files before pruning. Always retains at least 1 newest backup.
    /// </summary>
    public int RetentionDays { get; set; } = DefaultRetentionDays;

    /// <summary>
    /// Maximum number of managed backup files to retain. Always retains at least 1 newest backup.
    /// </summary>
    public int MaxBackupFiles { get; set; } = DefaultMaxBackupFiles;

    /// <summary>
    /// Uses BACKUP DATABASE ... WITH COPY_ONLY to avoid interfering with external differential or log backup chains.
    /// </summary>
    public bool UseCopyOnly { get; set; } = true;

    /// <summary>
    /// Runs RESTORE VERIFYONLY immediately after creating a backup.
    /// </summary>
    public bool VerifyBackup { get; set; } = true;

    /// <summary>
    /// Enables page checksum verification during BACKUP DATABASE and RESTORE VERIFYONLY.
    /// </summary>
    public bool UseChecksum { get; set; } = true;

    /// <summary>
    /// Enables SQL Server backup compression. Defaults to false for SQL Server Express compatibility.
    /// </summary>
    public bool UseCompression { get; set; }

    /// <summary>
    /// SQL command timeout in seconds for backup and verify operations.
    /// </summary>
    public int CommandTimeoutSeconds { get; set; } = DefaultCommandTimeoutSeconds;

    /// <summary>
    /// Name of the connection string under ConnectionStrings (allows a dedicated least-privilege backup login).
    /// </summary>
    public string ConnectionStringName { get; set; } = DefaultConnectionStringName;

    /// <summary>
    /// Prunes expired managed backups in BackupDirectory after a successful verified backup.
    /// </summary>
    public bool CleanupOldBackups { get; set; } = true;
}

public sealed class DatabaseBackupOptionsValidator : IValidateOptions<DatabaseBackupOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseBackupOptions options)
    {
        if (options is null)
            return ValidateOptionsResult.Fail("DatabaseBackup configuration is required.");

        var errors = DatabaseBackupPolicy.ValidateOptions(options);
        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
