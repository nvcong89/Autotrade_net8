using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrade.Backtest.Engine
{
    /// <summary>
    /// Backtest results and statistics
    /// </summary>
    public class BacktestResult
    {
        // ============================================
        // BASIC INFO
        // ============================================
        public string StrategyName { get; set; } = string.Empty;
        public string Symbol { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public int TotalBars { get; set; }

        // ✅ THÊM: Execution time
        public long ExecutionTimeMs { get; set; }
        public TimeSpan ExecutionTime => TimeSpan.FromMilliseconds(ExecutionTimeMs);

        // ============================================
        // CAPITAL
        // ============================================
        public decimal InitialCapital { get; set; }
        public decimal FinalCapital { get; set; }
        public decimal PeakCapital { get; set; }
        public decimal LowestCapital { get; set; }

        // ============================================
        // TRADES
        // ============================================
        public List<Trade> Trades { get; set; } = new();

        // ✅ SỬA: Thêm set; để có thể gán từ parallel engine
        public int TotalTrades { get; set; }
        public int WinningTrades { get; set; }
        public int LosingTrades { get; set; }

        // ✅ THÊM: Computed properties với fallback
        public int TotalTradesComputed => Trades.Count;
        public int WinningTradesComputed => Trades.Count(t => t.IsWinner);
        public int LosingTradesComputed => Trades.Count(t => !t.IsWinner);

        // ============================================
        // PERFORMANCE
        // ============================================

        // ✅ SỬA: Thêm set; và sử dụng NetProfit thay vì NetProfitLoss
        public decimal TotalProfit { get; set; }
        public decimal TotalLoss { get; set; }
        public decimal NetProfit { get; set; }

        // ✅ THÊM: ReturnPercent với set;
        public decimal ReturnPercent { get; set; }

        // Computed properties với fallback
        public decimal TotalProfitComputed => Trades.Where(t => t.IsWinner).Sum(t => t.NetProfitLoss);
        public decimal TotalLossComputed => Math.Abs(Trades.Where(t => !t.IsWinner).Sum(t => t.NetProfitLoss));
        public decimal NetProfitComputed => FinalCapital - InitialCapital;
        public decimal NetProfitPercent => InitialCapital > 0 ? (NetProfit / InitialCapital) * 100 : 0;

        // ============================================
        // WIN RATE
        // ============================================

        // ✅ SỬA: Thêm set;
        public decimal WinRate { get; set; }
        public decimal LossRate => 100 - WinRate;

        // Computed property
        public decimal WinRateComputed => TotalTrades > 0 ? (decimal)WinningTrades / TotalTrades * 100 : 0;

        // ============================================
        // AVERAGE TRADE
        // ============================================
        public decimal AverageTrade => TotalTrades > 0 ? Trades.Average(t => t.NetProfitLoss) : 0;

        // ✅ SỬA: Thêm set;
        public decimal AverageWin { get; set; }
        public decimal AverageLoss { get; set; }

        // Computed properties
        public decimal AverageWinComputed => WinningTrades > 0 ? Trades.Where(t => t.IsWinner).Average(t => t.NetProfitLoss) : 0;
        public decimal AverageLossComputed => LosingTrades > 0 ? Math.Abs(Trades.Where(t => !t.IsWinner).Average(t => t.NetProfitLoss)) : 0;

        // ============================================
        // BEST/WORST
        // ============================================
        public decimal LargestWin => Trades.Any() ? Trades.Max(t => t.NetProfitLoss) : 0;
        public decimal LargestLoss => Trades.Any() ? Trades.Min(t => t.NetProfitLoss) : 0;

        // ============================================
        // CONSECUTIVE
        // ============================================
        public int MaxConsecutiveWins { get; set; }
        public int MaxConsecutiveLosses { get; set; }

        // ============================================
        // RISK METRICS
        // ============================================

        // ✅ SỬA: Thêm set;
        public decimal ProfitFactor { get; set; }
        public decimal Expectancy => AverageTrade;
        public decimal SharpeRatio { get; set; }
        public decimal MaxDrawdown { get; set; }
        public decimal MaxDrawdownPercent { get; set; }

        // Computed property
        public decimal ProfitFactorComputed => TotalLoss > 0 ? TotalProfit / TotalLoss : 0;

        // ============================================
        // TIME METRICS
        // ============================================
        public TimeSpan TotalDuration => EndDate - StartDate;
        public double AverageBarsInTrade => TotalTrades > 0 ? Trades.Average(t => t.BarsInTrade) : 0;

        // ============================================
        // EQUITY CURVE
        // ============================================
        public List<EquityPoint> EquityCurve { get; set; } = new();

        // ============================================
        // SIGNALS
        // ============================================

        // ✅ THÊM: Property Signals (alias cho SignalLogs)
        public List<SignalLog> Signals
        {
            get => SignalLogs;
            set => SignalLogs = value;
        }

        public List<SignalLog> SignalLogs { get; set; } = new();

        // ============================================
        // NESTED CLASSES
        // ============================================

        public class EquityPoint
        {
            public DateTime Time { get; set; }
            public decimal Equity { get; set; }
            public decimal Drawdown { get; set; }
            public decimal DrawdownPercent { get; set; }
        }

        public class SignalLog
        {
            public DateTime Time { get; set; }
            public string SignalType { get; set; } = string.Empty;
            public string Action { get; set; } = string.Empty;
            public decimal Price { get; set; }
            public string Reason { get; set; } = string.Empty;
            public Dictionary<string, decimal> Indicators { get; set; } = new();
        }

        // ============================================
        // HELPER METHODS
        // ============================================

        /// <summary>
        /// Recalculate all metrics (useful after merging chunks)
        /// </summary>
        public void RecalculateMetrics()
        {
            TotalTrades = Trades.Count;
            WinningTrades = Trades.Count(t => t.IsWinner);
            LosingTrades = Trades.Count(t => !t.IsWinner);

            WinRate = TotalTrades > 0 ? (decimal)WinningTrades / TotalTrades * 100 : 0;

            TotalProfit = Trades.Where(t => t.IsWinner).Sum(t => t.NetProfitLoss);
            TotalLoss = Math.Abs(Trades.Where(t => !t.IsWinner).Sum(t => t.NetProfitLoss));
            NetProfit = FinalCapital - InitialCapital;
            ReturnPercent = InitialCapital > 0 ? (NetProfit / InitialCapital) * 100 : 0;

            if (WinningTrades > 0)
                AverageWin = TotalProfit / WinningTrades;

            if (LosingTrades > 0)
            {
                AverageLoss = TotalLoss / LosingTrades;
                ProfitFactor = TotalLoss > 0 ? TotalProfit / TotalLoss : 0;
            }

            CalculateDrawdown();
            CalculateConsecutiveWinsLosses();
            CalculateSharpeRatio();
        }

        /// <summary>
        /// Calculate max drawdown from equity curve
        /// </summary>
        private void CalculateDrawdown()
        {
            if (EquityCurve.Count == 0)
                return;

            decimal peak = InitialCapital;
            decimal maxDD = 0;
            decimal maxDDPercent = 0;

            foreach (var point in EquityCurve)
            {
                if (point.Equity > peak)
                    peak = point.Equity;

                var dd = peak - point.Equity;
                var ddPercent = peak > 0 ? (dd / peak) * 100 : 0;

                point.Drawdown = dd;
                point.DrawdownPercent = ddPercent;

                if (dd > maxDD)
                    maxDD = dd;

                if (ddPercent > maxDDPercent)
                    maxDDPercent = ddPercent;
            }

            MaxDrawdown = maxDD;
            MaxDrawdownPercent = maxDDPercent;
        }

        /// <summary>
        /// Calculate consecutive wins/losses
        /// </summary>
        private void CalculateConsecutiveWinsLosses()
        {
            if (Trades.Count == 0)
                return;

            int currentWinStreak = 0;
            int currentLossStreak = 0;
            int maxWinStreak = 0;
            int maxLossStreak = 0;

            foreach (var trade in Trades)
            {
                if (trade.IsWinner)
                {
                    currentWinStreak++;
                    currentLossStreak = 0;

                    if (currentWinStreak > maxWinStreak)
                        maxWinStreak = currentWinStreak;
                }
                else
                {
                    currentLossStreak++;
                    currentWinStreak = 0;

                    if (currentLossStreak > maxLossStreak)
                        maxLossStreak = currentLossStreak;
                }
            }

            MaxConsecutiveWins = maxWinStreak;
            MaxConsecutiveLosses = maxLossStreak;
        }

        /// <summary>
        /// Calculate Sharpe Ratio (simplified)
        /// </summary>
        private void CalculateSharpeRatio()
        {
            if (Trades.Count < 2)
            {
                SharpeRatio = 0;
                return;
            }

            var returns = Trades.Select(t => t.NetProfitLoss / InitialCapital).ToList();
            var avgReturn = returns.Average();
            var variance = returns.Sum(r => Math.Pow((double)(r - avgReturn), 2)) / returns.Count;
            var stdDev = (decimal)Math.Sqrt(variance);

            SharpeRatio = stdDev > 0 ? avgReturn / stdDev : 0;
        }
    }
}
