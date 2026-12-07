using AutoTrade.Bots;
using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Services;
using AutoTrade.Utils;
using ScottPlot;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;


namespace AutoTrade
{
    class Program
    {

        // ═══════════════════════════════════════════════════════
        // TOKEN REFRESH MANAGEMENT
        // ═══════════════════════════════════════════════════════
        private static Timer? _tokenRefreshTimer;
        private static readonly TimeSpan TOKEN_LIFETIME = TimeSpan.FromHours(7);
        private static readonly TimeSpan TOKEN_CHECK_INTERVAL = TimeSpan.FromMinutes(15); // Check mỗi 30 phút
        private static DateTime _lastTokenRefreshTime = DateTime.MinValue;
        private static bool _isRefreshingToken = false;


        private static bool _mqttConnected = false;
        private static int _mqttReconnectAttempts = 0;

        private static bool _demoMode = false;

        private static bool _shouldRestartBotSelection = false;
        private static bool _isRunning = true;  // ← THÊM FLAG ĐỂ CONTROL MAIN LOOP

        // Clients
        private static DNSEClient? _dnseClient;
        private static EntradeClient? _entradeClient;

        // Services
        private static MqttService? _mqttService;
        private static SoundManager? _soundManager;
        private static MailReader? _mailReader;
        private static bool enableDebug = false;

        // Bots
        private static TradingBot? _activeBot;
        private static string _activeBotType = "";

        // Configuration
        private static AccountInfo? _accountInfo;
        private static string _symbol = "";
        private static string _resolution = "1";    // các khung thời gian chạy bot chính, 1,3,5,15,30,1H, 1D
        private static int investorAccountID_Entrade_live = 0;
        private static int investorAccountID_Entrade_demo = 0;

        // Cancellation
        private static CancellationTokenSource _mainCts = new();
        private static CancellationTokenSource _botCts = new();

        private static bool _hotKeyEnabled = false;
        private static bool _showingLivePnL = false;  // Biến để show live PnL
        private static CancellationTokenSource? _pnlCts;  // ← THÊM CTS CHO P&L LOOP
        // ═══════════════════════════════════════════════════════
        // REAL-TIME DATA STORAGE (NEW)
        // ═══════════════════════════════════════════════════════
        private static TopPriceData? _latestTopPrice;
        private static OHLCData _latestOHLC;
        private static StockInfoData? _latestStockInfo;
        private static TickData? _latestTick;

        // ═══════════════════════════════════════════════════════
        // TELEGRAM BOT (Optional - via environment variables)
        // ═══════════════════════════════════════════════════════
        public static string tele_token = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN") ?? "";
        public static string tele_ID = Environment.GetEnvironmentVariable("TELEGRAM_CHAT_ID") ?? "";
        public static TelegramBot? teleBot;

        static async Task Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;
            Console.CancelKeyPress += OnCancelKeyPress;

            try
            {
                
                var _Symbols = await FutureKRXHelper.GetSymbolsAsync("derivative");
                _symbol = _Symbols[0];
                //_symbol = FutureKRXHelper.GetFutureKRX("VN30");
                //_symbol = "VN30F2512";

                if (!string.IsNullOrWhiteSpace(tele_token) && !string.IsNullOrWhiteSpace(tele_ID))
                {
                    teleBot = new TelegramBot(tele_token, tele_ID);
                }

                //Chạy chương trình
                await RunApplicationAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Lỗi nghiêm trọng: {ex.Message}");
            }
            finally
            {
                //Thoát chương trình
                await CleanupAsync();
            }
        }

        private static async Task RunApplicationAsync()
        {

            PrintBanner();

            if (!await LoadConfigurationAsync()) return;

            await InitializeServicesAsync();

            if(_demoMode)
            {
                await InitializeClientsAsync_DemoMode();
            }
            else
            {
                await InitializeClientsAsync();
            }
                
            DisplayAccountInfo();

            if (_dnseClient != null && _accountInfo != null)
            {
                await _dnseClient.GetAccountInfoAsync();
            }

            await InitializeMqttAsync();

            // ═══════════════════════════════════════════════════════
            // ✅ 5. BOT SELECTION LOOP (FIXED)
            // ═══════════════════════════════════════════════════════
            while (_isRunning && !_mainCts.Token.IsCancellationRequested)
            {
                try
                {
                    _shouldRestartBotSelection = false;

                    // ✅ CREATE NEW CTS FOR BOT SESSION
                    _botCts?.Dispose();
                    _botCts = new CancellationTokenSource();

                    // Select and start bot
                    await SelectAndStartBotAsync();
                    ShowStatus();

                    

                    // Run main loop
                    await MainLoopAsync();

                    // ✅ CHECK IF SHOULD RESTART
                    if (!_shouldRestartBotSelection)
                    {
                        // User pressed [Q] to quit
                        break;
                    }

                    // ✅ CLEANUP BEFORE RESTART
                    Logger.Info("🔄 Preparing to restart bot selection...\n");
                    await Task.Delay(500);
                }
                catch (OperationCanceledException)
                {
                    // ✅ HANDLE CANCELLATION GRACEFULLY
                    if (_shouldRestartBotSelection)
                    {
                        Logger.Debug("Bot session cancelled for restart");
                        continue; // Continue to next iteration
                    }
                    else
                    {
                        Logger.Debug("Program cancelled by user");
                        break; // Exit loop
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"❌ Error in bot loop: {ex.Message}");
                    Logger.Debug($"Stack trace: {ex.StackTrace}");

                    // Ask user if want to continue
                    Console.WriteLine("\n⚠️  An error occurred. Do you want to restart bot selection? (y/n): ");
                    var response = Console.ReadLine()?.ToLower();

                    if (response != "y" && response != "yes")
                    {
                        break;
                    }
                }
            }

            Logger.Info("👋 Exiting program...");


            //await SelectAndStartBotAsync();

            //ShowStatus();

            //await MainLoopAsync();
        }

        private static void PrintBanner()
        {
            Console.Clear();

            // Main banner
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║                                                                            ║");
            Console.WriteLine("║                  🤖 AutoTrade Bot - .NET 8.0 🚀                           ║");
            Console.WriteLine("║                                                                            ║");
            Console.WriteLine("║              Automated Trading System for Vietnam Market                   ║");
            Console.WriteLine("║                                                                            ║");
            if (_demoMode)
            {
                Console.WriteLine("║                         VERSION : DEMO                                     ║");
            }
            
            Console.WriteLine("║                                                                            ║");
            Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
            Console.ResetColor();
            Console.WriteLine();

            // Author info
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("┌────────────────────────────────────────────────────────────────────────────┐");
            Console.WriteLine("│                        👨‍💻 AUTHOR INFORMATION                                │");
            Console.WriteLine("├────────────────────────────────────────────────────────────────────────────┤");
            Console.ResetColor();

            Console.ForegroundColor = ConsoleColor.White;
            Console.WriteLine("│                                                                            │");
            Console.WriteLine("│  📝 Author:       Nguyễn Văn Công                                          │");
            Console.WriteLine("│  💼 GitHub:       https://github.com/nvcong89                              │");
            Console.WriteLine("│                                                                            │");
            Console.ResetColor();

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("└────────────────────────────────────────────────────────────────────────────┘");
            Console.ResetColor();
            Console.WriteLine();

            // Features
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("⚡ KEY FEATURES:");
            Console.WriteLine("   ✅ Real-time Trading: DNSE & Entrade platforms");
            //Console.WriteLine("   ✅ Smart Bots: RSI, MA Crossover, Scalping, 1m ADX");
            Console.WriteLine("   ✅ Live Data: MQTT real-time tick stream");
            Console.WriteLine("   ✅ Auto OTP: Automatic email verification");
            Console.WriteLine("   ✅ Management: Positions, Orders, P&L tracking");
            Console.WriteLine("   ✅ Alerts: Sound notifications for trades");
            Console.ResetColor();
            Console.WriteLine();

            // Disclaimer
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("⚠️  RISK DISCLAIMER:");
            Console.WriteLine("   • Trading involves substantial risk of loss");
            Console.WriteLine("   • Past performance does not guarantee future results");
            Console.WriteLine("   • Use this software at your own risk");
            Console.WriteLine("   • Always test strategies before live trading");
            Console.ResetColor();
            Console.WriteLine();

            Console.WriteLine(new string('═', 80));
            Console.WriteLine();
        }

        private static void ShowContactInfo()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("📞 THÔNG TIN LIÊN HỆ & HỖ TRỢ");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("\n👨‍💻 Developer:");
            Console.ResetColor();
            Console.WriteLine("   • Họ tên:      Nguyễn Văn Công");
            Console.WriteLine("   • GitHub:      https://github.com/nvcong89");

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("\n💼 Dịch vụ:");
            Console.ResetColor();
            Console.WriteLine("   • Tư vấn chiến lược trading");
            Console.WriteLine("   • Phát triển trading bot theo yêu cầu");
            Console.WriteLine("   • Tích hợp API sàn giao dịch");

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("\n🎯 Chuyên môn:");
            Console.ResetColor();
            Console.WriteLine("   • Algorithmic Trading");
            Console.WriteLine("   • .NET/C# Development");
            Console.WriteLine("   • API Integration");

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("\n💬 Liên hệ ngay để được tư vấn miễn phí!");
            Console.ResetColor();

            Console.WriteLine(new string('═', 80));
        }


        private static async Task<bool> LoadConfigurationAsync()
        {
            Logger.Info("📂 Load AccountInfo.json...");
            _accountInfo = ConfigLoader.LoadAccountInfo();

            bool _isValid = false;

            if (_demoMode)
            {
                _isValid = _accountInfo.IsValidDNSE() && _accountInfo.IsValidEntrade();
            }
            else
            {
                //_isValid = _accountInfo.IsValid();
                _isValid = _accountInfo.IsValidDNSE() && _accountInfo.IsValidEntrade();
            }

            if (_accountInfo == null || !_isValid)
            {
                Logger.Error("❌ Cấu hình không hợp lệ!");
                Console.ReadKey();
                return false;
            }

            //Logger.Info("📂 Load BotConfig.json...");
            //_botConfig = ConfigLoader.LoadBotConfig();
            //if (_botConfig == null)
            //{
            //    Logger.Error("❌ Cấu hình bot không hợp lệ!");
            //    Console.ReadKey();
            //    return false;
            //}

            Logger.Success("✅ Cấu hình hợp lệ!\n");
            return await Task.FromResult(true);


            

        }

        private static async Task InitializeServicesAsync()
        {
            Logger.Info("🔧 Initialize Services...");

            _soundManager = new SoundManager(enableSound: true);
            _soundManager.RegisterSoundsBatch(new Dictionary<string, string>
            {
                { "open_deal", "opendeal.mp3" },
                { "close_deal", "closedeal.mp3" },
                { "alert", "alert.wav" },
                { "notification", "notification.wav" },
            });

            _mailReader = new MailReader(
                _accountInfo!.UsernameYandex,
                _accountInfo.AppPasswordYandex
            );


            Logger.Success("✅ Services ready!\n");
            await Task.CompletedTask;
        }

        private static async Task InitializeClientsAsync()
        {
            Logger.Info("🔐 Login to accounts...");

            _dnseClient = new DNSEClient
            {
                EmailDNSE = _accountInfo!.EmailDNSE,
                PasswordDNSE = _accountInfo.PasswordDNSE,
                InvestorId = _accountInfo.InvestorIdDNSE,
                InvestorAccountId = _accountInfo.InvestorAccountIdDNSE,
                LoanPackageId = _accountInfo.LoanPackageIdDNSE
            };
            if (_mailReader != null) { _dnseClient.SetMailReader(_mailReader!); }
            
            await _dnseClient.ValidateTokenAsync();

            if (string.IsNullOrEmpty(_dnseClient.InvestorId))
            {
                await _dnseClient.GetAccountInfoAsync();
            }

            if (string.IsNullOrEmpty(_dnseClient.InvestorAccountId))
            {
                await _dnseClient.GetSubAccountsAsync();
            }


            _entradeClient = new EntradeClient
            {
                UsernameEntrade = _accountInfo.UsernameEntrade,
                PasswordEntrade = _accountInfo.PasswordEntrade,
                InvestorId = _accountInfo.InvestorIdEntrade,
                InvestorAccountId = string.IsNullOrEmpty(_accountInfo.InvestorAccountIdEntrade)
                    ? null
                    : int.Parse(_accountInfo.InvestorAccountIdEntrade)
            };

            await _entradeClient.ValidateTokenAsync();

            if (string.IsNullOrEmpty(_entradeClient.InvestorId))
            {
                await _entradeClient.GetAccountInfoAsync();
            }

            if (string.IsNullOrEmpty(_entradeClient.InvestorAccountId.ToString()))
            {
                await _entradeClient.GetAccountBalanceAsync();
            }

            Logger.Success("✅ Login successful!\n");

            // ✅ THÊM: Initialize token refresh timer
            InitializeTokenRefreshTimer();
        }

        private static async Task InitializeClientsAsync_DemoMode()
        {
            Logger.Info("🔐 Login to accounts...");

            _dnseClient = new DNSEClient
            {
                EmailDNSE = _accountInfo!.EmailDNSE,
                PasswordDNSE = _accountInfo.PasswordDNSE,
                InvestorId = _accountInfo.InvestorIdDNSE,
                InvestorAccountId = _accountInfo.InvestorAccountIdDNSE,
                LoanPackageId = _accountInfo.LoanPackageIdDNSE
            };
            //_dnseClient.SetMailReader(_mailReader!);
            //await _dnseClient.ValidateTokenAsync();
            await _dnseClient.AuthenticateAsync();

            if (string.IsNullOrEmpty(_dnseClient.InvestorId))
            {
                await _dnseClient.GetAccountInfoAsync();
            }

            if (string.IsNullOrEmpty(_dnseClient.InvestorAccountId))
            {
                await _dnseClient.GetSubAccountsAsync();
            }


            _entradeClient = new EntradeClient
            {
                UsernameEntrade = _accountInfo.UsernameEntrade,
                PasswordEntrade = _accountInfo.PasswordEntrade,
                InvestorId = _accountInfo.InvestorIdEntrade,
                InvestorAccountId = string.IsNullOrEmpty(_accountInfo.InvestorAccountIdEntrade)
                    ? null
                    : int.Parse(_accountInfo.InvestorAccountIdEntrade)
            };

            await _entradeClient.ValidateTokenAsync();

            if (string.IsNullOrEmpty(_entradeClient.InvestorId))
            {
                await _entradeClient.GetAccountInfoAsync();
            }

            if (string.IsNullOrEmpty(_entradeClient.InvestorAccountId.ToString()))
            {
                await _entradeClient.GetAccountBalanceAsync();
            }
            Logger.Success("✅ Login successful!\n");
        }
        private static async Task DisplayAccountInfo()
        {
            Console.WriteLine("📊 ACCOUNT INFO");
            Console.WriteLine($"🏦 SYMBOL:   {_symbol}");
            Console.WriteLine($"🏦 DNSE: InvestorID  {_dnseClient!.InvestorId}");
            Console.WriteLine($"🏦 DNSE: InvestorAccountID  {_dnseClient!.InvestorAccountId}");
            Console.WriteLine($"🏦 DNSE: LoanPackageID {_dnseClient!.LoanPackageId}");
            Console.WriteLine($"🏦 DNSE: JWT-Token {_dnseClient!.Token}\n");
            //Console.WriteLine($"🏦 DNSE: Trading-Token {_dnseClient!.TradingToken}\n");
            var result = await _dnseClient.GetSubAccountsAsync();
            Console.WriteLine(result.ToString()+"\n");


            Console.WriteLine($"🏦 Entrade: InvestorId {_entradeClient!.InvestorId}");
            Console.WriteLine($"🏦 Entrade: InvestorAccountId {_entradeClient!.InvestorAccountId}");
            Console.WriteLine($"🏦 Entrade: Token {_entradeClient!.Token}\n");

            //var result = await _entradeClient.GetAccountInfoAsync();
            //Console.WriteLine(result.ToString());
            result = await _entradeClient.GetAccountBalanceAsync();
            Console.WriteLine(result.ToString()+"\n");
            await ShowInvestorAccountID_Entrade();
        }

        private static async Task InitializeMqttAsync()
        {
            Logger.Info("📡 Initialize MQTT...");

            // Enable debug mode (optional)
            Logger.EnableDebug(enableDebug);  // ← NEW

            _mqttService = new MqttService(
                _dnseClient!.InvestorId!,
                _dnseClient.Token!,
                _symbol
                
            );

            _mqttService.OnTickReceived += OnTickReceived;
            _mqttService.OnTopPriceReceived += OnTopPriceReceived;      // ← NEW
            _mqttService.OnStockInfoReceived += OnStockInfoReceived;    // ← NEW
            //_mqttService.OnConnected += () => Logger.Success("✅ MQTT Connected!");
            //_mqttService.OnDisconnected += () => Logger.Warning("⚠️ MQTT Disconnected!");

            _mqttService.OnConnected += () =>
            {
                _mqttConnected = true;
                _mqttReconnectAttempts = 0;
                Logger.Success("✅ MQTT Connected!");
                _soundManager?.PlaySuccess();
            };

            _mqttService.OnDisconnected += () =>
            {
                _mqttConnected = false;
                Logger.Warning("⚠️ MQTT Disconnected!");
                _soundManager?.PlayAlert();
            };

            _mqttService.OnReconnecting += (attempt) =>
            {
                _mqttReconnectAttempts = attempt;
                Logger.Warning($"🔄 MQTT Reconnecting... Attempt {attempt}");

                if (attempt % 3 == 0)
                {
                    _soundManager?.PlayAlert();
                }
            };

            _mqttService.OnReconnectFailed += () =>
            {
                Logger.Error("❌ MQTT Reconnection FAILED!");
                Logger.Error("💡 Press [M] to force reconnect");
                _soundManager?.PlayAlert();
                _soundManager?.PlayAlert();
            };




            var connected = await _mqttService.ConnectAsync();
            //await _mqttService.ConnectAsync();

            if (!connected)
            {
                Logger.Warning("⚠️ Initial connection failed, but auto-reconnect is enabled");
            }

            Console.WriteLine();
        }

        private static async Task SelectAndStartBotAsync()
        {
            Console.WriteLine("🤖 SELECT BOT:");
            Console.WriteLine("  1. ScalperBot");
            Console.WriteLine("  2. SmartBot");
            Console.WriteLine("  3. VolatilityBot");
            Console.WriteLine("  4. Omega3m");
            Console.WriteLine("  5. RSITrendBot");
            Console.WriteLine("  6. Scalper3m");
            Console.WriteLine("  7. SniperCool21");
            Console.WriteLine("  8. Mean Reversion Bot (VWAP/BB Strategy)");
            Console.WriteLine("  9. Grid Scalping Bot (Grid Strategy)");
            Console.WriteLine("  10. Momentum Scalping Bot (Momentum Strategy)");
            Console.WriteLine("  11. MINI-BOT");
            Console.WriteLine("  12. QUANTTRADE-BOT");
            Console.WriteLine("  13. Micro Range Bounce Scalper BOT");
            Console.WriteLine("  14. Alpha BOT");
            Console.WriteLine("  15. ATO BOT");
            Console.WriteLine("  16. Scalping Assistant Bot");

            Console.WriteLine("  99. Tick Data Logger Bot (CSV Export)");
            Console.WriteLine("  0. Manual Mode");
            Console.Write("\n👉 Choice: ");
            var choice = Console.ReadLine();

            switch (choice)
            {
                case "1":
                    _activeBot = new ScalperBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((ScalperBot)_activeBot).LoadConfiguration("ScalperBot");
                    
                    //if (((ScalperBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }      //gán lại investorAcocuntID cho demo

                    if (string.IsNullOrEmpty(((ScalperBot)_activeBot).Symbol))
                    {
                        ((ScalperBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((ScalperBot)_activeBot).is_demo = true;
                    }

                    break;

                case "2":
                    
                    _activeBot = new SmartBot(_soundManager!, _dnseClient!, _entradeClient!);

                    // ✅ SIMPLE - Load config
                    ((SmartBot)_activeBot).LoadConfiguration("SmartBot");

                    //if (((SmartBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((SmartBot)_activeBot).Symbol))
                    {
                        ((SmartBot)_activeBot).Symbol = _symbol;
                    }
                    if (_demoMode)
                    {
                        ((SmartBot)_activeBot).is_demo = true;
                    }

                    break;

                case "3":
                    _activeBot = new VolatilityBot(_soundManager!, _dnseClient!, _entradeClient!);
                    

                    // ✅ Load configuration
                    ((VolatilityBot)_activeBot).LoadConfiguration("VolatilityBot");

                    //if (((VolatilityBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((VolatilityBot)_activeBot).Symbol))
                    {
                        ((VolatilityBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode) { ((VolatilityBot)_activeBot).is_demo = true; }
                    break;

                case "4":
                    _activeBot = new Omega3m(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((Omega3m)_activeBot).LoadConfiguration("Omega3m");

                    //if (((Omega3m)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((Omega3m)_activeBot).Symbol))
                    {
                        ((Omega3m)_activeBot).Symbol = _symbol;
                    }
                    if (_demoMode)
                    {
                        ((Omega3m)_activeBot).is_demo = true;
                    }

                    break;

                case "5":
                    _activeBot = new RSITrendBot(_soundManager!, _dnseClient!, _entradeClient!);

                    // ✅ Load configuration
                    ((RSITrendBot)_activeBot).LoadConfiguration("RSITrendBot");

                    //if (((RSITrendBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((RSITrendBot)_activeBot).Symbol))
                    {
                        ((RSITrendBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode){((RSITrendBot)_activeBot).is_demo = true;}

                    break;

                

                case "6":
                    _activeBot = new Scalper3m(_soundManager!, _dnseClient!, _entradeClient!);

                    // ✅ Load configuration
                    ((Scalper3m)_activeBot).LoadConfiguration("Scalper3m");

                    //if (((Scalper3m)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((Scalper3m)_activeBot).Symbol))
                    {
                        ((Scalper3m)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode) { ((Scalper3m)_activeBot).is_demo = true; }

                    break;

                case "7":
                    _activeBot = new SniperCool21(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((SniperCool21)_activeBot).LoadConfiguration("SniperCool21");

                    //if (((SniperCool21)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((SniperCool21)_activeBot).Symbol))
                    {
                        ((SniperCool21)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((SniperCool21)_activeBot).is_demo = true;
                    }
                    break;

                case "8":
                    _activeBot = new MeanReversionBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((MeanReversionBot)_activeBot).LoadConfiguration("MeanReversionBot");

                    //if (((MeanReversionBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((MeanReversionBot)_activeBot).Symbol))
                    {
                        ((MeanReversionBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((MeanReversionBot)_activeBot).is_demo = true;
                    }
                    break;
                case "9":
                    _activeBot = new GridScalpingBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((GridScalpingBot)_activeBot).LoadConfiguration("GridScalpingBot");

                    //if (((GridScalpingBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((GridScalpingBot)_activeBot).Symbol))
                    {
                        ((GridScalpingBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((GridScalpingBot)_activeBot).is_demo = true;
                    }
                    break;
                case "10":
                    _activeBot = new MomentumScalpingBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((MomentumScalpingBot)_activeBot).LoadConfiguration("MomentumScalpingBot");

                    //if (((MomentumScalpingBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }

                    if (string.IsNullOrEmpty(((MomentumScalpingBot)_activeBot).Symbol))
                    {
                        ((MomentumScalpingBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((MomentumScalpingBot)_activeBot).is_demo = true;
                    }
                    break;

                case "11":
                    _activeBot = new MiniBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((MiniBot)_activeBot).LoadConfiguration("MiniBot");

                    //if (((ScalperBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }      //gán lại investorAcocuntID cho demo

                    if (string.IsNullOrEmpty(((MiniBot)_activeBot).Symbol))
                    {
                        ((MiniBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((MiniBot)_activeBot).is_demo = true;
                    }

                    break;

                case "12":
                    _activeBot = new QuantTradeBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((QuantTradeBot)_activeBot).LoadConfiguration("QuantTradeBot");

                    //if (((ScalperBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }      //gán lại investorAcocuntID cho demo

                    if (string.IsNullOrEmpty(((QuantTradeBot)_activeBot).Symbol))
                    {
                        ((QuantTradeBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((QuantTradeBot)_activeBot).is_demo = true;
                    }

                    break;

                case "13":
                    _activeBot = new MicroRangeBounceScalper(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((MicroRangeBounceScalper)_activeBot).LoadConfiguration("MicroRangeBounceScalper");

                    //if (((ScalperBot)_activeBot).is_demo == true) { _entradeClient!.InvestorAccountId = investorAccountID_Entrade_demo; }      //gán lại investorAcocuntID cho demo

                    if (string.IsNullOrEmpty(((MicroRangeBounceScalper)_activeBot).Symbol))
                    {
                        ((MicroRangeBounceScalper)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((MicroRangeBounceScalper)_activeBot).is_demo = true;
                    }

                    break;

                case "14":
                    _activeBot = new AlphaBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((AlphaBot)_activeBot).LoadConfiguration("AlphaBot");

                    if (string.IsNullOrEmpty(((AlphaBot)_activeBot).Symbol))
                    {
                        ((AlphaBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((AlphaBot)_activeBot).is_demo = true;
                    }

                    break;
                case "15":
                    _activeBot = new ATObot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((ATObot)_activeBot).LoadConfiguration("ATObot");

                    if (string.IsNullOrEmpty(((ATObot)_activeBot).Symbol))
                    {
                        ((ATObot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((ATObot)_activeBot).is_demo = true;
                    }

                    break;

                case "16":
                    _activeBot = new ScalpingAssistBot(_soundManager!, _dnseClient!, _entradeClient!);
                    // ✅ SIMPLE - Load config
                    ((ScalpingAssistBot)_activeBot).LoadConfiguration("ScalpingAssistBot");

                    if (string.IsNullOrEmpty(((ScalpingAssistBot)_activeBot).Symbol))
                    {
                        ((ScalpingAssistBot)_activeBot).Symbol = _symbol;
                    }

                    if (_demoMode)
                    {
                        ((ScalpingAssistBot)_activeBot).is_demo = true;
                    }

                    break;

                case "99":
                    _activeBot = new TickDataLoggerBot
                    {
                        Symbol = _symbol,
                        OutputDirectory = "TickData",
                        IncludeOrderBook = true,      // Bật ghi order book
                        WriteHeader = true,
                        LogToConsole = true,
                        ConsoleLogInterval = 100,     // Log mỗi 100 ticks
                        FlushInterval = 10            // Flush mỗi 10 ticks
                    };

                    Logger.Info("📊 Tick Data Logger Bot Configuration:");
                    Logger.Info($"   Symbol: {_symbol}");
                    Logger.Info($"   Output Directory: TickData/");
                    Logger.Info($"   Console Log Interval: 100 ticks");
                    Logger.Info($"   Flush Interval: 10 ticks");
                    Logger.Success("✅ Bot will start logging tick data to CSV file");

                    break;

                default:
                    Logger.Info("Manual Mode");
                    break;
            }

            if (_activeBot != null)
            {
                _activeBot.Start();
                _soundManager?.PlaySuccess();
                _resolution = _activeBot.Timeframe;


                if (teleBot != null)
                {
                    await teleBot.Send(
                        "Đã chọn Bot số : " + choice +
                        "\nPlatform : " + _activeBot._platformStr +
                        "\nDemo : " + _activeBot.is_demo.ToString()
                    );
                }
            }

            Console.WriteLine();
            await Task.CompletedTask;
        }

        private static async Task MainLoopAsync()
        {
            Logger.Success("✅ SYSTEM READY!");

            //Console.WriteLine("[I]nfo [S]tatus [P]ositions [L]PnL [F4]Long [F5]Short [F8]loseAll [H]otKey [D]irection [T]opPrice [M]arket [U]nMute [Q]uit\n");
            Console.WriteLine("[I]nfo [S]tatus [P]ositions [L]PnL [F4]Long [F5]Short [F8]CloseAll");
            Console.WriteLine("[H]otKey [D]irection [T]opPrice [M]arket [U]nMute [R]estart_Bot");
            Console.WriteLine("[K]eyInfo [F9]Reconnect [F10]RefreshToken [Q]uit\n");


            // ✅ USE _botCts.Token INSTEAD OF _cts.Token
            while (!_botCts.Token.IsCancellationRequested && !_shouldRestartBotSelection)
            {
                try
                {
                    if (Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(true);

                        // ESC to exit live P&L
                        if (key.Key == ConsoleKey.Escape && _showingLivePnL)
                        {
                            await StopLivePnLAsync();
                            continue;
                        }

                        await HandleCommandAsync(key.Key);
                    }

                    // ✅ USE _botCts.Token
                    await Task.Delay(100, _botCts.Token);
                }
                catch (OperationCanceledException)
                {
                    // ✅ EXPECTED WHEN RESTARTING - DON'T LOG ERROR
                    break;
                }
            }

            // ✅ LOG EXIT REASON
            if (_shouldRestartBotSelection)
            {
                Logger.Debug("🔄 Exiting main loop for bot restart...");
            }
            else if (_botCts.Token.IsCancellationRequested)
            {
                Logger.Debug("⏹️  Main loop cancelled");
            }
            else
            {
                Logger.Debug("⏹️  Exiting main loop (user quit)...");
            }

        }

        private static async Task HandleCommandAsync(ConsoleKey key)
        {
            switch (key)
            {
                case ConsoleKey.S:
                    ShowStatus();
                    
                    break;

                case ConsoleKey.P:
                    await ShowPositionsAsync();
                    break;
                case ConsoleKey.L:
                    if (_showingLivePnL)
                    {
                        await StopLivePnLAsync();
                    }
                    else
                    {
                        await StartLivePnLAsync();
                    }
                    break;

                case ConsoleKey.T:  // ← NEW: Show Top Price
                    ShowTopPrice();
                    break;

                case ConsoleKey.M:  // ← NEW: Show Market Info
                    ShowMarketInfo();
                    break;

                case ConsoleKey.D:
                    ChangeTradingDirection();
                    break;

                case ConsoleKey.U:
                    ToggleSound();
                    break;

                case ConsoleKey.H:
                    ToggleHotKey();
                    break;

                case ConsoleKey.F8:
                    await CloseAllPositionsAsync();
                    break;
                // ✅ THÊM PHÍM B ĐỂ MUA (LONG)
                case ConsoleKey.F4:
                    await PlaceManualOrderAsync("LONG");
                    break;

                // ✅ THÊM PHÍM E ĐỂ BÁN (SHORT)
                case ConsoleKey.F5:
                    await PlaceManualOrderAsync("SHORT");
                    break;
                case ConsoleKey.R:
                    await RestartBotSelectionAsync();
                    break;

                case ConsoleKey.K:  // [K]ey info
                    ShowTokenInfo();
                    break;

                case ConsoleKey.F10:  // [F10] Force refresh
                    await ManualRefreshTokenAsync();
                    break;

                case ConsoleKey.Q:
                    _isRunning = false;
                    _shouldRestartBotSelection = false;
                    _mainCts.Cancel();
                    _botCts.Cancel();
                    break;

                case ConsoleKey.I:
                    ShowContactInfo();
                    break;

                case ConsoleKey.F9:
                    await ForceReconnectMqttAsync();
                    break;


                    //case ConsoleKey.D:
                    //    await TestGetDerivativeSymbolAsync();
                    //    break;
            }
        }

        // ═══════════════════════════════════════════════════════
        // MQTT EVENT HANDLERS
        // ═══════════════════════════════════════════════════════
        private static void OnTickReceived(TickData tick)
        {
            _activeBot?.ProcessTick(tick);
        }
        private static void OnTopPriceReceived(TopPriceData topPrice)
        {
            _latestTopPrice = topPrice;
            _activeBot?.ProcessTopPrice(topPrice);  // Pass to bot
        }

        private static void OnStockInfoReceived(StockInfoData stockInfo)
        {
            _latestStockInfo = stockInfo;
            _activeBot?.ProcessStockInfo(stockInfo);  // Pass to bot
        }
        private static void OnOHCLReceived(OHLCData OHLCData)
        {
            _latestOHLC = OHLCData;
            _activeBot?.ProcessOHLCdata(OHLCData);  // Pass to bot
        }

        private static void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            _isRunning = false;
            _shouldRestartBotSelection = false;

            // Cancel both tokens
            _mainCts.Cancel();
            _botCts.Cancel();

            Logger.Warning("\n⚠️  Ctrl+C detected - Shutting down gracefully...");
        }

        // ═══════════════════════════════════════════════════════
        // DISPLAY METHODS (NEW)
        // ═══════════════════════════════════════════════════════
        private static void ShowStatus()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📊 SYSTEM STATUS");
            Console.WriteLine(new string('═', 80));
            Console.WriteLine($"Bot:         {_activeBot?.GetType().Name ?? "Manual Mode"}");
            Console.WriteLine($"Symbol:      {_symbol}");

            if (_activeBot != null)
            {
                Console.WriteLine($"Direction:   {_activeBot.GetDirectionDisplayString()}");
            }

            // Enhanced MQTT status
            if (_mqttService != null)
            {
                var mqttStatus = _mqttService.IsConnected
                    ? "✅ Connected"
                    : (_mqttReconnectAttempts > 0
                        ? $"🔄 Reconnecting (Attempt {_mqttReconnectAttempts})"
                        : "❌ Disconnected");

                Console.WriteLine($"MQTT:        {mqttStatus}");
            }

            Console.WriteLine($"Running:     {(_activeBot?.IsRunning == true ? "✅ Yes" : "⏸️  No")}");

            if (_soundManager != null)
            {
                Console.WriteLine($"Sound:       {(_soundManager.IsEnabled() ? "🔊 ON" : "🔇 OFF")}");
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }

        private static async Task ShowPositionsAsync()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📈 POSITIONS");
            Console.WriteLine(new string('═', 80));

            var deal = await _dnseClient!.GetActiveDealAsync();
            Console.WriteLine($"[DNSE]    {(deal != null ? deal.ToString() : "No position")}");

            var deal1 = await _entradeClient!.GetActiveDealAsync(
                _entradeClient.InvestorAccountId.ToString(),
                _activeBot?.is_demo ?? true
            );
            Console.WriteLine($"[Entrade] {(deal1 != null ? deal1.ToString() : "No position")}");

            Console.WriteLine(new string('═', 80) + "\n");
        }

        private static void ShowTopPrice()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📊 ORDER BOOK (TOP PRICE)");
            Console.WriteLine(new string('═', 80));

            if (_latestTopPrice == null)
            {
                Console.WriteLine("⚠️  No data available yet");
                Console.WriteLine(new string('═', 80) + "\n");
                return;
            }

            // Display detailed order book
            Console.WriteLine(_latestTopPrice.ToDetailedString());

            // Advanced analysis
            Console.WriteLine("\n📊 DEPTH ANALYSIS:");
            Console.WriteLine($"   Top 3 Levels:");
            Console.WriteLine($"      Bid: {_latestTopPrice.GetBidVolumeAtDepth(3):N0} | Ask: {_latestTopPrice.GetAskVolumeAtDepth(3):N0} | Imbalance: {_latestTopPrice.GetImbalanceAtDepth(3):F4}");
            Console.WriteLine($"   Top 5 Levels:");
            Console.WriteLine($"      Bid: {_latestTopPrice.GetBidVolumeAtDepth(5):N0} | Ask: {_latestTopPrice.GetAskVolumeAtDepth(5):N0} | Imbalance: {_latestTopPrice.GetImbalanceAtDepth(5):F4}");
            Console.WriteLine($"   All Levels:");
            Console.WriteLine($"      Bid: {_latestTopPrice.TotalBidQuantity:N0} | Ask: {_latestTopPrice.TotalAskQuantity:N0} | Imbalance: {_latestTopPrice.OrderBookImbalance:F4}");

            Console.WriteLine($"\n💰 WEIGHTED PRICES:");
            Console.WriteLine($"   Weighted Bid: {_latestTopPrice.WeightedBidPrice:F2}");
            Console.WriteLine($"   Weighted Ask: {_latestTopPrice.WeightedAskPrice:F2}");
            Console.WriteLine($"   Mid Price:    {_latestTopPrice.MidPrice:F2}");
            Console.WriteLine($"   Spread:       {_latestTopPrice.Spread:F2} ({_latestTopPrice.SpreadPercent:F3}%)");

            Console.WriteLine($"\n🧱 WALLS DETECTION:");
            if (_latestTopPrice.HasBidWall)
                Console.WriteLine($"   ✅ BID WALL at level {_latestTopPrice.MaxBidVolumeLevel}");
            else
                Console.WriteLine($"   ❌ No bid wall");

            if (_latestTopPrice.HasAskWall)
                Console.WriteLine($"   ✅ ASK WALL at level {_latestTopPrice.MaxAskVolumeLevel}");
            else
                Console.WriteLine($"   ❌ No ask wall");

            Console.WriteLine($"\n⭐ QUALITY METRICS:");
            Console.WriteLine($"   Quality Score: {_latestTopPrice.DepthQualityScore:F0}/100 {GetQualityIndicator(_latestTopPrice.DepthQualityScore)}");
            Console.WriteLine($"   Bid/Ask Ratio: {_latestTopPrice.BidAskRatio:F2}");
            Console.WriteLine($"   Depth: {_latestTopPrice.BidDepth} bid levels / {_latestTopPrice.AskDepth} ask levels");

            Console.WriteLine(new string('═', 80) + "\n");
        }

        private static string GetQualityIndicator(decimal score)
        {
            if (score >= 80) return "🟢 EXCELLENT";
            if (score >= 60) return "🟡 GOOD";
            if (score >= 40) return "🟠 FAIR";
            return "🔴 POOR";
        }
        private static void ShowMarketInfo()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📈 MARKET INFO (STOCK INFO)");
            Console.WriteLine(new string('═', 80));

            if (_latestStockInfo == null)
            {
                Console.WriteLine("⚠️  No data available yet");
                Console.WriteLine(new string('═', 80) + "\n");
                return;
            }

            // Display detailed info
            Console.WriteLine(_latestStockInfo.ToDetailedString());

            // Additional analysis
            Console.WriteLine("\n📊 FOREIGN TRADING ANALYSIS:");
            Console.WriteLine($"   Total Activity: {_latestStockInfo.ForeignBuy + _latestStockInfo.ForeignSell:N0}");
            Console.WriteLine($"   Net Flow:       {_latestStockInfo.ForeignNet:N0} ({_latestStockInfo.ForeignNetPercent:+0.00;-0.00}%)");
            Console.WriteLine($"   Direction:      {(_latestStockInfo.IsForeignBuying ? "🟢 BUYING" : _latestStockInfo.IsForeignSelling ? "🔴 SELLING" : "⚪ NEUTRAL")}");

            if (_latestStockInfo.Room.HasValue)
            {
                Console.WriteLine($"\n🏠 ROOM ANALYSIS:");
                Console.WriteLine($"   Current Room:   {_latestStockInfo.Room.Value:N0}");
                if (_latestStockInfo.RoomPercent.HasValue)
                {
                    Console.WriteLine($"   Room %:         {_latestStockInfo.RoomPercent.Value:F1}%");
                }
                Console.WriteLine($"   Status:         {(_latestStockInfo.HasGoodRoom ? "🟢 GOOD" : _latestStockInfo.IsRoomLow ? "🔴 LOW" : "🟡 MEDIUM")}");
            }

            // Price analysis (if available)
            if (_latestStockInfo.LastPrice.HasValue)
            {
                Console.WriteLine($"\n💰 PRICE ANALYSIS:");
                Console.WriteLine($"   Current:        {_latestStockInfo.LastPrice.Value:F2}");
                if (_latestStockInfo.ChangePercent.HasValue)
                {
                    Console.WriteLine($"   Change:         {_latestStockInfo.Change:+0.00;-0.00} ({_latestStockInfo.ChangePercent:+0.00;-0.00}%)");
                }
                if (_latestStockInfo.DistanceToCeiling.HasValue)
                {
                    Console.WriteLine($"   To Ceiling:     {_latestStockInfo.DistanceToCeiling.Value:F2}% {(_latestStockInfo.IsNearCeiling ? "⚠️  NEAR!" : "")}");
                }
                if (_latestStockInfo.DistanceToFloor.HasValue)
                {
                    Console.WriteLine($"   To Floor:       {_latestStockInfo.DistanceToFloor.Value:F2}% {(_latestStockInfo.IsNearFloor ? "⚠️  NEAR!" : "")}");
                }
                if (_latestStockInfo.PricePositionInRange.HasValue)
                {
                    Console.WriteLine($"   Position:       {_latestStockInfo.PricePositionInRange.Value:F1}% in range");
                }
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }

        private static void ShowLiveData()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("📡 LIVE DATA SUMMARY");
            Console.WriteLine(new string('═', 80));

            if (_latestTick != null)
            {
                Console.WriteLine($"\n🎯 Latest Tick:");
                Console.WriteLine($"   Price:  {_latestTick.matchPrice:F2}");
                Console.WriteLine($"   Volume: {_latestTick.matchVolume:N0}");
                Console.WriteLine($"   Time:   {_latestTick.timestamp:HH:mm:ss}");
            }

            if (_latestTopPrice != null)
            {
                Console.WriteLine($"\n📊 Order Book:");
                Console.WriteLine($"   Best Bid: {_latestTopPrice.BestBidPrice:F2} x {_latestTopPrice.BestBidQuantity:N0}");
                Console.WriteLine($"   Best Ask: {_latestTopPrice.BestAskPrice:F2} x {_latestTopPrice.BestAskQuantity:N0}");
                Console.WriteLine($"   Spread:   {_latestTopPrice.Spread:F2} ({_latestTopPrice.SpreadPercent:F3}%)");
                Console.WriteLine($"   Imbalance: {_latestTopPrice.OrderBookImbalance:F4} {GetImbalanceIndicator(_latestTopPrice.OrderBookImbalance)}");
                Console.WriteLine($"   Quality:  {_latestTopPrice.DepthQualityScore:F0}/100");
            }

            if (_latestStockInfo != null)
            {
                Console.WriteLine($"\n🌍 Foreign Trading:");
                Console.WriteLine($"   Buy:  {_latestStockInfo.ForeignBuy:N0}");
                Console.WriteLine($"   Sell: {_latestStockInfo.ForeignSell:N0}");
                Console.WriteLine($"   Net:  {_latestStockInfo.ForeignNet:N0} ({_latestStockInfo.ForeignNetPercent:+0.00;-0.00}%)");
                if (_latestStockInfo.Room.HasValue)
                {
                    Console.WriteLine($"   Room: {_latestStockInfo.Room.Value:N0}");
                }

                if (_latestStockInfo.LastPrice.HasValue)
                {
                    Console.WriteLine($"\n📈 Price:");
                    Console.WriteLine($"   Last:   {_latestStockInfo.LastPrice.Value:F2}");
                    if (_latestStockInfo.ChangePercent.HasValue)
                    {
                        Console.WriteLine($"   Change: {_latestStockInfo.ChangePercent.Value:+0.00;-0.00}%");
                    }
                }

                if (_latestStockInfo.TotalVolume.HasValue)
                {
                    Console.WriteLine($"   Volume: {_latestStockInfo.TotalVolume.Value:N0}");
                }

                if (_latestStockInfo.OpenInterest.HasValue)
                {
                    Console.WriteLine($"   OI:     {_latestStockInfo.OpenInterest.Value:N0} ({_latestStockInfo.OpenInterestChange:+0;-0})");
                }
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }


        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════
        private static string GetImbalanceIndicator(decimal imbalance)
        {
            if (imbalance > 0.3m) return "🟢 STRONG BUY PRESSURE";
            if (imbalance > 0.1m) return "🟢 BUY PRESSURE";
            if (imbalance < -0.3m) return "🔴 STRONG SELL PRESSURE";
            if (imbalance < -0.1m) return "🔴 SELL PRESSURE";
            return "⚪ BALANCED";
        }

        private static string GetOIChangeIndicator(long change)
        {
            if (change > 1000) return "📈 STRONG INCREASE";
            if (change > 0) return "📈 INCREASE";
            if (change < -1000) return "📉 STRONG DECREASE";
            if (change < 0) return "📉 DECREASE";
            return "➡️  FLAT";
        }

        //private static async Task CleanupAsync()
        //{
        //    //Logger.Info("🧹 Cleanup...");
        //    //_activeBot?.Stop();
        //    //if (_mqttService != null) await _mqttService.DisconnectAsync();
        //    //_dnseClient?.Dispose();
        //    //_entradeClient?.Dispose();
        //    //Logger.Success("✅ Done!");

        //    Logger.Info("🧹 Cleanup...");

        //    // Stop active bot
        //    if (_activeBot != null)
        //    {
        //        Logger.Info("⏹️  Stopping bot...");
        //        _activeBot.Stop();
        //        _activeBot = null;
        //    }

        //    // Disconnect MQTT
        //    if (_mqttService != null)
        //    {
        //        Logger.Info("📡 Disconnecting MQTT...");
        //        await _mqttService.DisconnectAsync();
        //    }

        //    // Dispose clients
        //    if (_dnseClient != null)
        //    {
        //        Logger.Info("🔌 Disposing DNSE client...");
        //        _dnseClient.Dispose();
        //    }

        //    if (_entradeClient != null)
        //    {
        //        Logger.Info("🔌 Disposing Entrade client...");
        //        _entradeClient.Dispose();
        //    }

        //    Logger.Success("✅ Cleanup complete!");
        //}

        // ═══════════════════════════════════════════════════════
        // ✅ THÊM HÀM TOGGLE SOUND
        // ═══════════════════════════════════════════════════════

        private static async Task CleanupAsync()
        {

            Logger.Info("🧹 Cleanup...");

            // ✅ STOP TOKEN REFRESH TIMER
            if (_tokenRefreshTimer != null)
            {
                Logger.Info("⏹️  Stopping token refresh timer...");
                try
                {
                    _tokenRefreshTimer.Dispose();
                    _tokenRefreshTimer = null;
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error disposing timer: {ex.Message}");
                }
            }

            // Stop live P&L if active
            if (_showingLivePnL)
            {
                try
                {
                    await StopLivePnLAsync();
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error stopping live P&L: {ex.Message}");
                }
            }

            // Stop active bot
            if (_activeBot != null)
            {
                Logger.Info("⏹️  Stopping bot...");
                try
                {
                    _activeBot.Stop();
                    await Task.Delay(500);
                    _activeBot = null;
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error stopping bot: {ex.Message}");
                }
            }

            // Disconnect MQTT
            if (_mqttService != null)
            {
                Logger.Info("📡 Disconnecting MQTT...");
                try
                {
                    await _mqttService.DisconnectAsync();
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error disconnecting MQTT: {ex.Message}");
                }
            }

            // Dispose clients
            if (_dnseClient != null)
            {
                Logger.Info("🔌 Disposing DNSE client...");
                try
                {
                    _dnseClient.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error disposing DNSE: {ex.Message}");
                }
            }

            if (_entradeClient != null)
            {
                Logger.Info("🔌 Disposing Entrade client...");
                try
                {
                    _entradeClient.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error disposing Entrade: {ex.Message}");
                }
            }

            // Dispose CTS
            try
            {
                _mainCts?.Dispose();
                _botCts?.Dispose();
                _pnlCts?.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warning($"⚠️  Error disposing CTS: {ex.Message}");
            }

            Logger.Success("✅ Cleanup complete!");
        }
        private static void ToggleSound()
        {
            if (_soundManager == null)
            {
                Logger.Warning("⚠️  Sound Manager not initialized!");
                return;
            }

            // Toggle sound state
            _soundManager._enableSound = !_soundManager._enableSound;

            // Display status
            Console.WriteLine("\n" + new string('═', 80));
            if (_soundManager._enableSound)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("🔊 SOUND ENABLED");
                Console.ResetColor();
                _soundManager.PlaySuccess(); // Play test sound
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("🔇 SOUND DISABLED");
                Console.ResetColor();
            }
            Console.WriteLine(new string('═', 80) + "\n");
        }

        // ═══════════════════════════════════════════════════════
        // ✅ THÊM HÀM CLOSE ALL POSITIONS
        // ═══════════════════════════════════════════════════════
        private static async Task CloseAllPositionsAsync()
        {
            if(!_hotKeyEnabled) { return; } //không hoạt động nếu hotkey chưa enable

            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("⚠️  CLOSE ALL POSITIONS");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            // Confirm action
            //Console.ForegroundColor = ConsoleColor.Yellow;
            //Console.Write("\n⚠️  Bạn có chắc chắn muốn đóng TẤT CẢ lệnh? (y/n): ");
            //Console.ResetColor();

            //var confirm = Console.ReadLine()?.ToLower();
            //if (confirm != "y" && confirm != "yes")
            //{
            //    Logger.Info("❌ Đã hủy thao tác");
            //    Console.WriteLine(new string('═', 80) + "\n");
            //    return;
            //}

            Console.WriteLine();
            Logger.Info("🔄 Đang kiểm tra và đóng tất cả lệnh...\n");

            int closedCount = 0;
            int failedCount = 0;

            // ═══════════════════════════════════════════════════════
            // 1. CLOSE DNSE POSITIONS
            // ═══════════════════════════════════════════════════════
            if (_dnseClient != null)
            {
                try
                {
                    Logger.Info("📊 [DNSE] Đang kiểm tra lệnh...");
                    var dnseDeal = await _dnseClient.GetActiveDealAsync();

                    if (dnseDeal != null)
                    {
                        Logger.Warning($"   ⚠️  Phát hiện lệnh: {dnseDeal.Side} | Entry: {dnseDeal.BreakEvenPrice:F2}");

                        // Determine close side
                        string closeSide = dnseDeal.Side == "NB" ? "NS" : "NB";

                        // Get current price for close order
                        decimal closePrice = _latestTick?.matchPrice ?? dnseDeal.BreakEvenPrice;

                        // Adjust price slightly for better fill
                        if (closeSide == "NS")
                            closePrice = _latestStockInfo?.FloorPrice ?? closePrice - 0.1m;
                        else
                            closePrice = _latestStockInfo?.CeilingPrice ?? closePrice + 0.1m;

                        Logger.Info($"   🔄 Đang đóng lệnh {closeSide} @ {closePrice:F2}...");

                        var result = await _dnseClient.OrderAsync(
                            symbol: _symbol,
                            account: _dnseClient.InvestorAccountId!,
                            side: closeSide,
                            price: closePrice,
                            volume: dnseDeal.OpenQuantity,
                            orderType: "LO"
                        );

                        if (result != null)
                        {
                            Logger.Success($"   ✅ [DNSE] Đã đóng lệnh thành công!");
                            closedCount++;
                            _soundManager?.PlaySound("close_deal");
                        }
                        else
                        {
                            Logger.Error($"   ❌ [DNSE] Đóng lệnh thất bại!");
                            failedCount++;
                        }
                    }
                    else
                    {
                        Logger.Info("   ℹ️  [DNSE] Không có lệnh mở");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"   ❌ [DNSE] Lỗi: {ex.Message}");
                    failedCount++;
                }
            }

            Console.WriteLine();

            // ═══════════════════════════════════════════════════════
            // 2. CLOSE ENTRADE POSITIONS
            // ═══════════════════════════════════════════════════════
            if (_entradeClient != null)
            {
                try
                {
                    Logger.Info("📊 [Entrade] Đang kiểm tra lệnh...");
                    var entradeDeal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(),
                        _activeBot?.is_demo ?? true
                    );

                    if (entradeDeal != null)
                    {
                        Logger.Warning($"   ⚠️  Phát hiện lệnh: {entradeDeal.Side} | Entry: {entradeDeal.BreakEvenPrice:F2}");

                        // Determine close side
                        string closeSide = entradeDeal.Side == "NB" ? "NS" : "NB";

                        // Get current price for close order
                        decimal closePrice = _latestTick?.matchPrice ?? entradeDeal.BreakEvenPrice;

                        // Adjust price slightly for better fill
                        if (closeSide == "NS")
                            closePrice = _latestStockInfo?.CeilingPrice ?? closePrice - 0.1m;
                        else
                            closePrice = _latestStockInfo?.CeilingPrice ?? closePrice + 0.1m;

                        Logger.Info($"   🔄 Đang đóng lệnh {closeSide} @ {closePrice:F2}...");

                        var result = await _entradeClient.OrderAsync(
                            symbol: _symbol,
                            side: closeSide,
                            price: closePrice,
                            volume: entradeDeal.OpenQuantity,
                            orderType: "LO",
                            isDemo: _activeBot?.is_demo ?? true
                        );

                        if (result != null)
                        {
                            Logger.Success($"   ✅ [Entrade] Đã đóng lệnh thành công!");
                            closedCount++;
                            _soundManager?.PlaySound("close_deal");
                        }
                        else
                        {
                            Logger.Error($"   ❌ [Entrade] Đóng lệnh thất bại!");
                            failedCount++;
                        }
                    }
                    else
                    {
                        Logger.Info("   ℹ️  [Entrade] Không có lệnh mở");
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"   ❌ [Entrade] Lỗi: {ex.Message}");
                    failedCount++;
                }
            }

            // ═══════════════════════════════════════════════════════
            // 3. SUMMARY
            // ═══════════════════════════════════════════════════════
            Console.WriteLine();
            Console.WriteLine(new string('─', 80));
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("📊 SUMMARY:");
            Console.ResetColor();

            if (closedCount > 0)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"   ✅ Đã đóng: {closedCount} lệnh");
                Console.ResetColor();
            }

            if (failedCount > 0)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"   ❌ Thất bại: {failedCount} lệnh");
                Console.ResetColor();
            }

            if (closedCount == 0 && failedCount == 0)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("   ℹ️  Không có lệnh nào để đóng");
                Console.ResetColor();
            }

            Console.WriteLine(new string('═', 80) + "\n");

            // Play alert if any failures
            if (failedCount > 0)
            {
                _soundManager?.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ THÊM HÀM PLACE MANUAL ORDER
        // ═══════════════════════════════════════════════════════════
        private static async Task PlaceManualOrderAsync(string side)
        {
            if (!_hotKeyEnabled) { return; }

            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = side == "LONG" ? ConsoleColor.Green : ConsoleColor.Red;
            Console.WriteLine($"📊 MANUAL ORDER - {side}");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            // ═══════════════════════════════════════════════════════
            // 2. INPUT VOLUME
            // ═══════════════════════════════════════════════════════

            int volume = 1; //mặc định 1hđ

            // ═══════════════════════════════════════════════════════
            // 3. INPUT PRICE
            // ═══════════════════════════════════════════════════════
            decimal orderPrice = 0.0m;

            // Get current price from tick or top price
            //decimal currentPrice = _latestTick?.matchPrice ?? 0;
            //if (currentPrice == 0 && _latestTopPrice != null)
            //{
            //    currentPrice = side == "LONG" ? (_latestStockInfo?.CeilingPrice ?? _latestTopPrice.BestAskPrice) : (_latestStockInfo?.FloorPrice ?? _latestTopPrice.BestBidPrice);
            //}

            //orderPrice = 0;

            // ═══════════════════════════════════════════════════════
            // 4. CONFIRM ORDER
            // ═══════════════════════════════════════════════════════
            Console.WriteLine("\n" + new string('─', 80));
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.ResetColor();
            Console.WriteLine($"   Symbol:    {_symbol}");
            Console.WriteLine($"   Side:      {side}");
            Console.WriteLine($"   Volume:    {volume} HĐ");
            Console.WriteLine($"   Price:     MTL");
            Console.WriteLine($"   Platform:  DNSE");
            Console.WriteLine(new string('─', 80));

            // ═══════════════════════════════════════════════════════
            // 5. PLACE ORDER
            // ═══════════════════════════════════════════════════════
            string orderSide = side == "LONG" ? "NB" : "NS";
            int successCount = 0;
            int failedCount = 0;

            // Place order on DNSE
            if (_dnseClient != null)
            {
                try
                {
                    Logger.Info($"📊 [DNSE] Đang đặt lệnh {side}...");

                    var result = await _dnseClient.OrderAsync(
                        symbol: _symbol,
                        account: _dnseClient.InvestorAccountId!,
                        side: orderSide,
                        price: orderPrice,
                        volume: volume,
                        orderType: "MTL"
                    );

                    if (result != null)
                    {
                        Logger.Success($"   ✅ [DNSE] Đặt lệnh thành công!");
                        Logger.Info($"   Deal ID: {result.Id}");
                        Logger.Info($"   Entry: {result.BreakEvenPrice:F2}");
                        successCount++;
                    }
                    else
                    {
                        Logger.Error($"   ❌ [DNSE] Đặt lệnh thất bại!");
                        failedCount++;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"   ❌ [DNSE] Lỗi: {ex.Message}");
                    failedCount++;
                }
            }

            // ═══════════════════════════════════════════════════════
            // 6. SUMMARY
            // ═══════════════════════════════════════════════════════
            Console.WriteLine();
            Console.WriteLine(new string('─', 80));
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("📊 SUMMARY:");
            Console.ResetColor();

            if (successCount > 0)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"   ✅ Thành công: {successCount} lệnh");
                Console.ResetColor();
                _soundManager?.PlaySound("open_deal");
            }

            if (failedCount > 0)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"   ❌ Thất bại: {failedCount} lệnh");
                Console.ResetColor();
                _soundManager?.PlayAlert();
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }


        // ═══════════════════════════════════════════════════════
        // ✅ THÊM HÀM TOGGLE HOT KEY
        // ═══════════════════════════════════════════════════════
        private static void ToggleHotKey()
        {
            _hotKeyEnabled = !_hotKeyEnabled;

            Console.WriteLine("\n" + new string('═', 80));

            if (_hotKeyEnabled)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("🔥 HOT KEY MODE: ENABLED");
                Console.ResetColor();
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("\n⚠️  CẢNH BÁO:");
                Console.WriteLine("   • Đặt Long/Đặt Short/Đóng lệnh NGAY LẬP TỨC khi nhấn phím F4/F5/F8");
                Console.WriteLine("   • KHÔNG CÓ XÁC NHẬN");
                Console.WriteLine("   • Hãy cẩn thận khi sử dụng!");
                Console.ResetColor();
                _soundManager?.PlayAlert();
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("🛡️  HOT KEY MODE: DISABLED");
                Console.ResetColor();
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine("\n✅ An toàn:");
                Console.WriteLine("   • Không thực hiện được đóng mở lệnh bằng hot key");
                Console.ResetColor();
                _soundManager?.PlaySuccess();
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ HÀM MỚI - START LIVE P&L DISPLAY
        // ═══════════════════════════════════════════════════════════
        private static async Task StartLivePnLAsync()
        {
            if (_showingLivePnL) return;

            _showingLivePnL = true;
            _pnlCts = new CancellationTokenSource();

            Console.Clear();
            Console.CursorVisible = false;

            // Header
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║                     💰 LIVE PROFIT/LOSS MONITOR                           ║");
            Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
            Console.ResetColor();
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("Press [ESC] to exit live mode and return to bot signals");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80) + "\n");

            // Start live update loop
            _ = Task.Run(async () => await LivePnLLoopAsync(_pnlCts.Token), _pnlCts.Token);

            await Task.CompletedTask;
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ HÀM MỚI - STOP LIVE P&L DISPLAY
        // ═══════════════════════════════════════════════════════════
        private static async Task StopLivePnLAsync()
        {
            if (!_showingLivePnL) return;

            _showingLivePnL = false;
            _pnlCts?.Cancel();
            _pnlCts?.Dispose();
            _pnlCts = null;

            Console.CursorVisible = true;
            Console.Clear();

            // Restore normal display
            Logger.Success("✅ Returned to normal mode");
            Console.WriteLine("[I]nfo [S]tatus [P]ositions [L]PnL [C]loseAll [B]uy s[E]ll [H]otKey [T]opPrice [M]arket [U]nMute [Q]uit\n");

            await Task.CompletedTask;
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ HÀM MỚI - LIVE P&L UPDATE LOOP
        // ═══════════════════════════════════════════════════════════
        private static async Task LivePnLLoopAsync(CancellationToken ct)
        {
            int updateCount = 0;
            DateTime startTime = DateTime.Now;

            while (!ct.IsCancellationRequested && _showingLivePnL)
            {
                try
                {
                    updateCount++;

                    // Save cursor position (after header)
                    int startRow = 6;
                    Console.SetCursorPosition(0, startRow);

                    // Clear previous content
                    for (int i = 0; i < 30; i++)
                    {
                        Console.Write(new string(' ', Console.WindowWidth - 1));
                    }
                    Console.SetCursorPosition(0, startRow);

                    // Display update info
                    Console.ForegroundColor = ConsoleColor.Gray;
                    Console.WriteLine($"🔄 Update #{updateCount} | Runtime: {(DateTime.Now - startTime):hh\\:mm\\:ss} | Last: {DateTime.Now:HH:mm:ss.fff}");
                    Console.ResetColor();
                    Console.WriteLine();

                    // Get and display P&L data
                    await DisplayLivePnLDataAsync();

                    // Wait before next update (1 second)
                    await Task.Delay(500, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"❌ Error in live update: {ex.Message}");
                    Console.ResetColor();
                    await Task.Delay(1000, ct);
                }
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ HÀM MỚI - DISPLAY LIVE P&L DATA
        // ═══════════════════════════════════════════════════════════
        private static async Task DisplayLivePnLDataAsync()
        {
            decimal totalPnL = 0;
            decimal totalPnLPercent = 0;
            int positionCount = 0;
            decimal totalInvestment = 0;

            // ═══════════════════════════════════════════════════════
            // 1. DNSE PROFIT/LOSS
            // ═══════════════════════════════════════════════════════
            if (_dnseClient != null)
            {
                try
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine("┌─────────────────────────────────────────────────────────────────────────────┐");
                    Console.WriteLine("│ 📊 [DNSE]                                                                   │");
                    Console.WriteLine("└─────────────────────────────────────────────────────────────────────────────┘");
                    Console.ResetColor();

                    var deal = await _dnseClient.GetActiveDealAsync();

                    if (deal != null)
                    {
                        positionCount++;

                        // Get current price
                        decimal currentPrice = _latestTick?.matchPrice ?? 0;
                        if (currentPrice == 0 && _latestTopPrice != null)
                        {
                            currentPrice = deal.Side == "NB"
                                ? _latestTopPrice.BestBidPrice
                                : _latestTopPrice.BestAskPrice;
                        }

                        // Calculate P&L
                        decimal pnl = 0;
                        decimal pnlPercent = 0;
                        decimal investment = deal.BreakEvenPrice * deal.OpenQuantity * 100000;
                        totalInvestment += investment;

                        if (currentPrice > 0)
                        {
                            if (deal.Side == "NB") // Long position
                            {
                                pnl = (currentPrice - deal.BreakEvenPrice) * deal.OpenQuantity * 100000;
                                pnlPercent = ((currentPrice - deal.BreakEvenPrice) / deal.BreakEvenPrice) * 100;
                            }
                            else // Short position
                            {
                                pnl = (deal.BreakEvenPrice - currentPrice) * deal.OpenQuantity * 100000;
                                pnlPercent = ((deal.BreakEvenPrice - currentPrice) / deal.BreakEvenPrice) * 100;
                            }

                            totalPnL += pnl;
                            totalPnLPercent += pnlPercent;
                        }

                        // Display details with fixed width
                        Console.WriteLine($"  Position:        {deal.Side,-4} x {deal.OpenQuantity,2} HĐ");
                        Console.WriteLine($"  Entry Price:     {deal.BreakEvenPrice,10:F2}");
                        Console.WriteLine($"  Current Price:   {currentPrice,10:F2}");

                        // Price change with color
                        decimal priceChange = currentPrice - deal.BreakEvenPrice;
                        if (priceChange > 0)
                            Console.ForegroundColor = ConsoleColor.Green;
                        else if (priceChange < 0)
                            Console.ForegroundColor = ConsoleColor.Red;
                        else
                            Console.ForegroundColor = ConsoleColor.Gray;

                        Console.WriteLine($"  Price Change:    {priceChange,10:+0.00;-0.00;0.00}");
                        Console.ResetColor();

                        // P&L with large display
                        Console.WriteLine();
                        if (pnl > 0)
                        {
                            Console.ForegroundColor = ConsoleColor.Green;
                            Console.WriteLine($"  💰 P&L:  +{pnl,15:N0} VND  ({pnlPercent,6:+0.00}%) 📈");
                        }
                        else if (pnl < 0)
                        {
                            Console.ForegroundColor = ConsoleColor.Red;
                            Console.WriteLine($"  💰 P&L:  {pnl,16:N0} VND  ({pnlPercent,6:0.00}%) 📉");
                        }
                        else
                        {
                            Console.ForegroundColor = ConsoleColor.Gray;
                            Console.WriteLine($"  💰 P&L:  {pnl,16:N0} VND  ({pnlPercent,6:0.00}%) ➡️");
                        }
                        Console.ResetColor();

                        // Risk metrics
                        if (_latestStockInfo != null)
                        {
                            Console.WriteLine();
                            if (deal.Side == "NB" && _latestStockInfo.FloorPrice.HasValue)
                            {
                                decimal distanceToFloor = ((currentPrice - _latestStockInfo.FloorPrice.Value) / currentPrice) * 100;
                                decimal potentialLoss = (_latestStockInfo.FloorPrice.Value - currentPrice) * deal.OpenQuantity * 100000;

                                Console.ForegroundColor = distanceToFloor < 1 ? ConsoleColor.Red : ConsoleColor.Yellow;
                                Console.WriteLine($"  ⚠️  Distance to Floor: {distanceToFloor,6:F2}% | Risk: {potentialLoss,12:N0} VND");
                                Console.ResetColor();
                            }
                            else if (deal.Side == "NS" && _latestStockInfo.CeilingPrice.HasValue)
                            {
                                decimal distanceToCeiling = ((_latestStockInfo.CeilingPrice.Value - currentPrice) / currentPrice) * 100;
                                decimal potentialLoss = (currentPrice - _latestStockInfo.CeilingPrice.Value) * deal.OpenQuantity * 100000;

                                Console.ForegroundColor = distanceToCeiling < 1 ? ConsoleColor.Red : ConsoleColor.Yellow;
                                Console.WriteLine($"  ⚠️  Distance to Ceiling: {distanceToCeiling,6:F2}% | Risk: {potentialLoss,12:N0} VND");
                                Console.ResetColor();
                            }
                        }
                    }
                    else
                    {
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.WriteLine("  No active position");
                        Console.ResetColor();
                    }
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"  ❌ Error: {ex.Message}");
                    Console.ResetColor();
                }
            }

            Console.WriteLine();

            // ═══════════════════════════════════════════════════════
            // 2. ENTRADE PROFIT/LOSS
            // ═══════════════════════════════════════════════════════
            if (_entradeClient != null)
            {
                try
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine("┌─────────────────────────────────────────────────────────────────────────────┐");
                    Console.WriteLine("│ 📊 [ENTRADE]                                                                │");
                    Console.WriteLine("└─────────────────────────────────────────────────────────────────────────────┘");
                    Console.ResetColor();

                    var deal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(),
                        _activeBot?.is_demo ?? true
                    );

                    if (deal != null)
                    {
                        positionCount++;

                        // Get current price
                        decimal currentPrice = _latestTick?.matchPrice ?? 0;
                        if (currentPrice == 0 && _latestTopPrice != null)
                        {
                            currentPrice = deal.Side == "NB"
                                ? _latestTopPrice.BestBidPrice
                                : _latestTopPrice.BestAskPrice;
                        }

                        // Calculate P&L
                        decimal pnl = 0;
                        decimal pnlPercent = 0;
                        decimal investment = deal.BreakEvenPrice * deal.OpenQuantity * 100000;
                        totalInvestment += investment;

                        if (currentPrice > 0)
                        {
                            if (deal.Side == "NB") // Long position
                            {
                                pnl = (currentPrice - deal.BreakEvenPrice) * deal.OpenQuantity * 100000;
                                pnlPercent = ((currentPrice - deal.BreakEvenPrice) / deal.BreakEvenPrice) * 100;
                            }
                            else // Short position
                            {
                                pnl = (deal.BreakEvenPrice - currentPrice) * deal.OpenQuantity * 100000;
                                pnlPercent = ((deal.BreakEvenPrice - currentPrice) / deal.BreakEvenPrice) * 100;
                            }

                            totalPnL += pnl;
                            totalPnLPercent += pnlPercent;
                        }

                        // Display details
                        Console.WriteLine($"  Position:        {deal.Side,-4} x {deal.OpenQuantity,2} HĐ");
                        Console.WriteLine($"  Entry Price:     {deal.BreakEvenPrice,10:F2}");
                        Console.WriteLine($"  Current Price:   {currentPrice,10:F2}");

                        decimal priceChange = currentPrice - deal.BreakEvenPrice;
                        if (priceChange > 0)
                            Console.ForegroundColor = ConsoleColor.Green;
                        else if (priceChange < 0)
                            Console.ForegroundColor = ConsoleColor.Red;
                        else
                            Console.ForegroundColor = ConsoleColor.Gray;

                        Console.WriteLine($"  Price Change:    {priceChange,10:+0.00;-0.00;0.00}");
                        Console.ResetColor();

                        Console.WriteLine();
                        if (pnl > 0)
                        {
                            Console.ForegroundColor = ConsoleColor.Green;
                            Console.WriteLine($"  💰 P&L:  +{pnl,15:N0} VND  ({pnlPercent,6:+0.00}%) 📈");
                        }
                        else if (pnl < 0)
                        {
                            Console.ForegroundColor = ConsoleColor.Red;
                            Console.WriteLine($"  💰 P&L:  {pnl,16:N0} VND  ({pnlPercent,6:0.00}%) 📉");
                        }
                        else
                        {
                            Console.ForegroundColor = ConsoleColor.Gray;
                            Console.WriteLine($"  💰 P&L:  {pnl,16:N0} VND  ({pnlPercent,6:0.00}%) ➡️");
                        }
                        Console.ResetColor();
                    }
                    else
                    {
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.WriteLine("  No active position");
                        Console.ResetColor();
                    }
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"  ❌ Error: {ex.Message}");
                    Console.ResetColor();
                }
            }

            // ═══════════════════════════════════════════════════════
            // 3. TOTAL SUMMARY (BIG DISPLAY)
            // ═══════════════════════════════════════════════════════
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("╔═════════════════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║                           📊 TOTAL SUMMARY                                  ║");
            Console.WriteLine("╚═════════════════════════════════════════════════════════════════════════════╝");
            Console.ResetColor();

            Console.WriteLine($"\n  Active Positions:  {positionCount}");
            Console.WriteLine($"  Total Investment:  {totalInvestment,15:N0} VND");

            if (positionCount > 0)
            {
                Console.WriteLine();

                // LARGE P&L DISPLAY
                if (totalPnL > 0)
                {
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("  ╔═══════════════════════════════════════════════════════════════════════════╗");
                    Console.WriteLine($"  ║  💰 TOTAL P&L:  +{totalPnL,15:N0} VND                                  ║");
                    Console.WriteLine($"  ║  📈 AVG RETURN:  {totalPnLPercent / positionCount,6:+0.00}%                                            ║");
                    Console.WriteLine("  ╚═══════════════════════════════════════════════════════════════════════════╝");
                    Console.ResetColor();
                }
                else if (totalPnL < 0)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  ╔═══════════════════════════════════════════════════════════════════════════╗");
                    Console.WriteLine($"  ║  💰 TOTAL P&L:  {totalPnL,16:N0} VND                                  ║");
                    Console.WriteLine($"  ║  📉 AVG RETURN:  {totalPnLPercent / positionCount,6:0.00}%                                            ║");
                    Console.WriteLine("  ╚═══════════════════════════════════════════════════════════════════════════╝");
                    Console.ResetColor();
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Gray;
                    Console.WriteLine("  ╔═══════════════════════════════════════════════════════════════════════════╗");
                    Console.WriteLine($"  ║  💰 TOTAL P&L:  {totalPnL,16:N0} VND                                  ║");
                    Console.WriteLine($"  ║  ➡️  AVG RETURN:  {totalPnLPercent / positionCount,6:0.00}%                                            ║");
                    Console.WriteLine("  ╚═══════════════════════════════════════════════════════════════════════════╝");
                    Console.ResetColor();
                }

                // Performance rating
                decimal avgReturn = totalPnLPercent / positionCount;
                Console.WriteLine($"\n  Performance:  {GetPerformanceIndicator(avgReturn)}");

                // ROI
                if (totalInvestment > 0)
                {
                    decimal roi = (totalPnL / totalInvestment) * 100;
                    Console.WriteLine($"  ROI:          {roi,6:+0.00;-0.00;0.00}%");
                }
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Gray;
                Console.WriteLine("\n  No active positions to calculate P&L");
                Console.ResetColor();
            }

            Console.WriteLine();
        }
        // ═══════════════════════════════════════════════════════════
        // ✅ HELPER METHOD
        // ═══════════════════════════════════════════════════════════
        private static string GetPerformanceIndicator(decimal pnlPercent)
        {
            if (pnlPercent >= 2.0m) return "🔥 EXCELLENT";
            if (pnlPercent >= 1.0m) return "🟢 VERY GOOD";
            if (pnlPercent >= 0.5m) return "🟢 GOOD";
            if (pnlPercent > 0) return "🟡 POSITIVE";
            if (pnlPercent == 0) return "⚪ BREAK-EVEN";
            if (pnlPercent > -0.5m) return "🟠 SMALL LOSS";
            if (pnlPercent > -1.0m) return "🔴 MODERATE LOSS";
            if (pnlPercent > -2.0m) return "🔴 SIGNIFICANT LOSS";
            return "🔴🔴 CRITICAL LOSS";
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ THÊM HÀM CHANGE TRADING DIRECTION
        // ═══════════════════════════════════════════════════════════
        private static void ChangeTradingDirection()
        {
            if (_activeBot == null)
            {
                Logger.Warning("⚠️  No active bot running!");
                return;
            }

            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("🎯 CHANGE TRADING DIRECTION");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            // Display current direction
            Console.WriteLine($"\n📊 Current Direction: {_activeBot.GetDirectionDisplayString()}");

            // Show options
            Console.WriteLine("\n🔄 Select New Direction:");
            Console.WriteLine("   1. 📈 LONG ONLY   - Chỉ giao dịch Long (Mua)");
            Console.WriteLine("   2. 📉 SHORT ONLY  - Chỉ giao dịch Short (Bán)");
            Console.WriteLine("   3. 📊 BOTH        - Cả Long và Short");
            Console.WriteLine("   0. ❌ Cancel");

            Console.Write("\n👉 Your choice: ");
            var choice = Console.ReadLine()?.Trim();

            TradingBot.TradingDirection newDirection;
            string directionStr;

            switch (choice)
            {
                case "1":
                    newDirection = TradingBot.TradingDirection.LongOnly;
                    directionStr = "long";
                    break;

                case "2":
                    newDirection = TradingBot.TradingDirection.ShortOnly;
                    directionStr = "short";
                    break;

                case "3":
                    newDirection = TradingBot.TradingDirection.Both;
                    directionStr = "both";
                    break;

                case "0":
                    Logger.Info("❌ Cancelled");
                    Console.WriteLine(new string('═', 80) + "\n");
                    return;

                default:
                    Logger.Warning("⚠️  Invalid choice!");
                    Console.WriteLine(new string('═', 80) + "\n");
                    return;
            }

            // Confirm change
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"⚠️  Change direction from [{_activeBot.Direction}] to [{newDirection}]?");
            Console.ResetColor();
            Console.Write("Confirm (y/n): ");

            var confirm = Console.ReadLine()?.ToLower();
            if (confirm != "y" && confirm != "yes")
            {
                Logger.Info("❌ Cancelled");
                Console.WriteLine(new string('═', 80) + "\n");
                return;
            }

            // Apply change
            var oldDirection = _activeBot.Direction;
            _activeBot.Direction = newDirection;
            _activeBot.DirectionStr = directionStr;

            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("✅ DIRECTION CHANGED SUCCESSFULLY!");
            Console.ResetColor();

            Console.WriteLine($"\n📊 Summary:");
            Console.WriteLine($"   Old: {GetDirectionDisplay(oldDirection)}");
            Console.WriteLine($"   New: {_activeBot.GetDirectionDisplayString()}");

            // Warning about existing positions
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("⚠️  IMPORTANT NOTES:");
            Console.WriteLine("   • Existing positions will continue to be managed");
            Console.WriteLine("   • New signals will follow the new direction setting");
            Console.WriteLine("   • Bot will NOT open new positions in disabled directions");
            Console.ResetColor();

            Console.WriteLine(new string('═', 80) + "\n");

            // Play sound
            _soundManager?.PlaySuccess();
        }

        // ═══════════════════════════════════════════════════════════
        // ✅ HELPER METHOD
        // ═══════════════════════════════════════════════════════════
        private static string GetDirectionDisplay(TradingBot.TradingDirection direction)
        {
            return direction switch
            {
                TradingBot.TradingDirection.LongOnly => "📈 LONG ONLY",
                TradingBot.TradingDirection.ShortOnly => "📉 SHORT ONLY",
                TradingBot.TradingDirection.Both => "📊 BOTH (Long & Short)",
                _ => "❓ UNKNOWN"
            };
        }

        async static Task ShowInvestorAccountID_Entrade()
        {
            JsonElement result = (JsonElement)await _entradeClient!.GetAccountBalanceAsync();
            investorAccountID_Entrade_live = result.GetProperty("investorAccountId").GetInt32();
            result = (JsonElement)await _entradeClient!.GetAccountBalanceAsync_Demo();
            investorAccountID_Entrade_demo = result.GetProperty("investorAccountId").GetInt32();
            Logger.Info($"[Entrade-Live] InvestorAccountID : {investorAccountID_Entrade_live}");
            Logger.Info($"[Entrade-Demo] InvestorAccountID : {investorAccountID_Entrade_demo}\n");
        }

        private static async Task RestartBotSelectionAsync()
        {
            //Console.Clear();
            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("🔄 RESTART BOT SELECTION");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            // Check if bot is running
            if (_activeBot != null && _activeBot.IsRunning)
            {
                Console.WriteLine("\n⚠️  Current bot is still running!");
                Console.WriteLine($"   Bot: {_activeBot.GetType().Name}");

                // Check for open positions
                bool hasOpenPositions = await CheckOpenPositionsAsync();

                if (hasOpenPositions)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("\n⚠️  WARNING: You have OPEN POSITIONS!");
                    Console.ResetColor();
                    Console.WriteLine("   Stopping bot will NOT close your positions automatically.");
                    Console.WriteLine("   You must manage them manually or use [F8] to close all.");
                }

                Console.WriteLine();
                Console.ForegroundColor = ConsoleColor.Yellow;
                //Console.Write("❓ Do you want to stop current bot and select a new one? (y/n): ");
                Console.ResetColor();

                //var confirm = Console.ReadLine()?.ToLower();
                var confirm = "y";

                if (confirm != "y" && confirm != "yes")
                {
                    Logger.Info("❌ Restart cancelled");
                    Console.WriteLine(new string('═', 80) + "\n");
                    return;
                }
            }

            // ✅ STOP LIVE P&L IF ACTIVE
            if (_showingLivePnL)
            {
                try
                {
                    await StopLivePnLAsync();
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Error stopping live P&L: {ex.Message}");
                }
            }

            // ✅ STOP CURRENT BOT
            if (_activeBot != null)
            {
                Logger.Info("⏹️  Stopping current bot...");

                try
                {
                    _activeBot.Stop();

                    // ✅ WAIT FOR BOT TO FULLY STOP
                    await Task.Delay(1000);

                    _activeBot = null;
                    _activeBotType = "";

                    if (_soundManager != null)
                    {
                        _soundManager.PlaySuccess();
                    }

                    Logger.Success("✅ Bot stopped successfully!");
                }
                catch (Exception ex)
                {
                    Logger.Error($"❌ Error stopping bot: {ex.Message}");
                }
            }

            // ✅ SET RESTART FLAG FIRST (BEFORE CANCEL)
            _shouldRestartBotSelection = true;

            Console.WriteLine();
            Logger.Success("✅ Returning to bot selection...");
            Logger.Info("🔄 Configuration will be reloaded for the new bot");
            Console.WriteLine(new string('═', 80) + "\n");

            // ✅ CANCEL BOT SESSION (THIS WILL EXIT MainLoopAsync)
            _botCts.Cancel();

            // ✅ NO DELAY NEEDED - LET THE LOOP HANDLE IT

        }

        // ═══════════════════════════════════════════════════════
        // ✅ HELPER: CheckOpenPositionsAsync
        // ═══════════════════════════════════════════════════════
        private static async Task<bool> CheckOpenPositionsAsync()
        {
            bool hasPositions = false;

            try
            {
                // Check DNSE
                if (_dnseClient != null)
                {
                    var dnseDeal = await _dnseClient.GetActiveDealAsync();
                    if (dnseDeal != null)
                    {
                        hasPositions = true;
                        Console.WriteLine($"\n   📊 [DNSE] {dnseDeal.Side} x {dnseDeal.OpenQuantity} @ {dnseDeal.BreakEvenPrice:F2}");
                    }
                }

                // Check Entrade
                if (_entradeClient != null)
                {
                    var entradeDeal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(),
                        _activeBot?.is_demo ?? true
                    );

                    if (entradeDeal != null)
                    {
                        hasPositions = true;
                        Console.WriteLine($"   📊 [Entrade] {entradeDeal.Side} x {entradeDeal.OpenQuantity} @ {entradeDeal.BreakEvenPrice:F2}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warning($"⚠️  Error checking positions: {ex.Message}");
            }

            return hasPositions;
        }

        private static async Task ForceReconnectMqttAsync()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("🔄 FORCE MQTT RECONNECTION");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            if (_mqttService == null)
            {
                Logger.Error("❌ MQTT Service not initialized!");
                Console.WriteLine(new string('═', 80) + "\n");
                return;
            }

            Console.WriteLine($"\n📊 Current Status:");
            Console.WriteLine($"   Connected: {(_mqttConnected ? "✅ YES" : "❌ NO")}");
            Console.WriteLine($"   Reconnect Attempts: {_mqttReconnectAttempts}");

            Console.WriteLine("\n⏳ Force reconnecting...");

            try
            {
                await _mqttService.ForceReconnectAsync();
                await Task.Delay(2000);

                if (_mqttService.IsConnected)
                {
                    Logger.Success("✅ Reconnection successful!");
                    _soundManager?.PlaySuccess();
                }
                else
                {
                    Logger.Warning("⚠️ Reconnection in progress...");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Error: {ex.Message}");
                _soundManager?.PlayAlert();
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }

        // ═══════════════════════════════════════════════════════
        // TOKEN REFRESH METHODS (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Khởi tạo timer để tự động kiểm tra và refresh token
        /// </summary>
        private static void InitializeTokenRefreshTimer()
        {
            Logger.Info("🔄 Initializing token refresh timer...");

            // Đọc thời gian token từ file
            _lastTokenRefreshTime = GetTokenCreatedTime();

            // Tạo timer check mỗi 30 phút
            _tokenRefreshTimer = new Timer(
                async _ => await CheckAndRefreshTokenAsync(),
                null,
                TimeSpan.Zero, // Chạy ngay lập tức
                TOKEN_CHECK_INTERVAL // Sau đó check mỗi 30 phút
            );

            Logger.Success($"✅ Token refresh timer initialized (check every {TOKEN_CHECK_INTERVAL.TotalMinutes} minutes)");
        }

        /// <summary>
        /// Kiểm tra và refresh token nếu cần
        /// </summary>
        private static async Task CheckAndRefreshTokenAsync()
        {
            try
            {
                // Tránh refresh đồng thời
                if (_isRefreshingToken)
                {
                    Logger.Debug("⏳ Token refresh already in progress, skipping...");
                    return;
                }

                // Đọc thời gian token hiện tại
                var tokenCreatedTime = GetTokenCreatedTime();

                if (tokenCreatedTime == DateTime.MinValue)
                {
                    Logger.Warning("⚠️  Cannot read token created time, forcing refresh...");
                    await ForceRefreshTokenAsync();
                    return;
                }

                // Tính thời gian đã trôi qua
                var tokenAge = DateTime.Now - tokenCreatedTime;

                Logger.Debug($"🔍 Token age: {tokenAge:hh\\:mm\\:ss} / {TOKEN_LIFETIME:hh\\:mm\\:ss}");

                // Nếu token > 7 giờ, refresh
                if (tokenAge >= TOKEN_LIFETIME)
                {
                    Logger.Warning($"⚠️  Token expired! Age: {tokenAge:hh\\:mm\\:ss}");
                    await ForceRefreshTokenAsync();
                }
                // Nếu token sắp hết hạn (còn 30 phút), cảnh báo
                else if (tokenAge >= TOKEN_LIFETIME - TimeSpan.FromMinutes(15))
                {
                    var timeLeft = TOKEN_LIFETIME - tokenAge;
                    Logger.Warning($"⏰ Token will expire in {timeLeft:mm\\:ss} minutes");
                    _soundManager?.PlayAlert();
                }
                else
                {
                    var timeLeft = TOKEN_LIFETIME - tokenAge;
                    Logger.Debug($"✅ Token is valid (expires in {timeLeft:hh\\:mm\\:ss})");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Error in CheckAndRefreshToken: {ex.Message}");
            }
        }

        /// <summary>
        /// Force refresh token
        /// </summary>
        private static async Task ForceRefreshTokenAsync()
        {
            if (_isRefreshingToken)
            {
                Logger.Warning("⏳ Token refresh already in progress");
                return;
            }

            _isRefreshingToken = true;

            try
            {
                Logger.Warning("🔄 Starting token refresh process...");
                _soundManager?.PlayAlert();

                // ═══════════════════════════════════════════════════════
                // 1. PAUSE BOT IF RUNNING
                // ═══════════════════════════════════════════════════════
                bool botWasRunning = false;
                if (_activeBot != null && _activeBot.IsRunning)
                {
                    botWasRunning = true;
                    Logger.Info("⏸️  Pausing bot during token refresh...");
                    _activeBot.Stop();
                    await Task.Delay(1000); // Wait for bot to stop
                }

                // ═══════════════════════════════════════════════════════
                // 2. REFRESH DNSE TOKEN
                // ═══════════════════════════════════════════════════════
                if (_dnseClient != null)
                {
                    Logger.Info("🔄 [DNSE] Refreshing token...");

                    try
                    {
                        await _dnseClient.RefreshTokenAsync();
                        _lastTokenRefreshTime = DateTime.Now;
                        Logger.Success("✅ [DNSE] Token refreshed successfully!");
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"❌ [DNSE] Token refresh failed: {ex.Message}");
                        _soundManager?.PlayError();

                        // Retry after 5 minutes
                        Logger.Info("⏰ Will retry in 5 minutes...");
                        await Task.Delay(TimeSpan.FromMinutes(5));
                        return;
                    }
                }

                // ═══════════════════════════════════════════════════════
                // 3. REFRESH ENTRADE TOKEN (IF NEEDED)
                // ═══════════════════════════════════════════════════════
                if (_entradeClient != null)
                {
                    Logger.Info("🔄 [Entrade] Validating token...");

                    try
                    {
                        await _entradeClient.ValidateTokenAsync();
                        Logger.Success("✅ [Entrade] Token validated!");
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"⚠️  [Entrade] Token validation warning: {ex.Message}");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // 4. RECONNECT MQTT
                // ═══════════════════════════════════════════════════════
                if (_mqttService != null)
                {
                    Logger.Info("🔄 Reconnecting MQTT with new token...");

                    try
                    {
                        await _mqttService.DisconnectAsync();
                        await Task.Delay(2000);

                        // Update token in MQTT service
                        _mqttService = new MqttService(
                            _dnseClient!.InvestorId!,
                            _dnseClient.Token!,
                            _symbol
                        );

                        // Re-register event handlers
                        _mqttService.OnTickReceived += OnTickReceived;
                        _mqttService.OnTopPriceReceived += OnTopPriceReceived;
                        _mqttService.OnStockInfoReceived += OnStockInfoReceived;
                        _mqttService.OnConnected += () =>
                        {
                            _mqttConnected = true;
                            _mqttReconnectAttempts = 0;
                            Logger.Success("✅ MQTT Connected!");
                            _soundManager?.PlaySuccess();
                        };
                        _mqttService.OnDisconnected += () =>
                        {
                            _mqttConnected = false;
                            Logger.Warning("⚠️ MQTT Disconnected!");
                            _soundManager?.PlayAlert();
                        };
                        _mqttService.OnReconnecting += (attempt) =>
                        {
                            _mqttReconnectAttempts = attempt;
                            Logger.Warning($"🔄 MQTT Reconnecting... Attempt {attempt}");
                            if (attempt % 3 == 0)
                            {
                                _soundManager?.PlayAlert();
                            }
                        };
                        _mqttService.OnReconnectFailed += () =>
                        {
                            Logger.Error("❌ MQTT Reconnection FAILED!");
                            _soundManager?.PlayAlert();
                            _soundManager?.PlayAlert();
                        };

                        await _mqttService.ConnectAsync();
                        Logger.Success("✅ MQTT reconnected with new token!");
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"❌ MQTT reconnection failed: {ex.Message}");
                        _soundManager?.PlayError();
                    }
                }

                // ═══════════════════════════════════════════════════════
                // 5. RESUME BOT IF IT WAS RUNNING
                // ═══════════════════════════════════════════════════════
                if (botWasRunning && _activeBot != null)
                {
                    Logger.Info("▶️  Resuming bot...");
                    await Task.Delay(2000); // Wait for connections to stabilize
                    _activeBot.Start();
                    Logger.Success("✅ Bot resumed!");
                }

                // ═══════════════════════════════════════════════════════
                // 6. SUCCESS
                // ═══════════════════════════════════════════════════════
                Logger.Success("✅ Token refresh completed successfully!");
                _soundManager?.PlaySuccess();

                // Display summary
                Console.WriteLine("\n" + new string('═', 80));
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("✅ TOKEN REFRESH SUMMARY");
                Console.ResetColor();
                Console.WriteLine(new string('═', 80));
                Console.WriteLine($"   Refreshed at: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                Console.WriteLine($"   Next check:   {DateTime.Now.Add(TOKEN_CHECK_INTERVAL):yyyy-MM-dd HH:mm:ss}");
                Console.WriteLine($"   Expires at:   {DateTime.Now.Add(TOKEN_LIFETIME):yyyy-MM-dd HH:mm:ss}");
                Console.WriteLine(new string('═', 80) + "\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"❌ Fatal error during token refresh: {ex.Message}");
                Logger.Error($"Stack trace: {ex.StackTrace}");
                _soundManager?.PlayError();
                _soundManager?.PlayError();
            }
            finally
            {
                _isRefreshingToken = false;
            }
        }

        /// <summary>
        /// Đọc thời gian tạo token từ file
        /// </summary>
        private static DateTime GetTokenCreatedTime()
        {
            try
            {
                var tokenFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "token_dnse.json");

                if (!File.Exists(tokenFile))
                {
                    Logger.Debug("Token file not found");
                    return DateTime.MinValue;
                }

                var json = File.ReadAllText(tokenFile);
                var data = JsonSerializer.Deserialize<JsonElement>(json);

                if (data.TryGetProperty("token", out var tokenObj))
                {
                    if (tokenObj.TryGetProperty("createdTime", out var createdTimeElement))
                    {
                        var createdTimeStr = createdTimeElement.GetString();
                        if (!string.IsNullOrEmpty(createdTimeStr))
                        {
                            var createdTime = DateTime.Parse(createdTimeStr);
                            Logger.Debug($"Token created at: {createdTime:yyyy-MM-dd HH:mm:ss}");
                            return createdTime;
                        }
                    }
                }

                Logger.Warning("Cannot parse token created time from file");
                return DateTime.MinValue;
            }
            catch (Exception ex)
            {
                Logger.Error($"Error reading token created time: {ex.Message}");
                return DateTime.MinValue;
            }
        }

        /// <summary>
        /// Hiển thị thông tin token
        /// </summary>
        private static void ShowTokenInfo()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("🔐 TOKEN INFORMATION");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            var tokenCreatedTime = GetTokenCreatedTime();

            if (tokenCreatedTime == DateTime.MinValue)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("❌ Cannot read token information");
                Console.ResetColor();
            }
            else
            {
                var tokenAge = DateTime.Now - tokenCreatedTime;
                var timeLeft = TOKEN_LIFETIME - tokenAge;

                Console.WriteLine($"📅 Created:    {tokenCreatedTime:yyyy-MM-dd HH:mm:ss}");
                Console.WriteLine($"⏱️  Age:        {tokenAge:hh\\:mm\\:ss}");

                if (timeLeft.TotalSeconds > 0)
                {
                    Console.ForegroundColor = timeLeft.TotalMinutes < 30 ? ConsoleColor.Yellow : ConsoleColor.Green;
                    Console.WriteLine($"⏰ Expires in: {timeLeft:hh\\:mm\\:ss}");
                    Console.ResetColor();

                    var expiryTime = tokenCreatedTime.Add(TOKEN_LIFETIME);
                    Console.WriteLine($"📆 Expires at: {expiryTime:yyyy-MM-dd HH:mm:ss}");
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"❌ EXPIRED:    {Math.Abs(timeLeft.TotalMinutes):F0} minutes ago");
                    Console.ResetColor();
                }

                // Status
                Console.WriteLine();
                if (timeLeft.TotalSeconds <= 0)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("🔴 Status: EXPIRED - Refresh required!");
                }
                else if (timeLeft.TotalMinutes < 30)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine("🟡 Status: EXPIRING SOON - Will auto-refresh");
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("🟢 Status: VALID");
                }
                Console.ResetColor();
            }

            Console.WriteLine(new string('═', 80) + "\n");
        }

        /// <summary>
        /// Manual force refresh token (từ command)
        /// </summary>
        private static async Task ManualRefreshTokenAsync()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("🔄 MANUAL TOKEN REFRESH");
            Console.ResetColor();
            Console.WriteLine(new string('═', 80));

            // Show current token info
            ShowTokenInfo();

            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Yellow;
            //Console.Write("⚠️  Do you want to refresh token now? (y/n): ");
            Console.ResetColor();

            //var confirm = Console.ReadLine()?.ToLower();

            //if (confirm != "y" && confirm != "yes")
            //{
            //    Logger.Info("❌ Refresh cancelled");
            //    Console.WriteLine(new string('═', 80) + "\n");
            //    return;
            //}

            await ForceRefreshTokenAsync();
        }


        private static async Task TestGetDerivativeSymbolAsync()
        {
            Console.WriteLine("\n" + new string('═', 80));
            Console.WriteLine("🧪 TEST GET DERIVATIVE SYMBOL");
            Console.WriteLine(new string('═', 80));

            Console.Write("\nNhập underlying (VN30/VN100, Enter = VN30): ");
            var underlying = Console.ReadLine()?.Trim().ToUpper();
            if (string.IsNullOrEmpty(underlying))
                underlying = "VN30";

            Console.WriteLine($"\n⏳ Đang lấy thông tin cho {underlying}...\n");

            // Hiển thị thông tin
            await _dnseClient!.PrintDerivativeContractsAsync(underlying);

            // Test KRX Helper
            Console.WriteLine("🔍 KRX Helper:");
            FutureKRXHelper.PrintContractInfo(underlying);

            // So sánh
            var dnseSymbol = await _dnseClient.GetCurrentDerivativeSymbolAsync(underlying);
            var krxSymbol = FutureKRXHelper.GetFutureKRX(underlying);

            Console.WriteLine($"\n📊 Comparison:");
            Console.WriteLine($"   DNSE API:   {dnseSymbol}");
            Console.WriteLine($"   KRX Helper: {krxSymbol}");
            //Console.WriteLine($"   Match: {dnseSymbol == krxSymbol ? "✅" : "❌"}");

            // Cập nhật symbol
            Console.Write("\n🤖 Cập nhật symbol cho bot? (y/n): ");
            if (Console.ReadLine()?.ToLower() == "y" && dnseSymbol != null)
            {
                _symbol = dnseSymbol;
                Logger.Success($"✅ Đã cập nhật symbol: {_symbol}");
            }

            Console.WriteLine("\n" + new string('═', 80));
        }


    }
}
