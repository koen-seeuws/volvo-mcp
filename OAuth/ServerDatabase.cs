using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.OAuth;

/// <summary>
/// The http server's SQLite database: registered MCP clients, authorization codes, issued tokens and
/// the Volvo ID refresh token of every user who signed in.
/// </summary>
/// <remarks>Tokens and codes are stored as SHA-256 hashes; Volvo refresh tokens are encrypted.</remarks>
internal sealed class ServerDatabase
{
    private const string Schema = """
        PRAGMA journal_mode = WAL;
        CREATE TABLE IF NOT EXISTS clients (
            client_id     TEXT PRIMARY KEY,
            client_name   TEXT,
            redirect_uris TEXT NOT NULL,
            created_at    INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS authorization_codes (
            code_hash      TEXT PRIMARY KEY,
            client_id      TEXT NOT NULL,
            redirect_uri   TEXT NOT NULL,
            code_challenge TEXT NOT NULL,
            user_id        TEXT NOT NULL,
            scope          TEXT,
            expires_at     INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS tokens (
            token_hash TEXT PRIMARY KEY,
            kind       TEXT NOT NULL,
            client_id  TEXT NOT NULL,
            user_id    TEXT NOT NULL,
            scope      TEXT,
            expires_at INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS tokens_user_id ON tokens (user_id);
        CREATE TABLE IF NOT EXISTS volvo_users (
            user_id       TEXT PRIMARY KEY,
            email         TEXT,
            refresh_token TEXT NOT NULL,
            updated_at    INTEGER NOT NULL);
        """;

    private readonly string _connectionString;
    private readonly Lazy<bool> _created;

    public ServerDatabase(IOptions<VolvoHttpOptions> options)
    {
        var path = options.Value.DatabasePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();
        _created = new Lazy<bool>(() =>
        {
            // The folder holds token hashes, encrypted Volvo tokens and the keys to decrypt them: keep it private.
            var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!OperatingSystem.IsWindows())
                directory.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = Schema;
            command.ExecuteNonQuery();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return true;
        });
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        _ = _created.Value;
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>A new random secret, URL-safe.</summary>
    public static string NewSecret() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The hash under which a token or code is stored.</summary>
    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

internal static class SqliteCommandExtensions
{
    public static SqliteCommand With(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static SqliteCommand Command(this SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }
}
