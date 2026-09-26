namespace BinanceBot.Core.Interfaces;

/// <summary>
/// Abstraction over SignalR hub so Core doesn't depend on the Api project.
/// The Api project provides a concrete implementation that wraps IHubContext.
/// </summary>
public interface INotificationHub
{
    Task SendPriceUpdateAsync(object priceUpdate);
    Task SendPredictionUpdateAsync(object prediction);
    Task SendPortfolioUpdateAsync(object portfolio);
    Task SendTradeUpdateAsync(object trade);
    Task SendPositionUpdateAsync(object? position);
    Task SendEngineStatusAsync(object status);
    Task SendNotificationAsync(string level, string message);
}
