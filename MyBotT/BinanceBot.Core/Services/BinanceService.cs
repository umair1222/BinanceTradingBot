using Binance.Net;
using Binance.Net.Clients;
using Binance.Net.Enums;
using Binance.Net.Objects.Options;
using BinanceBot.Core.Models;
using CryptoExchange.Net.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BinanceBot.Core.Services;

public interface IBinanceService
{
    Task<decimal> GetCurrentPriceAsync(string symbol);
    Task<List<CandleData>> GetKlinesAsync(string symbol, string interval, int limit = 500);
    Task<bool> PlaceMarketOrderAsync(string symbol, OrderSide side, decimal quantity);
    Task<bool> PlaceLimitOrderAsync(string symbol, OrderSide side, decimal quantity, decimal price);
    Task<bool> CancelOrderAsync(string symbol, long orderId);
    Task<decimal> GetAccountBalanceAsync(string asset);
    Task<BinanceWalletDetail> GetWalletDetailAsync();
    Task<MarketHotCoins> GetTopMarketCoinsAsync(int count = 5);
    event EventHandler<PriceUpdate>? PriceUpdated;
    Task StartPriceFeedAsync(string[] symbols, CancellationToken ct);
    Task StopPriceFeedAsync();
}

public class BinanceService : IBinanceService, IAsyncDisposable
{
    private readonly BinanceRestClient _restClient;
    private readonly BinanceSocketClient _socketClient;
    private readonly BotSettings _settings;
    private readonly ILogger<BinanceService> _logger;

    public event EventHandler<PriceUpdate>? PriceUpdated;

    public BinanceService(IOptions<BotSettings> settings, ILogger<BinanceService> logger)
    {
        _settings = settings.Value;
        _logger = logger;

        var hasValidKeys = !string.IsNullOrWhiteSpace(_settings.Binance.ApiKey) &&
                           !_settings.Binance.ApiKey.StartsWith("YOUR_");

        var apiCredentials = hasValidKeys
            ? new ApiCredentials(_settings.Binance.ApiKey, _settings.Binance.SecretKey)
            : null;

        // In Demo mode, always stream 100% real live market data from Binance Mainnet
        var useTestnet = _settings.Trading.Mode != "Demo" && _settings.Binance.UseTestnet;

        BinanceRestClient.SetDefaultOptions(opts =>
        {
            if (apiCredentials != null)
                opts.ApiCredentials = apiCredentials;

            opts.Environment = useTestnet
                ? BinanceEnvironment.Testnet
                : BinanceEnvironment.Live;
        });

        BinanceSocketClient.SetDefaultOptions(opts =>
        {
            if (apiCredentials != null)
                opts.ApiCredentials = apiCredentials;

            opts.Environment = useTestnet
                ? BinanceEnvironment.Testnet
                : BinanceEnvironment.Live;
        });

        _restClient = new BinanceRestClient();
        _socketClient = new BinanceSocketClient();
    }

    public async Task<decimal> GetCurrentPriceAsync(string symbol)
    {
        var result = await _restClient.SpotApi.ExchangeData.GetPriceAsync(symbol);
        if (!result.Success)
        {
            _logger.LogWarning("Failed to get price for {Symbol}: {Error}", symbol, result.Error?.Message);
            return 0;
        }
        return result.Data.Price;
    }

    public async Task<List<CandleData>> GetKlinesAsync(string symbol, string interval, int limit = 500)
    {
        var klineInterval = interval switch
        {
            "1m"  => KlineInterval.OneMinute,
            "5m"  => KlineInterval.FiveMinutes,
            "15m" => KlineInterval.FifteenMinutes,
            "1h"  => KlineInterval.OneHour,
            "4h"  => KlineInterval.FourHour,
            "1d"  => KlineInterval.OneDay,
            _     => KlineInterval.FifteenMinutes
        };

        var result = await _restClient.SpotApi.ExchangeData.GetKlinesAsync(symbol, klineInterval, limit: limit);
        if (!result.Success)
        {
            _logger.LogWarning("Failed to get klines for {Symbol}: {Error}", symbol, result.Error?.Message);
            return [];
        }

        return result.Data.Select(k => new CandleData
        {
            Symbol    = symbol,
            OpenTime  = k.OpenTime,
            Open      = k.OpenPrice,
            High      = k.HighPrice,
            Low       = k.LowPrice,
            Close     = k.ClosePrice,
            Volume    = k.Volume,
            Timeframe = interval
        }).ToList();
    }

    public async Task<bool> PlaceMarketOrderAsync(string symbol, OrderSide side, decimal quantity)
    {
        _logger.LogInformation("Placing {Side} MARKET order: {Symbol} qty={Qty}", side, symbol, quantity);
        var result = await _restClient.SpotApi.Trading.PlaceOrderAsync(
            symbol, side, SpotOrderType.Market, quantity);

        if (!result.Success)
        {
            _logger.LogError("Market order failed for {Symbol}: {Error}", symbol, result.Error?.Message);
            return false;
        }
        _logger.LogInformation("Market order placed: OrderId={Id}", result.Data.Id);
        return true;
    }

    public async Task<bool> PlaceLimitOrderAsync(string symbol, OrderSide side, decimal quantity, decimal price)
    {
        _logger.LogInformation("Placing {Side} LIMIT order: {Symbol} qty={Qty} price={Price}", side, symbol, quantity, price);
        var result = await _restClient.SpotApi.Trading.PlaceOrderAsync(
            symbol, side, SpotOrderType.Limit, quantity, price: price,
            timeInForce: TimeInForce.GoodTillCanceled);

        if (!result.Success)
        {
            _logger.LogError("Limit order failed for {Symbol}: {Error}", symbol, result.Error?.Message);
            return false;
        }
        _logger.LogInformation("Limit order placed: OrderId={Id}", result.Data.Id);
        return true;
    }

    public async Task<bool> CancelOrderAsync(string symbol, long orderId)
    {
        var result = await _restClient.SpotApi.Trading.CancelOrderAsync(symbol, orderId);
        return result.Success;
    }

    public async Task<decimal> GetAccountBalanceAsync(string asset)
    {
        var result = await _restClient.SpotApi.Account.GetAccountInfoAsync();
        if (!result.Success) return 0;
        var balance = result.Data.Balances.FirstOrDefault(b => b.Asset == asset);
        return balance?.Available ?? 0;
    }

    public async Task<BinanceWalletDetail> GetWalletDetailAsync()
    {
        var hasValidKeys = !string.IsNullOrWhiteSpace(_settings.Binance.ApiKey) &&
                           !_settings.Binance.ApiKey.StartsWith("YOUR_");

        if (!hasValidKeys)
        {
            return new BinanceWalletDetail
            {
                IsConnected = false,
                HasValidApiKeys = false,
                StatusMessage = "No valid Binance API Key configured in appsettings.json. Enter your Binance API Key & Secret to view real wallet balances.",
                LastUpdated = DateTime.UtcNow
            };
        }

        try
        {
            var result = await _restClient.SpotApi.Account.GetAccountInfoAsync();
            if (!result.Success)
            {
                _logger.LogWarning("Failed to fetch Binance account info: {Error}", result.Error?.Message);
                return new BinanceWalletDetail
                {
                    IsConnected = false,
                    HasValidApiKeys = true,
                    StatusMessage = $"Binance API response: {result.Error?.Message}",
                    LastUpdated = DateTime.UtcNow
                };
            }

            var balances = new List<WalletAssetBalance>();
            decimal totalUsdt = 0;

            foreach (var b in result.Data.Balances.Where(b => b.Total > 0))
            {
                decimal estimatedValue = 0;
                if (b.Asset is "USDT" or "BUSD" or "USDC" or "FDUSD" or "TUSD")
                {
                    estimatedValue = b.Total;
                }
                else
                {
                    var symbol = $"{b.Asset}USDT";
                    var price = await GetCurrentPriceAsync(symbol);
                    if (price > 0)
                        estimatedValue = b.Total * price;
                }

                balances.Add(new WalletAssetBalance
                {
                    Asset = b.Asset,
                    Free = b.Available,
                    Locked = b.Locked,
                    EstimatedUsdtValue = Math.Round(estimatedValue, 2)
                });

                totalUsdt += estimatedValue;
            }

            return new BinanceWalletDetail
            {
                IsConnected = true,
                HasValidApiKeys = true,
                AccountType = result.Data.AccountType.ToString(),
                CanTrade = result.Data.CanTrade,
                TotalEstimatedUsdt = Math.Round(totalUsdt, 2),
                Balances = balances.OrderByDescending(b => b.EstimatedUsdtValue).ThenBy(b => b.Asset).ToList(),
                StatusMessage = "Live Binance Spot Wallet Connected ✓",
                LastUpdated = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Binance wallet detail");
            return new BinanceWalletDetail
            {
                IsConnected = false,
                HasValidApiKeys = true,
                StatusMessage = $"Connection exception: {ex.Message}",
                LastUpdated = DateTime.UtcNow
            };
        }
    }

    public async Task<MarketHotCoins> GetTopMarketCoinsAsync(int count = 5)
    {
        try
        {
            var result = await _restClient.SpotApi.ExchangeData.GetTickersAsync();
            if (!result.Success || result.Data == null)
            {
                _logger.LogWarning("Failed to fetch 24h tickers: {Error}", result.Error?.Message);
                return new MarketHotCoins();
            }

            var excludedPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "USDC", "FDUSD", "TUSD", "BUSD", "EUR", "GBP", "DAI", "USDP", "AEUR"
            };

            var filtered = result.Data
                .Where(t => t.Symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase))
                .Where(t => !t.Symbol.Contains("UPUSDT") && !t.Symbol.Contains("DOWNUSDT") &&
                            !t.Symbol.Contains("BEARUSDT") && !t.Symbol.Contains("BULLUSDT"))
                .Where(t => t.QuoteVolume >= 5_000_000m) // Liquid: at least $5M 24h volume
                .Where(t => t.LastPrice > 0 && t.LowPrice > 0)
                .Select(t =>
                {
                    var baseAsset = t.Symbol.Substring(0, t.Symbol.Length - 4);
                    var volatility = t.LowPrice > 0
                        ? Math.Round(((t.HighPrice - t.LowPrice) / t.LowPrice) * 100m, 2)
                        : 0m;

                    return new MarketCoinStats
                    {
                        Symbol = t.Symbol,
                        BaseAsset = baseAsset,
                        LastPrice = t.LastPrice,
                        PriceChangePercent = Math.Round(t.PriceChangePercent, 2),
                        High24h = t.HighPrice,
                        Low24h = t.LowPrice,
                        VolatilityPercent = volatility,
                        QuoteVolumeUsdt = Math.Round(t.QuoteVolume, 2)
                    };
                })
                .Where(c => !excludedPrefixes.Contains(c.BaseAsset))
                .ToList();

            var topGainers = filtered
                .OrderByDescending(c => c.PriceChangePercent)
                .Take(count)
                .ToList();

            var highVolatility = filtered
                .OrderByDescending(c => c.VolatilityPercent)
                .Take(count)
                .ToList();

            return new MarketHotCoins
            {
                TopGainers = topGainers,
                HighVolatility = highVolatility,
                UpdatedAt = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting top market coins");
            return new MarketHotCoins();
        }
    }

    public async Task StartPriceFeedAsync(string[] symbols, CancellationToken ct)
    {
        _logger.LogInformation("Starting WebSocket price feed for: {Symbols}", string.Join(", ", symbols));

        foreach (var symbol in symbols)
        {
            await _socketClient.SpotApi.ExchangeData.SubscribeToTickerUpdatesAsync(
                symbol.ToUpper(),
                data =>
                {
                    PriceUpdated?.Invoke(this, new PriceUpdate
                    {
                        Symbol    = data.Data.Symbol,
                        Price     = data.Data.LastPrice,
                        Change24h = data.Data.PriceChangePercent,
                        Volume24h = data.Data.Volume,
                        UpdatedAt = DateTime.UtcNow
                    });
                }, ct);
        }
    }

    public async Task StopPriceFeedAsync()
    {
        await _socketClient.UnsubscribeAllAsync();
        _logger.LogInformation("WebSocket price feed stopped.");
    }

    public async ValueTask DisposeAsync()
    {
        await _socketClient.UnsubscribeAllAsync();
        _restClient.Dispose();
        _socketClient.Dispose();
    }
}
