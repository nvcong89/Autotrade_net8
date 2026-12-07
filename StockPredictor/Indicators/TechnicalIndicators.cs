using System;
using System.Collections.Generic;
using System.Linq;
using StockPredictor.Models;

namespace StockPredictor.Indicators
{
    /// <summary>
    /// Tính toán các chỉ báo kỹ thuật
    /// </summary>
    public static class TechnicalIndicators
    {
        /// <summary>
        /// Tính SMA (Simple Moving Average)
        /// </summary>
        public static List<decimal> CalculateSMA(List<decimal> data, int period)
        {
            var result = new List<decimal>();

            for (int i = 0; i < data.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var sum = 0m;
                for (int j = 0; j < period; j++)
                {
                    sum += data[i - j];
                }

                result.Add(sum / period);
            }

            return result;
        }

        /// <summary>
        /// Tính EMA (Exponential Moving Average)
        /// </summary>
        public static List<decimal> CalculateEMA(List<decimal> data, int period)
        {
            var result = new List<decimal>();
            var multiplier = 2m / (period + 1);

            // First EMA = SMA
            var sma = data.Take(period).Average();
            result.Add(sma);

            for (int i = period; i < data.Count; i++)
            {
                var ema = (data[i] - result[^1]) * multiplier + result[^1];
                result.Add(ema);
            }

            return result;
        }

        /// <summary>
        /// Tính RSI (Relative Strength Index)
        /// </summary>
        public static List<decimal> CalculateRSI(List<decimal> prices, int period = 14)
        {
            var result = new List<decimal>();
            var gains = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = 1; i < prices.Count; i++)
            {
                var change = prices[i] - prices[i - 1];
                gains.Add(change > 0 ? change : 0);
                losses.Add(change < 0 ? Math.Abs(change) : 0);
            }

            for (int i = 0; i < gains.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(50); // Default RSI
                    continue;
                }

                var avgGain = gains.Skip(i - period + 1).Take(period).Average();
                var avgLoss = losses.Skip(i - period + 1).Take(period).Average();

                if (avgLoss == 0)
                {
                    result.Add(100);
                    continue;
                }

                var rs = avgGain / avgLoss;
                var rsi = 100 - (100 / (1 + rs));
                result.Add(rsi);
            }

            return result;
        }

        /// <summary>
        /// Tính ATR (Average True Range)
        /// </summary>
        public static List<decimal> CalculateATR(List<BarData> bars, int period = 14)
        {
            var result = new List<decimal>();
            var trueRanges = new List<decimal>();

            for (int i = 0; i < bars.Count; i++)
            {
                decimal tr;

                if (i == 0)
                {
                    tr = bars[i].High - bars[i].Low;
                }
                else
                {
                    var hl = bars[i].High - bars[i].Low;
                    var hc = Math.Abs(bars[i].High - bars[i - 1].Close);
                    var lc = Math.Abs(bars[i].Low - bars[i - 1].Close);

                    tr = Math.Max(hl, Math.Max(hc, lc));
                }

                trueRanges.Add(tr);
            }

            // Calculate ATR as SMA of TR
            for (int i = 0; i < trueRanges.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var atr = trueRanges.Skip(i - period + 1).Take(period).Average();
                result.Add(atr);
            }

            return result;
        }

        /// <summary>
        /// Tính Bollinger Bands
        /// </summary>
        public static (List<decimal> Upper, List<decimal> Middle, List<decimal> Lower) CalculateBollingerBands(
            List<decimal> prices, int period = 20, decimal stdDev = 2)
        {
            var upper = new List<decimal>();
            var middle = new List<decimal>();
            var lower = new List<decimal>();

            for (int i = 0; i < prices.Count; i++)
            {
                if (i < period - 1)
                {
                    upper.Add(0);
                    middle.Add(0);
                    lower.Add(0);
                    continue;
                }

                var slice = prices.Skip(i - period + 1).Take(period).ToList();
                var sma = slice.Average();
                var std = CalculateStdDev(slice);

                middle.Add(sma);
                upper.Add(sma + stdDev * std);
                lower.Add(sma - stdDev * std);
            }

            return (upper, middle, lower);
        }

        /// <summary>
        /// Tính Standard Deviation
        /// </summary>
        public static decimal CalculateStdDev(List<decimal> data)
        {
            if (data.Count == 0) return 0;

            var avg = data.Average();
            var sumOfSquares = data.Sum(x => (x - avg) * (x - avg));

            return (decimal)Math.Sqrt((double)(sumOfSquares / data.Count));
        }

        /// <summary>
        /// Tính ROC (Rate of Change)
        /// </summary>
        public static List<decimal> CalculateROC(List<decimal> prices, int period)
        {
            var result = new List<decimal>();

            for (int i = 0; i < prices.Count; i++)
            {
                if (i < period)
                {
                    result.Add(0);
                    continue;
                }

                var roc = ((prices[i] - prices[i - period]) / prices[i - period]) * 100;
                result.Add(roc);
            }

            return result;
        }
    }
}
