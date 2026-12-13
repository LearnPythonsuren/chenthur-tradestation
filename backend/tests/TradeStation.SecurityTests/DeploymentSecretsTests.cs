using System.Security.Cryptography;
using System.Text.RegularExpressions;
using TradeStation.Api.Cli;

namespace TradeStation.SecurityTests;

/// <summary>
/// The setup scripts fill .env from <c>generate-secrets --compose</c>. These tests keep that output in
/// step with what docker-compose.yml requires and check the key material is strong and well formed.
/// </summary>
public partial class DeploymentSecretsTests
{
    private static Dictionary<string, string> Generate(bool compose) =>
        CliCommands.GenerateSecrets(compose)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith('#'))
            .ToDictionary(l => l[..l.IndexOf('=', StringComparison.Ordinal)], l => l[(l.IndexOf('=', StringComparison.Ordinal) + 1)..]);

    private static string RepoFile(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"{name} not found above {AppContext.BaseDirectory}");
    }

    [GeneratedRegex(@"\$\{(?<name>[A-Z0-9_]+):\?")]
    private static partial Regex RequiredVariable();

    [Fact]
    public void Compose_output_supplies_every_secret_the_base_compose_file_requires()
    {
        var required = RequiredVariable().Matches(File.ReadAllText(RepoFile("docker-compose.yml")))
            .Select(m => m.Groups["name"].Value).ToHashSet();
        Assert.NotEmpty(required);

        var generated = Generate(compose: true);
        Assert.Empty(required.Except(generated.Keys));
        Assert.All(generated, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
    }

    [Fact]
    public void Env_example_lists_every_generated_variable_and_holds_no_values_for_them()
    {
        var example = File.ReadAllLines(RepoFile(".env.example"))
            .Where(l => !l.TrimStart().StartsWith('#') && l.Contains('=', StringComparison.Ordinal))
            .ToDictionary(l => l[..l.IndexOf('=', StringComparison.Ordinal)], l => l[(l.IndexOf('=', StringComparison.Ordinal) + 1)..]);

        foreach (var (key, _) in Generate(compose: true))
        {
            Assert.True(example.ContainsKey(key), $".env.example is missing {key}");
            if (key is not ("SECRETS_KEY_VERSION" or "LICENCE_SIGNING_KEY_ID"))
            {
                Assert.True(example[key].Length == 0, $".env.example must leave {key} empty");
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Key_material_is_full_strength_and_decodes(bool compose)
    {
        var g = Generate(compose);
        var (jwt, dataKey, pepper, licence) = compose
            ? (g["JWT_SIGNING_KEY"], g["SECRETS_KEY_V1"], g["HASHING_PEPPER"], g["LICENCE_SIGNING_PRIVATE_KEY"])
            : (g["Jwt__SigningKey"], g["Secrets__Keys__v1"], g["Security__HashingPepper"], g["LicenceSigning__PrivateKey"]);

        Assert.Equal(48, Convert.FromBase64String(jwt).Length);
        Assert.Equal(32, Convert.FromBase64String(dataKey).Length);
        Assert.Equal(32, Convert.FromBase64String(pepper).Length);
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Convert.FromBase64String(licence), out _);
        Assert.Equal(256, ec.KeySize);
    }

    [Fact]
    public void Passwords_are_hex_and_every_run_is_different()
    {
        var a = Generate(compose: true);
        var b = Generate(compose: true);
        foreach (var key in new[] { "POSTGRES_PASSWORD", "APP_DB_PASSWORD", "REDIS_PASSWORD", "GRAFANA_ADMIN_PASSWORD" })
        {
            Assert.Matches("^[0-9a-f]{48}$", a[key]);
        }

        Assert.All(a.Where(kv => kv.Key is not ("SECRETS_KEY_VERSION" or "LICENCE_SIGNING_KEY_ID")), kv => Assert.NotEqual(kv.Value, b[kv.Key]));
        var secrets = a.Where(kv => kv.Key is not ("SECRETS_KEY_VERSION" or "LICENCE_SIGNING_KEY_ID")).Select(kv => kv.Value).ToList();
        Assert.Equal(secrets.Count, secrets.Distinct().Count());
    }
}
