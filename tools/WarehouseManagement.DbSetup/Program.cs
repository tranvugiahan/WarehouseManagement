using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

if (args.Length != 1 || args[0] is not ("verify" or "init-admin"))
{
    Console.WriteLine("Run from the solution directory: dotnet run --project tools/WarehouseManagement.DbSetup -- verify|init-admin");
    return 1;
}

var operation = "connect";
try
{
    var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true)
        .AddEnvironmentVariables().Build();
    var connectionString = config.GetConnectionString("WarehouseDb")
        ?? throw new InvalidOperationException("Missing database configuration.");
    await using var db = new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>()
        .UseSqlServer(connectionString).Options);

    if (args[0] == "verify")
    {
        // Read-only: test every mapped column against the actual table/view.
        await db.Database.OpenConnectionAsync();
        var checkedObjects = 0;
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var view = entity.GetViewName();
            var name = view ?? entity.GetTableName();
            if (name is null) continue;
            var mappedSchema = view is null ? entity.GetSchema() : entity.GetViewSchema();
            var schema = mappedSchema ?? "dbo";
            operation = schema + "." + name;
            var store = view is null ? StoreObjectIdentifier.Table(name, mappedSchema) : StoreObjectIdentifier.View(name, mappedSchema);
            var columns = entity.GetProperties().Select(property => property.GetColumnName(store))
                .Where(column => column is not null).Distinct().Select(column => Quote(column!));
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT TOP (0) {string.Join(",", columns)} FROM {Quote(schema)}.{Quote(name)}";
            try { await using var reader = await command.ExecuteReaderAsync(); }
            catch (Microsoft.Data.SqlClient.SqlException)
            {
                Console.Error.WriteLine("Schema query: " + command.CommandText);
                throw;
            }
            checkedObjects++;
        }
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
