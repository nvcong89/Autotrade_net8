using System;

namespace AutoTrade.Models
{
    /// <summary>
    /// VN30 basket balance analysis result
    /// </summary>
    public class VN30BasketBalance
    {
        // ═══════════════════════════════════════════════════════
        // OVERALL SCORES
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Overall balance score (-1.0 to 1.0)
        /// Positive = Bullish, Negative = Bearish
        /// </summary>
        public decimal BalanceScore { get; set; }

        /// <summary>
        /// Price momentum component
        /// </summary>
        public decimal PriceScore { get; set; }

        /// <summary>
        /// Volume momentum component
        /// </summary>
        public decimal VolumeScore { get; set; }

        // ═══════════════════════════════════════════════════════
        // STOCK COUNTS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Number of bullish stocks
        /// </summary>
        public int BullishStocks { get; set; }

        /// <summary>
        /// Number of bearish stocks
        /// </summary>
        public int BearishStocks { get; set; }

        /// <summary>
        /// Number of neutral stocks
        /// </summary>
        public int NeutralStocks { get; set; }

        /// <summary>
        /// Total stocks analyzed
        /// </summary>
        public int TotalStocks => BullishStocks + BearishStocks + NeutralStocks;

        // ═══════════════════════════════════════════════════════
        // WEIGHTED METRICS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Weighted sum of bullish stocks
        /// </summary>
        public decimal WeightedBullish { get; set; }

        /// <summary>
        /// Weighted sum of bearish stocks
        /// </summary>
        public decimal WeightedBearish { get; set; }

        /// <summary>
        /// Net weighted sentiment
        /// </summary>
        public decimal WeightedNet => WeightedBullish - WeightedBearish;

        // ═══════════════════════════════════════════════════════
        // STATUS
        // ═══════════════════════════════════════════════════════

        public DateTime CalculatedAt { get; set; }
        public bool IsValid { get; set; }

        /// <summary>
        /// Market sentiment description
        /// </summary>
        public string Sentiment
        {
            get
            {
                if (!IsValid) return "Invalid";
                if (BalanceScore > 0.5m) return "Strong Bullish";
                if (BalanceScore > 0.2m) return "Bullish";
                if (BalanceScore < -0.5m) return "Strong Bearish";
                if (BalanceScore < -0.2m) return "Bearish";
                return "Neutral";
            }
        }

        /// <summary>
        /// Bullish percentage
        /// </summary>
        public decimal BullishPercent => TotalStocks > 0 ? (decimal)BullishStocks / TotalStocks * 100 : 0;

        /// <summary>
        /// Bearish percentage
        /// </summary>
        public decimal BearishPercent => TotalStocks > 0 ? (decimal)BearishStocks / TotalStocks * 100 : 0;

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Check if balance supports LONG trades
        /// </summary>
        public bool SupportsLong(decimal threshold)
        {
            return IsValid && BalanceScore >= threshold;
        }

        /// <summary>
        /// Check if balance supports SHORT trades
        /// </summary>
        public bool SupportsShort(decimal threshold)
        {
            return IsValid && BalanceScore <= -threshold;
        }

        /// <summary>
        /// Get signal strength (0-1)
        /// </summary>
        public decimal GetSignalStrength()
        {
            return Math.Abs(BalanceScore);
        }

        public override string ToString()
        {
            return $"VN30 Balance: {BalanceScore:+0.00;-0.00} ({Sentiment}) | " +
                   $"Bullish: {BullishStocks} ({WeightedBullish:P1}) | " +
                   $"Bearish: {BearishStocks} ({WeightedBearish:P1}) | " +
                   $"Valid: {IsValid}";
        }
    }
}
