using System.ComponentModel.DataAnnotations;

namespace BinanceBot.Data.Models;

public class Trade
{
    public int Id { get; set; }

    [Required]
    public string Symbol { get; set; } = string.Empty;

    [Required]
    public string Side { get; set; } = string.Empty; // BUY or SELL

    public decimal Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Total { get; set; }
    public decimal Fee { get; set; }
    public decimal PnL { get; set; }

    public string OrderType { get; set; } = "MARKET"; // MARKET, LIMIT
    public string Mode { get; set; } = "Demo";         // Demo or Live
    public string Status { get; set; } = "FILLED";     // FILLED, CANCELLED, PENDING
    public string? OrderId { get; set; }
    public string? Strategy { get; set; }

    public DateTime ExecutedAt { get; set; } = DateTime.UtcNow;
}

public class Position
{
    public int Id { get; set; }

    [Required]
    public string Symbol { get; set; } = string.Empty;

    public string Side { get; set; } = "LONG";  // LONG or SHORT
    public decimal EntryPrice { get; set; }
    public decimal Quantity { get; set; }
    public decimal CurrentPrice { get; set; }
    public decimal UnrealizedPnL { get; set; }
    public decimal StopLossPrice { get; set; }
    public decimal TakeProfitPrice { get; set; }
    public string Mode { get; set; } = "Demo";
    public bool IsOpen { get; set; } = true;
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
}

public class Prediction
{
    public int Id { get; set; }

    [Required]
    public string Symbol { get; set; } = string.Empty;

    public string Direction { get; set; } = "NEUTRAL"; // UP, DOWN, NEUTRAL
    public float Confidence { get; set; }               // 0.0 – 100.0
    public string RiskLevel { get; set; } = "MEDIUM";  // LOW, MEDIUM, HIGH
    public float Atr { get; set; }
    public float Rsi { get; set; }
    public float MacdSignal { get; set; }
    public string Timeframe { get; set; } = "15m";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class BotLog
{
    public int Id { get; set; }
    public string Level { get; set; } = "INFO";  // INFO, WARN, ERROR
    public string Message { get; set; } = string.Empty;
    public string? Source { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}
