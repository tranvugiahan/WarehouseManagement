using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

if (args.Length == 0 || args[0] is not ("verify" or "init-admin" or "backup" or "verify-restore"))
{
    PrintUsage();
    return 1;
}

var commandName = args[0];
var operation = "connect";
try
{
    var config = BuildConfiguration();

    if (commandName == "backup")
    {
        return await RunBackupCommandAsync(config, args[1..]);
    }

    if (commandName == "verify-restore")
    {
        return await RunVerifyRestoreCommandAsync(config, args[1..]);
    }

    if (args.Length != 1)
    {
        PrintUsage();
        return 1;
    }

    var connectionString = config.GetConnectionString("WarehouseDb")
        ?? throw new InvalidOperationException("Missing database configuration.");
    await using var db = new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>()
        .UseSqlServer(connectionString).Options);

    if (commandName == "verify")
    {
        var checkedObjects = await VerifyMappedSchemaAsync(db, step => operation = step);
        Console.WriteLine($"PASS: {checkedObjects} mapped tables/views match the database; no data changed.");
        return 0;
    }

    if (await db.Users.AnyAsync())
    {
        Console.Error.WriteLine("Refused: this database already has users. Use the account management page.");
        return 1;
    }
    var request = new CreateUserRequest
    {
        Username = Read("Username: "), Email = Read("Email: "), FullName = Read("Full name: "),
        Password = ReadPassword("Password: "), Role = "ADMIN"
    };
    if (request.Password != ReadPassword("Confirm password: "))
    {
        Console.Error.WriteLine("Passwords do not match.");
        return 1;
    }
    var errors = new List<ValidationResult>();
    if (!Validator.TryValidateObject(request, new ValidationContext(request), errors, validateAllProperties: true))
    {
        foreach (var error in errors) Console.Error.WriteLine(error.ErrorMessage);
        return 1;
    }
    await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
    if (await db.Users.AnyAsync()) throw new InvalidOperationException("Database was initialized concurrently.");
    var user = new User { Username = request.Username, Email = request.Email, FullName = request.FullName, Role = "ADMIN", Status = "ACTIVE" };
    user.PasswordHash = new PasswordHasher<User>().HashPassword(user, request.Password);
    db.Users.Add(user);
    await db.SaveChangesAsync();
    db.AuditLogs.Add(new AuditLog { UserId = user.Id, Action = "INITIALIZE_ADMIN", Module = "USER", ReferenceId = user.Id });
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    Console.WriteLine("Initial admin created. Sign in through /Auth/Login. No default password was stored in source code.");
    return 0;
}
catch (Exception exception)
{
    var sqlCode = exception is Microsoft.Data.SqlClient.SqlException sqlException ? sqlException.Number.ToString() : "n/a";
    Console.Error.WriteLine($"Database setup failed ({exception.GetType().Name}, SQL {sqlCode}, step {operation}). Check local configuration and schema; connection details suppressed.");
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("Run from the solution directory:");
    Console.WriteLine("  dotnet run --project tools/WarehouseManagement.DbSetup -- verify");
    Console.WriteLine("  dotnet run --project tools/WarehouseManagement.DbSetup -- init-admin");
    Console.WriteLine("  dotnet run --project tools/WarehouseManagement.DbSetup -- backup [--output-dir <path>] [--connection-name <name>] [--no-verify] [--no-cleanup] [--compression]");
    Console.WriteLine("  dotnet run --project tools/WarehouseManagement.DbSetup -- verify-restore <backup-file.bak> [--data-dir <path>] [--connection-name <name>] [--no-checksum] [--keep-db] [--skip-schema-check]");
}

static IConfigurationRoot BuildConfiguration()
{
    var appSettingsBase = Directory.Exists(Path.GetFullPath("WarehouseManagement"))
        ? Path.GetFullPath("WarehouseManagement")
        : AppContext.BaseDirectory;

    return new ConfigurationBuilder()
        .SetBasePath(appSettingsBase)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true)
        .AddEnvironmentVariables()
        .Build();
}

static async Task<int> RunBackupCommandAsync(IConfiguration config, string[] subArgs)
{
    var options = config.GetSection(DatabaseBackupOptions.SectionName).Get<DatabaseBackupOptions>()
        ?? new DatabaseBackupOptions();

    for (var i = 0; i < subArgs.Length; i++)
    {
        switch (subArgs[i])
        {
            case "--output-dir" when i + 1 < subArgs.Length:
                options.BackupDirectory = subArgs[++i];
                break;
            case "--connection-name" when i + 1 < subArgs.Length:
                options.ConnectionStringName = subArgs[++i];
                break;
            case "--no-verify":
                options.VerifyBackup = false;
                break;
            case "--no-cleanup":
                options.CleanupOldBackups = false;
                break;
            case "--compression":
                options.UseCompression = true;
                break;
            default:
                Console.Error.WriteLine($"Unknown or incomplete option: {subArgs[i]}");
                PrintUsage();
                return 1;
        }
    }

    var repoRoot = FindRepositoryRoot(Environment.CurrentDirectory);
    if (repoRoot is not null &&
        !string.IsNullOrWhiteSpace(options.BackupDirectory) &&
        Path.IsPathRooted(options.BackupDirectory) &&
        DatabaseBackupPolicy.IsSubPathOf(options.BackupDirectory, repoRoot))
    {
        Console.Error.WriteLine("Refused: BackupDirectory must be outside the Git repository / solution folder.");
        return 1;
    }

    using var loggerFactory = LoggerFactory.Create(builder => builder.AddSimpleConsole(c =>
    {
        c.SingleLine = true;
        c.TimestampFormat = "HH:mm:ss ";
    }));

    var executor = new SqlDatabaseBackupExecutor(loggerFactory.CreateLogger<SqlDatabaseBackupExecutor>());
    var service = new DatabaseBackupService(
        config,
        new StaticOptionsMonitor<DatabaseBackupOptions>(options),
        executor,
        loggerFactory.CreateLogger<DatabaseBackupService>());

    var result = await service.RunBackupAsync(options);
    if (!result.Succeeded)
    {
        Console.Error.WriteLine($"FAIL: {result.ErrorMessage}");
        return 1;
    }

    Console.WriteLine(
        $"PASS: Backup created at '{result.BackupFilePath}' (verified={result.Verified}, sizeBytes={result.FileSizeBytes?.ToString() ?? "remote"}, sha256={result.Sha256 ?? "remote"}, pruned={result.DeletedFiles.Count}, durationMs={(long)result.Duration.TotalMilliseconds}).");
    return 0;
}

static async Task<int> RunVerifyRestoreCommandAsync(IConfiguration config, string[] subArgs)
{
    if (subArgs.Length == 0 || subArgs[0].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Missing required <backup-file.bak> argument.");
        PrintUsage();
        return 1;
    }

    var backupFilePath = subArgs[0];
    var backupOptions = config.GetSection(DatabaseBackupOptions.SectionName).Get<DatabaseBackupOptions>()
        ?? new DatabaseBackupOptions();
    var connectionName = backupOptions.ConnectionStringName;
    var useChecksum = backupOptions.UseChecksum;
    var commandTimeoutSeconds = backupOptions.CommandTimeoutSeconds;
    string? dataDir = null;
    var keepDb = false;
    var skipSchemaCheck = false;

    for (var i = 1; i < subArgs.Length; i++)
    {
        switch (subArgs[i])
        {
            case "--data-dir" when i + 1 < subArgs.Length:
                dataDir = subArgs[++i];
                break;
            case "--connection-name" when i + 1 < subArgs.Length:
                connectionName = subArgs[++i];
                break;
            case "--no-checksum":
                useChecksum = false;
                break;
            case "--keep-db":
                keepDb = true;
                break;
            case "--skip-schema-check":
                skipSchemaCheck = true;
                break;
            default:
                Console.Error.WriteLine($"Unknown or incomplete option: {subArgs[i]}");
                PrintUsage();
                return 1;
        }
    }

    var connectionString = config.GetConnectionString(connectionName);
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        Console.Error.WriteLine($"FAIL: ConnectionStrings:{connectionName} is not configured.");
        return 1;
    }

    var verifier = new SqlDatabaseRestoreVerifier();
    Func<string, CancellationToken, Task<int>>? schemaCheck = skipSchemaCheck
        ? null
        : async (targetConnectionString, ct) =>
        {
            await using var restoredDb = new WarehouseDbContext(
                new DbContextOptionsBuilder<WarehouseDbContext>()
                    .UseSqlServer(targetConnectionString)
                    .Options);
            return await VerifyMappedSchemaAsync(restoredDb, _ => { }, ct);
        };

    var result = await verifier.VerifyRestoreAndReportCleanupAsync(
        connectionString,
        backupFilePath,
        useChecksum: useChecksum,
        commandTimeoutSeconds: commandTimeoutSeconds,
        dataDirectoryOverride: dataDir,
        keepDatabase: keepDb,
        verifySchemaAsync: schemaCheck);

    if (!result.Succeeded)
    {
        Console.Error.WriteLine(
            $"FAIL: {result.ErrorMessage} (verifyOnly={result.VerifyOnlyPassed}, restore={result.RestorePassed}, checkDb={result.CheckDbPassed}, cleanedUp={result.CleanedUp}).");
        return 1;
    }

    Console.WriteLine(
        $"PASS: Non-production restore verification succeeded for '{result.BackupFilePath}' using isolated DB '{result.VerificationDatabaseName}' (verifyOnly={result.VerifyOnlyPassed}, restore={result.RestorePassed}, checkDb={result.CheckDbPassed}, schemaObjects={result.CheckedSchemaObjects}, cleanedUp={result.CleanedUp}, durationMs={(long)result.Duration.TotalMilliseconds}).");
    return 0;
}

static async Task<int> VerifyMappedSchemaAsync(
    WarehouseDbContext db,
    Action<string> reportStep,
    CancellationToken cancellationToken = default)
{
    // Read-only: test every mapped column against the actual table/view.
    await db.Database.OpenConnectionAsync(cancellationToken);
    var checkedObjects = 0;
    foreach (var entity in db.Model.GetEntityTypes())
    {
        var view = entity.GetViewName();
        var name = view ?? entity.GetTableName();
        if (name is null) continue;
        var mappedSchema = view is null ? entity.GetSchema() : entity.GetViewSchema();
        var schema = mappedSchema ?? "dbo";
        reportStep(schema + "." + name);
        var store = view is null ? StoreObjectIdentifier.Table(name, mappedSchema) : StoreObjectIdentifier.View(name, mappedSchema);
        var columns = entity.GetProperties().Select(property => property.GetColumnName(store))
            .Where(column => column is not null).Distinct().Select(column => Quote(column!));
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT TOP (0) {string.Join(",", columns)} FROM {Quote(schema)}.{Quote(name)}";
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            Console.Error.WriteLine("Schema query: " + command.CommandText);
            throw;
        }
        checkedObjects++;
    }
    return checkedObjects;
}

static string? FindRepositoryRoot(string startDir)
{
    var dir = new DirectoryInfo(startDir);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "WarehouseManagement.sln")) ||
            Directory.Exists(Path.Combine(dir.FullName, ".git")) ||
            File.Exists(Path.Combine(dir.FullName, ".git")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }
    return null;
}

static string Quote(string value) => "[" + value.Replace("]", "]]") + "]";
static string Read(string prompt) { Console.Write(prompt); return (Console.ReadLine() ?? string.Empty).Trim(); }
static string ReadPassword(string prompt)
{
    Console.Write(prompt);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? string.Empty;
    var password = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return password.ToString(); }
        if (key.Key == ConsoleKey.Backspace) { if (password.Length > 0) password.Length--; }
        else if (!char.IsControl(key.KeyChar)) password.Append(key.KeyChar);
    }
}

sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
{
    public T CurrentValue => currentValue;
    public T Get(string? name) => currentValue;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
