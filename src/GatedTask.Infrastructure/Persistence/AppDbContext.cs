using System.Data;
using Microsoft.Data.Sqlite;

namespace GatedTask.Infrastructure.Persistence;

/// <summary>
/// Lightweight relational database context wrapping <see cref="SqliteConnection"/> and <see cref="SqliteTransaction"/>.
/// Provides connection lifecycle management, foreign-key enforcement, parameterized query helpers,
/// and atomic transaction scopes without requiring external ORM runtime downloads.
/// </summary>
public sealed class AppDbContext
{
    /// <summary>Configured connection string (e.g., "Data Source=data/GatedTask.db").</summary>
    public string ConnectionString { get; }

    /// <summary>Provider identifier configured in appsettings.json (default: "Sqlite").</summary>
    public string ProviderName { get; }

    /// <summary>
    /// Initializes a new <see cref="AppDbContext"/> and ensures the SQLite data folder exists if file-backed.
    /// </summary>
    public AppDbContext(string connectionString, string providerName = "Sqlite")
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Database connection string cannot be empty.", nameof(connectionString));
        }

        ConnectionString = connectionString;
        ProviderName = string.IsNullOrWhiteSpace(providerName) ? "Sqlite" : providerName;
        EnsureDataDirectoryExists(connectionString);
    }

    /// <summary>
    /// Opens a configured <see cref="SqliteConnection"/> with relational foreign keys enabled.
    /// </summary>
    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA foreign_keys = ON;";
        await pragmaCmd.ExecuteNonQueryAsync(cancellationToken);

        // Enable WAL mode for file-backed databases to improve concurrent read/write reliability.
        if (!ConnectionString.Contains(":memory:", StringComparison.OrdinalIgnoreCase))
        {
            await using var walCmd = connection.CreateCommand();
            walCmd.CommandText = "PRAGMA journal_mode = WAL;";
            await walCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        return connection;
    }

    /// <summary>
    /// Executes <paramref name="work"/> inside an atomic database transaction, rolling back automatically on failure.
    /// </summary>
    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<SqliteConnection, SqliteTransaction, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        try
        {
            var result = await work(connection, transaction);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Executes <paramref name="work"/> inside an atomic void database transaction.
    /// </summary>
    public async Task ExecuteInTransactionAsync(
        Func<SqliteConnection, SqliteTransaction, Task> work,
        CancellationToken cancellationToken = default)
    {
        await ExecuteInTransactionAsync<bool>(async (conn, tx) =>
        {
            await work(conn, tx);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Creates a parameterized <see cref="SqliteCommand"/> bound to an optional active transaction.
    /// </summary>
    public static SqliteCommand CreateCommand(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static void EnsureDataDirectoryExists(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource) ||
            builder.DataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var fullPath = Path.GetFullPath(builder.DataSource);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
