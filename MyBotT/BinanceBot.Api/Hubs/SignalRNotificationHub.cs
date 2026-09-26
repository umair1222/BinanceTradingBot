using BinanceBot.Core.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace BinanceBot.Api.Hubs;

/// <summary>
/// Concrete implementation of INotificationHub that wraps IHubContext{TradingHub}.
/// Registered in DI so TradingEngine (in Core) can push updates to Blazor clients
/// without depending on the Api assembly.
/// </summary>
public class SignalRNotificationHub : INotificationHub
{
    private readonly IHubContext<TradingHub> _hub;

    public SignalRNotificationHub(IHubContext<TradingHub> hub)
    {
        _hub = hub;
    }

    public Task SendPriceUpdateAsync(object priceUpdate)
        => _hub.Clients.All.SendAsync("PriceUpdate", priceUpdate);

    public Task SendPredictionUpdateAsync(object prediction)
        => _hub.Clients.All.SendAsync("PredictionUpdate", prediction);

    public Task SendPortfolioUpdateAsync(object portfolio)
        => _hub.Clients.All.SendAsync("PortfolioUpdate", portfolio);

    public Task SendTradeUpdateAsync(object trade)
        => _hub.Clients.All.SendAsync("TradeUpdate", trade);

    public Task SendPositionUpdateAsync(object? position)
        => _hub.Clients.All.SendAsync("PositionUpdate", position);

    public Task SendEngineStatusAsync(object status)
        => _hub.Clients.All.SendAsync("EngineStatusUpdate", status);

    public Task SendNotificationAsync(string level, string message)
        => _hub.Clients.All.SendAsync("Notification", new
        {
            Level = level,
            Message = message,
            Time = DateTime.UtcNow
        });
}
