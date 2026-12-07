using AutoTrade.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrade.Bots.Analyzers
{
    /// <summary>
    /// Tick Velocity and Momentum Analyzer
    /// Phân tích vận tốc giá, khối lượng và momentum từ tick data
    /// </summary>
    public class TickVelocityAnalyzer
    {
        private readonly Queue<TickData> _recentTicks;
        private readonly int _maxTicks;

        public TickVelocityAnalyzer(int maxTicks = 100)
        {
            _recentTicks = new Queue<TickData>(maxTicks);
            _maxTicks = maxTicks;
        }

        /// <summary>
        /// Add new tick to analyzer
        /// </summary>
        public void AddTick(TickData tick)
        {
            if (tick == null) return;

            _recentTicks.Enqueue(tick);

            while (_recentTicks.Count > _maxTicks)
            {
                _recentTicks.Dequeue();
            }
        }

        /// <summary>
        /// Get recent ticks for external analysis
        /// </summary>
        public List<TickData> GetRecentTicks(int count)
        {
            return _recentTicks.TakeLast(count).ToList();
        }

        /// <summary>
        /// Calculate price velocity (points per second)
        /// Positive = uptrend, Negative = downtrend
        /// </summary>
        public decimal GetPriceVelocity(int lookbackTicks = 10)
        {
            if (_recentTicks.Count < lookbackTicks)
                return 0;

            var ticks = _recentTicks.TakeLast(lookbackTicks).ToArray();

            if (ticks.Length < 2)
                return 0;

            var firstTick = ticks.First();
            var lastTick = ticks.Last();

            var priceChange = lastTick.matchPrice - firstTick.matchPrice;
            var timeSpan = (lastTick.timestamp - firstTick.timestamp).TotalSeconds;

            if (timeSpan == 0)
                return 0;

            return priceChange / (decimal)timeSpan;
        }

        /// <summary>
        /// Calculate volume velocity (contracts per second)
        /// </summary>
        public decimal GetVolumeVelocity(int lookbackTicks = 10)
        {
            if (_recentTicks.Count < lookbackTicks)
                return 0;

            var ticks = _recentTicks.TakeLast(lookbackTicks).ToArray();

            if (ticks.Length < 2)
                return 0;

            var totalVolume = ticks.Sum(t => t.matchVolume);
            var timeSpan = (ticks.Last().timestamp - ticks.First().timestamp).TotalSeconds;

            if (timeSpan == 0)
                return 0;

            return totalVolume / (decimal)timeSpan;
        }

        /// <summary>
        /// Calculate side momentum (BUY pressure vs SELL pressure)
        /// Returns: +1.0 (strong BUY) to -1.0 (strong SELL)
        /// </summary>
        public decimal GetSideMomentum(int lookbackTicks = 20)
        {
            if (_recentTicks.Count < lookbackTicks)
                return 0;

            var ticks = _recentTicks.TakeLast(lookbackTicks).ToArray();

            var buyVolume = ticks.Where(t => t.SideName == "BUY").Sum(t => t.matchVolume);
            var sellVolume = ticks.Where(t => t.SideName == "SELL").Sum(t => t.matchVolume);

            var totalVolume = buyVolume + sellVolume;

            if (totalVolume == 0)
                return 0;

            return (buyVolume - sellVolume) / (decimal)totalVolume;
        }

        /// <summary>
        /// Calculate weighted side momentum (recent ticks have more weight)
        /// More responsive to recent changes
        /// </summary>
        public decimal GetWeightedSideMomentum(int lookbackTicks = 20)
        {
            if (_recentTicks.Count < lookbackTicks)
                return 0;

            var ticks = _recentTicks.TakeLast(lookbackTicks).ToArray();

            decimal weightedBuy = 0;
            decimal weightedSell = 0;
            decimal totalWeight = 0;

            for (int i = 0; i < ticks.Length; i++)
            {
                // Linear weight: recent ticks have higher weight
                var weight = (i + 1);
                totalWeight += weight;

                if (ticks[i].SideName == "BUY")
                {
                    weightedBuy += ticks[i].matchVolume * weight;
                }
                else if (ticks[i].SideName == "SELL")
                {
                    weightedSell += ticks[i].matchVolume * weight;
                }
            }

            if (totalWeight == 0)
                return 0;

            var netWeighted = weightedBuy - weightedSell;
            var totalWeighted = weightedBuy + weightedSell;

            if (totalWeighted == 0)
                return 0;

            return netWeighted / totalWeighted;
        }

        /// <summary>
        /// Detect acceleration (velocity is increasing)
        /// </summary>
        public bool IsAccelerating(int lookbackTicks = 10)
        {
            if (_recentTicks.Count < lookbackTicks * 2)
                return false;

            var ticks = _recentTicks.TakeLast(lookbackTicks * 2).ToArray();

            var firstHalf = ticks.Take(lookbackTicks).ToArray();
            var secondHalf = ticks.Skip(lookbackTicks).ToArray();

            var velocity1 = CalculateVelocity(firstHalf);
            var velocity2 = CalculateVelocity(secondHalf);

            return Math.Abs(velocity2) > Math.Abs(velocity1);
        }

        /// <summary>
        /// Get velocity direction consistency
        /// Returns: 0-1 (0 = random, 1 = consistent direction)
        /// </summary>
        public decimal GetVelocityConsistency(int lookbackTicks = 20)
        {
            if (_recentTicks.Count < lookbackTicks)
                return 0;

            var ticks = _recentTicks.TakeLast(lookbackTicks).ToArray();

            if (ticks.Length < 2)
                return 0;

            int positiveChanges = 0;
            int negativeChanges = 0;

            for (int i = 1; i < ticks.Length; i++)
            {
                var change = ticks[i].matchPrice - ticks[i - 1].matchPrice;

                if (change > 0)
                    positiveChanges++;
                else if (change < 0)
                    negativeChanges++;
            }

            var total = positiveChanges + negativeChanges;

            if (total == 0)
                return 0;

            // Consistency = max(positive, negative) / total
            return Math.Max(positiveChanges, negativeChanges) / (decimal)total;
        }

        private decimal CalculateVelocity(TickData[] ticks)
        {
            if (ticks.Length < 2)
                return 0;

            var priceChange = ticks.Last().matchPrice - ticks.First().matchPrice;
            var timeSpan = (ticks.Last().timestamp - ticks.First().timestamp).TotalSeconds;

            if (timeSpan == 0)
                return 0;

            return priceChange / (decimal)timeSpan;
        }

        /// <summary>
        /// Get current tick count
        /// </summary>
        public int TickCount => _recentTicks.Count;

        /// <summary>
        /// Clear all ticks
        /// </summary>
        public void Clear()
        {
            _recentTicks.Clear();
        }


    }

    /// <summary>
    /// Trend Analysis using Multiple Timeframes
    /// Phân tích xu hướng từ tick data và bar data
    /// </summary>
    public class TrendAnalyzer
    {
        /// <summary>
        /// Trend direction
        /// </summary>
        public enum TrendDirection
        {
            StrongUptrend,
            Uptrend,
            Sideways,
            Downtrend,
            StrongDowntrend
        }

        /// <summary>
        /// Calculate EMA (Exponential Moving Average)
        /// </summary>
        public static decimal CalculateEMA(List<decimal> prices, int period)
        {
            if (prices == null || prices.Count < period)
                return 0;

            var multiplier = 2.0m / (period + 1);
            var ema = prices.Take(period).Average();

            for (int i = period; i < prices.Count; i++)
            {
                ema = (prices[i] - ema) * multiplier + ema;
            }

            return ema;
        }

        /// <summary>
        /// Calculate SMA (Simple Moving Average)
        /// </summary>
        public static decimal CalculateSMA(List<decimal> prices, int period)
        {
            if (prices == null || prices.Count < period)
                return 0;

            return prices.TakeLast(period).Average();
        }

        /// <summary>
        /// Detect trend from tick data
        /// </summary>
        public static TrendDirection DetectTrendFromTicks(List<TickData> ticks, int lookback = 50)
        {
            if (ticks == null || ticks.Count < lookback)
                return TrendDirection.Sideways;

            var recentTicks = ticks.TakeLast(lookback).ToList();
            var prices = recentTicks.Select(t => t.matchPrice).ToList();

            // Calculate short and long EMAs
            var emaShort = CalculateEMA(prices, lookback / 3);  // Fast EMA
            var emaLong = CalculateEMA(prices, lookback);       // Slow EMA

            var currentPrice = prices.Last();

            // Calculate price position relative to EMAs
            var shortDiff = currentPrice - emaShort;
            var longDiff = currentPrice - emaLong;

            // Calculate slope (linear regression)
            var slope = CalculateSlope(prices);

            // Determine trend
            if (shortDiff > 0 && longDiff > 0 && slope > 0.1m)
                return TrendDirection.StrongUptrend;
            else if (shortDiff > 0 && longDiff > 0)
                return TrendDirection.Uptrend;
            else if (shortDiff < 0 && longDiff < 0 && slope < -0.1m)
                return TrendDirection.StrongDowntrend;
            else if (shortDiff < 0 && longDiff < 0)
                return TrendDirection.Downtrend;
            else
                return TrendDirection.Sideways;
        }

        /// <summary>
        /// Calculate slope using linear regression
        /// </summary>
        public static decimal CalculateSlope(List<decimal> prices)
        {
            if (prices == null || prices.Count < 2)
                return 0;

            var n = prices.Count;
            decimal sumX = 0;
            decimal sumY = 0;
            decimal sumXY = 0;
            decimal sumX2 = 0;

            for (int i = 0; i < n; i++)
            {
                sumX += i;
                sumY += prices[i];
                sumXY += i * prices[i];
                sumX2 += i * i;
            }

            var slope = (n * sumXY - sumX * sumY) / (n * sumX2 - sumX * sumX);

            return slope;
        }

        /// <summary>
        /// Calculate ATR (Average True Range) from bars
        /// </summary>
        public static decimal CalculateATR(List<Bar> bars, int period = 14)
        {
            if (bars == null || bars.Count < period + 1)
                return 0;

            var trueRanges = new List<decimal>();

            for (int i = 1; i < bars.Count; i++)
            {
                var high = bars[i].High;
                var low = bars[i].Low;
                var prevClose = bars[i - 1].Close;

                var tr = Math.Max(high - low,
                         Math.Max(Math.Abs(high - prevClose),
                                 Math.Abs(low - prevClose)));

                trueRanges.Add(tr);
            }

            return trueRanges.TakeLast(period).Average();
        }

        /// <summary>
        /// Calculate RSI (Relative Strength Index)
        /// </summary>
        public static decimal CalculateRSI(List<decimal> prices, int period = 14)
        {
            if (prices == null || prices.Count < period + 1)
                return 50; // Neutral

            var gains = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = 1; i < prices.Count; i++)
            {
                var change = prices[i] - prices[i - 1];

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

            var avgGain = gains.TakeLast(period).Average();
            var avgLoss = losses.TakeLast(period).Average();

            if (avgLoss == 0)
                return 100;

            var rs = avgGain / avgLoss;
            var rsi = 100 - (100 / (1 + rs));

            return rsi;
        }

        /// <summary>
        /// Get trend strength (0-100)
        /// </summary>
        public static decimal GetTrendStrength(List<TickData> ticks, int lookback = 50)
        {
            if (ticks == null || ticks.Count < lookback)
                return 0;

            var prices = ticks.TakeLast(lookback).Select(t => t.matchPrice).ToList();

            // Calculate slope
            var slope = Math.Abs(CalculateSlope(prices));

            // Calculate consistency
            int positiveChanges = 0;
            int negativeChanges = 0;

            for (int i = 1; i < prices.Count; i++)
            {
                var change = prices[i] - prices[i - 1];

                if (change > 0)
                    positiveChanges++;
                else if (change < 0)
                    negativeChanges++;
            }

            var total = positiveChanges + negativeChanges;
            var consistency = total > 0
                ? Math.Max(positiveChanges, negativeChanges) / (decimal)total
                : 0;

            // Combine slope and consistency
            var strength = (slope * 50 + consistency * 50);

            return Math.Min(100, strength * 100);
        }

        /// <summary>
        /// Check if price is at support/resistance
        /// </summary>
        public static bool IsAtSupport(decimal currentPrice, List<TickData> ticks, int lookback = 100)
        {
            if (ticks == null || ticks.Count < lookback)
                return false;

            var prices = ticks.TakeLast(lookback).Select(t => t.matchPrice).ToList();
            var low = prices.Min();
            var range = prices.Max() - low;

            var supportLevel = low + range * 0.25m;

            return currentPrice <= supportLevel * 1.01m; // Within 1%
        }

        /// <summary>
        /// Check if price is at resistance
        /// </summary>
        public static bool IsAtResistance(decimal currentPrice, List<TickData> ticks, int lookback = 100)
        {
            if (ticks == null || ticks.Count < lookback)
                return false;

            var prices = ticks.TakeLast(lookback).Select(t => t.matchPrice).ToList();
            var low = prices.Min();
            var high = prices.Max();
            var range = high - low;

            var resistanceLevel = low + range * 0.75m;

            return currentPrice >= resistanceLevel * 0.99m; // Within 1%
        }
    }
}
