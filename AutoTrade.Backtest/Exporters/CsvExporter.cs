using System;
using System.IO;
using System.Linq;
using System.Text;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Exporters
{
    /// <summary>
    /// Export backtest results to CSV
    /// </summary>
    public static class CsvExporter
    {
        public static void ExportTrades(BacktestResult result, string outputPath)
        {
            try
            {
                var csv = new StringBuilder();

                // Header
                csv.AppendLine("TradeId,Symbol,Type,EntryTime,EntryPrice,ExitTime,ExitPrice,Volume,ProfitLoss,ProfitLossPercent,Commission,NetProfitLoss,BarsInTrade,ExitReason");

                // Rows
                foreach (var trade in result.Trades)
                {
                    csv.AppendLine($"{trade.TradeId}," +
                        $"{trade.Symbol}," +
                        $"{trade.Type}," +
                        $"{trade.EntryTime:yyyy-MM-dd HH:mm:ss}," +
                        $"{trade.EntryPrice}," +
                        $"{trade.ExitTime:yyyy-MM-dd HH:mm:ss}," +
                        $"{trade.ExitPrice}," +
                        $"{trade.Volume}," +
                        $"{trade.ProfitLoss}," +
                        $"{trade.ProfitLossPercent}," +
                        $"{trade.Commission}," +
                        $"{trade.NetProfitLoss}," +
                        $"{trade.BarsInTrade}," +
                        $"{trade.ExitReason}");
                }

                File.WriteAllText(outputPath, csv.ToString());
                Console.WriteLine($"✅ Trades CSV exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting trades CSV: {ex.Message}");
            }
        }

        public static void ExportSignals(BacktestResult result, string outputPath)
        {
            try
            {
                var csv = new StringBuilder();

                // Header
                csv.AppendLine("Time,SignalType,Action,Price,Reason,Indicators");

                // Rows
                foreach (var signal in result.SignalLogs)
                {
                    var indicators = string.Join(";", signal.Indicators.Select(kv => $"{kv.Key}={kv.Value:F2}"));

                    csv.AppendLine($"{signal.Time:yyyy-MM-dd HH:mm:ss}," +
                        $"{signal.SignalType}," +
                        $"{signal.Action}," +
                        $"{signal.Price}," +
                        $"\"{signal.Reason}\"," +
                        $"\"{indicators}\"");
                }

                File.WriteAllText(outputPath, csv.ToString());
                Console.WriteLine($"✅ Signals CSV exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting signals CSV: {ex.Message}");
            }
        }

        public static void ExportEquityCurve(BacktestResult result, string outputPath)
        {
            try
            {
                var csv = new StringBuilder();

                // Header
                csv.AppendLine("Time,Equity,Drawdown,DrawdownPercent");

                // Rows
                foreach (var point in result.EquityCurve)
                {
                    csv.AppendLine($"{point.Time:yyyy-MM-dd HH:mm:ss}," +
                        $"{point.Equity}," +
                        $"{point.Drawdown}," +
                        $"{point.DrawdownPercent}");
                }

                File.WriteAllText(outputPath, csv.ToString());
                Console.WriteLine($"✅ Equity curve CSV exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting equity curve CSV: {ex.Message}");
            }
        }

        public static void ExportSummary(BacktestResult result, string outputPath)
        {
            try
            {
                var csv = new StringBuilder();

                csv.AppendLine("Metric,Value");
                csv.AppendLine($"Strategy,{result.StrategyName}");
                csv.AppendLine($"Symbol,{result.Symbol}");
                csv.AppendLine($"Start Date,{result.StartDate:yyyy-MM-dd}");
                csv.AppendLine($"End Date,{result.EndDate:yyyy-MM-dd}");
                csv.AppendLine($"Total Bars,{result.TotalBars}");
                csv.AppendLine($"Initial Capital,{result.InitialCapital}");
                csv.AppendLine($"Final Capital,{result.FinalCapital}");
                csv.AppendLine($"Net Profit,{result.NetProfit}");
                csv.AppendLine($"Net Profit %,{result.NetProfitPercent}");
                csv.AppendLine($"Total Trades,{result.TotalTrades}");
                csv.AppendLine($"Winning Trades,{result.WinningTrades}");
                csv.AppendLine($"Losing Trades,{result.LosingTrades}");
                csv.AppendLine($"Win Rate %,{result.WinRate}");
                csv.AppendLine($"Average Trade,{result.AverageTrade}");
                csv.AppendLine($"Average Win,{result.AverageWin}");
                csv.AppendLine($"Average Loss,{result.AverageLoss}");
                csv.AppendLine($"Largest Win,{result.LargestWin}");
                csv.AppendLine($"Largest Loss,{result.LargestLoss}");
                csv.AppendLine($"Profit Factor,{result.ProfitFactor}");
                csv.AppendLine($"Sharpe Ratio,{result.SharpeRatio}");
                csv.AppendLine($"Max Drawdown,{result.MaxDrawdown}");
                csv.AppendLine($"Max Drawdown %,{result.MaxDrawdownPercent}");
                csv.AppendLine($"Max Consecutive Wins,{result.MaxConsecutiveWins}");
                csv.AppendLine($"Max Consecutive Losses,{result.MaxConsecutiveLosses}");

                File.WriteAllText(outputPath, csv.ToString());
                Console.WriteLine($"✅ Summary CSV exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting summary CSV: {ex.Message}");
            }
        }
    }
}
