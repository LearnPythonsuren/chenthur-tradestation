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
using TradeStation.Infrastructure.Email;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Infrastructure.Security;

namespace TradeStation.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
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

        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
        services.AddDbContext<AppDbContext>(o => ConfigureDbContext(o, connectionString));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<DatabaseInitializer>();

        services.AddSingleton<IPasswordHasher, Argon2idPasswordHasher>();
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<ISecureHasher, SecureHasher>();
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

        var redis = configuration["Redis:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddSingleton<IConnectionMultiplexer>(_ =>
            {
                var options = ConfigurationOptions.Parse(redis);
                options.AbortOnConnectFail = false;
                return ConnectionMultiplexer.Connect(options);
            });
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
