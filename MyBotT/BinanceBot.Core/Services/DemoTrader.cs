using BinanceBot.Core.Interfaces;
using BinanceBot.Core.Models;
using BinanceBot.Data;
using BinanceBot.Data.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;

namespace BinanceBot.Core.Services;

// ─────────────────────────────────────────────
//  Virtual wallet for paper / demo trading
// ─────────────────────────────────────────────
public class VirtualWallet
{
    private decimal _balance;
    private readonly Dictionary<string, decimal> _holdings = new();

    public VirtualWallet(decimal startBalance) => _balance = startBalance;

    public decimal Balance => _balance;
    public IReadOnlyDictionary<string, decimal> Holdings => _holdings;

    public bool Buy(string symbol, decimal quantity, decimal price)
    {
        var cost = quantity * price;
        if (cost > _balance) return false;
        _balance -= cost;
        _holdings[symbol] = _holdings.GetValueOrDefault(symbol) + quantity;
        return true;
    }

    public bool Sell(string symbol, decimal quantity, decimal price)
    {
        if (!_holdings.TryGetValue(symbol, out var held) || held < quantity) return false;
        _balance += quantity * price;
        _holdings[symbol] = held - quantity;
        if (_holdings[symbol] <= 0) _holdings.Remove(symbol);
        return true;
    }

    public decimal GetHolding(string symbol) => _holdings.GetValueOrDefault(symbol);
}

// ─────────────────────────────────────────────
//  Demo (Paper) Trader Interface
// ─────────────────────────────────────────────
public interface IDemoTrader
{
    Task<bool> BuyAsync(string symbol, decimal priceAtSignal, string strategy, decimal? amountUsdt = null);
    Task<bool> SellAsync(string symbol, decimal priceAtSignal, string strategy);
    Task<bool> CheckExitTriggersAsync(string symbol, decimal currentPrice);
    Task<bool> ClosePositionAsync(string symbol, decimal exitPrice, string exitReason);
    ActivePosition? GetActivePosition(string symbol);
    PortfolioSnapshot GetPortfolioSnapshot();
    VirtualWallet Wallet { get; }
    decimal TradeAmountUsdt { get; set; }
    double TakeProfitPercent { get; set; }
    double StopLossPercent { get; set; }
}

public class DemoTrader : IDemoTrader
{
    private readonly VirtualWallet _wallet;
    private readonly BotSettings _settings;
    private readonly BotDbContext _db;
    private readonly ILogger<DemoTrader> _logger;
    private readonly IRiskManager _riskManager;
    private readonly INotificationHub _hub;

    private readonly ConcurrentDictionary<string, ActivePosition> _activePositions = new();

    private decimal _startBalance;
    private int _totalTrades;
    private int _winningTrades;
    private decimal _totalPnL;
    private decimal _dailyPnL;

    private decimal _tradeAmountUsdt = 10m;
    private double _takeProfitPercent;
    private double _stopLossPercent;

    public decimal TradeAmountUsdt
    {
        get => _tradeAmountUsdt;
        set => _tradeAmountUsdt = value > 0 ? value : 10m;
    }

    public double TakeProfitPercent
    {
        get => _takeProfitPercent;
        set => _takeProfitPercent = value > 0 ? value : 4.0;
    }

    public double StopLossPercent
    {
        get => _stopLossPercent;
        set => _stopLossPercent = value > 0 ? value : 2.0;
    }

    public VirtualWallet Wallet => _wallet;

    public DemoTrader(
        IOptions<BotSettings> settings,
        BotDbContext db,
        ILogger<DemoTrader> logger,
        IRiskManager riskManager,
        INotificationHub hub)
    {
        _settings = settings.Value;
        _db = db;
        _logger = logger;
        _riskManager = riskManager;
        _hub = hub;
        _startBalance = _settings.Trading.VirtualBalance;
        _wallet = new VirtualWallet(_startBalance);
        _tradeAmountUsdt = _settings.Trading.TradeAmountUsdt > 0 ? _settings.Trading.TradeAmountUsdt : 10m;
        _takeProfitPercent = _settings.Risk.TakeProfitPercent > 0 ? _settings.Risk.TakeProfitPercent : 4.0;
        _stopLossPercent = _settings.Risk.StopLossPercent > 0 ? _settings.Risk.StopLossPercent : 2.0;
    }

    public ActivePosition? GetActivePosition(string symbol)
    {
        _activePositions.TryGetValue(symbol, out var pos);
        return pos;
    }

    public async Task<bool> BuyAsync(string symbol, decimal priceAtSignal, string strategy, decimal? amountUsdt = null)
    {
        // Don't duplicate buy if already in open position
        if (_activePositions.ContainsKey(symbol))
        {
            _logger.LogInformation("[DEMO] Already have active position for {Symbol} — skipping duplicate BUY.", symbol);
            return false;
        }

        var tradeAmount = amountUsdt.HasValue && amountUsdt.Value > 0 ? amountUsdt.Value : _tradeAmountUsdt;

        if (!_riskManager.CanTrade(symbol, tradeAmount))
        {
            _logger.LogWarning("[DEMO] Risk check failed — BUY blocked for {Symbol}", symbol);
            return false;
        }

        var quantity = Math.Round(tradeAmount / priceAtSignal, 6);
        if (!_wallet.Buy(symbol, quantity, priceAtSignal))
        {
            _logger.LogWarning("[DEMO] Insufficient virtual balance to BUY {Symbol}", symbol);
            return false;
        }

        var tpPercent = (decimal)_takeProfitPercent;
        var slPercent = (decimal)_stopLossPercent;
        var precision = priceAtSignal >= 100m ? 2 : (priceAtSignal >= 1m ? 4 : (priceAtSignal >= 0.001m ? 6 : 8));
        var tpPrice = Math.Round(priceAtSignal * (1 + tpPercent / 100m), precision);
        var slPrice = Math.Round(priceAtSignal * (1 - slPercent / 100m), precision);

        var position = new ActivePosition
        {
            Symbol = symbol,
            Side = "BUY",
            EntryPrice = priceAtSignal,
            CurrentPrice = priceAtSignal,
            Quantity = quantity,
            TradeAmount = tradeAmount,
            TakeProfitPrice = tpPrice,
            StopLossPrice = slPrice,
            UnrealizedPnL = 0,
            UnrealizedPnLPercent = 0,
            EnteredAt = DateTime.UtcNow,
            Strategy = strategy,
            Mode = "Demo"
        };
        _activePositions[symbol] = position;

        var trade = new Trade
        {
            Symbol = symbol,
            Side = "BUY",
            Price = priceAtSignal,
            Quantity = quantity,
            Total = tradeAmount,
            Fee = tradeAmount * 0.001m,
            Mode = "Demo",
            Strategy = strategy,
            Status = "FILLED",
            ExecutedAt = DateTime.UtcNow
        };

        _db.Trades.Add(trade);
        await _db.SaveChangesAsync();
        _totalTrades++;

        _logger.LogInformation("[DEMO] BUY {Symbol} qty={Qty} @ ${Price:N2} | TP: ${TP:N2} | SL: ${SL:N2} | Balance: ${Bal:N2}",
            symbol, quantity, priceAtSignal, tpPrice, slPrice, _wallet.Balance);

        // SignalR broadcasts
        await _hub.SendTradeUpdateAsync(trade);
        await _hub.SendPositionUpdateAsync(position);
        await _hub.SendPortfolioUpdateAsync(GetPortfolioSnapshot());
        await _hub.SendNotificationAsync("INFO",
            $"🚀 [DEMO BUY] {symbol} @ ${priceAtSignal:N2} | TP: ${tpPrice:N2} (+{tpPercent}%) | SL: ${slPrice:N2} (-{slPercent}%)");

        return true;
    }

    public async Task<bool> CheckExitTriggersAsync(string symbol, decimal currentPrice)
    {
        if (!_activePositions.TryGetValue(symbol, out var pos)) return false;

        pos.CurrentPrice = currentPrice;
        pos.UnrealizedPnL = (currentPrice - pos.EntryPrice) * pos.Quantity;
        pos.UnrealizedPnLPercent = pos.EntryPrice > 0 ? ((currentPrice - pos.EntryPrice) / pos.EntryPrice) * 100m : 0;

        // Take Profit reached?
        if (currentPrice >= pos.TakeProfitPrice)
        {
            _logger.LogInformation("🎯 [DEMO] Take Profit reached for {Symbol} @ ${Price:N2} (Target: ${TP:N2})",
                symbol, currentPrice, pos.TakeProfitPrice);
            return await ClosePositionAsync(symbol, currentPrice, "Take Profit 🎯");
        }

        // Stop Loss reached?
        if (currentPrice <= pos.StopLossPrice)
        {
            _logger.LogWarning("🛑 [DEMO] Stop Loss reached for {Symbol} @ ${Price:N2} (Stop: ${SL:N2})",
                symbol, currentPrice, pos.StopLossPrice);
            return await ClosePositionAsync(symbol, currentPrice, "Stop Loss 🛑");
        }

        // Broadcast updated unrealized P&L
        await _hub.SendPositionUpdateAsync(pos);
        return false;
    }

    public async Task<bool> ClosePositionAsync(string symbol, decimal exitPrice, string exitReason)
    {
        if (!_activePositions.TryRemove(symbol, out var pos))
        {
            return await SellAsync(symbol, exitPrice, exitReason);
        }

        var holding = _wallet.GetHolding(symbol);
        var qtyToSell = holding > 0 ? holding : pos.Quantity;

        var pnl = (exitPrice - pos.EntryPrice) * qtyToSell;
        var pnlPercent = pos.EntryPrice > 0 ? ((exitPrice - pos.EntryPrice) / pos.EntryPrice) * 100m : 0;

        if (holding > 0)
        {
            _wallet.Sell(symbol, holding, exitPrice);
        }

        _riskManager.RecordTrade(pnl);
        _totalPnL += pnl;
        _dailyPnL += pnl;
        if (pnl > 0) _winningTrades++;

        var trade = new Trade
        {
            Symbol = symbol,
            Side = "SELL",
            Price = exitPrice,
            Quantity = qtyToSell,
            Total = qtyToSell * exitPrice,
            Fee = qtyToSell * exitPrice * 0.001m,
            PnL = pnl,
            Mode = "Demo",
            Strategy = exitReason,
            Status = "FILLED",
            ExecutedAt = DateTime.UtcNow
        };

        _db.Trades.Add(trade);
        await _db.SaveChangesAsync();
        _totalTrades++;

        _logger.LogInformation("[DEMO] CLOSED {Symbol} @ ${Price:N2} | Reason: {Reason} | PnL: ${PnL:N2} ({Pct:F2}%) | Balance: ${Bal:N2}",
            symbol, exitPrice, exitReason, pnl, pnlPercent, _wallet.Balance);

        // Broadcast to clients
        await _hub.SendPositionUpdateAsync(null);
        await _hub.SendTradeUpdateAsync(trade);
        await _hub.SendPortfolioUpdateAsync(GetPortfolioSnapshot());

        var notifLevel = pnl >= 0 ? "INFO" : "WARN";
        var prefix = pnl >= 0 ? "✅" : "⚠️";
        await _hub.SendNotificationAsync(notifLevel,
            $"{prefix} [DEMO EXIT] {symbol} @ ${exitPrice:N2} ({exitReason}) | P&L: {(pnl >= 0 ? "+" : "")}${pnl:N2} ({pnlPercent:F2}%)");

        return true;
    }

    public async Task<bool> SellAsync(string symbol, decimal priceAtSignal, string strategy)
    {
        return await ClosePositionAsync(symbol, priceAtSignal, strategy);
    }

    public PortfolioSnapshot GetPortfolioSnapshot() => new()
    {
        VirtualBalance = _wallet.Balance,
        TotalPnL = _totalPnL,
        DailyPnL = _dailyPnL,
        DailyPnLPercent = _startBalance > 0 ? (_dailyPnL / _startBalance) * 100 : 0,
        TotalTrades = _totalTrades,
        WinningTrades = _winningTrades,
        WinRate = _totalTrades > 0 ? (double)_winningTrades / _totalTrades * 100 : 0,
        CircuitBreakerTripped = _riskManager.IsCircuitBreakerTripped
    };
}
