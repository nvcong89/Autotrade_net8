using AutoTrade.Backtest.Analyzers;
using AutoTrade.Backtest.Data;
using AutoTrade.Backtest.Engine;
using AutoTrade.Backtest.Exporters;
using AutoTrade.Backtest.Strategies;
using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Utils;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace AutoTrade.Backtest
{
    class Program
    {
        // Clients
        private static DNSEClient? _dnseClient;

        // Configuration
        private static AccountInfo? _accountInfo;

        public string _symbol = "VN30F1M";
        static async Task Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Console.WriteLine("╔════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║           AUTOTRADE BACKTEST ENGINE v1.0                      ║");
            Console.WriteLine("╚════════════════════════════════════════════════════════════════╝");

            // Create Results directory
            Directory.CreateDirectory("Results");
            Directory.CreateDirectory("Results/Logs");
            Directory.CreateDirectory("Results/Reports");

            while (true)
            {
                ShowMenu();

                var choice = Console.ReadLine()?.Trim();

                switch (choice)
                {
                    case "1":
                        await RunBacktestFromFile();
                        break;

                    case "2":
                        await RunBacktestFromAPI();
                        break;

                    case "3":
                        await CompareStrategies();
                        break;

                    case "4":
                        await OptimizeParameters();
                        break;

                    case "0":
                        Console.WriteLine("\n👋 Goodbye!");
                        return;

                    default:
                        Console.WriteLine("\n❌ Invalid choice!");
                        break;
                }

                Console.WriteLine("\nPress any key to continue...");
                Console.ReadKey();
            }
        }

        static void ShowMenu()
        {
            Console.Clear();
            Console.WriteLine("\n" + new string('═', 60));
            Console.WriteLine("📋 BACKTEST MENU");
            Console.WriteLine(new string('═', 60));
            Console.WriteLine("  1. Run Backtest (From File)");
            Console.WriteLine("  2. Run Backtest (From API)");
            Console.WriteLine("  3. Compare Strategies");
            Console.WriteLine("  4. Optimize Parameters");
            Console.WriteLine("  0. Exit");
            Console.WriteLine(new string('─', 60));
            Console.Write("\n👉 Choose option: ");
        }

        static async Task RunBacktestFromFile()
        {
            Console.WriteLine("\n" + new string('═', 60));
            Console.WriteLine("📁 LOAD DATA FROM FILE");
            Console.WriteLine(new string('═', 60));

            Console.Write("\nEnter file path (JSON/CSV): ");
            var filePath = Console.ReadLine()?.Trim();

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                Console.WriteLine("❌ File not found!");
                return;
            }

            // Load data
            List<Bar> bars;
            if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                bars = BarDataLoader.LoadFromJson(filePath);
            }
            else if (filePath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                bars = BarDataLoader.LoadFromCsv(filePath);
            }
            else
            {
                Console.WriteLine("❌ Unsupported file format! Use .json or .csv");
                return;
            }

            if (bars.Count == 0)
            {
                Console.WriteLine("❌ No data loaded!");
                return;
            }

            // Choose strategy
            var strategy = ChooseStrategy();
            if (strategy == null) return;

            // Configure backtest
            var config = ConfigureBacktest();

            // Run backtest
            await RunBacktest(bars, strategy, config);
        }

        static async Task RunBacktestFromAPI()
        {
            Console.WriteLine("\n" + new string('═', 60));
            Console.WriteLine("🌐 LOAD DATA FROM API");
            Console.WriteLine(new string('═', 60));

            //Console.Write("\nEnter symbol (e.g., VN30F2512): ");
            //var symbol = Console.ReadLine()?.Trim().ToUpper();
            var symbol = "VN30F1M";


            Console.Write("Enter timeframe (1m, 5m, 15m, 1h, 1d): ");
            var timeframe = Console.ReadLine()?.Trim();

            Console.Write("Enter days lookback (e.g., 30): ");
            var daysLookback = int.Parse(Console.ReadLine() ?? "30");


            // Load from config
            _accountInfo = ConfigLoader.LoadAccountInfo();

            if (!_accountInfo.IsValidDNSE())
            {
                Console.WriteLine("❌ Missing DNSE credentials in AccountInfo.json");
                return;
            }

            var client = new DNSEClient
            {
                EmailDNSE = _accountInfo.EmailDNSE,
                PasswordDNSE = _accountInfo.PasswordDNSE
            };

            await client.AuthenticateAsync();

            var bars = await BarDataLoader.LoadFromDNSE(symbol, timeframe, daysLookback, client);

            if (bars.Count == 0)
            {
                Console.WriteLine("❌ No data loaded!");
                return;
            }

            // Save data for future use
            Console.Write("\nSave data to file? (y/n): ");
            if (Console.ReadLine()?.ToLower() == "y")
            {
                var filename = $"Results/Data_{symbol}_{timeframe}_{DateTime.Now:yyyyMMdd}.json";
                BarDataLoader.SaveToJson(bars, filename);
            }

            // Choose strategy
            var strategy = ChooseStrategy();
            if (strategy == null) return;

            // Configure backtest
            var config = ConfigureBacktest();

            // Run backtest
            await RunBacktest(bars, strategy, config);
        }

        static IBacktestStrategy? ChooseStrategy()
        {
            Console.WriteLine("\n" + new string('═', 60));
            Console.WriteLine("🎯 CHOOSE STRATEGY");
            Console.WriteLine(new string('═', 60));
            //Console.WriteLine("  1. RSI Strategy");
            //Console.WriteLine("  2. MA Crossover Strategy");
            //Console.WriteLine("  3. ADX + MACD + RSI Strategy");
            //Console.WriteLine("  4. Scalping Strategy");
            //Console.WriteLine("  5. Bollinger Bands Strategy");
            Console.WriteLine("  1. 1m ADX Strategy (KJ + MACD + RSI)"); // ← NEW
            Console.WriteLine("  2. 5m Smartbot Strategy (MACD + RSI + ADX + Trailing Stop"); // ← NEW
            Console.WriteLine("  3. Omega 3m"); // ← NEW
            Console.WriteLine("  4. RSITrendBot"); // ← NEW
            Console.WriteLine("  0. Cancel");
            Console.WriteLine(new string('─', 60));
            Console.Write("\n👉 Choose strategy: ");

            var choice = Console.ReadLine()?.Trim();

            IBacktestStrategy? strategy = choice switch
            {
                //"1" => new RSIStrategy(),
                //"3" => new ADXStrategy(),
                "1" => new ADX1mStrategy(), // ← NEW
                "2" => new SmartbotStrategy(), // ← NEW
                "3" => new Omega3mStrategy(), // ← NEW
                "4" => new RSITrendStrategy(), // ← NEW
                _ => null
            };

            //if (strategy != null)
            //{
            //    // Allow parameter customization
            //    Console.Write("\nCustomize parameters? (y/n, Enter = n): ");
            //    if (Console.ReadLine()?.ToLower() == "y")
            //    {
            //        CustomizeStrategy(strategy);
            //    }

            //    Console.WriteLine($"\n✅ Selected: {strategy.GetDescription()}");
            //}

            return strategy;
        }

        static void CustomizeStrategy(IBacktestStrategy strategy)
        {
            Console.WriteLine("\n⚙️  CUSTOMIZE PARAMETERS");
            Console.WriteLine(new string('─', 60));

            switch (strategy)
            {
                // ... existing cases ...

                case ADX1mStrategy adx1m:
                    Console.WriteLine("MACD Parameters:");
                    Console.Write($"  MACD Fast (current: {adx1m.MACDFast}, Enter to keep): ");
                    var macdFast = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(macdFast))
                        adx1m.MACDFast = int.Parse(macdFast);

                    Console.Write($"  MACD Slow (current: {adx1m.MACDSlow}, Enter to keep): ");
                    var macdSlow = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(macdSlow))
                        adx1m.MACDSlow = int.Parse(macdSlow);

                    Console.WriteLine("\nKJ Parameters for MACD:");
                    Console.Write($"  M (current: {adx1m.M}, Enter to keep): ");
                    var m = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(m))
                        adx1m.M = int.Parse(m);

                    Console.Write($"  N (current: {adx1m.N}, Enter to keep): ");
                    var n = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(n))
                        adx1m.N = int.Parse(n);

                    Console.WriteLine("\nRSI Parameters:");
                    Console.Write($"  RSI Period (current: {adx1m.RSIPeriod}, Enter to keep): ");
                    var rsiPeriod = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(rsiPeriod))
                        adx1m.RSIPeriod = int.Parse(rsiPeriod);

                    Console.WriteLine("\nKJ Parameters for RSI:");
                    Console.Write($"  M1 (current: {adx1m.M1}, Enter to keep): ");
                    var m1 = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(m1))
                        adx1m.M1 = int.Parse(m1);

                    Console.Write($"  N1 (current: {adx1m.N1}, Enter to keep): ");
                    var n1 = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(n1))
                        adx1m.N1 = int.Parse(n1);

                    Console.WriteLine("\nADX Parameters:");
                    Console.Write($"  ADX Period (current: {adx1m.ADXPeriod}, Enter to keep): ");
                    var adxPeriod = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(adxPeriod))
                        adx1m.ADXPeriod = int.Parse(adxPeriod);

                    Console.Write($"  ADX Buy Threshold (current: {adx1m.ADXBuyThreshold}, Enter to keep): ");
                    var adxBuy = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(adxBuy))
                        adx1m.ADXBuyThreshold = decimal.Parse(adxBuy);

                    Console.Write($"  ADX Sell Threshold (current: {adx1m.ADXSellThreshold}, Enter to keep): ");
                    var adxSell = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(adxSell))
                        adx1m.ADXSellThreshold = decimal.Parse(adxSell);

                    Console.WriteLine("\nStop Loss:");
                    Console.Write($"  Stop Loss Points (current: {adx1m.StopLossPoints}, Enter to keep): ");
                    var sl = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(sl))
                        adx1m.StopLossPoints = decimal.Parse(sl);

                    break;
            }

            Console.WriteLine("\n✅ Parameters updated!");
        }


        static BacktestConfig ConfigureBacktest()
        {
            Console.WriteLine("\n" + new string('═', 60));
            Console.WriteLine("⚙️  BACKTEST CONFIGURATION");
            Console.WriteLine(new string('═', 60));

            Console.Write("\nInitial Capital (VND, Enter = 100M): ");
            var capitalInput = Console.ReadLine()?.Trim();
            var initialCapital = string.IsNullOrEmpty(capitalInput) ? 100_000_000 : decimal.Parse(capitalInput);

            Console.Write("Position Size (contracts, Enter = 1): ");
            var sizeInput = Console.ReadLine()?.Trim();
            var positionSize = string.IsNullOrEmpty(sizeInput) ? 1 : int.Parse(sizeInput);

            Console.Write("Use Stop Loss? (y/n, Enter = y): ");
            var useStopLoss = Console.ReadLine()?.ToLower() != "n";

            decimal stopLossPoints = 6;
            if (useStopLoss)
            {
                Console.Write("Stop Loss Points (Enter = 6): ");
                var slInput = Console.ReadLine()?.Trim();
                stopLossPoints = string.IsNullOrEmpty(slInput) ? 6 : decimal.Parse(slInput);
            }

            Console.Write("Use Take Profit? (y/n, Enter = n): ");
            var useTakeProfit = Console.ReadLine()?.ToLower() == "y";

            decimal takeProfitPoints = 12;
            if (useTakeProfit)
            {
                Console.Write("Take Profit Points (Enter = 12): ");
                var tpInput = Console.ReadLine()?.Trim();
                takeProfitPoints = string.IsNullOrEmpty(tpInput) ? 12 : decimal.Parse(tpInput);
            }

            Console.Write("Commission [point] (Enter = 0.23): ");
            var commInput = Console.ReadLine()?.Trim();
            var commissionRate = string.IsNullOrEmpty(commInput) ? 0.23m : decimal.Parse(commInput);

            //return new BacktestConfig
            //{
            //    InitialCapital = initialCapital,
            //    PositionSize = positionSize,
            //    UseStopLoss = useStopLoss,
            //    StopLossPoints = stopLossPoints,
            //    UseTakeProfit = useTakeProfit,
            //    TakeProfitPoints = takeProfitPoints,
            //    CommissionRate = commissionRate
            //};
            // ✅ THÊM: Tùy chọn parallel
            Console.Write("\nUse Parallel Processing? (y/n, Enter = y): ");
            var useParallel = Console.ReadLine()?.ToLower() != "n";

            int chunkSize = 1000;
            int maxCores = Environment.ProcessorCount - 1;

            if (useParallel)
            {
                Console.Write($"Chunk size (bars per chunk, Enter = 1000): ");
                var chunkInput = Console.ReadLine()?.Trim();
                chunkSize = string.IsNullOrEmpty(chunkInput) ? 1000 : int.Parse(chunkInput);

                Console.Write($"Max CPU cores (Enter = {maxCores}): ");
                var coresInput = Console.ReadLine()?.Trim();
                maxCores = string.IsNullOrEmpty(coresInput) ? maxCores : int.Parse(coresInput);
            }

            return new BacktestConfig
            {
                InitialCapital = initialCapital,
                PositionSize = positionSize,
                UseStopLoss = useStopLoss,
                StopLossPoints = stopLossPoints,
                UseTakeProfit = useTakeProfit,
                TakeProfitPoints = takeProfitPoints,
                CommissionRate = commissionRate,
                UseParallel = useParallel,
                ChunkSize = chunkSize,
                MaxCores = maxCores
            };
        }

        static async Task RunBacktest(List<Bar> bars, IBacktestStrategy strategy, BacktestConfig config)
        {
            BacktestResult result;
            if (config.UseParallel && bars.Count > 1000)
            {
                // ✅ SỬ DỤNG PARALLEL ENGINE
                var parallelEngine = new ParallelBacktestEngine(bars, strategy.Name, "VN30F1M")
                {
                    InitialCapital = config.InitialCapital,
                    PositionSize = config.PositionSize,
                    UseStopLoss = config.UseStopLoss,
                    StopLossPoints = config.StopLossPoints,
                    UseTakeProfit = config.UseTakeProfit,
                    TakeProfitPoints = config.TakeProfitPoints,
                    CommissionRate = config.CommissionRate,
                    ChunkSize = config.ChunkSize,
                    MaxDegreeOfParallelism = config.MaxCores
                };

                result = parallelEngine.Run((barList, index) => strategy.GetSignal(barList, index));
            }
            else
            {
                // ✅ SỬ DỤNG ENGINE THƯỜNG
                var engine = new BacktestEngine(bars, strategy.Name, "VN30F1M")
                {
                    InitialCapital = config.InitialCapital,
                    PositionSize = config.PositionSize,
                    UseStopLoss = config.UseStopLoss,
                    StopLossPoints = config.StopLossPoints,
                    UseTakeProfit = config.UseTakeProfit,
                    TakeProfitPoints = config.TakeProfitPoints,
                    CommissionRate = config.CommissionRate,
                    LogAllSignals = true
                };

                // Run backtest
                result = engine.Run((barList, index) => strategy.GetSignal(barList, index));
            }


            //// Create engine
            //var engine = new BacktestEngine(bars, strategy.Name, "VN30F1M")
            //{
            //    InitialCapital = config.InitialCapital,
            //    PositionSize = config.PositionSize,
            //    UseStopLoss = config.UseStopLoss,
            //    StopLossPoints = config.StopLossPoints,
            //    UseTakeProfit = config.UseTakeProfit,
            //    TakeProfitPoints = config.TakeProfitPoints,
            //    CommissionRate = config.CommissionRate,
            //    LogAllSignals = true
            //};

            
            //var result = engine.Run((barList, index) => strategy.GetSignal(barList, index));

            // Print results
            PerformanceAnalyzer.PrintReport(result);
            PerformanceAnalyzer.PrintTrades(result, 20);
            PerformanceAnalyzer.PrintEquityCurve(result, 50);

            // Export results
            Console.Write("\n💾 Export results? (y/n): ");
            if (Console.ReadLine()?.ToLower() == "y")
            {
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var basePath = $"Results/{strategy.Name.Replace(" ", "_")}_{timestamp}";

                // JSON
                JsonExporter.Export(result, $"{basePath}_full.json");
                JsonExporter.ExportTrades(result, $"{basePath}_trades.json");
                JsonExporter.ExportSignals(result, $"{basePath}_signals.json");
                JsonExporter.ExportEquityCurve(result, $"{basePath}_equity.json");

                // CSV
                CsvExporter.ExportTrades(result, $"{basePath}_trades.csv");
                CsvExporter.ExportSignals(result, $"{basePath}_signals.csv");
                CsvExporter.ExportEquityCurve(result, $"{basePath}_equity.csv");
                CsvExporter.ExportSummary(result, $"{basePath}_summary.csv");

                // HTML
                HtmlExporter.ExportReport(result, $"{basePath}_report.html");
                InteractiveChartExporter.ExportInteractiveChart(result, $"{basePath}_interactive_chart.html");

                // ============================================
                // CHARTS
                // ============================================
                Console.Write("\n📊 Export charts? (y/n): ");
                if (Console.ReadLine()?.ToLower() == "y")
                {
                    Console.WriteLine("\n⏳ Generating charts...");

                    // Standard charts
                    ChartExporter.ExportEquityCurve(result, $"{basePath}_equity_chart.png");
                    ChartExporter.ExportDrawdownChart(result, $"{basePath}_drawdown_chart.png");
                    ChartExporter.ExportTradeDistribution(result, $"{basePath}_distribution_chart.png");
                    ChartExporter.ExportMonthlyReturns(result, $"{basePath}_monthly_chart.png");
                    ChartExporter.ExportWinLossChart(result, $"{basePath}_winloss_chart.png");
                    ChartExporter.ExportCombinedChart(result, $"{basePath}_combined_chart.png");

                    // ============================================
                    // CANDLESTICK CHARTS - NEW
                    // ============================================
                    Console.Write("\n🕯️  Export candlestick charts? (y/n): ");
                    if (Console.ReadLine()?.ToLower() == "y")
                    {
                        Console.WriteLine("\n⏳ Generating candlestick charts...");

                        // Single chart with last 500 bars
                        ChartExporter.ExportCandlestickWithSignals(result, bars, $"{basePath}_candlestick_signals.png", 2400, 1200, 500);

                        // Chart with indicators
                        ChartExporter.ExportCandlestickWithIndicators(result, bars, $"{basePath}_candlestick_indicators.png", 2400, 1400, 500);

                        // Multiple charts for full period
                        Console.Write("   Export full period charts? (y/n): ");
                        if (Console.ReadLine()?.ToLower() == "y")
                        {
                            Console.Write("   Bars per chart (default 500): ");
                            var barsInput = Console.ReadLine()?.Trim();
                            var barsPerChart = string.IsNullOrEmpty(barsInput) ? 500 : int.Parse(barsInput);

                            ChartExporter.ExportCandlestickChartsByPeriod(result, bars, basePath, barsPerChart);
                        }
                    }

                    Console.WriteLine("\n✅ All charts exported!");

                    // Open charts folder
                    Console.Write("\n👀 Open charts folder? (y/n): ");
                    if (Console.ReadLine()?.ToLower() == "y")
                    {
                        var chartsFolder = Path.GetDirectoryName($"{basePath}_equity_chart.png");

                        if (OperatingSystem.IsWindows())
                        {
                            System.Diagnostics.Process.Start("explorer.exe", chartsFolder);
                        }
                        else if (OperatingSystem.IsMacOS())
                        {
                            System.Diagnostics.Process.Start("open", chartsFolder);
                        }
                        else if (OperatingSystem.IsLinux())
                        {
                            System.Diagnostics.Process.Start("xdg-open", chartsFolder);
                        }
                    }
                }

                Console.WriteLine($"\n✅ All results exported to Results/ folder");
            }

            await Task.CompletedTask;
        }

        static async Task CompareStrategies()
        {
            Console.WriteLine("\n🔄 Compare Strategies feature - Coming soon!");
            await Task.CompletedTask;
        }

        static async Task OptimizeParameters()
        {
            Console.WriteLine("\n🔧 Optimize Parameters feature - Coming soon!");
            await Task.CompletedTask;
        }
        private static async Task<bool> LoadConfigurationAsync()
        {
            Logger.Info("📂 Load AccountInfo.json...");
            _accountInfo = ConfigLoader.LoadAccountInfo();

            if (_accountInfo == null || !_accountInfo.IsValid())
            {
                Logger.Error("❌ Cấu hình không hợp lệ!");
                Console.ReadKey();
                return false;
            }

            Logger.Success("✅ Cấu hình hợp lệ!\n");
            return await Task.FromResult(true);
        }


    }

    class BacktestConfig
    {
        public decimal InitialCapital { get; set; }
        public int PositionSize { get; set; }
        public bool UseStopLoss { get; set; }
        public decimal StopLossPoints { get; set; }
        public bool UseTakeProfit { get; set; }
        public decimal TakeProfitPoints { get; set; }
        public decimal CommissionRate { get; set; }

        // ✅ THÊM: Parallel settings
        public bool UseParallel { get; set; } = true;
        public int ChunkSize { get; set; } = 1000;
        public int MaxCores { get; set; } = Environment.ProcessorCount - 1;
    }
}
