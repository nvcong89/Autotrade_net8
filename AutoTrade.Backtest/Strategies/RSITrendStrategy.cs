using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// RSI Trend Distribution Backtest Strategy
    /// 
    /// STRATEGY:
    /// 1. Analyze RSI distribution over lookback period
    /// 2. Calculate statistical measures:
    ///    - Mean RSI
    ///    - Standard Deviation (volatility)
    ///    - Skewness (distribution asymmetry)
    ///    - Percentile analysis (% time in zones)
    /// 3. Identify trend type:
    ///    - UPTREND: Mean > 50, Positive skewness, High % above 60
    ///    - DOWNTREND: Mean < 50, Negative skewness, High % below 40
    ///    - RANGING: Neither condition met
    /// 4. Entry on pullback to mean
    /// 5. Exit on distribution reversal or targets
    /// 
    /// LONG Entry:
    /// - UPTREND detected (Mean RSI > 50, Skewness > threshold)
    /// - % time RSI > 60 >= threshold
    /// - Current RSI pullback to mean (within threshold)
    /// - RSI not overbought (< 70)
    /// - StdDev in acceptable range
    /// 
    /// SHORT Entry:
    /// - DOWNTREND detected (Mean RSI < 50, Skewness < -threshold)
    /// - % time RSI < 40 >= threshold
    /// - Current RSI pullback to mean (within threshold)
    /// - RSI not oversold (> 30)
    /// - StdDev in acceptable range
    /// 
    /// EXIT:
    /// - Distribution pattern reversal
    /// - Target profit reached
    /// - Stop loss hit
    /// </summary>
    public class RSITrendStrategy : IBacktestStrategy
    {
        public string Name => "RSI Trend Distribution Strategy";

        // ═══════════════════════════════════════════════════════
        // STRATEGY PARAMETERS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// RSI Period
        /// </summary>
        public int RSIPeriod { get; set; } = 14;

        /// <summary>
        /// Lookback period for distribution analysis (bars)
        /// </summary>
        public int DistributionLookback { get; set; } = 50;

        /// <summary>
        /// Minimum skewness for trend confirmation
        /// Positive = uptrend, Negative = downtrend
        /// </summary>
        public decimal MinSkewness { get; set; } = 0.3m;

        /// <summary>
        /// Minimum % time RSI in trend zone
        /// For LONG: % time RSI > 60
        /// For SHORT: % time RSI < 40
        /// </summary>
        public decimal MinTrendPercentage { get; set; } = 40m; // 40%

        /// <summary>
        /// RSI overbought level
        /// </summary>
        public decimal RSIOverbought { get; set; } = 70;

        /// <summary>
        /// RSI oversold level
        /// </summary>
        public decimal RSIOversold { get; set; } = 30;

        /// <summary>
        /// RSI pullback threshold (distance from mean)
        /// Entry when RSI within this range from mean
        /// </summary>
        public decimal PullbackThreshold { get; set; } = 5m;

        /// <summary>
        /// Minimum RSI standard deviation (volatility filter)
        /// Too low = ranging market, avoid trading
        /// </summary>
        public decimal MinRSIStdDev { get; set; } = 8m;

        /// <summary>
        /// Maximum RSI standard deviation
        /// Too high = choppy market, avoid trading
        /// </summary>
        public decimal MaxRSIStdDev { get; set; } = 20m;

        /// <summary>
        /// Target profit (points)
        /// </summary>
        public decimal TargetProfit { get; set; } = 5.0m;

        /// <summary>
        /// Stop loss (points)
        /// </summary>
        public decimal StopLoss { get; set; } = 3.0m;

        /// <summary>
        /// Enable LONG trades
        /// </summary>
        public bool EnableLong { get; set; } = true;

        /// <summary>
        /// Enable SHORT trades
        /// </summary>
        public bool EnableShort { get; set; } = true;

        // ═══════════════════════════════════════════════════════
        // STATE VARIABLES
        // ═══════════════════════════════════════════════════════

        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private decimal _longEntryPrice = 0;
        private decimal _shortEntryPrice = 0;
        private decimal _longStopLoss = 0;
        private decimal _shortStopLoss = 0;
        private decimal _longTakeProfit = 0;
        private decimal _shortTakeProfit = 0;

        // ExRem logic
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;

        // Trend tracking
        private string _lastTrendType = "RANGING";

        // ═══════════════════════════════════════════════════════
        // INTERFACE IMPLEMENTATION
        // ═══════════════════════════════════════════════════════

        public string GetDescription()
        {
            return $"RSITrend (RSI:{RSIPeriod}, Lookback:{DistributionLookback}, " +
                   $"Skew:{MinSkewness:F2}, Trend%:{MinTrendPercentage:F0}, " +
                   $"StdDev:{MinRSIStdDev:F1}-{MaxRSIStdDev:F1}, " +
                   $"TP:{TargetProfit:F1}, SL:{StopLoss:F1})";
        }

        public Dictionary<string, object> GetParameters()
        {
            return new Dictionary<string, object>
            {
                { "RSIPeriod", RSIPeriod },
                { "DistributionLookback", DistributionLookback },
                { "MinSkewness", MinSkewness },
                { "MinTrendPercentage", MinTrendPercentage },
                { "RSIOverbought", RSIOverbought },
                { "RSIOversold", RSIOversold },
                { "PullbackThreshold", PullbackThreshold },
                { "MinRSIStdDev", MinRSIStdDev },
                { "MaxRSIStdDev", MaxRSIStdDev },
                { "TargetProfit", TargetProfit },
                { "StopLoss", StopLoss },
                { "EnableLong", EnableLong },
                { "EnableShort", EnableShort }
            };
        }

        public void Initialize()
        {
            Reset();
        }

        public void Reset()
        {
            _hasLongPosition = false;
            _hasShortPosition = false;
            _longEntryPrice = 0;
            _shortEntryPrice = 0;
            _longStopLoss = 0;
            _shortStopLoss = 0;
            _longTakeProfit = 0;
            _shortTakeProfit = 0;
            _lastBuySignal = false;
            _lastSellSignal = false;
            _lastTrendType = "RANGING";
        }

        public SignalResult GetSignal(List<Bar> bars, int currentIndex)
        {
            var signal = new SignalResult();

            // Need enough data for distribution analysis
            int requiredBars = RSIPeriod + DistributionLookback + 10;
            if (currentIndex < requiredBars)
                return signal;

            var currentBar = bars[currentIndex];

            // Extract data up to current index
            var closes = bars.Take(currentIndex + 1).Select(b => b.Close).ToList();

            // ═══════════════════════════════════════════════════════
            // CALCULATE RSI
            // ═══════════════════════════════════════════════════════

            var rsiValues = CalculateRSI(closes, RSIPeriod);
            var currentRSI = rsiValues[currentIndex];

            // ═══════════════════════════════════════════════════════
            // ANALYZE RSI DISTRIBUTION
            // ═══════════════════════════════════════════════════════

            var lookbackStart = Math.Max(0, currentIndex - DistributionLookback + 1);
            var recentRSI = new List<decimal>();
            for (int i = lookbackStart; i <= currentIndex; i++)
            {
                recentRSI.Add(rsiValues[i]);
            }

            if (recentRSI.Count < DistributionLookback / 2)
                return signal;

            // Calculate distribution statistics
            var meanRSI = recentRSI.Average();
            var variance = recentRSI.Select(x => (x - meanRSI) * (x - meanRSI)).Average();
            var stdDev = (decimal)Math.Sqrt((double)variance);
            var skewness = CalculateSkewness(recentRSI, meanRSI, stdDev);

            // Calculate percentile distributions
            var countAbove60 = recentRSI.Count(x => x > 60);
            var countBelow40 = recentRSI.Count(x => x < 40);
            var pctAbove60 = (decimal)countAbove60 / recentRSI.Count * 100;
            var pctBelow40 = (decimal)countBelow40 / recentRSI.Count * 100;

            // Determine trend type
            string trendType = "RANGING";
            if (meanRSI > 50 && skewness > MinSkewness && pctAbove60 >= MinTrendPercentage)
            {
                trendType = "UPTREND";
            }
            else if (meanRSI < 50 && skewness < -MinSkewness && pctBelow40 >= MinTrendPercentage)
            {
                trendType = "DOWNTREND";
            }

            var distanceFromMean = currentRSI - meanRSI;

            // Store indicators
            signal.Indicators["RSI"] = currentRSI;
            signal.Indicators["MeanRSI"] = meanRSI;
            signal.Indicators["StdDev"] = stdDev;
            signal.Indicators["Skewness"] = skewness;
            signal.Indicators["PctAbove60"] = pctAbove60;
            signal.Indicators["PctBelow40"] = pctBelow40;
            signal.Indicators["DistanceFromMean"] = distanceFromMean;

            // Update trend tracking
            _lastTrendType = trendType;

            // ═══════════════════════════════════════════════════════
            // POSITION MANAGEMENT
            // ═══════════════════════════════════════════════════════

            // === LONG POSITION ===
            if (_hasLongPosition)
            {
                // Check Stop Loss
                bool stopLossHit = currentBar.Low <= _longStopLoss;

                // Check Take Profit
                bool takeProfitHit = currentBar.High >= _longTakeProfit;

                // Check Distribution Reversal
                bool distributionReversal = trendType == "DOWNTREND";

                if (stopLossHit || takeProfitHit || distributionReversal)
                {
                    signal.Action = "SELL";

                    if (stopLossHit)
                    {
                        signal.Reason = $"Stop Loss Hit (Low:{currentBar.Low:F2} <= SL:{_longStopLoss:F2})";
                    }
                    else if (takeProfitHit)
                    {
                        signal.Reason = $"Take Profit Hit (High:{currentBar.High:F2} >= TP:{_longTakeProfit:F2})";
                    }
                    else
                    {
                        signal.Reason = $"Distribution Reversal (Trend:{trendType}, Mean:{meanRSI:F2}, Skew:{skewness:F3})";
                    }

                    _hasLongPosition = false;
                    _longEntryPrice = 0;
                    _longStopLoss = 0;
                    _longTakeProfit = 0;
                    _lastSellSignal = true;
                    _lastBuySignal = false;

                    return signal;
                }
            }
            else if (!_hasShortPosition && EnableLong)
            {
                // === LONG ENTRY CONDITIONS ===

                // 1. Pre-filters
                bool volatilityOk = stdDev >= MinRSIStdDev && stdDev <= MaxRSIStdDev;
                if (!volatilityOk)
                    return signal;

                // 2. Trend confirmation
                bool isUptrend = trendType == "UPTREND";
                if (!isUptrend)
                    return signal;

                // 3. Pullback condition
                bool isPullback = distanceFromMean < 0 && Math.Abs(distanceFromMean) <= PullbackThreshold;

                // 4. Not overbought
                bool notOverbought = currentRSI < RSIOverbought;

                // 5. ExRem logic
                bool signalValid = !_lastBuySignal || _lastSellSignal;

                if (isPullback && notOverbought && signalValid)
                {
                    signal.Action = "BUY";
                    signal.Reason = $"UPTREND Entry (Mean:{meanRSI:F2}, RSI:{currentRSI:F2}, " +
                                   $"Pullback:{distanceFromMean:F2}, Skew:{skewness:F3}, " +
                                   $"Above60:{pctAbove60:F1}%, StdDev:{stdDev:F2})";

                    _hasLongPosition = true;
                    _longEntryPrice = currentBar.Close;
                    _longStopLoss = currentBar.Low - StopLoss;
                    _longTakeProfit = _longEntryPrice + TargetProfit;
                    _lastBuySignal = true;
                    _lastSellSignal = false;

                    return signal;
                }
            }

            // === SHORT POSITION ===
            if (_hasShortPosition)
            {
                // Check Stop Loss
                bool stopLossHit = currentBar.High >= _shortStopLoss;

                // Check Take Profit
                bool takeProfitHit = currentBar.Low <= _shortTakeProfit;

                // Check Distribution Reversal
                bool distributionReversal = trendType == "UPTREND";

                if (stopLossHit || takeProfitHit || distributionReversal)
                {
                    signal.Action = "COVER";

                    if (stopLossHit)
                    {
                        signal.Reason = $"Stop Loss Hit (High:{currentBar.High:F2} >= SL:{_shortStopLoss:F2})";
                    }
                    else if (takeProfitHit)
                    {
                        signal.Reason = $"Take Profit Hit (Low:{currentBar.Low:F2} <= TP:{_shortTakeProfit:F2})";
                    }
                    else
                    {
                        signal.Reason = $"Distribution Reversal (Trend:{trendType}, Mean:{meanRSI:F2}, Skew:{skewness:F3})";
                    }

                    _hasShortPosition = false;
                    _shortEntryPrice = 0;
                    _shortStopLoss = 0;
                    _shortTakeProfit = 0;
                    _lastBuySignal = true;
                    _lastSellSignal = false;

                    return signal;
                }
            }
            else if (!_hasLongPosition && EnableShort)
            {
                // === SHORT ENTRY CONDITIONS ===

                // 1. Pre-filters
                bool volatilityOk = stdDev >= MinRSIStdDev && stdDev <= MaxRSIStdDev;
                if (!volatilityOk)
                    return signal;

                // 2. Trend confirmation
                bool isDowntrend = trendType == "DOWNTREND";
                if (!isDowntrend)
                    return signal;

                // 3. Pullback condition
                bool isPullback = distanceFromMean > 0 && distanceFromMean <= PullbackThreshold;

                // 4. Not oversold
                bool notOversold = currentRSI > RSIOversold;

                // 5. ExRem logic
                bool signalValid = !_lastSellSignal || _lastBuySignal;

                if (isPullback && notOversold && signalValid)
                {
                    signal.Action = "SHORT";
                    signal.Reason = $"DOWNTREND Entry (Mean:{meanRSI:F2}, RSI:{currentRSI:F2}, " +
                                   $"Pullback:{distanceFromMean:F2}, Skew:{skewness:F3}, " +
                                   $"Below40:{pctBelow40:F1}%, StdDev:{stdDev:F2})";

                    _hasShortPosition = true;
                    _shortEntryPrice = currentBar.Close;
                    _shortStopLoss = currentBar.High + StopLoss;
                    _shortTakeProfit = _shortEntryPrice - TargetProfit;
                    _lastSellSignal = true;
                    _lastBuySignal = false;

                    return signal;
                }
            }

            return signal;
        }

        // ═══════════════════════════════════════════════════════
        // INDICATOR CALCULATIONS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate RSI
        /// </summary>
        private List<decimal> CalculateRSI(List<decimal> prices, int period)
        {
            var result = new List<decimal>();
            var gains = new List<decimal>();
            var losses = new List<decimal>();

            // Calculate price changes
            for (int i = 1; i < prices.Count; i++)
            {
                var change = prices[i] - prices[i - 1];
                gains.Add(change > 0 ? change : 0);
                losses.Add(change < 0 ? Math.Abs(change) : 0);
            }

            // Calculate RSI using Wilder's smoothing
            decimal avgGain = 0;
            decimal avgLoss = 0;

            for (int i = 0; i < gains.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(50); // Neutral RSI for insufficient data
                    continue;
                }

                if (i == period - 1)
                {
                    // First average - simple average
                    avgGain = gains.Take(period).Average();
                    avgLoss = losses.Take(period).Average();
                }
                else
                {
                    // Subsequent averages - Wilder's smoothing
                    avgGain = (avgGain * (period - 1) + gains[i]) / period;
                    avgLoss = (avgLoss * (period - 1) + losses[i]) / period;
                }

                if (avgLoss == 0)
                {
                    result.Add(100);
                    continue;
                }

                var rs = avgGain / avgLoss;
                var rsi = 100 - (100 / (1 + rs));
                result.Add(rsi);
            }

            // Insert first value
            result.Insert(0, 50);

            return result;
        }

        /// <summary>
        /// Calculate Skewness
        /// </summary>
        private decimal CalculateSkewness(List<decimal> values, decimal mean, decimal stdDev)
        {
            if (stdDev == 0) return 0;

            var n = values.Count;
            var sum = values.Sum(x => (decimal)Math.Pow((double)((x - mean) / stdDev), 3));

            return sum / n;
        }
    }
}
