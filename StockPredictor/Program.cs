using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StockPredictor.Models;
using StockPredictor.Predictors;
using StockPredictor.Utils;
using StockPredictor.Config;
using StockPredictor.Clients;
using System.IO;
using AccountInfo = StockPredictor.Models.AccountInfo;

namespace StockPredictor
{
    class Program
    {
        private static PredictorConfig _config = new();

        private static DNSEClient? _dnseClient;
        static async Task Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            PrintBanner();
            PrintIntroduction();
            try
            {
                // Menu chính
                while (true)
                {
                    Console.WriteLine("\n" + new string('═', 80));
                    Console.WriteLine("📋 MENU CHÍNH");
                    Console.WriteLine(new string('═', 80));
                    Console.WriteLine("  1. Dự báo với dữ liệu thực (từ API DNSE)");
                    //Console.WriteLine("  2. Dự báo với Mock Data (Demo)");
                    //Console.WriteLine("  3. Load dự báo từ JSON");
                    Console.WriteLine("  2. Cấu hình");
                    Console.WriteLine("  0. Thoát");
                    Console.WriteLine(new string('─', 80));

                    Console.Write("\n👉 Chọn chức năng [Enter = 1]: ");
                    var choice = Console.ReadLine()?.Trim();
                    choice = string.IsNullOrEmpty(choice) ? "1" : choice;
                    switch (choice)
                    {
                        case "1":
                            await RunWithRealDataAsync();
                            break;

                        //case "2":
                        //    await RunWithMockDataAsync();
                        //    break;

                        //case "3":
                        //    LoadPredictionFromJson();
                        //    break;

                        case "2":
                            ConfigureSettings();
                            break;

                        case "0":
                            Console.WriteLine("\n👋 Tạm biệt!");
                            return;

                        default:
                            Console.WriteLine("❌ Lựa chọn không hợp lệ!");
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"\n❌ Lỗi nghiêm trọng: {ex.Message}");
                await CleanupAsync();
            }
        }

        /// <summary>
        /// Cleanup resources trước khi thoát
        /// </summary>
        private static async Task CleanupAsync()
        {
            if (_dnseClient != null)
            {
                Console.WriteLine("🔄 Đang đóng kết nối DNSE...");
                try
                {
                    _dnseClient.Dispose();
                }
                catch { /* Ignore cleanup errors */ }
                _dnseClient = null;
            }
        }
        /// <summary>
        /// In banner
        /// </summary>
        private static void PrintBanner()
        {
            Console.Clear();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║                                                                            ║");
            Console.WriteLine("║                   📊 STOCK PREDICTOR - MACHINE LEARNING 🚀                      ║");
            Console.WriteLine("║                                                                            ║");
            Console.WriteLine("║              Advanced Machine Learning Stock Price Predictor              ║");
            Console.WriteLine("║                                                                            ║");
            Console.WriteLine("║                    Tác giả : Nguyễn Văn Công                               ║");
            Console.WriteLine("║                    GitHub  : https://github.com/nvcong89                   ║");
            Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
            Console.ResetColor();
            Console.WriteLine();
        }

        /// <summary>
        /// In giới thiệu
        /// </summary>
        private static void PrintIntroduction()
        {
            Console.WriteLine(new string('═', 80));
            Console.WriteLine("📖 GIỚI THIỆU");
            Console.WriteLine(new string('═', 80));
            Console.WriteLine();
            Console.WriteLine("🤖 Công nghệ: MARCHINE LEARNING + FastTree Regression");
            Console.WriteLine("📈 Mục đích: Dự báo biên độ dao động giá cổ phiếu");
            Console.WriteLine("🎯 Tính năng:");
            Console.WriteLine("   • Dự báo biên độ 1-10 ngày tương lai");
            Console.WriteLine("   • Tính toán 50+ chỉ báo kỹ thuật");
            Console.WriteLine("   • Backtest với dữ liệu lịch sử");
            Console.WriteLine("   • Export JSON & Charts");
            Console.WriteLine("   • Tích hợp với AutoTrade Bot");
            Console.WriteLine();
            Console.WriteLine("⚠️  Lưu ý: Đây là công cụ hỗ trợ, không phải lời khuyên tài chính!");
            Console.WriteLine(new string('═', 80));
        }

        /// <summary>
        /// Chạy với dữ liệu thực từ AutoTrade DNSEClient
        /// </summary>
        private static async Task RunWithRealDataAsync()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📥 LOAD DỮ LIỆU THỰC TỪ DNSE");
            Console.WriteLine(new string('═', 80));

            try
            {
                // 1. Initialize DNSEClient nếu chưa có
                if (_dnseClient == null)
                {
                    Console.WriteLine("\n🔐 Đang khởi tạo DNSE Client...");
                    _dnseClient = new DNSEClient();

                    // Load account info từ JSON
                    AccountInfo? accountInfo = null;

                    // Kiểm tra file AccountInfo.json
                    if (AccountLoader.FileExists())
                    {
                        Console.WriteLine("📂 Tìm thấy file AccountInfo.json");
                        Console.Write("Sử dụng thông tin từ file? (y/n, Enter = y): ");
                        var useFile = Console.ReadLine()?.Trim().ToLower();

                        if (string.IsNullOrEmpty(useFile) || useFile == "y")
                        {
                            accountInfo = AccountLoader.LoadFromFile();

                            if (accountInfo != null)
                            {
                                Console.WriteLine($"✅ Đã load thông tin: {accountInfo.EmailDNSE}");
                            }
                        }
                    }
                    else
                    {
                        Console.WriteLine("⚠️  Không tìm thấy file AccountInfo.json");
                        Console.Write("Tạo file mẫu? (y/n): ");
                        if (Console.ReadLine()?.Trim().ToLower() == "y")
                        {
                            AccountLoader.CreateSampleFile();
                            Console.WriteLine("💡 Vui lòng cập nhật thông tin trong file và chạy lại!");
                            return;
                        }
                    }

                    // Nếu không load được từ file, nhập thủ công
                    string username;
                    string password;

                    if (accountInfo != null)
                    {
                        username = accountInfo.EmailDNSE;
                        password = accountInfo.PasswordDNSE;
                    }
                    else
                    {
                        Console.WriteLine("\n⌨️  Nhập thông tin đăng nhập thủ công:");

                        Console.Write("Username/Email: ");
                        username = Console.ReadLine()?.Trim() ?? string.Empty;

                        if (string.IsNullOrEmpty(username))
                        {
                            Console.WriteLine("❌ Username không được để trống!");
                            return;
                        }

                        Console.Write("Password: ");
                        password = ReadPassword();

                        if (string.IsNullOrEmpty(password))
                        {
                            Console.WriteLine("❌ Password không được để trống!");
                            return;
                        }
                    }

                    // Authenticate
                    Console.WriteLine("\n⏳ Đang đăng nhập DNSE...");
                    var loginSuccess = await _dnseClient.AuthenticateAsync(username, password);

                    if (!loginSuccess)
                    {
                        Console.WriteLine("❌ Đăng nhập thất bại!");
                        Console.WriteLine("💡 Gợi ý:");
                        Console.WriteLine("   - Kiểm tra username/password");
                        Console.WriteLine("   - Kiểm tra kết nối internet");
                        Console.WriteLine("   - Thử đăng nhập trên web DNSE");
                        _dnseClient = null;
                        return;
                    }

                    Console.WriteLine("✅ Đăng nhập thành công!");
                }
                else
                {
                    Console.WriteLine("\n✅ Đã kết nối DNSE");
                }

                // 3. Chọn timeframe
                var timeframe = PromptForTimeframe();

                // 4. Nhập số lượng bars
                Console.Write($"\nSố lượng bars (Enter = {_config.MaxBarsHistory}): ");
                var barsInput = Console.ReadLine()?.Trim();
                var barsCount = string.IsNullOrEmpty(barsInput) ? _config.MaxBarsHistory : int.Parse(barsInput);

                // Validate bars count
                if (barsCount < 100)
                {
                    Console.WriteLine("⚠️  Khuyến nghị tối thiểu 500 bars để model hoạt động tốt");
                    Console.Write("Tiếp tục? (y/n): ");
                    if (Console.ReadLine()?.Trim().ToLower() != "y")
                    {
                        return;
                    }
                }

                // 5. Chọn loại thị trường
                Console.WriteLine("\nLoại thị trường:");
                
                Console.WriteLine("  1. Phái sinh (derivative)");
                Console.WriteLine("  2. Chỉ số Index (index)");
                Console.WriteLine("  3. Cổ phiếu (stock)");
                
                Console.Write("Chọn (Enter = 1): ");
                var marketTypeInput = Console.ReadLine()?.Trim();
                //var marketType = (string.IsNullOrEmpty(marketTypeInput) || marketTypeInput == "1") ? "stock" : "derivative";
                var marketType = "derivative";
                if (string.IsNullOrEmpty(marketTypeInput) || marketTypeInput == "1")
                {
                    marketType = "derivative";
                }
                else if(marketTypeInput == "2")
                {
                    marketType = "index";
                }
                else
                {
                    marketType = "stock";
                }

                // 2. Nhập mã cổ phiếu
                var symbol = "VNINDEX";
                if (marketType == "derivative")
                {
                    symbol = "VN30F1M";
                }
                else
                {
                    symbol = PromptForSymbol();
                }

                // 6. Chọn sử dụng OpenTime hay CloseTime
                //Console.WriteLine("\nChọn timestamp:");
                //Console.WriteLine("  1. OpenTime (thời điểm mở bar) - Khuyến nghị");
                //Console.WriteLine("  2. CloseTime (thời điểm đóng bar)");
                //Console.Write("Chọn (Enter = 1): ");
                //var timeChoice = Console.ReadLine()?.Trim();
                var timeChoice = "1";
                var useCloseTime = timeChoice == "2";

                // 7. Lấy dữ liệu từ DNSE
                Console.WriteLine($"\n⏳ Đang tải {barsCount} bars {timeframe} cho {symbol} ({marketType})...");

                List<Bar> autoTradeBars;
                try
                {
                    autoTradeBars = await _dnseClient.GetBarsAsync(symbol, timeframe, barsCount, marketType);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Lỗi khi tải dữ liệu: {ex.Message}");

                    // Nếu lỗi authentication, reset client
                    if (ex.Message.Contains("401") || ex.Message.Contains("Unauthorized") ||
                        ex.Message.Contains("authentication"))
                    {
                        Console.WriteLine("🔄 Session hết hạn. Vui lòng đăng nhập lại.");
                        _dnseClient = null;
                    }
                    return;
                }

                if (autoTradeBars == null || autoTradeBars.Count == 0)
                {
                    Console.WriteLine("❌ Không có dữ liệu!");
                    Console.WriteLine("💡 Gợi ý:");
                    Console.WriteLine("   - Kiểm tra mã cổ phiếu có đúng không");
                    Console.WriteLine("   - Thử giảm số lượng bars");
                    Console.WriteLine("   - Kiểm tra loại thị trường (stock/derivative)");
                    Console.WriteLine("   - Kiểm tra timeframe có được hỗ trợ không");
                    return;
                }

                Console.WriteLine($"✅ Đã tải {autoTradeBars.Count} bars từ DNSE");

                // 8. Hiển thị sample data từ AutoTrade
                PrintAutoTradeBarsInfo(autoTradeBars, symbol, timeframe);

                // 9. Convert sang StockPredictor BarData format
                Console.WriteLine("\n🔄 Đang chuyển đổi dữ liệu...");
                var bars = ConvertFromAutoTradeBars(autoTradeBars, useCloseTime);

                if (bars.Count == 0)
                {
                    Console.WriteLine("❌ Không có dữ liệu sau khi convert!");
                    return;
                }

                Console.WriteLine($"✅ Đã chuyển đổi {bars.Count} bars");

                // 10. Hiển thị thông tin dữ liệu sau convert
                PrintDataInfo(bars, symbol, timeframe);

                // 11. Confirm trước khi chạy
                Console.Write("\n▶️  Bắt đầu dự báo? (y/n, Enter = y): ");
                var confirm = Console.ReadLine()?.Trim().ToLower();
                if (!string.IsNullOrEmpty(confirm) && confirm != "y")
                {
                    Console.WriteLine("❌ Đã hủy");
                    return;
                }

                // 12. Chạy workflow dự báo
                await RunPredictionWorkflowAsync(bars, symbol);
            }
            catch (FormatException)
            {
                Console.WriteLine("❌ Định dạng số không hợp lệ!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi: {ex.Message}");
                Console.WriteLine($"📋 Chi tiết: {ex.GetType().Name}");

                if (_config.EnableDebugMode)
                {
                    Console.WriteLine($"Stack trace: {ex.StackTrace}");
                }

                // Reset client nếu lỗi nghiêm trọng
                if (ex.Message.Contains("authentication") || ex.Message.Contains("unauthorized"))
                {
                    _dnseClient = null;
                    Console.WriteLine("\n🔄 Vui lòng thử đăng nhập lại");
                }
            }
        }






        /// <summary>
        /// Prompt nhập mã cổ phiếu
        /// </summary>
        private static string PromptForSymbol()
        {
            while (true)
            {
                Console.Write("\n📊 Nhập mã cổ phiếu (VD: HPG, VNM): ");
                var symbol = Console.ReadLine()?.Trim().ToUpper();

                if (!string.IsNullOrEmpty(symbol))
                {
                    return symbol;
                }

                Console.WriteLine("❌ Mã cổ phiếu không hợp lệ!");
            }
        }

        /// <summary>
        /// Prompt chọn timeframe
        /// </summary>
        private static string PromptForTimeframe()
        {
            Console.WriteLine("\n⏰ Chọn timeframe:");
            Console.WriteLine("  1. 1D (Daily) - Khuyến nghị");
            Console.WriteLine("  2. 4H (4 Hours)");
            Console.WriteLine("  3. 1H (1 Hour)");
            Console.WriteLine("  4. 30m (30 Minutes)");
            Console.WriteLine("  5. 15m (15 Minutes)");

            Console.Write("Chọn (Enter = 1): ");
            var choice = Console.ReadLine()?.Trim();

            return choice switch
            {
                "2" => "4H",
                "3" => "1H",
                "4" => "30",
                "5" => "15",
                _ => "1D"
            };
        }

        /// <summary>
        /// Convert từ AutoTrade Bar sang StockPredictor BarData
        /// </summary>
        /// <param name="autoTradeBars">List bars từ AutoTrade</param>
        /// <param name="useCloseTime">True: dùng CloseTime, False: dùng OpenTime (default)</param>
        /// <returns>List BarData đã convert và sort</returns>
        private static List<BarData> ConvertFromAutoTradeBars(
            List<Bar> autoTradeBars,
            bool useCloseTime = false)
        {
            if (autoTradeBars == null || autoTradeBars.Count == 0)
            {
                Console.WriteLine("⚠️  Danh sách bars rỗng!");
                return new List<BarData>();
            }

            var result = new List<BarData>();

            Console.WriteLine($"🔄 Đang convert {autoTradeBars.Count} bars...");

            foreach (var bar in autoTradeBars)
            {
                try
                {
                    result.Add(new BarData
                    {
                        // Chọn OpenTime hoặc CloseTime
                        Date = useCloseTime ? bar.CloseTime : bar.OpenTime,

                        // OHLC - Direct mapping (cùng kiểu decimal)
                        Open = bar.Open,
                        High = bar.High,
                        Low = bar.Low,
                        Close = bar.Close,

                        // Volume - Direct mapping (cùng kiểu long)
                        Volume = bar.Volume

                        // Range, Body, UpperShadow, LowerShadow tự động tính toán
                        // Không cần assign vì là computed properties
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"⚠️  Lỗi khi convert bar {bar.OpenTime}: {ex.Message}");
                    // Skip bar lỗi, tiếp tục
                }
            }

            // Sắp xếp theo thời gian tăng dần
            result = result.OrderBy(b => b.Date).ToList();

            // Validate sau khi convert
            if (result.Count != autoTradeBars.Count)
            {
                Console.WriteLine($"⚠️  Mất {autoTradeBars.Count - result.Count} bars trong quá trình convert");
            }

            return result;
        }


        /// <summary>
        /// Đọc password an toàn (ẩn ký tự)
        /// </summary>
        private static string ReadPassword()
        {
            var password = string.Empty;
            ConsoleKey key;

            do
            {
                var keyInfo = Console.ReadKey(intercept: true);
                key = keyInfo.Key;

                if (key == ConsoleKey.Backspace && password.Length > 0)
                {
                    Console.Write("\b \b");
                    password = password[0..^1];
                }
                else if (!char.IsControl(keyInfo.KeyChar))
                {
                    Console.Write("*");
                    password += keyInfo.KeyChar;
                }
            } while (key != ConsoleKey.Enter);

            Console.WriteLine();
            return password;
        }

        /// <summary>
        /// Chạy với Mock Data
        /// </summary>
        private static async Task RunWithMockDataAsync()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("🎲 GENERATE MOCK DATA");
            Console.WriteLine(new string('═', 80));

            Console.Write("\nSố ngày dữ liệu (Enter = 1200): ");
            var daysInput = Console.ReadLine()?.Trim();
            var days = string.IsNullOrEmpty(daysInput) ? 1200 : int.Parse(daysInput);

            Console.WriteLine($"\n⏳ Đang tạo {days} ngày mock data...");
            var bars = DataProcessor.GenerateMockData(days);

            Console.WriteLine($"✅ Đã tạo {bars.Count} bars");

            await RunPredictionWorkflowAsync(bars, "MOCK_VN30F");
        }

        /// <summary>
        /// Workflow dự báo chính
        /// </summary>
        private static async Task RunPredictionWorkflowAsync(List<BarData> bars, string symbol)
        {
            // Validate data
            if (!DataProcessor.ValidateData(bars, out var errorMessage))
            {
                Console.WriteLine($"❌ Dữ liệu không hợp lệ: {errorMessage}");
                return;
            }

            // Clean data
            Console.WriteLine("\n🧹 Đang làm sạch dữ liệu...");
            bars = DataProcessor.CleanData(bars);

            // Statistics
            DataProcessor.PrintDataStatistics(bars);
            DataProcessor.PrintRecentBars(bars, 5);

            // Create predictor
            var predictor = new VolatilityPredictorV3
            {
                LookbackPeriod = _config.LookbackPeriod,
                MaxBarsHistory = _config.MaxBarsHistory
            };

            // Train
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("🤖 TRAINING MODEL");
            Console.WriteLine(new string('═', 80));

            try
            {
                await predictor.TrainAsync(bars);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi training: {ex.Message}");
                return;
            }

            // Nhập số ngày dự báo
            var forecastDays = PromptForForecastDays();

            // Predict
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine($"🔮 DỰ BÁO {forecastDays} NGÀY");
            Console.WriteLine(new string('═', 80));

            PredictionResult? prediction = null;
            try
            {
                prediction = await predictor.PredictNextNDaysAsync(bars, forecastDays);
                PrintPredictionResult(prediction, symbol);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi dự báo: {ex.Message}");
                return;
            }

            // Export JSON
            if (_config.EnableJsonExport && prediction != null)
            {
                Console.Write("\n💾 Export JSON? (y/n, Enter = y): ");
                var exportChoice = Console.ReadLine()?.Trim().ToLower();

                if (string.IsNullOrEmpty(exportChoice) || exportChoice == "y")
                {
                    JsonExporter.ExportPrediction(prediction, null, _config.OutputDirectory);
                }
            }

            // Backtest
            Console.Write("\n🔍 Chạy Backtest? (y/n, Enter = y): ");
            var backtestChoice = Console.ReadLine()?.Trim().ToLower();

            if (string.IsNullOrEmpty(backtestChoice) || backtestChoice == "y")
            {
                await RunBacktestAsync(predictor, bars);
            }

            // Charts
            if (_config.EnableCharts && prediction != null)
            {
                Console.Write("\n📊 Vẽ đồ thị? (y/n, Enter = y): ");
                var chartChoice = Console.ReadLine()?.Trim().ToLower();

                if (string.IsNullOrEmpty(chartChoice) || chartChoice == "y")
                {
                    ChartGenerator.PlotPredictionNDays(bars, prediction, _config.ChartDirectory);
                }
            }

            Console.WriteLine("\n✅ Hoàn tất!");
        }

        /// <summary>
        /// Chạy backtest
        /// </summary>
        private static async Task RunBacktestAsync(IVolatilityPredictor predictor, List<BarData> bars)
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("🔍 BACKTEST");
            Console.WriteLine(new string('═', 80));

            Console.Write("\nSố ngày test (Enter = 5): ");
            var testDaysInput = Console.ReadLine()?.Trim();
            var testDays = string.IsNullOrEmpty(testDaysInput) ? 5 : int.Parse(testDaysInput);

            try
            {
                var backtest = await predictor.BacktestAsync(bars, testDays);
                PrintBacktestResult(backtest);

                // Export backtest
                Console.Write("\n💾 Export backtest JSON? (y/n): ");
                if (Console.ReadLine()?.Trim().ToLower() == "y")
                {
                    JsonExporter.ExportBacktest(backtest, null, _config.OutputDirectory);
                }

                // Chart backtest
                Console.Write("\n📊 Vẽ đồ thị backtest? (y/n): ");
                if (Console.ReadLine()?.Trim().ToLower() == "y")
                {
                    ChartGenerator.PlotBacktestResults(backtest, _config.ChartDirectory);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi khi backtest: {ex.Message}");
            }
        }

        /// <summary>
        /// Prompt số ngày dự báo
        /// </summary>
        private static int PromptForForecastDays()
        {
            while (true)
            {
                Console.Write($"\n📅 Số ngày dự báo (1-{_config.MaxForecastDays}, Enter = {_config.DefaultForecastDays}): ");
                var input = Console.ReadLine()?.Trim();

                if (string.IsNullOrEmpty(input))
                {
                    return _config.DefaultForecastDays;
                }

                if (int.TryParse(input, out var days))
                {
                    if (days >= 1 && days <= _config.MaxForecastDays)
                    {
                        if (days > 5)
                        {
                            Console.Write($"⚠️  Dự báo {days} ngày có độ tin cậy thấp. Tiếp tục? (y/n): ");
                            if (Console.ReadLine()?.Trim().ToLower() != "y")
                            {
                                continue;
                            }
                        }
                        return days;
                    }
                }

                Console.WriteLine($"❌ Vui lòng nhập số từ 1-{_config.MaxForecastDays}");
            }
        }

        /// <summary>
        /// In kết quả dự báo
        /// </summary>
        private static void PrintPredictionResult(PredictionResult prediction, string symbol)
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine($"🔮 KẾT QUẢ DỰ BÁO {prediction.ForecastDays} NGÀY - {symbol}");
            Console.WriteLine(new string('═', 80));

            Console.WriteLine($"\n📅 Thời điểm: {prediction.PredictionDate:yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine($"💰 Giá hiện tại: {prediction.CurrentClose:N2}");
            Console.WriteLine($"🤖 Model: {prediction.ModelType}");

            // Print each day
            for (int i = 1; i <= prediction.ForecastDays; i++)
            {
                var dayKey = $"day_{i}";
                if (prediction.Days.TryGetValue(dayKey, out var dayPred))
                {
                    Console.WriteLine("\n" + new string('─', 80));
                    Console.WriteLine($"📊 NGÀY {i}");
                    Console.WriteLine(new string('─', 80));

                    Console.WriteLine($"🎯 Biên độ dự báo: {dayPred.PredictedRange:N2} điểm ({dayPred.PredictedRangePct:N2}%)");
                    Console.WriteLine($"✅ Độ tin cậy: {dayPred.ConfidenceLevel:F1}%");

                    var rating = dayPred.ConfidenceLevel switch
                    {
                        >= 80 => "⭐⭐⭐⭐⭐ XUẤT SẮC",
                        >= 70 => "⭐⭐⭐⭐ TỐT",
                        >= 60 => "⭐⭐⭐ TRUNG BÌNH",
                        >= 50 => "⭐⭐ THẤP",
                        _ => "⭐ RẤT THẤP"
                    };
                    Console.WriteLine($"   {rating}");

                    Console.WriteLine($"\n📏 Khoảng tin cậy 80%:");
                    Console.WriteLine($"   🔻 Lower: {dayPred.ConfidenceIntervalLower:N2}");
                    Console.WriteLine($"   📊 Median: {dayPred.ConfidenceIntervalMedian:N2}");
                    Console.WriteLine($"   🔺 Upper: {dayPred.ConfidenceIntervalUpper:N2}");

                    Console.WriteLine($"\n📈 Ước tính giá:");
                    Console.WriteLine($"   High: ~{dayPred.PredictedHighEstimate:N2}");
                    Console.WriteLine($"   Low:  ~{dayPred.PredictedLowEstimate:N2}");
                }
            }

            // Summary
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📊 TỔNG KẾT");
            Console.WriteLine(new string('═', 80));

            Console.WriteLine($"\n📈 Biên độ trung bình: {prediction.Summary.AvgRange:N2} điểm");
            Console.WriteLine($"📊 Tổng biên độ: {prediction.Summary.TotalRange:N2} điểm");
            Console.WriteLine($"✅ Độ tin cậy TB: {prediction.Summary.AvgConfidence:F1}%");
            Console.WriteLine($"\n🔍 Xu hướng: {prediction.Summary.Trend}");
            Console.WriteLine($"⚠️  Mức rủi ro: {prediction.Summary.RiskLevel}");

            Console.WriteLine("\n" + new string('═', 80));
        }

        /// <summary>
        /// In kết quả backtest
        /// </summary>
        private static void PrintBacktestResult(BacktestResult backtest)
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📊 KẾT QUẢ BACKTEST");
            Console.WriteLine(new string('═', 80));

            Console.WriteLine($"\n🎯 Độ chính xác:");
            Console.WriteLine($"   • MAE: {backtest.MAE:N2} điểm");
            Console.WriteLine($"   • MAPE: {backtest.MAPE:N2}%");
            Console.WriteLine($"   • RMSE: {backtest.RMSE:N2} điểm");
            Console.WriteLine($"   • Accuracy: {backtest.Accuracy:N2}%");

            if (backtest.DirectionalAccuracy > 0)
            {
                Console.WriteLine($"   • Directional Accuracy: {backtest.DirectionalAccuracy:N2}%");
            }

            Console.WriteLine($"\n📊 Thống kê:");
            Console.WriteLine($"   • Avg Prediction: {backtest.AvgPrediction:N2}");
            Console.WriteLine($"   • Avg Actual: {backtest.AvgActual:N2}");
            Console.WriteLine($"   • Bias: {backtest.Bias:+N2} ({backtest.BiasPct:+N2}%)");

            if (Math.Abs(backtest.BiasPct) < 5)
            {
                Console.WriteLine($"   ✅ Model không có bias đáng kể");
            }
            else if (backtest.BiasPct > 0)
            {
                Console.WriteLine($"   ⚠️  Model có xu hướng dự báo CAO hơn thực tế");
            }
            else
            {
                Console.WriteLine($"   ⚠️  Model có xu hướng dự báo THẤP hơn thực tế");
            }

            Console.WriteLine($"\n⚠️  Extremes:");
            Console.WriteLine($"   • Max Error: {backtest.MaxError:N2} (Day {backtest.MaxErrorDay})");

            Console.WriteLine("\n" + new string('═', 80));
        }

        /// <summary>
        /// Load prediction từ JSON
        /// </summary>
        private static void LoadPredictionFromJson()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📂 LOAD PREDICTION FROM JSON");
            Console.WriteLine(new string('═', 80));

            Console.Write("\nĐường dẫn file JSON: ");
            var filepath = Console.ReadLine()?.Trim();

            if (string.IsNullOrEmpty(filepath))
            {
                Console.WriteLine("❌ Đường dẫn không hợp lệ");
                return;
            }

            var prediction = JsonExporter.LoadPrediction(filepath);

            if (prediction != null)
            {
                PrintPredictionResult(prediction, "LOADED");
            }
        }

        /// <summary>
        /// Cấu hình settings
        /// </summary>
        private static void ConfigureSettings()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("⚙️  CẤU HÌNH");
            Console.WriteLine(new string('═', 80));

            Console.WriteLine($"\n1. Lookback Period: {_config.LookbackPeriod}");
            Console.WriteLine($"2. Max Bars History: {_config.MaxBarsHistory}");
            Console.WriteLine($"3. Default Forecast Days: {_config.DefaultForecastDays}");
            Console.WriteLine($"4. Max Forecast Days: {_config.MaxForecastDays}");
            Console.WriteLine($"5. Enable Charts: {_config.EnableCharts}");
            Console.WriteLine($"6. Enable JSON Export: {_config.EnableJsonExport}");
            Console.WriteLine($"7. Output Directory: {_config.OutputDirectory}");
            Console.WriteLine($"8. DNSE Connection: {(_dnseClient != null ? "✅ Connected" : "❌ Disconnected")}");
            Console.WriteLine($"9. Debug Mode: {(_config.EnableDebugMode ? "✅ ON" : "❌ OFF")}");
            Console.WriteLine($"10. Account File: {(AccountLoader.FileExists() ? "✅ Exists" : "❌ Not Found")}");
            Console.WriteLine($"0. Quay lại");

            Console.Write("\nChọn mục cần thay đổi: ");
            var choice = Console.ReadLine()?.Trim();

            switch (choice)
            {
                case "1":
                    Console.Write("Nhập Lookback Period: ");
                    if (int.TryParse(Console.ReadLine(), out var lookback))
                        _config.LookbackPeriod = lookback;
                    break;

                case "2":
                    Console.Write("Nhập Max Bars History: ");
                    if (int.TryParse(Console.ReadLine(), out var maxBars))
                        _config.MaxBarsHistory = maxBars;
                    break;

                case "3":
                    Console.Write("Nhập Default Forecast Days: ");
                    if (int.TryParse(Console.ReadLine(), out var defaultDays))
                        _config.DefaultForecastDays = defaultDays;
                    break;

                case "4":
                    Console.Write("Nhập Max Forecast Days: ");
                    if (int.TryParse(Console.ReadLine(), out var maxDays))
                        _config.MaxForecastDays = maxDays;
                    break;

                case "5":
                    _config.EnableCharts = !_config.EnableCharts;
                    Console.WriteLine($"✓ Enable Charts: {_config.EnableCharts}");
                    break;

                case "6":
                    _config.EnableJsonExport = !_config.EnableJsonExport;
                    Console.WriteLine($"✓ Enable JSON Export: {_config.EnableJsonExport}");
                    break;

                case "7":
                    Console.Write("Nhập Output Directory: ");
                    var dir = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(dir))
                        _config.OutputDirectory = dir;
                    break;
                case "8":
                    if (_dnseClient != null)
                    {
                        Console.Write("Ngắt kết nối DNSE? (y/n): ");
                        if (Console.ReadLine()?.Trim().ToLower() == "y")
                        {
                            CleanupAsync().Wait();
                            Console.WriteLine("✓ Đã ngắt kết nối");
                        }
                    }
                    else
                    {
                        Console.WriteLine("ℹ️  Chưa kết nối. Chọn option 1 để kết nối.");
                    }
                    break;
                case "9":
                    _config.EnableDebugMode = !_config.EnableDebugMode;
                    Console.WriteLine($"✓ Debug Mode: {_config.EnableDebugMode}");
                    break;
                case "10":
                    ManageAccountFile();
                    break;

                case "0":
                    return;

                default:
                    Console.WriteLine("❌ Lựa chọn không hợp lệ!");
                    break;

            }

            Console.WriteLine("\n✅ Đã cập nhật cấu hình!");
        }

        /// <summary>
        /// Hiển thị thông tin tổng quan về dữ liệu (sau khi convert)
        /// </summary>
        private static void PrintDataInfo(List<BarData> bars, string symbol, string timeframe)
        {
            if (bars == null || bars.Count == 0) return;

            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine($"📊 DỮ LIỆU SAU CONVERT - {symbol} ({timeframe})");
            Console.WriteLine(new string('═', 80));

            var firstBar = bars.First();
            var lastBar = bars.Last();

            Console.WriteLine($"\n📅 Thời gian:");
            Console.WriteLine($"   • Từ: {firstBar.Date:yyyy-MM-dd HH:mm}");
            Console.WriteLine($"   • Đến: {lastBar.Date:yyyy-MM-dd HH:mm}");
            Console.WriteLine($"   • Số bars: {bars.Count}");
            Console.WriteLine($"   • Khoảng cách: {(lastBar.Date - firstBar.Date).TotalDays:N1} ngày");

            var avgVolume = bars.Average(b => b.Volume);
            var avgRange = bars.Average(b => b.Range);
            var avgBody = bars.Average(b => b.Body);
            var maxRange = bars.Max(b => b.Range);
            var minRange = bars.Min(b => b.Range);

            Console.WriteLine($"\n💰 Giá:");
            Console.WriteLine($"   • Giá hiện tại: {lastBar.Close:N2}");
            Console.WriteLine($"   • Cao nhất: {bars.Max(b => b.High):N2}");
            Console.WriteLine($"   • Thấp nhất: {bars.Min(b => b.Low):N2}");
            Console.WriteLine($"   • Biên độ tổng: {(bars.Max(b => b.High) - bars.Min(b => b.Low)):N2}");

            Console.WriteLine($"\n📊 Biên độ bar:");
            Console.WriteLine($"   • Trung bình: {avgRange:N2} ({(avgRange / lastBar.Close * 100):N2}%)");
            Console.WriteLine($"   • Cao nhất: {maxRange:N2} ({(maxRange / lastBar.Close * 100):N2}%)");
            Console.WriteLine($"   • Thấp nhất: {minRange:N2} ({(minRange / lastBar.Close * 100):N2}%)");
            Console.WriteLine($"   • Body TB: {avgBody:N2} ({(avgBody / avgRange * 100):N2}% của Range)");

            Console.WriteLine($"\n📦 Volume:");
            Console.WriteLine($"   • Trung bình: {avgVolume:N0}");
            Console.WriteLine($"   • Cao nhất: {bars.Max(b => b.Volume):N0}");
            Console.WriteLine($"   • Thấp nhất: {bars.Min(b => b.Volume):N0}");

            // Phân tích xu hướng gần đây
            var recentBars = bars.TakeLast(20).ToList();
            var recentUpCount = recentBars.Count(b => b.Close > b.Open);
            var recentDownCount = recentBars.Count(b => b.Close < b.Open);

            Console.WriteLine($"\n📈 Xu hướng 20 bars gần nhất:");
            Console.WriteLine($"   • 🟢 Tăng: {recentUpCount} ({recentUpCount * 100.0 / recentBars.Count:N1}%)");
            Console.WriteLine($"   • 🔴 Giảm: {recentDownCount} ({recentDownCount * 100.0 / recentBars.Count:N1}%)");

            var trend = recentUpCount > recentDownCount ? "📈 TĂNG" :
                        recentUpCount < recentDownCount ? "📉 GIẢM" : "➡️ SIDEWAY";
            Console.WriteLine($"   • Xu hướng: {trend}");

            // Hiển thị 3 bars gần nhất
            Console.WriteLine($"\n📋 3 Bars gần nhất:");
            foreach (var bar in bars.TakeLast(3))
            {
                var change = bar.Close - bar.Open;
                var changePct = bar.Open > 0 ? (change / bar.Open * 100) : 0;
                var color = change >= 0 ? "🟢" : "🔴";
                var bodyRatio = bar.Range > 0 ? (bar.Body / bar.Range * 100) : 0;

                Console.WriteLine($"   {color} {bar.Date:yyyy-MM-dd HH:mm} | " +
                                 $"O:{bar.Open:N2} H:{bar.High:N2} L:{bar.Low:N2} C:{bar.Close:N2} | " +
                                 $"{changePct:+0.00;-0.00}% | " +
                                 $"Body:{bodyRatio:N0}% | " +
                                 $"Vol:{bar.Volume:N0}");
            }

            Console.WriteLine(new string('═', 80));
        }


        /// <summary>
        /// Hiển thị thông tin bars từ AutoTrade (trước khi convert)
        /// </summary>
        private static void PrintAutoTradeBarsInfo(List<Bar> bars, string symbol, string timeframe)
        {
            if (bars == null || bars.Count == 0) return;

            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine($"📊 DỮ LIỆU GỐC TỪ AUTOTRADE - {symbol} ({timeframe})");
            Console.WriteLine(new string('═', 80));

            var firstBar = bars.First();
            var lastBar = bars.Last();

            Console.WriteLine($"\n📅 Thời gian:");
            Console.WriteLine($"   • Từ: {firstBar.OpenTime:yyyy-MM-dd HH:mm} → {firstBar.CloseTime:yyyy-MM-dd HH:mm}");
            Console.WriteLine($"   • Đến: {lastBar.OpenTime:yyyy-MM-dd HH:mm} → {lastBar.CloseTime:yyyy-MM-dd HH:mm}");
            Console.WriteLine($"   • Số bars: {bars.Count}");

            // Statistics
            var bullishCount = bars.Count(b => b.IsBullish);
            var bearishCount = bars.Count(b => b.IsBearish);
            var dojiCount = bars.Count(b => b.IsDoji);

            Console.WriteLine($"\n📊 Thống kê nến:");
            Console.WriteLine($"   • 🟢 Tăng: {bullishCount} ({bullishCount * 100.0 / bars.Count:N1}%)");
            Console.WriteLine($"   • 🔴 Giảm: {bearishCount} ({bearishCount * 100.0 / bars.Count:N1}%)");
            Console.WriteLine($"   • ⚪ Doji: {dojiCount} ({dojiCount * 100.0 / bars.Count:N1}%)");

            var avgRange = bars.Average(b => b.Range);
            var avgBody = bars.Average(b => b.Body);
            var avgUpperShadow = bars.Average(b => b.UpperShadow);
            var avgLowerShadow = bars.Average(b => b.LowerShadow);

            Console.WriteLine($"\n📏 Trung bình:");
            Console.WriteLine($"   • Range: {avgRange:N2}");
            Console.WriteLine($"   • Body: {avgBody:N2}");
            Console.WriteLine($"   • Upper Shadow: {avgUpperShadow:N2}");
            Console.WriteLine($"   • Lower Shadow: {avgLowerShadow:N2}");

            // Hiển thị 3 bars gần nhất
            Console.WriteLine($"\n📋 3 Bars gần nhất:");
            foreach (var bar in bars.TakeLast(3))
            {
                var icon = bar.IsDoji ? "⚪" : (bar.IsBullish ? "🟢" : "🔴");
                Console.WriteLine($"   {icon} {bar}");
            }

            Console.WriteLine(new string('═', 80));
        }

        /// <summary>
        /// Quản lý file AccountInfo.json
        /// </summary>
        private static void ManageAccountFile()
        {
            Console.WriteLine("\n" + new string('─', 80));
            Console.WriteLine("📂 QUẢN LÝ ACCOUNT FILE");
            Console.WriteLine(new string('─', 80));

            if (AccountLoader.FileExists())
            {
                Console.WriteLine("✅ File AccountInfo.json tồn tại");

                var accountInfo = AccountLoader.LoadFromFile();
                if (accountInfo != null)
                {
                    Console.WriteLine($"\n📧 Email: {accountInfo.EmailDNSE}");
                    Console.WriteLine($"🔒 Password: {"*".PadLeft(accountInfo.PasswordDNSE.Length, '*')}");
                }

                Console.WriteLine("\nTùy chọn:");
                Console.WriteLine("  1. Xem nội dung file");
                Console.WriteLine("  2. Xóa file");
                Console.WriteLine("  0. Quay lại");

                Console.Write("\nChọn: ");
                var choice = Console.ReadLine()?.Trim();

                switch (choice)
                {
                    case "1":
                        try
                        {
                            var content = File.ReadAllText("AccountInfo.json");
                            Console.WriteLine("\n📄 Nội dung file:");
                            Console.WriteLine(content);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"❌ Lỗi: {ex.Message}");
                        }
                        break;

                    case "2":
                        Console.Write("⚠️  Xác nhận xóa file? (y/n): ");
                        if (Console.ReadLine()?.Trim().ToLower() == "y")
                        {
                            try
                            {
                                File.Delete("AccountInfo.json");
                                Console.WriteLine("✅ Đã xóa file");
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"❌ Lỗi: {ex.Message}");
                            }
                        }
                        break;
                }
            }
            else
            {
                Console.WriteLine("❌ File AccountInfo.json không tồn tại");
                Console.Write("\nTạo file mẫu? (y/n): ");

                if (Console.ReadLine()?.Trim().ToLower() == "y")
                {
                    AccountLoader.CreateSampleFile();
                }
            }
        }



    }
}
