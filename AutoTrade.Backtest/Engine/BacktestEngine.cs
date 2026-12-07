using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Models;
using AutoTrade.Bots;

namespace AutoTrade.Backtest.Engine
{
    /// <summary>
    /// Core backtest engine
    /// </summary>
    public class BacktestEngine
    {
        private readonly List<Bar> _bars;
        private readonly BacktestResult _result;
        private decimal _currentCapital;
        private Trade? _currentTrade;
        private int _tradeIdCounter = 1;

        // Configuration
        public decimal InitialCapital { get; set; } = 100_000_000; // 100M VND
        public decimal CommissionRate { get; set; } = 0.00015m; // 0.015%
        public int PositionSize { get; set; } = 1; // Number of contracts
        public bool UseStopLoss { get; set; } = true;
        public decimal StopLossPoints { get; set; } = 6;
        public bool UseTakeProfit { get; set; } = false;
        public decimal TakeProfitPoints { get; set; } = 12;

        // Logging
        public bool LogAllSignals { get; set; } = true;
        public bool LogTradesOnly { get; set; } = false;

        public BacktestEngine(List<Bar> bars, string strategyName, string symbol)
        {
            _bars = bars ?? throw new ArgumentNullException(nameof(bars));
            _currentCapital = InitialCapital;

            _result = new BacktestResult
            {
                StrategyName = strategyName,
                Symbol = symbol,
                StartDate = bars.First().OpenTime,
                EndDate = bars.Last().CloseTime,
                TotalBars = bars.Count,
                InitialCapital = InitialCapital,
                PeakCapital = InitialCapital,
                LowestCapital = InitialCapital
            };
        }

        /// <summary>
        /// Run backtest with strategy
        /// </summary>
        public BacktestResult Run(Func<List<Bar>, int, SignalResult> strategy)
        {
            Console.WriteLine($"\n{'═',60}");
            Console.WriteLine($"🚀 STARTING BACKTEST: {_result.StrategyName}");
            Console.WriteLine($"{'═',60}");
            Console.WriteLine($"Symbol: {_result.Symbol}");
            Console.WriteLine($"Period: {_result.StartDate:yyyy-MM-dd} → {_result.EndDate:yyyy-MM-dd}");
            Console.WriteLine($"Bars: {_result.TotalBars:N0}");
            Console.WriteLine($"Initial Capital: {InitialCapital:N0} VND");
            Console.WriteLine($"{'─',60}\n");

            for (int i = 0; i < _bars.Count; i++)
            {
                var currentBar = _bars[i];
                var barsUpToNow = _bars.Take(i + 1).ToList();

                // Get signal from strategy
                var signal = strategy(barsUpToNow, i);

                // Log signal
                if (LogAllSignals || (LogTradesOnly && signal.Action != "HOLD"))
                {
                    LogSignal(currentBar, signal);
                }

                // Process signal
                ProcessSignal(currentBar, signal, i);

                // Check stop loss / take profit
                if (_currentTrade != null && _currentTrade.IsOpen)
                {
                    CheckStopLossAndTakeProfit(currentBar, i);
                }

                // Update equity curve
                UpdateEquityCurve(currentBar);

                // Progress
                if ((i + 1) % 1000 == 0 || i == _bars.Count - 1)
                {
                    var progress = (i + 1) * 100.0 / _bars.Count;
                    Console.Write($"\r⏳ Progress: {progress:F1}% ({i + 1}/{_bars.Count} bars)");
                }
            }

            Console.WriteLine("\n");

            // Close any open trade
            if (_currentTrade != null && _currentTrade.IsOpen)
            {
                ClosePosition(_bars.Last(), "END_OF_DATA", _bars.Count - 1);
            }

            // Finalize results
            FinalizeResults();

            return _result;
        }

        /// <summary>
        /// Process trading signal
        /// </summary>
        private void ProcessSignal(Bar bar, SignalResult signal, int barIndex)
        {
            switch (signal.Action)
            {
                case "BUY":
                    if (_currentTrade == null || !_currentTrade.IsOpen)
                    {
                        OpenPosition(bar, Trade.TradeType.Long, signal.Reason, barIndex);
                    }
                    break;

                case "SELL":
                    if (_currentTrade != null && _currentTrade.IsOpen && _currentTrade.Type == Trade.TradeType.Long)
                    {
                        ClosePosition(bar, signal.Reason, barIndex);
                    }
                    break;

                case "SHORT":
                    if (_currentTrade == null || !_currentTrade.IsOpen)
                    {
                        OpenPosition(bar, Trade.TradeType.Short, signal.Reason, barIndex);
                    }
                    break;

                case "COVER":
                    if (_currentTrade != null && _currentTrade.IsOpen && _currentTrade.Type == Trade.TradeType.Short)
                    {
                        ClosePosition(bar, signal.Reason, barIndex);
                    }
                    break;
            }
        }

        /// <summary>
        /// Open new position
        /// </summary>
        private void OpenPosition(Bar bar, Trade.TradeType type, string reason, int barIndex)
        {
            var entryPrice = bar.Close;
            //var commission = entryPrice * PositionSize * CommissionRate;
            var commission =  CommissionRate;
            _currentTrade = new Trade
            {
                TradeId = _tradeIdCounter++,
                Symbol = _result.Symbol,
                Type = type,
                Direction = Trade.TradeDirection.Entry,
                EntryTime = bar.CloseTime,
                EntryPrice = entryPrice,
                Volume = PositionSize,
                Commission = commission,
                IsOpen = true
            };

            _currentCapital -= commission * 100000;

            Console.WriteLine($"\n✅ [{bar.CloseTime:HH:mm:ss}] OPEN {type} @ {entryPrice:N2} | Reason: {reason}");
        }

        /// <summary>
        /// Close position
        /// </summary>
        private void ClosePosition(Bar bar, string reason, int barIndex)
        {
            if (_currentTrade == null) return;

            var exitPrice = bar.Close;
            //var commission = exitPrice * _currentTrade.Volume * CommissionRate;
            var commission = _currentTrade.Volume * CommissionRate;    //tính bằng point 0.23point / hợp đồng

            // Calculate P&L
            decimal profitLoss;
            if (_currentTrade.Type == Trade.TradeType.Long)
            {
                profitLoss = (exitPrice - _currentTrade.EntryPrice) * _currentTrade.Volume ;
            }
            else
            {
                profitLoss = (_currentTrade.EntryPrice - exitPrice) * _currentTrade.Volume ;
            }

            var netProfitLoss = profitLoss - _currentTrade.Commission - commission;
            var profitLossPercent = (profitLoss / (_currentTrade.EntryPrice * _currentTrade.Volume)) * 100;

            // Update trade
            _currentTrade.ExitTime = bar.CloseTime;
            _currentTrade.ExitPrice = exitPrice;
            _currentTrade.ExitReason = reason;
            _currentTrade.ProfitLoss = profitLoss;
            _currentTrade.ProfitLossPercent = profitLossPercent;
            _currentTrade.Commission += commission;
            _currentTrade.NetProfitLoss = netProfitLoss * 100000;
            _currentTrade.IsOpen = false;
            _currentTrade.BarsInTrade = barIndex - _bars.FindIndex(b => b.CloseTime == _currentTrade.EntryTime);

            // Update capital
            _currentCapital += netProfitLoss;

            // Add to results
            _result.Trades.Add(_currentTrade);

            var emoji = _currentTrade.IsWinner ? "🟢" : "🔴";
            Console.WriteLine($"{emoji} [{bar.CloseTime:HH:mm:ss}] CLOSE {_currentTrade.Type} @ {exitPrice:N2} | P&L: {netProfitLoss:N2} ({profitLossPercent:F2}%) | Reason: {reason}");

            _currentTrade = null;
        }

        /// <summary>
        /// Check stop loss and take profit
        /// </summary>
        private void CheckStopLossAndTakeProfit(Bar bar, int barIndex)
        {
            if (_currentTrade == null || !_currentTrade.IsOpen) return;

            if (_currentTrade.Type == Trade.TradeType.Long)
            {
                // Stop Loss
                if (UseStopLoss && bar.Low <= _currentTrade.EntryPrice - StopLossPoints)
                {
                    ClosePosition(bar, "STOP_LOSS", barIndex);
                    return;
                }

                // Take Profit
                if (UseTakeProfit && bar.High >= _currentTrade.EntryPrice + TakeProfitPoints)
                {
                    ClosePosition(bar, "TAKE_PROFIT", barIndex);
                    return;
                }
            }
            else // Short
            {
                // Stop Loss
                if (UseStopLoss && bar.High >= _currentTrade.EntryPrice + StopLossPoints)
                {
                    ClosePosition(bar, "STOP_LOSS", barIndex);
                    return;
                }

                // Take Profit
                if (UseTakeProfit && bar.Low <= _currentTrade.EntryPrice - TakeProfitPoints)
                {
                    ClosePosition(bar, "TAKE_PROFIT", barIndex);
                    return;
                }
            }
        }

        /// <summary>
        /// Update equity curve
        /// </summary>
        private void UpdateEquityCurve(Bar bar)
        {
            var equity = _currentCapital;

            // Add unrealized P&L
            if (_currentTrade != null && _currentTrade.IsOpen)
            {
                decimal unrealizedPL;
                if (_currentTrade.Type == Trade.TradeType.Long)
                {
                    unrealizedPL = (bar.Close - _currentTrade.EntryPrice) * _currentTrade.Volume;
                }
                else
                {
                    unrealizedPL = (_currentTrade.EntryPrice - bar.Close) * _currentTrade.Volume;
                }
                equity += unrealizedPL;
            }

            // Update peak/lowest
            if (equity > _result.PeakCapital)
                _result.PeakCapital = equity;
            if (equity < _result.LowestCapital)
                _result.LowestCapital = equity;

            // Calculate drawdown
            var drawdown = _result.PeakCapital - equity;
            var drawdownPercent = _result.PeakCapital > 0 ? (drawdown / _result.PeakCapital) * 100 : 0;

            _result.EquityCurve.Add(new BacktestResult.EquityPoint
            {
                Time = bar.CloseTime,
                Equity = equity,
                Drawdown = drawdown,
                DrawdownPercent = drawdownPercent
            });
        }

        /// <summary>
        /// Log signal
        /// </summary>
        private void LogSignal(Bar bar, SignalResult signal)
        {
            _result.SignalLogs.Add(new BacktestResult.SignalLog
            {
                Time = bar.CloseTime,
                SignalType = signal.Action,
                Action = signal.Action,
                Price = bar.Close,
                Reason = signal.Reason,
                Indicators = signal.Indicators
            });
        }

        /// <summary>
        /// Finalize results
        /// </summary>
        private void FinalizeResults()
        {
            _result.FinalCapital = _currentCapital;

            // Calculate max drawdown
            if (_result.EquityCurve.Any())
            {
                _result.MaxDrawdown = _result.EquityCurve.Max(e => e.Drawdown);
                _result.MaxDrawdownPercent = _result.EquityCurve.Max(e => e.DrawdownPercent);
            }

            // Calculate consecutive wins/losses
            CalculateConsecutiveWinsLosses();

            // Calculate Sharpe Ratio
            CalculateSharpeRatio();
        }

        /// <summary>
        /// Calculate consecutive wins/losses
        /// </summary>
        private void CalculateConsecutiveWinsLosses()
        {
            int currentWins = 0;
            int currentLosses = 0;
            int maxWins = 0;
            int maxLosses = 0;

            foreach (var trade in _result.Trades)
            {
                if (trade.IsWinner)
                {
                    currentWins++;
                    currentLosses = 0;
                    maxWins = Math.Max(maxWins, currentWins);
                }
                else
                {
                    currentLosses++;
                    currentWins = 0;
                    maxLosses = Math.Max(maxLosses, currentLosses);
                }
            }

            _result.MaxConsecutiveWins = maxWins;
            _result.MaxConsecutiveLosses = maxLosses;
        }

        /// <summary>
        /// Calculate Sharpe Ratio
        /// </summary>
        private void CalculateSharpeRatio()
        {
            if (_result.Trades.Count < 2) return;

            var returns = _result.Trades.Select(t => t.ProfitLossPercent).ToList();
            var avgReturn = returns.Average();
            var stdDev = Math.Sqrt(returns.Sum(r => Math.Pow((double)(r - avgReturn), 2)) / returns.Count);

            _result.SharpeRatio = stdDev > 0 ? (decimal)(avgReturn / (decimal)stdDev) : 0;
        }
    }

    /// <summary>
    /// Signal result from strategy
    /// </summary>
    public class SignalResult
    {
        public string Action { get; set; } = "HOLD"; // BUY, SELL, SHORT, COVER, HOLD
        public string Reason { get; set; } = string.Empty;
        public Dictionary<string, decimal> Indicators { get; set; } = new();
    }
}
