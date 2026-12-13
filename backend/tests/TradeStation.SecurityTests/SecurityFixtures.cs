using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TradeStation.Testing;

namespace TradeStation.SecurityTests;

/// <summary>Low auth rate limit to prove throttling works; separate host so other tests are unaffected.</summary>
public sealed class RateLimitedApiFactory : ApiFactory
{
    protected override IEnumerable<KeyValuePair<string, string?>> Settings() =>
        base.Settings().Append(new("RateLimiting:AuthPermitPerMinute", "3"));
}

public sealed record ApiRoute(string Method, string Pattern, bool AllowsAnonymous)
{
    public string Concrete => Regex.Replace(Pattern, @"\{[^}]+\}", Guid.NewGuid().ToString());

    public override string ToString() => $"{Method} {Pattern}";
}

public static class Routes
{
    public static IReadOnlyList<ApiRoute> All(ApiFactory f) =>
        f.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => new ApiRoute(m, "/" + e.RoutePattern.RawText!.TrimStart('/'), e.Metadata.GetMetadata<IAllowAnonymous>() is not null)))
            .Distinct()
            .OrderBy(r => r.Pattern, StringComparer.Ordinal).ThenBy(r => r.Method, StringComparer.Ordinal)
            .ToList();

    public static HttpRequestMessage Request(ApiRoute route)
    {
        var req = new HttpRequestMessage(new HttpMethod(route.Method), route.Concrete);
        if (route.Method is "POST" or "PUT" or "PATCH")
        {
            req.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        return req;
    }
}

/// <summary>Every row of every table as text, to prove a secret is not stored anywhere in clear.</summary>
public static class DatabaseDump
{
    public static async Task<string> ReadAllAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        var tables = new List<string>();
        await using (var cmd = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var sb = new StringBuilder();
        foreach (var table in tables)
        {
            await using var cmd = new NpgsqlCommand($"SELECT t::text FROM \"{table}\" t", conn);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                sb.AppendLine(reader.GetString(0));
            }
        }

        return sb.ToString();
    }
}
