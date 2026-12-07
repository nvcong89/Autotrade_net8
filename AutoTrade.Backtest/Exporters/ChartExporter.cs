using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using ScottPlot;
using AutoTrade.Backtest.Engine;
using Bar = AutoTrade.Models.Bar;

namespace AutoTrade.Backtest.Exporters
{
    /// <summary>
    /// Export charts using ScottPlot 5.1.57 (FINAL VERSION)
    /// </summary>
    public static class ChartExporter
    {
        /// <summary>
        /// Export Equity Curve chart
        /// </summary>
        public static void ExportEquityCurve(BacktestResult result, string outputPath, int width = 1920, int height = 1080)
        {
            try
            {
                if (result.EquityCurve.Count == 0)
                {
                    Console.WriteLine("⚠️  No equity data to plot");
                    return;
                }

                Plot plt = new();

                // Prepare data
                var times = result.EquityCurve.Select(e => e.Time).ToArray();
                var equity = result.EquityCurve.Select(e => (double)e.Equity).ToArray();
                var initialCapital = (double)result.InitialCapital;
                var peakCapital = (double)result.PeakCapital;

                // Plot equity line
                var equityScatter = plt.Add.Scatter(times, equity);
                equityScatter.LegendText = "Equity";
                equityScatter.LineWidth = 2;
                equityScatter.Color = Color.FromHex("#4CAF50");
                equityScatter.MarkerSize = 0;

                // Plot initial capital line
                var initialLine = plt.Add.HorizontalLine(initialCapital);
                initialLine.LegendText = "Initial Capital";
                initialLine.LineWidth = 2;
                initialLine.Color = Color.FromHex("#2196F3");
                initialLine.LinePattern = LinePattern.Dashed;

                // Plot peak capital line
                var peakLine = plt.Add.HorizontalLine(peakCapital);
                peakLine.LegendText = "Peak Capital";
                peakLine.LineWidth = 1;
                peakLine.Color = Color.FromHex("#FFC107");
                peakLine.LinePattern = LinePattern.Dotted;

                // Title and labels
                plt.Title($"Equity Curve - {result.StrategyName}");
                plt.XLabel("Time");
                plt.YLabel("Equity (VND)");

                // Show legend
                plt.ShowLegend();

                // Format X-axis as DateTime
                plt.Axes.DateTimeTicksBottom();

                // Customize grid
                plt.Grid.MajorLineColor = Color.FromHex("#E0E0E0");
                plt.Grid.MajorLineWidth = 1;

                // Add text annotation with statistics
                var statsText = $"Net Profit: {result.NetProfit:N0} VND ({result.NetProfitPercent:F2}%)\n" +
                               $"Win Rate: {result.WinRate:F2}%\n" +
                               $"Profit Factor: {result.ProfitFactor:F2}\n" +
                               $"Max Drawdown: {result.MaxDrawdownPercent:F2}%\n" +
                               $"Total Trades: {result.TotalTrades}";

                var text = plt.Add.Text(statsText, 0.02, 0.98);
                text.LabelFontSize = 12;
                text.LabelBackgroundColor = Color.FromHex("#FFFACD");
                text.LabelBorderColor = Color.FromHex("#FFD700");
                text.LabelBorderWidth = 1;
                text.OffsetX = 10;
                text.OffsetY = -10;

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Equity curve chart exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting equity curve chart: {ex.Message}");
            }
        }

        /// <summary>
        /// Export Drawdown chart
        /// </summary>
        public static void ExportDrawdownChart(BacktestResult result, string outputPath, int width = 1920, int height = 1080)
        {
            try
            {
                if (result.EquityCurve.Count == 0)
                {
                    Console.WriteLine("⚠️  No drawdown data to plot");
                    return;
                }

                Plot plt = new();

                // Prepare data
                var times = result.EquityCurve.Select(e => e.Time).ToArray();
                var drawdown = result.EquityCurve.Select(e => (double)-e.DrawdownPercent).ToArray();

                // Plot drawdown line
                var drawdownLine = plt.Add.ScatterLine(times, drawdown);
                drawdownLine.LegendText = "Drawdown";
                drawdownLine.LineWidth = 2;
                drawdownLine.Color = Color.FromHex("#F44336");
                drawdownLine.MarkerSize = 0;

                // Fill area under drawdown
                var fillCoords = new List<Coordinates>();
                fillCoords.Add(new Coordinates(times[0].ToOADate(), 0));
                for (int i = 0; i < times.Length; i++)
                {
                    fillCoords.Add(new Coordinates(times[i].ToOADate(), drawdown[i]));
                }
                fillCoords.Add(new Coordinates(times[^1].ToOADate(), 0));

                var polygon = plt.Add.Polygon(fillCoords.ToArray());
                polygon.FillColor = Color.FromHex("#F44336").WithAlpha(0.3);
                polygon.LineWidth = 0;

                // Plot zero line
                var zeroLine = plt.Add.HorizontalLine(0);
                zeroLine.LineWidth = 1;
                zeroLine.Color = Colors.Black;

                // Plot max drawdown line
                var maxDD = (double)-result.MaxDrawdownPercent;
                var maxDDLine = plt.Add.HorizontalLine(maxDD);
                maxDDLine.LegendText = $"Max DD: {result.MaxDrawdownPercent:F2}%";
                maxDDLine.LineWidth = 2;
                maxDDLine.Color = Colors.Red;
                maxDDLine.LinePattern = LinePattern.Dashed;

                // Title and labels
                plt.Title($"Drawdown Chart - {result.StrategyName}");
                plt.XLabel("Time");
                plt.YLabel("Drawdown (%)");

                // Show legend
                plt.ShowLegend();

                // Format X-axis as DateTime
                plt.Axes.DateTimeTicksBottom();

                // Customize grid
                plt.Grid.MajorLineColor = Color.FromHex("#E0E0E0");

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Drawdown chart exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting drawdown chart: {ex.Message}");
            }
        }

        /// <summary>
        /// Export Trade Distribution chart
        /// </summary>
        public static void ExportTradeDistribution(BacktestResult result, string outputPath, int width = 1920, int height = 1080)
        {
            try
            {
                if (result.Trades.Count == 0)
                {
                    Console.WriteLine("⚠️  No trades to plot");
                    return;
                }

                Plot plt = new();

                // Prepare data - group trades by P&L ranges
                var ranges = new[] { -10000m, -5000m, -2000m, -1000m, -500m, 0m, 500m, 1000m, 2000m, 5000m, 10000m };
                var labels = new List<string>();
                var counts = new List<double>();
                var colors = new List<Color>();

                for (int i = 0; i < ranges.Length - 1; i++)
                {
                    var min = ranges[i];
                    var max = ranges[i + 1];
                    var count = result.Trades.Count(t => t.NetProfitLoss >= min && t.NetProfitLoss < max);

                    labels.Add($"{min / 1000:F0}k-{max / 1000:F0}k");
                    counts.Add(count);

                    // Color based on profit/loss
                    if (min < 0)
                    {
                        colors.Add(Color.FromHex("#F44336")); // Red for losses
                    }
                    else
                    {
                        colors.Add(Color.FromHex("#4CAF50")); // Green for profits
                    }
                }

                // Create bars - FIXED: Access properties correctly
                var positions = Enumerable.Range(0, counts.Count).Select(i => (double)i).ToArray();

                for (int i = 0; i < counts.Count; i++)
                {
                    var bar = plt.Add.Bar(position: positions[i], value: counts[i]);
                    // ✅ Correct way to set bar color in ScottPlot 5.1.57
                    bar.Color = colors[i];
                }

                // Title and labels
                plt.Title($"Trade Distribution - {result.StrategyName}");
                plt.XLabel("P&L Range (VND)");
                plt.YLabel("Number of Trades");

                // Set X-axis tick labels
                var ticks = positions.Select((pos, idx) => new Tick(pos, labels[idx])).ToArray();
                plt.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericManual(ticks);
                plt.Axes.Bottom.TickLabelStyle.Rotation = 45;
                plt.Axes.Bottom.TickLabelStyle.Alignment = Alignment.MiddleRight;

                // Customize grid
                plt.Grid.MajorLineColor = Color.FromHex("#E0E0E0");

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Trade distribution chart exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting trade distribution chart: {ex.Message}");
            }
        }

        /// <summary>
        /// Export Monthly Returns chart
        /// </summary>
        public static void ExportMonthlyReturns(BacktestResult result, string outputPath, int width = 1920, int height = 1080)
        {
            try
            {
                if (result.Trades.Count == 0)
                {
                    Console.WriteLine("⚠️  No trades to plot");
                    return;
                }

                Plot plt = new();

                // Group trades by month
                var monthlyReturns = result.Trades
                    .GroupBy(t => new { t.EntryTime.Year, t.EntryTime.Month })
                    .OrderBy(g => g.Key.Year)
                    .ThenBy(g => g.Key.Month)
                    .Select(g => new
                    {
                        Label = $"{g.Key.Year}-{g.Key.Month:D2}",
                        Return = g.Sum(t => t.NetProfitLoss)
                    })
                    .ToList();

                if (monthlyReturns.Count == 0)
                {
                    Console.WriteLine("⚠️  No monthly data to plot");
                    return;
                }

                var labels = monthlyReturns.Select(m => m.Label).ToArray();
                var returns = monthlyReturns.Select(m => (double)m.Return).ToArray();
                var positions = Enumerable.Range(0, returns.Length).Select(i => (double)i).ToArray();

                // Create bars - FIXED
                for (int i = 0; i < returns.Length; i++)
                {
                    var bar = plt.Add.Bar(position: positions[i], value: returns[i]);

                    // ✅ Correct way to set bar color
                    if (returns[i] >= 0)
                    {
                        bar.Color = Color.FromHex("#4CAF50"); // Green
                    }
                    else
                    {
                        bar.Color = Color.FromHex("#F44336"); // Red
                    }
                }

                // Title and labels
                plt.Title($"Monthly Returns - {result.StrategyName}");
                plt.XLabel("Month");
                plt.YLabel("Return (VND)");

                // Set X-axis tick labels
                var ticks = positions.Select((pos, idx) => new Tick(pos, labels[idx])).ToArray();
                plt.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericManual(ticks);
                plt.Axes.Bottom.TickLabelStyle.Rotation = 45;
                plt.Axes.Bottom.TickLabelStyle.Alignment = Alignment.MiddleRight;

                // Add zero line
                var zeroLine = plt.Add.HorizontalLine(0);
                zeroLine.LineWidth = 1;
                zeroLine.Color = Colors.Black;

                // Customize grid
                plt.Grid.MajorLineColor = Color.FromHex("#E0E0E0");

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Monthly returns chart exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting monthly returns chart: {ex.Message}");
            }
        }

        /// <summary>
        /// Export Win/Loss Ratio chart (Pie Chart)
        /// </summary>
        public static void ExportWinLossChart(BacktestResult result, string outputPath, int width = 1200, int height = 800)
        {
            try
            {
                Plot plt = new();

                // Prepare data
                var values = new double[] { result.WinningTrades, result.LosingTrades };
                var labels = new[] { $"Winning\n{result.WinningTrades} trades", $"Losing\n{result.LosingTrades} trades" };
                var colors = new[]
                {
                    Color.FromHex("#4CAF50"),  // Green
                    Color.FromHex("#F44336")   // Red
                };

                // Create pie chart - FIXED
                var pie = plt.Add.Pie(values);

                // ✅ Correct way to set pie slice properties in ScottPlot 5.1.57
                for (int i = 0; i < pie.Slices.Count; i++)
                {
                    pie.Slices[i].Label = labels[i];
                    pie.Slices[i].LabelStyle.FontSize = 14;
                    pie.Slices[i].LabelStyle.Bold = true;
                    pie.Slices[i].FillColor = colors[i];
                }

                // Title
                plt.Title($"Win/Loss Ratio - {result.StrategyName}\nWin Rate: {result.WinRate:F2}%");

                // Hide axes and grid for pie chart
                plt.Axes.Frameless();
                plt.HideGrid();

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Win/Loss chart exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting win/loss chart: {ex.Message}");
            }
        }

        /// <summary>
        /// Export Equity + Drawdown Combined Chart
        /// </summary>
        public static void ExportCombinedChart(BacktestResult result, string outputPath, int width = 1920, int height = 1200)
        {
            try
            {
                if (result.EquityCurve.Count == 0)
                {
                    Console.WriteLine("⚠️  No data to plot");
                    return;
                }

                // Create two separate plots
                Plot plt1 = new();
                Plot plt2 = new();

                var times = result.EquityCurve.Select(e => e.Time).ToArray();

                // ===== TOP PLOT: Equity Curve =====
                var equity = result.EquityCurve.Select(e => (double)e.Equity).ToArray();

                var equityScatter = plt1.Add.Scatter(times, equity);
                equityScatter.LegendText = "Equity";
                equityScatter.LineWidth = 2;
                equityScatter.Color = Color.FromHex("#4CAF50");
                equityScatter.MarkerSize = 0;

                var initialLine = plt1.Add.HorizontalLine((double)result.InitialCapital);
                initialLine.LegendText = "Initial Capital";
                initialLine.LineWidth = 2;
                initialLine.Color = Color.FromHex("#2196F3");
                initialLine.LinePattern = LinePattern.Dashed;

                plt1.Title($"Equity Curve - {result.StrategyName}");
                plt1.YLabel("Equity (VND)");
                plt1.ShowLegend();
                plt1.Axes.DateTimeTicksBottom();
                plt1.Grid.MajorLineColor = Color.FromHex("#E0E0E0");

                // ===== BOTTOM PLOT: Drawdown =====
                var drawdown = result.EquityCurve.Select(e => (double)-e.DrawdownPercent).ToArray();

                var drawdownLine = plt2.Add.ScatterLine(times, drawdown);
                drawdownLine.LegendText = "Drawdown";
                drawdownLine.LineWidth = 2;
                drawdownLine.Color = Color.FromHex("#F44336");
                drawdownLine.MarkerSize = 0;

                // Fill area
                var fillCoords = new List<Coordinates>();
                fillCoords.Add(new Coordinates(times[0].ToOADate(), 0));
                for (int i = 0; i < times.Length; i++)
                {
                    fillCoords.Add(new Coordinates(times[i].ToOADate(), drawdown[i]));
                }
                fillCoords.Add(new Coordinates(times[^1].ToOADate(), 0));

                var polygon = plt2.Add.Polygon(fillCoords.ToArray());
                polygon.FillColor = Color.FromHex("#F44336").WithAlpha(0.3);
                polygon.LineWidth = 0;

                var maxDDLine = plt2.Add.HorizontalLine((double)-result.MaxDrawdownPercent);
                maxDDLine.LegendText = $"Max DD: {result.MaxDrawdownPercent:F2}%";
                maxDDLine.LineWidth = 2;
                maxDDLine.Color = Colors.Red;
                maxDDLine.LinePattern = LinePattern.Dashed;

                plt2.Title("Drawdown");
                plt2.XLabel("Time");
                plt2.YLabel("Drawdown (%)");
                plt2.ShowLegend();
                plt2.Axes.DateTimeTicksBottom();
                plt2.Grid.MajorLineColor = Color.FromHex("#E0E0E0");

                // Save separately (ScottPlot 5.x doesn't support subplots natively)
                var basePath = outputPath.Replace("_combined_chart.png", "");
                plt1.SavePng($"{basePath}_equity_only.png", width, height / 2);
                plt2.SavePng($"{basePath}_drawdown_only.png", width, height / 2);

                Console.WriteLine($"✅ Equity chart exported to: {basePath}_equity_only.png");
                Console.WriteLine($"✅ Drawdown chart exported to: {basePath}_drawdown_only.png");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting combined chart: {ex.Message}");
            }
        }

        /// <summary>
        /// Export all charts
        /// </summary>
        public static void ExportAllCharts(BacktestResult result, string basePath)
        {
            try
            {
                var chartDir = Path.Combine(basePath, "Charts");
                Directory.CreateDirectory(chartDir);

                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var chartPath = Path.Combine(chartDir, $"{result.StrategyName.Replace(" ", "_")}_{timestamp}");

                Console.WriteLine("\n⏳ Generating charts...");

                ExportEquityCurve(result, $"{chartPath}_equity.png");
                ExportDrawdownChart(result, $"{chartPath}_drawdown.png");
                ExportTradeDistribution(result, $"{chartPath}_distribution.png");
                ExportMonthlyReturns(result, $"{chartPath}_monthly.png");
                ExportWinLossChart(result, $"{chartPath}_winloss.png");

                Console.WriteLine($"\n✅ All charts exported to: {chartDir}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting all charts: {ex.Message}");
            }
        }

        /// <summary>
        /// Export Candlestick Chart with Entry/Exit signals overlay
        /// </summary>
        public static void ExportCandlestickWithSignals(BacktestResult result, List<Bar> bars, string outputPath, int width = 2400, int height = 1200, int maxBars = 500)
        {
            try
            {
                if (bars.Count == 0)
                {
                    Console.WriteLine("⚠️  No bar data to plot");
                    return;
                }

                if (result.Trades.Count == 0)
                {
                    Console.WriteLine("⚠️  No trades to overlay");
                    return;
                }

                Plot plt = new();

                // Get last N bars for better visibility
                var startIndex = Math.Max(0, bars.Count - maxBars);
                var displayBars = bars.Skip(startIndex).ToList();

                // Prepare OHLC data
                var ohlcList = new List<OHLC>();
                for (int i = 0; i < displayBars.Count; i++)
                {
                    var bar = displayBars[i];
                    ohlcList.Add(new OHLC(
                        (double)bar.Open,
                        (double)bar.High,
                        (double)bar.Low,
                        (double)bar.Close,
                        bar.OpenTime,
                        TimeSpan.FromMinutes(1) // Assuming 1-minute bars
                    ));
                }

                // Add candlestick plot
                var candlePlot = plt.Add.Candlestick(ohlcList);
                candlePlot.Axes.YAxis = plt.Axes.Left;

                // Customize candlestick colors
                candlePlot.RisingColor = Color.FromHex("#26A69A"); // Teal green
                candlePlot.FallingColor = Color.FromHex("#EF5350"); // Red

                // Get trades within display range
                var displayStartTime = displayBars.First().OpenTime;
                var displayEndTime = displayBars.Last().CloseTime;
                var displayTrades = result.Trades
                    .Where(t => t.EntryTime >= displayStartTime && t.EntryTime <= displayEndTime)
                    .ToList();

                Console.WriteLine($"   Displaying {displayBars.Count} bars and {displayTrades.Count} trades");

                // Overlay BUY signals (Long Entry)
                var buyTrades = displayTrades.Where(t => t.Type == Trade.TradeType.Long && t.Direction == Trade.TradeDirection.Entry).ToList();
                if (buyTrades.Any())
                {
                    var buyTimes = buyTrades.Select(t => t.EntryTime).ToArray();
                    var buyPrices = buyTrades.Select(t => (double)t.EntryPrice).ToArray();

                    var buyScatter = plt.Add.Scatter(buyTimes, buyPrices);
                    buyScatter.LegendText = $"BUY ({buyTrades.Count})";
                    buyScatter.Color = Color.FromHex("#4CAF50"); // Green
                    buyScatter.MarkerShape = MarkerShape.FilledTriangleUp;
                    buyScatter.MarkerSize = 12;
                    buyScatter.LineWidth = 0;
                }

                // Overlay SELL signals (Long Exit)
                var sellTrades = displayTrades.Where(t => t.Type == Trade.TradeType.Long && t.Direction == Trade.TradeDirection.Exit).ToList();
                if (sellTrades.Any())
                {
                    var sellTimes = sellTrades.Select(t => t.ExitTime).ToArray();
                    var sellPrices = sellTrades.Select(t => (double)t.ExitPrice).ToArray();

                    var sellScatter = plt.Add.Scatter(sellTimes, sellPrices);
                    sellScatter.LegendText = $"SELL ({sellTrades.Count})";
                    sellScatter.Color = Color.FromHex("#F44336"); // Red
                    sellScatter.MarkerShape = MarkerShape.FilledTriangleDown;
                    sellScatter.MarkerSize = 12;
                    sellScatter.LineWidth = 0;
                }

                // Overlay SHORT signals (Short Entry)
                var shortTrades = displayTrades.Where(t => t.Type == Trade.TradeType.Short && t.Direction == Trade.TradeDirection.Entry).ToList();
                if (shortTrades.Any())
                {
                    var shortTimes = shortTrades.Select(t => t.EntryTime).ToArray();
                    var shortPrices = shortTrades.Select(t => (double)t.EntryPrice).ToArray();

                    var shortScatter = plt.Add.Scatter(shortTimes, shortPrices);
                    shortScatter.LegendText = $"SHORT ({shortTrades.Count})";
                    shortScatter.Color = Color.FromHex("#FF9800"); // Orange
                    shortScatter.MarkerShape = MarkerShape.FilledTriangleDown;
                    shortScatter.MarkerSize = 12;
                    shortScatter.LineWidth = 0;
                }

                // Overlay COVER signals (Short Exit)
                if (shortTrades.Any())
                {
                    var coverTimes = shortTrades.Select(t => t.ExitTime).ToArray();
                    var coverPrices = shortTrades.Select(t => (double)t.ExitPrice).ToArray();

                    var coverScatter = plt.Add.Scatter(coverTimes, coverPrices);
                    coverScatter.LegendText = $"COVER ({shortTrades.Count})";
                    coverScatter.Color = Color.FromHex("#9C27B0"); // Purple
                    coverScatter.MarkerShape = MarkerShape.FilledTriangleUp;
                    coverScatter.MarkerSize = 12;
                    coverScatter.LineWidth = 0;
                }

                // Add profit/loss lines for each trade
                foreach (var trade in displayTrades.Take(50)) // Limit to 50 trades for clarity
                {
                    var lineColor = trade.IsWinner ?
                        Color.FromHex("#4CAF50").WithAlpha(0.3) :
                        Color.FromHex("#F44336").WithAlpha(0.3);

                    var exitTimeOADate = trade.ExitTime.HasValue ? trade.ExitTime.Value.ToOADate() : double.NaN;
                    var exitPrice = trade.ExitPrice.HasValue ? (double)trade.ExitPrice.Value : double.NaN;

                    var tradeLine = plt.Add.Line(
                        trade.EntryTime.ToOADate(),
                        (double)trade.EntryPrice,
                        exitTimeOADate,
                        exitPrice
                    );
                    tradeLine.Color = lineColor;
                    tradeLine.LineWidth = 1;
                    tradeLine.LinePattern = trade.IsWinner ? LinePattern.Solid : LinePattern.Dashed;
                }

                // Title and labels
                var timeRange = $"{displayStartTime:yyyy-MM-dd HH:mm} to {displayEndTime:yyyy-MM-dd HH:mm}";
                plt.Title($"Candlestick Chart with Signals - {result.StrategyName}\n{timeRange}");
                plt.XLabel("Time");
                plt.YLabel("Price");

                // Show legend
                plt.ShowLegend(Alignment.UpperLeft);

                // Format X-axis as DateTime
                plt.Axes.DateTimeTicksBottom();

                // Customize grid
                plt.Grid.MajorLineColor = Color.FromHex("#E0E0E0");
                plt.Grid.MinorLineColor = Color.FromHex("#F5F5F5");

                // Add statistics box
                var statsText = $"Period: {displayBars.Count} bars\n" +
                               $"Trades: {displayTrades.Count}\n" +
                               $"Winners: {displayTrades.Count(t => t.IsWinner)}\n" +
                               $"Losers: {displayTrades.Count(t => !t.IsWinner)}\n" +
                               $"Win Rate: {(displayTrades.Any() ? (displayTrades.Count(t => t.IsWinner) * 100.0 / displayTrades.Count) : 0):F1}%";

                var text = plt.Add.Text(statsText, 0.98, 0.98);
                text.LabelFontSize = 11;
                text.LabelBackgroundColor = Color.FromHex("#FFFFFF").WithAlpha(0.9);
                text.LabelBorderColor = Color.FromHex("#CCCCCC");
                text.LabelBorderWidth = 1;
                text.OffsetX = -10;
                text.OffsetY = -10;
                text.LabelAlignment = Alignment.UpperRight;

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Candlestick chart with signals exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting candlestick chart: {ex.Message}");
                Console.WriteLine($"   Stack trace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Export multiple candlestick charts for different time periods
        /// </summary>
        public static void ExportCandlestickChartsByPeriod(BacktestResult result, List<Bar> bars, string basePath, int barsPerChart = 500)
        {
            try
            {
                if (bars.Count == 0 || result.Trades.Count == 0)
                {
                    Console.WriteLine("⚠️  No data to plot");
                    return;
                }

                var chartDir = Path.Combine(basePath, "Candlestick_Charts");
                Directory.CreateDirectory(chartDir);

                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

                // Calculate number of charts needed
                var numCharts = (int)Math.Ceiling((double)bars.Count / barsPerChart);

                Console.WriteLine($"\n⏳ Generating {numCharts} candlestick charts...");

                for (int i = 0; i < numCharts; i++)
                {
                    var startIdx = i * barsPerChart;
                    var endIdx = Math.Min(startIdx + barsPerChart, bars.Count);
                    var periodBars = bars.Skip(startIdx).Take(endIdx - startIdx).ToList();

                    if (periodBars.Count == 0) continue;

                    var startTime = periodBars.First().OpenTime;
                    var endTime = periodBars.Last().CloseTime;

                    // Create a filtered result for this period
                    var periodTrades = result.Trades
                        .Where(t => t.EntryTime >= startTime && t.EntryTime <= endTime)
                        .ToList();

                    if (periodTrades.Count == 0) continue;

                    var periodResult = new BacktestResult
                    {
                        StrategyName = result.StrategyName,
                        Trades = periodTrades,
                        InitialCapital = result.InitialCapital,
                        FinalCapital = result.FinalCapital,
                        PeakCapital = result.PeakCapital
                    };

                    var filename = $"{result.StrategyName.Replace(" ", "_")}_{timestamp}_period_{i + 1}_of_{numCharts}.png";
                    var outputPath = Path.Combine(chartDir, filename);

                    ExportCandlestickWithSignals(periodResult, periodBars, outputPath, 2400, 1200, barsPerChart);
                }

                Console.WriteLine($"\n✅ All candlestick charts exported to: {chartDir}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting candlestick charts: {ex.Message}");
            }
        }

        /// <summary>
        /// Export candlestick chart with indicators overlay
        /// </summary>
        public static void ExportCandlestickWithIndicators(BacktestResult result, List<Bar> bars, string outputPath, int width = 2400, int height = 1400, int maxBars = 500)
        {
            try
            {
                if (bars.Count == 0)
                {
                    Console.WriteLine("⚠️  No bar data to plot");
                    return;
                }

                Plot plt = new();

                // Get last N bars
                var startIndex = Math.Max(0, bars.Count - maxBars);
                var displayBars = bars.Skip(startIndex).ToList();

                // Prepare OHLC data
                var ohlcList = new List<OHLC>();
                for (int i = 0; i < displayBars.Count; i++)
                {
                    var bar = displayBars[i];
                    ohlcList.Add(new OHLC(
                        (double)bar.Open,
                        (double)bar.High,
                        (double)bar.Low,
                        (double)bar.Close,
                        bar.OpenTime,
                        TimeSpan.FromMinutes(1)
                    ));
                }

                // Add candlestick plot
                var candlePlot = plt.Add.Candlestick(ohlcList);
                candlePlot.RisingColor = Color.FromHex("#26A69A");
                candlePlot.FallingColor = Color.FromHex("#EF5350");

                // Calculate and plot moving averages
                var closes = displayBars.Select(b => (double)b.Close).ToArray();
                var times = displayBars.Select(b => b.CloseTime).ToArray();

                // SMA 20
                var sma20 = CalculateSMA(closes, 20);
                var sma20Line = plt.Add.ScatterLine(times, sma20);
                sma20Line.LegendText = "SMA(20)";
                sma20Line.Color = Color.FromHex("#2196F3");
                sma20Line.LineWidth = 2;
                sma20Line.MarkerSize = 0;

                // SMA 50
                var sma50 = CalculateSMA(closes, 50);
                var sma50Line = plt.Add.ScatterLine(times, sma50);
                sma50Line.LegendText = "SMA(50)";
                sma50Line.Color = Color.FromHex("#FF9800");
                sma50Line.LineWidth = 2;
                sma50Line.MarkerSize = 0;

                // Overlay signals
                var displayStartTime = displayBars.First().OpenTime;
                var displayEndTime = displayBars.Last().CloseTime;
                var displayTrades = result.Trades
                    .Where(t => t.EntryTime >= displayStartTime && t.EntryTime <= displayEndTime)
                    .ToList();

                // Entry signals
                if (displayTrades.Any())
                {
                    var entryTimes = displayTrades.Select(t => t.EntryTime).ToArray();
                    var entryPrices = displayTrades.Select(t => (double)t.EntryPrice).ToArray();

                    var entryScatter = plt.Add.Scatter(entryTimes, entryPrices);
                    entryScatter.LegendText = $"Entry ({displayTrades.Count})";
                    entryScatter.Color = Color.FromHex("#4CAF50");
                    entryScatter.MarkerShape = MarkerShape.FilledCircle;
                    entryScatter.MarkerSize = 10;
                    entryScatter.LineWidth = 0;
                }

                // Exit signals
                if (displayTrades.Any())
                {
                    var exitTimes = displayTrades.Select(t => t.ExitTime).ToArray();
                    var exitPrices = displayTrades.Select(t => (double)t.ExitPrice).ToArray();

                    var exitScatter = plt.Add.Scatter(exitTimes, exitPrices);
                    exitScatter.LegendText = $"Exit ({displayTrades.Count})";
                    exitScatter.Color = Color.FromHex("#F44336");
                    exitScatter.MarkerShape = MarkerShape.FilledSquare;
                    exitScatter.MarkerSize = 10;
                    exitScatter.LineWidth = 0;
                }

                // Title and labels
                plt.Title($"Candlestick with Indicators - {result.StrategyName}");
                plt.XLabel("Time");
                plt.YLabel("Price");

                // Show legend
                plt.ShowLegend(Alignment.UpperLeft);

                // Format X-axis
                plt.Axes.DateTimeTicksBottom();

                // Grid
                plt.Grid.MajorLineColor = Color.FromHex("#E0E0E0");

                // Save
                plt.SavePng(outputPath, width, height);

                Console.WriteLine($"✅ Candlestick with indicators exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting candlestick with indicators: {ex.Message}");
            }
        }

        /// <summary>
        /// Calculate Simple Moving Average
        /// </summary>
        private static double[] CalculateSMA(double[] data, int period)
        {
            var result = new double[data.Length];

            for (int i = 0; i < data.Length; i++)
            {
                if (i < period - 1)
                {
                    result[i] = double.NaN;
                    continue;
                }

                var sum = 0.0;
                for (int j = 0; j < period; j++)
                {
                    sum += data[i - j];
                }
                result[i] = sum / period;
            }

            return result;
        }


    }
}
