using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTrade.Models;
using AutoTrade.Clients;
using AutoTrade.Utils;

namespace AutoTrade.Bots
{
    /// <summary>
    /// ATO Bot - Trade dựa trên nến D1 trước đó
    /// Logic: Nến xanh → LONG ATO, Nến đỏ → SHORT ATO
    /// NEW: Manual direction selection (LONG/SHORT/DEFAULT)
    /// NEW: ATC Close at 14:30:01 if TP not hit
    /// </summary>
    public class ATObot : TradingBot
    {
        public string botName = "ATObot";
        public bool enableSound = true;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Trading Platform Selection
        /// </summary>
        public enum TradingPlatform
        {
            DNSE,
            Entrade
        }

        /// <summary>
        /// ✅ NEW: Trading Direction Selection
        /// </summary>
        public enum TradingDirection
        {
            Both,  // Theo phân tích nến D1
            Long,     // Luôn LONG
            Short     // Luôn SHORT
        }

        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        /// <summary>
        /// ✅ NEW: Direction Mode
        /// </summary>
        public TradingDirection DirectionMode { get; set; } = TradingDirection.Both;

        /// <summary>
        /// ATO Configuration
        /// </summary>
        public decimal TakeProfitPoints { get; set; } = 2.0m;
        public string ATOTime { get; set; } = "08:45:00"; // Thời gian đặt lệnh ATO
        public string TPOrderTime { get; set; } = "09:00:00.100"; // Thời gian đặt lệnh TP
        public int HistoricalDays { get; set; } =1000; // Số ngày lịch sử để load

        /// <summary>
        /// ATC Close Configuration
        /// </summary>
        public bool EnableATCClose { get; set; } = false; // User can enable/disable
        public string CancelTPTime { get; set; } = "14:29:50"; // Thời gian hủy lệnh TP chờ
        public string ATCCloseTime { get; set; } = "14:30:01"; // Thời gian đặt lệnh ATC đóng

        /// <summary>
        /// Trading Parameters
        /// </summary>
        public int Volume { get; set; } = 1;
        public string OrderType { get; set; } = "ATO"; // ATO for entry, LO for TP

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private bool _atoOrderPlaced = false;
        private bool _tpOrderPlaced = false;
        private string _atoDirection = ""; // "LONG" or "SHORT"
        private decimal _atoPrice = 0;
        private Deal? _currentDeal;

        // Position flags
        private volatile bool _hasLongPosition = false;
        private volatile bool _hasShortPosition = false;

        // D1 candle data
        private Bar? _previousD1Candle = null;
        private bool _isGreenCandle = false;

        // ATC Close state
        private bool _atcCloseExecuted = false;

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

        // Thread safety
        private readonly SemaphoreSlim _orderLock = new SemaphoreSlim(1, 1);
        private CancellationTokenSource _cancellationTokenSource = new();

        // Timers
        private System.Timers.Timer? _atoTimer;
        private System.Timers.Timer? _tpTimer;
        private System.Timers.Timer? _cancelTPTimer;
        private System.Timers.Timer? _atcCloseTimer;

        // TP Order tracking
        private DateTime _lastTPCheckTime = DateTime.MinValue;
        private readonly TimeSpan _tpCheckInterval = TimeSpan.FromSeconds(2);
        private volatile bool _isPlacingTPOrder = false;

        // ✅ NEW: Cache historical bars
        private List<Bar>? _cachedHistoricalBars;

        // ✅ NEW: ML & Regime Detection
        private MLPredictionEngine? _mlEngine;
        private MarketRegimeDetector? _regimeDetector;
        private RegimeDetectionResult? _currentRegime;
        private MarketPrediction? _mlPrediction;

        // ML Configuration
        public bool EnableMLPrediction { get; set; } = true;
        public bool EnableRegimeDetection { get; set; } = true;
        public bool MLOverrideDirection { get; set; } = true; // Cho phép ML override D1 direction
        public double MinMLConfidence { get; set; } = 0.65; // Confidence tối thiểu để override
        public string MLModelPath { get; set; } = "Models/ato_model.zip";
        public bool AutoTrainModel { get; set; } = true; // Tự động train nếu chưa có model

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public ATObot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;

            // ✅ Initialize ML & Regime Detection
            if (EnableMLPrediction)
            {
                _mlEngine = new MLPredictionEngine();
            }

            if (EnableRegimeDetection)
            {
                _regimeDetector = new MarketRegimeDetector();
            }
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnStart()
        {
            base.OnStart();

            // Reset tất cả flags
            _atoOrderPlaced = false;
            _tpOrderPlaced = false;
            _isPlacingTPOrder = false;
            _atcCloseExecuted = false;
            _hasLongPosition = false;
            _hasShortPosition = false;
            _lastTPCheckTime = DateTime.MinValue;

            _cancellationTokenSource = new CancellationTokenSource();
            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Success($"[ATO Bot] 🚀 ATO Bot Started - D1 Candle Strategy");
            Logger.Success($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] Platform: {Platform}");
            Logger.Info($"[ATO Bot] Symbol: {Symbol}");
            Logger.Info($"[ATO Bot] Volume: {Volume} contracts");
            Logger.Info($"[ATO Bot] Take Profit: {TakeProfitPoints} points");
            Logger.Info($"[ATO Bot] ATO Time: {ATOTime}");
            Logger.Info($"[ATO Bot] TP Order Time: {TPOrderTime}");
            Logger.Info($"[ATO Bot] Historical Days: {HistoricalDays}");

            // Display Direction Mode
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            switch (DirectionMode)
            {
                case TradingDirection.Long:
                    Logger.Warning($"[ATO Bot] 📌 Direction Mode: LONG ONLY 🟢");
                    Logger.Info($"[ATO Bot]    → ATO: LONG | TP: SHORT");
                    break;
                case TradingDirection.Short:
                    Logger.Warning($"[ATO Bot] 📌 Direction Mode: SHORT ONLY 🔴");
                    Logger.Info($"[ATO Bot]    → ATO: SHORT | TP: LONG");
                    break;
                case TradingDirection.Both:
                    Logger.Success($"[ATO Bot] 📌 Direction Mode: BOTH (D1 Analysis) 📊");
                    Logger.Info($"[ATO Bot]    → Green Candle: LONG | Red Candle: SHORT");
                    break;
            }
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");

            // ✅ Display ML & Regime Detection Config
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] 🤖 AI CONFIGURATION:");
            Logger.Info($"[ATO Bot]    ML Prediction:    {(EnableMLPrediction ? "ENABLED ✅" : "DISABLED")}");
            Logger.Info($"[ATO Bot]    Regime Detection: {(EnableRegimeDetection ? "ENABLED ✅" : "DISABLED")}");
            if (EnableMLPrediction)
            {
                Logger.Info($"[ATO Bot]    ML Override:      {(MLOverrideDirection ? "YES" : "NO")}");
                Logger.Info($"[ATO Bot]    Min Confidence:   {MinMLConfidence:P0}");
                Logger.Info($"[ATO Bot]    Auto Train:       {(AutoTrainModel ? "YES" : "NO")}");
            }
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");

            // Display ATC Close config
            if (EnableATCClose)
            {
                Logger.Warning($"[ATO Bot] ✅ ATC Close ENABLED");
                Logger.Info($"[ATO Bot] Cancel TP Time: {CancelTPTime}");
                Logger.Info($"[ATO Bot] ATC Close Time: {ATCCloseTime}");
            }
            else
            {
                Logger.Info($"[ATO Bot] ATC Close: DISABLED");
            }

            Logger.Success($"[ATO Bot] ═══════════════════════════════════════\n");

            ValidatePlatform();

            try
            {
                // ═══════════════════════════════════════════════════════
                // LOAD HISTORICAL DATA
                // ═══════════════════════════════════════════════════════

                List<Bar>? historicalBars = null;

                if (DirectionMode == TradingDirection.Both || EnableMLPrediction || EnableRegimeDetection)
                {
                    Logger.Info($"[ATO Bot] 📥 Loading historical D1 data...");
                    var startTime = DateTime.Now;

                    var loadTask = Task.Run(async () => await LoadHistoricalD1DataAsync());
                    loadTask.Wait();

                    var loadDuration = (DateTime.Now - startTime).TotalSeconds;

                    if (_previousD1Candle != null)
                    {
                        Logger.Success($"[ATO Bot] ✅ Historical data loaded in {loadDuration:F2}s");

                        // Get full historical bars for ML & Regime
                        //var barsTask = Task.Run(async () => await GetHistoricalBarsForPrediction());
                        //barsTask.Wait();
                        //historicalBars = barsTask.Result;
                    }
                    else
                    {
                        Logger.Error($"[ATO Bot] ❌ Failed to load historical data");
                        throw new Exception("Cannot load historical data");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // MARKET REGIME DETECTION
                // ═══════════════════════════════════════════════════════

                if (EnableRegimeDetection && _regimeDetector != null && _cachedHistoricalBars != null)
                {
                    Logger.Info($"[ATO Bot] 🔍 Detecting market regime...");
                    _currentRegime = _regimeDetector.DetectRegime(_cachedHistoricalBars);

                    if (_currentRegime != null)
                    {
                        Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
                        Logger.Success($"[ATO Bot] 📊 MARKET REGIME DETECTED:");
                        Logger.Info($"[ATO Bot]    Primary:      {_currentRegime.PrimaryRegime}");
                        Logger.Info($"[ATO Bot]    Secondary:    {_currentRegime.SecondaryRegime}");
                        Logger.Info($"[ATO Bot]    Trend Score:  {_currentRegime.TrendScore:+0.00;-0.00}");
                        Logger.Info($"[ATO Bot]    Volatility:   {_currentRegime.VolatilityScore:F2}");
                        Logger.Info($"[ATO Bot]    Confidence:   {_currentRegime.RegimeConfidence:F2}%");
                        Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
                        Logger.Info($"[ATO Bot] 💡 {_currentRegime.Description}");
                        Logger.Info($"[ATO Bot] ═══════════════════════════════════════\n");

                        // Display trading recommendation
                        var recommendation = _regimeDetector.GetTradingRecommendation(_currentRegime);
                        Logger.Info($"[ATO Bot] 📋 TRADING RECOMMENDATION:");
                        Logger.Info($"{recommendation}\n");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // MACHINE LEARNING TRAINING & PREDICTION
                // ═══════════════════════════════════════════════════════

                if (EnableMLPrediction && _mlEngine != null && historicalBars != null)
                {
                    // Try to load existing model
                    if (System.IO.File.Exists(MLModelPath))
                    {
                        Logger.Info($"[ATO Bot] 📂 Loading existing ML model...");
                        _mlEngine.LoadModel(MLModelPath);
                    }
                    else if (AutoTrainModel)
                    {
                        // Train new model
                        Logger.Info($"[ATO Bot] 🎓 Training new ML model...");
                        _mlEngine.TrainModel(historicalBars);

                        // Save model
                        var modelDir = System.IO.Path.GetDirectoryName(MLModelPath);
                        if (!string.IsNullOrEmpty(modelDir) && !System.IO.Directory.Exists(modelDir))
                        {
                            System.IO.Directory.CreateDirectory(modelDir);
                        }
                        _mlEngine.SaveModel(MLModelPath);
                    }

                    // Make prediction if model is trained
                    if (_mlEngine.IsModelTrained)
                    {
                        Logger.Info($"[ATO Bot] 🤖 Making ML prediction...");
                        _mlPrediction = _mlEngine.Predict(historicalBars);
                    }
                }

                // ═══════════════════════════════════════════════════════
                // DETERMINE DIRECTION (D1 Analysis or Manual)
                // ═══════════════════════════════════════════════════════

                if (DirectionMode == TradingDirection.Both)
                {
                    AnalyzePreviousD1Candle();
                }
                else
                {
                    DetermineManualDirection();
                }

                // ═══════════════════════════════════════════════════════
                // ENSEMBLE DECISION: D1 + ML + REGIME
                // ═══════════════════════════════════════════════════════

                string finalDirection = _atoDirection;
                string d1Direction = _atoDirection;

                Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
                Logger.Info($"[ATO Bot] 🎯 ENSEMBLE DECISION MAKING");
                Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
                Logger.Info($"[ATO Bot] D1 Analysis:    {d1Direction}");

                if (_mlPrediction != null)
                {
                    string mlDirection = _mlPrediction.IsLong ? "LONG" : "SHORT";
                    Logger.Info($"[ATO Bot] ML Prediction:  {mlDirection} ({_mlPrediction.Probability:P2})");

                    // Check if ML should override
                    if (MLOverrideDirection && _mlPrediction.Probability >= MinMLConfidence)
                    {
                        if (mlDirection != d1Direction)
                        {
                            Logger.Warning($"[ATO Bot] ⚠️  ML OVERRIDE ACTIVATED!");
                            Logger.Warning($"[ATO Bot]    Changing {d1Direction} → {mlDirection}");
                            Logger.Warning($"[ATO Bot]    ML Confidence: {_mlPrediction.Probability:P2}");
                            finalDirection = mlDirection;
                        }
                        else
                        {
                            Logger.Success($"[ATO Bot] ✅ ML confirms D1 direction");
                        }
                    }
                    else
                    {
                        Logger.Info($"[ATO Bot] ℹ️  ML confidence too low for override ({_mlPrediction.Probability:P2} < {MinMLConfidence:P2})");
                    }
                }

                if (_currentRegime != null)
                {
                    Logger.Info($"[ATO Bot] Market Regime:  {_currentRegime.PrimaryRegime}");

                    // Regime-based adjustment
                    string regimeBias = GetRegimeBias(_currentRegime);
                    Logger.Info($"[ATO Bot] Regime Bias:    {regimeBias}");

                    // Warning if trading against regime
                    if (!string.IsNullOrEmpty(regimeBias) && regimeBias != "NEUTRAL")
                    {
                        if (finalDirection != regimeBias)
                        {
                            Logger.Warning($"[ATO Bot] ⚠️  WARNING: Trading against regime bias!");
                            Logger.Warning($"[ATO Bot]    Direction: {finalDirection} | Regime: {regimeBias}");
                            Logger.Warning($"[ATO Bot]    Consider extra caution");
                        }
                        else
                        {
                            Logger.Success($"[ATO Bot] ✅ Direction aligns with regime");
                        }
                    }
                }

                _atoDirection = finalDirection;

                Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
                Logger.Success($"[ATO Bot] 🎯 FINAL DIRECTION: {_atoDirection}");
                Logger.Info($"[ATO Bot] ═══════════════════════════════════════\n");

                // ═══════════════════════════════════════════════════════
                // CHECK EXISTING ATO ORDER/POSITION
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ATO Bot] 🔍 Checking for existing ATO orders/positions...");

                var checkTask = Task.Run(async () => await CheckAndRecoverATOStateAsync());
                checkTask.Wait();

                // ═══════════════════════════════════════════════════════
                // SETUP TIMERS
                // ═══════════════════════════════════════════════════════

                SetupTimers();

                Logger.Success($"[ATO Bot] ✅ Bot initialized successfully!\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Initialization failed: {ex.Message}");
                throw;
            }
        }

        // ═══════════════════════════════════════════════════════
        // HELPER: GET REGIME BIAS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Lấy bias direction từ market regime
        /// </summary>
        private string GetRegimeBias(RegimeDetectionResult regime)
        {
            return regime.PrimaryRegime switch
            {
                MarketRegime.StrongUptrend => "LONG",
                MarketRegime.WeakUptrend => "LONG",
                MarketRegime.StrongDowntrend => "SHORT",
                MarketRegime.WeakDowntrend => "SHORT",
                MarketRegime.Sideways => "NEUTRAL",
                _ => "NEUTRAL"
            };
        }
        protected override void OnStop()
        {
            base.OnStop();

            // Stop timers
            StopTimers();

            // Cancel operations
            _cancellationTokenSource.Cancel();

            Logger.Warning($"[ATO Bot] ⏹️  Bot stopped");
            DisplayStatistics();

            // Cleanup
            _orderLock.Dispose();
            _cancellationTokenSource.Dispose();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);

            if (!IsRunning || tick == null) return;

            // Update current price
            if (tick.matchPrice > 0)
            {
                _atoPrice = tick.matchPrice;
            }

            // Throttle: Chỉ check mỗi 2 giây
            var now = DateTime.Now;
            if (_atoOrderPlaced && !_tpOrderPlaced && !_isPlacingTPOrder)
            {
                if ((now - _lastTPCheckTime) >= _tpCheckInterval)
                {
                    _lastTPCheckTime = now;
                    _ = Task.Run(async () => await CheckPositionAndPlaceTPAsync());
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // ✅ NEW: MANUAL DIRECTION DETERMINATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// ✅ NEW: Xác định hướng giao dịch theo lựa chọn thủ công
        /// </summary>
        private void DetermineManualDirection()
        {
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] 📊 MANUAL DIRECTION SELECTION");
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");

            switch (DirectionMode)
            {
                case TradingDirection.Long:
                    _atoDirection = "LONG";
                    Logger.Success($"[ATO Bot] 🟢 MANUAL MODE → ATO LONG");
                    Logger.Info($"[ATO Bot]    Entry: LONG (Buy)");
                    Logger.Info($"[ATO Bot]    Exit: SHORT (Sell) at TP");
                    break;

                case TradingDirection.Short:
                    _atoDirection = "SHORT";
                    Logger.Warning($"[ATO Bot] 🔴 MANUAL MODE → ATO SHORT");
                    Logger.Info($"[ATO Bot]    Entry: SHORT (Sell)");
                    Logger.Info($"[ATO Bot]    Exit: LONG (Buy) at TP");
                    break;

                default:
                    Logger.Error($"[ATO Bot] ❌ Invalid direction mode");
                    break;
            }

            Logger.Info($"[ATO Bot] ═══════════════════════════════════════\n");
        }

        // ═══════════════════════════════════════════════════════
        // HISTORICAL DATA LOADING
        // ═══════════════════════════════════════════════════════

        private async Task LoadHistoricalD1DataAsync()
        {
            try
            {
                List<Bar>? historicalBars = null;

                if (_dnseClient != null)
                {
                    historicalBars = await _dnseClient.GetBarsAsync(
                        "VN30F1M",
                        "1D", // Daily timeframe
                        HistoricalDays,
                        "derivative"
                    );
                }
                else if (_entradeClient != null)
                {
                    // Entrade implementation (if available)
                    Logger.Warning($"[ATO Bot] ⚠️  Entrade historical data not implemented yet");
                }

                if (historicalBars != null && historicalBars.Count > 0)
                {
                    // ✅ Cache historical bars
                    _cachedHistoricalBars = historicalBars;

                    // Get the most recent completed D1 candle (yesterday)
                    _previousD1Candle = historicalBars
                        .Where(b => b.OpenTime.Date < DateTime.Now.Date)
                        .OrderByDescending(b => b.OpenTime)
                        .FirstOrDefault();

                    if (_previousD1Candle != null)
                    {
                        Logger.Success($"[ATO Bot] ✅ Loaded {historicalBars.Count} D1 bars");
                        Logger.Info($"[ATO Bot]    Latest D1: {_previousD1Candle.OpenTime:yyyy-MM-dd}");
                        Logger.Info($"[ATO Bot]    Open: {_previousD1Candle.Open:F2}");
                        Logger.Info($"[ATO Bot]    Close: {_previousD1Candle.Close:F2}");
                        Logger.Info($"[ATO Bot]    High: {_previousD1Candle.High:F2}");
                        Logger.Info($"[ATO Bot]    Low: {_previousD1Candle.Low:F2}");
                    }
                }
                else
                {
                    Logger.Error($"[ATO Bot] ❌ No historical data loaded");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error loading historical data: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// ✅ NEW: Get cached historical bars (or reload if null)
        /// </summary>
        private async Task<List<Bar>?> GetHistoricalBarsForPrediction()
        {
            // Return cached data if available
            if (_cachedHistoricalBars != null && _cachedHistoricalBars.Count > 0)
            {
                return _cachedHistoricalBars;
            }

            // Otherwise, reload
            await LoadHistoricalD1DataAsync();
            return _cachedHistoricalBars;
        }

        // ═══════════════════════════════════════════════════════
        // D1 CANDLE ANALYSIS
        // ═══════════════════════════════════════════════════════

        private void AnalyzePreviousD1Candle()
        {
            if (_previousD1Candle == null)
            {
                Logger.Error($"[ATO Bot] ❌ No D1 candle to analyze");
                return;
            }

            var open = _previousD1Candle.Open;
            var close = _previousD1Candle.Close;
            var diff = close - open;

            _isGreenCandle = diff > 0;

            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] 📊 D1 CANDLE ANALYSIS");
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] Date: {_previousD1Candle.OpenTime:yyyy-MM-dd}");
            Logger.Info($"[ATO Bot] Open: {open:F2}");
            Logger.Info($"[ATO Bot] Close: {close:F2}");
            Logger.Info($"[ATO Bot] Difference: {diff:+0.00;-0.00} ({(diff / open * 100):+0.00;-0.00}%)");

            if (_isGreenCandle)
            {
                _atoDirection = "LONG";
                Logger.Success($"[ATO Bot] 🟢 GREEN CANDLE → ATO LONG");
            }
            else
            {
                _atoDirection = "SHORT";
                Logger.Warning($"[ATO Bot] 🔴 RED CANDLE → ATO SHORT");
            }

            Logger.Info($"[ATO Bot] ═══════════════════════════════════════\n");
        }

        // ═══════════════════════════════════════════════════════
        // TIMER SETUP
        // ═══════════════════════════════════════════════════════

        private void SetupTimers()
        {
            // Parse ATO time
            if (!TimeSpan.TryParse(ATOTime, out var atoTime))
            {
                Logger.Error($"[ATO Bot] ❌ Invalid ATO time format: {ATOTime}");
                return;
            }

            // Parse TP time
            if (!TimeSpan.TryParse(TPOrderTime, out var tpTime))
            {
                Logger.Error($"[ATO Bot] ❌ Invalid TP time format: {TPOrderTime}");
                return;
            }

            var now = DateTime.Now;
            var todayATO = now.Date.Add(atoTime);
            var todayTP = now.Date.Add(tpTime);

            // If ATO time already passed today, schedule for tomorrow
            if (now > todayATO)
            {
                todayATO = todayATO.AddDays(1);
            }

            // If TP time already passed today, schedule for tomorrow
            if (now > todayTP)
            {
                todayTP = todayTP.AddDays(1);
            }

            var atoDelay = (todayATO - now).TotalMilliseconds;
            var tpDelay = (todayTP - now).TotalMilliseconds;

            // ✅ NEW: Chỉ setup ATO timer nếu chưa đặt lệnh
            if (!_atoOrderPlaced)
            {
                Logger.Info($"[ATO Bot] ⏰ ATO order scheduled at: {todayATO:yyyy-MM-dd HH:mm:ss}");

                _atoTimer = new System.Timers.Timer(atoDelay);
                _atoTimer.Elapsed += async (sender, e) => await OnATOTimerElapsedAsync();
                _atoTimer.AutoReset = false;
                _atoTimer.Start();

                Logger.Success($"[ATO Bot] ✅ ATO timer started");
            }
            else
            {
                Logger.Info($"[ATO Bot] ℹ️  ATO already placed, skipping ATO timer");
            }

            // ✅ NEW: Chỉ setup TP timer nếu chưa đặt lệnh
            if (!_tpOrderPlaced)
            {
                Logger.Info($"[ATO Bot] ⏰ TP order scheduled at: {todayTP:yyyy-MM-dd HH:mm:ss}");

                _tpTimer = new System.Timers.Timer(tpDelay);
                _tpTimer.Elapsed += async (sender, e) => await OnTPTimerElapsedAsync();
                _tpTimer.AutoReset = false;
                _tpTimer.Start();

                Logger.Success($"[ATO Bot] ✅ TP timer started");
            }
            else
            {
                Logger.Info($"[ATO Bot] ℹ️  TP already placed, skipping TP timer");
            }

            // Setup ATC Close timers if enabled
            if (EnableATCClose)
            {
                SetupATCCloseTimers();
            }

            Logger.Success($"[ATO Bot] ✅ Timers configured successfully\n");
        }


        /// <summary>
        /// Setup ATC Close timers
        /// </summary>
        private void SetupATCCloseTimers()
        {
            // Parse Cancel TP time
            if (!TimeSpan.TryParse(CancelTPTime, out var cancelTime))
            {
                Logger.Error($"[ATO Bot] ❌ Invalid Cancel TP time format: {CancelTPTime}");
                return;
            }

            // Parse ATC Close time
            if (!TimeSpan.TryParse(ATCCloseTime, out var atcTime))
            {
                Logger.Error($"[ATO Bot] ❌ Invalid ATC Close time format: {ATCCloseTime}");
                return;
            }

            var now = DateTime.Now;
            var todayCancel = now.Date.Add(cancelTime);
            var todayATC = now.Date.Add(atcTime);

            // If times already passed today, schedule for tomorrow
            if (now > todayCancel)
            {
                todayCancel = todayCancel.AddDays(1);
            }

            if (now > todayATC)
            {
                todayATC = todayATC.AddDays(1);
            }

            var cancelDelay = (todayCancel - now).TotalMilliseconds;
            var atcDelay = (todayATC - now).TotalMilliseconds;

            Logger.Info($"[ATO Bot] ⏰ Cancel TP scheduled at: {todayCancel:yyyy-MM-dd HH:mm:ss.fff}");
            Logger.Info($"[ATO Bot] ⏰ ATC Close scheduled at: {todayATC:yyyy-MM-dd HH:mm:ss.fff}");

            // Setup Cancel TP timer
            _cancelTPTimer = new System.Timers.Timer(cancelDelay);
            _cancelTPTimer.Elapsed += async (sender, e) => await OnCancelTPTimerElapsedAsync();
            _cancelTPTimer.AutoReset = false;
            _cancelTPTimer.Start();

            // Setup ATC Close timer
            _atcCloseTimer = new System.Timers.Timer(atcDelay);
            _atcCloseTimer.Elapsed += async (sender, e) => await OnATCCloseTimerElapsedAsync();
            _atcCloseTimer.AutoReset = false;
            _atcCloseTimer.Start();
        }

        private void StopTimers()
        {
            if (_atoTimer != null)
            {
                _atoTimer.Stop();
                _atoTimer.Dispose();
                _atoTimer = null;
            }

            if (_tpTimer != null)
            {
                _tpTimer.Stop();
                _tpTimer.Dispose();
                _tpTimer = null;
            }

            if (_cancelTPTimer != null)
            {
                _cancelTPTimer.Stop();
                _cancelTPTimer.Dispose();
                _cancelTPTimer = null;
            }

            if (_atcCloseTimer != null)
            {
                _atcCloseTimer.Stop();
                _atcCloseTimer.Dispose();
                _atcCloseTimer = null;
            }
        }

        // ═══════════════════════════════════════════════════════
        // ATO ORDER EXECUTION
        // ═══════════════════════════════════════════════════════

        private async Task OnATOTimerElapsedAsync()
        {
            try
            {
                Logger.Info($"[ATO Bot] ⏰ ATO Timer triggered at {DateTime.Now:HH:mm:ss.fff}");

                if (string.IsNullOrEmpty(_atoDirection))
                {
                    Logger.Error($"[ATO Bot] ❌ ATO direction not determined");
                    return;
                }

                await PlaceATOOrderAsync();

                // Reschedule for next day
                var tomorrow = DateTime.Now.Date.AddDays(1).Add(TimeSpan.Parse(ATOTime));
                var delay = (tomorrow - DateTime.Now).TotalMilliseconds;

                _atoTimer = new System.Timers.Timer(delay);
                _atoTimer.Elapsed += async (sender, e) => await OnATOTimerElapsedAsync();
                _atoTimer.AutoReset = false;
                _atoTimer.Start();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error in ATO timer: {ex.Message}");
            }
        }

        private async Task PlaceATOOrderAsync()
        {
            if (!await _orderLock.WaitAsync(0))
            {
                Logger.Warning($"[ATO Bot] ⚠️  Order lock busy, skipping ATO order");
                return;
            }

            try
            {
                Logger.Info($"[ATO Bot] ╔═══════════════════════════════════════╗");
                Logger.Success($"[ATO Bot] ║     *** PLACING ATO ORDER ***        ║");
                Logger.Info($"[ATO Bot] ╚═══════════════════════════════════════╝");
                Logger.Info($"[ATO Bot] Direction: {_atoDirection}");
                Logger.Info($"[ATO Bot] Volume: {Volume}");
                Logger.Info($"[ATO Bot] Order Type: ATO");

                if (enableSound)
                {
                    _soundManager.PlaySound("open_deal");
                }

                bool success = await PlaceOrderAsync(_atoDirection, 0, Volume, "ATO");

                if (success)
                {
                    _atoOrderPlaced = true;
                    _atcCloseExecuted = false;

                    if (_atoDirection == "LONG")
                    {
                        _hasLongPosition = true;
                        _hasShortPosition = false;
                    }
                    else
                    {
                        _hasShortPosition = true;
                        _hasLongPosition = false;
                    }

                    Logger.Success($"[ATO Bot] ✅ ATO order placed successfully!");
                    Logger.Info($"[ATO Bot] Waiting for 09:00:00.1 to place TP order...\n");
                }
                else
                {
                    Logger.Error($"[ATO Bot] ❌ Failed to place ATO order");
                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error placing ATO order: {ex.Message}");
            }
            finally
            {
                _orderLock.Release();
            }
        }

        // ═══════════════════════════════════════════════════════
        // TP ORDER EXECUTION
        // ═══════════════════════════════════════════════════════

        private async Task OnTPTimerElapsedAsync()
        {
            try
            {
                Logger.Info($"[ATO Bot] ⏰ TP Timer triggered at {DateTime.Now:HH:mm:ss.fff}");

                if (!_atoOrderPlaced)
                {
                    Logger.Warning($"[ATO Bot] ⚠️  No ATO order placed, skipping TP order");
                    return;
                }

                if (_tpOrderPlaced)
                {
                    Logger.Warning($"[ATO Bot] ⚠️  TP order already placed");
                    return;
                }

                await PlaceTPOrderAsync();

                // Reschedule for next day
                var tomorrow = DateTime.Now.Date.AddDays(1).Add(TimeSpan.Parse(TPOrderTime));
                var delay = (tomorrow - DateTime.Now).TotalMilliseconds;

                _tpTimer = new System.Timers.Timer(delay);
                _tpTimer.Elapsed += async (sender, e) => await OnTPTimerElapsedAsync();
                _tpTimer.AutoReset = false;
                _tpTimer.Start();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error in TP timer: {ex.Message}");
            }
        }

        private async Task CheckPositionAndPlaceTPAsync()
        {
            try
            {
                // Early exit nếu đang xử lý hoặc đã đặt
                if (_tpOrderPlaced || _isPlacingTPOrder)
                    return;

                // Check if it's time to place TP order
                var now = DateTime.Now;
                if (!TimeSpan.TryParse(TPOrderTime, out var tpTime))
                    return;

                var todayTP = now.Date.Add(tpTime);

                if (now < todayTP)
                    return;

                if (_tpOrderPlaced)
                    return;

                await PlaceTPOrderAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error checking position for TP: {ex.Message}");
            }
        }

        private async Task PlaceTPOrderAsync()
        {
            await _orderLock.WaitAsync();

            try
            {
                // Double-check trong lock
                if (_tpOrderPlaced || _isPlacingTPOrder)
                {
                    Logger.Warning($"[ATO Bot] ⚠️  TP order already placed or in progress");
                    return;
                }

                // Set flag TRƯỚC khi đặt lệnh
                _isPlacingTPOrder = true;

                // Get current deal
                await GetCurrentDealAsync();

                if (_currentDeal == null)
                {
                    Logger.Error($"[ATO Bot] ❌ No active deal found");
                    _isPlacingTPOrder = false;
                    return;
                }

                var entryPrice = _currentDeal.BreakEvenPrice;
                var tpDirection = _atoDirection == "LONG" ? "SHORT" : "LONG";
                var tpPrice = _atoDirection == "LONG"
                    ? entryPrice + TakeProfitPoints
                    : entryPrice - TakeProfitPoints;

                Logger.Info($"[ATO Bot] ╔═══════════════════════════════════════╗");
                Logger.Success($"[ATO Bot] ║     *** PLACING TP ORDER ***         ║");
                Logger.Info($"[ATO Bot] ╚═══════════════════════════════════════╝");
                Logger.Info($"[ATO Bot] Entry Price: {entryPrice:F2}");
                Logger.Info($"[ATO Bot] TP Direction: {tpDirection}");
                Logger.Info($"[ATO Bot] TP Price: {tpPrice:F2}");
                Logger.Info($"[ATO Bot] Volume: {Volume}");

                bool success = await PlaceOrderAsync(tpDirection, tpPrice, Volume, "LO");

                if (success)
                {
                    _tpOrderPlaced = true;
                    Logger.Success($"[ATO Bot] ✅ TP order placed successfully!");
                    Logger.Info($"[ATO Bot] Waiting for TP to be hit...\n");

                    if (enableSound)
                    {
                        _soundManager.PlaySound("close_short");
                    }

                    // Start monitoring TP order
                    _ = Task.Run(async () => await MonitorTPOrderAsync());
                }
                else
                {
                    Logger.Error($"[ATO Bot] ❌ Failed to place TP order");
                    _isPlacingTPOrder = false;
                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error placing TP order: {ex.Message}");
                _isPlacingTPOrder = false;
            }
            finally
            {
                _orderLock.Release();
            }
        }

        // ═══════════════════════════════════════════════════════
        // ATC CLOSE LOGIC
        // ═══════════════════════════════════════════════════════

        private async Task OnCancelTPTimerElapsedAsync()
        {
            try
            {
                Logger.Warning($"[ATO Bot] ⏰ Cancel TP Timer triggered at {DateTime.Now:HH:mm:ss.fff}");

                if (!_tpOrderPlaced || _atcCloseExecuted)
                {
                    Logger.Info($"[ATO Bot] ℹ️  No TP order to cancel or ATC already executed");
                    return;
                }

                await GetCurrentDealAsync();

                if (_currentDeal == null)
                {
                    Logger.Info($"[ATO Bot] ℹ️  No active position - TP already hit");
                    _tpOrderPlaced = false;
                    return;
                }

                Logger.Warning($"[ATO Bot] 🚫 Canceling pending TP order...");

                bool cancelSuccess = await CancelAllPendingOrdersAsync();

                if (cancelSuccess)
                {
                    Logger.Success($"[ATO Bot] ✅ TP order canceled successfully");
                    _tpOrderPlaced = false;

                    if (enableSound)
                    {
                        _soundManager.PlaySound("notification");
                    }
                }
                else
                {
                    Logger.Error($"[ATO Bot] ❌ Failed to cancel TP order");
                }

                // Reschedule for next day
                var tomorrow = DateTime.Now.Date.AddDays(1).Add(TimeSpan.Parse(CancelTPTime));
                var delay = (tomorrow - DateTime.Now).TotalMilliseconds;

                _cancelTPTimer = new System.Timers.Timer(delay);
                _cancelTPTimer.Elapsed += async (sender, e) => await OnCancelTPTimerElapsedAsync();
                _cancelTPTimer.AutoReset = false;
                _cancelTPTimer.Start();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error in Cancel TP timer: {ex.Message}");
            }
        }

        private async Task OnATCCloseTimerElapsedAsync()
        {
            try
            {
                Logger.Warning($"[ATO Bot] ⏰ ATC Close Timer triggered at {DateTime.Now:HH:mm:ss.fff}");

                await GetCurrentDealAsync();

                if (_currentDeal == null)
                {
                    Logger.Info($"[ATO Bot] ℹ️  No active position to close");
                    _atcCloseExecuted = false;
                    return;
                }

                if (_atcCloseExecuted)
                {
                    Logger.Warning($"[ATO Bot] ⚠️  ATC Close already executed");
                    return;
                }

                await PlaceATCCloseOrderAsync();

                // Reschedule for next day
                var tomorrow = DateTime.Now.Date.AddDays(1).Add(TimeSpan.Parse(ATCCloseTime));
                var delay = (tomorrow - DateTime.Now).TotalMilliseconds;

                _atcCloseTimer = new System.Timers.Timer(delay);
                _atcCloseTimer.Elapsed += async (sender, e) => await OnATCCloseTimerElapsedAsync();
                _atcCloseTimer.AutoReset = false;
                _atcCloseTimer.Start();
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error in ATC Close timer: {ex.Message}");
            }
        }

        private async Task PlaceATCCloseOrderAsync()
        {
            if (!await _orderLock.WaitAsync(0))
            {
                Logger.Warning($"[ATO Bot] ⚠️  Order lock busy, skipping ATC close");
                return;
            }

            try
            {
                var closeDirection = _atoDirection == "LONG" ? "SHORT" : "LONG";

                Logger.Info($"[ATO Bot] ╔═══════════════════════════════════════╗");
                Logger.Warning($"[ATO Bot] ║     *** PLACING ATC CLOSE ***        ║");
                Logger.Info($"[ATO Bot] ╚═══════════════════════════════════════╝");
                Logger.Info($"[ATO Bot] Original Direction: {_atoDirection}");
                Logger.Info($"[ATO Bot] Close Direction: {closeDirection}");
                Logger.Info($"[ATO Bot] Volume: {Volume}");
                Logger.Info($"[ATO Bot] Order Type: ATC");

                if (enableSound)
                {
                    _soundManager.PlaySound("close_deal");
                }

                bool success = await PlaceOrderAsync(closeDirection, 0, Volume, "ATC");

                if (success)
                {
                    _atcCloseExecuted = true;
                    _atoOrderPlaced = false;
                    _tpOrderPlaced = false;
                    _hasLongPosition = false;
                    _hasShortPosition = false;

                    Logger.Success($"[ATO Bot] ✅ ATC Close order placed successfully!");
                    Logger.Info($"[ATO Bot] Position will be closed at market close\n");

                    _totalTrades++;

                    DisplayStatistics();

                    // ✅ Reload D1 data cho ngày hôm sau (nếu mode = BOTH)
                    if (DirectionMode == TradingDirection.Both)
                    {
                        await LoadHistoricalD1DataAsync();
                        if (_previousD1Candle != null)
                        {
                            AnalyzePreviousD1Candle();
                        }
                    }
                    else
                    {
                        // Manual mode - giữ nguyên direction
                        DetermineManualDirection();
                    }
                }
                else
                {
                    Logger.Error($"[ATO Bot] ❌ Failed to place ATC close order");
                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error placing ATC close order: {ex.Message}");
            }
            finally
            {
                _orderLock.Release();
            }
        }

        private async Task<bool> CancelAllPendingOrdersAsync()
        {
            try
            {
                bool result = false;

                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {
                    await _dnseClient.CancelAllPendingOrdersAsync();
                    result = true;
                }
                else if (Platform == TradingPlatform.Entrade && _entradeClient != null)
                {
                    await _entradeClient.CancelAllOrdersAsync(is_demo);
                    result = true;
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error canceling orders: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // TP ORDER MONITORING
        // ═══════════════════════════════════════════════════════

        // ═══════════════════════════════════════════════════════
        // CẬP NHẬT MonitorTPOrderAsync - Retrain ML sau mỗi trade
        // ═══════════════════════════════════════════════════════

        private async Task MonitorTPOrderAsync()
        {
            try
            {
                while (_tpOrderPlaced && IsRunning && !_atcCloseExecuted)
                {
                    await Task.Delay(5000);

                    await GetCurrentDealAsync();

                    if (_currentDeal == null)
                    {
                        Logger.Success($"[ATO Bot] 🎯 TP ORDER HIT!");
                        Logger.Info($"[ATO Bot] Trade completed successfully\n");

                        if (enableSound)
                        {
                            _soundManager.PlaySound("close_deal");
                        }

                        _atoOrderPlaced = false;
                        _tpOrderPlaced = false;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _atcCloseExecuted = false;

                        _totalTrades++;
                        _winTrades++;
                        _totalProfit += TakeProfitPoints;

                        DisplayStatistics();

                        // ✅ Reload data cho ngày hôm sau
                        if (DirectionMode == TradingDirection.Both)
                        {
                            await LoadHistoricalD1DataAsync();
                            if (_previousD1Candle != null)
                            {
                                AnalyzePreviousD1Candle();
                            }
                        }
                        else
                        {
                            DetermineManualDirection();
                        }

                        // ✅ NEW: Retrain ML model with new data
                        if (EnableMLPrediction && _mlEngine != null && AutoTrainModel)
                        {
                            Logger.Info($"[ATO Bot] 🔄 Retraining ML model with latest data...");

                            var barsTask = Task.Run(async () => await GetHistoricalBarsForPrediction());
                            barsTask.Wait();
                            var historicalBars = barsTask.Result;

                            if (historicalBars != null && historicalBars.Count > 0)
                            {
                                _mlEngine.TrainModel(historicalBars);
                                _mlEngine.SaveModel(MLModelPath);

                                // Make new prediction
                                _mlPrediction = _mlEngine.Predict(historicalBars);
                            }
                        }

                        // ✅ NEW: Re-detect market regime
                        if (EnableRegimeDetection && _regimeDetector != null)
                        {
                            var barsTask = Task.Run(async () => await GetHistoricalBarsForPrediction());
                            barsTask.Wait();
                            var historicalBars = barsTask.Result;

                            if (historicalBars != null && historicalBars.Count > 0)
                            {
                                _currentRegime = _regimeDetector.DetectRegime(historicalBars);

                                if (_currentRegime != null)
                                {
                                    Logger.Info($"[ATO Bot] 🔍 Updated Regime: {_currentRegime.PrimaryRegime}");
                                }
                            }
                        }

                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error monitoring TP order: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // ORDER PLACEMENT
        // ═══════════════════════════════════════════════════════

        private async Task<bool> PlaceOrderAsync(string side, decimal price, int volume, string orderType)
        {
            try
            {
                Logger.Info($"[ATO Bot] 📤 Placing {orderType} order: {side} @ {(price > 0 ? price.ToString("F2") : orderType)}");

                bool result;

                switch (Platform)
                {
                    case TradingPlatform.DNSE:
                        result = await PlaceOrderDNSE(side, price, volume, orderType);
                        break;

                    case TradingPlatform.Entrade:
                        result = await PlaceOrderEntrade(side, price, volume, orderType);
                        break;

                    default:
                        result = false;
                        break;
                }

                if (result)
                {
                    Logger.Success($"[ATO Bot] ✅ Order placed successfully");
                }
                else
                {
                    Logger.Error($"[ATO Bot] ❌ Order failed");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error placing order: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price, int volume, string orderType)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[ATO Bot] ❌ DNSE Client not available");
                return false;
            }

            try
            {
                var result = await _dnseClient.OrderAsync(
                    symbol: Symbol,
                    account: _dnseClient.InvestorAccountId!,
                    side: side == "LONG" ? "NB" : "NS",
                    price: price,
                    volume: volume,
                    orderType: orderType
                );

                if (result != null)
                {
                    _currentDeal = result;
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ DNSE order error: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price, int volume, string orderType)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[ATO Bot] ❌ Entrade Client not available");
                return false;
            }

            try
            {
                var result = await _entradeClient.OrderAsync(
                    symbol: Symbol,
                    side: side == "LONG" ? "NB" : "NS",
                    price: price,
                    volume: volume,
                    orderType: orderType,
                    isDemo: is_demo
                );

                if (result != null)
                {
                    _currentDeal = result;
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Entrade order error: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT
        // ═══════════════════════════════════════════════════════

        private async Task GetCurrentDealAsync()
        {
            try
            {
                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {
                    _currentDeal = await _dnseClient.GetActiveDealAsync();
                }
                else if (Platform == TradingPlatform.Entrade && _entradeClient != null)
                {
                    _currentDeal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(),
                        is_demo
                    );
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error getting current deal: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void ValidatePlatform()
        {
            if (Platform == TradingPlatform.DNSE && _dnseClient == null)
            {
                throw new InvalidOperationException("DNSE Client is required");
            }

            if (Platform == TradingPlatform.Entrade && _entradeClient == null)
            {
                throw new InvalidOperationException("Entrade Client is required");
            }
        }

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;

            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] 📊 STATISTICS");
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
            Logger.Info($"[ATO Bot] Total Trades:      {_totalTrades}");
            Logger.Info($"[ATO Bot] Win Trades:        {_winTrades}");
            Logger.Info($"[ATO Bot] Loss Trades:       {_lossTrades}");
            Logger.Info($"[ATO Bot] Win Rate:          {winRate:F2}%");
            Logger.Info($"[ATO Bot] Total Profit:      {_totalProfit:N2} points");
            Logger.Info($"[ATO Bot] ═══════════════════════════════════════");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 ATO BOT STATUS:");
            Console.WriteLine($"   Running:          {IsRunning}");
            Console.WriteLine($"   Symbol:           {Symbol}");
            Console.WriteLine($"   Platform:         {Platform}");
            Console.WriteLine($"   Volume:           {Volume}");
            Console.WriteLine($"   Take Profit:      {TakeProfitPoints} points");
            Console.WriteLine($"   ATO Time:         {ATOTime}");
            Console.WriteLine($"   TP Time:          {TPOrderTime}");

            // ✅ NEW: Display Direction Mode
            Console.WriteLine($"\n📊 DIRECTION MODE:");
            switch (DirectionMode)
            {
                case TradingDirection.Long:
                    Console.WriteLine($"   Mode:             LONG ONLY 🟢");
                    break;
                case TradingDirection.Short:
                    Console.WriteLine($"   Mode:             SHORT ONLY 🔴");
                    break;
                case TradingDirection.Both:
                    Console.WriteLine($"   Mode:             BOTH (D1 Analysis) 📊");
                    break;
            }

            if (EnableATCClose)
            {
                Console.WriteLine($"\n📊 ATC CLOSE:");
                Console.WriteLine($"   Enabled:          YES ✅");
                Console.WriteLine($"   Cancel TP Time:   {CancelTPTime}");
                Console.WriteLine($"   ATC Close Time:   {ATCCloseTime}");
                Console.WriteLine($"   ATC Executed:     {(_atcCloseExecuted ? "YES" : "NO")}");
            }
            else
            {
                Console.WriteLine($"\n📊 ATC CLOSE:");
                Console.WriteLine($"   Enabled:          NO");
            }

            Console.WriteLine($"\n📊 CURRENT STATE:");
            Console.WriteLine($"   ATO Direction:    {(_atoDirection ?? "Not determined")}");
            Console.WriteLine($"   ATO Placed:       {(_atoOrderPlaced ? "YES ✅" : "NO")}");
            Console.WriteLine($"   TP Placed:        {(_tpOrderPlaced ? "YES ✅" : "NO")}");
            Console.WriteLine($"   Has Position:     {(_hasLongPosition ? "LONG" : _hasShortPosition ? "SHORT" : "NONE")}");

            if (_previousD1Candle != null && DirectionMode == TradingDirection.Both)
            {
                Console.WriteLine($"\n📊 PREVIOUS D1 CANDLE:");
                Console.WriteLine($"   Date:             {_previousD1Candle.OpenTime:yyyy-MM-dd}");
                Console.WriteLine($"   Open:             {_previousD1Candle.Open:F2}");
                Console.WriteLine($"   Close:            {_previousD1Candle.Close:F2}");
                Console.WriteLine($"   Type:             {(_isGreenCandle ? "🟢 GREEN" : "🔴 RED")}");
            }

            DisplayStatistics();
        }

        public static TradingPlatform ParseTradingPlatform(string platformStr)
        {
            return platformStr.ToLower() switch
            {
                "dnse" => TradingPlatform.DNSE,
                "entrade" => TradingPlatform.Entrade,
                _ => throw new ArgumentException($"Invalid trading platform: {platformStr}")
            };
        }

        /// <summary>
        /// ✅ NEW: Parse Trading Direction từ string
        /// </summary>
        public static TradingDirection ParseTradingDirection(string directionStr)
        {
            return directionStr.ToLower() switch
            {
                "long" => TradingDirection.Long,
                "short" => TradingDirection.Short,
                "both" => TradingDirection.Both,
                _ => TradingDirection.Both
            };
        }

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        public void LoadConfiguration(string configName = "ATObot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[ATO Bot] ⚠️  Config not found, using defaults");
                return;
            }

            Logger.Info($"[ATO Bot] 📥 Loading configuration from {configName}.json...");

            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            Volume = config.GetInt("volume", Volume);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);

            TakeProfitPoints = config.GetDecimal("takeProfitPoints", TakeProfitPoints);
            ATOTime = config.GetString("atoTime", ATOTime);
            TPOrderTime = config.GetString("tpOrderTime", TPOrderTime);
            HistoricalDays = config.GetInt("historicalDays", HistoricalDays);

            EnableATCClose = config.GetBool("enableATCClose", EnableATCClose);
            CancelTPTime = config.GetString("cancelTPTime", CancelTPTime);
            ATCCloseTime = config.GetString("atcCloseTime", ATCCloseTime);

            // ✅ NEW: Load Direction Mode
            var directionStr = config.GetString("directionMode", "both");
            DirectionMode = ParseTradingDirection(directionStr);

            Platform = ParseTradingPlatform(_platformStr);

            //load ML and Regime Detection settings
            EnableMLPrediction = config.GetBool("EnableMLPrediction", EnableMLPrediction);
            AutoTrainModel = config.GetBool("AutoTrainModel", AutoTrainModel);
            MLModelPath = config.GetString("MlModelPath", MLModelPath);
            EnableRegimeDetection = config.GetBool("EnableRegimeDetection", EnableRegimeDetection);
            MLOverrideDirection = config.GetBool("MLOverrideDirection", MLOverrideDirection);
            MinMLConfidence = config.GetDouble("MinMLConfidence", MinMLConfidence);


            Logger.Success($"[ATO Bot] ✅ Configuration loaded successfully!\n");
        }

        // ═══════════════════════════════════════════════════════
        // API HELPER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get pending orders from platform
        /// </summary>
        private async Task<List<Order>?> GetPendingOrdersAsync()
        {
            try
            {
                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {

                    var pendingOrders = await _dnseClient.GetPendingOrdersAsync();

                    if (pendingOrders == null || pendingOrders.Count == 0)
                    {
                        //Logger.Info("[DNSE] Không có lệnh chờ nào để hủy");
                        return null;
                    }

                    var pendingOrderlist = new List<Order>();

                    foreach (var order in pendingOrders)
                    {
                        try
                        {
                            pendingOrderlist.Add(Order.FromJson(order.ToString())!);
                        }
                        catch (Exception ex)
                        {
                            Logger.Warning($"[DNSE] Lỗi khi đọc pending order lệnh: {ex.Message}");
                        }
                    }
                    return pendingOrderlist;
                }
                else if (Platform == TradingPlatform.Entrade && _entradeClient != null)
                {
                    //return await _entradeClient.GetPendingOrdersAsync(is_demo);
                    var pendingOrders = await _entradeClient.GetPendingOrdersAsync(is_demo);

                    if (pendingOrders == null || pendingOrders.Count == 0)
                    {
                        //Logger.Info("[DNSE] Không có lệnh chờ nào để hủy");
                        return null;
                    }

                    var pendingOrderlist = new List<Order>();

                    foreach (var order in pendingOrders)
                    {
                        try
                        {
                            pendingOrderlist.Add(Order.FromJson(order.ToString())!);
                        }
                        catch (Exception ex)
                        {
                            Logger.Warning($"[Entrade] Lỗi khi đọc pending order lệnh: {ex.Message}");
                        }
                    }
                    return pendingOrderlist;
                }

                return null;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error getting pending orders: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Check if ATO order exists in pending orders
        /// 
        /// Trạng thái lệnh OrderStatus: pending, pendingNew, new, partiallyFilled, filled, rejected, expired, DoneForDay
        ///
        /// </summary>
        private bool HasATOPendingOrder(List<Order>? orders)
        {
            if (orders == null || orders.Count == 0)
                return false;

            return orders.Any(o =>
                o.OrderType?.ToUpper() == "ATO" &&
                o.Symbol?.ToUpper() == Symbol?.ToUpper() &&
                (o.OrderStatus?.ToUpper() == "PENDING" ||
                 o.OrderStatus?.ToUpper() == "NEW" ||
                 o.OrderStatus?.ToUpper() == "PENDINGNEW")
            );

        }

        // ═══════════════════════════════════════════════════════
        // ✅ NEW: CHECK AND RECOVER ATO STATE ON STARTUP
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Kiểm tra và phục hồi trạng thái ATO khi restart bot
        /// Logic:
        /// 1. Check pending ATO order → Nếu có → Skip đặt mới
        /// 2. Check active position → Nếu có → Skip đặt ATO, check TP
        /// 3. Không có gì → Check time:
        ///    - Nếu trong khoảng ATO-TP time → Đặt ATO ngay
        ///    - Nếu đã qua TP time → Chờ ngày mai
        /// </summary>
        private async Task CheckAndRecoverATOStateAsync()
        {
            try
            {
                var now = DateTime.Now;
                var currentTime = now.TimeOfDay;

                // Parse times
                if (!TimeSpan.TryParse(ATOTime, out var atoTime) ||
                    !TimeSpan.TryParse(TPOrderTime, out var tpTime))
                {
                    Logger.Error($"[ATO Bot] ❌ Invalid time format");
                    return;
                }

                // ═══════════════════════════════════════════════════════
                // STEP 1: CHECK PENDING ATO ORDER
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ATO Bot] 🔍 Step 1: Checking pending ATO orders...");

                var pendingOrders = await GetPendingOrdersAsync();
                bool hasATOPending = HasATOPendingOrder(pendingOrders);

                if (hasATOPending)
                {
                    Logger.Success($"[ATO Bot] ✅ Found existing ATO pending order!");
                    Logger.Info($"[ATO Bot] ℹ️  Will not place new ATO order");

                    _atoOrderPlaced = true;

                    // Log pending order details
                    var atoOrder = pendingOrders?.FirstOrDefault(o =>
                        o.OrderType?.ToUpper() == "ATO" &&
                        o.Symbol?.ToUpper() == Symbol?.ToUpper()
                    );

                    if (atoOrder != null)
                    {
                        Logger.Info($"[ATO Bot] 📋 Pending ATO Order Details:");
                        Logger.Info($"[ATO Bot]    Order ID:     {atoOrder.Id}");
                        Logger.Info($"[ATO Bot]    Side:         {atoOrder.Side}");
                        Logger.Info($"[ATO Bot]    Volume:       {atoOrder.Quantity}");
                        Logger.Info($"[ATO Bot]    Status:       {atoOrder.OrderStatus}");
                        Logger.Info($"[ATO Bot]    Time:         {atoOrder.CreatedDate:HH:mm:ss}");

                        // Set direction based on order side
                        _atoDirection = atoOrder.Side?.ToUpper() == "NB" ? "LONG" : "SHORT";
                        Logger.Info($"[ATO Bot]    Direction:    {_atoDirection}\n");
                    }

                    return; // Exit - không cần check thêm
                }

                Logger.Info($"[ATO Bot] ℹ️  No pending ATO order found");

                // ═══════════════════════════════════════════════════════
                // STEP 2: CHECK ACTIVE POSITION
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ATO Bot] 🔍 Step 2: Checking active position...");

                await GetCurrentDealAsync();

                if (_currentDeal != null)
                {
                    Logger.Success($"[ATO Bot] ✅ Found existing active position!");
                    Logger.Info($"[ATO Bot] ℹ️  Will not place new ATO order");

                    _atoOrderPlaced = true;
                    _atoPrice = _currentDeal.BreakEvenPrice;

                    // Log position details
                    Logger.Info($"[ATO Bot] 📊 Active Position Details:");
                    Logger.Info($"[ATO Bot]    Symbol:       {_currentDeal.Symbol}");
                    Logger.Info($"[ATO Bot]    Entry Price:  {_currentDeal.BreakEvenPrice:F2}");
                    Logger.Info($"[ATO Bot]    Volume:       {_currentDeal.OpenQuantity}");

                    // Determine direction from position
                    // Giả sử Volume > 0 = LONG, Volume < 0 = SHORT
                    if (_currentDeal.Side.ToUpper() == "NB")
                    {
                        _atoDirection = "LONG";
                        _hasLongPosition = true;
                        _hasShortPosition = false;
                    }
                    else if (_currentDeal.Side.ToUpper() == "NS")
                    {
                        _atoDirection = "SHORT";
                        _hasShortPosition = true;
                        _hasLongPosition = false;
                    }

                    Logger.Info($"[ATO Bot]    Direction:    {_atoDirection}");

                    // ✅ Check if need to place TP order now
                    if (currentTime >= tpTime && !_tpOrderPlaced)
                    {
                        Logger.Warning($"[ATO Bot] ⚠️  TP time already passed, placing TP order now...");
                        await PlaceTPOrderAsync();
                    }
                    else
                    {
                        Logger.Info($"[ATO Bot] ℹ️  Will place TP order at {tpTime:hh\\:mm\\:ss}\n");
                    }

                    return; // Exit - đã có position
                }

                Logger.Info($"[ATO Bot] ℹ️  No active position found");

                // ═══════════════════════════════════════════════════════
                // STEP 3: NO ORDER & NO POSITION → CHECK TIME
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ATO Bot] 🔍 Step 3: Checking current time...");
                Logger.Info($"[ATO Bot]    Current time:  {currentTime:hh\\:mm\\:ss}");
                Logger.Info($"[ATO Bot]    ATO time:      {atoTime:hh\\:mm\\:ss}");
                Logger.Info($"[ATO Bot]    TP time:       {tpTime:hh\\:mm\\:ss}");

                // ✅ Case 1: Trong khoảng ATO time → TP time
                if (currentTime >= atoTime && currentTime < tpTime)
                {
                    Logger.Warning($"[ATO Bot] ⚠️  Bot restarted after ATO time!");
                    Logger.Warning($"[ATO Bot] ⚠️  No ATO order found → Placing ATO order now...");

                    await PlaceATOOrderAsync();
                }
                // Case 2: Chưa tới ATO time
                else if (currentTime < atoTime)
                {
                    Logger.Info($"[ATO Bot] ℹ️  Before ATO time");
                    Logger.Info($"[ATO Bot] ℹ️  Will place ATO order at {atoTime:hh\\:mm\\:ss}");
                }
                // Case 3: Đã qua TP time
                else
                {
                    Logger.Warning($"[ATO Bot] ⚠️  After TP time");
                    Logger.Warning($"[ATO Bot] ⚠️  Too late for today, waiting for tomorrow");
                }

                Logger.Info($"[ATO Bot] ═══════════════════════════════════════\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ATO Bot] ❌ Error checking ATO state: {ex.Message}");
            }
        }

    }
}
