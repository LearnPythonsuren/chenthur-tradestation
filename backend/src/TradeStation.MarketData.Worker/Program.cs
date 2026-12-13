using TradeStation.Application.Abstractions;
using TradeStation.Infrastructure;
using TradeStation.Infrastructure.MarketData;
using TradeStation.Infrastructure.Persistence;
using TradeStation.ServiceDefaults;

const string ServiceName = "tradestation-marketdata-worker";

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults(ServiceName);

// No user or tenant: the supervisor reads across tenants explicitly, and nothing else can.
builder.Services.AddScoped<IRequestContext, SystemRequestContext>();
builder.Services.AddInfrastructureCore(builder.Configuration);
builder.Services.AddHostedService(sp => sp.GetRequiredService<ConnectionSupervisor>());
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres", tags: [ServiceDefaultsExtensions.ReadyTag]);

var app = builder.Build();

// Fail fast on missing or malformed key material instead of at the first session.
_ = app.Services.GetRequiredService<ISecretProtector>();

app.UseServiceDefaults();
app.MapServiceHealth();
app.MapGet("/", (ConnectionSupervisor supervisor) => Results.Json(new { service = ServiceName, status = "running", sessions = supervisor.RunningSessions }));
await app.RunAsync();
