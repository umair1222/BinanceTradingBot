namespace BinanceBot.Core.Models;

public class BotSettings
{
    public BinanceSettings Binance { get; set; } = new();
    public TradingSettings Trading { get; set; } = new();
    public RiskSettings Risk { get; set; } = new();
    public MlSettings ML { get; set; } = new();
}

public class BinanceSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public bool UseTestnet { get; set; } = true;
}

public class TradingSettings
{
    public string[] Pairs { get; set; } = ["BTCUSDT"];
    public string Mode { get; set; } = "Demo";        // Demo or Live
    public string Strategy { get; set; } = "ML";      // RSI, MACD, ML
    public int MaxOpenTrades { get; set; } = 3;
    public decimal TradeAmountUsdt { get; set; } = 5m;
    public decimal VirtualBalance { get; set; } = 10000m; // paper balance
}

public class RiskSettings
{
    public double StopLossPercent { get; set; } = 2.0;
    public double TakeProfitPercent { get; set; } = 4.0;
    public double MaxDailyLossPercent { get; set; } = 10.0;
    public double MaxDrawdownPercent { get; set; } = 20.0;
    public int MaxOpenTrades { get; set; } = 3;
}

public class MlSettings
{
    public int RetrainIntervalHours { get; set; } = 24;
    public double MinConfidenceToTrade { get; set; } = 70.0;
    public int TrainingCandlesCount { get; set; } = 1000;
}

public class CandleData
{
    public string Symbol { get; set; } = string.Empty;
    public DateTime OpenTime { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }
    public string Timeframe { get; set; } = "15m";
}

public class TradeSignal
{
    public string Symbol { get; set; } = string.Empty;
    public string Action { get; set; } = "HOLD";  // BUY, SELL, HOLD
    public string Reason { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

public class PriceUpdate
{
    public string Symbol { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public decimal Change24h { get; set; }
    public decimal Volume24h { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class PortfolioSnapshot
{
    public decimal VirtualBalance { get; set; }
    public decimal TotalPnL { get; set; }
    public decimal DailyPnL { get; set; }
    public decimal DailyPnLPercent { get; set; }
    public int TotalTrades { get; set; }
    public int WinningTrades { get; set; }
    public double WinRate { get; set; }
    public bool CircuitBreakerTripped { get; set; }
    public DateTime SnapshotAt { get; set; } = DateTime.UtcNow;
}

public class EngineStatus
{
    public bool AutoTradeEnabled { get; set; } = true;
    public bool IsPaused { get; set; }
    public double MinConfidenceThreshold { get; set; } = 70.0;
    public string Timeframe { get; set; } = "5m";
    public double TakeProfitPercent { get; set; } = 4.0;
    public double StopLossPercent { get; set; } = 2.0;
    public decimal TradeAmountUsdt { get; set; } = 10m;
    public string StatusMessage { get; set; } = string.Empty;
    public string BuyConditionSummary { get; set; } = string.Empty;
    public string SellConditionSummary { get; set; } = string.Empty;
    public DateTime? LastEvaluatedAt { get; set; }
    public DateTime? NextEvaluationAt { get; set; }
}

public class WalletAssetBalance
{
    public string Asset { get; set; } = string.Empty;
    public decimal Free { get; set; }
    public decimal Locked { get; set; }
    public decimal Total => Free + Locked;
    public decimal EstimatedUsdtValue { get; set; }
}

public class BinanceWalletDetail
{
    public bool IsConnected { get; set; }
    public bool HasValidApiKeys { get; set; }
    public string AccountType { get; set; } = "Spot";
    public bool CanTrade { get; set; }
    public decimal TotalEstimatedUsdt { get; set; }
    public List<WalletAssetBalance> Balances { get; set; } = new();
    public string StatusMessage { get; set; } = string.Empty;
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}

public class MarketCoinStats
{
    public string Symbol { get; set; } = string.Empty;
    public string BaseAsset { get; set; } = string.Empty;
    public decimal LastPrice { get; set; }
    public decimal PriceChangePercent { get; set; }
    public decimal High24h { get; set; }
    public decimal Low24h { get; set; }
    public decimal VolatilityPercent { get; set; }
    public decimal QuoteVolumeUsdt { get; set; }
}

public class MarketHotCoins
{
    public List<MarketCoinStats> TopGainers { get; set; } = new();
    public List<MarketCoinStats> HighVolatility { get; set; } = new();
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
