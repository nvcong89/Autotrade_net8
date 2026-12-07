using System;
using System.Collections.Generic;
using System.Linq;
using StockPredictor.Models;

namespace StockPredictor.Utils
{
    /// <summary>
    /// Xử lý và chuẩn bị dữ liệu
    /// </summary>
    public static class DataProcessor
    {
        /// <summary>
        /// Chuyển đổi từ AutoTrade Bar sang StockPredictor BarData
        /// </summary>
        public static List<BarData> ConvertFromAutoTradeBars(List<object[]> autoTradeBars)
        {
            var bars = new List<BarData>();

            foreach (var bar in autoTradeBars)
            {
                try
                {
                    bars.Add(new BarData
                    {
                        Date = DateTime.Parse(bar[0].ToString()!),
                        Open = Convert.ToDecimal(bar[1]),
                        High = Convert.ToDecimal(bar[2]),
                        Low = Convert.ToDecimal(bar[3]),
                        Close = Convert.ToDecimal(bar[4]),
                        Volume = Convert.ToInt64(bar[5])
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"⚠️ Lỗi khi convert bar: {ex.Message}");
                }
            }

            return bars;
        }

        /// <summary>
        /// Tạo mock data cho testing
        /// </summary>
        public static List<BarData> GenerateMockData(int days = 1200, decimal basePrice = 1900)
        {
            var bars = new List<BarData>();
            var random = new Random(42);
            var currentPrice = basePrice;

            for (int i = 0; i < days; i++)
            {
                var date = DateTime.Now.AddDays(-days + i);

                // Random walk
                var change = (decimal)(random.NextDouble() - 0.5) * 20;
                currentPrice += change;
                currentPrice = Math.Max(1000, Math.Min(3000, currentPrice)); // Giới hạn giá

                var open = currentPrice + (decimal)(random.NextDouble() - 0.5) * 10;
                var close = currentPrice + (decimal)(random.NextDouble() - 0.5) * 10;
                var high = Math.Max(open, close) + (decimal)random.NextDouble() * 15;
                var low = Math.Min(open, close) - (decimal)random.NextDouble() * 15;
                var volume = random.Next(50000, 200000);

                bars.Add(new BarData
                {
                    Date = date,
                    Open = Math.Round(open, 2),
                    High = Math.Round(high, 2),
                    Low = Math.Round(low, 2),
                    Close = Math.Round(close, 2),
                    Volume = volume
                });
            }

            return bars;
        }

        /// <summary>
        /// Validate dữ liệu
        /// </summary>
        public static bool ValidateData(List<BarData> bars, out string errorMessage)
        {
            errorMessage = string.Empty;

            if (bars == null || bars.Count == 0)
            {
                errorMessage = "Dữ liệu rỗng";
                return false;
            }

            if (bars.Count < 50)
            {
                errorMessage = $"Cần ít nhất 50 bars, hiện có {bars.Count}";
                return false;
            }

            // Check for invalid prices
            foreach (var bar in bars)
            {
                if (bar.High < bar.Low)
                {
                    errorMessage = $"High < Low tại {bar.Date:yyyy-MM-dd}";
                    return false;
                }

                if (bar.Close > bar.High || bar.Close < bar.Low)
                {
                    errorMessage = $"Close nằm ngoài High/Low tại {bar.Date:yyyy-MM-dd}";
                    return false;
                }

                if (bar.Open > bar.High || bar.Open < bar.Low)
                {
                    errorMessage = $"Open nằm ngoài High/Low tại {bar.Date:yyyy-MM-dd}";
                    return false;
                }

                if (bar.Volume < 0)
                {
                    errorMessage = $"Volume âm tại {bar.Date:yyyy-MM-dd}";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Làm sạch dữ liệu
        /// </summary>
        public static List<BarData> CleanData(List<BarData> bars)
        {
            // Remove duplicates
            bars = bars.GroupBy(b => b.Date).Select(g => g.First()).ToList();

            // Sort by date
            bars = bars.OrderBy(b => b.Date).ToList();

            // Remove outliers (price changes > 50%)
            var cleanedBars = new List<BarData> { bars[0] };

            for (int i = 1; i < bars.Count; i++)
            {
                var prevClose = cleanedBars.Last().Close;
                var currentOpen = bars[i].Open;
                var change = Math.Abs((currentOpen - prevClose) / prevClose);

                if (change < 0.5m) // Less than 50% change
                {
                    cleanedBars.Add(bars[i]);
                }
                else
                {
                    Console.WriteLine($"⚠️ Removed outlier at {bars[i].Date:yyyy-MM-dd} (change: {change * 100:F1}%)");
                }
            }

            return cleanedBars;
        }

        /// <summary>
        /// Hiển thị thống kê dữ liệu
        /// </summary>
        public static void PrintDataStatistics(List<BarData> bars)
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📊 DATA STATISTICS");
            Console.WriteLine(new string('═', 80));

            Console.WriteLine($"\n📅 Period: {bars.First().Date:yyyy-MM-dd} → {bars.Last().Date:yyyy-MM-dd}");
            Console.WriteLine($"📊 Total Bars: {bars.Count}");
            Console.WriteLine($"📆 Days: {(bars.Last().Date - bars.First().Date).TotalDays:F0}");

            var closes = bars.Select(b => b.Close).ToList();
            var ranges = bars.Select(b => b.Range).ToList();
            var volumes = bars.Select(b => (decimal)b.Volume).ToList();

            Console.WriteLine($"\n💰 Price Statistics:");
            Console.WriteLine($"   ├─ Min: {closes.Min():N2}");
            Console.WriteLine($"   ├─ Max: {closes.Max():N2}");
            Console.WriteLine($"   ├─ Avg: {closes.Average():N2}");
            Console.WriteLine($"   └─ Current: {closes.Last():N2}");

            Console.WriteLine($"\n📏 Range Statistics:");
            Console.WriteLine($"   ├─ Min: {ranges.Min():N2}");
            Console.WriteLine($"   ├─ Max: {ranges.Max():N2}");
            Console.WriteLine($"   ├─ Avg: {ranges.Average():N2}");
            Console.WriteLine($"   └─ Current: {ranges.Last():N2}");

            Console.WriteLine($"\n📊 Volume Statistics:");
            Console.WriteLine($"   ├─ Min: {volumes.Min():N0}");
            Console.WriteLine($"   ├─ Max: {volumes.Max():N0}");
            Console.WriteLine($"   ├─ Avg: {volumes.Average():N0}");
            Console.WriteLine($"   └─ Current: {volumes.Last():N0}");

            Console.WriteLine("\n" + new string('═', 80));
        }

        /// <summary>
        /// Hiển thị 5 bars gần nhất
        /// </summary>
        public static void PrintRecentBars(List<BarData> bars, int count = 5)
        {
            Console.WriteLine($"\n📈 {count} Bars gần nhất:");
            Console.WriteLine(new string('─', 100));
            Console.WriteLine($"{"Date",-12} {"Open",10} {"High",10} {"Low",10} {"Close",10} {"Range",10} {"Volume",12}");
            Console.WriteLine(new string('─', 100));

            foreach (var bar in bars.TakeLast(count))
            {
                Console.WriteLine($"{bar.Date:yyyy-MM-dd} {bar.Open,10:N2} {bar.High,10:N2} {bar.Low,10:N2} {bar.Close,10:N2} {bar.Range,10:N2} {bar.Volume,12:N0}");
            }

            Console.WriteLine(new string('─', 100));
        }
    }
}
