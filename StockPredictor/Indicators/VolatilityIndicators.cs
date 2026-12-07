using System;
using System.Collections.Generic;
using System.Linq;
using StockPredictor.Models;

namespace StockPredictor.Indicators
{
    /// <summary>
    /// Các chỉ báo volatility nâng cao
    /// </summary>
    public static class VolatilityIndicators
    {
        /// <summary>
        /// Garman-Klass Volatility
        /// </summary>
        public static List<decimal> CalculateGarmanKlassVolatility(List<BarData> bars, int period = 10)
        {
            var result = new List<decimal>();

            for (int i = 0; i < bars.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var sumGK = 0.0;
                for (int j = 0; j < period; j++)
                {
                    var bar = bars[i - j];
                    var hl = Math.Log((double)(bar.High / bar.Low));
                    var oc = Math.Log((double)(bar.Close / bar.Open));

                    sumGK += 0.5 * hl * hl - (2 * Math.Log(2) - 1) * oc * oc;
                }

                var gkVol = Math.Sqrt(sumGK / period);
                result.Add((decimal)gkVol);
            }

            return result;
        }

        /// <summary>
        /// Historical Volatility (Annualized)
        /// </summary>
        public static List<decimal> CalculateHistoricalVolatility(List<decimal> prices, int period = 20)
        {
            var result = new List<decimal>();
            var returns = new List<decimal>();

            // Calculate returns
            for (int i = 1; i < prices.Count; i++)
            {
                var ret = (prices[i] - prices[i - 1]) / prices[i - 1];
                returns.Add(ret);
            }

            // Calculate rolling volatility
            for (int i = 0; i < returns.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var slice = returns.Skip(i - period + 1).Take(period).ToList();
                var std = TechnicalIndicators.CalculateStdDev(slice);

                // Annualize (252 trading days)
                var annualizedVol = std * (decimal)Math.Sqrt(252) * 100;
                result.Add(annualizedVol);
            }

            return result;
        }

        /// <summary>
        /// Parkinson Volatility
        /// </summary>
        public static List<decimal> CalculateParkinsonVolatility(List<BarData> bars, int period = 20)
        {
            var result = new List<decimal>();

            for (int i = 0; i < bars.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var sumHL = 0.0;
                for (int j = 0; j < period; j++)
                {
                    var bar = bars[i - j];
                    var hl = Math.Log((double)(bar.High / bar.Low));
                    sumHL += hl * hl;
                }

                var parkinson = Math.Sqrt(sumHL / (4 * period * Math.Log(2)));
                result.Add((decimal)parkinson * (decimal)Math.Sqrt(252) * 100);
            }

            return result;
        }

        /// <summary>
        /// Volatility of Volatility
        /// </summary>
        public static List<decimal> CalculateVolatilityOfVolatility(List<decimal> volatility, int period = 10)
        {
            var result = new List<decimal>();

            for (int i = 0; i < volatility.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var slice = volatility.Skip(i - period + 1).Take(period).ToList();
                var volOfVol = TechnicalIndicators.CalculateStdDev(slice);
                result.Add(volOfVol);
            }

            return result;
        }
    }
}
