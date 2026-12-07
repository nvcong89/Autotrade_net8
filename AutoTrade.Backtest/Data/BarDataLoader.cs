using AutoTrade.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using Formatting = Newtonsoft.Json.Formatting;

namespace AutoTrade.Backtest.Data
{
    /// <summary>
    /// Load bar data from various sources
    /// </summary>
    public static class BarDataLoader
    {
        /// <summary>
        /// Load from JSON file
        /// </summary>
        public static List<Bar> LoadFromJson(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    Console.WriteLine($"❌ File not found: {filePath}");
                    return new List<Bar>();
                }

                var json = File.ReadAllText(filePath);
                var bars = JsonConvert.DeserializeObject<List<Bar>>(json);

                if (bars == null || bars.Count == 0)
                {
                    Console.WriteLine($"⚠️  No bars loaded from {filePath}");
                    return new List<Bar>();
                }

                // Sort by time
                bars = bars.OrderBy(b => b.OpenTime).ToList();

                Console.WriteLine($"✅ Loaded {bars.Count} bars from JSON");
                Console.WriteLine($"   Period: {bars.First().OpenTime:yyyy-MM-dd} → {bars.Last().OpenTime:yyyy-MM-dd}");

                return bars;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error loading JSON: {ex.Message}");
                return new List<Bar>();
            }
        }

        /// <summary>
        /// Load from CSV file
        /// </summary>
        public static List<Bar> LoadFromCsv(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    Console.WriteLine($"❌ File not found: {filePath}");
                    return new List<Bar>();
                }

                var bars = new List<Bar>();
                var lines = File.ReadAllLines(filePath);

                // Skip header
                for (int i = 1; i < lines.Length; i++)
                {
                    var parts = lines[i].Split(',');

                    if (parts.Length < 7)
                        continue;

                    try
                    {
                        var bar = new Bar
                        {
                            OpenTime = DateTime.Parse(parts[0]),
                            CloseTime = DateTime.Parse(parts[1]),
                            Open = decimal.Parse(parts[2]),
                            High = decimal.Parse(parts[3]),
                            Low = decimal.Parse(parts[4]),
                            Close = decimal.Parse(parts[5]),
                            Volume = long.Parse(parts[6])
                        };

                        bars.Add(bar);
                    }
                    catch
                    {
                        continue;
                    }
                }

                bars = bars.OrderBy(b => b.OpenTime).ToList();

                Console.WriteLine($"✅ Loaded {bars.Count} bars from CSV");
                Console.WriteLine($"   Period: {bars.First().OpenTime:yyyy-MM-dd} → {bars.Last().OpenTime:yyyy-MM-dd}");

                return bars;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error loading CSV: {ex.Message}");
                return new List<Bar>();
            }
        }

        /// <summary>
        /// Load from DNSE API
        /// </summary>
        public static async Task<List<Bar>> LoadFromDNSE(
            string symbol,
            string timeframe,
            int daysLookback,
            AutoTrade.Clients.DNSEClient client)
        {
            try
            {
                Console.WriteLine($"⏳ Loading data from DNSE API...");
                Console.WriteLine($"   Symbol: {symbol}");
                Console.WriteLine($"   Timeframe: {timeframe}");
                Console.WriteLine($"   Days: {daysLookback}");

                var bars = await client.GetBarsAsync(symbol, timeframe, daysLookback, "derivative");

                if (bars == null || bars.Count == 0)
                {
                    Console.WriteLine($"❌ No data received from DNSE");
                    return new List<Bar>();
                }

                Console.WriteLine($"✅ Loaded {bars.Count} bars from DNSE");
                Console.WriteLine($"   Period: {bars.First().OpenTime:yyyy-MM-dd} → {bars.Last().OpenTime:yyyy-MM-dd}");

                return bars;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error loading from DNSE: {ex.Message}");
                return new List<Bar>();
            }
        }

        /// <summary>
        /// Save bars to JSON
        /// </summary>
        public static void SaveToJson(List<Bar> bars, string filePath)
        {
            try
            {
                var json = JsonConvert.SerializeObject(bars, Formatting.Indented);
                File.WriteAllText(filePath, json);

                Console.WriteLine($"✅ Saved {bars.Count} bars to {filePath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error saving to JSON: {ex.Message}");
            }
        }

        /// <summary>
        /// Save bars to CSV
        /// </summary>
        public static void SaveToCsv(List<Bar> bars, string filePath)
        {
            try
            {
                using var writer = new StreamWriter(filePath);

                // Header
                writer.WriteLine("OpenTime,CloseTime,Open,High,Low,Close,Volume");

                // Data
                foreach (var bar in bars)
                {
                    writer.WriteLine($"{bar.OpenTime:yyyy-MM-dd HH:mm:ss}," +
                        $"{bar.CloseTime:yyyy-MM-dd HH:mm:ss}," +
                        $"{bar.Open}," +
                        $"{bar.High}," +
                        $"{bar.Low}," +
                        $"{bar.Close}," +
                        $"{bar.Volume}");
                }

                Console.WriteLine($"✅ Saved {bars.Count} bars to {filePath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error saving to CSV: {ex.Message}");
            }
        }
    }
}
