namespace BinanceBot.Core.Models;

public class ActivePosition
{
    public string Symbol { get; set; } = string.Empty;
    public string Side { get; set; } = "BUY";
    public decimal EntryPrice { get; set; }
    public decimal CurrentPrice { get; set; }
    public decimal Quantity { get; set; }
    public decimal TradeAmount { get; set; }
    public decimal TakeProfitPrice { get; set; }
    public decimal StopLossPrice { get; set; }
    public decimal UnrealizedPnL { get; set; }
    public decimal UnrealizedPnLPercent { get; set; }
    public DateTime EnteredAt { get; set; } = DateTime.UtcNow;
    public string Strategy { get; set; } = "ML";
    public string Mode { get; set; } = "Demo";
}
