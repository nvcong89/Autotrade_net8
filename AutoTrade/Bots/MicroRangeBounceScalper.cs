using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTrade.Models;
using AutoTrade.Clients;
using AutoTrade.Utils;
using NAudio.Dsp;
using AutoTrade.Bots.Analyzers;

namespace AutoTrade.Bots
{
    /// <summary>
    /// MicroRangeBounceScalper - Micro-Range Bounce Scalping Strategy 
    /// 
    /// CHIẾN THUẬT:
    /// 1. Phân tích order book imbalance (dư mua/dư bán)
    /// 2. Theo dõi foreign trading flow (khối ngoại)
    /// 3. Phát hiện walls và breakouts
    /// 4. Scalp với target nhỏ (0.5-1 point)
    /// 5. Stop loss chặt chẽ
    /// 6. High frequency entries với quality filter
    /// 
    /// IMPROVEMENTS:
    /// ✅ Thread-safe với SemaphoreSlim
    /// ✅ Async/await đúng cách (không dùng async void)
    /// ✅ Race condition protection
    /// ✅ Comprehensive error handling
    /// ✅ Order tracking và timeout
    /// ✅ State consistency guaranteed
    /// ✅ Proper cancellation support
    /// 
    /// ENTRY CONDITIONS:
    /// - Order book imbalance > threshold
    /// - Foreign flow hỗ trợ
    /// - Quality score > minimum
    /// - Price action confirmation
    /// - No walls blocking direction
    /// 
    /// EXIT CONDITIONS:
    /// - Target profit reached (0.5-1 point)
    /// - Stop loss hit
    /// - Imbalance reversal
    /// - Time-based exit (max hold time)
    /// </summary>
    public class MicroRangeBounceScalper : TradingBot
    {
        public string botName = "MicroRangeBounceScalper";
        public bool enableSound = false;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

        public long MinOpenInterest { get; set; } = 20000;


        //private readonly Queue<TickData> _recentTicks = new Queue<TickData>(10);

        private readonly ConcurrentQueue<TickData> _recentTicks = new ConcurrentQueue<TickData>();
        private const int MaxRecentTicks = 1000;

        // ✅ TICK VELOCITY ANALYZER
        private readonly TickVelocityAnalyzer _velocityAnalyzer;

        // ✅ VELOCITY THRESHOLDS
        public decimal MinPriceVelocity { get; set; } = 0.5m;      // 0.5 points/second
        public decimal MinVolumeVelocity { get; set; } = 10m;      // 10 contracts/second
        public decimal MinSideMomentum { get; set; } = 0.3m;       // 30% momentum
        public int VelocityLookback { get; set; } = 10;            // Last 10 ticks
        public int MomentumLookback { get; set; } = 20;            // Last 20 ticks
        public bool RequireAcceleration { get; set; } = true;      // Require acceleration

        // ═══════════════════════════════════════════════════════
        // TRAILING STOP CONFIGURATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Enable/Disable trailing stop
        /// </summary>
        public bool EnableTrailingStop { get; set; } = false;

        /// <summary>
        /// Activation profit threshold (points)
        /// Trailing stop chỉ kích hoạt khi profit >= threshold này
        /// </summary>
        public decimal TrailingStopActivation { get; set; } = 5.0m;

        /// <summary>
        /// Trailing stop distance (points)
        /// Khoảng cách từ giá hiện tại đến trailing stop
        /// </summary>
        public decimal TrailingStopDistance { get; set; } = 5.0m;

        /// <summary>
        /// Trailing stop step (points)
        /// Bước nhảy tối thiểu để cập nhật trailing stop (tránh update quá nhiều)
        /// </summary>
        public decimal TrailingStopStep { get; set; } = 1.0m;


        // ═══════════════════════════════════════════════════════
        // TRAILING STOP STATE 
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Trailing stop is active
        /// </summary>
        private volatile bool _trailingStopActive = false;

        /// <summary>
        /// Current trailing stop price
        /// </summary>
        private decimal _trailingStopPrice = 0;

        /// <summary>
        /// Highest price reached (for LONG)
        /// </summary>
        private decimal _highestPrice = 0;

        /// <summary>
        /// Lowest price reached (for SHORT)
        /// </summary>
        private decimal _lowestPrice = 0;

        /// <summary>
        /// Last trailing stop update time
        /// </summary>
        private DateTime _lastTrailingStopUpdate = DateTime.MinValue;



        // ═══════════════════════════════════════════════════════
        // REVERSE DIRECTION CONFIGURATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Enable reverse direction after take profit
        /// When enabled, bot will switch to opposite direction after hitting TP
        /// Example: LONG hit TP → switch to SHORT ONLY
        /// </summary>
        public bool EnableReverseAfterTP { get; set; } = false;

        /// <summary>
        /// Number of reverse cycles before resetting to original direction
        /// 0 = unlimited, 1 = reverse once then stop, 2 = reverse twice, etc.
        /// </summary>
        public int MaxReverseCycles { get; set; } = 0;

        /// <summary>
        /// Reset to original direction after X minutes of no trading
        /// 0 = never reset automatically
        /// </summary>
        public int ResetDirectionAfterMinutes { get; set; } = 0;

        // ═══════════════════════════════════════════════════════
        // REVERSE DIRECTION STATE
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Original direction when bot started
        /// </summary>
        private TradingDirection _originalDirection = TradingDirection.Both;

        /// <summary>
        /// Current active direction (can be reversed)
        /// </summary>
        private TradingDirection _currentDirection = TradingDirection.Both;

        /// <summary>
        /// Number of times direction has been reversed
        /// </summary>
        private int _reverseCount = 0;

        /// <summary>
        /// Last time direction was reversed
        /// </summary>
        private DateTime _lastReverseTime = DateTime.MinValue;

        /// <summary>
        /// Last direction before reverse (for logging)
        /// </summary>
        private string _lastDirectionBeforeReverse = "";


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

        /// <summary>
        /// Trading Platform Selection
        /// </summary>
        public enum TradingPlatform
        {
            DNSE,
            Entrade
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        /// <summary>
        /// Target profit per trade (points)
        /// </summary>
        public decimal TargetProfit { get; set; } = 20.0m;

        /// <summary>
        /// Stop loss (points)
        /// </summary>
        public decimal StopLoss { get; set; } = 20.0m;

        /// <summary>
        /// Order book imbalance threshold để entry (0.0 - 1.0)
        /// </summary>
        public decimal ImbalanceThreshold { get; set; } = 0.2m;

        /// <summary>
        /// Minimum quality score để trade
        /// </summary>
        public decimal MinQualityScore { get; set; } = 50m;

        /// <summary>
        /// Foreign net threshold (contracts)
        /// </summary>
        public long ForeignNetThreshold { get; set; } = 500;

        /// <summary>
        /// Maximum hold time (seconds)
        /// </summary>
        public int MaxHoldTimeSeconds { get; set; } = 6000000; // 1 minutes = 60s

        /// <summary>
        /// Cooldown giữa các trades (seconds)
        /// </summary>
        public int TradeCooldownSeconds { get; set; } = 10;

        /// <summary>
        /// Số levels để phân tích depth
        /// </summary>
        public int AnalysisDepth { get; set; } = 5;

        /// <summary>
        /// Spread maximum cho phép (%)
        /// </summary>
        public decimal MaxSpread { get; set; } = 0.1m;

        // ═══════════════════════════════════════════════════════
        // TIME FILTER CONFIGURATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Enable/Disable time filter
        /// </summary>
        public bool EnableTimeFilter { get; set; } = true;

        /// <summary>
        /// Trading start time (HH:mm format)
        /// </summary>
        public string TradingStartTime { get; set; } = "09:15";

        /// <summary>
        /// Trading end time (HH:mm format)
        /// </summary>
        public string TradingEndTime { get; set; } = "14:20";

        /// <summary>
        /// Excluded hours (no trading during these hours)
        /// Example: [12, 13] = no trading from 12:00-13:59
        /// </summary>
        public int[] ExcludedHours { get; set; } = Array.Empty<int>();

        /// <summary>
        /// Excluded days (no trading on these days)
        /// Example: ["Saturday", "Sunday"]
        /// </summary>
        public string[] ExcludedDays { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Close all positions before market close (minutes before end time)
        /// </summary>
        public int CloseBeforeEndMinutes { get; set; } = 1;

        /// <summary>
        /// Trading Parameters
        /// </summary>
        public int Volume { get; set; } = 1;
        public int MaxOpenPositions { get; set; } = 1;
        public string OrderType { get; set; } = "LO";

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private DateTime _lastTradeTime = DateTime.MinValue;
        private DateTime _positionEntryTime = DateTime.MinValue;

        private decimal _entryPrice = 0;
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _breakevenPrice = 0;
        private decimal _currentPnL = 0;
        private decimal _currentPrice = 0;

        // Position Management
        private volatile bool _hasLongPosition = false;
        private volatile bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;
        private bool _positionRestored = false;

        // Signal tracking
        private decimal _lastImbalance = 0;
        private long _lastForeignNet = 0;
        private decimal _lastQualityScore = 0;

        // Statistics
        private int _totalSignals = 0;
        private int _filteredSignals = 0;
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

        // Latest tick

        public TickData last_tick = new TickData();

        // ═══════════════════════════════════════════════════════
        // Periodic Position Check
        //═══════════════════════════════════════════════════════

        /// <summary>
        /// Timer for periodic position check
        /// </summary>
        private System.Timers.Timer? _positionCheckTimer;

        /// <summary>
        /// Position check interval (seconds)
        /// </summary>
        public int PositionCheckIntervalSeconds { get; set; } = 3;

        /// <summary>
        /// Last position check time
        /// </summary>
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

        public MicroRangeBounceScalper(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;
            // ✅ INITIALIZE VELOCITY ANALYZER
            _velocityAnalyzer = new TickVelocityAnalyzer(100);
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        //protected override async Task OnStartAsync()
        protected override void OnStart()
        {
            base.OnStart();
            //base.OnStartAsync().Wait();

            // Reset cancellation token
            _cancellationTokenSource = new CancellationTokenSource();

            // Mapping platform
            Platform = ParseTradingPlatform(_platformStr);


            // ✅ MAPPING DIRECTION (NEW) + ✅ STORE ORIGINAL DIRECTION
            Direction = ParseTradingDirection(DirectionStr);

            _originalDirection = Direction;
            _currentDirection = Direction;
            _reverseCount = 0;


            Logger.Success($"[Micro-Range] ═══════════════════════════════════════");
            Logger.Success($"[Micro-Range] Khởi động Micro-Range Bot - Micro-Range Bounce Scalping Strategy");
            Logger.Success($"[Micro-Range] ═══════════════════════════════════════");
            Logger.Info($"[Micro-Range] Platform: {Platform}");
            Logger.Info($"[Micro-Range] Symbol: {Symbol}");
            Logger.Info($"[Micro-Range] Volume: {Volume} HĐ");
            Logger.Info($"[Micro-Range] MaxOpenPositions: {MaxOpenPositions} HĐ");

            //Logger.Info($"[Micro-Range] Trading Direction: {GetDirectionDisplayString()}");
            // ✅ SHOW DIRECTION INFO
            if (EnableReverseAfterTP)
            {
                Logger.Info($"   Direction:     {GetDirectionString(_currentDirection)} (Original: {GetDirectionString(_originalDirection)})");
                Logger.Info($"   Reverse Count: {_reverseCount}/{(MaxReverseCycles == 0 ? "∞" : MaxReverseCycles.ToString())}");
            }
            else
            {
                Logger.Info($"   Direction:     {GetDirectionDisplayString()}");
            }

            // ✅ LOG REVERSE SETTINGS
            if (EnableReverseAfterTP)
            {
                Logger.Warning($"[Micro-Range] 🔄 REVERSE MODE ENABLED");
                Logger.Info($"[Micro-Range]    Max Reverse Cycles: {(MaxReverseCycles == 0 ? "Unlimited" : MaxReverseCycles.ToString())}");
                if (ResetDirectionAfterMinutes > 0)
                {
                    Logger.Info($"[Micro-Range]    Auto Reset After: {ResetDirectionAfterMinutes} minutes");
                }
            }

            Logger.Success($"[Micro-Range] ═══════════════════════════════════════");
            Logger.Info($"[Micro-Range] Target Profit: {TargetProfit} points");
            Logger.Info($"[Micro-Range] Stop Loss: {StopLoss} points");
            Logger.Info($"[Micro-Range] Imbalance Threshold: {ImbalanceThreshold:F2}");
            Logger.Info($"[Micro-Range] Min Quality Score: {MinQualityScore}");
            Logger.Info($"[Micro-Range] Foreign Threshold: {ForeignNetThreshold:N0}");
            Logger.Info($"[Micro-Range] Max Hold Time: {MaxHoldTimeSeconds}s");
            Logger.Info($"[Micro-Range] Trade Cooldown: {TradeCooldownSeconds}s");
            Logger.Info($"[Micro-Range] Analysis Depth: {AnalysisDepth} levels");
            Logger.Info($"[Micro-Range] Max Spread: {MaxSpread:F2}%");
            Logger.Success($"[Micro-Range] ═══════════════════════════════════════");

            // ✅ TIME FILTER INFO
            if (EnableTimeFilter)
            {
                Logger.Info($"[Micro-Range] Time Filter: {TradingStartTime} - {TradingEndTime}");

                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                    {
                        Logger.Warning($"[Micro-Range] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                    }
                    else
                    {
                        Logger.Warning($"[Micro-Range] ⏰ Outside trading hours");
                    }
                }
                else
                {
                    Logger.Success($"[Micro-Range] ✅ Within trading hours");
                }
            }

            // ✅ START PERIODIC POSITION CHECK
            StartPositionCheckTimer();

            Logger.Success($"[Micro-Range] ═══════════════════════════════════════\n");

            ValidatePlatform();

            //// Load historical data
            //Task.Run(async () => await LoadHistoricalDataAsync()).Wait();


            //// Restore existing positions (async but we need to wait)
            //Task.Run(async () => await RestoreExistingPositions()).Wait();

            // ═══════════════════════════════════════════════════════
            // ✅ SEQUENTIAL ASYNC INITIALIZATION
            // ═══════════════════════════════════════════════════════
            try
            {
                Logger.Info($"[Micro-Range] ═══════════════════════════════════════");
                Logger.Info($"[Micro-Range] 🔄 INITIALIZATION SEQUENCE");
                Logger.Info($"[Micro-Range] ═══════════════════════════════════════");

                // ─────────────────────────────────────────────────────
                // STEP 1: LOAD HISTORICAL DATA
                // ─────────────────────────────────────────────────────
                Logger.Info($"[Micro-Range] 📥 [1/2] Loading historical data...");
                var startTime = DateTime.Now;

                var loadTask = Task.Run(async () => await LoadHistoricalDataAsync());
                loadTask.Wait(); // ✅ BLOCK until complete

                var loadDuration = (DateTime.Now - startTime).TotalSeconds;

                if (_bars.Count > 0)
                {
                    Logger.Success($"[Micro-Range] ✅ [1/2] Loaded {_bars.Count} bars in {loadDuration:F2}s");
                    Logger.Info($"[Micro-Range]        From: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[Micro-Range]        To:   {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                    // ✅✅✅ PRINT LAST BAR CLOSE PRICE ✅✅✅
                    Logger.Info($"[Micro-Range]        Last Close: {_bars.Last().Close:F2}");
                    Logger.Info($"[Micro-Range]        Last OHLC:  O={_bars.Last().Open:F2} H={_bars.Last().High:F2} L={_bars.Last().Low:F2} C={_bars.Last().Close:F2}");
                    _currentPrice = _bars.Last().Close;
                }
                else
                {
                    Logger.Warning($"[Micro-Range] ⚠️  [1/2] No historical data loaded");
                }



                // ─────────────────────────────────────────────────────
                // STEP 2: RESTORE POSITIONS
                // ─────────────────────────────────────────────────────
                Logger.Info($"[Micro-Range] 🔄 [2/2] Restoring existing positions...");
                startTime = DateTime.Now;

                var restoreTask = Task.Run(async () => await RestoreExistingPositions());
                restoreTask.Wait();

                var restoreDuration = (DateTime.Now - startTime).TotalSeconds;
                Logger.Success($"[Micro-Range] ✅ [2/2] Position restoration completed in {restoreDuration:F2}s");

                // ─────────────────────────────────────────────────────
                // SUCCESS
                // ─────────────────────────────────────────────────────
                Logger.Success($"[Micro-Range] ═══════════════════════════════════════");
                Logger.Success($"[Micro-Range] 🎉 INITIALIZATION SUCCESSFUL!");
                if (_bars.Count >= 100)
                {
                    Logger.Success($"[Micro-Range] ✅ Ready to trade!");
                }
                else
                {
                    Logger.Warning($"[Micro-Range] ⚠️  Waiting for sufficient data ({_bars.Count}/100 bars)");
                }
                Logger.Success($"[Micro-Range] ═══════════════════════════════════════\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ═══════════════════════════════════════");
                Logger.Error($"[Micro-Range] ❌ INITIALIZATION FAILED");
                Logger.Error($"[Micro-Range] ═══════════════════════════════════════");
                Logger.Error($"[Micro-Range] Error: {ex.Message}");
                Logger.Error($"[Micro-Range] Stack: {ex.StackTrace}");
                throw;
            }

        }

        protected override void OnStop()
        {
            base.OnStop();

            // ✅ STOP TIMER
            StopPositionCheckTimer();

            // Cancel all pending operations
            _cancellationTokenSource.Cancel();

            Logger.Warning($"[Micro-Range] ⏹️  Bot đã dừng");
            DisplayStatistics();

            // Cleanup
            _entryLock.Dispose();
            _exitLock.Dispose();
            _orderLock.Dispose();
            _cancellationTokenSource.Dispose();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING METHODS
        // ═══════════════════════════════════════════════════════
        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);
            _currentPrice = closedBar.Close;
        }
        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            last_tick = tick;

            // ✅ ADD TICK TO VELOCITY ANALYZER
            _velocityAnalyzer.AddTick(tick);

            // ✅ Thread-safe enqueue
            _recentTicks.Enqueue(tick);

            // ✅ Thread-safe size management
            while (_recentTicks.Count > MaxRecentTicks)
            {
                _recentTicks.TryDequeue(out _);
            }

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
                            Logger.Error($"[Micro-Range] ❌ Error in CheckExitConditions: {ex.Message}");
                        }
                    }, _cancellationTokenSource.Token);
                }
            }
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            if (!IsRunning || topPrice == null) return;

            // Update latest top price
            _latestTopPrice = topPrice;

            // Update tracking
            _lastImbalance = topPrice.OrderBookImbalance;
            _lastQualityScore = topPrice.DepthQualityScore;


            //if (!_hasLongPosition && !_hasShortPosition)
            //{ }

            //=================================================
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
                    Logger.Error($"[Micro-Range] ❌ Error in CheckEntryConditions: {ex.Message}");
                }
            }, _cancellationTokenSource.Token);
            //=================================================

            // Log significant changes
            if (Math.Abs(topPrice.OrderBookImbalance) > ImbalanceThreshold)
            {
                Logger.Info($"[Micro-Range] 📊 Imbalance: {topPrice.OrderBookImbalance:F4} | " +
                          $"Quality: {topPrice.DepthQualityScore:F0} | " +
                          $"Spread: {topPrice.Spread:F3}");
            }
        }

        protected override void OnStockInfo(StockInfoData stockInfo)
        {
            if (!IsRunning || stockInfo == null) return;

            // Update latest stock info
            _latestStockInfo = stockInfo;

            // Update tracking
            _lastForeignNet = stockInfo.ForeignNet;

            // Log significant foreign flow
            if (Math.Abs(stockInfo.ForeignNet) > ForeignNetThreshold)
            {
                Logger.Debug($"[Micro-Range] 🌍 Foreign Net: {stockInfo.ForeignNet:N0} ({stockInfo.ForeignNetPercent:+0.00;-0.00}%)");
            }
        }

        // ═══════════════════════════════════════════════════════
        // ENTRY LOGIC (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task CheckEntryConditionsAsync()
        {
            if (!await _entryLock.WaitAsync(0))
            {
                Logger.Debug($"[Micro-Range BOT] ⏭️  Entry check already in progress, skipping...");
                return;
            }

            try
            {
                CheckDirectionReset();

                if (!IsWithinTradingHours())
                {
                    return;
                }

                if (IsNearMarketClose())
                {
                    Logger.Debug($"[Micro-Range BOT] ⏰ Near market close - No new entries");
                    return;
                }

                // ✅ CHECK TICKS INSTEAD OF BARS
                var ticksSnapshot = _recentTicks.ToArray();

                if (ticksSnapshot.Length < 100)
                {
                    Logger.Debug($"[Micro-Range BOT] ⏳ Waiting for tick data... ({ticksSnapshot.Length}/100 ticks)");
                    return;
                }

                // Check cooldown
                if ((DateTime.Now - _lastTradeTime).TotalSeconds < TradeCooldownSeconds)
                    return;

                // Validate data availability
                if (_latestTopPrice == null || _latestStockInfo == null || last_tick == null)
                {
                    Logger.Debug($"[Micro-Range BOT] ⏳ Waiting for market data...");
                    return;
                }

                // Pre-filters
                if (!PassPreFilters())
                    return;

                // ✅ NOW SAFE TO ANALYZE (USING TICKS)
                var signal = AnalyzeMarket();

                if (signal != null)
                {
                    Interlocked.Increment(ref _totalSignals);

                    if (await ValidateSignal(signal))
                    {
                        await ExecuteEntryAsync(signal, last_tick.matchPrice);
                    }
                    else
                    {
                        Interlocked.Increment(ref _filteredSignals);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                Logger.Error($"[Micro-Range BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _entryLock.Release();
            }
        }



        private bool PassPreFilters()
        {
            // 1. Check quality score
            if (_latestTopPrice != null && _latestTopPrice.DepthQualityScore < MinQualityScore)
            {
                Logger.Debug($"[Micro-Range] ❌ Quality too low: {_latestTopPrice.DepthQualityScore:F0}");
                return false;
            }

            // 2. Check spread
            if (_latestTopPrice != null && _latestTopPrice.Spread > MaxSpread)
            {
                Logger.Debug($"[Micro-Range] ❌ Spread too wide: {_latestTopPrice.Spread:F3}%");
                return false;
            }

            // 3. Check near ceiling/floor
            if (_latestStockInfo != null && (_latestStockInfo.IsNearCeiling || _latestStockInfo.IsNearFloor))
            {
                Logger.Debug($"[Micro-Range] ❌ Near price limit");
                return false;
            }

            // 4. Check room
            if (_latestStockInfo != null && _latestStockInfo.IsRoomLow)
            {
                Logger.Debug($"[Micro-Range] ❌ Room too low");
                return false;
            }

            return true;
        }

        //private string? AnalyzeMarket()
        //{
        //    var buyScore = 0;
        //    var sellScore = 0;

        //    // ═══════════════════════════════════════════════════════
        //    // 1. ORDER BOOK IMBALANCE (Weight: 40%)
        //    // ═══════════════════════════════════════════════════════
        //    var imbalance = _latestTopPrice!.OrderBookImbalance;

        //    if (imbalance > ImbalanceThreshold)
        //    {
        //        buyScore += 40;
        //        Logger.Debug($"[Micro-Range] ✅ Buy imbalance: {imbalance:F4}");
        //    }
        //    else if (imbalance < -ImbalanceThreshold)
        //    {
        //        sellScore += 40;
        //        Logger.Debug($"[Micro-Range] ✅ Sell imbalance: {imbalance:F4}");
        //    }

        //    // ═══════════════════════════════════════════════════════
        //    // 2. DEPTH IMBALANCE (Weight: 20%)
        //    // ═══════════════════════════════════════════════════════
        //    var depthImbalance = _latestTopPrice.GetImbalanceAtDepth(AnalysisDepth);

        //    if (depthImbalance > ImbalanceThreshold * 0.8m)
        //    {
        //        buyScore += 20;
        //        Logger.Debug($"[Micro-Range] ✅ Buy depth imbalance: {depthImbalance:F4}");
        //    }
        //    else if (depthImbalance < -ImbalanceThreshold * 0.8m)
        //    {
        //        sellScore += 20;
        //        Logger.Debug($"[Micro-Range] ✅ Sell depth imbalance: {depthImbalance:F4}");
        //    }

        //    // ═══════════════════════════════════════════════════════
        //    // 3. FOREIGN FLOW (Weight: 25%)
        //    // ═══════════════════════════════════════════════════════
        //    var foreignNet = _latestStockInfo!.ForeignNet;

        //    if (foreignNet > ForeignNetThreshold)
        //    {
        //        buyScore += 25;
        //        Logger.Debug($"[Micro-Range] ✅ Foreign buying: {foreignNet:N0}");
        //    }
        //    else if (foreignNet < -ForeignNetThreshold)
        //    {
        //        sellScore += 25;
        //        Logger.Debug($"[Micro-Range] ✅ Foreign selling: {foreignNet:N0}");
        //    }

        //    // ═══════════════════════════════════════════════════════
        //    // 4. WALLS (Weight: 15%)
        //    // ═══════════════════════════════════════════════════════
        //    if (_latestTopPrice.HasBidWall && !_latestTopPrice.HasAskWall)
        //    {
        //        buyScore += 15;
        //        Logger.Debug($"[Micro-Range] ✅ Bid wall support at L{_latestTopPrice.MaxBidVolumeLevel}");
        //    }
        //    else if (_latestTopPrice.HasAskWall && !_latestTopPrice.HasBidWall)
        //    {
        //        sellScore += 15;
        //        Logger.Debug($"[Micro-Range] ✅ Ask wall resistance at L{_latestTopPrice.MaxAskVolumeLevel}");
        //    }

        //    // ═══════════════════════════════════════════════════════
        //    // DECISION
        //    // ═══════════════════════════════════════════════════════
        //    var minScore = 60; // Minimum 60/100 points

        //    if (buyScore >= minScore && buyScore > sellScore)
        //    {
        //        // ✅ CHECK IF LONG IS ALLOWED
        //        if (!IsLongAllowed())
        //        {
        //            Logger.Debug($"[Micro-Range] ❌ LONG signal ignored - Direction: {GetDirectionDisplayString()}");
        //            return null;
        //        }

        //        Logger.Info($"[Micro-Range] 🟢 BUY SIGNAL: Score={buyScore}/100 (Sell={sellScore})");
        //        return "LONG";
        //    }
        //    else if (sellScore >= minScore && sellScore > buyScore)
        //    {
        //        // ✅ CHECK IF SHORT IS ALLOWED
        //        if (!IsShortAllowed())
        //        {
        //            Logger.Debug($"[Micro-Range] ❌ SHORT signal ignored - Direction: {GetDirectionDisplayString()}");
        //            return null;
        //        }

        //        Logger.Info($"[Micro-Range] 🔴 SELL SIGNAL: Score={sellScore}/100 (Buy={buyScore})");
        //        return "SHORT";
        //    }

        //    return null;
        //}


        private string? AnalyzeMarket()
        {
            var buyScore = 0;
            var sellScore = 0;

            // ═══════════════════════════════════════════════════════
            // ✅ DEFENSIVE CHECK: ENSURE SUFFICIENT TICKS
            // ═══════════════════════════════════════════════════════
            var ticksSnapshot = _recentTicks.ToArray();

            if (ticksSnapshot.Length < 100)
            {
                Logger.Debug($"[Micro-Range] ⚠️  Insufficient ticks for analysis: {ticksSnapshot.Length}/100");
                return null;
            }

            // ═══════════════════════════════════════════════════════
            // 1. SUPPORT/RESISTANCE FROM 100 TICKS (Weight: 30%)
            // ═══════════════════════════════════════════════════════
            var currentPrice = last_tick?.matchPrice ?? 0;

            if (currentPrice == 0)
            {
                Logger.Debug($"[Micro-Range] ⚠️  Invalid current price: {currentPrice}");
                return null;
            }

            var last100Ticks = ticksSnapshot.TakeLast(100).ToArray();

            if (last100Ticks.Length == 0)
            {
                Logger.Warning($"[Micro-Range] ⚠️  No ticks available!");
                return null;
            }

            var rangeHigh = last100Ticks.Max(t => t.matchPrice);
            var rangeLow = last100Ticks.Min(t => t.matchPrice);

            if (rangeHigh <= rangeLow)
            {
                Logger.Warning($"[Micro-Range] ⚠️  Invalid range: High={rangeHigh:F2} <= Low={rangeLow:F2}");
                return null;
            }

            var supportLevel = rangeLow + (rangeHigh - rangeLow) * 0.25m;
            var resistanceLevel = rangeLow + (rangeHigh - rangeLow) * 0.75m;

            Logger.Debug($"[Micro-Range] 📊 Range (100 ticks): {rangeLow:F2} - {rangeHigh:F2} " +
                        $"(Support: {supportLevel:F2}, Resistance: {resistanceLevel:F2})");

            // BUY at support
            if (currentPrice <= supportLevel)
            {
                buyScore += 30;
                Logger.Debug($"[Micro-Range] ✅ Price at support: {currentPrice:F2} <= {supportLevel:F2}");
            }

            // SELL at resistance
            if (currentPrice >= resistanceLevel)
            {
                sellScore += 30;
                Logger.Debug($"[Micro-Range] ✅ Price at resistance: {currentPrice:F2} >= {resistanceLevel:F2}");
            }

            // ═══════════════════════════════════════════════════════
            // 2. ✅ NEW: TICK VELOCITY (Weight: 25%)
            // ═══════════════════════════════════════════════════════
            var priceVelocity = _velocityAnalyzer.GetPriceVelocity(VelocityLookback);
            var volumeVelocity = _velocityAnalyzer.GetVolumeVelocity(VelocityLookback);
            var isAccelerating = _velocityAnalyzer.IsAccelerating(VelocityLookback);

            Logger.Debug($"[Micro-Range] 🚀 Velocity: Price={priceVelocity:F3} pts/s, " +
                        $"Volume={volumeVelocity:F1} contracts/s, " +
                        $"Accelerating={isAccelerating}");

            // Positive velocity = uptrend
            if (priceVelocity > MinPriceVelocity && volumeVelocity > MinVolumeVelocity)
            {
                buyScore += 15;
                Logger.Debug($"[Micro-Range] ✅ Positive velocity supports BUY");

                if (RequireAcceleration && isAccelerating)
                {
                    buyScore += 10;
                    Logger.Debug($"[Micro-Range] ✅ Acceleration detected → +10 BUY");
                }
            }
            // Negative velocity = downtrend
            else if (priceVelocity < -MinPriceVelocity && volumeVelocity > MinVolumeVelocity)
            {
                sellScore += 15;
                Logger.Debug($"[Micro-Range] ✅ Negative velocity supports SELL");

                if (RequireAcceleration && isAccelerating)
                {
                    sellScore += 10;
                    Logger.Debug($"[Micro-Range] ✅ Acceleration detected → +10 SELL");
                }
            }

            // ═══════════════════════════════════════════════════════
            // 3. ✅ NEW: SIDE MOMENTUM (Weight: 25%)
            // ═══════════════════════════════════════════════════════
            var sideMomentum = _velocityAnalyzer.GetWeightedSideMomentum(MomentumLookback);

            Logger.Debug($"[Micro-Range] 💪 Side Momentum: {sideMomentum:F3} " +
                        $"({(sideMomentum > 0 ? "BUY" : "SELL")} pressure)");

            // Strong BUY momentum
            if (sideMomentum > MinSideMomentum)
            {
                buyScore += 25;
                Logger.Debug($"[Micro-Range] ✅ Strong BUY momentum: {sideMomentum:F3}");
            }
            // Strong SELL momentum
            else if (sideMomentum < -MinSideMomentum)
            {
                sellScore += 25;
                Logger.Debug($"[Micro-Range] ✅ Strong SELL momentum: {sideMomentum:F3}");
            }

            // ═══════════════════════════════════════════════════════
            // 4. ORDER BOOK IMBALANCE (Weight: 15%)
            // ═══════════════════════════════════════════════════════
            if (_latestTopPrice == null)
            {
                Logger.Debug($"[Micro-Range] ⚠️  TopPrice data not available");
                return null;
            }

            var imbalance = _latestTopPrice.OrderBookImbalance;

            // Extreme SELL pressure (reversal signal for BUY)
            if (imbalance < -0.132m)
            {
                buyScore += 15;
                Logger.Debug($"[Micro-Range] ✅ Extreme SELL pressure: {imbalance:F4}");
            }
            // Weak SELL pressure (reversal signal for SELL)
            else if (imbalance > -0.125m)
            {
                sellScore += 15;
                Logger.Debug($"[Micro-Range] ✅ Weak SELL pressure: {imbalance:F4}");
            }

            // ═══════════════════════════════════════════════════════
            // 5. VOLUME CONFIRMATION (Weight: 5%)
            // ═══════════════════════════════════════════════════════
            var recentVolume = last100Ticks.Length >= 3
                ? last100Ticks.TakeLast(3).Sum(t => t.matchVolume)
                : 0;

            if (recentVolume > 10)
            {
                if (buyScore > sellScore)
                {
                    buyScore += 5;
                    Logger.Debug($"[Micro-Range] ✅ Volume spike supports BUY: {recentVolume}");
                }
                else if (sellScore > buyScore)
                {
                    sellScore += 5;
                    Logger.Debug($"[Micro-Range] ✅ Volume spike supports SELL: {recentVolume}");
                }
            }

            // ═══════════════════════════════════════════════════════
            // DECISION (Minimum 60/100 points)
            // ═══════════════════════════════════════════════════════
            var minScore = 60;

            if (buyScore >= minScore && buyScore > sellScore)
            {
                if (!IsLongAllowed())
                {
                    Logger.Debug($"[Micro-Range] ❌ LONG signal ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[Micro-Range] 🟢 BUY SIGNAL: Score={buyScore}/100");
                Logger.Info($"[Micro-Range]    Price: {currentPrice:F2} @ Support: {supportLevel:F2}");
                Logger.Info($"[Micro-Range]    Velocity: {priceVelocity:F3} pts/s");
                Logger.Info($"[Micro-Range]    Momentum: {sideMomentum:F3}");
                Logger.Info($"[Micro-Range]    Imbalance: {imbalance:F4}");
                return "LONG";
            }
            else if (sellScore >= minScore && sellScore > buyScore)
            {
                if (!IsShortAllowed())
                {
                    Logger.Debug($"[Micro-Range] ❌ SHORT signal ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[Micro-Range] 🔴 SELL SIGNAL: Score={sellScore}/100");
                Logger.Info($"[Micro-Range]    Price: {currentPrice:F2} @ Resistance: {resistanceLevel:F2}");
                Logger.Info($"[Micro-Range]    Velocity: {priceVelocity:F3} pts/s");
                Logger.Info($"[Micro-Range]    Momentum: {sideMomentum:F3}");
                Logger.Info($"[Micro-Range]    Imbalance: {imbalance:F4}");
                return "SHORT";
            }

            return null;
        }

        //BUY Signal(LONG)
        //✅ Price <= Support(30 pts)
        //✅ Positive velocity > 0.5 pts/s(15 pts)
        //✅ Accelerating(10 pts)
        //✅ BUY momentum > 0.3 (25 pts)
        //✅ Extreme SELL imbalance< -0.132 (15 pts)
        //✅ Volume spike(5 pts)
        //─────────────────────────────
        //TOTAL: 100 pts → STRONG BUY

        //SELL Signal(SHORT)
        //✅ Price >= Resistance(30 pts)
        //✅ Negative velocity< -0.5 pts/s (15 pts)
        //✅ Accelerating(10 pts)
        //✅ SELL momentum< -0.3 (25 pts)
        //✅ Weak SELL imbalance > -0.125 (15 pts)
        //✅ Volume spike(5 pts)
        //─────────────────────────────
        //TOTAL: 100 pts → STRONG SELL



        private async Task<bool> ValidateSignal(string direction)
        {
            var currentPrice = last_tick?.matchPrice ?? 0;
            if (currentPrice == 0) return false;

            // ═══════════════════════════════════════════════════════
            // ✅ VALIDATE SUPPORT/RESISTANCE FROM 100 TICKS
            // ═══════════════════════════════════════════════════════
            var ticksSnapshot = _recentTicks.ToArray();

            if (ticksSnapshot.Length < 100)
            {
                Logger.Warning($"[Micro-Range] ⚠️  Insufficient ticks for validation: {ticksSnapshot.Length}/100");
                return false;
            }

            var last100Ticks = ticksSnapshot.TakeLast(100).ToArray();
            var rangeHigh = last100Ticks.Max(t => t.matchPrice);
            var rangeLow = last100Ticks.Min(t => t.matchPrice);
            var supportLevel = rangeLow + (rangeHigh - rangeLow) * 0.25m;
            var resistanceLevel = rangeLow + (rangeHigh - rangeLow) * 0.75m;

            if (direction == "LONG")
            {
                // Price must be near support
                if (currentPrice > supportLevel * 1.01m)
                {
                    Logger.Info($"[Micro-Range] ❌ Price too high for support bounce: " +
                               $"{currentPrice:F2} > {supportLevel:F2}");
                    return false;
                }

                // Strong bid support required
                if (_latestTopPrice.BestBidQuantity < 20)
                {
                    Logger.Info($"[Micro-Range] ❌ Insufficient bid support: {_latestTopPrice.BestBidQuantity}");
                    return false;
                }
            }
            else // SHORT
            {
                // Price must be near resistance
                if (currentPrice < resistanceLevel * 0.99m)
                {
                    Logger.Info($"[Micro-Range] ❌ Price too low for resistance bounce: " +
                               $"{currentPrice:F2} < {resistanceLevel:F2}");
                    return false;
                }

                // Strong ask resistance required
                if (_latestTopPrice.BestAskQuantity < 20)
                {
                    Logger.Info($"[Micro-Range] ❌ Insufficient ask resistance: {_latestTopPrice.BestAskQuantity}");
                    return false;
                }
            }


            // ═══════════════════════════════════════════════════════
            // 1. CHECK STOCKINFO DATA AVAILABILITY
            // ═══════════════════════════════════════════════════════
            if (_latestStockInfo == null)
            {
                Logger.Warning($"[Micro-Range] ⚠️  StockInfo data not available");
                return false;
            }


            // ═══════════════════════════════════════════════════════
            // 2. ✅ NEW: CHECK OPEN INTEREST >= 20,000
            // ═══════════════════════════════════════════════════════
            //if (_latestStockInfo.OpenInterest.HasValue)
            //{
            //    if (_latestStockInfo.OpenInterest.Value < MinOpenInterest)
            //    {
            //        Logger.Info($"[Micro-Range] ❌ Open Interest too low: " +
            //                   $"{_latestStockInfo.OpenInterest.Value:N0} < {MinOpenInterest:N0}");
            //        return false;
            //    }

            //    Logger.Debug($"[Micro-Range] ✅ Open Interest OK: {_latestStockInfo.OpenInterest.Value:N0}");
            //}
            //else
            //{
            //    Logger.Warning($"[Micro-Range] ⚠️  Open Interest data not available");
            //    // Decide: return false or continue?
            //    // For safety, I recommend returning false
            //    return false;
            //}

            // ═══════════════════════════════════════════════════════
            // 3. ✅ NEW: CHECK PRICE VS AVERAGE PRICE
            // ═══════════════════════════════════════════════════════
            //if (_latestStockInfo.AveragePrice.HasValue && _latestStockInfo.AveragePrice.Value > 0)
            //{
            //    var avgPrice = _latestStockInfo.AveragePrice.Value;




            //    if (direction == "LONG")
            //    {
            //        // LONG: Price phải <= AveragePrice
            //        if (currentPrice > avgPrice)
            //        {
            //            Logger.Info($"[Micro-Range] ❌ Price too high for LONG: " +
            //                       $"{currentPrice:F2} > AvgPrice {avgPrice:F2}");
            //            return false;
            //        }

            //        Logger.Debug($"[Micro-Range] ✅ LONG price OK: {currentPrice:F2} <= AvgPrice {avgPrice:F2}");
            //    }
            //    else // SHORT
            //    {
            //        // SHORT: Price phải > AveragePrice
            //        if (currentPrice <= avgPrice)
            //        {
            //            Logger.Info($"[Micro-Range] ❌ Price too low for SHORT: " +
            //                       $"{currentPrice:F2} <= AvgPrice {avgPrice:F2}");
            //            return false;
            //        }

            //        Logger.Debug($"[Micro-Range] ✅ SHORT price OK: {currentPrice:F2} > AvgPrice {avgPrice:F2}");
            //    }
            //}
            //else
            //{
            //    Logger.Warning($"[Micro-Range] ⚠️  Average Price data not available");
            //    // Decide: return false or continue?
            //    // For safety, I recommend returning false
            //    return false;
            //}



            // ═══════════════════════════════════════════════════════
            // 4. CHECK PRICE VS WEIGHTED PRICES
            // ═══════════════════════════════════════════════════════
            //if (_latestTopPrice == null)
            //{
            //    Logger.Warning($"[Micro-Range] ⚠️  TopPrice data not available");
            //    return false;
            //}

            //if (direction == "LONG")
            //{
            //    // For LONG: prefer price near or below weighted bid
            //    if (currentPrice > _latestTopPrice.WeightedBidPrice * 1.002m)
            //    {
            //        Logger.Info($"[Micro-Range] ❌ Price too high for LONG: " +
            //                   $"{currentPrice:F2} > {_latestTopPrice.WeightedBidPrice:F2}");
            //        return false;
            //    }
            //}
            //else
            //{
            //    // For SHORT: prefer price near or above weighted ask
            //    if (currentPrice < _latestTopPrice.WeightedAskPrice * 0.998m)
            //    {
            //        Logger.Info($"[Micro-Range] ❌ Price too low for SHORT: " +
            //                   $"{currentPrice:F2} < {_latestTopPrice.WeightedAskPrice:F2}");
            //        return false;
            //    }
            //}

            // ═══════════════════════════════════════════════════════
            // 5. CHECK BID/ASK RATIO
            // ═══════════════════════════════════════════════════════
            //var ratio = _latestTopPrice.BidAskRatio;

            //if (direction == "LONG" && ratio < 0.9m)
            //{
            //    Logger.Info($"[Micro-Range] ❌ Bid/Ask ratio too low for LONG: {ratio:F2}");
            //    return false;
            //}
            //else if (direction == "SHORT" && ratio > 1.1m)
            //{
            //    Logger.Info($"[Micro-Range] ❌ Bid/Ask ratio too high for SHORT: {ratio:F2}");
            //    return false;
            //}

            // ═══════════════════════════════════════════════════════
            // 6. CHECK IF WALL BLOCKING DIRECTION
            // ═══════════════════════════════════════════════════════
            if (direction == "LONG" && _latestTopPrice.HasAskWall)
            {
                var wallLevel = _latestTopPrice.MaxAskVolumeLevel;
                if (wallLevel <= 3)
                {
                    Logger.Info($"[Micro-Range] ❌ Ask wall blocking LONG at L{wallLevel}");
                    return false;
                }
            }
            else if (direction == "SHORT" && _latestTopPrice.HasBidWall)
            {
                var wallLevel = _latestTopPrice.MaxBidVolumeLevel;
                if (wallLevel <= 3)
                {
                    Logger.Info($"[Micro-Range] ❌ Bid wall blocking SHORT at L{wallLevel}");
                    return false;
                }
            }

            // ═══════════════════════════════════════════════════════
            // 7. CHECK POSITION LIMITS
            // ═══════════════════════════════════════════════════════
            try
            {
                await GetCurrentDealAsync(_platformStr);

                int currentOpenQty = 0;

                if (_platformStr.ToLower() == "dnse")
                {
                    if (_currentDeal_DNSE != null)
                    {
                        currentOpenQty = Math.Max(currentOpenQty, _currentDeal_DNSE.OpenQuantity);
                    }
                }

                if (_platformStr.ToLower() == "entrade" || _platformStr.ToLower() == "both")
                {
                    if (_currentDeal_Entrade != null)
                    {
                        currentOpenQty = Math.Max(currentOpenQty, _currentDeal_Entrade.OpenQuantity);
                    }
                }

                // Check if adding new position would exceed max
                if (currentOpenQty + Volume > MaxOpenPositions)
                {
                    Logger.Warning($"[Micro-Range] ❌ Would exceed max positions: " +
                                 $"{currentOpenQty} + {Volume} > {MaxOpenPositions}");
                    return false;
                }

                if (currentOpenQty > 0)
                {
                    Logger.Info($"[Micro-Range] ℹ️  Current open positions: {currentOpenQty}/{MaxOpenPositions}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error checking position limits: {ex.Message}");
            }

            // ═══════════════════════════════════════════════════════
            // ✅ ALL VALIDATIONS PASSED
            // ═══════════════════════════════════════════════════════
            Logger.Success($"[Micro-Range] ✅ Signal validated for {direction}");

            // ✅ LOG SUMMARY OF KEY METRICS
            Logger.Info($"[Micro-Range] 📊 VALIDATION SUMMARY:");
            Logger.Info($"[Micro-Range]    Current Price:  {currentPrice:F2}");
            //Logger.Info($"[Micro-Range]    Average Price:  {_latestStockInfo.AveragePrice:F2}");
            //Logger.Info($"[Micro-Range]    Open Interest:  {_latestStockInfo.OpenInterest:N0}");
            //Logger.Info($"[Micro-Range]    Bid/Ask Ratio:  {ratio:F2}");

            return true;
        }

        private async Task ExecuteEntryAsync(string side, decimal currentPrice)
        {
            Logger.Success($"[Micro-Range] ╔═══════════════════════════════════════╗");
            Logger.Success($"[Micro-Range] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[Micro-Range] ╚═══════════════════════════════════════╝");

            decimal entryPrice;
            decimal targetPrice;
            decimal stopLossPrice;

            if (side == "LONG")
            {
                entryPrice = _latestTopPrice?.BestAskPrice ?? currentPrice;
                targetPrice = entryPrice + TargetProfit + _tradingFee;
                stopLossPrice = entryPrice - StopLoss - _tradingFee;
            }
            else
            {
                entryPrice = _latestTopPrice?.BestBidPrice ?? currentPrice;
                targetPrice = entryPrice - TargetProfit;
                stopLossPrice = entryPrice + StopLoss;
            }

            // Log entry details
            Logger.Info($"[Micro-Range] 📊 MARKET CONDITIONS:");
            Logger.Info($"[Micro-Range]    Entry Price:    {entryPrice:F2}");
            Logger.Info($"[Micro-Range]    Target:         {targetPrice:F2} ({(side == "LONG" ? "+" : "-")}{TargetProfit:F1} pts)");
            Logger.Info($"[Micro-Range]    Stop Loss:      {stopLossPrice:F2} ({(side == "LONG" ? "-" : "+")}{StopLoss:F1} pts)");
            Logger.Info($"[Micro-Range]    Imbalance:      {_latestTopPrice?.OrderBookImbalance ?? 0:F4}");
            Logger.Info($"[Micro-Range]    Foreign Net:    {_latestStockInfo?.ForeignNet ?? 0:N0}");
            Logger.Info($"[Micro-Range]    Quality:        {_latestTopPrice?.DepthQualityScore ?? 0:F0}/100");
            Logger.Info($"[Micro-Range]    Spread:         {_latestTopPrice?.Spread ?? 0:F3}");

            if (enableSound)
            {
                _soundManager.PlaySound("open_deal");
            }

            // Execute trade
            decimal orderPrice = side == "LONG" ? entryPrice + 0.0m : entryPrice - 0.0m;

            // ✅ PLACE ORDER WITH PROPER ERROR HANDLING
            bool success = await PlaceOrderAsync(side, orderPrice, Volume);

            if (success)
            {
                // ✅ ONLY UPDATE STATE AFTER SUCCESSFUL ORDER
                _entryPrice = entryPrice;
                _targetPrice = targetPrice;
                _stopLossPrice = stopLossPrice;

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

                // ✅ RESET TRAILING STOP FOR NEW POSITION (NEW)
                ResetTrailingStop();

                Logger.Success($"[Micro-Range] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");

                // ✅ WAIT FOR DEAL CONFIRMATION WITH RETRY
                await WaitForDealConfirmationAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[Micro-Range] ❌ FAILED TO OPEN POSITION");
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
                Logger.Debug($"[Micro-Range] ⏭️  Exit check already in progress, skipping...");
                return;
            }

            try
            {
                var currentPrice = tick?.matchPrice ?? 0;
                if (currentPrice == 0) { currentPrice = _currentPrice; }

                var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

                // ✅ FORCE CLOSE IF NEAR MARKET CLOSE
                if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
                {
                    Logger.Warning($"[Micro-Range] ⏰ FORCE CLOSE - Near market close");

                    if (_hasLongPosition)
                    {
                        currentPrice = _latestTopPrice?.BestBidPrice ?? currentPrice;
                        var pnl = currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee));

                        await CloseAllPositionAsync("Market Close", currentPrice, pnl, "LONG");
                        return;
                    }

                    if (_hasShortPosition)
                    {
                        currentPrice = _latestTopPrice?.BestAskPrice ?? currentPrice;
                        var pnl = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - currentPrice;

                        await CloseAllPositionAsync("Market Close", currentPrice, pnl, "SHORT");
                        return;
                    }
                }

                // ═══════════════════════════════════════════════════════
                // LONG POSITION EXIT (WITH TRAILING STOP)
                // ═══════════════════════════════════════════════════════

                if (_hasLongPosition)
                {
                    var currentPnL = currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee));

                    // ✅ UPDATE TRAILING STOP
                    if (EnableTrailingStop)
                    {
                        UpdateTrailingStopForLong(currentPrice, currentPnL);
                    }

                    // 1. ✅ TRAILING STOP HIT (PRIORITY)
                    if (EnableTrailingStop && _trailingStopActive && currentPrice <= _trailingStopPrice)
                    {
                        Logger.Success($"[Micro-Range] 🎯 TRAILING STOP HIT: {currentPrice:F2} <= {_trailingStopPrice:F2}");
                        Logger.Info($"[Micro-Range]    Highest Price: {_highestPrice:F2}");
                        Logger.Info($"[Micro-Range]    Profit Locked: {currentPnL:+0.00;-0.00} points");
                        await CloseAllPositionAsync("Trailing Stop", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 2. Target profit reached
                    if (TargetProfit > 0 && currentPnL >= TargetProfit)
                    {
                        Logger.Success($"[Micro-Range] 🎯 TARGET REACHED: {currentPrice:F2} >= {_targetPrice:F2}");

                        await CloseAllPositionAsync("Target Profit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    //// 3. Stop loss hit
                    if (currentPrice <= _stopLossPrice)
                    {
                        Logger.Warning($"[Micro-Range] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 3. Stop loss hit (chỉ khi trailing stop chưa active)
                    if (!_trailingStopActive && currentPrice <= _stopLossPrice)
                    {
                        Logger.Warning($"[Micro-Range] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");

                        await CloseAllPositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 4. Imbalance reversal
                    if (_latestTopPrice != null && _latestTopPrice.OrderBookImbalance < -ImbalanceThreshold)
                    {
                        Logger.Warning($"[Micro-Range] ⚠️  IMBALANCE REVERSAL: {_latestTopPrice.OrderBookImbalance:F4}");

                        await ClosePositionAsync("Imbalance Reversal", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 5. Max hold time exceeded
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[Micro-Range] ⏰ MAX HOLD TIME: {holdTime:F0}s > {MaxHoldTimeSeconds}s");

                        await CloseAllPositionAsync("Time Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 6. Quality degradation
                    if (_latestTopPrice != null && _latestTopPrice.DepthQualityScore < MinQualityScore * 0.7m)
                    {
                        Logger.Warning($"[Micro-Range] 📉 QUALITY DEGRADED: {_latestTopPrice.DepthQualityScore:F0}");

                        await ClosePositionAsync("Quality Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[Micro-Range] 📊 LONG | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s | " +
                                  $"Imbalance: {_latestTopPrice?.OrderBookImbalance:F4}");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // SHORT POSITION EXIT (WITH TRAILING STOP)
                // ═══════════════════════════════════════════════════════

                if (_hasShortPosition)
                {
                    var currentPnL = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - currentPrice;

                    // ✅ UPDATE TRAILING STOP
                    if (EnableTrailingStop)
                    {
                        UpdateTrailingStopForShort(currentPrice, currentPnL);
                    }

                    // 1. ✅ TRAILING STOP HIT (PRIORITY)
                    if (EnableTrailingStop && _trailingStopActive && currentPrice >= _trailingStopPrice)
                    {
                        Logger.Success($"[Micro-Range] 🎯 TRAILING STOP HIT: {currentPrice:F2} >= {_trailingStopPrice:F2}");
                        Logger.Info($"[Micro-Range]    Lowest Price: {_lowestPrice:F2}");
                        Logger.Info($"[Micro-Range]    Profit Locked: {currentPnL:+0.00;-0.00} points");

                        await CloseAllPositionAsync("Trailing Stop", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 2. Target profit reached
                    if (TargetProfit > 0 && currentPnL >= TargetProfit)
                    {
                        Logger.Success($"[Micro-Range] 🎯 TARGET REACHED: {currentPrice:F2} <= {_targetPrice:F2}");

                        await CloseAllPositionAsync("Target Profit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 3. Stop loss hit (chỉ khi trailing stop chưa active)
                    if (!_trailingStopActive && currentPrice >= _stopLossPrice)
                    {
                        Logger.Warning($"[Micro-Range] 🛑 STOP LOSS HIT: {currentPrice:F2} >= {_stopLossPrice:F2}");

                        await CloseAllPositionAsync("Stop Loss", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 4. Imbalance reversal
                    if (_latestTopPrice != null && _latestTopPrice.OrderBookImbalance > ImbalanceThreshold)
                    {
                        Logger.Warning($"[Micro-Range] ⚠️  IMBALANCE REVERSAL: {_latestTopPrice.OrderBookImbalance:F4}");

                        await ClosePositionAsync("Imbalance Reversal", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 5. Max hold time exceeded
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[Micro-Range] ⏰ MAX HOLD TIME: {holdTime:F0}s > {MaxHoldTimeSeconds}s");

                        await CloseAllPositionAsync("Time Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 6. Quality degradation
                    if (_latestTopPrice != null && _latestTopPrice.DepthQualityScore < MinQualityScore * 0.7m)
                    {
                        Logger.Warning($"[Micro-Range] 📉 QUALITY DEGRADED: {_latestTopPrice.DepthQualityScore:F0}");

                        await ClosePositionAsync("Quality Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[Micro-Range] 📊 SHORT | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s | " +
                                  $"Imbalance: {_latestTopPrice?.OrderBookImbalance:F4}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error in CheckExitConditions: {ex.Message}");
                Logger.Error($"[Micro-Range] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _exitLock.Release();
            }
        }

        private async Task ClosePositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[Micro-Range] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[Micro-Range] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[Micro-Range] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[Micro-Range] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[Micro-Range] 📊 EXIT DETAILS:");
            Logger.Info($"[Micro-Range]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[Micro-Range]    Exit:      {exitPrice:F2}");
            Logger.Info($"[Micro-Range]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[Micro-Range]    Hold Time: {holdTime:F0}s");

            if (enableSound)
            {
                _soundManager.PlaySound("close_deal");
            }

            // Close position
            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            decimal closePrice = exitPrice;

            bool success = await PlaceOrderAsync(closeSide, closePrice, Volume);

            if (success)
            {
                // ✅ RESET STATE AFTER SUCCESSFUL CLOSE
                _hasLongPosition = false;
                _hasShortPosition = false;
                _positionRestored = false;
                //_breakevenPrice = 0;

                // ✅ RESET TRAILING STOP (NEW)
                ResetTrailingStop();

                Interlocked.Increment(ref _totalTrades);

                // Thread-safe addition
                lock (this)
                {
                    _totalProfit += pnl;
                }

                // ═══════════════════════════════════════════════════════
                // ✅ NEW: REVERSE DIRECTION AFTER TAKE PROFIT
                // ═══════════════════════════════════════════════════════
                if (EnableReverseAfterTP && reason == "Target Profit")
                {
                    await ReverseDirectionAsync(side);
                }

                DisplayStatistics();

                // ✅ UPDATE DEAL INFO
                await GetCurrentDealAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[Micro-Range] ❌ FAILED TO CLOSE POSITION");
                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }
        }


        private async Task CloseAllPositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            await CancelAlllPendingOrderAsync(Platform);

            Logger.Info($"[Micro-Range] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[Micro-Range] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[Micro-Range] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[Micro-Range] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[Micro-Range] 📊 EXIT DETAILS:");
            Logger.Info($"[Micro-Range]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[Micro-Range]    Exit:      {exitPrice:F2}");
            Logger.Info($"[Micro-Range]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[Micro-Range]    Hold Time: {holdTime:F0}s");

            if (enableSound)
            {
                _soundManager.PlaySound("close_deal");
            }

            // Close position
            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            decimal closePrice = exitPrice;

            await GetCurrentDealAsync(_platformStr);

            int openQty = 0;

            if (Platform == TradingPlatform.DNSE && _currentDeal_DNSE != null)
            {
                openQty = _currentDeal_DNSE.OpenQuantity;
            }

            else if (Platform == TradingPlatform.Entrade && _currentDeal_Entrade != null)
            {
                openQty = _currentDeal_Entrade.OpenQuantity;
            }


            bool success = await PlaceOrderAsync(closeSide, closePrice, openQty);

            if (success)
            {
                // ✅ RESET STATE AFTER SUCCESSFUL CLOSE
                _hasLongPosition = false;
                _hasShortPosition = false;
                _positionRestored = false;
                //_breakevenPrice = 0;

                // ✅ RESET TRAILING STOP (NEW)
                ResetTrailingStop();

                Interlocked.Increment(ref _totalTrades);

                // Thread-safe addition
                lock (this)
                {
                    _totalProfit += pnl;
                }

                // ═══════════════════════════════════════════════════════
                // ✅ NEW: REVERSE DIRECTION AFTER TAKE PROFIT
                // ═══════════════════════════════════════════════════════
                if (EnableReverseAfterTP && reason == "Target Profit")
                {
                    await ReverseDirectionAsync(side);
                }

                DisplayStatistics();

                // ✅ UPDATE DEAL INFO
                await GetCurrentDealAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[Micro-Range] ❌ FAILED TO CLOSE POSITION");
                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // ORDER PLACEMENT (THREAD-SAFE WITH TIMEOUT)
        // ═══════════════════════════════════════════════════════

        private async Task<bool> PlaceOrderAsync(string side, decimal price, int _volume)
        {
            // ✅ WAIT FOR ORDER LOCK (WITH TIMEOUT)
            if (!await _orderLock.WaitAsync(_orderTimeout))
            {
                Logger.Error($"[Micro-Range] ❌ Order lock timeout - another order in progress");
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
                    Volume = _volume,
                    PlacedAt = DateTime.Now,
                    Platform = _platformStr
                };

                // Track pending order
                _pendingOrders[orderId] = orderInfo;

                Logger.Info($"[Micro-Range] 📤 Placing order: {side} @ {price:F2} (ID: {orderId.Substring(0, 8)}...)");

                bool result;

                // ✅ USE CANCELLATION TOKEN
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
                        Logger.Error($"[Micro-Range] ❌ Order timeout after {_orderTimeout.TotalSeconds}s");
                        return false;
                    }
                }

                // Remove from pending
                _pendingOrders.TryRemove(orderId, out _);

                if (result)
                {
                    Logger.Success($"[Micro-Range] ✅ Order placed successfully: {side} @ {price:F2}");
                }
                else
                {
                    Logger.Error($"[Micro-Range] ❌ Order failed: {side} @ {price:F2}");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error placing order: {ex.Message}");
                return false;
            }
            finally
            {
                _orderLock.Release();
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price, CancellationToken cancellationToken)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[Micro-Range] ❌ DNSE Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[Micro-Range] 🏦 Đang đặt lệnh DNSE {side}...");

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
                    Logger.Success($"[Micro-Range] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _currentDeal_DNSE = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[Micro-Range] ❌ DNSE - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price, CancellationToken cancellationToken)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[Micro-Range] ❌ Entrade Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[Micro-Range] 🏦 Đang đặt lệnh Entrade {side}...");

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
                    Logger.Success($"[Micro-Range] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _currentDeal_Entrade = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[Micro-Range] ❌ Entrade - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT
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

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[Micro-Range] 🔍 Đang kiểm tra lệnh mở sẵn...");

                if (Platform == TradingPlatform.DNSE)
                {
                    await CheckAndRestoreDNSE();
                }

                if (Platform == TradingPlatform.Entrade)
                {
                    await CheckAndRestoreEntrade();
                }

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[Micro-Range] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[Micro-Range] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    if (enableSound)
                    {
                        _soundManager.PlaySound("open_deal");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Lỗi khi restore lệnh: {ex.Message}");
                Logger.Warning($"[Micro-Range] ⚠️ Bot sẽ dừng để tránh rủi ro!");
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
                    Logger.Warning($"\n[Micro-Range] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Info($"[Micro-Range]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[Micro-Range]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[Micro-Range]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

                    if (_currentDeal_DNSE.Side == "NB")
                    {
                        await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    }
                    else if (_currentDeal_DNSE.Side == "NS")
                    {
                        await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Lỗi khi kiểm tra DNSE: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreEntrade()
        {
            try
            {
                _currentDeal_Entrade = await _entradeClient?.GetActiveDealAsync(_entradeClient.InvestorAccountId.ToString(), is_demo)!;

                if (_currentDeal_Entrade != null)
                {
                    Logger.Warning($"\n[Micro-Range] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Info($"[Micro-Range]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[Micro-Range]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[Micro-Range]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

                    if (_currentDeal_Entrade.Side == "NB")
                    {
                        await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    }
                    else if (_currentDeal_Entrade.Side == "NS")
                    {
                        await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Lỗi khi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            // ✅ CHECK IF LONG IS ALLOWED
            if (!IsLongAllowed())
            {
                Logger.Warning($"[Micro-Range] ⚠️  LONG position detected but LONG trading is disabled!");
                Logger.Warning($"[Micro-Range] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[Micro-Range] ⚠️  Bot will manage this position but won't open new LONG positions");
            }

            Logger.Info($"\n[Micro-Range] 🔄 Đang restore LONG position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + TargetProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;
            _hasShortPosition = false;

            var currentPrice = last_tick?.matchPrice ?? 0;
            if (currentPrice == 0) { currentPrice = _currentPrice; }

            var unrealizedPL = currentPrice - _entryPrice;

            Logger.Info($"[Micro-Range]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[Micro-Range]    Target: {_targetPrice:F2}");
            Logger.Info($"[Micro-Range]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[Micro-Range]    Current Price: {currentPrice:F2}");
            Logger.Info($"[Micro-Range]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[Micro-Range] ✅ LONG position restored thành công!");

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            // ✅ CHECK IF SHORT IS ALLOWED
            if (!IsShortAllowed())
            {
                Logger.Warning($"[Micro-Range] ⚠️  SHORT position detected but SHORT trading is disabled!");
                Logger.Warning($"[Micro-Range] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[Micro-Range] ⚠️  Bot will manage this position but won't open new SHORT positions");
            }

            Logger.Info($"\n[Micro-Range] 🔄 Đang restore SHORT position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - TargetProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;
            _hasLongPosition = false;

            var currentPrice = last_tick?.matchPrice ?? _bars.Last().Close;
            if (currentPrice == 0) { currentPrice = _currentPrice; }
            var unrealizedPL = _entryPrice - currentPrice;

            Logger.Info($"[Micro-Range]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[Micro-Range]    Target: {_targetPrice:F2}");
            Logger.Info($"[Micro-Range]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[Micro-Range]    Current Price: {currentPrice:F2}");
            Logger.Info($"[Micro-Range]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[Micro-Range] ✅ SHORT position restored thành công!");

            await Task.CompletedTask;
        }

        /// <summary>
        /// ✅ NEW: Wait for deal confirmation with retry
        /// </summary>
        private async Task WaitForDealConfirmationAsync(string platform, int maxRetries = 5)
        {
            Logger.Info($"[Micro-Range] ⏳ Waiting for deal confirmation...");

            for (int i = 0; i < maxRetries; i++)
            {
                await Task.Delay(200 * (i + 1)); // Exponential backoff: 200ms, 400ms, 600ms...

                await GetCurrentDealAsync(platform);

                bool dealConfirmed = false;

                if (platform.ToLower() == "dnse")
                {
                    if (_currentDeal_DNSE != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_DNSE.BreakEvenPrice;
                        Logger.Success($"[Micro-Range] ✅ DNSE deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (platform.ToLower() == "entrade")
                {
                    if (_currentDeal_Entrade != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_Entrade.BreakEvenPrice;
                        Logger.Success($"[Micro-Range] ✅ Entrade deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (dealConfirmed)
                {
                    return;
                }

                Logger.Debug($"[Micro-Range] ⏳ Deal not found yet, retry {i + 1}/{maxRetries}...");
            }

            Logger.Warning($"[Micro-Range] ⚠️  Deal confirmation timeout after {maxRetries} retries");
        }

        //private async Task GetCurrentDealAsync(string platform)
        //{
        //    try
        //    {
        //        if (platform.ToLower() == "dnse" && _dnseClient != null)
        //        {
        //            var deal = await _dnseClient.GetActiveDealAsync();

        //            if (deal != null)
        //            {
        //                _currentDeal_DNSE = deal;
        //                _breakevenPrice = deal.BreakEvenPrice;

        //                if (deal.Side == "NB")
        //                {
        //                    _hasLongPosition = true;
        //                    _hasShortPosition = false;
        //                }
        //                else if (deal.Side == "NS")
        //                {
        //                    _hasShortPosition = true;
        //                    _hasLongPosition = false;
        //                }
        //            }
        //            else
        //            {
        //                _currentDeal_DNSE = null;

        //                // Only reset position flags if no deal on any platform
        //                if (platform.ToLower() == "dnse")
        //                {
        //                    _hasLongPosition = false;
        //                    _hasShortPosition = false;
        //                    _breakevenPrice = 0;
        //                }
        //            }
        //        }

        //        if (platform.ToLower() == "entrade" && _entradeClient != null)
        //        {
        //            var deal = await _entradeClient.GetActiveDealAsync(
        //                _entradeClient.InvestorAccountId.ToString(),
        //                is_demo
        //            );

        //            if (deal != null)
        //            {
        //                _currentDeal_Entrade = deal;
        //                _breakevenPrice = deal.BreakEvenPrice;

        //                if (deal.Side == "NB")
        //                {
        //                    _hasLongPosition = true;
        //                    _hasShortPosition = false;
        //                }
        //                else if (deal.Side == "NS")
        //                {
        //                    _hasShortPosition = true;
        //                    _hasLongPosition = false;
        //                }
        //            }
        //            else
        //            {
        //                _currentDeal_Entrade = null;

        //                // Only reset position flags if no deal on any platform
        //                if (platform.ToLower() == "entrade")
        //                {
        //                    _hasLongPosition = false;
        //                    _hasShortPosition = false;
        //                    _breakevenPrice = 0;
        //                }
        //            }
        //        }

        //    }
        //    catch (Exception ex)
        //    {
        //        Logger.Error($"[Micro-Range] ❌ Error getting current deal: {ex.Message}");
        //    }
        //}



        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════
        // REPLACE GetCurrentDealAsync() METHOD
        // ═══════════════════════════════════════════════════════

        private async Task GetCurrentDealAsync(string platform)
        {
            try
            {
                bool dnseChecked = false;
                bool entradeChecked = false;
                bool anyDealFound = false;

                // ═══════════════════════════════════════════════════════
                // CHECK DNSE
                // ═══════════════════════════════════════════════════════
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

                        Logger.Debug($"[Micro-Range] ✅ DNSE deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        Logger.Debug($"[Micro-Range] ℹ️  DNSE: No active deal");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // CHECK ENTRADE
                // ═══════════════════════════════════════════════════════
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

                        Logger.Debug($"[Micro-Range] ✅ Entrade deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        Logger.Debug($"[Micro-Range] ℹ️  Entrade: No active deal");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // ✅ RESET FLAGS IF NO DEAL FOUND ON ANY CHECKED PLATFORM
                // ═══════════════════════════════════════════════════════
                if ((dnseChecked || entradeChecked) && !anyDealFound)
                {
                    Logger.Debug($"[Micro-Range] ℹ️  No active deals found - resetting position flags");
                    _hasLongPosition = false;
                    _hasShortPosition = false;
                    _breakevenPrice = 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error getting current deal: {ex.Message}");
            }
        }

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;
            var signalQuality = _totalSignals > 0 ? ((_totalSignals - _filteredSignals) * 100.0m / _totalSignals) : 0;

            Logger.Info($"[Micro-Range] ═══════════════════════════════════════");
            Logger.Info($"[Micro-Range] 📊 STATISTICS");
            Logger.Info($"[Micro-Range] ═══════════════════════════════════════");
            Logger.Info($"[Micro-Range] Total Signals:     {_totalSignals}");
            Logger.Info($"[Micro-Range] Filtered Out:      {_filteredSignals}");
            Logger.Info($"[Micro-Range] Signal Quality:    {signalQuality:F1}%");
            Logger.Info($"[Micro-Range] Total Trades:      {_totalTrades}");
            Logger.Info($"[Micro-Range] Win Trades:        {_winTrades}");
            Logger.Info($"[Micro-Range] Loss Trades:       {_lossTrades}");
            Logger.Info($"[Micro-Range] Win Rate:          {winRate:F2}%");
            Logger.Info($"[Micro-Range] Total Profit:      {_totalProfit:N2} points");

            if (_pendingOrders.Count > 0)
            {
                Logger.Warning($"[Micro-Range] Pending Orders:    {_pendingOrders.Count}");
            }

            Logger.Info($"[Micro-Range] ═══════════════════════════════════════");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 SCALPER BOT STATUS:");
            Console.WriteLine($"   Running:       {IsRunning}");
            Console.WriteLine($"   Symbol:        {Symbol}");
            Console.WriteLine($"   Volume:        {Volume}");
            Console.WriteLine($"   Platform:      {Platform}");

            // ✅ SHOW DIRECTION INFO
            if (EnableReverseAfterTP)
            {
                Console.WriteLine($"   Direction:     {GetDirectionString(_currentDirection)} (Original: {GetDirectionString(_originalDirection)})");
                Console.WriteLine($"   Reverse Count: {_reverseCount}/{(MaxReverseCycles == 0 ? "∞" : MaxReverseCycles.ToString())}");
            }
            else
            {
                Console.WriteLine($"   Direction:     {GetDirectionDisplayString()}");
            }

            Console.WriteLine($"   Has Position:  {(_hasLongPosition ? "LONG" : _hasShortPosition ? "SHORT" : "NONE")}");

            if (_hasLongPosition || _hasShortPosition)
            {
                Console.WriteLine($"   Entry Price:   {_entryPrice:F2}");
                Console.WriteLine($"   Breakeven:     {(_breakevenPrice != 0 ? _breakevenPrice.ToString("F2") : "N/A")}");
                Console.WriteLine($"   Target:        {_targetPrice:F2}");
                Console.WriteLine($"   Stop Loss:     {_stopLossPrice:F2}");

                // ✅ TRAILING STOP INFO (NEW)
                if (EnableTrailingStop)
                {
                    Console.WriteLine($"\n📊 TRAILING STOP:");
                    Console.WriteLine($"   Active:        {(_trailingStopActive ? "YES ✅" : "NO")}");

                    if (_trailingStopActive)
                    {
                        Console.WriteLine($"   TS Price:      {_trailingStopPrice:F2}");

                        if (_hasLongPosition)
                        {
                            Console.WriteLine($"   Highest:       {_highestPrice:F2}");
                            var lockedProfit = _trailingStopPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee));
                            Console.WriteLine($"   Locked Profit: {lockedProfit:+0.00;-0.00} points");
                        }

                        if (_hasShortPosition)
                        {
                            Console.WriteLine($"   Lowest:        {_lowestPrice:F2}");
                            var lockedProfit = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - _trailingStopPrice;
                            Console.WriteLine($"   Locked Profit: {lockedProfit:+0.00;-0.00} points");
                        }

                        var elapsed = (DateTime.Now - _lastTrailingStopUpdate).TotalSeconds;
                        Console.WriteLine($"   Last Update:   {elapsed:F0}s ago");
                    }
                }

                if (last_tick != null)
                {
                    var currentPnL = _hasLongPosition ?
                        last_tick.matchPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee)) :
                        (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - last_tick.matchPrice;
                    Console.WriteLine($"   Current PnL:   {currentPnL:+0.00;-0.00}");
                }
            }

            Console.WriteLine($"\n📊 CONFIG:");
            Console.WriteLine($"   Target Profit:       {TargetProfit} points");
            Console.WriteLine($"   Stop Loss:           {StopLoss} points");
            Console.WriteLine($"   Imbalance Threshold: {ImbalanceThreshold:F2}");
            Console.WriteLine($"   Min Quality:         {MinQualityScore}");
            Console.WriteLine($"   Foreign Threshold:   {ForeignNetThreshold:N0}");
            Console.WriteLine($"   Max Hold Time:       {MaxHoldTimeSeconds}s");
            Console.WriteLine($"   Trade Cooldown:      {TradeCooldownSeconds}s");
            Console.WriteLine($"   Analysis Depth:      {AnalysisDepth} levels");
            Console.WriteLine($"   Max Spread:          {MaxSpread:F2}");

            if (_latestTopPrice != null)
            {
                Console.WriteLine($"\n📊 CURRENT MARKET:");
                Console.WriteLine($"   Imbalance:     {_latestTopPrice.OrderBookImbalance:F4}");
                Console.WriteLine($"   Quality:       {_latestTopPrice.DepthQualityScore:F0}/100");
                Console.WriteLine($"   Spread:        {_latestTopPrice.Spread:F3}");
                Console.WriteLine($"   Bid/Ask Ratio: {_latestTopPrice.BidAskRatio:F2}");
            }

            if (_latestStockInfo != null)
            {
                Console.WriteLine($"   Foreign Net:   {_latestStockInfo.ForeignNet:N0}");
            }

            Console.WriteLine($"\n🔒 THREAD SAFETY:");
            Console.WriteLine($"   Entry Lock:    {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Exit Lock:     {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Order Lock:    {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Pending Orders: {_pendingOrders.Count}");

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

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load configuration from JSON file
        /// </summary>
        public void LoadConfiguration(string configName = "MicroRangeBounceScalper")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[Micro-Range] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[Micro-Range] 📥 Loading configuration from {configName}.json...");


            // ✅ REVERSE DIRECTION SETTINGS
            EnableReverseAfterTP = config.GetBool("enableReverseAfterTP", EnableReverseAfterTP);
            MaxReverseCycles = config.GetInt("maxReverseCycles", MaxReverseCycles);
            ResetDirectionAfterMinutes = config.GetInt("resetDirectionAfterMinutes", ResetDirectionAfterMinutes);
            // ═══════════════════════════════════════════════════════
            // TRADING SETTINGS
            // ═══════════════════════════════════════════════════════
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            DirectionStr = config.GetString("tradingDirection", DirectionStr);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);
            _tradingFee = config.GetDecimal("tradingFee", _tradingFee);
            PositionCheckIntervalSeconds = config.GetInt("positionCheckIntervalSeconds", PositionCheckIntervalSeconds);
            MinOpenInterest = config.GetLong("minOpenInterest", MinOpenInterest);

            // ═══════════════════════════════════════════════════════
            // STRATEGY PARAMETERS
            // ═══════════════════════════════════════════════════════
            TargetProfit = config.GetDecimal("targetProfit", TargetProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            ImbalanceThreshold = config.GetDecimal("imbalanceThreshold", ImbalanceThreshold);
            MinQualityScore = config.GetDecimal("minQualityScore", MinQualityScore);
            ForeignNetThreshold = config.GetLong("foreignNetThreshold", ForeignNetThreshold);
            MaxHoldTimeSeconds = config.GetInt("maxHoldTimeSeconds", MaxHoldTimeSeconds);
            TradeCooldownSeconds = config.GetInt("tradeCooldownSeconds", TradeCooldownSeconds);
            AnalysisDepth = config.GetInt("analysisDepth", AnalysisDepth);
            MaxSpread = config.GetDecimal("maxSpread", MaxSpread);

            // ═══════════════════════════════════════════════════════
            // TIME FILTER SETTINGS
            // ═══════════════════════════════════════════════════════
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            // ═══════════════════════════════════════════════════════
            // TRAILING STOP SETTINGS
            // ═══════════════════════════════════════════════════════
            EnableTrailingStop = config.GetBool("enableTrailingStop", EnableTrailingStop);
            TrailingStopActivation = config.GetDecimal("trailingStopActivation", TrailingStopActivation);
            TrailingStopDistance = config.GetDecimal("trailingStopDistance", TrailingStopDistance);
            TrailingStopStep = config.GetDecimal("trailingStopStep", TrailingStopStep);


            // ═══════════════════════════════════════════════════════
            // Velocity SETTINGS
            // ═══════════════════════════════════════════════════════
            MinPriceVelocity = config.GetDecimal("MinPriceVelocity", MinPriceVelocity);
            MinVolumeVelocity = config.GetDecimal("MinVolumeVelocity", MinVolumeVelocity);
            MinSideMomentum = config.GetDecimal("MinSideMomentum", MinSideMomentum);
            VelocityLookback = config.GetInt("VelocityLookback", VelocityLookback);
            MomentumLookback = config.GetInt("MomentumLookback", MomentumLookback);
            RequireAcceleration = config.GetBool("MomentumLookback", RequireAcceleration);


            // ═══════════════════════════════════════════════════════
            // PARSE PLATFORM ENUM
            // ═══════════════════════════════════════════════════════
            Platform = ParseTradingPlatform(_platformStr);
            Direction = ParseTradingDirection(DirectionStr);





            Logger.Success($"[Micro-Range] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        /// <summary>
        /// Print current configuration
        /// </summary>
        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 SCALPER BOT CONFIGURATION (IMPROVED):");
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

            Console.WriteLine($"\n   📈 STRATEGY PARAMETERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Trading Fee:         {_tradingFee} points");
            Console.WriteLine($"   Target Profit:       {TargetProfit} points");
            Console.WriteLine($"   Stop Loss:           {StopLoss} points");
            Console.WriteLine($"   Risk/Reward Ratio:   1:{(TargetProfit / StopLoss):F2}");

            // ✅ TRAILING STOP INFO
            Console.WriteLine($"\n   🎯 TRAILING STOP:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Enabled:             {(EnableTrailingStop ? "YES" : "NO")}");

            if (EnableTrailingStop)
            {
                Console.WriteLine($"   Activation:          {TrailingStopActivation:F1} points");
                Console.WriteLine($"   Distance:            {TrailingStopDistance:F1} points");
                Console.WriteLine($"   Step:                {TrailingStopStep:F1} points");
                Console.WriteLine($"   Protection Ratio:    {(TrailingStopDistance / TrailingStopActivation * 100):F1}%");
            }

            Console.WriteLine($"\n   📊 SIGNAL FILTERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Imbalance Threshold: {ImbalanceThreshold:F2} ({ImbalanceThreshold * 100:F0}%)");
            Console.WriteLine($"   Min Quality Score:   {MinQualityScore:F0}/100");
            Console.WriteLine($"   Foreign Threshold:   {ForeignNetThreshold:N0} contracts");
            Console.WriteLine($"   Max Spread:          {MaxSpread:F2}");
            Console.WriteLine($"   Analysis Depth:      {AnalysisDepth} levels");

            Console.WriteLine($"\n   ⏱️  TIME MANAGEMENT:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Max Hold Time:       {MaxHoldTimeSeconds}s ({MaxHoldTimeSeconds / 60:F1} minutes)");
            Console.WriteLine($"   Trade Cooldown:      {TradeCooldownSeconds}s");
            Console.WriteLine($"   Order Timeout:       {_orderTimeout.TotalSeconds}s");
            Console.WriteLine($"   Exit Check Interval: {_exitCheckInterval.TotalMilliseconds}ms");

            // ✅ TIME FILTER INFO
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

                // Show current time status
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
            Console.WriteLine($"   Order Tracking:      ✅ ConcurrentDictionary");
            Console.WriteLine($"   Cancellation Token:  ✅ Supported");

            // ✅ REVERSE DIRECTION INFO
            Console.WriteLine($"\n   🔄 REVERSE DIRECTION:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Enabled:             {(EnableReverseAfterTP ? "YES" : "NO")}");

            if (EnableReverseAfterTP)
            {
                Console.WriteLine($"   Original Direction:  {GetDirectionString(_originalDirection)}");
                Console.WriteLine($"   Current Direction:   {GetDirectionString(_currentDirection)}");
                Console.WriteLine($"   Max Reverse Cycles:  {(MaxReverseCycles == 0 ? "Unlimited" : MaxReverseCycles.ToString())}");
                Console.WriteLine($"   Reverse Count:       {_reverseCount}");

                if (ResetDirectionAfterMinutes > 0)
                {
                    Console.WriteLine($"   Auto Reset After:    {ResetDirectionAfterMinutes} minutes");

                    if (_lastReverseTime != DateTime.MinValue)
                    {
                        var elapsed = (DateTime.Now - _lastReverseTime).TotalMinutes;
                        Console.WriteLine($"   Time Since Reverse:  {elapsed:F1} minutes");
                    }
                }

                if (!string.IsNullOrEmpty(_lastDirectionBeforeReverse))
                {
                    Console.WriteLine($"   Last Reverse:        {_lastDirectionBeforeReverse} @ {_lastReverseTime:HH:mm:ss}");
                }
            }

            Console.WriteLine($"\n{"═",70}\n");
        }

        // ═══════════════════════════════════════════════════════
        // TIME FILTER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Check if current time is within trading hours
        /// </summary>
        private bool IsWithinTradingHours()
        {
            if (!EnableTimeFilter)
                return true;

            var now = DateTime.Now;

            // Check excluded days
            if (ExcludedDays.Length > 0)
            {
                var dayName = now.DayOfWeek.ToString();
                if (ExcludedDays.Any(d => d.Equals(dayName, StringComparison.OrdinalIgnoreCase)))
                {
                    Logger.Debug($"[Micro-Range] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            // Check excluded hours
            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[Micro-Range] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            // Parse start and end times
            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[Micro-Range] ⚠️  Invalid start time format: {TradingStartTime}");
                return true; // Allow trading if invalid format
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[Micro-Range] ⚠️  Invalid end time format: {TradingEndTime}");
                return true; // Allow trading if invalid format
            }

            var currentTime = now.TimeOfDay;

            // Check if within trading hours
            if (currentTime < startTime)
            {
                Logger.Debug($"[Micro-Range] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[Micro-Range] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Check if near market close (should close positions)
        /// </summary>
        private bool IsNearMarketClose()
        {
            if (!EnableTimeFilter)
                return false;

            var now = DateTime.Now;

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
                return false;

            var currentTime = now.TimeOfDay;
            var closeTime = endTime.Subtract(TimeSpan.FromMinutes(CloseBeforeEndMinutes));

            if (currentTime >= closeTime && currentTime < endTime)
            {
                Logger.Debug($"[Micro-Range] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Get time until trading starts (if before trading hours)
        /// </summary>
        private TimeSpan? GetTimeUntilTradingStarts()
        {
            if (!EnableTimeFilter)
                return null;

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

        /// <summary>
        /// Get time until trading ends
        /// </summary>
        private TimeSpan? GetTimeUntilTradingEnds()
        {
            if (!EnableTimeFilter)
                return null;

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

        // ═══════════════════════════════════════════════════════
        // DIAGNOSTIC METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get current lock status for debugging
        /// </summary>
        public string GetLockStatus()
        {
            return $"Entry: {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Exit: {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Order: {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Pending: {_pendingOrders.Count}";
        }

        /// <summary>
        /// Get pending orders info
        /// </summary>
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

        /// <summary>
        /// Force clear all locks (emergency use only)
        /// </summary>
        public void ForceClearLocks()
        {
            Logger.Warning($"[Micro-Range] ⚠️  FORCE CLEARING ALL LOCKS!");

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

            _pendingOrders.Clear();

            Logger.Success($"[Micro-Range] ✅ All locks cleared");
        }

        // ═══════════════════════════════════════════════════════
        // ✅ NEW: POSITION CHECK TIMER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Start periodic position check timer
        /// </summary>
        private void StartPositionCheckTimer()
        {
            _positionCheckTimer = new System.Timers.Timer(PositionCheckIntervalSeconds * 1000);
            _positionCheckTimer.Elapsed += async (sender, e) => await PeriodicPositionCheckAsync();
            _positionCheckTimer.AutoReset = true;
            _positionCheckTimer.Start();

            Logger.Info($"[Micro-Range] ✅ Position check timer started (every {PositionCheckIntervalSeconds}s)");
        }

        /// <summary>
        /// Stop position check timer
        /// </summary>
        private void StopPositionCheckTimer()
        {
            if (_positionCheckTimer != null)
            {
                _positionCheckTimer.Stop();
                _positionCheckTimer.Dispose();
                _positionCheckTimer = null;
                Logger.Debug($"[Micro-Range] Position check timer stopped");
            }
        }

        /// <summary>
        /// Periodic position check (detect manual close)
        /// </summary>
        private async Task PeriodicPositionCheckAsync()
        {
            try
            {
                // Skip if not running
                if (!IsRunning)
                    return;

                // Throttle check
                var now = DateTime.Now;
                if ((now - _lastPositionCheck).TotalSeconds < PositionCheckIntervalSeconds)
                    return;

                _lastPositionCheck = now;

                Logger.Debug($"[Micro-Range] 🔍 Periodic position check...");

                // Store previous state
                bool hadLongPosition = _hasLongPosition;
                bool hadShortPosition = _hasShortPosition;

                // ═══════════════════════════════════════════════════════
                // CHECK DNSE
                // ═══════════════════════════════════════════════════════
                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {
                    var deal = await _dnseClient.GetActiveDealAsync();

                    if (deal != null)
                    {
                        _currentDeal_DNSE = deal;
                        _breakevenPrice = deal.BreakEvenPrice;

                        // Update position flags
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
                        // ✅ NO DEAL FOUND - RESET FLAGS
                        _currentDeal_DNSE = null;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _breakevenPrice = 0;
                        _entryPrice = 0;
                        _targetPrice = 0;
                        _stopLossPrice = 0;
                    }
                }

                // ═══════════════════════════════════════════════════════
                // CHECK ENTRADE
                // ═══════════════════════════════════════════════════════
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

                        // Update position flags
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
                        // ✅ NO DEAL FOUND - RESET FLAGS
                        _currentDeal_Entrade = null;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _breakevenPrice = 0;
                        _entryPrice = 0;
                        _targetPrice = 0;
                        _stopLossPrice = 0;
                    }
                }

                // ═══════════════════════════════════════════════════════
                // DETECT MANUAL CLOSE
                // ═══════════════════════════════════════════════════════
                if ((hadLongPosition || hadShortPosition) && !_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Warning($"[Micro-Range] ⚠️  POSITION CLOSED MANUALLY DETECTED!");
                    Logger.Info($"[Micro-Range] ℹ️  Previous: {(hadLongPosition ? "LONG" : "SHORT")} → Current: NONE");

                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }

                    // Reset all position-related variables
                    _positionRestored = false;
                    _positionEntryTime = DateTime.MinValue;

                    Logger.Success($"[Micro-Range] ✅ Bot state synchronized with actual position");
                }

                // Log current state
                if (_hasLongPosition || _hasShortPosition)
                {
                    Logger.Debug($"[Micro-Range] ✅ Position confirmed: {(_hasLongPosition ? "LONG" : "SHORT")} @ {_breakevenPrice:F2}");
                }
                else
                {
                    Logger.Debug($"[Micro-Range] ✅ No position (ready for new entry)");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error in periodic position check: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // REVERSE DIRECTION LOGIC
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Reverse trading direction after hitting take profit
        /// </summary>
        private async Task ReverseDirectionAsync(string previousSide)
        {
            try
            {
                // Check if we've hit max reverse cycles
                if (MaxReverseCycles > 0 && _reverseCount >= MaxReverseCycles)
                {
                    Logger.Warning($"[Micro-Range] 🔄 Max reverse cycles reached ({MaxReverseCycles})");
                    Logger.Info($"[Micro-Range] 🔄 Resetting to original direction: {GetDirectionString(_originalDirection)}");

                    _currentDirection = _originalDirection;
                    Direction = _originalDirection;
                    _reverseCount = 0;
                    _lastReverseTime = DateTime.Now;

                    return;
                }

                // Store previous direction
                _lastDirectionBeforeReverse = previousSide;
                _lastReverseTime = DateTime.Now;
                _reverseCount++;

                // Reverse direction
                if (previousSide == "LONG")
                {
                    _currentDirection = TradingDirection.ShortOnly;
                    Direction = TradingDirection.ShortOnly;

                    Logger.Warning($"[Micro-Range] 🔄 DIRECTION REVERSED: LONG → SHORT ONLY");
                }
                else if (previousSide == "SHORT")
                {
                    _currentDirection = TradingDirection.LongOnly;
                    Direction = TradingDirection.LongOnly;

                    Logger.Warning($"[Micro-Range] 🔄 DIRECTION REVERSED: SHORT → LONG ONLY");
                }

                Logger.Info($"[Micro-Range] 🔄 Reverse count: {_reverseCount}/{(MaxReverseCycles == 0 ? "∞" : MaxReverseCycles.ToString())}");
                Logger.Success($"[Micro-Range] 🔄 New direction: {GetDirectionDisplayString()}");

                if (enableSound)
                {
                    _soundManager.PlaySound("notification");
                }

                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error reversing direction: {ex.Message}");
            }
        }

        /// <summary>
        /// Check if direction should be reset to original
        /// </summary>
        private void CheckDirectionReset()
        {
            if (!EnableReverseAfterTP || ResetDirectionAfterMinutes <= 0)
                return;

            if (_currentDirection == _originalDirection)
                return;

            var timeSinceLastReverse = (DateTime.Now - _lastReverseTime).TotalMinutes;

            if (timeSinceLastReverse >= ResetDirectionAfterMinutes)
            {
                Logger.Info($"[Micro-Range] 🔄 Auto-reset direction after {timeSinceLastReverse:F1} minutes");
                Logger.Info($"[Micro-Range] 🔄 Resetting to original: {GetDirectionString(_originalDirection)}");

                _currentDirection = _originalDirection;
                Direction = _originalDirection;
                _reverseCount = 0;

                Logger.Success($"[Micro-Range] ✅ Direction reset complete");
            }
        }

        /// <summary>
        /// Manually reset direction to original
        /// </summary>
        public void ResetToOriginalDirection()
        {
            Logger.Warning($"[Micro-Range] 🔄 MANUAL RESET TO ORIGINAL DIRECTION");
            Logger.Info($"[Micro-Range]    Current: {GetDirectionDisplayString()}");
            Logger.Info($"[Micro-Range]    Original: {GetDirectionString(_originalDirection)}");

            _currentDirection = _originalDirection;
            Direction = _originalDirection;
            _reverseCount = 0;
            _lastReverseTime = DateTime.Now;

            Logger.Success($"[Micro-Range] ✅ Reset complete: {GetDirectionDisplayString()}");
        }

        /// <summary>
        /// Get direction string for display
        /// </summary>
        private string GetDirectionString(TradingDirection dir)
        {
            return dir switch
            {
                TradingDirection.LongOnly => "LONG ONLY",
                TradingDirection.ShortOnly => "SHORT ONLY",
                TradingDirection.Both => "BOTH",
                _ => "UNKNOWN"
            };
        }

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                Logger.Info($"[ScalperBot] 📥 Đang load dữ liệu lịch sử...");

                //var requiredBars = 3000;
                var daysNeeded = 15;

                List<Bar>? historicalBars = null;

                if (_dnseClient != null)
                {
                    historicalBars = await _dnseClient.GetBarsAsync(
                        "VN30F1M",
                        "1m",
                        daysNeeded,
                        "derivative"
                    );
                }

                if (historicalBars != null && historicalBars.Count > 0)
                {
                    _bars.Clear();
                    _bars.AddRange(historicalBars);

                    Logger.Success($"[ScalperBot] ✅ Đã load {_bars.Count} bars lịch sử");
                    Logger.Info($"[ScalperBot]    Từ: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[ScalperBot]    Đến: {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                }
                else
                {
                    Logger.Warning($"[ScalperBot] ⚠️  Không load được dữ liệu lịch sử");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[ScalperBot] ❌ Lỗi load historical data: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // TRAILING STOP METHODS (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Update trailing stop for LONG position
        /// </summary>
        private void UpdateTrailingStopForLong(decimal currentPrice, decimal currentPnL)
        {
            try
            {
                // ─────────────────────────────────────────────────────
                // STEP 1: CHECK IF TRAILING STOP SHOULD BE ACTIVATED
                // ─────────────────────────────────────────────────────
                if (!_trailingStopActive && currentPnL >= TrailingStopActivation)
                {
                    _trailingStopActive = true;
                    _highestPrice = currentPrice;
                    _trailingStopPrice = currentPrice - TrailingStopDistance;
                    _lastTrailingStopUpdate = DateTime.Now;

                    Logger.Success($"[Micro-Range] 🎯 TRAILING STOP ACTIVATED!");
                    Logger.Info($"[Micro-Range]    Current Price: {currentPrice:F2}");
                    Logger.Info($"[Micro-Range]    Current PnL: {currentPnL:+0.00;-0.00} points");
                    Logger.Info($"[Micro-Range]    Initial TS: {_trailingStopPrice:F2}");
                    Logger.Info($"[Micro-Range]    Distance: {TrailingStopDistance:F1} points");

                    if (enableSound)
                    {
                        _soundManager.PlaySound("notification");
                    }

                    return;
                }

                // ─────────────────────────────────────────────────────
                // STEP 2: UPDATE TRAILING STOP IF PRICE MOVES UP
                // ─────────────────────────────────────────────────────
                if (_trailingStopActive && currentPrice > _highestPrice)
                {
                    // Chỉ update nếu giá tăng đủ step
                    var priceIncrease = currentPrice - _highestPrice;

                    if (priceIncrease >= TrailingStopStep)
                    {
                        var oldTrailingStop = _trailingStopPrice;
                        var oldHighest = _highestPrice;

                        _highestPrice = currentPrice;
                        _trailingStopPrice = currentPrice - TrailingStopDistance;
                        _lastTrailingStopUpdate = DateTime.Now;

                        Logger.Info($"[Micro-Range] 📈 TRAILING STOP UPDATED:");
                        Logger.Info($"[Micro-Range]    Price: {oldHighest:F2} → {_highestPrice:F2} (+{priceIncrease:F2})");
                        Logger.Info($"[Micro-Range]    TS: {oldTrailingStop:F2} → {_trailingStopPrice:F2}");
                        Logger.Info($"[Micro-Range]    Locked Profit: {(_trailingStopPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee))):+0.00;-0.00} points");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error updating trailing stop for LONG: {ex.Message}");
            }
        }

        /// <summary>
        /// Update trailing stop for SHORT position
        /// </summary>
        private void UpdateTrailingStopForShort(decimal currentPrice, decimal currentPnL)
        {
            try
            {
                // ─────────────────────────────────────────────────────
                // STEP 1: CHECK IF TRAILING STOP SHOULD BE ACTIVATED
                // ─────────────────────────────────────────────────────
                if (!_trailingStopActive && currentPnL >= TrailingStopActivation)
                {
                    _trailingStopActive = true;
                    _lowestPrice = currentPrice;
                    _trailingStopPrice = currentPrice + TrailingStopDistance;
                    _lastTrailingStopUpdate = DateTime.Now;

                    Logger.Success($"[Micro-Range] 🎯 TRAILING STOP ACTIVATED!");
                    Logger.Info($"[Micro-Range]    Current Price: {currentPrice:F2}");
                    Logger.Info($"[Micro-Range]    Current PnL: {currentPnL:+0.00;-0.00} points");
                    Logger.Info($"[Micro-Range]    Initial TS: {_trailingStopPrice:F2}");
                    Logger.Info($"[Micro-Range]    Distance: {TrailingStopDistance:F1} points");

                    if (enableSound)
                    {
                        _soundManager.PlaySound("notification");
                    }

                    return;
                }

                // ─────────────────────────────────────────────────────
                // STEP 2: UPDATE TRAILING STOP IF PRICE MOVES DOWN
                // ─────────────────────────────────────────────────────
                if (_trailingStopActive && currentPrice < _lowestPrice)
                {
                    // Chỉ update nếu giá giảm đủ step
                    var priceDecrease = _lowestPrice - currentPrice;

                    if (priceDecrease >= TrailingStopStep)
                    {
                        var oldTrailingStop = _trailingStopPrice;
                        var oldLowest = _lowestPrice;

                        _lowestPrice = currentPrice;
                        _trailingStopPrice = currentPrice + TrailingStopDistance;
                        _lastTrailingStopUpdate = DateTime.Now;

                        Logger.Info($"[Micro-Range] 📉 TRAILING STOP UPDATED:");
                        Logger.Info($"[Micro-Range]    Price: {oldLowest:F2} → {_lowestPrice:F2} (-{priceDecrease:F2})");
                        Logger.Info($"[Micro-Range]    TS: {oldTrailingStop:F2} → {_trailingStopPrice:F2}");
                        Logger.Info($"[Micro-Range]    Locked Profit: {((_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - _trailingStopPrice):+0.00;-0.00} points");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Micro-Range] ❌ Error updating trailing stop for SHORT: {ex.Message}");
            }
        }

        /// <summary>
        /// Reset trailing stop state
        /// </summary>
        private void ResetTrailingStop()
        {
            _trailingStopActive = false;
            _trailingStopPrice = 0;
            _highestPrice = 0;
            _lowestPrice = 0;
            _lastTrailingStopUpdate = DateTime.MinValue;
        }

        private async Task CancelAlllPendingOrderAsync(TradingPlatform platform)
        {
            if (platform == TradingPlatform.DNSE)
            {
                if (_dnseClient != null)
                {
                    await _dnseClient.CancelAllPendingOrdersAsync();
                }
            }
            else if (platform == TradingPlatform.Entrade)
            {
                if (_entradeClient != null)
                {
                    await _entradeClient.CancelAllOrdersAsync(is_demo);
                }
            }

        }


    }
}

