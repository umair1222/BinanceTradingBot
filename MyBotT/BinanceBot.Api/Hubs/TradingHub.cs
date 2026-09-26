using BinanceBot.Core.Interfaces;
using BinanceBot.Core.Models;
using BinanceBot.Core.Services;
using Microsoft.AspNetCore.SignalR;

namespace BinanceBot.Api.Hubs;

public class TradingHub : Hub
{
    private readonly IBinanceService _binance;
    private readonly IDemoTrader _demoTrader;
    private readonly TradingEngine _engine;
    private readonly ILogger<TradingHub> _logger;

    public TradingHub(
        IBinanceService binance,
        IDemoTrader demoTrader,
        TradingEngine engine,
        ILogger<TradingHub> logger)
    {
        _binance = binance;
        _demoTrader = demoTrader;
        _engine = engine;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("Connected", new
        {
            Message = "Connected to Trading Bot",
            Time = DateTime.UtcNow
        });

        // Send current active position if any
        var pos = _demoTrader.GetActivePosition("BTCUSDT");
        if (pos != null)
        {
            await Clients.Caller.SendAsync("PositionUpdate", pos);
        }

        // Send current engine status
        await Clients.Caller.SendAsync("EngineStatusUpdate", _engine.GetEngineStatus());

        await base.OnConnectedAsync();
    }

    // Toggle Auto-Trading on/off
    public async Task SetAutoTrade(bool enabled)
    {
        _engine.AutoTradeEnabled = enabled;
        _logger.LogInformation("Auto-trading toggled to {Enabled}", enabled);
        await Clients.All.SendAsync("Notification", new
        {
            Level = enabled ? "INFO" : "WARN",
            Message = enabled ? "🤖 Auto-Trading ENABLED. The bot will automatically buy on low dips and sell on high peaks." : "⏸️ Auto-Trading DISABLED. Switched to manual mode.",
            Time = DateTime.UtcNow
        });
        await _engine.PushEngineStatusAsync();
    }

    // Set Min Confidence Threshold (e.g. 60, 65, 70, 75, 80)
    public async Task SetMinConfidence(double minConfidence)
    {
        _engine.MinConfidenceThreshold = minConfidence;
        _logger.LogInformation("Min confidence threshold set to {Confidence}%", minConfidence);
        await Clients.All.SendAsync("Notification", new
        {
            Level = "INFO",
            Message = $"🎯 ML Min Confidence threshold updated to {minConfidence:F0}%",
            Time = DateTime.UtcNow
        });
        await _engine.PushEngineStatusAsync();
    }

    // Set Timeframe (e.g. 1m, 3m, 5m, 15m)
    public async Task SetTimeframe(string timeframe)
    {
        _engine.Timeframe = timeframe;
        _logger.LogInformation("Trading timeframe set to {Timeframe}", timeframe);
        await Clients.All.SendAsync("Notification", new
        {
            Level = "INFO",
            Message = $"⏱️ Candle Timeframe updated to {timeframe} for faster scalping and analysis!",
            Time = DateTime.UtcNow
        });
        await _engine.PushEngineStatusAsync();
    }

    // Set Target Take Profit Percent (e.g. 1.0, 1.5, 2.0, 3.0, 4.0, 5.0)
    public async Task SetTakeProfitPercent(double tpPercent)
    {
        _engine.TakeProfitPercent = tpPercent;
        _logger.LogInformation("Target Take Profit set to +{TP}%", tpPercent);
        await Clients.All.SendAsync("Notification", new
        {
            Level = "INFO",
            Message = $"🎯 Target Take Profit set to +{tpPercent:F1}%!",
            Time = DateTime.UtcNow
        });
        await _engine.PushEngineStatusAsync();
    }

    // Set Default Trade Amount per Order (USDT)
    public async Task SetTradeAmount(decimal tradeAmount)
    {
        if (tradeAmount <= 0) return;
        _engine.TradeAmountUsdt = tradeAmount;
        _logger.LogInformation("Trade amount per order updated to ${Amount:N2} USDT", tradeAmount);
        await Clients.All.SendAsync("Notification", new
        {
            Level = "INFO",
            Message = $"💵 Order size set to ${tradeAmount:N2} USDT",
            Time = DateTime.UtcNow
        });
        await _engine.PushEngineStatusAsync();
    }

    // Client requests recent candles for chart
    public async Task<List<CandleData>> GetHistoricalCandles(string symbol, string interval, int count)
    {
        var limit = Math.Clamp(count, 20, 300);
        return await _binance.GetKlinesAsync(symbol, interval, limit);
    }

    // Client requests manual demo buy
    public async Task<bool> ExecuteManualBuy(string symbol, decimal? amountUsdt = null)
    {
        var price = await _binance.GetCurrentPriceAsync(symbol);
        if (price <= 0) return false;
        return await _demoTrader.BuyAsync(symbol, price, "Manual (Dashboard)", amountUsdt);
    }

    // Client requests manual close
    public async Task<bool> ExecuteManualClose(string symbol)
    {
        var price = await _binance.GetCurrentPriceAsync(symbol);
        if (price <= 0) return false;
        return await _demoTrader.ClosePositionAsync(symbol, price, "Manual Close (Dashboard)");
    }

    public async Task PauseBot()
    {
        _engine.Pause();
        await Clients.All.SendAsync("Notification", new
        {
            Level = "WARN",
            Message = "⏸️ Bot paused by user.",
            Time = DateTime.UtcNow
        });
    }

    public async Task ResumeBot()
    {
        _engine.Resume();
        await Clients.All.SendAsync("Notification", new
        {
            Level = "INFO",
            Message = "▶️ Bot resumed by user.",
            Time = DateTime.UtcNow
        });
    }

    // Client triggers emergency stop
    public async Task TriggerEmergencyStop()
    {
        _engine.EmergencyStop();
        await Clients.All.SendAsync("Notification", new
        {
            Level = "CRITICAL",
            Message = "🚨 Emergency Stop triggered from dashboard! All trading stopped.",
            Time = DateTime.UtcNow
        });
    }

    // Client queries wallet details
    public async Task<BinanceWalletDetail> GetWalletDetails()
    {
        return await _binance.GetWalletDetailAsync();
    }

    // Client queries top market coins (gainers & high volatility)
    public async Task<MarketHotCoins> GetTopMarketCoins(int count = 5)
    {
        return await _binance.GetTopMarketCoinsAsync(count);
    }

    // Client adds a coin to the bot's active trading rotation
    public async Task AddTradingPair(string symbol)
    {
        await _engine.AddTradingPairAsync(symbol);
        await Clients.All.SendAsync("Notification", new
        {
            Level = "INFO",
            Message = $"🚀 {symbol} added to bot's active trading rotation!",
            Time = DateTime.UtcNow
        });
    }
}
