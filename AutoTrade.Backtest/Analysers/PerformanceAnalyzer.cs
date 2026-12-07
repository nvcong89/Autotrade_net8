using System;
using System.Linq;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Analyzers
{
    /// <summary>
    /// Analyze backtest performance
    /// </summary>
    public static class PerformanceAnalyzer
    {
        /// <summary>
        /// Print detailed performance report
        /// </summary>
        public static void PrintReport(BacktestResult result)
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📊 BACKTEST PERFORMANCE REPORT");
            Console.WriteLine(new string('═', 80));

            // Basic Info
            Console.WriteLine("\n📋 BASIC INFORMATION:");
            Console.WriteLine($"   Strategy:        {result.StrategyName}");
            Console.WriteLine($"   Symbol:          {result.Symbol}");
            Console.WriteLine($"   Period:          {result.StartDate:yyyy-MM-dd} → {result.EndDate:yyyy-MM-dd}");
            Console.WriteLine($"   Duration:        {result.TotalDuration.Days} days");
            Console.WriteLine($"   Total Bars:      {result.TotalBars:N0}");

            // Capital
            Console.WriteLine("\n💰 CAPITAL:");
            Console.WriteLine($"   Initial Capital: {result.InitialCapital:N0} VND");
            Console.WriteLine($"   Final Capital:   {result.FinalCapital:N0} VND");
            Console.WriteLine($"   Peak Capital:    {result.PeakCapital:N0} VND");
            Console.WriteLine($"   Lowest Capital:  {result.LowestCapital:N0} VND");

            var profitColor = result.NetProfit >= 0 ? ConsoleColor.Green : ConsoleColor.Red;
            Console.ForegroundColor = profitColor;
            Console.WriteLine($"   Net Profit:      {result.NetProfit:N0} VND ({result.NetProfitPercent:F2}%)");
            Console.ResetColor();

            // Trades
            Console.WriteLine("\n📈 TRADES:");
            Console.WriteLine($"   Total Trades:    {result.TotalTrades}");
            Console.WriteLine($"   Winning Trades:  {result.WinningTrades} ({result.WinRate:F2}%)");
            Console.WriteLine($"   Losing Trades:   {result.LosingTrades} ({result.LossRate:F2}%)");
            Console.WriteLine($"   Avg Bars/Trade:  {result.AverageBarsInTrade:F1}");

            // Performance
            Console.WriteLine("\n💵 PERFORMANCE:");
            Console.WriteLine($"   Total Profit:    {result.TotalProfit:N0} VND");
            Console.WriteLine($"   Total Loss:      {result.TotalLoss:N0} VND");
            Console.WriteLine($"   Average Trade:   {result.AverageTrade:N0} VND");
            Console.WriteLine($"   Average Win:     {result.AverageWin:N0} VND");
            Console.WriteLine($"   Average Loss:    {result.AverageLoss:N0} VND");
            Console.WriteLine($"   Largest Win:     {result.LargestWin:N0} VND");
            Console.WriteLine($"   Largest Loss:    {result.LargestLoss:N0} VND");

            // Risk Metrics
            Console.WriteLine("\n⚠️  RISK METRICS:");
            Console.WriteLine($"   Profit Factor:   {result.ProfitFactor:F2}");
            Console.WriteLine($"   Expectancy:      {result.Expectancy:N0} VND");
            Console.WriteLine($"   Sharpe Ratio:    {result.SharpeRatio:F2}");
            Console.WriteLine($"   Max Drawdown:    {result.MaxDrawdown:N0} VND ({result.MaxDrawdownPercent:F2}%)");
            Console.WriteLine($"   Max Consecutive Wins:   {result.MaxConsecutiveWins}");
            Console.WriteLine($"   Max Consecutive Losses: {result.MaxConsecutiveLosses}");

            // Rating
            Console.WriteLine("\n⭐ STRATEGY RATING:");
            var rating = CalculateRating(result);
            PrintRating(rating);

            Console.WriteLine("\n" + new string('═', 80));
        }

        /// <summary>
        /// Print trade list
        /// </summary>
        public static void PrintTrades(BacktestResult result, int maxTrades = 20)
        {
            Console.WriteLine("\n" + new string('═', 120));
            Console.WriteLine($"📋 TRADE LIST (Showing last {Math.Min(maxTrades, result.TotalTrades)} trades)");
            Console.WriteLine(new string('═', 120));

            Console.WriteLine($"{"ID",-5} {"Type",-6} {"Entry Time",-20} {"Entry",-10} {"Exit Time",-20} {"Exit",-10} {"P&L",-12} {"P&L%",-8} {"Reason",-20}");
            Console.WriteLine(new string('─', 120));

            var trades = result.Trades.TakeLast(maxTrades).ToList();

            foreach (var trade in trades)
            {
                var color = trade.IsWinner ? ConsoleColor.Green : ConsoleColor.Red;
                Console.ForegroundColor = color;

                Console.WriteLine($"{trade.TradeId,-5} " +
                    $"{trade.Type,-6} " +
                    $"{trade.EntryTime:yyyy-MM-dd HH:mm:ss,-20} " +
                    $"{trade.EntryPrice,-10:N2} " +
                    $"{trade.ExitTime:yyyy-MM-dd HH:mm:ss,-20} " +
                    $"{trade.ExitPrice,-10:N2} " +
                    $"{trade.NetProfitLoss,-12:N0} " +
                    $"{trade.ProfitLossPercent,-8:F2} " +
                    $"{trade.ExitReason,-20}");

                Console.ResetColor();
            }

            Console.WriteLine(new string('═', 120));
        }

        /// <summary>
        /// Print equity curve
        /// </summary>
        public static void PrintEquityCurve(BacktestResult result, int points = 50)
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📈 EQUITY CURVE");
            Console.WriteLine(new string('═', 80));

            if (result.EquityCurve.Count == 0)
            {
                Console.WriteLine("No equity data available");
                return;
            }

            var step = Math.Max(1, result.EquityCurve.Count / points);
            var sampledPoints = result.EquityCurve.Where((x, i) => i % step == 0).ToList();

            Console.WriteLine($"{"Time",-20} {"Equity",-15} {"Drawdown",-12} {"DD%",-8} {"Chart",-30}");
            Console.WriteLine(new string('─', 80));

            var minEquity = sampledPoints.Min(p => p.Equity);
            var maxEquity = sampledPoints.Max(p => p.Equity);
            var range = maxEquity - minEquity;

            foreach (var point in sampledPoints)
            {
                var normalized = range > 0 ? (point.Equity - minEquity) / range : 0.5m;
                var barLength = (int)(normalized * 30);
                var bar = new string('█', barLength);

                var color = point.Equity >= result.InitialCapital ? ConsoleColor.Green : ConsoleColor.Red;
                Console.ForegroundColor = color;

                Console.WriteLine($"{point.Time:yyyy-MM-dd HH:mm,-20} " +
                    $"{point.Equity,-15:N0} " +
                    $"{point.Drawdown,-12:N0} " +
                    $"{point.DrawdownPercent,-8:F2} " +
                    $"{bar,-30}");

                Console.ResetColor();
            }

            Console.WriteLine(new string('═', 80));
        }

        /// <summary>
        /// Calculate strategy rating
        /// </summary>
        private static StrategyRating CalculateRating(BacktestResult result)
        {
            var rating = new StrategyRating();

            // Win Rate Score (0-25)
            if (result.WinRate >= 60) rating.WinRateScore = 25;
            else if (result.WinRate >= 50) rating.WinRateScore = 20;
            else if (result.WinRate >= 40) rating.WinRateScore = 15;
            else if (result.WinRate >= 30) rating.WinRateScore = 10;
            else rating.WinRateScore = 5;

            // Profit Factor Score (0-25)
            if (result.ProfitFactor >= 2.0m) rating.ProfitFactorScore = 25;
            else if (result.ProfitFactor >= 1.5m) rating.ProfitFactorScore = 20;
            else if (result.ProfitFactor >= 1.2m) rating.ProfitFactorScore = 15;
            else if (result.ProfitFactor >= 1.0m) rating.ProfitFactorScore = 10;
            else rating.ProfitFactorScore = 5;

            // Drawdown Score (0-25)
            if (result.MaxDrawdownPercent <= 5) rating.DrawdownScore = 25;
            else if (result.MaxDrawdownPercent <= 10) rating.DrawdownScore = 20;
            else if (result.MaxDrawdownPercent <= 15) rating.DrawdownScore = 15;
            else if (result.MaxDrawdownPercent <= 20) rating.DrawdownScore = 10;
            else rating.DrawdownScore = 5;

            // Return Score (0-25)
            if (result.NetProfitPercent >= 50) rating.ReturnScore = 25;
            else if (result.NetProfitPercent >= 30) rating.ReturnScore = 20;
            else if (result.NetProfitPercent >= 20) rating.ReturnScore = 15;
            else if (result.NetProfitPercent >= 10) rating.ReturnScore = 10;
            else if (result.NetProfitPercent >= 0) rating.ReturnScore = 5;
            else rating.ReturnScore = 0;

            rating.TotalScore = rating.WinRateScore + rating.ProfitFactorScore +
                               rating.DrawdownScore + rating.ReturnScore;

            return rating;
        }

        /// <summary>
        /// Print rating
        /// </summary>
        private static void PrintRating(StrategyRating rating)
        {
            Console.WriteLine($"   Win Rate:        {rating.WinRateScore}/25");
            Console.WriteLine($"   Profit Factor:   {rating.ProfitFactorScore}/25");
            Console.WriteLine($"   Drawdown:        {rating.DrawdownScore}/25");
            Console.WriteLine($"   Return:          {rating.ReturnScore}/25");
            Console.WriteLine($"   ─────────────────────────");

            var color = rating.TotalScore >= 80 ? ConsoleColor.Green :
                       rating.TotalScore >= 60 ? ConsoleColor.Yellow :
                       ConsoleColor.Red;

            Console.ForegroundColor = color;
            Console.WriteLine($"   TOTAL SCORE:     {rating.TotalScore}/100");

            var grade = rating.TotalScore >= 90 ? "A+ (Excellent)" :
                       rating.TotalScore >= 80 ? "A (Very Good)" :
                       rating.TotalScore >= 70 ? "B (Good)" :
                       rating.TotalScore >= 60 ? "C (Average)" :
                       rating.TotalScore >= 50 ? "D (Below Average)" :
                       "F (Poor)";

            Console.WriteLine($"   GRADE:           {grade}");
            Console.ResetColor();
        }

        private class StrategyRating
        {
            public int WinRateScore { get; set; }
            public int ProfitFactorScore { get; set; }
            public int DrawdownScore { get; set; }
            public int ReturnScore { get; set; }
            public int TotalScore { get; set; }
        }
    }
}
