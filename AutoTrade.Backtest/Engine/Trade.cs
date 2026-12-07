using System;

namespace AutoTrade.Backtest.Engine
{
    /// <summary>
    /// Represents a single trade
    /// </summary>
    public class Trade
    {
        public int TradeId { get; set; }
        public string Symbol { get; set; } = string.Empty;
        public TradeType Type { get; set; }
        public TradeDirection Direction { get; set; }

        // Entry
        public DateTime EntryTime { get; set; }
        public decimal EntryPrice { get; set; }
        public int Volume { get; set; }

        // Exit
        public DateTime? ExitTime { get; set; }
        public decimal? ExitPrice { get; set; }
        public string ExitReason { get; set; } = string.Empty;

        // P&L
        public decimal ProfitLoss { get; set; }
        public decimal ProfitLossPercent { get; set; }
        public decimal Commission { get; set; }
        public decimal NetProfitLoss { get; set; }

        // ✅ THÊM: Alias cho NetProfit
        public decimal NetProfit
        {
            get => NetProfitLoss;
            set => NetProfitLoss = value;
        }
        // Trade metrics
        public int BarsInTrade { get; set; }
        public decimal MaxFavorableExcursion { get; set; } // MFE
        public decimal MaxAdverseExcursion { get; set; }   // MAE

        // Status
        public bool IsOpen { get; set; }
        public bool IsWinner => NetProfitLoss > 0;

        // ✅ THÊM: CapitalBefore và CapitalAfter (nếu chưa có)
        public decimal CapitalBefore { get; set; }
        public decimal CapitalAfter { get; set; }

        public enum TradeType
        {
            Long,
            Short
        }

        public enum TradeDirection
        {
            Entry,
            Exit
        }

        public override string ToString()
        {
            return $"[{TradeId}] {Type} {Symbol} @ {EntryPrice:N2} → {ExitPrice:N2} | P&L: {NetProfitLoss:N2} ({ProfitLossPercent:F2}%)";
        }
        
    }
}
