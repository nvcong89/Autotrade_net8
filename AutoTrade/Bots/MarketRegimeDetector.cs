using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Utils;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Market Regime Detection Engine
    /// Phân loại thị trường: Trending, Ranging, Volatility
    /// </summary>
    public class MarketRegimeDetector
    {
        // ═══════════════════════════════════════════════════════
        // MAIN DETECTION METHOD
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Detect current market regime
        /// </summary>
        public RegimeDetectionResult DetectRegime(List<Bar> bars)
        {
            if (bars == null || bars.Count < 50)
            {
                Logger.Warning($"[Regime] ⚠️  Not enough data for regime detection");
                return new RegimeDetectionResult
                {
                    PrimaryRegime = MarketRegime.Sideways,
                    TrendScore = 0,
                    VolatilityScore = 50,
                    RegimeConfidence = 0,
                    Description = "Insufficient data"
                };
            }

            var result = new RegimeDetectionResult();
            var scores = new Dictionary<MarketRegime, double>();

            Logger.Info($"[Regime] ═══════════════════════════════════════");
            Logger.Info($"[Regime] 🔍 DETECTING MARKET REGIME");
            Logger.Info($"[Regime] ═══════════════════════════════════════");

            // Sắp xếp theo thời gian giảm dần (newest first)
            var sortedBars = bars.OrderByDescending(b => b.OpenTime).ToList();

            // ═══════════════════════════════════════════════════════
            // METHOD 1: TREND ANALYSIS
            // ═══════════════════════════════════════════════════════

            var trendScore = AnalyzeTrend(sortedBars);
            result.TrendScore = trendScore;

            Logger.Info($"[Regime] 📈 Trend Score: {trendScore:+0.00;-0.00} (-100=Down, +100=Up)");

            // ═══════════════════════════════════════════════════════
            // METHOD 2: VOLATILITY ANALYSIS
            // ═══════════════════════════════════════════════════════

            var volatilityScore = AnalyzeVolatility(sortedBars);
            result.VolatilityScore = volatilityScore;

            Logger.Info($"[Regime] 💥 Volatility Score: {volatilityScore:F2} (0=Low, 100=High)");

            // ═══════════════════════════════════════════════════════
            // METHOD 3: ADX (Trend Strength)
            // ═══════════════════════════════════════════════════════

            var adx = CalculateADX(sortedBars, 14);
            Logger.Info($"[Regime] 📊 ADX(14): {adx:F2} (>25=Trending, <20=Ranging)");

            // ═══════════════════════════════════════════════════════
            // CLASSIFY REGIME
            // ═══════════════════════════════════════════════════════

            // Trend classification
            if (Math.Abs(trendScore) >= 60 && adx > 25)
            {
                // Strong trend
                if (trendScore > 0)
                {
                    scores[MarketRegime.StrongUptrend] = 100;
                    result.PrimaryRegime = MarketRegime.StrongUptrend;
                }
                else
                {
                    scores[MarketRegime.StrongDowntrend] = 100;
                    result.PrimaryRegime = MarketRegime.StrongDowntrend;
                }
            }
            else if (Math.Abs(trendScore) >= 30 && adx > 20)
            {
                // Weak trend
                if (trendScore > 0)
                {
                    scores[MarketRegime.WeakUptrend] = 70;
                    result.PrimaryRegime = MarketRegime.WeakUptrend;
                }
                else
                {
                    scores[MarketRegime.WeakDowntrend] = 70;
                    result.PrimaryRegime = MarketRegime.WeakDowntrend;
                }
            }
            else
            {
                // Sideways
                scores[MarketRegime.Sideways] = 80;
                result.PrimaryRegime = MarketRegime.Sideways;
            }

            // Volatility classification
            if (volatilityScore > 70)
            {
                scores[MarketRegime.HighVolatility] = volatilityScore;
                result.SecondaryRegime = MarketRegime.HighVolatility;
            }
            else if (volatilityScore < 30)
            {
                scores[MarketRegime.LowVolatility] = 100 - volatilityScore;
                result.SecondaryRegime = MarketRegime.LowVolatility;
            }
            else
            {
                result.SecondaryRegime = result.PrimaryRegime;
            }

            result.RegimeScores = scores;
            result.RegimeConfidence = scores.Values.Max();
            result.Description = GenerateRegimeDescription(result);

            Logger.Info($"[Regime] ═══════════════════════════════════════");
            Logger.Success($"[Regime] 🎯 DETECTED REGIME:");
            Logger.Info($"[Regime]    Primary:      {result.PrimaryRegime}");
            Logger.Info($"[Regime]    Secondary:    {result.SecondaryRegime}");
            Logger.Info($"[Regime]    Confidence:   {result.RegimeConfidence:F2}%");
            Logger.Info($"[Regime]    Description:  {result.Description}");
            Logger.Info($"[Regime] ═══════════════════════════════════════\n");

            return result;
        }

        // ═══════════════════════════════════════════════════════
        // TREND ANALYSIS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Analyze trend strength and direction
        /// Return: -100 (strong down) to +100 (strong up)
        /// </summary>
        private double AnalyzeTrend(List<Bar> bars)
        {
            double score = 0;
            int factors = 0;

            // ═══════════════════════════════════════════════════════
            // 1. LINEAR REGRESSION SLOPE
            // ═══════════════════════════════════════════════════════

            var recent20 = bars.Take(20).ToList();
            double slope = CalculateTrendSlope(recent20);

            // Normalize slope to -100 to +100
            double slopeScore = Math.Max(-100, Math.Min(100, slope * 1000));
            score += slopeScore;
            factors++;

            Logger.Info($"[Regime] Slope score: {slopeScore:F2}");

            // ═══════════════════════════════════════════════════════
            // 2. SMA ALIGNMENT
            // ═══════════════════════════════════════════════════════

            var closes = bars.Select(b => (double)b.Close).ToList();
            var sma5 = CalculateSMA(closes, 5);
            var sma10 = CalculateSMA(closes, 10);
            var sma20 = CalculateSMA(closes, 20);
            var sma50 = CalculateSMA(closes, 50);

            double alignmentScore = 0;

            // Perfect bullish alignment
            if (sma5 > sma10 && sma10 > sma20 && sma20 > sma50)
            {
                alignmentScore = 100;
            }
            // Perfect bearish alignment
            else if (sma5 < sma10 && sma10 < sma20 && sma20 < sma50)
            {
                alignmentScore = -100;
            }
            // Partial alignment
            else
            {
                int bullishCount = 0;
                int bearishCount = 0;

                if (sma5 > sma10) bullishCount++; else bearishCount++;
                if (sma10 > sma20) bullishCount++; else bearishCount++;
                if (sma20 > sma50) bullishCount++; else bearishCount++;

                alignmentScore = (bullishCount - bearishCount) * 33.33;
            }

            score += alignmentScore;
            factors++;

            Logger.Info($"[Regime] SMA alignment score: {alignmentScore:F2}");

            // ═══════════════════════════════════════════════════════
            // 3. HIGHER HIGHS / LOWER LOWS
            // ═══════════════════════════════════════════════════════

            var recent10 = bars.Take(10).ToList();
            int higherHighs = 0;
            int lowerLows = 0;

            for (int i = 1; i < recent10.Count; i++)
            {
                if (recent10[i].High > recent10[i - 1].High)
                    higherHighs++;
                if (recent10[i].Low < recent10[i - 1].Low)
                    lowerLows++;
            }

            double hhllScore = (higherHighs - lowerLows) * 10;
            score += hhllScore;
            factors++;

            Logger.Info($"[Regime] HH/LL score: {hhllScore:F2} (HH:{higherHighs}, LL:{lowerLows})");

            // ═══════════════════════════════════════════════════════
            // 4. PRICE vs SMA50
            // ═══════════════════════════════════════════════════════

            var currentPrice = (double)bars[0].Close;
            double distanceFromSMA50 = ((currentPrice - sma50) / sma50) * 100;
            double priceScore = Math.Max(-50, Math.Min(50, distanceFromSMA50 * 2));

            score += priceScore;
            factors++;

            Logger.Info($"[Regime] Price vs SMA50: {distanceFromSMA50:+0.00;-0.00}% (score: {priceScore:F2})");

            // Average all factors
            return score / factors;
        }

        // ═══════════════════════════════════════════════════════
        // VOLATILITY ANALYSIS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Analyze volatility level
        /// Return: 0 (low) to 100 (high)
        /// </summary>
        private double AnalyzeVolatility(List<Bar> bars)
        {
            double score = 0;
            int factors = 0;

            // ═══════════════════════════════════════════════════════
            // 1. ATR RATIO
            // ═══════════════════════════════════════════════════════

            var atr14 = CalculateATR(bars, 14);
            var currentPrice = (double)bars[0].Close;
            var atrRatio = (atr14 / currentPrice) * 100;

            // Normalize to 0-100
            double atrScore = Math.Min(100, atrRatio * 10);
            score += atrScore;
            factors++;

            Logger.Info($"[Regime] ATR ratio: {atrRatio:F2}% (score: {atrScore:F2})");

            // ═══════════════════════════════════════════════════════
            // 2. BOLLINGER BAND WIDTH
            // ═══════════════════════════════════════════════════════

            var closes = bars.Take(20).Select(b => (double)b.Close).ToList();
            var sma20 = CalculateSMA(closes, 20);
            var stdDev = CalculateStdDev(closes, sma20);

            var bbWidth = (stdDev * 4 / sma20) * 100;
            double bbScore = Math.Min(100, bbWidth * 5);

            score += bbScore;
            factors++;

            Logger.Info($"[Regime] BB width: {bbWidth:F2}% (score: {bbScore:F2})");

            // ═══════════════════════════════════════════════════════
            // 3. TRUE RANGE VARIANCE
            // ═══════════════════════════════════════════════════════

            var recent20 = bars.Take(20).ToList();
            var trueRanges = new List<double>();

            for (int i = 0; i < recent20.Count - 1; i++)
            {
                var current = recent20[i];
                var previous = recent20[i + 1];

                var tr = Math.Max(
                    (double)(current.High - current.Low),
                    Math.Max(
                        Math.Abs((double)(current.High - previous.Close)),
                        Math.Abs((double)(current.Low - previous.Close))
                    )
                );

                trueRanges.Add(tr);
            }

            var avgTR = trueRanges.Average();
            var trVariance = trueRanges.Sum(tr => Math.Pow(tr - avgTR, 2)) / trueRanges.Count;
            var trStdDev = Math.Sqrt(trVariance);
            var coefficientOfVariation = (trStdDev / avgTR) * 100;

            double cvScore = Math.Min(100, coefficientOfVariation * 2);
            score += cvScore;
            factors++;

            Logger.Info($"[Regime] TR variance: {coefficientOfVariation:F2}% (score: {cvScore:F2})");

            return score / factors;
        }

        // ═══════════════════════════════════════════════════════
        // ADX CALCULATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate Average Directional Index (ADX)
        /// Measures trend strength (0-100)
        /// </summary>
        private double CalculateADX(List<Bar> bars, int period)
        {
            if (bars.Count < period + 1) return 0;

            var plusDM = new List<double>();
            var minusDM = new List<double>();
            var tr = new List<double>();

            // Calculate +DM, -DM, TR
            for (int i = 0; i < period; i++)
            {
                var current = bars[i];
                var previous = bars[i + 1];

                var highDiff = (double)(current.High - previous.High);
                var lowDiff = (double)(previous.Low - current.Low);

                plusDM.Add(highDiff > lowDiff && highDiff > 0 ? highDiff : 0);
                minusDM.Add(lowDiff > highDiff && lowDiff > 0 ? lowDiff : 0);

                var trValue = Math.Max(
                    (double)(current.High - current.Low),
                    Math.Max(
                        Math.Abs((double)(current.High - previous.Close)),
                        Math.Abs((double)(current.Low - previous.Close))
                    )
                );

                tr.Add(trValue);
            }

            // Smooth values
            var smoothedPlusDM = plusDM.Average();
            var smoothedMinusDM = minusDM.Average();
            var smoothedTR = tr.Average();

            if (smoothedTR == 0) return 0;

            // Calculate +DI and -DI
            var plusDI = (smoothedPlusDM / smoothedTR) * 100;
            var minusDI = (smoothedMinusDM / smoothedTR) * 100;

            // Calculate DX
            var diSum = plusDI + minusDI;
            if (diSum == 0) return 0;

            var dx = Math.Abs(plusDI - minusDI) / diSum * 100;

            return dx;
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        private double CalculateTrendSlope(List<Bar> bars)
        {
            int n = bars.Count;
            if (n < 2) return 0;

            double sumX = 0, sumY = 0, sumXY = 0, sumX2 = 0;

            for (int i = 0; i < n; i++)
            {
                double x = i;
                double y = (double)bars[n - 1 - i].Close; // Reverse order

                sumX += x;
                sumY += y;
                sumXY += x * y;
                sumX2 += x * x;
            }

            double slope = (n * sumXY - sumX * sumY) / (n * sumX2 - sumX * sumX);
            return slope;
        }

        private double CalculateSMA(List<double> values, int period)
        {
            if (values.Count < period) return values.Average();
            return values.Take(period).Average();
        }

        private double CalculateATR(List<Bar> bars, int period)
        {
            if (bars.Count < period + 1) return 0;

            double sum = 0;
            for (int i = 0; i < period; i++)
            {
                var current = bars[i];
                var previous = bars[i + 1];

                var tr = Math.Max(
                    (double)(current.High - current.Low),
                    Math.Max(
                        Math.Abs((double)(current.High - previous.Close)),
                        Math.Abs((double)(current.Low - previous.Close))
                    )
                );

                sum += tr;
            }

            return sum / period;
        }

        private double CalculateStdDev(List<double> values, double mean)
        {
            if (values.Count == 0) return 0;

            double sumSquares = values.Sum(v => Math.Pow(v - mean, 2));
            return Math.Sqrt(sumSquares / values.Count);
        }

        private string GenerateRegimeDescription(RegimeDetectionResult result)
        {
            var desc = result.PrimaryRegime switch
            {
                MarketRegime.StrongUptrend => "Strong upward momentum - Follow the trend",
                MarketRegime.WeakUptrend => "Weak uptrend - Cautious bullish",
                MarketRegime.Sideways => "Ranging market - Mean reversion strategy",
                MarketRegime.WeakDowntrend => "Weak downtrend - Cautious bearish",
                MarketRegime.StrongDowntrend => "Strong downward momentum - Follow the trend",
                _ => "Undefined regime"
            };

            if (result.SecondaryRegime == MarketRegime.HighVolatility)
            {
                desc += " | High volatility - Wider stops recommended";
            }
            else if (result.SecondaryRegime == MarketRegime.LowVolatility)
            {
                desc += " | Low volatility - Potential breakout coming";
            }

            return desc;
        }

        // ═══════════════════════════════════════════════════════
        // TRADING RECOMMENDATIONS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get trading recommendation based on regime
        /// </summary>
        public string GetTradingRecommendation(RegimeDetectionResult regime)
        {
            return regime.PrimaryRegime switch
            {
                MarketRegime.StrongUptrend =>
                    "✅ LONG bias - Trend following strategy\n" +
                    "   • Buy dips to support levels\n" +
                    "   • Avoid shorting against trend\n" +
                    "   • Trail stops to protect profits",

                MarketRegime.WeakUptrend =>
                    "⚠️  Cautious LONG bias\n" +
                    "   • Wait for confirmation before entry\n" +
                    "   • Tighter stops recommended\n" +
                    "   • Watch for reversal signals",

                MarketRegime.Sideways =>
                    "🔄 Range trading strategy\n" +
                    "   • Buy at support, sell at resistance\n" +
                    "   • Mean reversion approach\n" +
                    "   • Avoid breakout trades",

                MarketRegime.WeakDowntrend =>
                    "⚠️  Cautious SHORT bias\n" +
                    "   • Wait for confirmation before entry\n" +
                    "   • Tighter stops recommended\n" +
                    "   • Watch for reversal signals",

                MarketRegime.StrongDowntrend =>
                    "✅ SHORT bias - Trend following strategy\n" +
                    "   • Sell rallies to resistance levels\n" +
                    "   • Avoid buying against trend\n" +
                    "   • Trail stops to protect profits",

                _ => "⚠️  Undefined regime - Stay cautious"
            };
        }
    }
}
