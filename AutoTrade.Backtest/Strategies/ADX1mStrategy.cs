using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// 1m ADX Strategy - Converted from AmiBroker AFL
    /// Complex strategy using MACD, RSI, ADX with KJ lines
    /// </summary>
    public class ADX1mStrategy : IBacktestStrategy
    {
        public string Name => "1m ADX Strategy (KJ + MACD + RSI)";

        // MACD Parameters
        public int MACDFast { get; set; } = 1;
        public int MACDSlow { get; set; } = 100;

        // KJ Parameters for MACD
        public int M { get; set; } = 20;
        public int N { get; set; } = 240;

        // RSI Parameters
        public int RSIPeriod { get; set; } = 14;

        // KJ Parameters for RSI
        public int M1 { get; set; } = 3;
        public int N1 { get; set; } = 23;

        // ADX Parameters
        public int ADXPeriod { get; set; } = 8;
        public decimal ADXBuyThreshold { get; set; } = 35;
        public decimal ADXSellThreshold { get; set; } = 45;

        // RSI EMA Parameters
        public int RSIEMAFast { get; set; } = 3;
        public int RSIEMASlow { get; set; } = 34;

        // Stop Loss
        public decimal StopLossPoints { get; set; } = 50;

        // Trading hours restriction
        public int CloseHour { get; set; } = 14;
        public int CloseMinute { get; set; } = 26;
        public int ForceCloseMinute { get; set; } = 27;

        // State variables
        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private decimal _longStopLoss = 0;
        private decimal _shortStopLoss = 0;
        private decimal _longEntryPrice = 0;
        private decimal _shortEntryPrice = 0;

        private bool _longDirection = true;
        private bool _shortDirection = false;

        public string GetDescription()
        {
            return $"1m ADX Strategy (MACD:{MACDFast}/{MACDSlow}, RSI:{RSIPeriod}, ADX:{ADXPeriod}, SL:{StopLossPoints})";
        }

        public Dictionary<string, object> GetParameters()
        {
            return new Dictionary<string, object>
            {
                { "MACDFast", MACDFast },
                { "MACDSlow", MACDSlow },
                { "M", M },
                { "N", N },
                { "RSIPeriod", RSIPeriod },
                { "M1", M1 },
                { "N1", N1 },
                { "ADXPeriod", ADXPeriod },
                { "ADXBuyThreshold", ADXBuyThreshold },
                { "ADXSellThreshold", ADXSellThreshold },
                { "StopLossPoints", StopLossPoints }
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
            _longStopLoss = 0;
            _shortStopLoss = 0;
            _longEntryPrice = 0;
            _shortEntryPrice = 0;
        }

        public SignalResult GetSignal(List<Bar> bars, int currentIndex)
        {
            var signal = new SignalResult();

            // Need enough data
            int requiredBars = Math.Max(Math.Max(MACDSlow, N), N1) + 50;
            if (currentIndex < requiredBars)
                return signal;

            var currentBar = bars[currentIndex];
            var currentTime = currentBar.CloseTime;

            // Check trading hours restriction
            bool afterCloseTime = currentTime.Hour == CloseHour && currentTime.Minute > CloseMinute;
            bool forceClose = currentTime.Hour == CloseHour && currentTime.Minute >= ForceCloseMinute;

            // Calculate all indicators
            var closes = bars.Take(currentIndex + 1).Select(b => b.Close).ToList();
            var highs = bars.Take(currentIndex + 1).Select(b => b.High).ToList();
            var lows = bars.Take(currentIndex + 1).Select(b => b.Low).ToList();

            // A = MACD(1,100)
            var macdLine = CalculateMACD(closes, MACDFast, MACDSlow);
            var A = macdLine[currentIndex];

            // KJA = (HHV(A,M)+LLV(A,M))/2
            var KJA = (HHV(macdLine, currentIndex, M) + LLV(macdLine, currentIndex, M)) / 2;

            // KJB = (HHV(A,N)+LLV(A,N))/2
            var KJB = (HHV(macdLine, currentIndex, N) + LLV(macdLine, currentIndex, N)) / 2;

            // A1 = RSI(14)
            var rsiValues = CalculateRSI(closes, RSIPeriod);
            var A1 = rsiValues[currentIndex];

            // KJA1 = (HHV(A1,M1)+LLV(A1,M1))/2
            var KJA1 = (HHV(rsiValues, currentIndex, M1) + LLV(rsiValues, currentIndex, M1)) / 2;

            // KJB1 = (HHV(A1,N1)+LLV(A1,N1))/2
            var KJB1 = (HHV(rsiValues, currentIndex, N1) + LLV(rsiValues, currentIndex, N1)) / 2;

            // ADX(8)
            var adxValues = CalculateADX(highs, lows, closes, ADXPeriod);
            var currentADX = adxValues[currentIndex];

            // EMA(RSI(14),3) and EMA(RSI(14),34)
            var rsiEMAFast = CalculateEMA(rsiValues, RSIEMAFast);
            var rsiEMASlow = CalculateEMA(rsiValues, RSIEMASlow);
            var currentRSIEMAFast = rsiEMAFast[currentIndex];
            var currentRSIEMASlow = rsiEMASlow[currentIndex];

            // Store indicators
            signal.Indicators["MACD"] = A;
            signal.Indicators["KJA"] = KJA;
            signal.Indicators["KJB"] = KJB;
            signal.Indicators["RSI"] = A1;
            signal.Indicators["KJA1"] = KJA1;
            signal.Indicators["KJB1"] = KJB1;
            signal.Indicators["ADX"] = currentADX;
            signal.Indicators["RSI_EMA_Fast"] = currentRSIEMAFast;
            signal.Indicators["RSI_EMA_Slow"] = currentRSIEMASlow;

            // Buy0 = KJA > KJB AND KJA1 > KJB1 AND adx(8) > 35 AND EMA(RSI(14),3) > EMA(RSI(14),34)
            bool Buy0 = KJA > KJB &&
                       KJA1 > KJB1 &&
                       currentADX > ADXBuyThreshold &&
                       currentRSIEMAFast > currentRSIEMASlow;

            // Sell0 = KJA < KJB AND KJA1 < KJB1 AND adx(8) > 45 AND EMA(RSI(14),3) < EMA(RSI(14),34)
            bool Sell0 = KJA < KJB &&
                        KJA1 < KJB1 &&
                        currentADX > ADXSellThreshold &&
                        currentRSIEMAFast < currentRSIEMASlow;

            // ============================================
            // LONG POSITION LOGIC
            // ============================================

            if (!_hasLongPosition && !_hasShortPosition)
            {
                // Buyok = Buy0 AND NOT (HOUR()==14 AND MINUTE() > 22)
                bool Buyok = Buy0 && !afterCloseTime && _longDirection;

                if (Buyok)
                {
                    // Entry Long
                    signal.Action = "BUY";
                    signal.Reason = $"KJA>{KJB:F2}, KJA1>{KJB1:F2}, ADX:{currentADX:F1}, RSI_EMA:{currentRSIEMAFast:F1}>{currentRSIEMASlow:F1}";

                    _hasLongPosition = true;
                    _longEntryPrice = currentBar.Close;
                    _longStopLoss = currentBar.Low - StopLossPoints;

                    return signal;
                }

                // Shortok = Sell0 AND NOT (HOUR()==14 AND MINUTE() > 22)
                bool Shortok = Sell0 && !afterCloseTime && _shortDirection;

                if (Shortok)
                {
                    // Entry Short
                    signal.Action = "SHORT";
                    signal.Reason = $"KJA<{KJB:F2}, KJA1<{KJB1:F2}, ADX:{currentADX:F1}, RSI_EMA:{currentRSIEMAFast:F1}<{currentRSIEMASlow:F1}";

                    _hasShortPosition = true;
                    _shortEntryPrice = currentBar.Close;
                    _shortStopLoss = currentBar.High + StopLossPoints;

                    return signal;
                }
            }

            // ============================================
            // EXIT LONG POSITION
            // ============================================

            if (_hasLongPosition)
            {
                // Sellok = sell0 AND NOT (HOUR()==14 AND MINUTE() > 22) OR L <= SLLONG
                bool stopLossHit = currentBar.Low <= _longStopLoss;
                bool Sellok = (Sell0 && !afterCloseTime) || stopLossHit;

                if (Sellok)
                {
                    signal.Action = "SELL";

                    if (stopLossHit)
                    {
                        signal.Reason = $"Stop Loss Hit (Low:{currentBar.Low:F2} <= SL:{_longStopLoss:F2})";
                    }
                    else
                    {
                        signal.Reason = $"Exit Signal: KJA<{KJB:F2}, KJA1<{KJB1:F2}, ADX:{currentADX:F1}";
                    }

                    _hasLongPosition = false;
                    _longStopLoss = 0;
                    _longEntryPrice = 0;

                    return signal;
                }
            }

            // ============================================
            // EXIT SHORT POSITION
            // ============================================

            if (_hasShortPosition)
            {
                // Coverok = Buy0 OR H >= SLSHORT OR (HOUR()==14 AND MINUTE() >= 26)
                bool stopLossHit = currentBar.High >= _shortStopLoss;
                bool Coverok = Buy0 || stopLossHit || forceClose;

                if (Coverok)
                {
                    signal.Action = "COVER";

                    if (stopLossHit)
                    {
                        signal.Reason = $"Stop Loss Hit (High:{currentBar.High:F2} >= SL:{_shortStopLoss:F2})";
                    }
                    else if (forceClose)
                    {
                        signal.Reason = $"Force Close (Time: {currentTime:HH:mm})";
                    }
                    else
                    {
                        signal.Reason = $"Exit Signal: Buy0 triggered";
                    }

                    _hasShortPosition = false;
                    _shortStopLoss = 0;
                    _shortEntryPrice = 0;

                    return signal;
                }
            }

            return signal;
        }

        // ============================================
        // HELPER FUNCTIONS
        // ============================================

        /// <summary>
        /// HHV - Highest High Value
        /// </summary>
        private decimal HHV(List<decimal> data, int currentIndex, int period)
        {
            if (currentIndex < period - 1)
                return data[currentIndex];

            var max = decimal.MinValue;
            for (int i = 0; i < period; i++)
            {
                if (currentIndex - i >= 0)
                {
                    max = Math.Max(max, data[currentIndex - i]);
                }
            }
            return max;
        }

        /// <summary>
        /// LLV - Lowest Low Value
        /// </summary>
        private decimal LLV(List<decimal> data, int currentIndex, int period)
        {
            if (currentIndex < period - 1)
                return data[currentIndex];

            var min = decimal.MaxValue;
            for (int i = 0; i < period; i++)
            {
                if (currentIndex - i >= 0)
                {
                    min = Math.Min(min, data[currentIndex - i]);
                }
            }
            return min;
        }

        /// <summary>
        /// Calculate MACD
        /// </summary>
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

        /// <summary>
        /// Calculate EMA
        /// </summary>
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

        /// <summary>
        /// Calculate RSI
        /// </summary>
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

        /// <summary>
        /// Calculate ADX
        /// </summary>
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

            // Pad beginning with zeros
            while (adx.Count < closes.Count)
            {
                adx.Insert(0, 0);
            }

            return adx;
        }
    }
}
