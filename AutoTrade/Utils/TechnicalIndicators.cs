using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Technical Indicators Library for HFT Bots
    /// </summary>
    public static class TechnicalIndicators
    {
        // ═══════════════════════════════════════════════════════
        // VWAP (Volume Weighted Average Price)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate VWAP from ticks
        /// </summary>
        public static decimal CalculateVWAP(List<TickData> ticks, int period)
        {
            if (ticks == null || ticks.Count < period)
                return 0;

            var recentTicks = ticks.Skip(ticks.Count - period).ToList();

            decimal sumPriceVolume = 0;
            long sumVolume = 0;

            foreach (var tick in recentTicks)
            {
                sumPriceVolume += tick.matchPrice * tick.matchVolume;
                sumVolume += tick.matchVolume;
            }

            return sumVolume > 0 ? sumPriceVolume / sumVolume : 0;
        }

        // ═══════════════════════════════════════════════════════
        // STANDARD DEVIATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate Standard Deviation from ticks
        /// </summary>
        public static decimal CalculateStdDev(List<TickData> ticks, int period)
        {
            if (ticks == null || ticks.Count < period)
                return 0;

            var recentTicks = ticks.Skip(ticks.Count - period).ToList();
            var prices = recentTicks.Select(t => t.matchPrice).ToList();

            var avg = prices.Average();
            var sumSquares = prices.Sum(p => (p - avg) * (p - avg));
            var variance = sumSquares / period;

            return (decimal)Math.Sqrt((double)variance);
        }

        /// <summary>
        /// Calculate Standard Deviation from bars
        /// </summary>
        public static decimal CalculateStdDev(List<Bar> bars, int period)
        {
            if (bars == null || bars.Count < period)
                return 0;

            var recentBars = bars.Skip(bars.Count - period).ToList();
            var prices = recentBars.Select(b => b.Close).ToList();

            var avg = prices.Average();
            var sumSquares = prices.Sum(p => (p - avg) * (p - avg));
            var variance = sumSquares / period;

            return (decimal)Math.Sqrt((double)variance);
        }

        // ═══════════════════════════════════════════════════════
        // BOLLINGER BANDS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate Bollinger Bands from ticks
        /// </summary>
        public static (decimal upper, decimal middle, decimal lower) CalculateBollingerBands(
            List<TickData> ticks, int period, decimal multiplier = 2)
        {
            if (ticks == null || ticks.Count < period)
                return (0, 0, 0);

            var recentTicks = ticks.Skip(ticks.Count - period).ToList();
            var prices = recentTicks.Select(t => t.matchPrice).ToList();

            var middle = prices.Average();
            var stdDev = CalculateStdDev(ticks, period);

            var upper = middle + (multiplier * stdDev);
            var lower = middle - (multiplier * stdDev);

            return (upper, middle, lower);
        }

        /// <summary>
        /// Calculate Bollinger Bands from bars
        /// </summary>
        public static (decimal upper, decimal middle, decimal lower) CalculateBollingerBands(
            List<Bar> bars, int period, decimal multiplier = 2)
        {
            if (bars == null || bars.Count < period)
                return (0, 0, 0);

            var recentBars = bars.Skip(bars.Count - period).ToList();
            var prices = recentBars.Select(b => b.Close).ToList();

            var middle = prices.Average();
            var stdDev = CalculateStdDev(bars, period);

            var upper = middle + (multiplier * stdDev);
            var lower = middle - (multiplier * stdDev);

            return (upper, middle, lower);
        }

        // ═══════════════════════════════════════════════════════
        // ATR (Average True Range)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate ATR from bars
        /// </summary>
        public static decimal CalculateATR(List<Bar> bars, int period)
        {
            if (bars == null || bars.Count < period + 1)
                return 0;

            var trueRanges = new List<decimal>();

            for (int i = bars.Count - period; i < bars.Count; i++)
            {
                var high = bars[i].High;
                var low = bars[i].Low;
                var prevClose = i > 0 ? bars[i - 1].Close : bars[i].Open;

                var tr1 = high - low;
                var tr2 = Math.Abs(high - prevClose);
                var tr3 = Math.Abs(low - prevClose);

                var trueRange = Math.Max(tr1, Math.Max(tr2, tr3));
                trueRanges.Add(trueRange);
            }

            return trueRanges.Average();
        }

        // ═══════════════════════════════════════════════════════
        // VOLUME ANALYSIS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate average volume from ticks
        /// </summary>
        public static long CalculateAverageVolume(List<TickData> ticks, int period)
        {
            if (ticks == null || ticks.Count < period)
                return 0;

            var recentTicks = ticks.Skip(ticks.Count - period).ToList();
            return (long)recentTicks.Average(t => t.matchVolume);
        }

        /// <summary>
        /// Check if current volume is a surge
        /// </summary>
        public static bool IsVolumeSurge(List<TickData> ticks, int period, decimal threshold = 2.0m)
        {
            if (ticks == null || ticks.Count < period + 1)
                return false;

            var currentVolume = ticks[ticks.Count - 1].matchVolume;
            var avgVolume = CalculateAverageVolume(ticks, period);

            return avgVolume > 0 && currentVolume > avgVolume * threshold;
        }

        // ═══════════════════════════════════════════════════════
        // PRICE VELOCITY
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate price velocity (points per second)
        /// </summary>
        public static decimal CalculatePriceVelocity(List<TickData> ticks, int seconds)
        {
            if (ticks == null || ticks.Count < 2)
                return 0;

            var now = DateTime.Now;
            var cutoffTime = now.AddSeconds(-seconds);

            var recentTicks = ticks.Where(t => t.timestamp >= cutoffTime).ToList();

            if (recentTicks.Count < 2)
                return 0;

            var priceChange = recentTicks[recentTicks.Count - 1].matchPrice - recentTicks[0].matchPrice;
            var timeSpan = (recentTicks[recentTicks.Count - 1].timestamp - recentTicks[0].timestamp).TotalSeconds;

            return timeSpan > 0 ? priceChange / (decimal)timeSpan : 0;
        }

        // ═══════════════════════════════════════════════════════
        // TICK ANALYSIS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Count ticks in recent time window
        /// </summary>
        public static int CountRecentTicks(List<TickData> ticks, int seconds)
        {
            if (ticks == null || ticks.Count == 0)
                return 0;

            var cutoffTime = DateTime.Now.AddSeconds(-seconds);
            return ticks.Count(t => t.timestamp >= cutoffTime);
        }

        /// <summary>
        /// Count buy trades (upticks)
        /// </summary>
        public static int CountBuyTrades(List<TickData> ticks, int count)
        {
            if (ticks == null || ticks.Count < count + 1)
                return 0;

            var recentTicks = ticks.Skip(ticks.Count - count).ToList();
            int buyTrades = 0;

            for (int i = 1; i < recentTicks.Count; i++)
            {
                if (recentTicks[i].matchPrice > recentTicks[i - 1].matchPrice)
                    buyTrades++;
            }

            return buyTrades;
        }

        /// <summary>
        /// Count sell trades (downticks)
        /// </summary>
        public static int CountSellTrades(List<TickData> ticks, int count)
        {
            if (ticks == null || ticks.Count < count + 1)
                return 0;

            var recentTicks = ticks.Skip(ticks.Count - count).ToList();
            int sellTrades = 0;

            for (int i = 1; i < recentTicks.Count; i++)
            {
                if (recentTicks[i].matchPrice < recentTicks[i - 1].matchPrice)
                    sellTrades++;
            }

            return sellTrades;
        }

        /// <summary>
        /// Count upticks in recent ticks
        /// </summary>
        public static int CountUpticks(List<TickData> ticks, int count)
        {
            return CountBuyTrades(ticks, count);
        }

        /// <summary>
        /// Count downticks in recent ticks
        /// </summary>
        public static int CountDownticks(List<TickData> ticks, int count)
        {
            return CountSellTrades(ticks, count);
        }

        // ═══════════════════════════════════════════════════════
        // ORDER BOOK ANALYSIS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate average imbalance over period
        /// </summary>
        public static decimal CalculateAverageImbalance(List<decimal> imbalanceHistory, int period)
        {
            if (imbalanceHistory == null || imbalanceHistory.Count < period)
                return 0;

            return imbalanceHistory.Skip(imbalanceHistory.Count - period).Average();
        }

        /// <summary>
        /// Get imbalance from N ticks ago
        /// </summary>
        public static decimal GetPreviousImbalance(List<decimal> imbalanceHistory, int ticksAgo)
        {
            if (imbalanceHistory == null || imbalanceHistory.Count < ticksAgo + 1)
                return 0;

            return imbalanceHistory[imbalanceHistory.Count - ticksAgo - 1];
        }

        /// <summary>
        /// Check order book stability (top prices not changing rapidly)
        /// </summary>
        public static bool CheckOrderBookStability(List<TopPriceData> topPriceHistory, int timeWindow)
        {
            if (topPriceHistory == null || topPriceHistory.Count < 2)
                return false;

            var cutoffTime = DateTime.Now.AddSeconds(-timeWindow);
            var recentData = topPriceHistory.Where(t => t.Timestamp >= cutoffTime).ToList();

            if (recentData.Count < 2)
                return false;

            // Check if best bid/ask prices are stable
            var bidPrices = recentData.Select(t => t.BestBidPrice).Distinct().Count();
            var askPrices = recentData.Select(t => t.BestAskPrice).Distinct().Count();

            // Consider stable if <= 3 different prices in time window
            return bidPrices <= 3 && askPrices <= 3;
        }

        // ═══════════════════════════════════════════════════════
        // VPOC (Volume Point of Control)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate VPOC - price level with highest volume
        /// </summary>
        public static decimal CalculateVPOC(List<TickData> ticks, int lookback)
        {
            if (ticks == null || ticks.Count < lookback)
                return 0;

            var recentTicks = ticks.Skip(ticks.Count - lookback).ToList();

            // Group by price and sum volumes
            var volumeByPrice = recentTicks
                .GroupBy(t => Math.Round(t.matchPrice, 1)) // Round to 0.1
                .Select(g => new
                {
                    Price = g.Key,
                    Volume = g.Sum(t => t.matchVolume)
                })
                .OrderByDescending(x => x.Volume)
                .FirstOrDefault();

            return volumeByPrice?.Price ?? 0;
        }

        // ═══════════════════════════════════════════════════════
        // RSI (Relative Strength Index)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate RSI from ticks
        /// </summary>
        public static decimal CalculateRSI(List<TickData> ticks, int period = 14)
        {
            if (ticks == null || ticks.Count < period + 1)
                return 50;

            var recentTicks = ticks.Skip(ticks.Count - period - 1).ToList();
            var gains = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = 1; i < recentTicks.Count; i++)
            {
                var change = recentTicks[i].matchPrice - recentTicks[i - 1].matchPrice;

                if (change > 0)
                {
                    gains.Add(change);
                    losses.Add(0);
                }
                else
                {
                    gains.Add(0);
                    losses.Add(Math.Abs(change));
                }
            }

            var avgGain = gains.Average();
            var avgLoss = losses.Average();

            if (avgLoss == 0)
                return 100;

            var rs = avgGain / avgLoss;
            var rsi = 100 - (100 / (1 + rs));

            return rsi;
        }

        /// <summary>
        /// Calculate RSI from bars
        /// </summary>
        public static decimal CalculateRSI(List<Bar> bars, int period = 14)
        {
            if (bars == null || bars.Count < period + 1)
                return 50;

            var gains = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = bars.Count - period; i < bars.Count; i++)
            {
                var change = bars[i].Close - bars[i - 1].Close;

                if (change > 0)
                {
                    gains.Add(change);
                    losses.Add(0);
                }
                else
                {
                    gains.Add(0);
                    losses.Add(Math.Abs(change));
                }
            }

            var avgGain = gains.Average();
            var avgLoss = losses.Average();

            if (avgLoss == 0)
                return 100;

            var rs = avgGain / avgLoss;
            var rsi = 100 - (100 / (1 + rs));

            return rsi;
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get price from N seconds ago
        /// </summary>
        public static decimal GetPriceNSecondsAgo(List<TickData> ticks, int seconds)
        {
            if (ticks == null || ticks.Count == 0)
                return 0;

            var cutoffTime = DateTime.Now.AddSeconds(-seconds);
            var tick = ticks.LastOrDefault(t => t.timestamp <= cutoffTime);

            return tick?.matchPrice ?? 0;
        }

        /// <summary>
        /// Calculate Bid-Ask Pressure
        /// </summary>
        public static decimal CalculateBidAskPressure(TopPriceData topPrice)
        {
            if (topPrice == null)
                return 0.5m;

            var total = topPrice.BestBidQuantity + topPrice.BestAskQuantity;

            return total > 0 ? (decimal)topPrice.BestBidQuantity / total : 0.5m;
        }

        /// <summary>
        /// Calculate Trade Direction Ratio
        /// </summary>
        public static decimal CalculateTradeDirectionRatio(List<TickData> ticks, int count)
        {
            if (ticks == null || ticks.Count < count)
                return 0.5m;

            int buyTrades = CountBuyTrades(ticks, count);
            int sellTrades = CountSellTrades(ticks, count);
            int total = buyTrades + sellTrades;

            return total > 0 ? (decimal)buyTrades / total : 0.5m;
        }
    }
}
