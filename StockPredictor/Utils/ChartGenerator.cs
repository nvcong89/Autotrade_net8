using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ScottPlot;
using StockPredictor.Models;

namespace StockPredictor.Utils
{
    /// <summary>
    /// Vẽ đồ thị với ScottPlot
    /// </summary>
    public static class ChartGenerator
    {
        /// <summary>
        /// Vẽ đồ thị dự báo N ngày
        /// </summary>
        public static string PlotPredictionNDays(List<BarData> bars, PredictionResult prediction, string savePath = "predictions/charts")
        {
            try
            {
                // Create directory
                if (!Directory.Exists(savePath))
                {
                    Directory.CreateDirectory(savePath);
                }

                var plot = new Plot();
                plot.Title($"📈 {prediction.ForecastDays}-DAY FORECAST");
                plot.XLabel("Date");
                plot.YLabel("Price");

                // Get recent bars (last 30 days)
                var recentBars = bars.TakeLast(30).ToList();
                var dates = recentBars.Select(b => b.Date.ToOADate()).ToArray();
                var closes = recentBars.Select(b => (double)b.Close).ToArray();
                var highs = recentBars.Select(b => (double)b.High).ToArray();
                var lows = recentBars.Select(b => (double)b.Low).ToArray();

                // Plot historical prices
                plot.Add.Scatter(dates, closes).Label = "Close Price";
                plot.Add.Scatter(dates, highs).Label = "High";
                plot.Add.Scatter(dates, lows).Label = "Low";

                // Plot forecast
                var lastDate = recentBars.Last().Date;
                var forecastDates = new List<double>();
                var forecastHighs = new List<double>();
                var forecastLows = new List<double>();

                for (int i = 1; i <= prediction.ForecastDays; i++)
                {
                    var dayKey = $"day_{i}";
                    if (prediction.Days.TryGetValue(dayKey, out var dayPred))
                    {
                        forecastDates.Add(lastDate.AddDays(i).ToOADate());
                        forecastHighs.Add((double)dayPred.PredictedHighEstimate);
                        forecastLows.Add((double)dayPred.PredictedLowEstimate);
                    }
                }

                // Forecast range
                var forecastScatter = plot.Add.Scatter(forecastDates.ToArray(), forecastHighs.ToArray());
                forecastScatter.Color = ScottPlot.Color.FromHex("#FF0000");
                forecastScatter.Label = "Forecast High";
                forecastScatter.LineStyle.Pattern = ScottPlot.LinePattern.Solid;
                forecastScatter.MarkerSize = 0;

                var forecastLowScatter = plot.Add.Scatter(forecastDates.ToArray(), forecastLows.ToArray());
                forecastLowScatter.Color = ScottPlot.Color.FromHex("#00FF00");
                forecastLowScatter.Label = "Forecast Low";
                forecastLowScatter.LineStyle.Pattern = ScottPlot.LinePattern.Solid;
                forecastLowScatter.MarkerSize = 0;

                // Legend
                plot.ShowLegend();

                // Save
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var filename = $"forecast_{prediction.ForecastDays}days_{timestamp}.png";
                var filepath = Path.Combine(savePath, filename);

                plot.SavePng(filepath, 1600, 900);

                Console.WriteLine($"\n✅ Đã lưu đồ thị vào: {filepath}");

                return filepath;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi vẽ đồ thị: {ex.Message}");
                return string.Empty;
            }
        }

        /// <summary>
        /// Vẽ đồ thị backtest
        /// </summary>
        public static string PlotBacktestResults(BacktestResult backtest, string savePath = "predictions/charts")
        {
            try
            {
                if (!Directory.Exists(savePath))
                {
                    Directory.CreateDirectory(savePath);
                }

                var plot = new Plot();
                plot.Title("🔍 BACKTEST RESULTS");
                plot.XLabel("Test Day");
                plot.YLabel("Range (points)");

                var x = Enumerable.Range(1, backtest.Predictions.Count).Select(i => (double)i).ToArray();
                var predictions = backtest.Predictions.Select(p => (double)p).ToArray();
                var actuals = backtest.Actuals.Select(a => (double)a).ToArray();

                // Plot predictions vs actuals
                var predScatter = plot.Add.Scatter(x, predictions);
                predScatter.Color = ScottPlot.Color.FromHex("#0000FF");
                predScatter.Label = "Predicted";
                predScatter.MarkerSize = 10;

                var actualScatter = plot.Add.Scatter(x, actuals);
                actualScatter.Color = ScottPlot.Color.FromHex("#FF0000");
                actualScatter.Label = "Actual";
                actualScatter.MarkerSize = 10;

                plot.ShowLegend();

                // Save
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var filename = $"backtest_{timestamp}.png";
                var filepath = Path.Combine(savePath, filename);

                plot.SavePng(filepath, 1600, 900);

                Console.WriteLine($"\n✅ Đã lưu đồ thị backtest vào: {filepath}");

                return filepath;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi vẽ đồ thị backtest: {ex.Message}");
                return string.Empty;
            }
        }
    }
}
