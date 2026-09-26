using BinanceBot.ML.Models;
using Microsoft.Extensions.Logging;
using Microsoft.ML;
using Microsoft.ML.Calibrators;
using Microsoft.ML.Trainers.FastTree;
using Skender.Stock.Indicators;

namespace BinanceBot.ML.Services;

public interface IPredictionService
{
    PredictionResult Predict(
        List<(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume)> candles,
        string symbol);

    Task TrainModelAsync(
        List<(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume)> candles);

    bool IsModelTrained { get; }
}

public class PredictionService : IPredictionService
{
    private readonly MLContext _mlContext;
    private readonly ILogger<PredictionService> _logger;
    private readonly string _modelPath;

    // Use a lock to ensure thread-safe access to the prediction engine
    private readonly object _modelLock = new();
    private ITransformer? _trainedModel;
    private PredictionEngine<PricePredictionInput, PricePredictionOutput>? _predEngine;

    public bool IsModelTrained => _trainedModel != null;

    public PredictionService(ILogger<PredictionService> logger)
    {
        _logger = logger;
        _mlContext = new MLContext(seed: 42);
        _modelPath = Path.Combine(AppContext.BaseDirectory, "mlnet_model.zip");

        // Try to load a previously saved model
        TryLoadExistingModel();
    }

    private void TryLoadExistingModel()
    {
        if (!File.Exists(_modelPath)) return;

        try
        {
            var loadedModel = _mlContext.Model.Load(_modelPath, out var schema);

            // Validate schema before creating the prediction engine
            var testEngine = _mlContext.Model
                .CreatePredictionEngine<PricePredictionInput, PricePredictionOutput>(loadedModel);

            lock (_modelLock)
            {
                _trainedModel = loadedModel;
                _predEngine = testEngine;
            }

            _logger.LogInformation("✅ Loaded saved ML model from {Path}", _modelPath);
        }
        catch (Exception ex)
        {
            // Model file is stale / schema changed — delete it so we retrain fresh
            _logger.LogWarning("Saved model incompatible ({Msg}). Deleting to retrain.", ex.Message);
            try { File.Delete(_modelPath); } catch { /* ignore */ }
        }
    }

    public async Task TrainModelAsync(
        List<(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume)> candles)
    {
        _logger.LogInformation("🤖 Training ML model with {Count} candles...", candles.Count);

        await Task.Run(() =>
        {
            try
            {
                var features = BuildFeatures(candles);
                if (features.Count < 50)
                {
                    _logger.LogWarning("Not enough samples to train ({Count}). Need at least 50.", features.Count);
                    return;
                }

                var dataView = _mlContext.Data.LoadFromEnumerable(features);

                // Pipeline:
                // 1. Concatenate all numeric features into a single "Features" vector
                // 2. FastTree binary classifier (outputs Score)
                // 3. PlattCalibrator appends Probability column from Score
                var pipeline =
                    _mlContext.Transforms.Concatenate("Features",
                        nameof(PricePredictionInput.Rsi),
                        nameof(PricePredictionInput.Macd),
                        nameof(PricePredictionInput.MacdSignal),
                        nameof(PricePredictionInput.MacdHistogram),
                        nameof(PricePredictionInput.Ema9),
                        nameof(PricePredictionInput.Ema21),
                        nameof(PricePredictionInput.BbWidth),
                        nameof(PricePredictionInput.Atr),
                        nameof(PricePredictionInput.VolumeChange),
                        nameof(PricePredictionInput.PriceChange1h),
                        nameof(PricePredictionInput.PriceChange4h))
                    .Append(_mlContext.BinaryClassification.Trainers.FastTree(
                        labelColumnName: "Label",
                        featureColumnName: "Features",
                        numberOfLeaves: 20,
                        numberOfTrees: 100,
                        minimumExampleCountPerLeaf: 10));
                // FastTree already includes Platt calibration by default →
                // it outputs PredictedLabel, Score (float), and Probability (float).

                // Cross-validate to measure accuracy
                _logger.LogInformation("Running 3-fold cross-validation...");
                var cvResults = _mlContext.BinaryClassification.CrossValidate(
                    dataView, pipeline, numberOfFolds: 3, labelColumnName: "Label");
                var avgAccuracy = cvResults.Average(r => r.Metrics.Accuracy);
                _logger.LogInformation("📊 CV Accuracy: {Accuracy:P2}", avgAccuracy);

                // Fit on full dataset
                var fittedModel = pipeline.Fit(dataView);

                // Create prediction engine (this is what was failing before)
                var newEngine = _mlContext.Model
                    .CreatePredictionEngine<PricePredictionInput, PricePredictionOutput>(fittedModel);

                // Swap in the new model thread-safely
                lock (_modelLock)
                {
                    _predEngine?.Dispose();
                    _trainedModel = fittedModel;
                    _predEngine = newEngine;
                }

                // Save for next startup
                _mlContext.Model.Save(fittedModel, dataView.Schema, _modelPath);
                _logger.LogInformation("✅ Model trained & saved. Accuracy={Accuracy:P2}", avgAccuracy);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ ML model training failed");
            }
        });
    }

    public PredictionResult Predict(
        List<(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume)> candles,
        string symbol)
    {
        var features = BuildFeatures(candles);
        if (features.Count == 0)
        {
            return new PredictionResult
            {
                Symbol = symbol,
                Direction = "NEUTRAL",
                Confidence = 0,
                RiskLevel = "HIGH",
                Reasoning = "Not enough candle data for prediction"
            };
        }

        var latest = features.Last();

        // Derive risk level from ATR (Average True Range = volatility measure)
        var riskLevel = latest.Atr switch
        {
            < 200 => "LOW",
            < 500 => "MEDIUM",
            _     => "HIGH"
        };

        // Use ML model if trained
        lock (_modelLock)
        {
            if (_predEngine != null)
            {
                try
                {
                    var output = _predEngine.Predict(latest);

                    // Probability is 0.0–1.0 from Platt calibrator
                    // >0.5 = UP, <0.5 = DOWN. Convert to 0-100 confidence.
                    var rawProb = output.Probability;

                    // Confidence: how far from 50% (neutral) we are, scaled to 100
                    float confidence = rawProb >= 0.5f
                        ? (rawProb - 0.5f) * 200f        // UP confidence
                        : (0.5f - rawProb) * 200f;       // DOWN confidence

                    // Use 50% threshold (prob) not 52% — 52% was overly conservative
                    string direction;
                    if (rawProb > 0.55f)       direction = "UP";
                    else if (rawProb < 0.45f)  direction = "DOWN";
                    else                        direction = "NEUTRAL";

                    return new PredictionResult
                    {
                        Symbol      = symbol,
                        Direction   = direction,
                        Confidence  = MathF.Round(confidence, 1),
                        RiskLevel   = riskLevel,
                        AtrValue    = latest.Atr,
                        RsiValue    = latest.Rsi,
                        Reasoning   = $"RSI={latest.Rsi:F1} | MACD={latest.Macd:F4} | ATR={latest.Atr:F0} | Prob={rawProb:P0}",
                        GeneratedAt = DateTime.UtcNow
                    };
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Prediction engine error — falling back to rule-based");
                }
            }
        }

        // Fallback: simple rule-based (RSI + MACD) when model not yet trained
        return RuleBasedFallback(latest, symbol, riskLevel);
    }

    // ─────────────────────────────────────────────
    //  Rule-based fallback (no ML required)
    // ─────────────────────────────────────────────
    private static PredictionResult RuleBasedFallback(
        PricePredictionInput f, string symbol, string riskLevel)
    {
        string direction;
        float confidence;
        string reason;

        if (f.Rsi < 30 && f.Macd > f.MacdSignal)
        {
            direction = "UP";   confidence = 65f;
            reason = $"RSI oversold ({f.Rsi:F1}) + MACD bullish";
        }
        else if (f.Rsi > 70 && f.Macd < f.MacdSignal)
        {
            direction = "DOWN"; confidence = 65f;
            reason = $"RSI overbought ({f.Rsi:F1}) + MACD bearish";
        }
        else if (f.Rsi < 40 && f.MacdHistogram > 0)
        {
            direction = "UP";   confidence = 55f;
            reason = $"RSI low ({f.Rsi:F1}) + MACD histogram positive";
        }
        else if (f.Rsi > 60 && f.MacdHistogram < 0)
        {
            direction = "DOWN"; confidence = 55f;
            reason = $"RSI high ({f.Rsi:F1}) + MACD histogram negative";
        }
        else
        {
            direction = "NEUTRAL"; confidence = 40f;
            reason = $"No clear signal (RSI={f.Rsi:F1}, MACD={f.Macd:F4})";
        }

        return new PredictionResult
        {
            Symbol    = symbol,
            Direction = direction,
            Confidence = confidence,
            RiskLevel = riskLevel,
            AtrValue  = f.Atr,
            RsiValue  = f.Rsi,
            Reasoning = reason + " [Rule-based — ML training pending]",
            GeneratedAt = DateTime.UtcNow
        };
    }

    // ─────────────────────────────────────────────
    //  Feature Engineering from raw OHLCV candles
    // ─────────────────────────────────────────────
    private List<PricePredictionInput> BuildFeatures(
        List<(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume)> candles)
    {
        if (candles.Count < 35) return [];

        var quotes = candles.Select(c => new Quote
        {
            Date   = c.Time,
            Open   = c.Open,
            High   = c.High,
            Low    = c.Low,
            Close  = c.Close,
            Volume = c.Volume
        }).ToList();

        var rsiList  = quotes.GetRsi(14).ToList();
        var macdList = quotes.GetMacd(12, 26, 9).ToList();
        var ema9List  = quotes.GetEma(9).ToList();
        var ema21List = quotes.GetEma(21).ToList();
        var bbList   = quotes.GetBollingerBands(20).ToList();
        var atrList  = quotes.GetAtr(14).ToList();

        var result = new List<PricePredictionInput>();

        int minLen = new[]
        {
            rsiList.Count, macdList.Count, ema9List.Count,
            ema21List.Count, bbList.Count, atrList.Count, candles.Count
        }.Min();

        for (int i = 34; i < minLen - 1; i++)
        {
            var rsi  = (float)(rsiList[i].Rsi       ?? 50.0);
            var macd = (float)(macdList[i].Macd      ?? 0.0);
            var sig  = (float)(macdList[i].Signal    ?? 0.0);
            var hist = (float)(macdList[i].Histogram ?? 0.0);
            var e9   = (float)(ema9List[i].Ema       ?? 0.0);
            var e21  = (float)(ema21List[i].Ema      ?? 0.0);
            var bbU  = (float)(bbList[i].UpperBand   ?? 0.0);
            var bbL  = (float)(bbList[i].LowerBand   ?? 0.0);
            var bbW  = bbU - bbL;
            var atr  = (float)(atrList[i].Atr        ?? 0.0);

            var curVol  = (float)candles[i].Volume;
            var prevVol = i > 0 ? (float)candles[i - 1].Volume : curVol;
            var volChg  = prevVol > 0 ? (curVol - prevVol) / prevVol : 0f;

            var priceNow  = (float)candles[i].Close;
            var price1h   = i >= 4  ? (float)candles[i - 4].Close  : priceNow;
            var price4h   = i >= 16 ? (float)candles[i - 16].Close : priceNow;

            var nextClose = (float)candles[i + 1].Close;
            bool isUp = nextClose > priceNow;   // Label: will next candle be higher?

            result.Add(new PricePredictionInput
            {
                Rsi          = rsi,
                Macd         = macd,
                MacdSignal   = sig,
                MacdHistogram = hist,
                Ema9         = e9,
                Ema21        = e21,
                BbUpper      = bbU,
                BbLower      = bbL,
                BbWidth      = bbW,
                Atr          = atr,
                VolumeChange = volChg,
                PriceChange1h = price1h > 0 ? (priceNow - price1h) / price1h : 0f,
                PriceChange4h = price4h > 0 ? (priceNow - price4h) / price4h : 0f,
                Label        = isUp
            });
        }

        return result;
    }
}
