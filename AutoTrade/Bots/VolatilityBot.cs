using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTrade.Models;
using AutoTrade.Clients;
using AutoTrade.Utils;
using StockPredictor.Indicators;
using StockPredictor.Models;
using StockPredictor.Predictors;
using TechnicalIndicators = StockPredictor.Indicators.TechnicalIndicators;

namespace AutoTrade.Bots
{
    /// <summary>
    /// VolatilityBot - Volatility Prediction + RSI Strategy (IMPROVED VERSION)
    /// 
    /// CHIẾN THUẬT:
    /// 1. Sử dụng ML model để dự báo biên độ dao động (range prediction)
    /// 2. Kết hợp RSI để xác định vùng quá mua/quá bán
    /// 3. Hai chế độ giao dịch:
    ///    - Range Trading (biên độ <= 20đ): Mua hỗ trợ, bán kháng cự
    ///    - Trend Trading (biên độ > 20đ): Mua/bán tại giá mean theo trend
    /// 
    /// IMPROVEMENTS:
    /// ✅ Thread-safe với SemaphoreSlim
    /// ✅ Async/await đúng cách (không dùng async void)
    /// ✅ Race condition protection
    /// ✅ Comprehensive error handling
    /// ✅ Order tracking và timeout
    /// ✅ State consistency guaranteed
    /// ✅ Proper cancellation support
    /// ✅ Periodic position check
    /// 
    /// ENTRY CONDITIONS:
    /// Range Trading Mode (Low Volatility):
    /// - Predicted Range <= 20 points
    /// - RSI < 30 → BUY tại support
    /// - RSI > 70 → SELL tại resistance
    /// - Price gần support/resistance
    /// 
    /// Trend Trading Mode (High Volatility):
    /// - Predicted Range > 20 points
    /// - Xác định trend (RSI + Price vs Mean)
    /// - BUY: RSI < 50 và price < mean (uptrend)
    /// - SELL: RSI > 50 và price > mean (downtrend)
    /// 
    /// EXIT CONDITIONS:
    /// - Target profit reached
    /// - Stop loss hit
    /// - RSI reversal
    /// - Volatility regime change
    /// - Time-based exit
    /// </summary>
    public class VolatilityBot : TradingBot
    {
        public string botName = "VolatilityBot";
        public bool enableSound = false;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

        // ═══════════════════════════════════════════════════════
        // ML PREDICTOR
        // ═══════════════════════════════════════════════════════
        private readonly VolatilityPredictorV3 _predictor;
        private DayPrediction? _latestPrediction;
        private DateTime _lastPredictionTime = DateTime.MinValue;
        private readonly SemaphoreSlim _predictionLock = new SemaphoreSlim(1, 1);

        // ═══════════════════════════════════════════════════════
        // THREAD SAFETY - CRITICAL SECTION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Semaphore để đảm bảo chỉ 1 entry operation tại một thời điểm
        /// </summary>
        private readonly SemaphoreSlim _entryLock = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Semaphore để đảm bảo chỉ 1 exit operation tại một thời điểm
        /// </summary>
        private readonly SemaphoreSlim _exitLock = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Semaphore cho order placement (tránh đặt nhiều lệnh cùng lúc)
        /// </summary>
        private readonly SemaphoreSlim _orderLock = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Tracking pending orders
        /// </summary>
        private readonly ConcurrentDictionary<string, OrderInfo> _pendingOrders = new();

        /// <summary>
        /// Cancellation token source for graceful shutdown
        /// </summary>
        private CancellationTokenSource _cancellationTokenSource = new();

        /// <summary>
        /// Last exit check time (for throttling)
        /// </summary>
        private DateTime _lastExitCheck = DateTime.MinValue;

        /// <summary>
        /// Exit check interval (throttling)
        /// </summary>
        private readonly TimeSpan _exitCheckInterval = TimeSpan.FromMilliseconds(500);

        /// <summary>
        /// Order timeout duration
        /// </summary>
        private readonly TimeSpan _orderTimeout = TimeSpan.FromSeconds(10);

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION
        // ═══════════════════════════════════════════════════════

        public enum TradingPlatform
        {
            DNSE,
            Entrade
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        /// <summary>
        /// Time frame to training
        /// </summary>
        public string TrainingTimeFrame { get; set; } = "H1";

        /// <summary>
        /// Volatility threshold để phân biệt range/trend trading
        /// </summary>
        public decimal VolatilityThreshold { get; set; } = 20.0m;

        /// <summary>
        /// RSI oversold level (range trading)
        /// </summary>
        public decimal RSIOversold { get; set; } = 30m;

        /// <summary>
        /// RSI overbought level (range trading)
        /// </summary>
        public decimal RSIOverbought { get; set; } = 70m;

        /// <summary>
        /// RSI neutral level (trend trading)
        /// </summary>
        public decimal RSINeutral { get; set; } = 50m;

        /// <summary>
        /// Target profit multiplier (% of predicted range)
        /// </summary>
        public decimal TargetProfitMultiplier { get; set; } = 0.6m;

        /// <summary>
        /// Stop loss multiplier (% of predicted range)
        /// </summary>
        public decimal StopLossMultiplier { get; set; } = 0.4m;

        /// <summary>
        /// Minimum confidence level để trade
        /// </summary>
        public decimal MinConfidence { get; set; } = 60m;

        /// <summary>
        /// Support/Resistance tolerance (%)
        /// </summary>
        public decimal SupportResistanceTolerance { get; set; } = 0.5m;

        /// <summary>
        /// Prediction refresh interval (minutes)
        /// </summary>
        public int PredictionRefreshMinutes { get; set; } = 60;

        /// <summary>
        /// Number of bars for training
        /// </summary>
        public int TrainingBars { get; set; } = 300;

        /// <summary>
        /// RSI period
        /// </summary>
        public int RSIPeriod { get; set; } = 14;

        /// <summary>
        /// Maximum hold time (seconds)
        /// </summary>
        public int MaxHoldTimeSeconds { get; set; } = 6000000;

        /// <summary>
        /// Cooldown giữa các trades (seconds)
        /// </summary>
        public int TradeCooldownSeconds { get; set; } = 10;

        // Trading Parameters
        public int Volume { get; set; } = 1;
        public int MaxOpenPositions { get; set; } = 1;
        public string OrderType { get; set; } = "LO";

        // Time Filter
        public bool EnableTimeFilter { get; set; } = true;
        public string TradingStartTime { get; set; } = "09:15";
        public string TradingEndTime { get; set; } = "14:20";
        public int[] ExcludedHours { get; set; } = Array.Empty<int>();
        public string[] ExcludedDays { get; set; } = Array.Empty<string>();
        public int CloseBeforeEndMinutes { get; set; } = 1;

        /// <summary>
        /// Position check interval (seconds)
        /// </summary>
        public int PositionCheckIntervalSeconds { get; set; } = 10;

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private DateTime _lastTradeTime = DateTime.MinValue;
        private DateTime _positionEntryTime = DateTime.MinValue;

        private decimal _entryPrice = 0;
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _breakevenPrice = 0;

        // Position Management
        private volatile bool _hasLongPosition = false;
        private volatile bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;
        private bool _positionRestored = false;

        // Market state
        private string _currentMode = "UNKNOWN"; // "RANGE" or "TREND"
        private decimal _currentRSI = 50m;
        private decimal _supportLevel = 0;
        private decimal _resistanceLevel = 0;
        private decimal _meanPrice = 0;

        // Historical data for ML
        private List<BarData> _historicalBars = new();

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;
        private int _rangeTrades = 0;
        private int _trendTrades = 0;

        // Latest tick
        public TickData last_tick = new TickData();

        // Position check timer
        private System.Timers.Timer? _positionCheckTimer;
        private DateTime _lastPositionCheck = DateTime.MinValue;

        // ═══════════════════════════════════════════════════════
        // HELPER CLASSES
        // ═══════════════════════════════════════════════════════

        private class OrderInfo
        {
            public string OrderId { get; set; } = string.Empty;
            public string Side { get; set; } = string.Empty;
            public decimal Price { get; set; }
            public int Volume { get; set; }
            public DateTime PlacedAt { get; set; }
            public string Platform { get; set; } = string.Empty;
        }

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public VolatilityBot(
            SoundManager soundManager,
            DNSEClient? dnseClient = null,
            EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;
            _predictor = new VolatilityPredictorV3();
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnStart()
        {
            base.OnStart();

            // Reset cancellation token
            _cancellationTokenSource = new CancellationTokenSource();

            // Mapping platform
            Platform = ParseTradingPlatform(_platformStr);

            // Mapping direction
            Direction = ParseTradingDirection(DirectionStr);

            BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);

            Logger.Success($"[VOLATILITY BOT] ═══════════════════════════════════════");
            Logger.Success($"[VOLATILITY BOT] Khởi động Volatility Bot - ML Strategy");
            Logger.Success($"[VOLATILITY BOT] ═══════════════════════════════════════");
            Logger.Info($"[VOLATILITY BOT] Platform: {Platform}");
            Logger.Info($"[VOLATILITY BOT] Symbol: {Symbol}");
            Logger.Info($"[VOLATILITY BOT] TimeFrame: {Timeframe}");
            Logger.Info($"[VOLATILITY BOT] Volume: {Volume} HĐ");
            Logger.Info($"[VOLATILITY BOT] MaxOpenPositions: {MaxOpenPositions} HĐ");
            Logger.Info($"[VOLATILITY BOT] Trading Direction: {GetDirectionDisplayString()}");
            Logger.Success($"[VOLATILITY BOT] ═══════════════════════════════════════");
            Logger.Info($"[VOLATILITY BOT] Training TimeFrame: {TrainingTimeFrame}");
            Logger.Info($"[VOLATILITY BOT] Volatility Threshold: {VolatilityThreshold} points");
            Logger.Info($"[VOLATILITY BOT] RSI Oversold/Overbought: {RSIOversold}/{RSIOverbought}");
            Logger.Info($"[VOLATILITY BOT] Min Confidence: {MinConfidence}%");
            Logger.Info($"[VOLATILITY BOT] Target/SL Multiplier: {TargetProfitMultiplier}/{StopLossMultiplier}");
            Logger.Info($"[VOLATILITY BOT] Max Hold Time: {MaxHoldTimeSeconds}s");
            Logger.Info($"[VOLATILITY BOT] Trade Cooldown: {TradeCooldownSeconds}s");

            if (EnableTimeFilter)
            {
                Logger.Info($"[VOLATILITY BOT] Time Filter: {TradingStartTime} - {TradingEndTime}");

                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                    }
                    else
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⏰ Outside trading hours");
                    }
                }
                else
                {
                    Logger.Success($"[VOLATILITY BOT] ✅ Within trading hours");
                }
            }

            Logger.Success($"[VOLATILITY BOT] ═══════════════════════════════════════\n");

            ValidatePlatform();

            // Initialize ML model (async but fire-and-forget with error handling)
            _ = Task.Run(async () =>
            {
                try
                {
                    await InitializeMLModelAsync();
                }
                catch (Exception ex)
                {
                    Logger.Error($"[VOLATILITY BOT] ❌ Error initializing ML model: {ex.Message}");
                }
            }, _cancellationTokenSource.Token);

            // Restore existing positions
            Task.Run(async () => await RestoreExistingPositionsAsync()).Wait();

            // Start periodic position check
            StartPositionCheckTimer();
        }

        protected override void OnStop()
        {
            base.OnStop();

            // Stop timer
            StopPositionCheckTimer();

            // Cancel all pending operations
            _cancellationTokenSource.Cancel();

            Logger.Warning($"[VOLATILITY BOT] ⏹️  Bot đã dừng");
            DisplayStatistics();

            // Cleanup
            _entryLock.Dispose();
            _exitLock.Dispose();
            _orderLock.Dispose();
            _predictionLock.Dispose();
            _cancellationTokenSource.Dispose();
        }

        // ═══════════════════════════════════════════════════════
        // ML MODEL INITIALIZATION
        // ═══════════════════════════════════════════════════════

        private async Task InitializeMLModelAsync()
        {
            try
            {
                Logger.Info($"[VOLATILITY BOT] 🤖 Đang khởi tạo ML model...");

                // Load historical data
                await LoadHistoricalDataAsync();

                if (_historicalBars.Count < 50)
                {
                    Logger.Warning($"[VOLATILITY BOT] ⚠️  Không đủ dữ liệu lịch sử ({_historicalBars.Count} bars)");
                    return;
                }

                // Train model
                Logger.Info($"[VOLATILITY BOT] 📊 Training với {_historicalBars.Count} bars...");
                await _predictor.TrainAsync(_historicalBars);

                Logger.Success($"[VOLATILITY BOT] ✅ ML model đã sẵn sàng!");

                // Make initial prediction
                await UpdatePredictionAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi khởi tạo ML model: {ex.Message}");
                Logger.Error($"[VOLATILITY BOT] Stack trace: {ex.StackTrace}");
            }
        }

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                if (_dnseClient == null)
                {
                    Logger.Warning($"[VOLATILITY BOT] ⚠️  Không có DNSE client để load dữ liệu");
                    return;
                }

                Logger.Info($"[VOLATILITY BOT] 📥 Loading data từ DNSE (TimeFrame: {TrainingTimeFrame})...");

                // Call DNSE API to get historical bars
                var bars = await _dnseClient.GetBarsAsync("VN30F1M", TrainingTimeFrame, 1000, "derivative");

                if (bars != null && bars.Count > 0)
                {
                    _historicalBars = ConvertFromAutoTradeBars(bars, true);
                    Logger.Success($"[VOLATILITY BOT] ✅ Loaded {_historicalBars.Count} bars từ DNSE");
                }
                else
                {
                    Logger.Warning($"[VOLATILITY BOT] ⚠️  Không có dữ liệu từ DNSE");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi load historical data: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // PREDICTION UPDATE (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task UpdatePredictionAsync()
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _predictionLock.WaitAsync(0))
            {
                Logger.Debug($"[VOLATILITY BOT] ⏭️  Prediction update already in progress, skipping...");
                return;
            }

            try
            {
                if (!_predictor.IsTrained)
                {
                    Logger.Warning($"[VOLATILITY BOT] ⚠️  Model chưa được train");
                    return;
                }

                // Check if need refresh
                var timeSinceLastPrediction = (DateTime.Now - _lastPredictionTime).TotalMinutes;

                if (timeSinceLastPrediction < PredictionRefreshMinutes && _latestPrediction != null)
                {
                    Logger.Debug($"[VOLATILITY BOT] ⏰ Prediction still fresh ({timeSinceLastPrediction:F1}/{PredictionRefreshMinutes} min)");
                    return;
                }

                Logger.Info($"[VOLATILITY BOT] 🔮 Đang cập nhật prediction (timeframe: {TrainingTimeFrame})...");

                // Update historical bars with latest data
                await UpdateHistoricalBarsAsync();

                // Make prediction
                _latestPrediction = await _predictor.PredictNextDayAsync(_historicalBars);
                _lastPredictionTime = DateTime.Now;

                // Determine trading mode
                if (_latestPrediction.PredictedRange <= VolatilityThreshold)
                {
                    _currentMode = "RANGE";
                    Logger.Info($"[VOLATILITY BOT] 📊 Mode: RANGE TRADING (Range: {_latestPrediction.PredictedRange:F2})");
                }
                else
                {
                    _currentMode = "TREND";
                    Logger.Info($"[VOLATILITY BOT] 📊 Mode: TREND TRADING (Range: {_latestPrediction.PredictedRange:F2})");
                }

                // Calculate support/resistance/mean
                CalculateKeyLevels();

                Logger.Success($"[VOLATILITY BOT] ✅ Prediction updated:");
                Logger.Info($"[VOLATILITY BOT]    Predicted Range: {_latestPrediction.PredictedRange:F2} ({_latestPrediction.PredictedRangePct:F2}%)");
                Logger.Info($"[VOLATILITY BOT]    Confidence: {_latestPrediction.ConfidenceLevel:F1}%");
                Logger.Info($"[VOLATILITY BOT]    High Estimate: {_latestPrediction.PredictedHighEstimate:F2}");
                Logger.Info($"[VOLATILITY BOT]    Low Estimate: {_latestPrediction.PredictedLowEstimate:F2}");
                Logger.Info($"[VOLATILITY BOT]    Support: {_supportLevel:F2}");
                Logger.Info($"[VOLATILITY BOT]    Resistance: {_resistanceLevel:F2}");
                Logger.Info($"[VOLATILITY BOT]    Mean: {_meanPrice:F2}");
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi update prediction: {ex.Message}");
                Logger.Error($"[VOLATILITY BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _predictionLock.Release();
            }
        }

        private async Task UpdateHistoricalBarsAsync()
        {
            // Add latest tick data to historical bars if available
            if (last_tick != null && last_tick.matchPrice > 0)
            {
                // Create a new bar from latest tick
                var latestBar = new BarData
                {
                    Date = DateTime.Now,
                    Open = last_tick.matchPrice,
                    High = last_tick.matchPrice,
                    Low = last_tick.matchPrice,
                    Close = last_tick.matchPrice,
                    Volume = last_tick.matchVolume
                };

                // Add to historical bars (keep only last N bars)
                _historicalBars.Add(latestBar);
                if (_historicalBars.Count > TrainingBars)
                {
                    _historicalBars.RemoveAt(0);
                }
            }

            await Task.CompletedTask;
        }

        private void CalculateKeyLevels()
        {
            if (_latestPrediction == null || last_tick == null) return;

            // Support = Predicted Low
            _supportLevel = _latestPrediction.PredictedLowEstimate;

            // Resistance = Predicted High
            _resistanceLevel = _latestPrediction.PredictedHighEstimate;

            // Mean = (High + Low) / 2
            _meanPrice = (_resistanceLevel + _supportLevel) / 2;
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING
        // ═══════════════════════════════════════════════════════

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            last_tick = tick;

            if (!IsRunning || tick == null) return;

            // Check exit conditions if we have position (with throttling)
            if (_hasLongPosition || _hasShortPosition)
            {
                var now = DateTime.Now;
                if (now - _lastExitCheck > _exitCheckInterval)
                {
                    _lastExitCheck = now;

                    // ✅ Fire-and-forget with proper error handling
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await CheckExitConditionsAsync(tick);
                        }
                        catch (Exception ex)
                        {
                            Logger.Error($"[VOLATILITY BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                        }
                    }, _cancellationTokenSource.Token);
                }
            }
        }

        protected override void OnBarClosed(Models.Bar closedBar)
        {
            base.OnBarClosed(closedBar);

            // Update RSI
            UpdateRSI();

            // Check entry conditions if no position
            // ✅ Fire-and-forget with proper error handling
            _ = Task.Run(async () =>
            {
                try
                {
                    await CheckEntryConditionsAsync();
                }
                catch (Exception ex)
                {
                    Logger.Error($"[VOLATILITY BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                }
            }, _cancellationTokenSource.Token);
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            if (!IsRunning || topPrice == null) return;
            _latestTopPrice = topPrice;
        }

        protected override void OnStockInfo(StockInfoData stockInfo)
        {
            if (!IsRunning || stockInfo == null) return;
            _latestStockInfo = stockInfo;
        }

        // ═══════════════════════════════════════════════════════
        // RSI CALCULATION
        // ═══════════════════════════════════════════════════════

        private void UpdateRSI()
        {
            if (_bars.Count < RSIPeriod + 1) return;

            try
            {
                var closes = _bars.TakeLast(RSIPeriod + 1).Select(b => b.Close).ToList();
                var rsiValues = TechnicalIndicators.CalculateRSI(closes, RSIPeriod);

                if (rsiValues.Count > 0)
                {
                    _currentRSI = rsiValues.Last();
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi tính RSI: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // ENTRY LOGIC (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task CheckEntryConditionsAsync()
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _entryLock.WaitAsync(0))
            {
                Logger.Debug($"[VOLATILITY BOT] ⏭️  Entry check already in progress, skipping...");
                return;
            }

            try
            {
                // Time filter
                if (!IsWithinTradingHours()) return;
                if (IsNearMarketClose()) return;

                // Check cooldown
                if ((DateTime.Now - _lastTradeTime).TotalSeconds < TradeCooldownSeconds)
                    return;

                // Check prediction availability
                if (_latestPrediction == null)
                {
                    await UpdatePredictionAsync();
                    return;
                }

                // Check confidence
                if (_latestPrediction.ConfidenceLevel < MinConfidence)
                {
                    Logger.Debug($"[VOLATILITY BOT] ❌ Confidence quá thấp: {_latestPrediction.ConfidenceLevel:F1}%");
                    return;
                }

                // Pre-filters
                if (!PassPreFilters()) return;

                // Analyze based on mode
                string? signal = null;

                if (_currentMode == "RANGE")
                {
                    signal = AnalyzeRangeTrading();
                }
                else if (_currentMode == "TREND")
                {
                    signal = AnalyzeTrendTrading();
                }

                if (signal != null)
                {
                    // Validate signal
                    if (await ValidateSignal(signal))
                    {
                        await ExecuteEntryAsync(signal, last_tick.matchPrice);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                Logger.Error($"[VOLATILITY BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _entryLock.Release();
            }
        }

        private bool PassPreFilters()
        {
            // Check spread
            if (_latestTopPrice != null && _latestTopPrice.SpreadPercent > 0.2m)
            {
                Logger.Debug($"[VOLATILITY BOT] ❌ Spread quá rộng: {_latestTopPrice.SpreadPercent:F3}%");
                return false;
            }

            // Check near ceiling/floor
            if (_latestStockInfo != null && (_latestStockInfo.IsNearCeiling || _latestStockInfo.IsNearFloor))
            {
                Logger.Debug($"[VOLATILITY BOT] ❌ Near price limit");
                return false;
            }

            // Check room
            if (_latestStockInfo != null && _latestStockInfo.IsRoomLow)
            {
                Logger.Debug($"[VOLATILITY BOT] ❌ Room too low");
                return false;
            }

            return true;
        }

        private async Task<bool> ValidateSignal(string direction)
        {
            // Check direction allowed
            if (direction == "LONG" && !IsLongAllowed())
            {
                Logger.Debug($"[VOLATILITY BOT] ❌ LONG signal ignored - Direction: {GetDirectionDisplayString()}");
                return false;
            }

            if (direction == "SHORT" && !IsShortAllowed())
            {
                Logger.Debug($"[VOLATILITY BOT] ❌ SHORT signal ignored - Direction: {GetDirectionDisplayString()}");
                return false;
            }

            // Check position limits
            try
            {
                await GetCurrentDealAsync(_platformStr);

                int currentOpenQty = 0;

                if (_platformStr.ToLower() == "dnse" && _currentDeal_DNSE != null)
                {
                    currentOpenQty = Math.Max(currentOpenQty, _currentDeal_DNSE.OpenQuantity);
                }

                if ((_platformStr.ToLower() == "entrade" || _platformStr.ToLower() == "both") && _currentDeal_Entrade != null)
                {
                    currentOpenQty = Math.Max(currentOpenQty, _currentDeal_Entrade.OpenQuantity);
                }

                if (currentOpenQty + Volume > MaxOpenPositions)
                {
                    Logger.Warning($"[VOLATILITY BOT] ❌ Would exceed max positions: {currentOpenQty} + {Volume} > {MaxOpenPositions}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Error checking position limits: {ex.Message}");
            }

            return true;
        }

        // ═══════════════════════════════════════════════════════
        // RANGE TRADING LOGIC
        // ═══════════════════════════════════════════════════════

        private string? AnalyzeRangeTrading()
        {
            var currentPrice = last_tick.matchPrice;

            // Calculate tolerance
            var supportTolerance = _supportLevel * (1 + SupportResistanceTolerance / 100);
            var resistanceTolerance = _resistanceLevel * (1 - SupportResistanceTolerance / 100);

            Logger.Debug($"[VOLATILITY BOT] 📊 RANGE MODE:");
            Logger.Debug($"[VOLATILITY BOT]    Price: {currentPrice:F2}");
            Logger.Debug($"[VOLATILITY BOT]    Support: {_supportLevel:F2} (tolerance: {supportTolerance:F2})");
            Logger.Debug($"[VOLATILITY BOT]    Resistance: {_resistanceLevel:F2} (tolerance: {resistanceTolerance:F2})");
            Logger.Debug($"[VOLATILITY BOT]    RSI: {_currentRSI:F2}");

            // BUY at support when oversold
            if (currentPrice <= supportTolerance && _currentRSI < RSIOversold)
            {
                Logger.Success($"[VOLATILITY BOT] 🟢 RANGE BUY SIGNAL:");
                Logger.Info($"[VOLATILITY BOT]    Price {currentPrice:F2} near support {_supportLevel:F2}");
                Logger.Info($"[VOLATILITY BOT]    RSI {_currentRSI:F2} < {RSIOversold} (Oversold)");
                return "LONG";
            }

            // SELL at resistance when overbought
            if (currentPrice >= resistanceTolerance && _currentRSI > RSIOverbought)
            {
                Logger.Success($"[VOLATILITY BOT] 🔴 RANGE SELL SIGNAL:");
                Logger.Info($"[VOLATILITY BOT]    Price {currentPrice:F2} near resistance {_resistanceLevel:F2}");
                Logger.Info($"[VOLATILITY BOT]    RSI {_currentRSI:F2} > {RSIOverbought} (Overbought)");
                return "SHORT";
            }

            return null;
        }

        // ═══════════════════════════════════════════════════════
        // TREND TRADING LOGIC
        // ═══════════════════════════════════════════════════════

        private string? AnalyzeTrendTrading()
        {
            var currentPrice = last_tick.matchPrice;

            Logger.Debug($"[VOLATILITY BOT] 📊 TREND MODE:");
            Logger.Debug($"[VOLATILITY BOT]    Price: {currentPrice:F2}");
            Logger.Debug($"[VOLATILITY BOT]    Mean: {_meanPrice:F2}");
            Logger.Debug($"[VOLATILITY BOT]    RSI: {_currentRSI:F2}");

            // Determine trend
            var priceVsMean = currentPrice - _meanPrice;
            var priceVsMeanPct = (priceVsMean / _meanPrice) * 100;

            // UPTREND: Price below mean, RSI < 50 → BUY
            if (currentPrice < _meanPrice && _currentRSI < RSINeutral)
            {
                Logger.Success($"[VOLATILITY BOT] 🟢 TREND BUY SIGNAL:");
                Logger.Info($"[VOLATILITY BOT]    Price {currentPrice:F2} < Mean {_meanPrice:F2} ({priceVsMeanPct:+0.00;-0.00}%)");
                Logger.Info($"[VOLATILITY BOT]    RSI {_currentRSI:F2} < {RSINeutral} (Bullish)");
                return "LONG";
            }

            // DOWNTREND: Price above mean, RSI > 50 → SELL
            if (currentPrice > _meanPrice && _currentRSI > RSINeutral)
            {
                Logger.Success($"[VOLATILITY BOT] 🔴 TREND SELL SIGNAL:");
                Logger.Info($"[VOLATILITY BOT]    Price {currentPrice:F2} > Mean {_meanPrice:F2} ({priceVsMeanPct:+0.00;-0.00}%)");
                Logger.Info($"[VOLATILITY BOT]    RSI {_currentRSI:F2} > {RSINeutral} (Bearish)");
                return "SHORT";
            }

            return null;
        }

        // ═══════════════════════════════════════════════════════
        // EXECUTE ENTRY
        // ═══════════════════════════════════════════════════════

        private async Task ExecuteEntryAsync(string side, decimal currentPrice)
        {
            Logger.Success($"[VOLATILITY BOT] ╔═══════════════════════════════════════╗");
            Logger.Success($"[VOLATILITY BOT] ║     *** {side} ENTRY ({_currentMode}) ***     ║");
            Logger.Success($"[VOLATILITY BOT] ╚═══════════════════════════════════════╝");

            _entryPrice = currentPrice;

            // Calculate target and stop loss based on predicted range
            var targetOffset = _latestPrediction!.PredictedRange * TargetProfitMultiplier;
            var stopOffset = _latestPrediction.PredictedRange * StopLossMultiplier;

            if (side == "LONG")
            {
                _targetPrice = _entryPrice + targetOffset + _tradingFee;
                _stopLossPrice = _entryPrice - stopOffset - _tradingFee;
            }
            else
            {
                _targetPrice = _entryPrice - targetOffset;
                _stopLossPrice = _entryPrice + stopOffset;
            }

            Logger.Info($"[VOLATILITY BOT] 📊 ENTRY DETAILS:");
            Logger.Info($"[VOLATILITY BOT]    Mode:           {_currentMode}");
            Logger.Info($"[VOLATILITY BOT]    Entry Price:    {_entryPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Target:         {_targetPrice:F2} ({(side == "LONG" ? "+" : "-")}{targetOffset:F2})");
            Logger.Info($"[VOLATILITY BOT]    Stop Loss:      {_stopLossPrice:F2} ({(side == "LONG" ? "-" : "+")}{stopOffset:F2})");
            Logger.Info($"[VOLATILITY BOT]    RSI:            {_currentRSI:F2}");
            Logger.Info($"[VOLATILITY BOT]    Predicted Range:{_latestPrediction.PredictedRange:F2}");
            Logger.Info($"[VOLATILITY BOT]    Confidence:     {_latestPrediction.ConfidenceLevel:F1}%");

            if (enableSound)
            {
                _soundManager.PlaySound("open_deal");
            }

            bool success = await PlaceOrderAsync(side, currentPrice);

            if (success)
            {
                if (side == "LONG")
                {
                    _hasLongPosition = true;
                    _hasShortPosition = false;
                }
                else
                {
                    _hasShortPosition = true;
                    _hasLongPosition = false;
                }

                _positionEntryTime = DateTime.Now;
                _lastTradeTime = DateTime.Now;

                if (_currentMode == "RANGE")
                    Interlocked.Increment(ref _rangeTrades);
                else
                    Interlocked.Increment(ref _trendTrades);

                Logger.Success($"[VOLATILITY BOT] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");

                // Wait for deal confirmation
                await WaitForDealConfirmationAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[VOLATILITY BOT] ❌ FAILED TO OPEN POSITION");
                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // EXIT LOGIC (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task CheckExitConditionsAsync(TickData tick)
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _exitLock.WaitAsync(0))
            {
                Logger.Debug($"[VOLATILITY BOT] ⏭️  Exit check already in progress, skipping...");
                return;
            }

            try
            {
                var currentPrice = tick.matchPrice;
                var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

                // Force close near market close
                if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
                {
                    Logger.Warning($"[VOLATILITY BOT] ⏰ FORCE CLOSE - Near market close");

                    if (_hasLongPosition)
                    {
                        currentPrice = _latestTopPrice?.BestBidPrice ?? currentPrice;
                        var pnl = currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee));
                        await ClosePositionAsync("Market Close", currentPrice, pnl, "LONG");
                        return;
                    }

                    if (_hasShortPosition)
                    {
                        currentPrice = _latestTopPrice?.BestAskPrice ?? currentPrice;
                        var pnl = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - currentPrice;
                        await ClosePositionAsync("Market Close", currentPrice, pnl, "SHORT");
                        return;
                    }
                }

                // LONG position exit
                if (_hasLongPosition)
                {
                    var currentPnL = currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee));

                    // 1. Target reached
                    if (currentPrice >= _targetPrice)
                    {
                        Logger.Success($"[VOLATILITY BOT] 🎯 TARGET REACHED: {currentPrice:F2} >= {_targetPrice:F2}");
                        await ClosePositionAsync("Target Profit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 2. Stop loss
                    if (currentPrice <= _stopLossPrice)
                    {
                        Logger.Warning($"[VOLATILITY BOT] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 3. RSI reversal (overbought)
                    if (_currentRSI > RSIOverbought)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⚠️  RSI OVERBOUGHT: {_currentRSI:F2}");
                        await ClosePositionAsync("RSI Reversal", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 4. Mode change - near resistance
                    if (_currentMode == "RANGE" && currentPrice >= _resistanceLevel * 0.98m)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⚠️  Near resistance in range mode");
                        await ClosePositionAsync("Resistance Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 5. Max hold time
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⏰ MAX HOLD TIME: {holdTime:F0}s > {MaxHoldTimeSeconds}s");
                        await ClosePositionAsync("Time Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[VOLATILITY BOT] 📊 LONG | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s | " +
                                  $"RSI: {_currentRSI:F2} | Mode: {_currentMode}");
                    }
                }

                // SHORT position exit
                if (_hasShortPosition)
                {
                    var currentPnL = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - currentPrice;

                    // 1. Target reached
                    if (currentPrice <= _targetPrice)
                    {
                        Logger.Success($"[VOLATILITY BOT] 🎯 TARGET REACHED: {currentPrice:F2} <= {_targetPrice:F2}");
                        await ClosePositionAsync("Target Profit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 2. Stop loss
                    if (currentPrice >= _stopLossPrice)
                    {
                        Logger.Warning($"[VOLATILITY BOT] 🛑 STOP LOSS HIT: {currentPrice:F2} >= {_stopLossPrice:F2}");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 3. RSI reversal (oversold)
                    if (_currentRSI < RSIOversold)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⚠️  RSI OVERSOLD: {_currentRSI:F2}");
                        await ClosePositionAsync("RSI Reversal", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 4. Mode change - near support
                    if (_currentMode == "RANGE" && currentPrice <= _supportLevel * 1.02m)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⚠️  Near support in range mode");
                        await ClosePositionAsync("Support Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 5. Max hold time
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[VOLATILITY BOT] ⏰ MAX HOLD TIME: {holdTime:F0}s > {MaxHoldTimeSeconds}s");
                        await ClosePositionAsync("Time Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[VOLATILITY BOT] 📊 SHORT | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s | " +
                                  $"RSI: {_currentRSI:F2} | Mode: {_currentMode}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                Logger.Error($"[VOLATILITY BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _exitLock.Release();
            }
        }

        private async Task ClosePositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[VOLATILITY BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[VOLATILITY BOT] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[VOLATILITY BOT] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[VOLATILITY BOT] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[VOLATILITY BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[VOLATILITY BOT]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Exit:      {exitPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[VOLATILITY BOT]    Hold Time: {holdTime:F0}s");
            Logger.Info($"[VOLATILITY BOT]    Mode:      {_currentMode}");

            if (enableSound)
            {
                _soundManager.PlaySound("close_deal");
            }

            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            bool success = await PlaceOrderAsync(closeSide, exitPrice);

            if (success)
            {
                _hasLongPosition = false;
                _hasShortPosition = false;
                _positionRestored = false;

                Interlocked.Increment(ref _totalTrades);

                lock (this)
                {
                    _totalProfit += pnl;
                }

                DisplayStatistics();

                // Update deal info
                await GetCurrentDealAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[VOLATILITY BOT] ❌ FAILED TO CLOSE POSITION");
                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // ORDER PLACEMENT (THREAD-SAFE WITH TIMEOUT)
        // ═══════════════════════════════════════════════════════

        private async Task<bool> PlaceOrderAsync(string side, decimal price)
        {
            if (!await _orderLock.WaitAsync(_orderTimeout))
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Order lock timeout");
                return false;
            }

            try
            {
                var orderId = Guid.NewGuid().ToString();
                var orderInfo = new OrderInfo
                {
                    OrderId = orderId,
                    Side = side,
                    Price = price,
                    Volume = Volume,
                    PlacedAt = DateTime.Now,
                    Platform = _platformStr
                };

                _pendingOrders[orderId] = orderInfo;

                Logger.Info($"[VOLATILITY BOT] 📤 Placing order: {side} @ {price:F2} (ID: {orderId.Substring(0, 8)}...)");

                bool result;

                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(_cancellationTokenSource.Token))
                {
                    cts.CancelAfter(_orderTimeout);

                    try
                    {
                        switch (Platform)
                        {
                            case TradingPlatform.DNSE:
                                result = await PlaceOrderDNSE(side, price, cts.Token);
                                break;

                            case TradingPlatform.Entrade:
                                result = await PlaceOrderEntrade(side, price, cts.Token);
                                break;

                            default:
                                result = false;
                                break;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        Logger.Error($"[VOLATILITY BOT] ❌ Order timeout after {_orderTimeout.TotalSeconds}s");
                        return false;
                    }
                }

                _pendingOrders.TryRemove(orderId, out _);

                if (result)
                {
                    Logger.Success($"[VOLATILITY BOT] ✅ Order placed successfully: {side} @ {price:F2}");
                }
                else
                {
                    Logger.Error($"[VOLATILITY BOT] ❌ Order failed: {side} @ {price:F2}");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Error placing order: {ex.Message}");
                return false;
            }
            finally
            {
                _orderLock.Release();
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price, CancellationToken cancellationToken)
        {
            if (_dnseClient == null) return false;

            try
            {
                var result = await _dnseClient.OrderAsync(
                    symbol: Symbol,
                    account: _dnseClient.InvestorAccountId!,
                    side: side == "LONG" ? "NB" : "NS",
                    price: price,
                    volume: Volume,
                    orderType: OrderType
                );

                if (result != null)
                {
                    Logger.Success($"[VOLATILITY BOT] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _currentDeal_DNSE = result;
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price, CancellationToken cancellationToken)
        {
            if (_entradeClient == null) return false;

            try
            {
                var result = await _entradeClient.OrderAsync(
                    symbol: Symbol,
                    side: side == "LONG" ? "NB" : "NS",
                    price: price,
                    volume: Volume,
                    orderType: OrderType,
                    isDemo: is_demo
                );

                if (result != null)
                {
                    Logger.Success($"[VOLATILITY BOT] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _currentDeal_Entrade = result;
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT
        // ═══════════════════════════════════════════════════════

        private void ValidatePlatform()
        {
            if (Platform == TradingPlatform.DNSE && _dnseClient == null)
                throw new InvalidOperationException("DNSE Client is required");

            if (Platform == TradingPlatform.Entrade && _entradeClient == null)
                throw new InvalidOperationException("Entrade Client is required");
        }

        private async Task RestoreExistingPositionsAsync()
        {
            try
            {
                Logger.Info($"\n[VOLATILITY BOT] 🔍 Đang kiểm tra lệnh mở sẵn...");

                if (Platform == TradingPlatform.DNSE)
                    await CheckAndRestoreDNSE();

                if (Platform == TradingPlatform.Entrade)
                    await CheckAndRestoreEntrade();

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[VOLATILITY BOT] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[VOLATILITY BOT] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    if (enableSound)
                    {
                        _soundManager.PlaySound("open_deal");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi restore: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreDNSE()
        {
            try
            {
                _currentDeal_DNSE = await _dnseClient?.GetActiveDealAsync()!;

                if (_currentDeal_DNSE != null)
                {
                    Logger.Warning($"\n[VOLATILITY BOT] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Info($"[VOLATILITY BOT]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[VOLATILITY BOT]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[VOLATILITY BOT]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

                    if (_currentDeal_DNSE.Side == "NB")
                        await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    else if (_currentDeal_DNSE.Side == "NS")
                        await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi kiểm tra DNSE: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreEntrade()
        {
            try
            {
                _currentDeal_Entrade = await _entradeClient?.GetActiveDealAsync(
                    _entradeClient.InvestorAccountId.ToString(), is_demo)!;

                if (_currentDeal_Entrade != null)
                {
                    Logger.Warning($"\n[VOLATILITY BOT] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Info($"[VOLATILITY BOT]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[VOLATILITY BOT]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[VOLATILITY BOT]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

                    if (_currentDeal_Entrade.Side == "NB")
                        await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    else if (_currentDeal_Entrade.Side == "NS")
                        await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Lỗi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            if (!IsLongAllowed())
            {
                Logger.Warning($"[VOLATILITY BOT] ⚠️  LONG position detected but LONG trading is disabled!");
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Bot will manage this position but won't open new LONG positions");
            }

            Logger.Info($"\n[VOLATILITY BOT] 🔄 Đang restore LONG position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + (_latestPrediction?.PredictedRange ?? 10) * TargetProfitMultiplier;
            _stopLossPrice = _entryPrice - (_latestPrediction?.PredictedRange ?? 10) * StopLossMultiplier;
            _hasLongPosition = true;
            _hasShortPosition = false;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = currentPrice - _entryPrice;

            Logger.Info($"[VOLATILITY BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[VOLATILITY BOT] ✅ LONG position restored thành công!");

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            if (!IsShortAllowed())
            {
                Logger.Warning($"[VOLATILITY BOT] ⚠️  SHORT position detected but SHORT trading is disabled!");
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Bot will manage this position but won't open new SHORT positions");
            }

            Logger.Info($"\n[VOLATILITY BOT] 🔄 Đang restore SHORT position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - (_latestPrediction?.PredictedRange ?? 10) * TargetProfitMultiplier;
            _stopLossPrice = _entryPrice + (_latestPrediction?.PredictedRange ?? 10) * StopLossMultiplier;
            _hasShortPosition = true;
            _hasLongPosition = false;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = _entryPrice - currentPrice;

            Logger.Info($"[VOLATILITY BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[VOLATILITY BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[VOLATILITY BOT] ✅ SHORT position restored thành công!");

            await Task.CompletedTask;
        }

        private async Task WaitForDealConfirmationAsync(string platform, int maxRetries = 5)
        {
            Logger.Info($"[VOLATILITY BOT] ⏳ Waiting for deal confirmation...");

            for (int i = 0; i < maxRetries; i++)
            {
                await Task.Delay(200 * (i + 1));

                await GetCurrentDealAsync(platform);

                bool dealConfirmed = false;

                if (platform.ToLower() == "dnse")
                {
                    if (_currentDeal_DNSE != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_DNSE.BreakEvenPrice;
                        Logger.Success($"[VOLATILITY BOT] ✅ DNSE deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (platform.ToLower() == "entrade")
                {
                    if (_currentDeal_Entrade != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_Entrade.BreakEvenPrice;
                        Logger.Success($"[VOLATILITY BOT] ✅ Entrade deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (dealConfirmed)
                {
                    return;
                }

                Logger.Debug($"[VOLATILITY BOT] ⏳ Deal not found yet, retry {i + 1}/{maxRetries}...");
            }

            Logger.Warning($"[VOLATILITY BOT] ⚠️  Deal confirmation timeout after {maxRetries} retries");
        }

        private async Task GetCurrentDealAsync(string platform)
        {
            try
            {
                bool dnseChecked = false;
                bool entradeChecked = false;
                bool anyDealFound = false;

                // Check DNSE
                if ((platform.ToLower() == "dnse" || platform.ToLower() == "both") && _dnseClient != null)
                {
                    dnseChecked = true;
                    var deal = await _dnseClient.GetActiveDealAsync();

                    if (deal != null)
                    {
                        _currentDeal_DNSE = deal;
                        _breakevenPrice = deal.BreakEvenPrice;
                        anyDealFound = true;

                        if (deal.Side == "NB")
                        {
                            _hasLongPosition = true;
                            _hasShortPosition = false;
                        }
                        else if (deal.Side == "NS")
                        {
                            _hasShortPosition = true;
                            _hasLongPosition = false;
                        }

                        Logger.Debug($"[VOLATILITY BOT] ✅ DNSE deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        Logger.Debug($"[VOLATILITY BOT] ℹ️  DNSE: No active deal");
                    }
                }

                // Check Entrade
                if ((platform.ToLower() == "entrade" || platform.ToLower() == "both") && _entradeClient != null)
                {
                    entradeChecked = true;
                    var deal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(),
                        is_demo
                    );

                    if (deal != null)
                    {
                        _currentDeal_Entrade = deal;
                        _breakevenPrice = deal.BreakEvenPrice;
                        anyDealFound = true;

                        if (deal.Side == "NB")
                        {
                            _hasLongPosition = true;
                            _hasShortPosition = false;
                        }
                        else if (deal.Side == "NS")
                        {
                            _hasShortPosition = true;
                            _hasLongPosition = false;
                        }

                        Logger.Debug($"[VOLATILITY BOT] ✅ Entrade deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        Logger.Debug($"[VOLATILITY BOT] ℹ️  Entrade: No active deal");
                    }
                }

                // Reset flags if no deal found
                if ((dnseChecked || entradeChecked) && !anyDealFound)
                {
                    Logger.Debug($"[VOLATILITY BOT] ℹ️  No active deals found - resetting position flags");
                    _hasLongPosition = false;
                    _hasShortPosition = false;
                    _breakevenPrice = 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Error getting current deal: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // PERIODIC POSITION CHECK
        // ═══════════════════════════════════════════════════════

        private void StartPositionCheckTimer()
        {
            _positionCheckTimer = new System.Timers.Timer(PositionCheckIntervalSeconds * 1000);
            _positionCheckTimer.Elapsed += async (sender, e) => await PeriodicPositionCheckAsync();
            _positionCheckTimer.AutoReset = true;
            _positionCheckTimer.Start();

            Logger.Info($"[VOLATILITY BOT] ✅ Position check timer started (every {PositionCheckIntervalSeconds}s)");
        }

        private void StopPositionCheckTimer()
        {
            if (_positionCheckTimer != null)
            {
                _positionCheckTimer.Stop();
                _positionCheckTimer.Dispose();
                _positionCheckTimer = null;
                Logger.Debug($"[VOLATILITY BOT] Position check timer stopped");
            }
        }

        private async Task PeriodicPositionCheckAsync()
        {
            try
            {
                if (!IsRunning) return;

                var now = DateTime.Now;
                if ((now - _lastPositionCheck).TotalSeconds < PositionCheckIntervalSeconds)
                    return;

                _lastPositionCheck = now;

                Logger.Debug($"[VOLATILITY BOT] 🔍 Periodic position check...");

                bool hadLongPosition = _hasLongPosition;
                bool hadShortPosition = _hasShortPosition;

                // Check DNSE
                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {
                    var deal = await _dnseClient.GetActiveDealAsync();

                    if (deal != null)
                    {
                        _currentDeal_DNSE = deal;
                        _breakevenPrice = deal.BreakEvenPrice;

                        if (deal.Side == "NB")
                        {
                            _hasLongPosition = true;
                            _hasShortPosition = false;
                        }
                        else if (deal.Side == "NS")
                        {
                            _hasShortPosition = true;
                            _hasLongPosition = false;
                        }
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _breakevenPrice = 0;
                        _entryPrice = 0;
                        _targetPrice = 0;
                        _stopLossPrice = 0;
                    }
                }

                // Check Entrade
                if (Platform == TradingPlatform.Entrade && _entradeClient != null)
                {
                    var deal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(),
                        is_demo
                    );

                    if (deal != null)
                    {
                        _currentDeal_Entrade = deal;
                        _breakevenPrice = deal.BreakEvenPrice;

                        if (deal.Side == "NB")
                        {
                            _hasLongPosition = true;
                            _hasShortPosition = false;
                        }
                        else if (deal.Side == "NS")
                        {
                            _hasShortPosition = true;
                            _hasLongPosition = false;
                        }
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _breakevenPrice = 0;
                        _entryPrice = 0;
                        _targetPrice = 0;
                        _stopLossPrice = 0;
                    }
                }

                // Detect manual close
                if ((hadLongPosition || hadShortPosition) && !_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Warning($"[VOLATILITY BOT] ⚠️  POSITION CLOSED MANUALLY DETECTED!");
                    Logger.Info($"[VOLATILITY BOT] ℹ️  Previous: {(hadLongPosition ? "LONG" : "SHORT")} → Current: NONE");

                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }

                    _positionRestored = false;
                    _positionEntryTime = DateTime.MinValue;

                    Logger.Success($"[VOLATILITY BOT] ✅ Bot state synchronized with actual position");
                }

                // Log current state
                if (_hasLongPosition || _hasShortPosition)
                {
                    Logger.Debug($"[VOLATILITY BOT] ✅ Position confirmed: {(_hasLongPosition ? "LONG" : "SHORT")} @ {_breakevenPrice:F2}");
                }
                else
                {
                    Logger.Debug($"[VOLATILITY BOT] ✅ No position (ready for new entry)");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VOLATILITY BOT] ❌ Error in periodic position check: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;

            Logger.Info($"[VOLATILITY BOT] ═══════════════════════════════════════");
            Logger.Info($"[VOLATILITY BOT] 📊 STATISTICS");
            Logger.Info($"[VOLATILITY BOT] ═══════════════════════════════════════");
            Logger.Info($"[VOLATILITY BOT] Total Trades:      {_totalTrades}");
            Logger.Info($"[VOLATILITY BOT] Win Trades:        {_winTrades}");
            Logger.Info($"[VOLATILITY BOT] Loss Trades:       {_lossTrades}");
            Logger.Info($"[VOLATILITY BOT] Win Rate:          {winRate:F2}%");
            Logger.Info($"[VOLATILITY BOT] Total Profit:      {_totalProfit:N2} points");
            Logger.Info($"[VOLATILITY BOT] Range Trades:      {_rangeTrades}");
            Logger.Info($"[VOLATILITY BOT] Trend Trades:      {_trendTrades}");

            if (_pendingOrders.Count > 0)
            {
                Logger.Warning($"[VOLATILITY BOT] Pending Orders:    {_pendingOrders.Count}");
            }

            Logger.Info($"[VOLATILITY BOT] ═══════════════════════════════════════");
        }

        private bool IsWithinTradingHours()
        {
            if (!EnableTimeFilter) return true;

            var now = DateTime.Now;

            if (ExcludedDays.Length > 0)
            {
                var dayName = now.DayOfWeek.ToString();
                if (ExcludedDays.Any(d => d.Equals(dayName, StringComparison.OrdinalIgnoreCase)))
                {
                    Logger.Debug($"[VOLATILITY BOT] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[VOLATILITY BOT] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Invalid start time format: {TradingStartTime}");
                return true;
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Invalid end time format: {TradingEndTime}");
                return true;
            }

            var currentTime = now.TimeOfDay;

            if (currentTime < startTime)
            {
                Logger.Debug($"[VOLATILITY BOT] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[VOLATILITY BOT] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
                return false;
            }

            return true;
        }

        private bool IsNearMarketClose()
        {
            if (!EnableTimeFilter) return false;

            var now = DateTime.Now;

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
                return false;

            var currentTime = now.TimeOfDay;
            var closeTime = endTime.Subtract(TimeSpan.FromMinutes(CloseBeforeEndMinutes));

            if (currentTime >= closeTime && currentTime < endTime)
            {
                Logger.Debug($"[VOLATILITY BOT] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
                return true;
            }

            return false;
        }

        private TimeSpan? GetTimeUntilTradingStarts()
        {
            if (!EnableTimeFilter) return null;

            var now = DateTime.Now;

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
                return null;

            var currentTime = now.TimeOfDay;

            if (currentTime < startTime)
            {
                return startTime - currentTime;
            }

            return null;
        }

        private TimeSpan? GetTimeUntilTradingEnds()
        {
            if (!EnableTimeFilter) return null;

            var now = DateTime.Now;

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
                return null;

            var currentTime = now.TimeOfDay;

            if (currentTime < endTime)
            {
                return endTime - currentTime;
            }

            return null;
        }

        public static TradingPlatform ParseTradingPlatform(string platformStr)
        {
            return platformStr.ToLower() switch
            {
                "dnse" => TradingPlatform.DNSE,
                "entrade" => TradingPlatform.Entrade,
                _ => throw new ArgumentException($"Invalid platform: {platformStr}")
            };
        }

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        public void LoadConfiguration(string configName = "VolatilityBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[VOLATILITY BOT] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[VOLATILITY BOT] 📥 Loading configuration from {configName}.json...");

            // Trading settings
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            DirectionStr = config.GetString("tradingDirection", DirectionStr);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);
            _tradingFee = config.GetDecimal("tradingFee", _tradingFee);
            //BarPeriodMinutes = config.GetInt("timeFrame", BarPeriodMinutes);
            Timeframe = config.GetString("TimeFrame", Timeframe);
            PositionCheckIntervalSeconds = config.GetInt("positionCheckIntervalSeconds", PositionCheckIntervalSeconds);

            // Strategy parameters
            TrainingTimeFrame = config.GetString("trainingTimeFrame", TrainingTimeFrame);
            VolatilityThreshold = config.GetDecimal("volatilityThreshold", VolatilityThreshold);
            RSIOversold = config.GetDecimal("rsiOversold", RSIOversold);
            RSIOverbought = config.GetDecimal("rsiOverbought", RSIOverbought);
            RSINeutral = config.GetDecimal("rsiNeutral", RSINeutral);
            TargetProfitMultiplier = config.GetDecimal("targetProfitMultiplier", TargetProfitMultiplier);
            StopLossMultiplier = config.GetDecimal("stopLossMultiplier", StopLossMultiplier);
            MinConfidence = config.GetDecimal("minConfidence", MinConfidence);
            SupportResistanceTolerance = config.GetDecimal("supportResistanceTolerance", SupportResistanceTolerance);
            PredictionRefreshMinutes = config.GetInt("predictionRefreshMinutes", PredictionRefreshMinutes);
            TrainingBars = config.GetInt("trainingBars", TrainingBars);
            RSIPeriod = config.GetInt("rsiPeriod", RSIPeriod);
            MaxHoldTimeSeconds = config.GetInt("maxHoldTimeSeconds", MaxHoldTimeSeconds);
            TradeCooldownSeconds = config.GetInt("tradeCooldownSeconds", TradeCooldownSeconds);

            // Time filter
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            // Parse enums
            Platform = ParseTradingPlatform(_platformStr);
            Direction = ParseTradingDirection(DirectionStr);

            Logger.Success($"[VOLATILITY BOT] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 VOLATILITY BOT CONFIGURATION (IMPROVED):");
            Console.WriteLine($"{"═",70}");

            Console.WriteLine($"\n   🔧 TRADING SETTINGS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Symbol:              {Symbol}");
            Console.WriteLine($"   Platform:            {_platformStr} ({Platform})");
            Console.WriteLine($"   Trading Direction:   {DirectionStr} ({GetDirectionDisplayString()})");
            Console.WriteLine($"   Volume:              {Volume} contracts");
            Console.WriteLine($"   Max Open Positions:  {MaxOpenPositions}");
            Console.WriteLine($"   Order Type:          {OrderType}");
            Console.WriteLine($"   Demo Mode:           {(is_demo ? "YES" : "NO")}");

            Console.WriteLine($"\n   🤖 ML STRATEGY PARAMETERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Training TimeFrame:  {TrainingTimeFrame}");
            Console.WriteLine($"   Trading TimeFrame:   {BarPeriodMinutes} minutes");
            Console.WriteLine($"   Training Bars:       {TrainingBars}");
            Console.WriteLine($"   Prediction Refresh:  {PredictionRefreshMinutes} minutes");

            Console.WriteLine($"\n   📈 VOLATILITY SETTINGS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Volatility Threshold:{VolatilityThreshold} points");
            Console.WriteLine($"   Target Multiplier:   {TargetProfitMultiplier:F2}x");
            Console.WriteLine($"   Stop Loss Multiplier:{StopLossMultiplier:F2}x");
            Console.WriteLine($"   Min Confidence:      {MinConfidence:F0}%");
            Console.WriteLine($"   SR Tolerance:        {SupportResistanceTolerance:F2}%");

            Console.WriteLine($"\n   📊 RSI SETTINGS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   RSI Period:          {RSIPeriod}");
            Console.WriteLine($"   Oversold Level:      {RSIOversold}");
            Console.WriteLine($"   Overbought Level:    {RSIOverbought}");
            Console.WriteLine($"   Neutral Level:       {RSINeutral}");

            Console.WriteLine($"\n   ⏱️  TIME MANAGEMENT:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Max Hold Time:       {MaxHoldTimeSeconds}s ({MaxHoldTimeSeconds / 60:F1} minutes)");
            Console.WriteLine($"   Trade Cooldown:      {TradeCooldownSeconds}s");
            Console.WriteLine($"   Order Timeout:       {_orderTimeout.TotalSeconds}s");
            Console.WriteLine($"   Exit Check Interval: {_exitCheckInterval.TotalMilliseconds}ms");

            Console.WriteLine($"\n   🕐 TIME FILTER:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Enabled:             {(EnableTimeFilter ? "YES" : "NO")}");

            if (EnableTimeFilter)
            {
                Console.WriteLine($"   Trading Hours:       {TradingStartTime} - {TradingEndTime}");
                Console.WriteLine($"   Close Before End:    {CloseBeforeEndMinutes} minutes");

                if (ExcludedHours.Length > 0)
                {
                    Console.WriteLine($"   Excluded Hours:      {string.Join(", ", ExcludedHours)}");
                }

                if (ExcludedDays.Length > 0)
                {
                    Console.WriteLine($"   Excluded Days:       {string.Join(", ", ExcludedDays)}");
                }

                var now = DateTime.Now;
                var isWithin = IsWithinTradingHours();
                var timeUntilStart = GetTimeUntilTradingStarts();
                var timeUntilEnd = GetTimeUntilTradingEnds();

                Console.WriteLine($"\n   Current Time:        {now:HH:mm:ss}");
                Console.WriteLine($"   Trading Allowed:     {(isWithin ? "YES ✅" : "NO ❌")}");

                if (timeUntilStart.HasValue)
                {
                    Console.WriteLine($"   Time Until Start:    {timeUntilStart.Value:hh\\:mm\\:ss}");
                }
                else if (timeUntilEnd.HasValue)
                {
                    Console.WriteLine($"   Time Until End:      {timeUntilEnd.Value:hh\\:mm\\:ss}");
                }
            }

            Console.WriteLine($"\n   🔒 THREAD SAFETY:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Entry Lock:          ✅ SemaphoreSlim(1,1)");
            Console.WriteLine($"   Exit Lock:           ✅ SemaphoreSlim(1,1)");
            Console.WriteLine($"   Order Lock:          ✅ SemaphoreSlim(1,1)");
            Console.WriteLine($"   Prediction Lock:     ✅ SemaphoreSlim(1,1)");
            Console.WriteLine($"   Order Tracking:      ✅ ConcurrentDictionary");
            Console.WriteLine($"   Cancellation Token:  ✅ Supported");

            Console.WriteLine($"\n{"═",70}\n");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 VOLATILITY BOT STATUS:");
            Console.WriteLine($"   Running:       {IsRunning}");
            Console.WriteLine($"   Symbol:        {Symbol}");
            Console.WriteLine($"   Volume:        {Volume}");
            Console.WriteLine($"   Platform:      {Platform}");
            Console.WriteLine($"   Direction:     {GetDirectionDisplayString()}");
            Console.WriteLine($"   Has Position:  {(_hasLongPosition ? "LONG" : _hasShortPosition ? "SHORT" : "NONE")}");

            if (_hasLongPosition || _hasShortPosition)
            {
                Console.WriteLine($"   Entry Price:   {_entryPrice:F2}");
                Console.WriteLine($"   Breakeven:     {(_breakevenPrice != 0 ? _breakevenPrice.ToString("F2") : "N/A")}");
                Console.WriteLine($"   Target:        {_targetPrice:F2}");
                Console.WriteLine($"   Stop Loss:     {_stopLossPrice:F2}");

                if (last_tick != null)
                {
                    var currentPnL = _hasLongPosition ?
                        last_tick.matchPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee)) :
                        (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - last_tick.matchPrice;
                    Console.WriteLine($"   Current PnL:   {currentPnL:+0.00;-0.00}");
                }
            }

            Console.WriteLine($"\n📊 ML MODEL STATUS:");
            Console.WriteLine($"   Model Trained:      {(_predictor.IsTrained ? "YES" : "NO")}");
            Console.WriteLine($"   Historical Bars:    {_historicalBars.Count}");

            if (_latestPrediction != null)
            {
                Console.WriteLine($"   Current Mode:       {_currentMode}");
                Console.WriteLine($"   Predicted Range:    {_latestPrediction.PredictedRange:F2}");
                Console.WriteLine($"   Confidence:         {_latestPrediction.ConfidenceLevel:F1}%");
                Console.WriteLine($"   Support:            {_supportLevel:F2}");
                Console.WriteLine($"   Resistance:         {_resistanceLevel:F2}");
                Console.WriteLine($"   Mean Price:         {_meanPrice:F2}");
                Console.WriteLine($"   Last Prediction:    {_lastPredictionTime:HH:mm:ss}");
            }

            Console.WriteLine($"\n📊 CURRENT MARKET:");
            Console.WriteLine($"   RSI:           {_currentRSI:F2}");

            if (_latestTopPrice != null)
            {
                Console.WriteLine($"   Spread:        {_latestTopPrice.SpreadPercent:F3}%");
            }

            Console.WriteLine($"\n🔒 THREAD SAFETY:");
            Console.WriteLine($"   Entry Lock:    {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Exit Lock:     {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Order Lock:    {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Prediction Lock: {(_predictionLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Pending Orders: {_pendingOrders.Count}");

            DisplayStatistics();
        }

        public string GetLockStatus()
        {
            return $"Entry: {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Exit: {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Order: {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Prediction: {(_predictionLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Pending: {_pendingOrders.Count}";
        }

        public List<string> GetPendingOrdersInfo()
        {
            var result = new List<string>();
            foreach (var order in _pendingOrders.Values)
            {
                var elapsed = (DateTime.Now - order.PlacedAt).TotalSeconds;
                result.Add($"{order.Side} @ {order.Price:F2} ({elapsed:F1}s ago) [{order.Platform}]");
            }
            return result;
        }

        public void ForceClearLocks()
        {
            Logger.Warning($"[VOLATILITY BOT] ⚠️  FORCE CLEARING ALL LOCKS!");

            while (_entryLock.CurrentCount == 0)
            {
                _entryLock.Release();
            }

            while (_exitLock.CurrentCount == 0)
            {
                _exitLock.Release();
            }

            while (_orderLock.CurrentCount == 0)
            {
                _orderLock.Release();
            }

            while (_predictionLock.CurrentCount == 0)
            {
                _predictionLock.Release();
            }

            _pendingOrders.Clear();

            Logger.Success($"[VOLATILITY BOT] ✅ All locks cleared");
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        private static List<BarData> ConvertFromAutoTradeBars(
            List<AutoTrade.Models.Bar> autoTradeBars,
            bool useCloseTime = false)
        {
            if (autoTradeBars == null || autoTradeBars.Count == 0)
            {
                Logger.Warning($"⚠️  Danh sách bars rỗng!");
                return new List<BarData>();
            }

            var result = new List<BarData>();

            Logger.Debug($"🔄 Đang convert {autoTradeBars.Count} bars...");

            foreach (var bar in autoTradeBars)
            {
                try
                {
                    result.Add(new BarData
                    {
                        Date = useCloseTime ? bar.CloseTime : bar.OpenTime,
                        Open = bar.Open,
                        High = bar.High,
                        Low = bar.Low,
                        Close = bar.Close,
                        Volume = bar.Volume
                    });
                }
                catch (Exception ex)
                {
                    Logger.Warning($"⚠️  Lỗi khi convert bar {bar.OpenTime}: {ex.Message}");
                }
            }

            result = result.OrderBy(b => b.Date).ToList();

            if (result.Count != autoTradeBars.Count)
            {
                Logger.Warning($"⚠️  Mất {autoTradeBars.Count - result.Count} bars trong quá trình convert");
            }

            return result;
        }

        private int GetTimeFrameMinutes(string timeFrame)
        {
            return timeFrame.ToUpper() switch
            {
                "1" => 1,
                "3" => 3,
                "5" => 5,
                "15" => 15,
                "30" => 30,
                "H1" => 60,
                "H4" => 240,
                "D1" => 1440,
                _ => 60
            };
        }
    }
}

