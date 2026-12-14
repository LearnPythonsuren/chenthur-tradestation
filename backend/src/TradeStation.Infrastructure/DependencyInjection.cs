using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using TradeStation.Application;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.MarketData;
using TradeStation.Infrastructure.Email;
using TradeStation.Infrastructure.MarketData;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Infrastructure.Security;

namespace TradeStation.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Everything the API needs: <see cref="AddInfrastructureCore"/> plus identity, licensing and e-mail.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddInfrastructureCore(configuration);
        services.AddScoped<DatabaseInitializer>();
        services.AddSingleton<IPasswordHasher, Argon2idPasswordHasher>();
        services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();
        services.AddSingleton<ILicenceTokenService>(sp => CreateLicenceTokenService(
            sp.GetRequiredService<IOptions<LicenceSigningOptions>>().Value,
            environment,
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("TradeStation.Licensing")));

        var emailProvider = configuration[$"{EmailOptions.Section}:Provider"] ?? "Pickup";
        switch (emailProvider.ToUpperInvariant())
        {
            case "SMTP":
                services.AddSingleton<IEmailSender, SmtpEmailSender>();
                break;
            case "NONE":
                services.AddSingleton<IEmailSender, NullEmailSender>();
                break;
            default:
                if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
                {
                    throw new InvalidOperationException("Email:Provider=Pickup is for development only. Configure Smtp.");
                }

                services.AddSingleton<IEmailSender, PickupDirectoryEmailSender>();
                break;
        }

        return services;
    }

    /// <summary>
    /// Database, secret protection, hashing, Redis and market-data adapters: what both the API and the workers use.
    /// Workers must also register an <see cref="IRequestContext"/>.
    /// </summary>
    public static IServiceCollection AddInfrastructureCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddApplication();

        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.Section));
        services.Configure<TenancyOptions>(configuration.GetSection(TenancyOptions.Section));
        services.Configure<LicensingOptions>(configuration.GetSection(LicensingOptions.Section));
        services.Configure<FrontendOptions>(configuration.GetSection(FrontendOptions.Section));
        services.Configure<AdminOptions>(configuration.GetSection(AdminOptions.Section));
        services.Configure<PasswordHashingOptions>(configuration.GetSection(PasswordHashingOptions.Section));
        services.Configure<SecretsOptions>(configuration.GetSection(SecretsOptions.Section));
        services.Configure<HashingOptions>(configuration.GetSection(HashingOptions.Section));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.Configure<LicenceSigningOptions>(configuration.GetSection(LicenceSigningOptions.Section));
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.Section));
        services.Configure<MarketDataOptions>(configuration.GetSection(MarketDataOptions.Section));

        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
        services.AddDbContext<AppDbContext>(o => ConfigureDbContext(o, connectionString));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<ISecureHasher, SecureHasher>();

        // Market-data provider adapters. Each vendor adapter lives in its own class and is registered here.
        services.AddSingleton<IMarketDataProvider, MockMarketDataProvider>();
        services.AddSingleton<IMarketDataProvider, GlobalDataFeedsProvider>();
        services.AddSingleton<IProviderRegistry, ProviderRegistry>();
        services.AddSingleton<ProviderSessionStore>();
        services.AddSingleton<InstrumentMasterSynchronizer>();
        services.AddSingleton<ConnectionSupervisor>();

        var redis = configuration["Redis:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddSingleton<IConnectionMultiplexer>(_ =>
            {
                var options = ConfigurationOptions.Parse(redis);
                options.AbortOnConnectFail = false;
                return ConnectionMultiplexer.Connect(options);
            });
            services.AddSingleton<IMarketBus, RedisMarketBus>();
        }
        else
        {
            // Without Redis, quotes reach only gateways in the same process (tests and single-process development).
            services.AddSingleton<IMarketBus, InMemoryMarketBus>();
        }

        return services;
    }

    public static void ConfigureDbContext(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
                npgsql.EnableRetryOnFailure(3);
            })
            .UseSnakeCaseNamingConvention();

    private static LicenceTokenService CreateLicenceTokenService(LicenceSigningOptions o, IHostEnvironment env, ILogger logger)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (!string.IsNullOrWhiteSpace(o.PrivateKey))
        {
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(o.PrivateKey), out _);
        }
        else if (env.IsDevelopment() || env.IsEnvironment("Testing"))
        {
            logger.LogWarning(
                "LicenceSigning:PrivateKey is not set; using an ephemeral key. Licence tokens will not survive a restart. Do not use in production.");
        }
        else
        {
            key.Dispose();
            throw new InvalidOperationException("LicenceSigning:PrivateKey must be configured outside Development.");
        }

        return new LicenceTokenService(key, o.KeyId, o.Issuer, o.PreviousPublicKeys);
    }
}
