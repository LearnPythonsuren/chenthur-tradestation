using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Licensing;
using TradeStation.Testing;

namespace TradeStation.ContractTests;

public class OpenApiTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    /// <summary>Spec §7.1, §7.2 and §7.3, plus the admin and supporting endpoints delivered in Phases 1 and 2.</summary>
    public static TheoryData<string, string> RequiredOperations => new()
    {
        { "post", "/api/v1/auth/register" },
        { "post", "/api/v1/auth/login" },
        { "post", "/api/v1/auth/refresh" },
        { "post", "/api/v1/auth/logout" },
        { "post", "/api/v1/auth/forgot-password" },
        { "post", "/api/v1/auth/reset-password" },
        { "post", "/api/v1/auth/verify-email" },
        { "post", "/api/v1/auth/mfa/enroll" },
        { "post", "/api/v1/auth/mfa/verify" },
        { "get", "/api/v1/auth/sessions" },
        { "delete", "/api/v1/auth/sessions/{id}" },
        { "get", "/api/v1/tenant" },
        { "patch", "/api/v1/tenant" },
        { "get", "/api/v1/licences/current" },
        { "post", "/api/v1/licences/activate" },
        { "post", "/api/v1/licences/deactivate-device" },
        { "get", "/api/v1/licences/features" },
        { "get", "/api/v1/admin/plans" },
        { "post", "/api/v1/admin/plans" },
        { "put", "/api/v1/admin/plans/{id}" },
        { "post", "/api/v1/admin/licences" },
        { "post", "/api/v1/admin/licences/{id}/suspend" },
        { "post", "/api/v1/admin/licences/{id}/revoke" },
        { "get", "/api/v1/providers" },
        { "get", "/api/v1/providers/{code}/capabilities" },
        { "get", "/api/v1/provider-connections" },
        { "post", "/api/v1/provider-connections" },
        { "get", "/api/v1/provider-connections/{id}" },
        { "patch", "/api/v1/provider-connections/{id}" },
        { "delete", "/api/v1/provider-connections/{id}" },
        { "put", "/api/v1/provider-connections/{id}/credentials" },
        { "post", "/api/v1/provider-connections/{id}/test" },
        { "post", "/api/v1/provider-connections/{id}/connect" },
        { "post", "/api/v1/provider-connections/{id}/disconnect" },
        { "get", "/api/v1/provider-connections/{id}/health" },
        { "get", "/api/v1/provider-connections/{id}/entitlements" },
        { "get", "/api/v1/exchanges" },
        { "get", "/api/v1/instruments/search" },
        { "get", "/api/v1/instruments/{id}" },
        { "get", "/api/v1/instruments" },
        { "get", "/api/v1/market/quote/{instrumentId}" },
    };

    private async Task<JsonElement> DocumentAsync()
    {
        using var client = f.CreateApiClient();
        return await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
    }

    [Theory]
    [MemberData(nameof(RequiredOperations))]
    public async Task OpenApi_documents_required_operation(string method, string path)
    {
        var paths = (await DocumentAsync()).GetProperty("paths");
        var match = paths.EnumerateObject().FirstOrDefault(p => p.Name.TrimEnd('/') == path);
        Assert.True(match.Value.ValueKind == JsonValueKind.Object, $"{path} missing from OpenAPI");
        Assert.True(match.Value.TryGetProperty(method, out _), $"{method.ToUpperInvariant()} {path} missing from OpenAPI");
    }

    [Theory]
    [InlineData("MarketData.ProviderConnectionDto")]
    [InlineData("MarketData.ProviderConnectionHealthDto")]
    [InlineData("MarketData.ConnectionTestResponse")]
    [InlineData("MarketData.ProviderEntitlementDto")]
    [InlineData("MarketData.MarketQuoteDto")]
    [InlineData("MarketData.InstrumentDto")]
    public async Task Data_connection_responses_have_no_secret_material(string schema)
    {
        var schemas = (await DocumentAsync()).GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty(schema, out var definition), $"{schema} missing from OpenAPI");
        var names = definition.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
        Assert.NotEmpty(names);
        string[] forbidden = ["secret", "secrets", "credentials", "ciphertext", "nonce", "tag", "keyVersion", "apiKey", "password"];
        Assert.DoesNotContain(names, n => forbidden.Contains(n, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OpenApi_declares_bearer_authentication()
    {
        var doc = await DocumentAsync();
        var scheme = doc.GetProperty("components").GetProperty("securitySchemes").GetProperty("bearer");
        Assert.Equal("bearer", scheme.GetProperty("scheme").GetString());
    }
}

public class WireFormatTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Validation_errors_use_the_envelope_with_camel_case_field_details()
    {
        using var client = f.CreateApiClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/register", new { email = "not-an-email", password = "", displayName = "" });
        var raw = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("application/json", res.Content.Headers.ContentType?.MediaType);
        var error = raw.GetProperty("error");
        Assert.Equal(["code", "message", "correlationId", "details"], error.EnumerateObject().Select(p => p.Name));
        var details = error.GetProperty("details");
        Assert.True(details.TryGetProperty("email", out _));
        Assert.True(details.TryGetProperty("password", out _));
        Assert.Equal(res.Headers.GetValues("X-Correlation-Id").Single(), error.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task Framework_errors_use_the_envelope_too()
    {
        using var client = f.CreateApiClient();
        foreach (var (path, status, code) in new[] { ("/api/v1/auth/me", 401, "AUTH_REQUIRED") })
        {
            var res = await client.GetAsync(path);
            Assert.Equal(status, (int)res.StatusCode);
            Assert.Equal(code, (await res.Content.ReadFromJsonAsync<ErrorEnvelope>())!.Error.Code);
        }

        var user = await f.CreateUserAsync();
        var notFound = await user.Client.GetAsync("/api/v1/no-such-route");
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal("NOT_FOUND", (await notFound.Content.ReadFromJsonAsync<ErrorEnvelope>())!.Error.Code);
    }

    [Fact]
    public async Task Json_uses_camel_case_utc_iso_timestamps_string_enums_and_exact_decimals()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var plans = await owner.Client.GetFromJsonAsync<JsonElement>("/api/v1/admin/plans");
        var pro = plans.EnumerateArray().Single(p => p.GetProperty("code").GetString() == "PROFESSIONAL");
        Assert.Equal(JsonValueKind.Number, pro.GetProperty("price").ValueKind);
        Assert.Equal(2499m, pro.GetProperty("price").GetDecimal());
        Assert.Equal("Monthly", pro.GetProperty("billingPeriod").GetString());

        var licence = await owner.Client.GetFromJsonAsync<JsonElement>("/api/v1/licences/current");
        var startsAt = licence.GetProperty("startsAt").GetString()!;
        Assert.True(DateTimeOffset.TryParse(startsAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed));
        Assert.Equal(TimeSpan.Zero, parsed.Offset);
        Assert.True(startsAt.EndsWith('Z') || startsAt.EndsWith("+00:00", StringComparison.Ordinal), startsAt);
        Assert.Equal("Active", licence.GetProperty("status").GetString());
    }
}

public class LicenceTokenInteropTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    /// <summary>A local installation (or a third party) can verify licence tokens with any standard JOSE library and the published JWKS.</summary>
    [Fact]
    public async Task Licence_tokens_verify_with_a_standard_jwt_library_using_the_published_jwks()
    {
        var user = await f.CreateUserAsync();
        var act = await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("interop-installation-01", "Interop")))
            .ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);

        using var anon = f.CreateApiClient();
        var jwksJson = await anon.GetStringAsync("/api/v1/licences/signing-keys");
        var keys = new JsonWebKeySet(jwksJson).GetSigningKeys();
        Assert.Single(keys);

        var handler = new JsonWebTokenHandler();
        var parameters = new TokenValidationParameters
        {
            ValidIssuer = "chenthur-tradestation-licensing",
            ValidateAudience = false,
            IssuerSigningKeys = keys,
            ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
            ValidTypes = ["licence+jwt"],
            LifetimeValidator = (_, _, _, _) => true, // the fake clock runs ahead of real time; expiry is unit-tested
        };
        var result = await handler.ValidateTokenAsync(act.LicenceToken, parameters);
        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(user.Me.TenantId.ToString(), result.Claims["tid"]);
        Assert.Equal("PROFESSIONAL", result.Claims["plan"]);

        var tampered = act.LicenceToken[..^4] + (act.LicenceToken[^4..] == "AAAA" ? "BBBB" : "AAAA");
        Assert.False((await handler.ValidateTokenAsync(tampered, parameters)).IsValid);
    }
}

public class MarketWireFormatTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Quote_prices_are_strings_so_no_client_parses_them_as_binary_floating_point()
    {
        using var client = f.CreateApiClient();
        var schemas = (await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json")).GetProperty("components").GetProperty("schemas");
        var quote = schemas.GetProperty("MarketData.MarketQuoteDto").GetProperty("properties");
        foreach (var field in new[] { "last", "bid", "ask", "open", "high", "low", "close", "change", "volume", "openInterest" })
        {
            Assert.Equal("string", quote.GetProperty(field).GetProperty("type").GetString());
        }

        var instrument = schemas.GetProperty("MarketData.InstrumentDto").GetProperty("properties");
        Assert.Equal("string", instrument.GetProperty("strikePrice").GetProperty("type").GetString());
        Assert.Equal("string", instrument.GetProperty("lotSize").GetProperty("type").GetString());
    }
}
