using BinanceBot.Api.Hubs;
using BinanceBot.Core.Interfaces;
using BinanceBot.Core.Models;
using BinanceBot.Core.Services;
using BinanceBot.Data;
using BinanceBot.ML.Services;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// ─── Serilog ───────────────────────────────────────────────
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .WriteTo.Console()
    .WriteTo.File("logs/bot-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();

builder.Host.UseSerilog();

// ─── Configuration ─────────────────────────────────────────
builder.Services.Configure<BotSettings>(
    builder.Configuration.GetSection("BotSettings"));

// ─── Database ──────────────────────────────────────────────
builder.Services.AddDbContext<BotDbContext>(opts =>
    opts.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")
        ?? "Data Source=botdata.db"),
    ServiceLifetime.Singleton);

// ─── Core Services ─────────────────────────────────────────
builder.Services.AddSingleton<IBinanceService, BinanceService>();
builder.Services.AddSingleton<IRiskManager, RiskManager>();
builder.Services.AddSingleton<IDemoTrader, DemoTrader>();
builder.Services.AddSingleton<IPredictionService, PredictionService>();

// ─── SignalR ───────────────────────────────────────────────
builder.Services.AddSignalR();
// Register hub wrapper so Core can push without circular ref
builder.Services.AddSingleton<INotificationHub, SignalRNotificationHub>();

// ─── Trading Engine (Background Service) ──────────────────
builder.Services.AddSingleton<TradingEngine>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TradingEngine>());

// ─── Blazor Server ─────────────────────────────────────────
builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();

var app = builder.Build();

// ─── Migrate / Ensure Database ────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BotDbContext>();
    await db.Database.EnsureCreatedAsync();
}

// ─── Middleware ────────────────────────────────────────────
if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error");

app.UseStaticFiles();
app.UseRouting();

// ─── Endpoints ────────────────────────────────────────────
app.MapRazorPages();
app.MapBlazorHub();
app.MapHub<TradingHub>("/tradinghub");
app.MapFallbackToPage("/_Host");

Log.Information("🤖 Binance Trading Bot started at {Url}", "http://localhost:5000");

app.Run();
