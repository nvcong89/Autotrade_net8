using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrade.Models
{
    /// <summary>
    /// VN30 individual stock data and analysis
    /// </summary>
    public class VN30StockData
    {
        // ═══════════════════════════════════════════════════════
        // BASIC INFO
        // ═══════════════════════════════════════════════════════

        public string Symbol { get; set; } = string.Empty;
        public decimal Weight { get; set; }

        // ═══════════════════════════════════════════════════════
        // CURRENT MARKET DATA
        // ═══════════════════════════════════════════════════════

        public decimal CurrentPrice { get; set; }
        public decimal OpenPrice { get; set; }
        public decimal HighPrice { get; set; }
        public decimal LowPrice { get; set; }
        public decimal ReferencePrice { get; set; }
        public long CurrentVolume { get; set; }

        // ═══════════════════════════════════════════════════════
        // HISTORICAL DATA
        // ═══════════════════════════════════════════════════════

        public List<Bar> Bars { get; set; } = new List<Bar>();

        // ═══════════════════════════════════════════════════════
        // CALCULATED METRICS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Price change from reference
        /// </summary>
        public decimal PriceChange { get; set; }

        /// <summary>
        /// Price change percentage
        /// </summary>
        public decimal PriceChangePercent { get; set; }

        /// <summary>
        /// Average volume (configurable period)
        /// </summary>
        public long AverageVolume { get; set; }

        /// <summary>
        /// Current volume / Average volume
        /// </summary>
        public decimal VolumeRatio { get; set; }

        // ═══════════════════════════════════════════════════════
        // MOMENTUM INDICATORS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Short-term momentum (5-bar)
        /// </summary>
        public decimal ShortTermMomentum { get; set; }

        /// <summary>
        /// Medium-term momentum (15-bar)
        /// </summary>
        public decimal MediumTermMomentum { get; set; }

        /// <summary>
        /// Volume strength indicator
        /// </summary>
        public decimal VolumeStrength { get; set; }

        /// <summary>
        /// Price momentum score (-1 to 1)
        /// </summary>
        public decimal PriceScore { get; set; }

        /// <summary>
        /// Volume momentum score (-1 to 1)
        /// </summary>
        public decimal VolumeScore { get; set; }

        /// <summary>
        /// Combined score (-1 to 1)
        /// </summary>
        public decimal CombinedScore { get; set; }

        // ═══════════════════════════════════════════════════════
        // STATUS
        // ═══════════════════════════════════════════════════════

        public DateTime LastUpdate { get; set; }
        public bool IsDataValid { get; set; }

        /// <summary>
        /// Sentiment based on combined score
        /// </summary>
        public string Sentiment
        {
            get
            {
                if (CombinedScore > 0.5m) return "Strong Bullish";
                if (CombinedScore > 0.2m) return "Bullish";
                if (CombinedScore < -0.5m) return "Strong Bearish";
                if (CombinedScore < -0.2m) return "Bearish";
                return "Neutral";
            }
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate average volume from bars
        /// </summary>
        public void CalculateAverageVolume(int period)
        {
            if (Bars.Count < period)
            {
                AverageVolume = 0;
                return;
            }

            var recentBars = Bars.TakeLast(period).ToList();
            AverageVolume = (long)recentBars.Average(b => b.Volume);
        }

        /// <summary>
        /// Calculate momentum from bars
        /// </summary>
        public void CalculateMomentum(int shortPeriod, int mediumPeriod)
        {
            if (Bars.Count < mediumPeriod)
            {
                ShortTermMomentum = 0;
                MediumTermMomentum = 0;
                return;
            }

            var latestPrice = Bars.Last().Close;

            // Short-term momentum
            if (Bars.Count >= shortPeriod)
            {
                var shortPrice = Bars[^shortPeriod].Close;
                if (shortPrice > 0)
                {
                    ShortTermMomentum = (latestPrice - shortPrice) / shortPrice;
                }
            }

            // Medium-term momentum
            if (Bars.Count >= mediumPeriod)
            {
                var mediumPrice = Bars[^mediumPeriod].Close;
                if (mediumPrice > 0)
                {
                    MediumTermMomentum = (latestPrice - mediumPrice) / mediumPrice;
                }
            }
        }

        /// <summary>
        /// Update current price data
        /// </summary>
        public void UpdateCurrentData(decimal price, long volume)
        {
            CurrentPrice = price;
            CurrentVolume = volume;

            if (ReferencePrice > 0)
            {
                PriceChange = CurrentPrice - ReferencePrice;
                PriceChangePercent = (PriceChange / ReferencePrice) * 100m;
            }

            if (AverageVolume > 0)
            {
                VolumeRatio = (decimal)CurrentVolume / AverageVolume;
            }

            LastUpdate = DateTime.Now;
        }

        /// <summary>
        /// Check if data is fresh (within 5 minutes)
        /// </summary>
        public bool IsFresh(int maxAgeMinutes = 5)
        {
            return (DateTime.Now - LastUpdate).TotalMinutes <= maxAgeMinutes;
        }
    }
}
