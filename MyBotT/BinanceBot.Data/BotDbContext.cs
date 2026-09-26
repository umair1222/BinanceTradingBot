using BinanceBot.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BinanceBot.Data;

public class BotDbContext : DbContext
{
    public BotDbContext(DbContextOptions<BotDbContext> options) : base(options) { }

    public DbSet<Trade> Trades => Set<Trade>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<Prediction> Predictions => Set<Prediction>();
    public DbSet<BotLog> BotLogs => Set<BotLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Trade>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Price).HasPrecision(18, 8);
            e.Property(x => x.Quantity).HasPrecision(18, 8);
            e.Property(x => x.Total).HasPrecision(18, 8);
            e.Property(x => x.Fee).HasPrecision(18, 8);
            e.Property(x => x.PnL).HasPrecision(18, 8);
        });

        modelBuilder.Entity<Position>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.EntryPrice).HasPrecision(18, 8);
            e.Property(x => x.Quantity).HasPrecision(18, 8);
            e.Property(x => x.CurrentPrice).HasPrecision(18, 8);
            e.Property(x => x.UnrealizedPnL).HasPrecision(18, 8);
            e.Property(x => x.StopLossPrice).HasPrecision(18, 8);
            e.Property(x => x.TakeProfitPrice).HasPrecision(18, 8);
        });

        modelBuilder.Entity<Prediction>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Symbol, x.CreatedAt });
        });

        modelBuilder.Entity<BotLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Timestamp);
        });
    }
}
