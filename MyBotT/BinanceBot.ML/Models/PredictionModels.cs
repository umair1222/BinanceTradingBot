using Microsoft.ML.Data;

namespace BinanceBot.ML.Models;

// Input features fed into ML model
public class PricePredictionInput
{
    // NOTE: Do NOT use [LoadColumn] when building from in-memory objects.
    // [LoadColumn] is only needed when loading from a CSV file.
    public float Rsi { get; set; }
    public float Macd { get; set; }
    public float MacdSignal { get; set; }
    public float MacdHistogram { get; set; }
    public float Ema9 { get; set; }
    public float Ema21 { get; set; }
    public float BbUpper { get; set; }
    public float BbLower { get; set; }
    public float BbWidth { get; set; }
    public float Atr { get; set; }
    public float VolumeChange { get; set; }
    public float PriceChange1h { get; set; }
    public float PriceChange4h { get; set; }

    // Label: true = price going UP next candle, false = DOWN
    public bool Label { get; set; }
}

// Output from ML.NET binary classification model
// For binary classifiers (FastTree, SDCA etc):
//   - PredictedLabel → bool
//   - Score          → single float (raw margin, NOT float[])
//   - Probability    → calibrated float 0.0–1.0 (requires calibrator in pipeline)
public class PricePredictionOutput
{
    [ColumnName("PredictedLabel")]
    public bool PredictedDirection { get; set; }

    [ColumnName("Score")]
    public float Score { get; set; }         // ← MUST be float, not float[]

    [ColumnName("Probability")]
    public float Probability { get; set; }   // 0.0 – 1.0
}

// Final user-facing prediction result shown on dashboard
public class PredictionResult
{
    public string Symbol { get; set; } = string.Empty;
    public string Direction { get; set; } = "NEUTRAL";   // UP, DOWN, NEUTRAL
    public float Confidence { get; set; }                 // 0 – 100
    public string RiskLevel { get; set; } = "MEDIUM";    // LOW, MEDIUM, HIGH
    public float AtrValue { get; set; }
    public float RsiValue { get; set; }
    public string Reasoning { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}
