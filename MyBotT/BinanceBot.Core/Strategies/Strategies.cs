using BinanceBot.Core.Models;
using Skender.Stock.Indicators;

namespace BinanceBot.Core.Strategies;

public interface IStrategy
{
    string Name { get; }
    TradeSignal Evaluate(List<CandleData> candles);
}

// ─────────────────────────────────────────────
//  RSI Strategy: Buy < 30, Sell > 70
// ─────────────────────────────────────────────
public class RsiStrategy : IStrategy
{
    public string Name => "RSI";

    public TradeSignal Evaluate(List<CandleData> candles)
    {
        if (candles.Count < 20)
            return new TradeSignal { Action = "HOLD", Reason = "Not enough data" };

        var quotes = candles.Select(c => new Quote
        {
            Date = c.OpenTime,
            Open = c.Open,
            High = c.High,
            Low = c.Low,
            Close = c.Close,
            Volume = c.Volume
        }).ToList();

        var rsiResults = quotes.GetRsi(14).ToList();
        var latest = rsiResults.LastOrDefault();
        if (latest?.Rsi == null)
            return new TradeSignal { Action = "HOLD", Reason = "RSI not ready" };

        var rsi = (double)latest.Rsi!.Value;
        var symbol = candles.Last().Symbol;

        if (rsi < 30)
            return new TradeSignal
            {
                Symbol = symbol,
                Action = "BUY",
                Reason = $"RSI={rsi:F1} (oversold <30)",
                Confidence = Math.Min(100, (30 - rsi) * 3 + 60)
            };

        if (rsi > 70)
            return new TradeSignal
            {
                Symbol = symbol,
                Action = "SELL",
                Reason = $"RSI={rsi:F1} (overbought >70)",
                Confidence = Math.Min(100, (rsi - 70) * 3 + 60)
            };

        return new TradeSignal
        {
            Symbol = symbol,
            Action = "HOLD",
            Reason = $"RSI={rsi:F1} (neutral zone)",
            Confidence = 40
        };
    }
}

// ─────────────────────────────────────────────
//  MACD Strategy: Signal line crossover
// ─────────────────────────────────────────────
public class MacdStrategy : IStrategy
{
    public string Name => "MACD";

    public TradeSignal Evaluate(List<CandleData> candles)
    {
        if (candles.Count < 35)
            return new TradeSignal { Action = "HOLD", Reason = "Not enough data for MACD" };

        var quotes = candles.Select(c => new Quote
        {
            Date = c.OpenTime,
            Open = c.Open,
            High = c.High,
            Low = c.Low,
            Close = c.Close,
            Volume = c.Volume
        }).ToList();

        var macdResults = quotes.GetMacd(12, 26, 9).ToList();
        var symbol = candles.Last().Symbol;

        if (macdResults.Count < 2) return new TradeSignal { Action = "HOLD" };

        var prev = macdResults[^2];
        var curr = macdResults[^1];

        if (prev.Macd == null || curr.Macd == null || prev.Signal == null || curr.Signal == null)
            return new TradeSignal { Action = "HOLD", Reason = "MACD not ready" };

        // Bullish crossover: MACD crosses above Signal
        if (prev.Macd < prev.Signal && curr.Macd > curr.Signal)
            return new TradeSignal
            {
                Symbol = symbol,
                Action = "BUY",
                Reason = $"MACD bullish crossover (MACD={curr.Macd:F4})",
                Confidence = 72
            };

        // Bearish crossover: MACD crosses below Signal
        if (prev.Macd > prev.Signal && curr.Macd < curr.Signal)
            return new TradeSignal
            {
                Symbol = symbol,
                Action = "SELL",
                Reason = $"MACD bearish crossover (MACD={curr.Macd:F4})",
                Confidence = 72
            };

        return new TradeSignal
        {
            Symbol = symbol,
            Action = "HOLD",
            Reason = "No MACD crossover detected",
            Confidence = 35
        };
    }
}

// ─────────────────────────────────────────────
//  EMA Cross Strategy: 9 EMA / 21 EMA
// ─────────────────────────────────────────────
public class EmaCrossStrategy : IStrategy
{
    public string Name => "EMA_CROSS";

    public TradeSignal Evaluate(List<CandleData> candles)
    {
        if (candles.Count < 30)
            return new TradeSignal { Action = "HOLD", Reason = "Not enough data for EMA" };

        var quotes = candles.Select(c => new Quote
        {
            Date = c.OpenTime,
            Open = c.Open,
            High = c.High,
            Low = c.Low,
            Close = c.Close,
            Volume = c.Volume
        }).ToList();

        var ema9 = quotes.GetEma(9).ToList();
        var ema21 = quotes.GetEma(21).ToList();
        var symbol = candles.Last().Symbol;

        if (ema9.Count < 2 || ema21.Count < 2) return new TradeSignal { Action = "HOLD" };

        var prevEma9 = ema9[^2].Ema;
        var currEma9 = ema9[^1].Ema;
        var prevEma21 = ema21[^2].Ema;
        var currEma21 = ema21[^1].Ema;

        if (prevEma9 == null || currEma9 == null || prevEma21 == null || currEma21 == null)
            return new TradeSignal { Action = "HOLD" };

        // Golden cross
        if (prevEma9 < prevEma21 && currEma9 > currEma21)
            return new TradeSignal
            {
                Symbol = symbol,
                Action = "BUY",
                Reason = "EMA9 crossed above EMA21 (Golden Cross)",
                Confidence = 75
            };

        // Death cross
        if (prevEma9 > prevEma21 && currEma9 < currEma21)
            return new TradeSignal
            {
                Symbol = symbol,
                Action = "SELL",
                Reason = "EMA9 crossed below EMA21 (Death Cross)",
                Confidence = 75
            };

        return new TradeSignal
        {
            Symbol = symbol,
            Action = "HOLD",
            Reason = $"EMA9={currEma9:F2} EMA21={currEma21:F2} (no cross)",
            Confidence = 30
        };
    }
}
