using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// Omega3m Backtest Strategy - SuperTrend + TEMA + ADX + MFI
    /// 
    /// STRATEGY:
    /// 1. SuperTrend (Factor=4, Period=35) - Main trend identification
    /// 2. TEMA(60) - Triple Exponential Moving Average filter
    /// 3. ADX(14) >= 20 - Trend strength measurement
    /// 4. MFI(28) - Money Flow Index (25-75 range)
    /// 
    /// Timeframe: 3 minutes
    /// 
    /// LONG Entry:
    /// - TrendUp (SuperTrend bullish)
    /// - Low > TEMA(60)
    /// - ADX(14) >= 20
    /// - MFI(28) < 75
    /// 
    /// SHORT Entry:
    /// - TrendDown (SuperTrend bearish)
    /// - High < TEMA(60)
    /// - ADX(14) >= 20
    /// - MFI(28) > 25
    /// 
    /// EXIT: Trend reversal or Stop Loss
    /// </summary>
    public class Omega3mStrategy : IBacktestStrategy
    {
        public string Name => "Omega 3M Strategy (SuperTrend + TEMA + ADX + MFI)";

        // ═══════════════════════════════════════════════════════
        // STRATEGY PARAMETERS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// SuperTrend Factor (multiplier for ATR)
        /// </summary>
        public decimal Factor { get; set; } = 4;

        /// <summary>
        /// ATR Period for SuperTrend
        /// </summary>
        public int ATRPeriod { get; set; } = 35;

        /// <summary>
        /// TEMA Period
        /// </summary>
        public int TEMAPeriod { get; set; } = 60;

        /// <summary>
        /// ADX Period
        /// </summary>
        public int ADXPeriod { get; set; } = 14;

        /// <summary>
        /// ADX Threshold (minimum strength)
        /// </summary>
        public decimal ADXThreshold { get; set; } = 20;

        /// <summary>
        /// MFI Period
        /// </summary>
        public int MFIPeriod { get; set; } = 28;

        /// <summary>
        /// MFI Upper Threshold
        /// </summary>
        public decimal MFI_Upper { get; set; } = 75;

        /// <summary>
        /// MFI Lower Threshold
        /// </summary>
        public decimal MFI_Lower { get; set; } = 25;

        /// <summary>
        /// Stop Loss (points)
        /// </summary>
        public decimal StopLossPoints { get; set; } = 10;

        /// <summary>
        /// Take Profit (points)
        /// </summary>
        public decimal TakeProfitPoints { get; set; } = 3;

        /// <summary>
        /// Use Stop Loss
        /// </summary>
        public bool UseStopLoss { get; set; } = true;

        /// <summary>
        /// Use Take Profit
        /// </summary>
        public bool UseTakeProfit { get; set; } = true;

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

        // SuperTrend state arrays
        private List<decimal> _trendUp = new List<decimal>();
        private List<decimal> _trendDown = new List<decimal>();
        private List<int> _trend = new List<int>();

        // ═══════════════════════════════════════════════════════
        // INTERFACE IMPLEMENTATION
        // ═══════════════════════════════════════════════════════

        public string GetDescription()
        {
            return $"Omega3m (ST:{Factor}/{ATRPeriod}, TEMA:{TEMAPeriod}, " +
                   $"ADX:{ADXPeriod}>={ADXThreshold}, MFI:{MFIPeriod}[{MFI_Lower}-{MFI_Upper}], " +
                   $"SL:{StopLossPoints}, TP:{TakeProfitPoints})";
        }

        public Dictionary<string, object> GetParameters()
        {
            return new Dictionary<string, object>
            {
                { "Factor", Factor },
                { "ATRPeriod", ATRPeriod },
                { "TEMAPeriod", TEMAPeriod },
                { "ADXPeriod", ADXPeriod },
                { "ADXThreshold", ADXThreshold },
                { "MFIPeriod", MFIPeriod },
                { "MFI_Upper", MFI_Upper },
                { "MFI_Lower", MFI_Lower },
                { "StopLossPoints", StopLossPoints },
                { "TakeProfitPoints", TakeProfitPoints },
                { "UseStopLoss", UseStopLoss },
                { "UseTakeProfit", UseTakeProfit },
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
            _longStopLoss = 99999;
            _shortStopLoss = 0;
            _longTakeProfit = 0;
            _shortTakeProfit = 99999;
            _lastBuySignal = false;
            _lastSellSignal = false;

            _trendUp.Clear();
            _trendDown.Clear();
            _trend.Clear();
        }

        public SignalResult GetSignal(List<Bar> bars, int currentIndex)
        {
            var signal = new SignalResult();

            // Need enough data
            int requiredBars = Math.Max(Math.Max(ATRPeriod, TEMAPeriod), ADXPeriod) + 50;
            if (currentIndex < requiredBars)
                return signal;

            var currentBar = bars[currentIndex];

            // Extract data up to current index
            var closes = bars.Take(currentIndex + 1).Select(b => b.Close).ToList();
            var highs = bars.Take(currentIndex + 1).Select(b => b.High).ToList();
            var lows = bars.Take(currentIndex + 1).Select(b => b.Low).ToList();
            var volumes = bars.Take(currentIndex + 1).Select(b => b.Volume).ToList();

            // ═══════════════════════════════════════════════════════
            // CALCULATE INDICATORS
            // ═══════════════════════════════════════════════════════

            // ATR
            var atrValues = CalculateATR(highs, lows, closes, ATRPeriod);
            var currentATR = atrValues[currentIndex];

            // SuperTrend
            CalculateSuperTrend(bars, atrValues, currentIndex);
            var currentTrend = _trend[currentIndex];
            var currentTrendUp = _trendUp[currentIndex];
            var currentTrendDown = _trendDown[currentIndex];

            // TEMA
            var temaValues = CalculateTEMA(closes, TEMAPeriod);
            var currentTEMA = temaValues[currentIndex];

            // ADX
            var adxValues = CalculateADX(highs, lows, closes, ADXPeriod);
            var currentADX = adxValues[currentIndex];

            // MFI
            var mfiValues = CalculateMFI(highs, lows, closes, volumes, MFIPeriod);
            var currentMFI = mfiValues[currentIndex];

            // Store indicators
            signal.Indicators["ATR"] = currentATR;
            signal.Indicators["SuperTrend"] = currentTrend;
            signal.Indicators["TrendUp"] = currentTrendUp;
            signal.Indicators["TrendDown"] = currentTrendDown;
            signal.Indicators["TEMA"] = currentTEMA;
            signal.Indicators["ADX"] = currentADX;
            signal.Indicators["MFI"] = currentMFI;

            // ═══════════════════════════════════════════════════════
            // SIGNAL LOGIC
            // ═══════════════════════════════════════════════════════

            // LONG Conditions
            bool trendUpActive = currentTrend == 1 && currentTrendUp > 0;
            bool temaBullish = currentBar.Low > currentTEMA;
            bool adxStrong = currentADX >= ADXThreshold;
            bool mfiBuyOk = currentMFI < MFI_Upper;

            bool buyCondition = trendUpActive && temaBullish && adxStrong && mfiBuyOk;

            // SHORT Conditions
            bool trendDownActive = currentTrend == -1 && currentTrendDown > 0;
            bool temaBearish = currentBar.High < currentTEMA;
            bool mfiSellOk = currentMFI > MFI_Lower;

            bool shortCondition = trendDownActive && temaBearish && adxStrong && mfiSellOk;

            // Exit signals (trend reversal)
            bool sellSignal = currentTrend == -1; // Exit LONG when trend turns down
            bool coverSignal = currentTrend == 1; // Exit SHORT when trend turns up

            // ═══════════════════════════════════════════════════════
            // POSITION MANAGEMENT
            // ═══════════════════════════════════════════════════════

            // === LONG POSITION ===
            if (_hasLongPosition)
            {
                // Check Stop Loss
                bool stopLossHit = UseStopLoss && currentBar.Low <= _longStopLoss;

                // Check Take Profit
                bool takeProfitHit = UseTakeProfit && currentBar.High >= _longTakeProfit;

                // Check Exit Signal
                bool exitSignal = sellSignal && !_lastSellSignal;

                if (stopLossHit || takeProfitHit || exitSignal)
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
                        signal.Reason = $"Trend Reversal (Trend:{currentTrend}, TEMA:{currentTEMA:F2}, ADX:{currentADX:F2}, MFI:{currentMFI:F2})";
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
                // Entry LONG with ExRem logic
                bool buySignal = buyCondition && (!_lastBuySignal || _lastSellSignal);

                if (buySignal)
                {
                    signal.Action = "BUY";
                    signal.Reason = $"Trend UP (ST:{currentTrend}, Low:{currentBar.Low:F2} > TEMA:{currentTEMA:F2}, " +
                                   $"ADX:{currentADX:F2}, MFI:{currentMFI:F2})";

                    _hasLongPosition = true;
                    _longEntryPrice = currentBar.Close;

                    if (UseStopLoss)
                    {
                        _longStopLoss = currentBar.Low - StopLossPoints;
                    }

                    if (UseTakeProfit)
                    {
                        _longTakeProfit = _longEntryPrice + TakeProfitPoints;
                    }

                    _lastBuySignal = true;
                    _lastSellSignal = false;

                    return signal;
                }
            }

            // === SHORT POSITION ===
            if (_hasShortPosition)
            {
                // Check Stop Loss
                bool stopLossHit = UseStopLoss && currentBar.High >= _shortStopLoss;

                // Check Take Profit
                bool takeProfitHit = UseTakeProfit && currentBar.Low <= _shortTakeProfit;

                // Check Exit Signal
                bool exitSignal = coverSignal && !_lastBuySignal;

                if (stopLossHit || takeProfitHit || exitSignal)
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
                        signal.Reason = $"Trend Reversal (Trend:{currentTrend}, TEMA:{currentTEMA:F2}, ADX:{currentADX:F2}, MFI:{currentMFI:F2})";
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
                // Entry SHORT with ExRem logic
                bool shortSignal = shortCondition && (!_lastSellSignal || _lastBuySignal);

                if (shortSignal)
                {
                    signal.Action = "SHORT";
                    signal.Reason = $"Trend DOWN (ST:{currentTrend}, High:{currentBar.High:F2} < TEMA:{currentTEMA:F2}, " +
                                   $"ADX:{currentADX:F2}, MFI:{currentMFI:F2})";

                    _hasShortPosition = true;
                    _shortEntryPrice = currentBar.Close;

                    if (UseStopLoss)
                    {
                        _shortStopLoss = currentBar.High + StopLossPoints;
                    }

                    if (UseTakeProfit)
                    {
                        _shortTakeProfit = _shortEntryPrice - TakeProfitPoints;
                    }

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
        /// Calculate SuperTrend indicator (AFL logic from Omega3m.cs)
        /// </summary>
        private void CalculateSuperTrend(List<Bar> bars, List<decimal> atrValues, int currentIndex)
        {
            int barCount = currentIndex + 1;

            // Initialize arrays if needed
            if (_trendUp.Count == 0)
            {
                _trendUp = new List<decimal>(new decimal[barCount]);
                _trendDown = new List<decimal>(new decimal[barCount]);
                _trend = new List<int>(new int[barCount]);
            }
            else if (_trendUp.Count < barCount)
            {
                // Extend arrays
                while (_trendUp.Count < barCount)
                {
                    _trendUp.Add(0);
                    _trendDown.Add(0);
                    _trend.Add(0);
                }
            }

            var up = new List<decimal>(new decimal[barCount]);
            var dn = new List<decimal>(new decimal[barCount]);

            // Calculate initial Up/Dn
            for (int i = 0; i < barCount; i++)
            {
                var aHL = (bars[i].High + bars[i].Low) / 2;
                var aFact = Factor * atrValues[i];

                up[i] = aHL + aFact;
                dn[i] = aHL - aFact;
            }

            // Initialize
            _trend[0] = 1;
            int changeOfTrend = 0;
            int flag = 0;
            int flagh = 0;

            // Main loop (AFL logic)
            for (int i = 1; i < barCount; i++)
            {
                _trend[i] = 1;

                // Determine trend
                if (bars[i].Close > up[i - 1])
                {
                    _trend[i] = 1;
                    if (_trend[i - 1] == -1)
                        changeOfTrend = 1;
                }
                else if (bars[i].Close < dn[i - 1])
                {
                    _trend[i] = -1;
                    if (_trend[i - 1] == 1)
                        changeOfTrend = 1;
                }
                else if (_trend[i - 1] == 1)
                {
                    _trend[i] = 1;
                    changeOfTrend = 0;
                }
                else if (_trend[i - 1] == -1)
                {
                    _trend[i] = -1;
                    changeOfTrend = 0;
                }

                // Flags
                if (_trend[i] < 0 && _trend[i - 1] > 0)
                    flag = 1;
                else
                    flag = 0;

                if (_trend[i] > 0 && _trend[i - 1] < 0)
                    flagh = 1;
                else
                    flagh = 0;

                // Adjust Dn in uptrend
                if (_trend[i] > 0 && dn[i] < dn[i - 1])
                {
                    dn[i] = dn[i - 1];
                }

                // Adjust Up in downtrend
                if (_trend[i] < 0 && up[i] > up[i - 1])
                {
                    up[i] = up[i - 1];
                }

                // Reset on trend change
                if (flag == 1)
                {
                    up[i] = (bars[i].High + bars[i].Low) / 2 + (Factor * atrValues[i]);
                }

                if (flagh == 1)
                {
                    dn[i] = (bars[i].High + bars[i].Low) / 2 - (Factor * atrValues[i]);
                }

                // Set TrendUp/TrendDown
                if (_trend[i] == 1)
                {
                    _trendUp[i] = dn[i];
                    if (changeOfTrend == 1)
                    {
                        _trendUp[i - 1] = _trendDown[i - 1];
                        changeOfTrend = 0;
                    }
                }
                else if (_trend[i] == -1)
                {
                    _trendDown[i] = up[i];
                    if (changeOfTrend == 1)
                    {
                        _trendDown[i - 1] = _trendUp[i - 1];
                        changeOfTrend = 0;
                    }
                }
            }
        }

        /// <summary>
        /// Calculate ATR
        /// </summary>
        private List<decimal> CalculateATR(List<decimal> highs, List<decimal> lows, List<decimal> closes, int period)
        {
            var result = new List<decimal>();
            var trList = new List<decimal>();

            // Calculate True Range
            for (int i = 1; i < closes.Count; i++)
            {
                var tr = Math.Max(highs[i] - lows[i],
                         Math.Max(Math.Abs(highs[i] - closes[i - 1]),
                                 Math.Abs(lows[i] - closes[i - 1])));
                trList.Add(tr);
            }

            // Calculate ATR (smoothed)
            for (int i = 0; i < trList.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                }
                else if (i == period - 1)
                {
                    result.Add(trList.Skip(i - period + 1).Take(period).Average());
                }
                else
                {
                    var atr = (result.Last() * (period - 1) + trList[i]) / period;
                    result.Add(atr);
                }
            }

            result.Insert(0, 0);
            return result;
        }

        /// <summary>
        /// Calculate TEMA (Triple Exponential Moving Average)
        /// </summary>
        private List<decimal> CalculateTEMA(List<decimal> data, int period)
        {
            var ema1 = CalculateEMA(data, period);
            var ema2 = CalculateEMA(ema1, period);
            var ema3 = CalculateEMA(ema2, period);

            var tema = new List<decimal>();
            for (int i = 0; i < data.Count; i++)
            {
                tema.Add(3 * ema1[i] - 3 * ema2[i] + ema3[i]);
            }

            return tema;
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

        /// <summary>
        /// Calculate MFI (Money Flow Index)
        /// </summary>
        private List<decimal> CalculateMFI(List<decimal> highs, List<decimal> lows, List<decimal> closes,
                                           List<long> volumes, int period)
        {
            var result = new List<decimal>();
            var typicalPrices = new List<decimal>();
            var moneyFlows = new List<decimal>();

            // Calculate Typical Price and Money Flow
            for (int i = 0; i < closes.Count; i++)
            {
                var tp = (highs[i] + lows[i] + closes[i]) / 3;
                typicalPrices.Add(tp);

                var mf = tp * volumes[i];
                moneyFlows.Add(mf);
            }

            // Calculate MFI
            for (int i = 0; i < closes.Count; i++)
            {
                if (i < period)
                {
                    result.Add(50);
                    continue;
                }

                decimal positiveFlow = 0;
                decimal negativeFlow = 0;

                for (int j = 0; j < period; j++)
                {
                    int idx = i - j;
                    if (idx > 0)
                    {
                        if (typicalPrices[idx] > typicalPrices[idx - 1])
                        {
                            positiveFlow += moneyFlows[idx];
                        }
                        else if (typicalPrices[idx] < typicalPrices[idx - 1])
                        {
                            negativeFlow += moneyFlows[idx];
                        }
                    }
                }

                if (negativeFlow == 0)
                {
                    result.Add(100);
                    continue;
                }

                var moneyRatio = positiveFlow / negativeFlow;
                var mfi = 100 - (100 / (1 + moneyRatio));
                result.Add(mfi);
            }

            return result;
        }
    }
}
