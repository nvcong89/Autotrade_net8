using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using StockPredictor.Models;

namespace StockPredictor.Utils
{
    /// <summary>
    /// Export dữ liệu ra JSON
    /// </summary>
    public static class JsonExporter
    {
        private static readonly JsonSerializerOptions _options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>
        /// Export prediction result
        /// </summary>
        public static string ExportPrediction(PredictionResult prediction, string? filename = null, string outputDir = "predictions")
        {
            try
            {
                // Create directory
                if (!Directory.Exists(outputDir))
                {
                    Directory.CreateDirectory(outputDir);
                    Console.WriteLine($"✅ Đã tạo thư mục: {outputDir}");
                }

                // Generate filename
                if (string.IsNullOrEmpty(filename))
                {
                    var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    filename = $"prediction_{prediction.ForecastDays}days_{timestamp}.json";
                }

                if (!filename.EndsWith(".json"))
                {
                    filename += ".json";
                }

                var filepath = Path.Combine(outputDir, filename);

                // Serialize and save
                var json = JsonSerializer.Serialize(prediction, _options);
                File.WriteAllText(filepath, json);

                Console.WriteLine($"\n✅ Đã lưu dự báo {prediction.ForecastDays} ngày vào: {filepath}");
                Console.WriteLine($"📁 Kích thước file: {new FileInfo(filepath).Length} bytes");

                return filepath;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi export JSON: {ex.Message}");
                return string.Empty;
            }
        }

        /// <summary>
        /// Export backtest result
        /// </summary>
        public static string ExportBacktest(BacktestResult backtest, string? filename = null, string outputDir = "predictions")
        {
            try
            {
                if (!Directory.Exists(outputDir))
                {
                    Directory.CreateDirectory(outputDir);
                }

                if (string.IsNullOrEmpty(filename))
                {
                    var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    filename = $"backtest_{timestamp}.json";
                }

                if (!filename.EndsWith(".json"))
                {
                    filename += ".json";
                }

                var filepath = Path.Combine(outputDir, filename);
                var json = JsonSerializer.Serialize(backtest, _options);
                File.WriteAllText(filepath, json);

                Console.WriteLine($"\n✅ Đã lưu backtest vào: {filepath}");

                return filepath;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi export backtest JSON: {ex.Message}");
                return string.Empty;
            }
        }

        /// <summary>
        /// Load prediction from JSON
        /// </summary>
        public static PredictionResult? LoadPrediction(string filepath)
        {
            try
            {
                var json = File.ReadAllText(filepath);
                var prediction = JsonSerializer.Deserialize<PredictionResult>(json, _options);

                Console.WriteLine($"✅ Đã load dự báo từ: {filepath}");
                return prediction;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi load JSON: {ex.Message}");
                return null;
            }
        }
    }
}
