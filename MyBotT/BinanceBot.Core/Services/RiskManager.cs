using BinanceBot.Core.Models;
using BinanceBot.Data;
using BinanceBot.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BinanceBot.Core.Services;

public interface IRiskManager
{
    bool CanTrade(string symbol, decimal amount);
    void RecordTrade(decimal pnl);
    bool IsCircuitBreakerTripped { get; }
    void TriggerEmergencyStop();
    void Reset();
    RiskStatus GetStatus();
}

public class RiskStatus
{
    public bool CircuitBreakerTripped { get; set; }
    public decimal DailyLoss { get; set; }
    public decimal DailyLossPercent { get; set; }
    public int OpenTradesCount { get; set; }
    public bool EmergencyStopActive { get; set; }
}

public class RiskManager : IRiskManager
{
    private readonly BotSettings _settings;
    private readonly ILogger<RiskManager> _logger;
    private readonly BotDbContext _db;

    private decimal _dailyStartBalance;
    private decimal _currentBalance;
    private decimal _cumulativeDailyPnL;
    private int _openTradesCount;
    private bool _circuitBreakerTripped;
    private bool _emergencyStop;
    private DateTime _dayStart = DateTime.UtcNow.Date;

    public bool IsCircuitBreakerTripped => _circuitBreakerTripped || _emergencyStop;

    public RiskManager(IOptions<BotSettings> settings, ILogger<RiskManager> logger, BotDbContext db)
    {
        _settings = settings.Value;
        _logger = logger;
        _db = db;
        _dailyStartBalance = _settings.Trading.VirtualBalance;
        _currentBalance = _dailyStartBalance;
    }

    public bool CanTrade(string symbol, decimal amount)
    {
        // Reset daily counters at midnight
        if (DateTime.UtcNow.Date > _dayStart)
        {
            _dayStart = DateTime.UtcNow.Date;
            _cumulativeDailyPnL = 0;
            _circuitBreakerTripped = false;
            _logger.LogInformation("New trading day — risk counters reset.");
        }

        if (_emergencyStop)
        {
            _logger.LogWarning("EMERGENCY STOP active — trading blocked.");
            return false;
        }

        if (_circuitBreakerTripped)
        {
            _logger.LogWarning("Circuit breaker tripped — trading blocked.");
            return false;
        }

        // Open trade limit
        if (_openTradesCount >= _settings.Risk.MaxOpenTrades)
        {
            _logger.LogWarning("Max open trades ({Max}) reached — skipping {Symbol}.", _settings.Risk.MaxOpenTrades, symbol);
            return false;
        }

        // Daily loss limit
        if (_dailyStartBalance > 0)
        {
            var dailyLossPct = Math.Abs(_cumulativeDailyPnL / _dailyStartBalance) * 100;
            if (_cumulativeDailyPnL < 0 && dailyLossPct >= (decimal)_settings.Risk.MaxDailyLossPercent)
            {
                _circuitBreakerTripped = true;
                _logger.LogError("CIRCUIT BREAKER: Daily loss limit {Limit}% reached ({Actual:F2}%). Bot paused.",
                    _settings.Risk.MaxDailyLossPercent, dailyLossPct);
                return false;
            }
        }

        return true;
    }

    public void RecordTrade(decimal pnl)
    {
        _cumulativeDailyPnL += pnl;
        _currentBalance += pnl;

        if (pnl < 0)
            _logger.LogWarning("Trade closed with loss: {PnL:C}. Daily PnL: {Daily:C}", pnl, _cumulativeDailyPnL);
        else
            _logger.LogInformation("Trade closed with profit: {PnL:C}. Daily PnL: {Daily:C}", pnl, _cumulativeDailyPnL);
    }

    public void TriggerEmergencyStop()
    {
        _emergencyStop = true;
        _logger.LogCritical("🚨 EMERGENCY STOP TRIGGERED — All trading halted.");
    }

    public void Reset()
    {
        _emergencyStop = false;
        _circuitBreakerTripped = false;
        _logger.LogInformation("Risk manager reset — trading resumed.");
    }

    public RiskStatus GetStatus() => new()
    {
        CircuitBreakerTripped = _circuitBreakerTripped,
        DailyLoss = _cumulativeDailyPnL < 0 ? Math.Abs(_cumulativeDailyPnL) : 0,
        DailyLossPercent = _dailyStartBalance > 0
            ? Math.Abs(_cumulativeDailyPnL / _dailyStartBalance) * 100
            : 0,
        OpenTradesCount = _openTradesCount,
        EmergencyStopActive = _emergencyStop
    };
}
