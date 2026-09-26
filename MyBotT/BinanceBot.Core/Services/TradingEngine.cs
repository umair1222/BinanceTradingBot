using BinanceBot.Core.Interfaces;
using BinanceBot.Core.Models;
using BinanceBot.Core.Strategies;
using BinanceBot.Data;
using BinanceBot.Data.Models;
using BinanceBot.ML.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BinanceBot.Core.Services;

public class TradingEngine : BackgroundService
{
    private readonly IBinanceService _binance;
    private readonly IDemoTrader _demoTrader;
    private readonly IRiskManager _riskManager;
    private readonly IPredictionService _predictionService;
    private readonly BotSettings _settings;
    private readonly ILogger<TradingEngine> _logger;
    private readonly INotificationHub _hub;
    private readonly BotDbContext _db;

    private readonly Dictionary<string, decimal> _lastPrices = new();
    private bool _isPaused;
    private bool _autoTradeEnabled = true;
    private double _minConfidenceThreshold;
    private DateTime? _lastEvaluatedAt;
    private DateTime? _nextEvaluationAt;
    private string _statusMessage = "Engine starting up...";

    public bool IsRunning { get; private set; }
    public bool IsPaused => _isPaused;

    public bool AutoTradeEnabled
    {
        get => _autoTradeEnabled;
        set
        {
            _autoTradeEnabled = value;
            _statusMessage = _autoTradeEnabled ? "Auto-Trading ENABLED" : "Auto-Trading DISABLED (Manual Mode)";
            _ = PushEngineStatusAsync();
        }
    }

    public double MinConfidenceThreshold
    {
        get => _minConfidenceThreshold;
        set
        {
            _minConfidenceThreshold = value;
            _ = PushEngineStatusAsync();
        }
    }

    private string _timeframe = "5m";
    public string Timeframe
    {
        get => _timeframe;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            _timeframe = value.Trim().ToLowerInvariant();
            _logger.LogInformation("Trading timeframe set to {Timeframe}", _timeframe);
            _ = PushEngineStatusAsync();
        }
    }

    public double TakeProfitPercent
    {
        get => _demoTrader.TakeProfitPercent;
        set
        {
            _demoTrader.TakeProfitPercent = value;
            _ = PushEngineStatusAsync();
        }
    }

    public double StopLossPercent
    {
        get => _demoTrader.StopLossPercent;
        set
        {
            _demoTrader.StopLossPercent = value;
            _ = PushEngineStatusAsync();
        }
    }

    public decimal TradeAmountUsdt
    {
        get => _demoTrader.TradeAmountUsdt;
        set
        {
            _demoTrader.TradeAmountUsdt = value;
            _ = PushEngineStatusAsync();
        }
    }

    public IReadOnlyList<string> ActivePairs => _settings.Trading.Pairs;

    public async Task AddTradingPairAsync(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol)) return;
        symbol = symbol.Trim().ToUpperInvariant();
        if (!_settings.Trading.Pairs.Contains(symbol))
        {
            var list = _settings.Trading.Pairs.ToList();
            list.Add(symbol);
            _settings.Trading.Pairs = list.ToArray();
            _logger.LogInformation("Added {Symbol} to active trading pairs", symbol);

            await _binance.StartPriceFeedAsync([symbol], CancellationToken.None);
        }
    }

    public TradingEngine(
        IBinanceService binance,
        IDemoTrader demoTrader,
        IRiskManager riskManager,
        IPredictionService predictionService,
        IOptions<BotSettings> settings,
        ILogger<TradingEngine> logger,
        INotificationHub hub,
        BotDbContext db)
    {
        _binance = binance;
        _demoTrader = demoTrader;
        _riskManager = riskManager;
        _predictionService = predictionService;
        _settings = settings.Value;
        _logger = logger;
        _hub = hub;
        _db = db;
        _minConfidenceThreshold = _settings.ML.MinConfidenceToTrade > 0 ? _settings.ML.MinConfidenceToTrade : 70.0;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("🤖 Trading Engine starting — Mode: {Mode}", _settings.Trading.Mode);
        IsRunning = true;

        // Subscribe to real-time price events
        _binance.PriceUpdated += OnPriceUpdated;
        await _binance.StartPriceFeedAsync(_settings.Trading.Pairs, stoppingToken);

        // Train ML model on startup in background
        _ = Task.Run(async () => await TrainModelAsync(), stoppingToken);

        // Initial evaluation after 2 seconds
        await Task.Delay(2000, stoppingToken);
        _nextEvaluationAt = DateTime.UtcNow.AddSeconds(15);
        foreach (var symbol in _settings.Trading.Pairs)
        {
            try { await EvaluateAndTradeAsync(symbol); }
            catch (Exception ex) { _logger.LogWarning("Initial evaluation error on {Symbol}: {Msg}", symbol, ex.Message); }
        }
        await PushEngineStatusAsync();

        // Main evaluation loop: scales dynamically based on timeframe (e.g. 5s for 1m, 15s for 5m)
        while (!stoppingToken.IsCancellationRequested)
        {
            var intervalSec = _timeframe switch
            {
                "1m" => 5,
                "3m" => 10,
                "5m" => 15,
                _ => 30
            };

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSec), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            _lastEvaluatedAt = DateTime.UtcNow;
            _nextEvaluationAt = DateTime.UtcNow.AddSeconds(intervalSec);

            if (_isPaused || _riskManager.IsCircuitBreakerTripped)
            {
                _statusMessage = _isPaused ? "Bot paused by user." : "Circuit breaker tripped — trading halted.";
                await PushEngineStatusAsync();
                continue;
            }

            foreach (var symbol in _settings.Trading.Pairs)
            {
                try
                {
                    await EvaluateAndTradeAsync(symbol);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error evaluating {Symbol}", symbol);
                    await _hub.SendNotificationAsync("ERROR", $"Error evaluating {symbol}: {ex.Message}");
                    await LogToBotAsync("ERROR", $"Error on {symbol}: {ex.Message}", "TradingEngine");
                }
            }

            // Push portfolio snapshot to dashboard
            var snapshot = _demoTrader.GetPortfolioSnapshot();
            await _hub.SendPortfolioUpdateAsync(snapshot);
            await PushEngineStatusAsync();
        }

        IsRunning = false;
        await _binance.StopPriceFeedAsync();
        _logger.LogInformation("Trading Engine stopped.");
    }

    private async Task EvaluateAndTradeAsync(string symbol)
    {
        var candles = await _binance.GetKlinesAsync(symbol, _timeframe, 100);
        if (candles.Count < 35) return;

        // Run ML prediction
        var candleTuples = candles.Select(c => (c.OpenTime, c.Open, c.High, c.Low, c.Close, c.Volume)).ToList();
        var prediction = _predictionService.Predict(candleTuples, symbol);

        // Persist prediction to database
        _db.Predictions.Add(new Prediction
        {
            Symbol = symbol,
            Direction = prediction.Direction,
            Confidence = prediction.Confidence,
            RiskLevel = prediction.RiskLevel,
            Atr = prediction.AtrValue,
            Rsi = prediction.RsiValue,
            Timeframe = _timeframe,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        // Push prediction update to clients
        await _hub.SendPredictionUpdateAsync(prediction);

        var currentPrice = _lastPrices.GetValueOrDefault(symbol);
        if (currentPrice <= 0)
        {
            currentPrice = candles.Last().Close;
            _lastPrices[symbol] = currentPrice;
        }

        // Active position state
        var activePos = _demoTrader.GetActivePosition(symbol);

        // Strategy checks: "Buy on Low, Sell on High"
        bool isConfident = prediction.Confidence >= (float)_minConfidenceThreshold;
        bool isUp = prediction.Direction == "UP";
        bool isDipOrHealthy = prediction.RsiValue <= 58.0; // Buy low: not overbought

        if (_settings.Trading.Mode == "Demo")
        {
            if (activePos == null)
            {
                if (!_autoTradeEnabled)
                {
                    _statusMessage = $"Auto-Trading is OFF. ML: {prediction.Direction} {prediction.Confidence:F0}% | RSI: {prediction.RsiValue:F1}";
                }
                else if (_riskManager.IsCircuitBreakerTripped)
                {
                    _statusMessage = "Risk limit reached. Auto-trade blocked.";
                }
                else if (isUp && isConfident)
                {
                    if (isDipOrHealthy)
                    {
                        // Conditions met: BUY ON LOW
                        _logger.LogInformation("[AUTO TRADE] Buying {Symbol} on low dip @ ${Price:N2} (ML {Conf:F0}%, RSI {Rsi:F1})",
                            symbol, currentPrice, prediction.Confidence, prediction.RsiValue);

                        await _demoTrader.BuyAsync(symbol, currentPrice,
                            $"Auto ML Buy ({prediction.Confidence:F0}% Conf, RSI {prediction.RsiValue:F0})");

                        _statusMessage = $"🚀 Auto-bought {symbol} on low @ ${currentPrice:N2} (Conf: {prediction.Confidence:F0}%, RSI: {prediction.RsiValue:F1})";
                    }
                    else
                    {
                        // Signal is UP, but price is already high/overbought -> wait for dip!
                        _statusMessage = $"⚠️ [Dip Wait] ML says UP ({prediction.Confidence:F0}%), but RSI is {prediction.RsiValue:F1} (high). Waiting for a dip to buy low!";
                        _logger.LogInformation("[AUTO TRADE] Skipped buy for {Symbol}: RSI {Rsi:F1} is high. Waiting to buy low.",
                            symbol, prediction.RsiValue);
                    }
                }
                else
                {
                    _statusMessage = $"Scanning... Direction: {prediction.Direction} ({prediction.Confidence:F0}% vs {_minConfidenceThreshold:F0}% required) | RSI: {prediction.RsiValue:F1}";
                }
            }
            else
            {
                // In active trade: "Sell on High"
                // Note: Take Profit (+4%) and Stop Loss (-2%) are already executed tick-by-tick in OnPriceUpdated.
                // Here we also check for high overbought peak or ML bearish reversal.
                if (prediction.RsiValue >= 72.0)
                {
                    _logger.LogInformation("[AUTO TRADE] Selling {Symbol} on high peak: RSI {Rsi:F1} overbought", symbol, prediction.RsiValue);
                    await _demoTrader.ClosePositionAsync(symbol, currentPrice, $"Sell on High (Overbought Peak RSI {prediction.RsiValue:F1})");
                    _statusMessage = $"🎯 Sold {symbol} on high peak @ ${currentPrice:N2} (RSI: {prediction.RsiValue:F1})";
                }
                else if (prediction.Direction == "DOWN" && isConfident)
                {
                    _logger.LogInformation("[AUTO TRADE] Selling {Symbol} on ML bearish reversal ({Conf:F0}%)", symbol, prediction.Confidence);
                    await _demoTrader.ClosePositionAsync(symbol, currentPrice, $"Sell on Reversal (ML DOWN {prediction.Confidence:F0}%)");
                    _statusMessage = $"🔻 Sold {symbol} on bearish reversal @ ${currentPrice:N2}";
                }
                else
                {
                    _statusMessage = $"Holding {activePos.Side} @ ${activePos.EntryPrice:N2} | PnL: {(activePos.UnrealizedPnL >= 0 ? "+" : "")}${activePos.UnrealizedPnL:N2} | TP: ${activePos.TakeProfitPrice:N2} | SL: ${activePos.StopLossPrice:N2}";
                }
            }
        }
    }

    private void OnPriceUpdated(object? sender, PriceUpdate e)
    {
        _lastPrices[e.Symbol] = e.Price;
        _ = _hub.SendPriceUpdateAsync(e);

        if (_settings.Trading.Mode == "Demo")
        {
            // Evaluate TP/SL on every price tick
            _ = _demoTrader.CheckExitTriggersAsync(e.Symbol, e.Price);
        }
    }

    private async Task TrainModelAsync()
    {
        try
        {
            _logger.LogInformation("Fetching historical data for ML training...");
            var symbol = _settings.Trading.Pairs.First();
            var candles = await _binance.GetKlinesAsync(symbol, "15m", _settings.ML.TrainingCandlesCount);
            if (candles.Count > 50)
            {
                var tuples = candles.Select(c => (c.OpenTime, c.Open, c.High, c.Low, c.Close, c.Volume)).ToList();
                await _predictionService.TrainModelAsync(tuples);
                await _hub.SendNotificationAsync("INFO", $"ML model trained with {candles.Count} candles ✓");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ML training failed");
            await _hub.SendNotificationAsync("WARN", $"ML training failed — using rule-based fallback: {ex.Message}");
        }
    }

    public EngineStatus GetEngineStatus() => new()
    {
        AutoTradeEnabled = _autoTradeEnabled,
        IsPaused = _isPaused,
        MinConfidenceThreshold = _minConfidenceThreshold,
        Timeframe = _timeframe,
        TakeProfitPercent = _demoTrader.TakeProfitPercent,
        StopLossPercent = _demoTrader.StopLossPercent,
        TradeAmountUsdt = _demoTrader.TradeAmountUsdt,
        StatusMessage = _statusMessage,
        BuyConditionSummary = $"Buy Low: Direction UP + Conf >= {_minConfidenceThreshold:F0}% + RSI <= 58 ({_timeframe})",
        SellConditionSummary = $"Sell High: Target TP +{_demoTrader.TakeProfitPercent:F1}% OR Peak RSI > 72 OR ML Reversal DOWN",
        LastEvaluatedAt = _lastEvaluatedAt,
        NextEvaluationAt = _nextEvaluationAt
    };

    public Task PushEngineStatusAsync() => _hub.SendEngineStatusAsync(GetEngineStatus());

    public void Pause()
    {
        _isPaused = true;
        _logger.LogWarning("Bot PAUSED.");
        _ = PushEngineStatusAsync();
    }

    public void Resume()
    {
        _isPaused = false;
        _logger.LogInformation("Bot RESUMED.");
        _ = PushEngineStatusAsync();
    }

    public void EmergencyStop()
    {
        _riskManager.TriggerEmergencyStop();
        _isPaused = true;
        _ = PushEngineStatusAsync();
    }

    private async Task LogToBotAsync(string level, string message, string source)
    {
        _db.BotLogs.Add(new BotLog { Level = level, Message = message, Source = source });
        await _db.SaveChangesAsync();
    }
}
