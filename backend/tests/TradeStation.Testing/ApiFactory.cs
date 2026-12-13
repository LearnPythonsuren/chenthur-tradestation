using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using TradeStation.Application.Abstractions;
using Xunit;

namespace TradeStation.Testing;

/// <summary>
/// Hosts the API in-process against a fresh PostgreSQL database (created per fixture, dropped on dispose),
/// with random key material, a controllable clock and captured e-mail. Set TS_TEST_POSTGRES to point at
/// a server where the user may create databases.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DefaultAdminConnection = "Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=postgres";

    private readonly string _adminConnection =
        Environment.GetEnvironmentVariable("TS_TEST_POSTGRES") is { Length: > 0 } cs ? cs : DefaultAdminConnection;

    public string DatabaseName { get; } = "ts_test_" + Guid.NewGuid().ToString("N")[..16];

    /// <summary>Starts at the real current time so cookie expiry in the HTTP client behaves normally.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public CapturingEmailSender Emails { get; } = new();

    public CapturingLoggerProvider Logs { get; } = new();

    /// <summary>Generated per fixture so tests never depend on committed secrets.</summary>
    public IReadOnlyDictionary<string, string?> Secrets { get; } = new Dictionary<string, string?>
    {
        ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
        ["Secrets:KeyVersion"] = "v1",
        ["Secrets:Keys:v1"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["Security:HashingPepper"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["LicenceSigning:PrivateKey"] = NewEcKey(),
    };

    public string ConnectionString => new NpgsqlConnectionStringBuilder(_adminConnection) { Database = DatabaseName, Pooling = true }.ConnectionString;

    protected virtual IEnumerable<KeyValuePair<string, string?>> Settings() => new Dictionary<string, string?>
    {
        ["ConnectionStrings:Default"] = ConnectionString,
        ["Database:MigrateOnStartup"] = "true",
        ["Redis:ConnectionString"] = string.Empty,
        ["Email:Provider"] = "None",
        ["Frontend:BaseUrl"] = "https://app.test",
        ["Api:EnableSwagger"] = "true",
        // Cheap hashing keeps the suite fast; production defaults are covered by unit tests.
        ["PasswordHashing:MemoryKiB"] = "1024",
        ["PasswordHashing:Iterations"] = "1",
        ["RateLimiting:AuthPermitPerMinute"] = "100000",
        ["RateLimiting:LicencePermitPerMinute"] = "100000",
        ["RateLimiting:RefreshPermitPerMinute"] = "100000",
        ["RateLimiting:GlobalPermitPerMinute"] = "100000",
        ["RateLimiting:ProviderPermitPerMinute"] = "100000",
        ["Logging:LogLevel:Default"] = "Information",
        ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Warning",
        ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning",
    }.Concat(Secrets);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in Settings())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(l => l.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    /// <summary>HTTPS base address so Secure cookies round-trip exactly as in production.</summary>
    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    public async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public async Task InitializeAsync()
    {
        await using (var conn = new NpgsqlConnection(_adminConnection))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{DatabaseName}\"", conn);
            await cmd.ExecuteNonQueryAsync();
        }

        _ = Server; // start the host now: applies migrations and seeds plans
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(_adminConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string NewEcKey()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return Convert.ToBase64String(ec.ExportPkcs8PrivateKey());
    }
}

public sealed class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public IReadOnlyList<EmailMessage> Sent => [.. _sent];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> To(string email) =>
        Sent.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Extracts the token from the newest link to <paramref name="path"/> sent to <paramref name="email"/>.</summary>
    public string? LatestToken(string email, string path)
    {
        var marker = path + "?token=";
        foreach (var m in To(email).Reverse())
        {
            var i = m.TextBody.IndexOf(marker, StringComparison.Ordinal);
            if (i >= 0)
            {
                var start = i + marker.Length;
                var end = start;
                while (end < m.TextBody.Length && (char.IsLetterOrDigit(m.TextBody[end]) || m.TextBody[end] is '-' or '_'))
                {
                    end++;
                }

                return m.TextBody[start..end];
            }
        }

        return null;
    }
}

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyList<string> Lines => [.. _lines];

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _lines);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var structured = state is IEnumerable<KeyValuePair<string, object?>> kv
                ? string.Join(' ', kv.Select(p => $"{p.Key}={p.Value}"))
                : string.Empty;
            lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {structured} {exception}");
        }
    }
}
