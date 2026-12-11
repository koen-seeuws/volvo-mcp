using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.OAuth;

/// <summary>
/// The http server's SQLite database: OpenIddict's registered MCP clients, authorizations and tokens, and
/// the Volvo ID refresh token of every user who signed in.
/// </summary>
/// <remarks>OpenIddict stores token payloads protected with data protection; Volvo refresh tokens are encrypted too.</remarks>
internal sealed class ServerDbContext(DbContextOptions<ServerDbContext> options) : DbContext(options)
{
    public DbSet<VolvoUser> VolvoUsers => Set<VolvoUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseOpenIddict();
        modelBuilder.Entity<VolvoUser>(user =>
        {
            user.ToTable("volvo_users");
            user.HasKey(u => u.UserId);
            user.Property(u => u.UserId).HasColumnName("user_id");
            user.Property(u => u.Email).HasColumnName("email");
            user.Property(u => u.ProtectedRefreshToken).HasColumnName("refresh_token");
            user.Property(u => u.UpdatedAt).HasColumnName("updated_at");
        });
    }
}

/// <summary>A Volvo ID user who signed in, with their refresh token encrypted.</summary>
internal sealed class VolvoUser
{
    public required string UserId { get; set; }
    public string? Email { get; set; }
    public required string ProtectedRefreshToken { get; set; }
    public long UpdatedAt { get; set; }
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without starting the server.</summary>
internal sealed class DesignTimeServerDbContextFactory : IDesignTimeDbContextFactory<ServerDbContext>
{
    public ServerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ServerDbContext>().UseSqlite("Data Source=design-time.db").Options);
}

internal static class ServerDatabase
{
    /// <summary>The database file of versions before OpenIddict, which this version no longer reads.</summary>
    private const string LegacyFileName = "server.db";

    public static void AddServerDatabase(this IServiceCollection services)
    {
        services.AddDbContextFactory<ServerDbContext>((provider, options) =>
        {
            var path = provider.GetRequiredService<IOptions<VolvoHttpOptions>>().Value.DatabasePath;
            options.UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString());
        });
        services.AddSingleton<IStartupFilter, Migrator>();
    }

    /// <summary>A new random secret, URL-safe.</summary>
    public static string NewSecret() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>A SHA-256 hash of a value, to compare it without keeping it.</summary>
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Creates or upgrades the database before the server takes requests.</summary>
    private sealed class Migrator(IServiceProvider services, IOptions<VolvoHttpOptions> options, ILogger<Migrator> logger) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            var path = options.Value.DatabasePath;

            // The folder holds encrypted tokens and the keys to decrypt them: keep it private.
            var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!OperatingSystem.IsWindows())
                directory.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

            using (var context = services.GetRequiredService<IDbContextFactory<ServerDbContext>>().CreateDbContext())
            {
                context.Database.Migrate();
                context.Database.ExecuteSqlRaw("PRAGMA journal_mode = WAL;");
            }

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            var legacy = Path.Combine(directory.FullName, LegacyFileName);
            if (File.Exists(legacy))
                logger.LogWarning("{Legacy} is from an earlier version and is no longer used: MCP clients connected before have to be " +
                    "added again. You can delete the file.", legacy);

            return next;
        }
    }
}
