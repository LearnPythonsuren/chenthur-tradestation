using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TradeStation.ServiceDefaults;

/// <summary>
/// Shared entry point for worker services that are scaffolded but not implemented yet. They expose
/// health endpoints so Compose and orchestrators can supervise them, and do no work.
/// </summary>
public static class WorkerHost
{
    public static async Task RunSkeletonAsync(string[] args, string serviceName, string plannedPhase, string responsibility)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults(serviceName);
        builder.Services.AddHostedService(sp => new SkeletonNotice(
            sp.GetRequiredService<ILogger<SkeletonNotice>>(), serviceName, plannedPhase, responsibility));
        var app = builder.Build();
        app.UseServiceDefaults();
        app.MapServiceHealth();
        app.MapGet("/", () => Results.Json(new { service = serviceName, status = "skeleton", plannedPhase, responsibility }));
        await app.RunAsync();
    }

    private sealed class SkeletonNotice(ILogger<SkeletonNotice> logger, string service, string phase, string responsibility) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation(
                "{Service} is a skeleton: it performs no work until {Phase} ({Responsibility}).", service, phase, responsibility);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
