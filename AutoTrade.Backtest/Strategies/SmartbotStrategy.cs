using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;
using AutoTrade.Backtest.Strategies;
using Skender.Stock.Indicators;
using Quote = Skender.Stock.Indicators.Quote;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// Smartbot Strategy - Converted from AFL
    /// Author: Nguyen Van Cong (https://github.com/nvcong89)
    /// 
    /// Strategy Logic:
    /// - LONG Entry: MACD > Signal AND RSI(14) >= 40 AND ADX(8) > 22
    /// - SHORT Entry: (MACD crosses below Signal AND RSI <= 45) OR (MACD < Signal AND RSI crosses below 45)
    /// - Trailing Stop: Activated when profit >= triggerprofit
    /// - Time Filter: 09:00:00 - 14:18:00
    /// - Stop Loss: Dynamic based on HHV/LLV(24) ± 1.5 or Trailing Stop
    /// </summary>
    public class SmartbotStrategy : IBacktestStrategy
    {
        // ═══════════════════════════════════════════════════════
        // STRATEGY INFO
        // ═══════════════════════════════════════════════════════

        public string Name => "Smartbot Strategy";

        // ═══════════════════════════════════════════════════════
        // STRATEGY PARAMETERS
        // ═══════════════════════════════════════════════════════

        // MACD Parameters
        public int MACDFast { get; set; } = 23;      // r1
        public int MACDSlow { get; set; } = 26;      // r2
        public int MACDSignal { get; set; } = 24;    // r3

        // RSI Parameters
        public int RSIPeriod { get; set; } = 14;
        public decimal RSI_Long_Threshold { get; set; } = 40;
        public decimal RSI_Short_Threshold { get; set; } = 45;

        // ADX Parameters
        public int ADXPeriod { get; set; } = 8;
        public decimal ADX_Threshold { get; set; } = 22;

        // Stop Loss Parameters
        public int HHV_LLV_Period { get; set; } = 24;
        public decimal HHV_LLV_Offset { get; set; } = 1.5m;
        public int StopLossLookback { get; set; } = 5;  // Ref(..., -5)

        // Trailing Stop Parameters
        public decimal TriggerProfit { get; set; } = 1;     // Profit to activate TSL
        public decimal TSL_Long { get; set; } = 10;         // Trailing stop for Long
        public decimal TSL_Short { get; set; } = 10;        // Trailing stop for Short
        public decimal InitialStopLoss { get; set; } = 15;  // Initial SL before TSL activates

        // Time Filter
        public TimeSpan StartTime { get; set; } = new TimeSpan(9, 0, 0);    // 09:00:00
        public TimeSpan EndTime { get; set; } = new TimeSpan(14, 18, 0);    // 14:18:00

        // ═══════════════════════════════════════════════════════
        // INTERNAL STATE
        // ═══════════════════════════════════════════════════════

        // Position tracking
        private decimal _longEntryPrice = 0;
        private decimal _shortEntryPrice = 0;
        private decimal _highestSinceLong = 0;
        private decimal _lowestSinceShort = decimal.MaxValue;
        private bool _isLongActive = false;
        private bool _isShortActive = false;

        // ExRem state
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;
        private bool _lastShortSignal = false;
        private bool _lastCoverSignal = false;

        // Cached indicators (to avoid recalculation)
        private int _lastCalculatedIndex = -1;
        private List<decimal> _macdLine = new();
        private List<decimal> _signalLine = new();
        private List<decimal> _rsiValues = new();
        private List<decimal> _adxValues = new();
        private List<decimal> _highestPrices = new();
        private List<decimal> _lowestPrices = new();

        // ═══════════════════════════════════════════════════════
        // INTERFACE IMPLEMENTATION
        // ═══════════════════════════════════════════════════════

        public void Initialize()
        {
            Console.WriteLine($"[{Name}] ═══════════════════════════════════════");
            Console.WriteLine($"[{Name}] 🎯 Initialized");
            Console.WriteLine($"[{Name}] ═══════════════════════════════════════");
            Console.WriteLine($"[{Name}]   MACD: ({MACDFast}, {MACDSlow}, {MACDSignal})");
            Console.WriteLine($"[{Name}]   RSI: {RSIPeriod} (Long>={RSI_Long_Threshold}, Short<={RSI_Short_Threshold})");
            Console.WriteLine($"[{Name}]   ADX: {ADXPeriod} (>{ADX_Threshold})");
            Console.WriteLine($"[{Name}]   HHV/LLV: Period={HHV_LLV_Period}, Offset={HHV_LLV_Offset}");
            Console.WriteLine($"[{Name}]   Trailing Stop:");
            Console.WriteLine($"[{Name}]     - Trigger Profit: {TriggerProfit}");
            Console.WriteLine($"[{Name}]     - TSL Long: {TSL_Long}");
            Console.WriteLine($"[{Name}]     - TSL Short: {TSL_Short}");
            Console.WriteLine($"[{Name}]     - Initial SL: {InitialStopLoss}");
            Console.WriteLine($"[{Name}]   Time Filter: {StartTime:hh\\:mm\\:ss} - {EndTime:hh\\:mm\\:ss}");
            Console.WriteLine($"[{Name}] ═══════════════════════════════════════\n");
        }

        public void Reset()
        {
            _longEntryPrice = 0;
            _shortEntryPrice = 0;
            _highestSinceLong = 0;
            _lowestSinceShort = decimal.MaxValue;
            _isLongActive = false;
            _isShortActive = false;

            _lastBuySignal = false;
            _lastSellSignal = false;
            _lastShortSignal = false;
            _lastCoverSignal = false;

            _lastCalculatedIndex = -1;
            _macdLine.Clear();
            _signalLine.Clear();
            _rsiValues.Clear();
            _adxValues.Clear();
            _highestPrices.Clear();
            _lowestPrices.Clear();

            Console.WriteLine($"[{Name}] Strategy reset");
        }

        public string GetDescription()
        {
            return $"{Name} - MACD({MACDFast},{MACDSlow},{MACDSignal}) + RSI({RSIPeriod}) + ADX({ADXPeriod}) with Trailing Stop";
        }

        public Dictionary<string, object> GetParameters()
        {
            return new Dictionary<string, object>
            {
                ["MACDFast"] = MACDFast,
                ["MACDSlow"] = MACDSlow,
                ["MACDSignal"] = MACDSignal,
                ["RSIPeriod"] = RSIPeriod,
                ["RSI_Long_Threshold"] = RSI_Long_Threshold,
                ["RSI_Short_Threshold"] = RSI_Short_Threshold,
                ["ADXPeriod"] = ADXPeriod,
                ["ADX_Threshold"] = ADX_Threshold,
                ["HHV_LLV_Period"] = HHV_LLV_Period,
                ["HHV_LLV_Offset"] = HHV_LLV_Offset,
                ["StopLossLookback"] = StopLossLookback,
                ["TriggerProfit"] = TriggerProfit,
                ["TSL_Long"] = TSL_Long,
                ["TSL_Short"] = TSL_Short,
                ["InitialStopLoss"] = InitialStopLoss,
                ["StartTime"] = StartTime.ToString(),
                ["EndTime"] = EndTime.ToString()
            };
        }

        /// <summary>
        /// Main method - Get trading signal
        /// ✅ Returns SignalResult with Action: BUY, SELL, SHORT, COVER, HOLD
        /// </summary>
        public SignalResult GetSignal(List<Bar> bars, int currentIndex)
        {
            // Validate
            if (bars == null || bars.Count == 0 || currentIndex < 0 || currentIndex >= bars.Count)
            {
                return new SignalResult { Action = "HOLD" };
            }

            // Need enough data
            if (currentIndex < Math.Max(MACDSlow, HHV_LLV_Period) + 10)
            {
                return new SignalResult { Action = "HOLD" };
            }

            // Calculate indicators if needed
            if (_lastCalculatedIndex != currentIndex)
            {
                CalculateIndicators(bars, currentIndex);
                _lastCalculatedIndex = currentIndex;
            }

            var currentBar = bars[currentIndex];
            var currentTime = currentBar.CloseTime.TimeOfDay;

            // === TIME FILTER ===
            bool timeOK = currentTime >= StartTime && currentTime < EndTime;

            if (!timeOK)
            {
                // Force close positions after end time
                if (currentTime >= EndTime)
                {
                    if (_isLongActive)
                    {
                        _isLongActive = false;
                        _lastSellSignal = true;
                        _lastBuySignal = false;
                        return CreateSignal("SELL", "Time exit - End of trading session", currentBar, currentIndex);
                    }
                    if (_isShortActive)
                    {
                        _isShortActive = false;
                        _lastCoverSignal = true;
                        _lastShortSignal = false;
                        return CreateSignal("COVER", "Time exit - End of trading session", currentBar, currentIndex);
                    }
                }
                return new SignalResult { Action = "HOLD" };
            }

            // Get indicator values
            var idx = currentIndex;
            var ml = _macdLine[idx];           // MACD Line
            var sl = _signalLine[idx];         // Signal Line
            var rsi = _rsiValues[idx];
            var adx = _adxValues[idx];
            var close = currentBar.Close;
            var high = currentBar.High;
            var low = currentBar.Low;

            // Previous values for cross detection
            var ml_prev = idx > 0 ? _macdLine[idx - 1] : ml;
            var sl_prev = idx > 0 ? _signalLine[idx - 1] : sl;
            var rsi_prev = idx > 0 ? _rsiValues[idx - 1] : rsi;

            // === CALCULATE STOP LOSS LEVELS ===
            var lowPriceIdx = Math.Max(0, idx - StopLossLookback);
            var lowPrice = _lowestPrices[lowPriceIdx] - HHV_LLV_Offset;

            var highPriceIdx = Math.Max(0, idx - StopLossLookback);
            var highPrice = _highestPrices[highPriceIdx] + HHV_LLV_Offset;

            // ═══════════════════════════════════════════════════════
            // ENTRY SIGNALS
            // ═══════════════════════════════════════════════════════

            // BUY (LONG Entry): ml > sl AND RSI(14) >= 40 AND ADX(8) > 22
            bool buyCondition = ml > sl && rsi >= RSI_Long_Threshold && adx > ADX_Threshold;

            // SHORT Entry
            bool macdCrossDown = sl_prev <= ml_prev && sl > ml;
            bool rsiCrossDown = rsi_prev >= RSI_Short_Threshold && rsi < RSI_Short_Threshold;
            bool shortCondition = (macdCrossDown && rsi <= RSI_Short_Threshold) ||
                                 (sl > ml && rsiCrossDown);

            // ═══════════════════════════════════════════════════════
            // EXIT SIGNALS
            // ═══════════════════════════════════════════════════════

            bool sellCondition = shortCondition || close <= lowPrice;
            bool coverCondition = buyCondition || close >= highPrice;

            string exitReason = "";

            // ═══════════════════════════════════════════════════════
            // TRAILING STOP LOGIC
            // ═══════════════════════════════════════════════════════

            if (_isLongActive)
            {
                if (high > _highestSinceLong)
                {
                    _highestSinceLong = high;
                }

                var profit = _highestSinceLong - _longEntryPrice;
                decimal buySL;

                if (profit >= TriggerProfit)
                {
                    // Trailing stop activated
                    buySL = _highestSinceLong - TSL_Long;
                    if (close <= buySL)
                    {
                        sellCondition = true;
                        exitReason = $"Trailing Stop (Profit: {profit:F2})";
                    }
                }
                else
                {
                    // Initial stop loss
                    buySL = _longEntryPrice - InitialStopLoss;
                    if (close <= buySL)
                    {
                        sellCondition = true;
                        exitReason = $"Initial Stop Loss";
                    }
                }
            }

            if (_isShortActive)
            {
                if (low < _lowestSinceShort)
                {
                    _lowestSinceShort = low;
                }

                var profit = _shortEntryPrice - _lowestSinceShort;
                decimal shortSL;

                if (profit >= TriggerProfit)
                {
                    // Trailing stop activated
                    shortSL = _lowestSinceShort + TSL_Short;
                    if (close >= shortSL)
                    {
                        coverCondition = true;
                        exitReason = $"Trailing Stop (Profit: {profit:F2})";
                    }
                }
                else
                {
                    // Initial stop loss
                    shortSL = _shortEntryPrice + InitialStopLoss;
                    if (close >= shortSL)
                    {
                        coverCondition = true;
                        exitReason = $"Initial Stop Loss";
                    }
                }
            }

            // ═══════════════════════════════════════════════════════
            // ExRem LOGIC & SIGNAL GENERATION
            // ═══════════════════════════════════════════════════════

            // BUY
            if (buyCondition && !_lastBuySignal && !_isLongActive)
            {
                _lastBuySignal = true;
                _lastSellSignal = false;
                _isLongActive = true;
                _longEntryPrice = close;
                _highestSinceLong = high;

                var reason = $"MACD({ml:F4}) > Signal({sl:F4}), RSI({rsi:F2}) >= {RSI_Long_Threshold}, ADX({adx:F2}) > {ADX_Threshold}";
                return CreateSignal("BUY", reason, currentBar, idx);
            }

            // SELL
            if (sellCondition && !_lastSellSignal && _isLongActive)
            {
                _lastSellSignal = true;
                _lastBuySignal = false;
                _isLongActive = false;
                _highestSinceLong = 0;

                if (string.IsNullOrEmpty(exitReason))
                {
                    if (shortCondition)
                        exitReason = "SHORT signal triggered";
                    else if (close <= lowPrice)
                        exitReason = $"Price({close:F2}) below LLV({lowPrice:F2})";
                }

                return CreateSignal("SELL", exitReason, currentBar, idx);
            }

            // SHORT
            if (shortCondition && !_lastShortSignal && !_isShortActive)
            {
                _lastShortSignal = true;
                _lastCoverSignal = false;
                _isShortActive = true;
                _shortEntryPrice = close;
                _lowestSinceShort = low;

                string shortReason = macdCrossDown
                    ? $"MACD cross down, RSI({rsi:F2}) <= {RSI_Short_Threshold}"
                    : $"Signal({sl:F4}) > MACD({ml:F4}), RSI cross below {RSI_Short_Threshold}";

                return CreateSignal("SHORT", shortReason, currentBar, idx);
            }

            // COVER
            if (coverCondition && !_lastCoverSignal && _isShortActive)
            {
                _lastCoverSignal = true;
                _lastShortSignal = false;
                _isShortActive = false;
                _lowestSinceShort = decimal.MaxValue;

                if (string.IsNullOrEmpty(exitReason))
                {
                    if (buyCondition)
                        exitReason = "BUY signal triggered";
                    else if (close >= highPrice)
                        exitReason = $"Price({close:F2}) above HHV({highPrice:F2})";
                }

                return CreateSignal("COVER", exitReason, currentBar, idx);
            }

            return new SignalResult { Action = "HOLD" };
        }

        /// <summary>
        /// Create SignalResult with indicators
        /// </summary>
        private SignalResult CreateSignal(string action, string reason, Bar bar, int index)
        {
            return new SignalResult
            {
                Action = action,
                Reason = reason,
                Indicators = new Dictionary<string, decimal>
                {
                    ["MACD"] = _macdLine[index],
                    ["Signal"] = _signalLine[index],
                    ["RSI"] = _rsiValues[index],
                    ["ADX"] = _adxValues[index],
                    ["Price"] = bar.Close,
                    ["High"] = bar.High,
                    ["Low"] = bar.Low
                }
            };
        }

        // ═══════════════════════════════════════════════════════
        // INDICATOR CALCULATIONS
        // ═══════════════════════════════════════════════════════

        private void CalculateIndicators(List<Bar> bars, int currentIndex)
        {
            // Only calculate up to currentIndex
            var barsToCalculate = bars.Take(currentIndex + 1).ToList();

            // Convert to Skender Quote format
            var quotes = barsToCalculate.Select(b => new Quote
            {
                Date = b.OpenTime,
                Open = b.Open,
                High = b.High,
                Low = b.Low,
                Close = b.Close,
                Volume = b.Volume
            }).ToList();

            try
            {
                // === MACD ===
                var macdResults = quotes.GetMacd(MACDFast, MACDSlow, MACDSignal).ToList();
                _macdLine = macdResults.Select(m => (decimal)(m.Macd ?? 0)).ToList();
                _signalLine = macdResults.Select(m => (decimal)(m.Signal ?? 0)).ToList();

                // === RSI ===
                var rsiResults = quotes.GetRsi(RSIPeriod).ToList();
                _rsiValues = rsiResults.Select(r => (decimal)(r.Rsi ?? 50)).ToList();

                // === ADX ===
                var adxResults = quotes.GetAdx(ADXPeriod).ToList();
                _adxValues = adxResults.Select(a => (decimal)(a.Adx ?? 0)).ToList();

                // === HHV/LLV ===
                _highestPrices = CalculateHHV(barsToCalculate.Select(b => b.High).ToList(), HHV_LLV_Period);
                _lowestPrices = CalculateLLV(barsToCalculate.Select(b => b.Low).ToList(), HHV_LLV_Period);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{Name}] ❌ Error calculating indicators: {ex.Message}");
                throw;
            }
        }

        private List<decimal> CalculateHHV(List<decimal> data, int period)
        {
            var result = new List<decimal>();

            for (int i = 0; i < data.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(data[i]);
                }
                else
                {
                    var slice = data.Skip(i - period + 1).Take(period);
                    result.Add(slice.Max());
                }
            }

            return result;
        }

        private List<decimal> CalculateLLV(List<decimal> data, int period)
        {
            var result = new List<decimal>();

            for (int i = 0; i < data.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(data[i]);
                }
                else
                {
                    var slice = data.Skip(i - period + 1).Take(period);
                    result.Add(slice.Min());
                }
            }

            return result;
        }
    }
}
