using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// RSI backtest strategy
    /// </summary>
    public class RSIStrategy : IBacktestStrategy
    {
        public string Name => "RSI Strategy";

        public int RSIPeriod { get; set; } = 14;
        public decimal OversoldLevel { get; set; } = 30;
        public decimal OverboughtLevel { get; set; } = 70;

        private bool _hasPosition = false;

        public SignalResult GetSignal(List<Bar> bars, int currentIndex)
        {
            var signal = new SignalResult();

            if (bars.Count < RSIPeriod + 1)
                return signal;

            var closes = bars.Select(b => b.Close).ToList();
            var rsi = CalculateRSI(closes, RSIPeriod);
            var currentRSI = rsi[currentIndex];

            signal.Indicators["RSI"] = currentRSI;

            // Buy signal
            if (!_hasPosition && currentRSI < OversoldLevel)
            {
                signal.Action = "BUY";
                signal.Reason = $"RSI Oversold ({currentRSI:F2})";
                _hasPosition = true;
            }
            // Sell signal
            else if (_hasPosition && currentRSI > OverboughtLevel)
            {
                signal.Action = "SELL";
                signal.Reason = $"RSI Overbought ({currentRSI:F2})";
                _hasPosition = false;
            }

            return signal;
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
    }
}
