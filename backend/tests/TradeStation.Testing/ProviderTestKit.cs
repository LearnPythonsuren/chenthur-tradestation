using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;
using TradeStation.Infrastructure.MarketData;

namespace TradeStation.Testing;

/// <summary>Helpers for data-connection tests: mock connections and a supervisor the test drives step by step.</summary>
public static class ProviderTestKit
{
    public const string Base = "/api/v1/provider-connections";

    public static CreateProviderConnectionRequest MockRequest(string apiKey = "mock_valid_key", string? name = null, string apiSecret = "secret-value-123", string? clientId = "client-7") =>
        new("MOCK", name ?? "Mock " + Guid.NewGuid().ToString("N")[..8], "Sandbox",
            clientId is null ? null : new Dictionary<string, string> { ["clientId"] = clientId },
            new Dictionary<string, string> { ["apiKey"] = apiKey, ["apiSecret"] = apiSecret });

    public static async Task<ProviderConnectionDto> CreateMockAsync(this TestUser user, string apiKey = "mock_valid_key", string? name = null, string apiSecret = "secret-value-123") =>
        await (await user.Client.PostAsJsonAsync(Base, MockRequest(apiKey, name, apiSecret))).ReadAsync<ProviderConnectionDto>(HttpStatusCode.Created);

    public static async Task<ConnectionTestResponse> TestConnectionAsync(this TestUser user, Guid id) =>
        await (await user.Client.PostAsync($"{Base}/{id}/test", null)).ReadAsync<ConnectionTestResponse>(HttpStatusCode.OK);

    public static async Task<ProviderConnectionDto> ConnectAsync(this TestUser user, Guid id) =>
        await (await user.Client.PostAsync($"{Base}/{id}/connect", null)).ReadAsync<ProviderConnectionDto>(HttpStatusCode.Accepted);

    public static async Task<ProviderConnectionDto> DisconnectAsync(this TestUser user, Guid id) =>
        await (await user.Client.PostAsync($"{Base}/{id}/disconnect", null)).ReadAsync<ProviderConnectionDto>(HttpStatusCode.Accepted);

    public static async Task<ProviderConnectionHealthDto> HealthAsync(this TestUser user, Guid id) =>
        await (await user.Client.GetAsync($"{Base}/{id}/health")).ReadAsync<ProviderConnectionHealthDto>(HttpStatusCode.OK);

    /// <summary>
    /// Ends a test's sessions cleanly: asks each connection to disconnect, then stops the supervisor. Without the
    /// disconnect, a stopping supervisor hands the lease back and a later test's supervisor would pick the row up.
    /// </summary>
    public static async Task ShutDownAsync(this ConnectionSupervisor supervisor, TestUser user, params Guid[] ids)
    {
        foreach (var id in ids)
        {
            using var _ = await user.Client.PostAsync($"{Base}/{id}/disconnect", null);
        }

        await supervisor.ReconcileAsync(CancellationToken.None);
        await supervisor.StopAsync(CancellationToken.None);
    }

    public static ConnectionSupervisor NewSupervisor(this ApiFactory f, string instanceId)
    {
        var sp = f.Services;
        return new ConnectionSupervisor(
            sp.GetRequiredService<ProviderSessionStore>(),
            sp.GetRequiredService<IProviderRegistry>(),
            sp.GetRequiredService<ProviderCredentialVault>(),
            sp.GetRequiredService<IMarketBus>(),
            sp.GetRequiredService<InstrumentMasterSynchronizer>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IOptions<MarketDataOptions>>(),
            f.Clock,
            sp.GetRequiredService<ILogger<ConnectionSupervisor>>())
        {
            InstanceId = instanceId,
        };
    }

    /// <summary>
    /// Runs reconcile passes (and optionally advances the fake clock one second per pass) until the connection's
    /// health satisfies <paramref name="done"/>. Real time bounds the wait.
    /// </summary>
    public static async Task<ProviderConnectionHealthDto> DriveUntilAsync(
        this ApiFactory f,
        TestUser user,
        Guid id,
        ConnectionSupervisor? supervisor,
        Func<ProviderConnectionHealthDto, bool> done,
        string what,
        bool advanceClock = false)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        ProviderConnectionHealthDto health;
        do
        {
            if (supervisor is not null)
            {
                await supervisor.ReconcileAsync(CancellationToken.None);
            }

            health = await user.HealthAsync(id);
            if (done(health))
            {
                return health;
            }

            if (advanceClock)
            {
                f.Clock.Advance(TimeSpan.FromSeconds(1));
            }

            await Task.Delay(40);
        }
        while (DateTime.UtcNow < deadline);

        throw new Xunit.Sdk.XunitException($"Timed out waiting for {what}. Last health: status={health.Status} desired={health.DesiredState} events={health.EventsReceived} attempts={health.ReconnectAttempts} error={health.LastError?.Code}");
    }
}
