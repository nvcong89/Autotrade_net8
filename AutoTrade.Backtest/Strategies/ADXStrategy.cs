using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// ADX + MACD + RSI backtest strategy (giống ADXBot1m)
    /// </summary>
    public class ADXStrategy : IBacktestStrategy
    {
        public string Name => "ADX + MACD + RSI Strategy";

        // Parameters
        public int MACDFast { get; set; } = 1;
        public int MACDSlow { get; set; } = 100;
        public int MACDSignal { get; set; } = 9;
        public int RSIPeriod { get; set; } = 14;
        public int ADXPeriod { get; set; } = 8;
        public decimal ADXBuyThreshold { get; set; } = 35;
        public decimal ADXSellThreshold { get; set; } = 45;
        public decimal RSIBuyMin { get; set; } = 30;
        public decimal RSIBuyMax { get; set; } = 70;
        public decimal RSISellMin { get; set; } = 30;
        public decimal RSISellMax { get; set; } = 70;

        private bool _hasPosition = false;

        public SignalResult GetSignal(List<Bar> bars, int currentIndex)
        {
            var signal = new SignalResult();

            // Need enough data
            int requiredBars = Math.Max(Math.Max(MACDSlow, RSIPeriod), ADXPeriod) + 50;
            if (bars.Count < requiredBars)
                return signal;

            // Calculate indicators
            var closes = bars.Select(b => b.Close).ToList();
            var highs = bars.Select(b => b.High).ToList();
            var lows = bars.Select(b => b.Low).ToList();

            var macdLine = CalculateMACD(closes, MACDFast, MACDSlow);
            var signalLine = CalculateEMA(macdLine, MACDSignal);
            var rsi = CalculateRSI(closes, RSIPeriod);
            var adx = CalculateADX(highs, lows, closes, ADXPeriod);

            var currentMACD = macdLine[currentIndex];
            var currentSignal = signalLine[currentIndex];
            var currentRSI = rsi[currentIndex];
            var currentADX = adx[currentIndex];

            var prevMACD = currentIndex > 0 ? macdLine[currentIndex - 1] : 0;
            var prevSignal = currentIndex > 0 ? signalLine[currentIndex - 1] : 0;

            // Store indicators
            signal.Indicators["MACD"] = currentMACD;
            signal.Indicators["Signal"] = currentSignal;
            signal.Indicators["RSI"] = currentRSI;
            signal.Indicators["ADX"] = currentADX;

            // BUY Signal
            if (!_hasPosition)
            {
                bool macdCrossover = prevMACD <= prevSignal && currentMACD > currentSignal;
                bool rsiInRange = currentRSI >= RSIBuyMin && currentRSI <= RSIBuyMax;
                bool adxStrong = currentADX >= ADXBuyThreshold;

                if (macdCrossover && rsiInRange && adxStrong)
                {
                    signal.Action = "BUY";
                    signal.Reason = $"MACD Crossover + RSI:{currentRSI:F1} + ADX:{currentADX:F1}";
                    _hasPosition = true;
                }
            }
            // SELL Signal
            else
            {
                bool macdCrossunder = prevMACD >= prevSignal && currentMACD < currentSignal;
                bool rsiInRange = currentRSI >= RSISellMin && currentRSI <= RSISellMax;
                bool adxStrong = currentADX >= ADXSellThreshold;

                if (macdCrossunder && rsiInRange && adxStrong)
                {
                    signal.Action = "SELL";
                    signal.Reason = $"MACD Crossunder + RSI:{currentRSI:F1} + ADX:{currentADX:F1}";
                    _hasPosition = false;
                }
            }

            return signal;
        }

        private List<decimal> CalculateEMA(List<decimal> data, int period)
        {
            var result = new List<decimal>();
            var multiplier = 2m / (period + 1);

            for (int i = 0; i < data.Count; i++)
            {
                if (i == 0)
                {
                    result.Add(data[i]);
                }
                else
                {
                    var ema = (data[i] - result[i - 1]) * multiplier + result[i - 1];
                    result.Add(ema);
                }
            }

            return result;
        }

        private List<decimal> CalculateMACD(List<decimal> prices, int fastPeriod, int slowPeriod)
        {
            var emaFast = CalculateEMA(prices, fastPeriod);
            var emaSlow = CalculateEMA(prices, slowPeriod);

            var macd = new List<decimal>();
            for (int i = 0; i < prices.Count; i++)
            {
                macd.Add(emaFast[i] - emaSlow[i]);
            }

            return macd;
        }

        private List<decimal> CalculateRSI(List<decimal> prices, int period)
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
                    result.Add(50);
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

            result.Insert(0, 50);
            return result;
        }

        private List<decimal> CalculateADX(List<decimal> highs, List<decimal> lows, List<decimal> closes, int period)
        {
            var result = new List<decimal>();
            var trList = new List<decimal>();
            var plusDM = new List<decimal>();
            var minusDM = new List<decimal>();

            // Calculate TR, +DM, -DM
            for (int i = 1; i < closes.Count; i++)
            {
                var tr = Math.Max(highs[i] - lows[i],
                         Math.Max(Math.Abs(highs[i] - closes[i - 1]),
                                 Math.Abs(lows[i] - closes[i - 1])));
                trList.Add(tr);

                var upMove = highs[i] - highs[i - 1];
                var downMove = lows[i - 1] - lows[i];

                plusDM.Add(upMove > downMove && upMove > 0 ? upMove : 0);
                minusDM.Add(downMove > upMove && downMove > 0 ? downMove : 0);
            }

            // Calculate smoothed values
            var smoothedTR = new List<decimal>();
            var smoothedPlusDM = new List<decimal>();
            var smoothedMinusDM = new List<decimal>();

            for (int i = 0; i < trList.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                if (i == period - 1)
                {
                    smoothedTR.Add(trList.Skip(i - period + 1).Take(period).Sum());
                    smoothedPlusDM.Add(plusDM.Skip(i - period + 1).Take(period).Sum());
                    smoothedMinusDM.Add(minusDM.Skip(i - period + 1).Take(period).Sum());
                }
                else
                {
                    smoothedTR.Add(smoothedTR.Last() - (smoothedTR.Last() / period) + trList[i]);
                    smoothedPlusDM.Add(smoothedPlusDM.Last() - (smoothedPlusDM.Last() / period) + plusDM[i]);
                    smoothedMinusDM.Add(smoothedMinusDM.Last() - (smoothedMinusDM.Last() / period) + minusDM[i]);
                }

                var plusDI = smoothedTR.Last() > 0 ? 100 * smoothedPlusDM.Last() / smoothedTR.Last() : 0;
                var minusDI = smoothedTR.Last() > 0 ? 100 * smoothedMinusDM.Last() / smoothedTR.Last() : 0;

                var dx = (plusDI + minusDI) > 0 ? 100 * Math.Abs(plusDI - minusDI) / (plusDI + minusDI) : 0;
                result.Add(dx);
            }

            // Smooth DX to get ADX
            var adx = CalculateEMA(result, period);

            return adx;
        }
    }
}
