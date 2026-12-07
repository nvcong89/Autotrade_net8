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

namespace AutoTrade.Bots
{
    /// <summary>
    /// ScalperBot - Advanced Order Book Scalping Strategy (IMPROVED VERSION)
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
    public class ScalperBot : TradingBot
    {
        public string botName = "ScalperBot";
        public bool enableSound = false;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

        public bool reverseOrder { get; set; } = false;

        // ═══════════════════════════════════════════════════════
        // ATR-BASED STOP LOSS CONFIGURATION (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Enable ATR-based stop loss (dynamic SL/TP based on volatility)
        /// </summary>
        public bool EnableATRBasedStopLoss { get; set; } = false;

        /// <summary>
        /// ATR period for calculation
        /// </summary>
        public int ATRPeriod { get; set; } = 14;

        /// <summary>
        /// ATR multiplier for stop loss
        /// Example: ATR = 10, Multiplier = 1.5 → SL = 15 points
        /// </summary>
        public decimal ATRStopLossMultiplier { get; set; } = 1.5m;

        /// <summary>
        /// ATR multiplier for take profit
        /// Example: ATR = 10, Multiplier = 2.5 → TP = 25 points
        /// </summary>
        public decimal ATRTakeProfitMultiplier { get; set; } = 2.5m;

        /// <summary>
        /// Minimum stop loss (points) - safety floor
        /// </summary>
        public decimal MinStopLoss { get; set; } = 10.0m;

        /// <summary>
        /// Maximum stop loss (points) - safety ceiling
        /// </summary>
        public decimal MaxStopLoss { get; set; } = 50.0m;

        /// <summary>
        /// Minimum take profit (points)
        /// </summary>
        public decimal MinTakeProfit { get; set; } = 15.0m;

        /// <summary>
        /// Maximum take profit (points)
        /// </summary>
        public decimal MaxTakeProfit { get; set; } = 100.0m;

        // ═══════════════════════════════════════════════════════
        // ADAPTIVE PARAMETERS CONFIGURATION (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Enable adaptive parameters (auto-adjust based on market conditions)
        /// </summary>
        public bool EnableAdaptiveParameters { get; set; } = false;

        /// <summary>
        /// Volatility lookback period (bars)
        /// </summary>
        public int VolatilityLookback { get; set; } = 20;

        /// <summary>
        /// High volatility threshold multiplier
        /// If current volatility > average * threshold → high volatility mode
        /// </summary>
        public decimal HighVolatilityThreshold { get; set; } = 1.5m;

        /// <summary>
        /// Low volatility threshold multiplier
        /// If current volatility < average * threshold → low volatility mode
        /// </summary>
        public decimal LowVolatilityThreshold { get; set; } = 0.7m;

        /// <summary>
        /// Parameter adjustment factor for high volatility
        /// Example: 1.5 = increase TP/SL by 50%
        /// </summary>
        public decimal HighVolatilityAdjustment { get; set; } = 1.5m;

        /// <summary>
        /// Parameter adjustment factor for low volatility
        /// Example: 0.8 = decrease TP/SL by 20%
        /// </summary>
        public decimal LowVolatilityAdjustment { get; set; } = 0.8m;

        /// <summary>
        /// Adapt imbalance threshold based on volatility
        /// </summary>
        public bool AdaptImbalanceThreshold { get; set; } = true;

        /// <summary>
        /// Adapt quality score threshold based on volatility
        /// </summary>
        public bool AdaptQualityThreshold { get; set; } = true;

        /// <summary>
        /// Update adaptive parameters interval (seconds)
        /// </summary>
        public int AdaptiveUpdateIntervalSeconds { get; set; } = 60;

        // ═══════════════════════════════════════════════════════
        // ATR & VOLATILITY STATE (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Current ATR value
        /// </summary>
        private decimal _currentATR = 0;

        /// <summary>
        /// ATR values history for smoothing
        /// </summary>
        private readonly List<decimal> _atrHistory = new List<decimal>();

        /// <summary>
        /// Current volatility (standard deviation)
        /// </summary>
        private decimal _currentVolatility = 0;

        /// <summary>
        /// Average volatility (baseline)
        /// </summary>
        private decimal _averageVolatility = 0;

        /// <summary>
        /// Volatility history
        /// </summary>
        private readonly List<decimal> _volatilityHistory = new List<decimal>();

        /// <summary>
        /// Current volatility regime
        /// </summary>
        private enum VolatilityRegime
        {
            Low,
            Normal,
            High
        }

        private VolatilityRegime _currentRegime = VolatilityRegime.Normal;

        /// <summary>
        /// Last adaptive parameters update time
        /// </summary>
        private DateTime _lastAdaptiveUpdate = DateTime.MinValue;

        /// <summary>
        /// Original (base) parameters before adaptation
        /// </summary>
        private decimal _baseTargetProfit = 0;
        private decimal _baseStopLoss = 0;
        private decimal _baseImbalanceThreshold = 0;
        private decimal _baseMinQualityScore = 0;

        /// <summary>
        /// ATR calculation timer
        /// </summary>
        private System.Timers.Timer? _atrCalculationTimer;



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

        //public static string _platformStr { get; set; } = "entrade";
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
        public decimal MaxSpreadPercent { get; set; } = 0.1m;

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

        public ScalperBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        //protected override async Task OnStartAsync()
        protected override void OnStart()
        {
            base.OnStart();

            //Logger.EnableDebug(true);

            _cancellationTokenSource = new CancellationTokenSource();
            Platform = ParseTradingPlatform(_platformStr);
            Direction = ParseTradingDirection(DirectionStr);

            _originalDirection = Direction;
            _currentDirection = Direction;
            _reverseCount = 0;

            Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════");
            Logger.Success($"[SCALPER BOT] Khởi động Scalper Bot - Order Book Strategy");
            Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER BOT] Platform: {Platform}");
            Logger.Info($"[SCALPER BOT] Symbol: {Symbol}");
            Logger.Info($"[SCALPER BOT] Volume: {Volume} HĐ");
            Logger.Info($"[SCALPER BOT] MaxOpenPositions: {MaxOpenPositions} HĐ");

            if (EnableReverseAfterTP)
            {
                Logger.Info($"   Direction:     {GetDirectionString(_currentDirection)} (Original: {GetDirectionString(_originalDirection)})");
                Logger.Info($"   Reverse Count: {_reverseCount}/{(MaxReverseCycles == 0 ? "∞" : MaxReverseCycles.ToString())}");
            }
            else
            {
                Logger.Info($"   Direction:     {GetDirectionDisplayString()}");
            }

            if (EnableReverseAfterTP)
            {
                Logger.Warning($"[SCALPER BOT] 🔄 REVERSE MODE ENABLED");
                Logger.Info($"[SCALPER BOT]    Max Reverse Cycles: {(MaxReverseCycles == 0 ? "Unlimited" : MaxReverseCycles.ToString())}");
                if (ResetDirectionAfterMinutes > 0)
                {
                    Logger.Info($"[SCALPER BOT]    Auto Reset After: {ResetDirectionAfterMinutes} minutes");
                }
            }

            Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════");

            // ✅ ATR-BASED STOP LOSS INFO
            if (EnableATRBasedStopLoss)
            {
                Logger.Warning($"[SCALPER BOT] 📊 ATR-BASED STOP LOSS ENABLED");
                Logger.Info($"[SCALPER BOT]    ATR Period: {ATRPeriod}");
                Logger.Info($"[SCALPER BOT]    SL Multiplier: {ATRStopLossMultiplier}x");
                Logger.Info($"[SCALPER BOT]    TP Multiplier: {ATRTakeProfitMultiplier}x");
                Logger.Info($"[SCALPER BOT]    Min SL: {MinStopLoss} pts");
                Logger.Info($"[SCALPER BOT]    Max SL: {MaxStopLoss} pts");
                Logger.Info($"[SCALPER BOT]    Min TP: {MinTakeProfit} pts");
                Logger.Info($"[SCALPER BOT]    Max TP: {MaxTakeProfit} pts");
            }
            else
            {
                Logger.Info($"[SCALPER BOT] Target Profit: {TargetProfit} points");
                Logger.Info($"[SCALPER BOT] Stop Loss: {StopLoss} points");
            }

            // ✅ ADAPTIVE PARAMETERS INFO
            if (EnableAdaptiveParameters)
            {
                Logger.Warning($"[SCALPER BOT] 🔄 ADAPTIVE PARAMETERS ENABLED");
                Logger.Info($"[SCALPER BOT]    Volatility Lookback: {VolatilityLookback} bars");
                Logger.Info($"[SCALPER BOT]    High Vol Threshold: {HighVolatilityThreshold}x");
                Logger.Info($"[SCALPER BOT]    Low Vol Threshold: {LowVolatilityThreshold}x");
                Logger.Info($"[SCALPER BOT]    High Vol Adjustment: {HighVolatilityAdjustment}x");
                Logger.Info($"[SCALPER BOT]    Low Vol Adjustment: {LowVolatilityAdjustment}x");
                Logger.Info($"[SCALPER BOT]    Update Interval: {AdaptiveUpdateIntervalSeconds}s");

                // ✅ INITIALIZE BASE PARAMETERS
                InitializeBaseParameters();
            }

            Logger.Info($"[SCALPER BOT] Imbalance Threshold: {ImbalanceThreshold:F2}");
            Logger.Info($"[SCALPER BOT] Min Quality Score: {MinQualityScore}");
            Logger.Info($"[SCALPER BOT] Foreign Threshold: {ForeignNetThreshold:N0}");
            //Logger.Info($"[SCALPER BOT] Max Hold Time: {MaxHoldTimeSeconds}s");
            Logger.Info($"[SCALPER BOT] Trade Cooldown: {TradeCooldownSeconds}s");
            Logger.Info($"[SCALPER BOT] Analysis Depth: {AnalysisDepth} levels");
            Logger.Info($"[SCALPER BOT] Max Spread: {MaxSpreadPercent:F2}%");
            Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════");

            if (EnableTimeFilter)
            {
                Logger.Info($"[SCALPER BOT] Time Filter: {TradingStartTime} - {TradingEndTime}");

                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                    {
                        Logger.Warning($"[SCALPER BOT] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                    }
                    else
                    {
                        Logger.Warning($"[SCALPER BOT] ⏰ Outside trading hours");
                    }
                }
                else
                {
                    Logger.Success($"[SCALPER BOT] ✅ Within trading hours");
                }
            }

            // ✅ START PERIODIC POSITION CHECK
            StartPositionCheckTimer();

            // ✅ START ATR CALCULATION TIMER
            if (EnableATRBasedStopLoss || EnableAdaptiveParameters)
            {
                StartATRCalculationTimer();
            }

            Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════\n");

            ValidatePlatform();

            try
            {
                Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");
                Logger.Info($"[SCALPER BOT] 🔄 INITIALIZATION SEQUENCE");
                Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");

                Logger.Info($"[SCALPER BOT] 📥 [1/2] Loading historical data...");
                var startTime = DateTime.Now;

                var loadTask = Task.Run(async () => await LoadHistoricalDataAsync());
                loadTask.Wait();

                var loadDuration = (DateTime.Now - startTime).TotalSeconds;

                if (_bars.Count > 0)
                {
                    Logger.Success($"[SCALPER BOT] ✅ [1/2] Loaded {_bars.Count} bars in {loadDuration:F2}s");
                    Logger.Info($"[SCALPER BOT]        From: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[SCALPER BOT]        To:   {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[SCALPER BOT]        Last Close: {_bars.Last().Close:F2}");
                    _currentPrice = _bars.Last().Close;

                    // ✅ CALCULATE INITIAL ATR & VOLATILITY
                    if (EnableATRBasedStopLoss)
                    {
                        UpdateATR();
                        Logger.Info($"[SCALPER BOT]        Initial ATR: {_currentATR:F2}");
                    }

                    if (EnableAdaptiveParameters)
                    {
                        UpdateVolatility();
                        Logger.Info($"[SCALPER BOT]        Initial Volatility: {_currentVolatility:F6}");
                    }
                }
                else
                {
                    Logger.Warning($"[SCALPER BOT] ⚠️  [1/2] No historical data loaded");
                }

                Logger.Info($"[SCALPER BOT] 🔄 [2/2] Restoring existing positions...");
                startTime = DateTime.Now;

                var restoreTask = Task.Run(async () => await RestoreExistingPositions());
                restoreTask.Wait();

                var restoreDuration = (DateTime.Now - startTime).TotalSeconds;
                Logger.Success($"[SCALPER BOT] ✅ [2/2] Position restoration completed in {restoreDuration:F2}s");

                Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════");
                Logger.Success($"[SCALPER BOT] 🎉 INITIALIZATION SUCCESSFUL!");
                Logger.Success($"[SCALPER BOT] ═══════════════════════════════════════\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ═══════════════════════════════════════");
                Logger.Error($"[SCALPER BOT] ❌ INITIALIZATION FAILED");
                Logger.Error($"[SCALPER BOT] ═══════════════════════════════════════");
                Logger.Error($"[SCALPER BOT] Error: {ex.Message}");
                Logger.Error($"[SCALPER BOT] Stack: {ex.StackTrace}");
                throw;
            }
        }


        protected override void OnStop()
        {
            base.OnStop();

            // ✅ STOP TIMER
            StopPositionCheckTimer();

            // ✅ STOP ATR TIMER
            StopATRCalculationTimer();

            // Cancel all pending operations
            _cancellationTokenSource.Cancel();

            Logger.Warning($"[SCALPER BOT] ⏹️  Bot đã dừng");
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

            // ✅ UPDATE ATR & VOLATILITY ON BAR CLOSE
            if (EnableATRBasedStopLoss)
            {
                UpdateATR();
            }

            if (EnableAdaptiveParameters)
            {
                UpdateVolatility();
                AdaptParameters();
            }

        }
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
                            Logger.Error($"[SCALPER BOT] ❌ Error in CheckExitConditions: {ex.Message}");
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
                    Logger.Error($"[SCALPER BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                }
            }, _cancellationTokenSource.Token);
            //=================================================

            // Log significant changes
            if (Math.Abs(topPrice.OrderBookImbalance) > ImbalanceThreshold)
            {
                Logger.Info($"[SCALPER BOT] 📊 Imbalance: {topPrice.OrderBookImbalance:F4} | " +
                          $"Quality: {topPrice.DepthQualityScore:F0} | " +
                          $"Spread: {topPrice.SpreadPercent:F3}%");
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
                Logger.Debug($"[SCALPER BOT] 🌍 Foreign Net: {stockInfo.ForeignNet:N0} ({stockInfo.ForeignNetPercent:+0.00;-0.00}%)");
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
                Logger.Debug($"[SCALPER BOT] ⏭️  Entry check already in progress, skipping...");
                return;
            }

            try
            {
                // ✅ CHECK DIRECTION RESET
                CheckDirectionReset();

                // ✅ CHECK TIME FILTER FIRST
                if (!IsWithinTradingHours())
                {
                    return;
                }

                // ✅ CHECK IF NEAR MARKET CLOSE (NO NEW ENTRIES)
                if (IsNearMarketClose())
                {
                    Logger.Debug($"[SCALPER BOT] ⏰ Near market close - No new entries");
                    return;
                }

                // Check cooldown
                if ((DateTime.Now - _lastTradeTime).TotalSeconds < TradeCooldownSeconds)
                    return;

                // Validate data availability
                if (_latestTopPrice == null || _latestStockInfo == null || last_tick == null)
                    return;

                // Pre-filters
                if (!PassPreFilters())
                    return;

                // Analyze signals
                var signal = AnalyzeMarket();

                if (signal != null)
                {
                    Interlocked.Increment(ref _totalSignals);

                    if (await ValidateSignal(signal))
                    {
                        if (reverseOrder)
                        {
                            if(signal == "LONG") { signal = "SHORT"; }
                            if (signal == "SHORT") { signal = "LONG"; }
                        }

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
                Logger.Error($"[SCALPER BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                Logger.Error($"[SCALPER BOT] Stack trace: {ex.StackTrace}");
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
                Logger.Debug($"[SCALPER BOT] ❌ Quality too low: {_latestTopPrice.DepthQualityScore:F0}");
                return false;
            }

            // 2. Check spread
            if (_latestTopPrice != null && _latestTopPrice.SpreadPercent > MaxSpreadPercent)
            {
                Logger.Debug($"[SCALPER BOT] ❌ Spread too wide: {_latestTopPrice.SpreadPercent:F3}%");
                return false;
            }

            // 3. Check near ceiling/floor
            if (_latestStockInfo != null && (_latestStockInfo.IsNearCeiling || _latestStockInfo.IsNearFloor))
            {
                Logger.Debug($"[SCALPER BOT] ❌ Near price limit");
                return false;
            }

            // 4. Check room
            if (_latestStockInfo != null && _latestStockInfo.IsRoomLow)
            {
                Logger.Debug($"[SCALPER BOT] ❌ Room too low");
                return false;
            }

            return true;
        }

        private string? AnalyzeMarket()
        {
            var buyScore = 0;
            var sellScore = 0;

            // ═══════════════════════════════════════════════════════
            // 1. ORDER BOOK IMBALANCE (Weight: 40%)
            // ═══════════════════════════════════════════════════════
            var imbalance = _latestTopPrice!.OrderBookImbalance;

            //var momentum = (_currentPrice - _bars.Last().Close) / _bars.Last().Close;

            if  (imbalance > ImbalanceThreshold)
            {
                buyScore += 40;

                //if (momentum > 0)
                //{
                //    buyScore += 40; // thêm điểm nếu giá có xu hướng tăng
                //}
                //else 
                //{                     
                //    buyScore += 40; // giảm điểm nếu giá không có xu hướng tăng
                //}

                Logger.Debug($"[SCALPER BOT] ✅ Buy imbalance: {imbalance:F4}");
            }
            else if (imbalance < -ImbalanceThreshold)
            {
                sellScore += 40;
                //if (momentum < 0)
                //{
                //    sellScore += 40;// thêm điểm nếu giá có xu hướng tăng
                //}
                //else
                //{
                //    sellScore += 20;// giảm điểm nếu giá không có xu hướng tăng
                //}

                    Logger.Debug($"[SCALPER BOT] ✅ Sell imbalance: {imbalance:F4}");
            }

            // ═══════════════════════════════════════════════════════
            // 2. DEPTH IMBALANCE (Weight: 20%)
            // ═══════════════════════════════════════════════════════
            var depthImbalance = _latestTopPrice.GetImbalanceAtDepth(AnalysisDepth);

            if (depthImbalance > ImbalanceThreshold * 0.8m)
            {
                buyScore += 20;
                Logger.Debug($"[SCALPER BOT] ✅ Buy depth imbalance: {depthImbalance:F4}");
            }
            else if (depthImbalance < -ImbalanceThreshold * 0.8m)
            {
                sellScore += 20;
                Logger.Debug($"[SCALPER BOT] ✅ Sell depth imbalance: {depthImbalance:F4}");
            }

            // ═══════════════════════════════════════════════════════
            // 3. FOREIGN FLOW (Weight: 15%)
            // ═══════════════════════════════════════════════════════
            var foreignNet = _latestStockInfo!.ForeignNet;

            if (foreignNet > ForeignNetThreshold)
            {
                buyScore += 15;
                Logger.Debug($"[SCALPER BOT] ✅ Foreign buying: {foreignNet:N0}");
            }
            else if (foreignNet < -ForeignNetThreshold)
            {
                sellScore += 15;
                Logger.Debug($"[SCALPER BOT] ✅ Foreign selling: {foreignNet:N0}");
            }

            // ═══════════════════════════════════════════════════════
            // 4. WALLS (Weight: 15%)
            // ═══════════════════════════════════════════════════════
            if (_latestTopPrice.HasBidWall && !_latestTopPrice.HasAskWall)
            {
                buyScore += 15;
                Logger.Debug($"[SCALPER BOT] ✅ Bid wall support at L{_latestTopPrice.MaxBidVolumeLevel}");
            }
            else if (_latestTopPrice.HasAskWall && !_latestTopPrice.HasBidWall)
            {
                sellScore += 15;
                Logger.Debug($"[SCALPER BOT] ✅ Ask wall resistance at L{_latestTopPrice.MaxAskVolumeLevel}");
            }

            // ═══════════════════════════════════════════════════════
            // DECISION
            // ═══════════════════════════════════════════════════════
            var minScore = 60; // Minimum 60/100 points

            if (buyScore >= minScore && buyScore > sellScore)
            {
                // ✅ CHECK IF LONG IS ALLOWED
                if (!IsLongAllowed())
                {
                    Logger.Debug($"[SCALPER BOT] ❌ LONG signal ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[SCALPER BOT] 🟢 BUY SIGNAL: Score={buyScore}/100 (Sell={sellScore})");
                return "LONG";
            }
            else if (sellScore >= minScore && sellScore > buyScore)
            {
                // ✅ CHECK IF SHORT IS ALLOWED
                if (!IsShortAllowed())
                {
                    Logger.Debug($"[SCALPER BOT] ❌ SHORT signal ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[SCALPER BOT] 🔴 SELL SIGNAL: Score={sellScore}/100 (Buy={buyScore})");
                return "SHORT";
            }

            return null;
        }

        private async Task<bool> ValidateSignal(string direction)
        {
            var currentPrice = last_tick?.matchPrice ?? 0;
            if (currentPrice == 0) return false;

            //// ═══════════════════════════════════════════════════════
            //// 2. CHECK PRICE VS WEIGHTED PRICES
            //// ═══════════════════════════════════════════════════════
            //if (_latestTopPrice == null)
            //{
            //    Logger.Warning($"[SCALPER BOT] ⚠️  TopPrice data not available");
            //    return false;
            //}

            //if (direction == "LONG")
            //{
            //    // For LONG: prefer price near or below weighted bid
            //    if (currentPrice > _latestTopPrice.WeightedBidPrice * 0.905m)
            //    {
            //        Logger.Info($"[SCALPER BOT] ❌ Price too high for LONG: " +
            //                   $"{currentPrice:F2} > {_latestTopPrice.WeightedBidPrice:F2}");
            //        return false;
            //    }
            //}
            //else
            //{
            //    // For SHORT: prefer price near or above weighted ask
            //    if (currentPrice < _latestTopPrice.WeightedAskPrice * 0.998m)
            //    {
            //        Logger.Info($"[SCALPER BOT] ❌ Price too low for SHORT: " +
            //                   $"{currentPrice:F2} < {_latestTopPrice.WeightedAskPrice:F2}");
            //        return false;
            //    }
            //}

            // ═══════════════════════════════════════════════════════
            // 3. CHECK BID/ASK RATIO
            // ═══════════════════════════════════════════════════════
            //var ratio = _latestTopPrice.BidAskRatio;

            //if (direction == "LONG" && ratio < 0.9m && _latestTopPrice.TotalBidQuantity > 5000)
            //{
            //    Logger.Info($"[SCALPER BOT] ❌ Bid/Ask ratio too low for LONG: {ratio:F2}");
            //    return false;
            //}
            //else if (direction == "SHORT" && ratio > 1.12m && _latestTopPrice.TotalAskQuantity > 5000)
            //{
            //    Logger.Info($"[SCALPER BOT] ❌ Bid/Ask ratio too high for SHORT: {ratio:F2}");
            //    return false;
            //}

            // ═══════════════════════════════════════════════════════
            // 4. CHECK IF WALL BLOCKING DIRECTION
            // ═══════════════════════════════════════════════════════
            if (direction == "LONG" && _latestTopPrice.HasAskWall)
            {
                var wallLevel = _latestTopPrice.MaxAskVolumeLevel;
                if (wallLevel <= 3)
                {
                    Logger.Info($"[SCALPER BOT] ❌ Ask wall blocking LONG at L{wallLevel}");
                    return false;
                }
            }
            else if (direction == "SHORT" && _latestTopPrice.HasBidWall)
            {
                var wallLevel = _latestTopPrice.MaxBidVolumeLevel;
                if (wallLevel <= 3)
                {
                    Logger.Info($"[SCALPER BOT] ❌ Bid wall blocking SHORT at L{wallLevel}");
                    return false;
                }
            }

            // ═══════════════════════════════════════════════════════
            // 5. CHECK POSITION LIMITS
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
                    Logger.Warning($"[SCALPER BOT] ❌ Would exceed max positions: " +
                                 $"{currentOpenQty} + {Volume} > {MaxOpenPositions}");
                    return false;
                }

                if (currentOpenQty > 0)
                {
                    Logger.Info($"[SCALPER BOT] ℹ️  Current open positions: {currentOpenQty}/{MaxOpenPositions}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error checking position limits: {ex.Message}");
            }

            // ═══════════════════════════════════════════════════════
            // ✅ ALL VALIDATIONS PASSED
            // ═══════════════════════════════════════════════════════
            Logger.Success($"[SCALPER BOT] ✅ Signal validated for {direction}");
            return true;
        }

        private async Task ExecuteEntryAsync(string side, decimal currentPrice)
        {
            Logger.Success($"[SCALPER BOT] ╔═══════════════════════════════════════╗");
            Logger.Success($"[SCALPER BOT] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[SCALPER BOT] ╚═══════════════════════════════════════╝");

            decimal entryPrice;
            decimal targetPrice;
            decimal stopLossPrice;

            // ✅ USE ATR-BASED TP/SL IF ENABLED
            decimal targetProfit = EnableATRBasedStopLoss ? GetATRTakeProfit() : TargetProfit;
            decimal stopLoss = EnableATRBasedStopLoss ? GetATRStopLoss() : StopLoss;

            if (side == "LONG")
            {
                entryPrice = _latestTopPrice?.BestAskPrice ?? currentPrice;
                targetPrice = entryPrice + targetProfit + _tradingFee;
                stopLossPrice = entryPrice - stopLoss - _tradingFee;
            }
            else
            {
                entryPrice = _latestTopPrice?.BestBidPrice ?? currentPrice;
                targetPrice = entryPrice - targetProfit;
                stopLossPrice = entryPrice + stopLoss;
            }

            // Calculate R:R ratio
            var rrRatio = targetProfit / stopLoss;

            // Log entry details
            Logger.Info($"[SCALPER BOT] 📊 ENTRY PARAMETERS:");
            Logger.Info($"[SCALPER BOT]    Entry Price:    {entryPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Target:         {targetPrice:F2} ({(side == "LONG" ? "+" : "-")}{targetProfit:F2} pts)");
            Logger.Info($"[SCALPER BOT]    Stop Loss:      {stopLossPrice:F2} ({(side == "LONG" ? "-" : "+")}{stopLoss:F2} pts)");
            Logger.Info($"[SCALPER BOT]    R:R Ratio:      1:{rrRatio:F2}");

            // ✅ LOG ATR INFO IF ENABLED
            if (EnableATRBasedStopLoss)
            {
                Logger.Info($"[SCALPER BOT]    ATR({ATRPeriod}):      {_currentATR:F2}");
                Logger.Info($"[SCALPER BOT]    ATR SL Mult:    {ATRStopLossMultiplier}x");
                Logger.Info($"[SCALPER BOT]    ATR TP Mult:    {ATRTakeProfitMultiplier}x");
            }

            // ✅ LOG VOLATILITY INFO IF ADAPTIVE
            if (EnableAdaptiveParameters)
            {
                Logger.Info($"[SCALPER BOT]    Volatility:     {_currentVolatility:F6} [{_currentRegime}]");
                Logger.Info($"[SCALPER BOT]    Avg Volatility: {_averageVolatility:F6}");
                if (_averageVolatility != 0)
                {
                    Logger.Info($"[SCALPER BOT]    Vol Ratio:      {(_currentVolatility / _averageVolatility):F2}x");
                }
                
            }

            Logger.Info($"[SCALPER BOT] 📊 MARKET CONDITIONS:");
            Logger.Info($"[SCALPER BOT]    Imbalance:      {_latestTopPrice?.OrderBookImbalance ?? 0:F4}");
            Logger.Info($"[SCALPER BOT]    Foreign Net:    {_latestStockInfo?.ForeignNet ?? 0:N0}");
            Logger.Info($"[SCALPER BOT]    Quality:        {_latestTopPrice?.DepthQualityScore ?? 0:F0}/100");
            Logger.Info($"[SCALPER BOT]    Spread:         {_latestTopPrice?.SpreadPercent ?? 0:F3}%");

            if (enableSound)
            {
                _soundManager.PlaySound("open_deal");
            }

            // Execute trade
            decimal orderPrice = side == "LONG" ? entryPrice + 0.0m : entryPrice - 0.0m;

            bool success = await PlaceOrderAsync(side, orderPrice, Volume);

            if (success)
            {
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

                ResetTrailingStop();

                Logger.Success($"[SCALPER BOT] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");
                Logger.Info($"[SCALPER BOT]    Expected Profit: {targetProfit:F2} points");
                Logger.Info($"[SCALPER BOT]    Risk: {stopLoss:F2} points");
                Logger.Info($"[SCALPER BOT]    R:R: 1:{rrRatio:F2}");

                await WaitForDealConfirmationAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[SCALPER BOT] ❌ FAILED TO OPEN POSITION");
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
                Logger.Debug($"[SCALPER BOT] ⏭️  Exit check already in progress, skipping...");
                return;
            }

            try
            {
                var currentPrice = tick?.matchPrice?? 0;
                if (currentPrice == 0) { currentPrice = _currentPrice; }

                var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

                // ✅ FORCE CLOSE IF NEAR MARKET CLOSE
                if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
                {
                    Logger.Warning($"[SCALPER BOT] ⏰ FORCE CLOSE - Near market close");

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
                        Logger.Success($"[SCALPER BOT] 🎯 TRAILING STOP HIT: {currentPrice:F2} <= {_trailingStopPrice:F2}");
                        Logger.Info($"[SCALPER BOT]    Highest Price: {_highestPrice:F2}");
                        Logger.Info($"[SCALPER BOT]    Profit Locked: {currentPnL:+0.00;-0.00} points");
                        await CloseAllPositionAsync("Trailing Stop", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 2. Target profit reached
                    if (TargetProfit > 0 && currentPnL >= TargetProfit)
                    {
                        Logger.Success($"[SCALPER BOT] 🎯 TARGET REACHED: {currentPrice:F2} >= {_targetPrice:F2}");
                        
                        await CloseAllPositionAsync("Target Profit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 3. Stop loss hit
                    if (currentPrice <= _stopLossPrice && _stopLossPrice!=0)
                    {
                        Logger.Warning($"[SCALPER BOT] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 3. Stop loss hit (chỉ khi trailing stop chưa active)
                    if (!_trailingStopActive && currentPrice <= _stopLossPrice && _stopLossPrice != 0)
                    {
                        Logger.Warning($"[SCALPER BOT] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");
                        
                        await CloseAllPositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 4. Imbalance reversal
                    //if (_latestTopPrice != null && _latestTopPrice.OrderBookImbalance < -ImbalanceThreshold*1.5m)
                    //{
                    //    Logger.Warning($"[SCALPER BOT] ⚠️  IMBALANCE REVERSAL: {_latestTopPrice.OrderBookImbalance:F4}");
                        
                    //    await CloseAllPositionAsync("Imbalance Reversal", currentPrice, currentPnL, "LONG");
                    //    return;
                    //}

                    // 5. Max hold time exceeded
                    //if (holdTime > MaxHoldTimeSeconds && Math.Abs(_latestTopPrice.OrderBookImbalance) < ImbalanceThreshold*1.5m)
                    //{
                    //    Logger.Warning($"[SCALPER BOT] ⏰ MAX HOLD TIME: {holdTime:F0}s > {MaxHoldTimeSeconds}s");
                        
                    //    await CloseAllPositionAsync("Time Exit", currentPrice, currentPnL, "LONG");
                    //    return;
                    //}

                    // 6. Quality degradation
                    if (_latestTopPrice != null && _latestTopPrice.DepthQualityScore < MinQualityScore * 0.7m)
                    {
                        Logger.Warning($"[SCALPER BOT] 📉 QUALITY DEGRADED: {_latestTopPrice.DepthQualityScore:F0}");
                        
                        await ClosePositionAsync("Quality Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[SCALPER BOT] 📊 LONG | Price: {currentPrice:F2} | " +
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
                        Logger.Success($"[SCALPER BOT] 🎯 TRAILING STOP HIT: {currentPrice:F2} >= {_trailingStopPrice:F2}");
                        Logger.Info($"[SCALPER BOT]    Lowest Price: {_lowestPrice:F2}");
                        Logger.Info($"[SCALPER BOT]    Profit Locked: {currentPnL:+0.00;-0.00} points");
                        
                        await CloseAllPositionAsync("Trailing Stop", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 2. Target profit reached
                    if (TargetProfit > 0 && currentPnL >= TargetProfit)
                    {
                        Logger.Success($"[SCALPER BOT] 🎯 TARGET REACHED: {currentPrice:F2} <= {_targetPrice:F2}");
                        
                        await CloseAllPositionAsync("Target Profit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 3. Stop loss hit (chỉ khi trailing stop chưa active)
                    if (!_trailingStopActive && currentPrice >= _stopLossPrice && _stopLossPrice !=0)
                    {
                        Logger.Warning($"[SCALPER BOT] 🛑 STOP LOSS HIT: {currentPrice:F2} >= {_stopLossPrice:F2}");
                        
                        await CloseAllPositionAsync("Stop Loss", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 4. Imbalance reversal
                    //if (_latestTopPrice != null && _latestTopPrice.OrderBookImbalance > 0.05m)
                    //{
                    //    Logger.Warning($"[SCALPER BOT] ⚠️  IMBALANCE REVERSAL: {_latestTopPrice.OrderBookImbalance:F4}");
                        
                    //    await CloseAllPositionAsync("Imbalance Reversal", currentPrice, currentPnL, "SHORT");
                    //    return;
                    //}

                    // 5. Max hold time exceeded
                    //if (holdTime > MaxHoldTimeSeconds && Math.Abs(_latestTopPrice.OrderBookImbalance) < 0.05m)
                    //{
                    //    Logger.Warning($"[SCALPER BOT] ⏰ MAX HOLD TIME: {holdTime:F0}s > {MaxHoldTimeSeconds}s");
                        
                    //    await CloseAllPositionAsync("Time Exit", currentPrice, currentPnL, "SHORT");
                    //    return;
                    //}

                    // 6. Quality degradation
                    if (_latestTopPrice != null && _latestTopPrice.DepthQualityScore < MinQualityScore * 0.7m)
                    {
                        Logger.Warning($"[SCALPER BOT] 📉 QUALITY DEGRADED: {_latestTopPrice.DepthQualityScore:F0}");
                        
                        await CloseAllPositionAsync("Quality Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[SCALPER BOT] 📊 SHORT | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s | " +
                                  $"Imbalance: {_latestTopPrice?.OrderBookImbalance:F4}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                Logger.Error($"[SCALPER BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _exitLock.Release();
            }
        }

        private async Task ClosePositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[SCALPER BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[SCALPER BOT] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[SCALPER BOT] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[SCALPER BOT] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[SCALPER BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[SCALPER BOT]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Exit:      {exitPrice:F2}");
            Logger.Info($"[SCALPER BOT]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[SCALPER BOT]    Hold Time: {holdTime:F0}s");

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
                Logger.Error($"[SCALPER BOT] ❌ FAILED TO CLOSE POSITION");
                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }
        }


        private async Task CloseAllPositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            await CancelAlllPendingOrderAsync(Platform);

            Logger.Info($"[SCALPER BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[SCALPER BOT] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[SCALPER BOT] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[SCALPER BOT] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[SCALPER BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[SCALPER BOT]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Exit:      {exitPrice:F2}");
            Logger.Info($"[SCALPER BOT]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[SCALPER BOT]    Hold Time: {holdTime:F0}s");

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
                Logger.Error($"[SCALPER BOT] ❌ FAILED TO CLOSE POSITION");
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
                Logger.Error($"[SCALPER BOT] ❌ Order lock timeout - another order in progress");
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

                Logger.Info($"[SCALPER BOT] 📤 Placing order: {side} @ {price:F2} (ID: {orderId.Substring(0, 8)}...)");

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
                        Logger.Error($"[SCALPER BOT] ❌ Order timeout after {_orderTimeout.TotalSeconds}s");
                        return false;
                    }
                }

                // Remove from pending
                _pendingOrders.TryRemove(orderId, out _);

                if (result)
                {
                    Logger.Success($"[SCALPER BOT] ✅ Order placed successfully: {side} @ {price:F2}");
                }
                else
                {
                    Logger.Error($"[SCALPER BOT] ❌ Order failed: {side} @ {price:F2}");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error placing order: {ex.Message}");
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
                Logger.Error("[SCALPER BOT] ❌ DNSE Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[SCALPER BOT] 🏦 Đang đặt lệnh DNSE {side}...");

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
                    Logger.Success($"[SCALPER BOT] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _currentDeal_DNSE = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[SCALPER BOT] ❌ DNSE - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price, CancellationToken cancellationToken)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[SCALPER BOT] ❌ Entrade Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[SCALPER BOT] 🏦 Đang đặt lệnh Entrade {side}...");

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
                    Logger.Success($"[SCALPER BOT] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _currentDeal_Entrade = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[SCALPER BOT] ❌ Entrade - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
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
                Logger.Info($"\n[SCALPER BOT] 🔍 Đang kiểm tra lệnh mở sẵn...");

                if (Platform == TradingPlatform.DNSE )
                {
                    await CheckAndRestoreDNSE();
                }

                if (Platform == TradingPlatform.Entrade )
                {
                    await CheckAndRestoreEntrade();
                }

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[SCALPER BOT] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[SCALPER BOT] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    if (enableSound)
                    {
                        _soundManager.PlaySound("open_deal");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Lỗi khi restore lệnh: {ex.Message}");
                Logger.Warning($"[SCALPER BOT] ⚠️ Bot sẽ dừng để tránh rủi ro!");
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
                    Logger.Warning($"\n[SCALPER BOT] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Info($"[SCALPER BOT]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[SCALPER BOT]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[SCALPER BOT]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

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
                Logger.Error($"[SCALPER BOT] ❌ Lỗi khi kiểm tra DNSE: {ex.Message}");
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
                    Logger.Warning($"\n[SCALPER BOT] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Info($"[SCALPER BOT]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[SCALPER BOT]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[SCALPER BOT]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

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
                Logger.Error($"[SCALPER BOT] ❌ Lỗi khi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            // ✅ CHECK IF LONG IS ALLOWED
            if (!IsLongAllowed())
            {
                Logger.Warning($"[SCALPER BOT] ⚠️  LONG position detected but LONG trading is disabled!");
                Logger.Warning($"[SCALPER BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[SCALPER BOT] ⚠️  Bot will manage this position but won't open new LONG positions");
            }

            Logger.Info($"\n[SCALPER BOT] 🔄 Đang restore LONG position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + TargetProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;
            _hasShortPosition = false;

            var currentPrice = last_tick?.matchPrice ?? 0;
            if (currentPrice == 0) { currentPrice = _currentPrice; }

                var unrealizedPL = currentPrice - _entryPrice;

            Logger.Info($"[SCALPER BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[SCALPER BOT] ✅ LONG position restored thành công!");

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            // ✅ CHECK IF SHORT IS ALLOWED
            if (!IsShortAllowed())
            {
                Logger.Warning($"[SCALPER BOT] ⚠️  SHORT position detected but SHORT trading is disabled!");
                Logger.Warning($"[SCALPER BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[SCALPER BOT] ⚠️  Bot will manage this position but won't open new SHORT positions");
            }

            Logger.Info($"\n[SCALPER BOT] 🔄 Đang restore SHORT position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - TargetProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;
            _hasLongPosition = false;

            var currentPrice = last_tick?.matchPrice ?? _bars.Last().Close;
            if (currentPrice == 0) { currentPrice = _currentPrice; }
            var unrealizedPL = _entryPrice - currentPrice;

            Logger.Info($"[SCALPER BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[SCALPER BOT] ✅ SHORT position restored thành công!");

            await Task.CompletedTask;
        }

        /// <summary>
        /// ✅ NEW: Wait for deal confirmation with retry
        /// </summary>
        private async Task WaitForDealConfirmationAsync(string platform, int maxRetries = 5)
        {
            Logger.Info($"[SCALPER BOT] ⏳ Waiting for deal confirmation...");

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
                        Logger.Success($"[SCALPER BOT] ✅ DNSE deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (platform.ToLower() == "entrade")
                {
                    if (_currentDeal_Entrade != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_Entrade.BreakEvenPrice;
                        Logger.Success($"[SCALPER BOT] ✅ Entrade deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (dealConfirmed)
                {
                    return;
                }

                Logger.Debug($"[SCALPER BOT] ⏳ Deal not found yet, retry {i + 1}/{maxRetries}...");
            }

            Logger.Warning($"[SCALPER BOT] ⚠️  Deal confirmation timeout after {maxRetries} retries");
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
        //        Logger.Error($"[SCALPER BOT] ❌ Error getting current deal: {ex.Message}");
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

                        Logger.Debug($"[SCALPER BOT] ✅ DNSE deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        Logger.Debug($"[SCALPER BOT] ℹ️  DNSE: No active deal");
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

                        Logger.Debug($"[SCALPER BOT] ✅ Entrade deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        Logger.Debug($"[SCALPER BOT] ℹ️  Entrade: No active deal");
                    }
                }

                // ═══════════════════════════════════════════════════════
                // ✅ RESET FLAGS IF NO DEAL FOUND ON ANY CHECKED PLATFORM
                // ═══════════════════════════════════════════════════════
                if ((dnseChecked || entradeChecked) && !anyDealFound)
                {
                    Logger.Debug($"[SCALPER BOT] ℹ️  No active deals found - resetting position flags");
                    _hasLongPosition = false;
                    _hasShortPosition = false;
                    _breakevenPrice = 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error getting current deal: {ex.Message}");
            }
        }

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;
            var signalQuality = _totalSignals > 0 ? ((_totalSignals - _filteredSignals) * 100.0m / _totalSignals) : 0;

            Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER BOT] 📊 STATISTICS");
            Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER BOT] Total Signals:     {_totalSignals}");
            Logger.Info($"[SCALPER BOT] Filtered Out:      {_filteredSignals}");
            Logger.Info($"[SCALPER BOT] Signal Quality:    {signalQuality:F1}%");
            Logger.Info($"[SCALPER BOT] Total Trades:      {_totalTrades}");
            Logger.Info($"[SCALPER BOT] Win Trades:        {_winTrades}");
            Logger.Info($"[SCALPER BOT] Loss Trades:       {_lossTrades}");
            Logger.Info($"[SCALPER BOT] Win Rate:          {winRate:F2}%");
            Logger.Info($"[SCALPER BOT] Total Profit:      {_totalProfit:N2} points");
            
            if (_pendingOrders.Count > 0)
            {
                Logger.Warning($"[SCALPER BOT] Pending Orders:    {_pendingOrders.Count}");
            }
            
            Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 SCALPER BOT STATUS:");
            Console.WriteLine($"   Running:       {IsRunning}");
            Console.WriteLine($"   Symbol:        {Symbol}");
            Console.WriteLine($"   Volume:        {Volume}");
            Console.WriteLine($"   Platform:      {Platform}");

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

            // ✅ ATR INFO
            if (EnableATRBasedStopLoss)
            {
                Console.WriteLine($"   ATR-Based SL/TP:     ENABLED ✅");
                Console.WriteLine($"   ATR({ATRPeriod}):           {_currentATR:F2}");
                Console.WriteLine($"   ATR SL (x{ATRStopLossMultiplier}):      {GetATRStopLoss():F2} points");
                Console.WriteLine($"   ATR TP (x{ATRTakeProfitMultiplier}):      {GetATRTakeProfit():F2} points");
                Console.WriteLine($"   R:R Ratio:           1:{GetRiskRewardRatio():F2}");
            }
            else
            {
                Console.WriteLine($"   Target Profit:       {TargetProfit} points");
                Console.WriteLine($"   Stop Loss:           {StopLoss} points");
                Console.WriteLine($"   R:R Ratio:           1:{(TargetProfit / StopLoss):F2}");
            }

            // ✅ ADAPTIVE PARAMETERS INFO
            if (EnableAdaptiveParameters)
            {
                Console.WriteLine($"\n   🔄 ADAPTIVE PARAMETERS:  ENABLED ✅");
                Console.WriteLine($"   Current Volatility:  {_currentVolatility:F6}");
                Console.WriteLine($"   Average Volatility:  {_averageVolatility:F6}");
                Console.WriteLine($"   Volatility Ratio:    {(_averageVolatility > 0 ? _currentVolatility / _averageVolatility : 0):F2}x");
                Console.WriteLine($"   Regime:              {_currentRegime}");

                if (_currentRegime != VolatilityRegime.Normal)
                {
                    Console.WriteLine($"   Base TP:             {_baseTargetProfit:F2} → {TargetProfit:F2}");
                    Console.WriteLine($"   Base SL:             {_baseStopLoss:F2} → {StopLoss:F2}");
                    Console.WriteLine($"   Base Imbalance:      {_baseImbalanceThreshold:F4} → {ImbalanceThreshold:F4}");
                }
            }

            Console.WriteLine($"   Imbalance Threshold: {ImbalanceThreshold:F2}");
            Console.WriteLine($"   Min Quality:         {MinQualityScore}");
            Console.WriteLine($"   Foreign Threshold:   {ForeignNetThreshold:N0}");
            Console.WriteLine($"   Trade Cooldown:      {TradeCooldownSeconds}s");
            Console.WriteLine($"   Analysis Depth:      {AnalysisDepth} levels");
            Console.WriteLine($"   Max Spread:          {MaxSpreadPercent:F2}%");

            if (_latestTopPrice != null)
            {
                Console.WriteLine($"\n📊 CURRENT MARKET:");
                Console.WriteLine($"   Imbalance:     {_latestTopPrice.OrderBookImbalance:F4}");
                Console.WriteLine($"   Quality:       {_latestTopPrice.DepthQualityScore:F0}/100");
                Console.WriteLine($"   Spread:        {_latestTopPrice.SpreadPercent:F3}%");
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
        public void LoadConfiguration(string configName = "ScalperBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[SCALPER BOT] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[SCALPER BOT] 📥 Loading configuration from {configName}.json...");


            // ✅ REVERSE DIRECTION SETTINGS
            EnableReverseAfterTP = config.GetBool("enableReverseAfterTP", EnableReverseAfterTP);
            MaxReverseCycles = config.GetInt("maxReverseCycles", MaxReverseCycles);
            ResetDirectionAfterMinutes = config.GetInt("resetDirectionAfterMinutes", ResetDirectionAfterMinutes);
            reverseOrder = config.GetBool("reverseOrder", reverseOrder);
            // ═══════════════════════════════════════════════════════
            // TRADING SETTINGS
            // ═══════════════════════════════════════════════════════
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            BarPeriodMinutes = config.GetInt("barPeriodMinutes", BarPeriodMinutes);
            DirectionStr = config.GetString("tradingDirection", DirectionStr);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);
            _tradingFee = config.GetDecimal("tradingFee", _tradingFee);
            PositionCheckIntervalSeconds = config.GetInt("positionCheckIntervalSeconds", PositionCheckIntervalSeconds);

            // ═══════════════════════════════════════════════════════
            // STRATEGY PARAMETERS
            // ═══════════════════════════════════════════════════════
            TargetProfit = config.GetDecimal("targetProfit", TargetProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            ImbalanceThreshold = config.GetDecimal("imbalanceThreshold", ImbalanceThreshold);
            MinQualityScore = config.GetDecimal("minQualityScore", MinQualityScore);
            ForeignNetThreshold = config.GetLong("foreignNetThreshold", ForeignNetThreshold);
            TradeCooldownSeconds = config.GetInt("tradeCooldownSeconds", TradeCooldownSeconds);
            AnalysisDepth = config.GetInt("analysisDepth", AnalysisDepth);
            MaxSpreadPercent = config.GetDecimal("maxSpreadPercent", MaxSpreadPercent);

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


            // ✅ ATR-BASED STOP LOSS SETTINGS
            EnableATRBasedStopLoss = config.GetBool("enableATRBasedStopLoss", EnableATRBasedStopLoss);
            ATRPeriod = config.GetInt("atrPeriod", ATRPeriod);
            ATRStopLossMultiplier = config.GetDecimal("atrStopLossMultiplier", ATRStopLossMultiplier);
            ATRTakeProfitMultiplier = config.GetDecimal("atrTakeProfitMultiplier", ATRTakeProfitMultiplier);
            MinStopLoss = config.GetDecimal("minStopLoss", MinStopLoss);
            MaxStopLoss = config.GetDecimal("maxStopLoss", MaxStopLoss);
            MinTakeProfit = config.GetDecimal("minTakeProfit", MinTakeProfit);
            MaxTakeProfit = config.GetDecimal("maxTakeProfit", MaxTakeProfit);

            // ✅ ADAPTIVE PARAMETERS SETTINGS
            EnableAdaptiveParameters = config.GetBool("enableAdaptiveParameters", EnableAdaptiveParameters);
            VolatilityLookback = config.GetInt("volatilityLookback", VolatilityLookback);
            HighVolatilityThreshold = config.GetDecimal("highVolatilityThreshold", HighVolatilityThreshold);
            LowVolatilityThreshold = config.GetDecimal("lowVolatilityThreshold", LowVolatilityThreshold);
            HighVolatilityAdjustment = config.GetDecimal("highVolatilityAdjustment", HighVolatilityAdjustment);
            LowVolatilityAdjustment = config.GetDecimal("lowVolatilityAdjustment", LowVolatilityAdjustment);
            AdaptImbalanceThreshold = config.GetBool("adaptImbalanceThreshold", AdaptImbalanceThreshold);
            AdaptQualityThreshold = config.GetBool("adaptQualityThreshold", AdaptQualityThreshold);
            AdaptiveUpdateIntervalSeconds = config.GetInt("adaptiveUpdateIntervalSeconds", AdaptiveUpdateIntervalSeconds);


            // ═══════════════════════════════════════════════════════
            // PARSE PLATFORM ENUM
            // ═══════════════════════════════════════════════════════
            Platform = ParseTradingPlatform(_platformStr);
            Direction = ParseTradingDirection(DirectionStr);

            Logger.Success($"[SCALPER BOT] ✅ Configuration loaded successfully!");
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
            Console.WriteLine($"   ReverseOrder:        {reverseOrder}");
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
            Console.WriteLine($"   Max Spread:          {MaxSpreadPercent:F2}%");
            Console.WriteLine($"   Analysis Depth:      {AnalysisDepth} levels");

            Console.WriteLine($"\n   ⏱️  TIME MANAGEMENT:");
            Console.WriteLine($"   {"─",70}");
            //Console.WriteLine($"   Max Hold Time:       {MaxHoldTimeSeconds}s ({MaxHoldTimeSeconds / 60:F1} minutes)");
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
                    Logger.Debug($"[SCALPER BOT] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            // Check excluded hours
            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[SCALPER BOT] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            // Parse start and end times
            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[SCALPER BOT] ⚠️  Invalid start time format: {TradingStartTime}");
                return true; // Allow trading if invalid format
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[SCALPER BOT] ⚠️  Invalid end time format: {TradingEndTime}");
                return true; // Allow trading if invalid format
            }

            var currentTime = now.TimeOfDay;

            // Check if within trading hours
            if (currentTime < startTime)
            {
                Logger.Debug($"[SCALPER BOT] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[SCALPER BOT] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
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
                Logger.Debug($"[SCALPER BOT] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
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
            Logger.Warning($"[SCALPER BOT] ⚠️  FORCE CLEARING ALL LOCKS!");
            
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
            
            Logger.Success($"[SCALPER BOT] ✅ All locks cleared");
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

            Logger.Info($"[SCALPER BOT] ✅ Position check timer started (every {PositionCheckIntervalSeconds}s)");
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
                Logger.Debug($"[SCALPER BOT] Position check timer stopped");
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

                Logger.Debug($"[SCALPER BOT] 🔍 Periodic position check...");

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
                    Logger.Warning($"[SCALPER BOT] ⚠️  POSITION CLOSED MANUALLY DETECTED!");
                    Logger.Info($"[SCALPER BOT] ℹ️  Previous: {(hadLongPosition ? "LONG" : "SHORT")} → Current: NONE");

                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }

                    // Reset all position-related variables
                    _positionRestored = false;
                    _positionEntryTime = DateTime.MinValue;

                    Logger.Success($"[SCALPER BOT] ✅ Bot state synchronized with actual position");
                }

                // Log current state
                if (_hasLongPosition || _hasShortPosition)
                {
                    Logger.Debug($"[SCALPER BOT] ✅ Position confirmed: {(_hasLongPosition ? "LONG" : "SHORT")} @ {_breakevenPrice:F2}");
                }
                else
                {
                    Logger.Debug($"[SCALPER BOT] ✅ No position (ready for new entry)");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error in periodic position check: {ex.Message}");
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
                    Logger.Warning($"[SCALPER BOT] 🔄 Max reverse cycles reached ({MaxReverseCycles})");
                    Logger.Info($"[SCALPER BOT] 🔄 Resetting to original direction: {GetDirectionString(_originalDirection)}");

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

                    Logger.Warning($"[SCALPER BOT] 🔄 DIRECTION REVERSED: LONG → SHORT ONLY");
                }
                else if (previousSide == "SHORT")
                {
                    _currentDirection = TradingDirection.LongOnly;
                    Direction = TradingDirection.LongOnly;

                    Logger.Warning($"[SCALPER BOT] 🔄 DIRECTION REVERSED: SHORT → LONG ONLY");
                }

                Logger.Info($"[SCALPER BOT] 🔄 Reverse count: {_reverseCount}/{(MaxReverseCycles == 0 ? "∞" : MaxReverseCycles.ToString())}");
                Logger.Success($"[SCALPER BOT] 🔄 New direction: {GetDirectionDisplayString()}");

                if (enableSound)
                {
                    _soundManager.PlaySound("notification");
                }

                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error reversing direction: {ex.Message}");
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
                Logger.Info($"[SCALPER BOT] 🔄 Auto-reset direction after {timeSinceLastReverse:F1} minutes");
                Logger.Info($"[SCALPER BOT] 🔄 Resetting to original: {GetDirectionString(_originalDirection)}");

                _currentDirection = _originalDirection;
                Direction = _originalDirection;
                _reverseCount = 0;

                Logger.Success($"[SCALPER BOT] ✅ Direction reset complete");
            }
        }

        /// <summary>
        /// Manually reset direction to original
        /// </summary>
        public void ResetToOriginalDirection()
        {
            Logger.Warning($"[SCALPER BOT] 🔄 MANUAL RESET TO ORIGINAL DIRECTION");
            Logger.Info($"[SCALPER BOT]    Current: {GetDirectionDisplayString()}");
            Logger.Info($"[SCALPER BOT]    Original: {GetDirectionString(_originalDirection)}");

            _currentDirection = _originalDirection;
            Direction = _originalDirection;
            _reverseCount = 0;
            _lastReverseTime = DateTime.Now;

            Logger.Success($"[SCALPER BOT] ✅ Reset complete: {GetDirectionDisplayString()}");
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

                    Logger.Success($"[SCALPER BOT] 🎯 TRAILING STOP ACTIVATED!");
                    Logger.Info($"[SCALPER BOT]    Current Price: {currentPrice:F2}");
                    Logger.Info($"[SCALPER BOT]    Current PnL: {currentPnL:+0.00;-0.00} points");
                    Logger.Info($"[SCALPER BOT]    Initial TS: {_trailingStopPrice:F2}");
                    Logger.Info($"[SCALPER BOT]    Distance: {TrailingStopDistance:F1} points");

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

                        Logger.Info($"[SCALPER BOT] 📈 TRAILING STOP UPDATED:");
                        Logger.Info($"[SCALPER BOT]    Price: {oldHighest:F2} → {_highestPrice:F2} (+{priceIncrease:F2})");
                        Logger.Info($"[SCALPER BOT]    TS: {oldTrailingStop:F2} → {_trailingStopPrice:F2}");
                        Logger.Info($"[SCALPER BOT]    Locked Profit: {(_trailingStopPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee))):+0.00;-0.00} points");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error updating trailing stop for LONG: {ex.Message}");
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

                    Logger.Success($"[SCALPER BOT] 🎯 TRAILING STOP ACTIVATED!");
                    Logger.Info($"[SCALPER BOT]    Current Price: {currentPrice:F2}");
                    Logger.Info($"[SCALPER BOT]    Current PnL: {currentPnL:+0.00;-0.00} points");
                    Logger.Info($"[SCALPER BOT]    Initial TS: {_trailingStopPrice:F2}");
                    Logger.Info($"[SCALPER BOT]    Distance: {TrailingStopDistance:F1} points");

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

                        Logger.Info($"[SCALPER BOT] 📉 TRAILING STOP UPDATED:");
                        Logger.Info($"[SCALPER BOT]    Price: {oldLowest:F2} → {_lowestPrice:F2} (-{priceDecrease:F2})");
                        Logger.Info($"[SCALPER BOT]    TS: {oldTrailingStop:F2} → {_trailingStopPrice:F2}");
                        Logger.Info($"[SCALPER BOT]    Locked Profit: {((_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - _trailingStopPrice):+0.00;-0.00} points");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error updating trailing stop for SHORT: {ex.Message}");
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

        // ═══════════════════════════════════════════════════════
        // ATR CALCULATION ENGINE (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate Average True Range (ATR)
        /// </summary>
        private decimal CalculateATR(int period)
        {
            try
            {
                if (_bars.Count < period + 1)
                {
                    Logger.Debug($"[SCALPER BOT] ⚠️  Not enough bars for ATR calculation: {_bars.Count} < {period + 1}");
                    return 0;
                }

                var recentBars = _bars.TakeLast(period + 1).ToList();
                var trueRanges = new List<decimal>();

                for (int i = 1; i < recentBars.Count; i++)
                {
                    var currentBar = recentBars[i];
                    var previousBar = recentBars[i - 1];

                    // True Range = Max of:
                    // 1. Current High - Current Low
                    // 2. |Current High - Previous Close|
                    // 3. |Current Low - Previous Close|
                    var tr1 = currentBar.High - currentBar.Low;
                    var tr2 = Math.Abs(currentBar.High - previousBar.Close);
                    var tr3 = Math.Abs(currentBar.Low - previousBar.Close);

                    var trueRange = Math.Max(tr1, Math.Max(tr2, tr3));
                    trueRanges.Add(trueRange);
                }

                // ATR = Simple Moving Average of True Ranges
                var atr = trueRanges.Average();

                return atr;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error calculating ATR: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Calculate smoothed ATR (Exponential Moving Average)
        /// </summary>
        private decimal CalculateSmoothedATR(int period)
        {
            try
            {
                if (_bars.Count < period + 1)
                    return 0;

                var recentBars = _bars.TakeLast(period + 1).ToList();
                var trueRanges = new List<decimal>();

                // Calculate True Ranges
                for (int i = 1; i < recentBars.Count; i++)
                {
                    var currentBar = recentBars[i];
                    var previousBar = recentBars[i - 1];

                    var tr1 = currentBar.High - currentBar.Low;
                    var tr2 = Math.Abs(currentBar.High - previousBar.Close);
                    var tr3 = Math.Abs(currentBar.Low - previousBar.Close);

                    var trueRange = Math.Max(tr1, Math.Max(tr2, tr3));
                    trueRanges.Add(trueRange);
                }

                // EMA smoothing
                var multiplier = 2.0m / (period + 1);
                var ema = trueRanges[0];

                for (int i = 1; i < trueRanges.Count; i++)
                {
                    ema = (trueRanges[i] * multiplier) + (ema * (1 - multiplier));
                }

                return ema;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error calculating smoothed ATR: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Update ATR value
        /// </summary>
        private void UpdateATR()
        {
            try
            {
                if (!EnableATRBasedStopLoss)
                    return;

                var atr = CalculateSmoothedATR(ATRPeriod);

                if (atr > 0)
                {
                    _currentATR = atr;

                    // Store in history for analysis
                    _atrHistory.Add(atr);
                    if (_atrHistory.Count > 100)
                    {
                        _atrHistory.RemoveAt(0);
                    }

                    Logger.Debug($"[SCALPER BOT] 📊 ATR({ATRPeriod}) = {_currentATR:F2}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error updating ATR: {ex.Message}");
            }
        }

        /// <summary>
        /// Get ATR-based stop loss
        /// </summary>
        private decimal GetATRStopLoss()
        {
            if (!EnableATRBasedStopLoss || _currentATR == 0)
                return StopLoss;

            var atrStopLoss = _currentATR * ATRStopLossMultiplier;

            // Apply min/max limits
            atrStopLoss = Math.Max(MinStopLoss, atrStopLoss);
            atrStopLoss = Math.Min(MaxStopLoss, atrStopLoss);

            Logger.Debug($"[SCALPER BOT] 🎯 ATR Stop Loss: {atrStopLoss:F2} (ATR: {_currentATR:F2} x {ATRStopLossMultiplier})");

            return atrStopLoss;
        }

        /// <summary>
        /// Get ATR-based take profit
        /// </summary>
        private decimal GetATRTakeProfit()
        {
            if (!EnableATRBasedStopLoss || _currentATR == 0)
                return TargetProfit;

            var atrTakeProfit = _currentATR * ATRTakeProfitMultiplier;

            // Apply min/max limits
            atrTakeProfit = Math.Max(MinTakeProfit, atrTakeProfit);
            atrTakeProfit = Math.Min(MaxTakeProfit, atrTakeProfit);

            Logger.Debug($"[SCALPER BOT] 🎯 ATR Take Profit: {atrTakeProfit:F2} (ATR: {_currentATR:F2} x {ATRTakeProfitMultiplier})");

            return atrTakeProfit;
        }

        /// <summary>
        /// Get current Risk:Reward ratio
        /// </summary>
        private decimal GetRiskRewardRatio()
        {
            var tp = EnableATRBasedStopLoss ? GetATRTakeProfit() : TargetProfit;
            var sl = EnableATRBasedStopLoss ? GetATRStopLoss() : StopLoss;

            if (sl == 0) return 0;

            return tp / sl;
        }


        // ═══════════════════════════════════════════════════════
        // VOLATILITY CALCULATION ENGINE (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate volatility (standard deviation of returns)
        /// </summary>
        private decimal CalculateVolatility(int period)
        {
            try
            {
                if (_bars.Count < period + 1)
                    return 0;

                var recentBars = _bars.TakeLast(period + 1).ToList();
                var returns = new List<decimal>();

                // Calculate returns
                for (int i = 1; i < recentBars.Count; i++)
                {
                    var returnValue = (recentBars[i].Close - recentBars[i - 1].Close) / recentBars[i - 1].Close;
                    returns.Add(returnValue);
                }

                // Calculate standard deviation
                var mean = returns.Average();
                var sumOfSquares = returns.Sum(r => (r - mean) * (r - mean));
                var variance = sumOfSquares / returns.Count;
                var stdDev = (decimal)Math.Sqrt((double)variance);

                // Annualize (assuming 1-minute bars, 300 bars per day)
                var annualizedVolatility = stdDev * (decimal)Math.Sqrt(300 / BarPeriodMinutes);

                return annualizedVolatility;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error calculating volatility: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Update volatility metrics
        /// </summary>
        private void UpdateVolatility()
        {
            try
            {
                if (!EnableAdaptiveParameters)
                    return;

                var volatility = CalculateVolatility(VolatilityLookback);

                if (volatility > 0)
                {
                    _currentVolatility = volatility;

                    // Store in history
                    _volatilityHistory.Add(volatility);
                    if (_volatilityHistory.Count > 100)
                    {
                        _volatilityHistory.RemoveAt(0);
                    }

                    // Calculate average volatility
                    if (_volatilityHistory.Count >= 20)
                    {
                        _averageVolatility = _volatilityHistory.TakeLast(50).Average();
                    }

                    // Determine volatility regime
                    UpdateVolatilityRegime();

                    Logger.Debug($"[SCALPER BOT] 📊 Volatility: {_currentVolatility:F6} (Avg: {_averageVolatility:F6}) [{_currentRegime}]");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error updating volatility: {ex.Message}");
            }
        }

        /// <summary>
        /// Update volatility regime
        /// </summary>
        private void UpdateVolatilityRegime()
        {
            if (_averageVolatility == 0)
            {
                _currentRegime = VolatilityRegime.Normal;
                return;
            }

            var ratio = _currentVolatility / _averageVolatility;

            var previousRegime = _currentRegime;

            if (ratio >= HighVolatilityThreshold)
            {
                _currentRegime = VolatilityRegime.High;
            }
            else if (ratio <= LowVolatilityThreshold)
            {
                _currentRegime = VolatilityRegime.Low;
            }
            else
            {
                _currentRegime = VolatilityRegime.Normal;
            }

            // Log regime change
            if (_currentRegime != previousRegime)
            {
                Logger.Warning($"[SCALPER BOT] 🔄 VOLATILITY REGIME CHANGED: {previousRegime} → {_currentRegime}");
                Logger.Info($"[SCALPER BOT]    Current: {_currentVolatility:F6}");
                Logger.Info($"[SCALPER BOT]    Average: {_averageVolatility:F6}");
                Logger.Info($"[SCALPER BOT]    Ratio: {ratio:F2}x");

                if (enableSound)
                {
                    _soundManager.PlaySound("notification");
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // ADAPTIVE PARAMETERS ENGINE (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Initialize base parameters (store original values)
        /// </summary>
        private void InitializeBaseParameters()
        {
            _baseTargetProfit = TargetProfit;
            _baseStopLoss = StopLoss;
            _baseImbalanceThreshold = ImbalanceThreshold;
            _baseMinQualityScore = MinQualityScore;

            Logger.Info($"[SCALPER BOT] 📊 Base parameters initialized:");
            Logger.Info($"[SCALPER BOT]    Target Profit: {_baseTargetProfit:F2}");
            Logger.Info($"[SCALPER BOT]    Stop Loss: {_baseStopLoss:F2}");
            Logger.Info($"[SCALPER BOT]    Imbalance Threshold: {_baseImbalanceThreshold:F4}");
            Logger.Info($"[SCALPER BOT]    Min Quality Score: {_baseMinQualityScore:F0}");
        }

        /// <summary>
        /// Adapt parameters based on current market conditions
        /// </summary>
        private void AdaptParameters()
        {
            try
            {
                if (!EnableAdaptiveParameters)
                    return;

                // Throttle updates
                var now = DateTime.Now;
                if ((now - _lastAdaptiveUpdate).TotalSeconds < AdaptiveUpdateIntervalSeconds)
                    return;

                _lastAdaptiveUpdate = now;

                Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");
                Logger.Info($"[SCALPER BOT] 🔄 ADAPTING PARAMETERS");
                Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════");

                // Store old values for comparison
                var oldTP = TargetProfit;
                var oldSL = StopLoss;
                var oldImbalance = ImbalanceThreshold;
                var oldQuality = MinQualityScore;

                // ─────────────────────────────────────────────────────
                // ADAPT BASED ON VOLATILITY REGIME
                // ─────────────────────────────────────────────────────
                decimal adjustmentFactor = 1.0m;

                switch (_currentRegime)
                {
                    case VolatilityRegime.High:
                        adjustmentFactor = HighVolatilityAdjustment;
                        Logger.Warning($"[SCALPER BOT] 📈 HIGH VOLATILITY MODE (x{adjustmentFactor})");
                        break;

                    case VolatilityRegime.Low:
                        adjustmentFactor = LowVolatilityAdjustment;
                        Logger.Info($"[SCALPER BOT] 📉 LOW VOLATILITY MODE (x{adjustmentFactor})");
                        break;

                    case VolatilityRegime.Normal:
                        adjustmentFactor = 1.0m;
                        Logger.Info($"[SCALPER BOT] 📊 NORMAL VOLATILITY MODE");
                        break;
                }

                // ─────────────────────────────────────────────────────
                // ADJUST TP/SL
                // ─────────────────────────────────────────────────────
                if (!EnableATRBasedStopLoss)
                {
                    // Only adjust if not using ATR (ATR already handles volatility)
                    TargetProfit = _baseTargetProfit * adjustmentFactor;
                    StopLoss = _baseStopLoss * adjustmentFactor;

                    // Apply limits
                    TargetProfit = Math.Max(MinTakeProfit, Math.Min(MaxTakeProfit, TargetProfit));
                    StopLoss = Math.Max(MinStopLoss, Math.Min(MaxStopLoss, StopLoss));

                    Logger.Info($"[SCALPER BOT] Target Profit : {TargetProfit} points");
                    Logger.Info($"[SCALPER BOT] Stop Loss : {StopLoss} points");
                    Logger.Info($"[SCALPER BOT] R:R Ratio: 1:{(TargetProfit / StopLoss):F2}");

                }

                // ─────────────────────────────────────────────────────
                // ADJUST IMBALANCE THRESHOLD 
                // ─────────────────────────────────────────────────────
                if (AdaptImbalanceThreshold)
                {
                    if (_currentRegime == VolatilityRegime.High)
                    {
                        // High volatility → require stronger imbalance
                        ImbalanceThreshold = _baseImbalanceThreshold * 1.2m;
                    }
                    else if (_currentRegime == VolatilityRegime.Low)
                    {
                        // Low volatility → accept weaker imbalance
                        ImbalanceThreshold = _baseImbalanceThreshold * 0.8m;
                    }
                    else
                    {
                        ImbalanceThreshold = _baseImbalanceThreshold;
                    }

                    // Keep within reasonable range
                    ImbalanceThreshold = Math.Max(0.05m, Math.Min(0.5m, ImbalanceThreshold));
                }

                // ─────────────────────────────────────────────────────
                // ADJUST QUALITY THRESHOLD
                // ─────────────────────────────────────────────────────
                if (AdaptQualityThreshold)
                {
                    if (_currentRegime == VolatilityRegime.High)
                    {
                        // High volatility → require higher quality
                        MinQualityScore = _baseMinQualityScore * 1.1m;
                    }
                    else if (_currentRegime == VolatilityRegime.Low)
                    {
                        // Low volatility → accept lower quality
                        MinQualityScore = _baseMinQualityScore * 0.9m;
                    }
                    else
                    {
                        MinQualityScore = _baseMinQualityScore;
                    }

                    // Keep within range
                    MinQualityScore = Math.Max(30m, Math.Min(80m, MinQualityScore));
                }

                // ─────────────────────────────────────────────────────
                // LOG CHANGES
                // ─────────────────────────────────────────────────────
                Logger.Info($"[SCALPER BOT] 📊 PARAMETER CHANGES:");

                if (Math.Abs(oldTP - TargetProfit) > 0.01m)
                {
                    Logger.Info($"[SCALPER BOT]    Target Profit: {oldTP:F2} → {TargetProfit:F2} ({(TargetProfit - oldTP):+0.00;-0.00})");
                }

                if (Math.Abs(oldSL - StopLoss) > 0.01m)
                {
                    Logger.Info($"[SCALPER BOT]    Stop Loss: {oldSL:F2} → {StopLoss:F2} ({(StopLoss - oldSL):+0.00;-0.00})");
                }

                if (Math.Abs(oldImbalance - ImbalanceThreshold) > 0.001m)
                {
                    Logger.Info($"[SCALPER BOT]    Imbalance: {oldImbalance:F4} → {ImbalanceThreshold:F4}");
                }

                if (Math.Abs(oldQuality - MinQualityScore) > 0.1m)
                {
                    Logger.Info($"[SCALPER BOT]    Quality: {oldQuality:F0} → {MinQualityScore:F0}");
                }

                var rr = GetRiskRewardRatio();
                Logger.Info($"[SCALPER BOT]    R:R Ratio: 1:{rr:F2}");

                Logger.Info($"[SCALPER BOT] ═══════════════════════════════════════\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error adapting parameters: {ex.Message}");
            }
        }

        /// <summary>
        /// Reset parameters to base values
        /// </summary>
        public void ResetToBaseParameters()
        {
            Logger.Warning($"[SCALPER BOT] 🔄 RESETTING TO BASE PARAMETERS");

            TargetProfit = _baseTargetProfit;
            StopLoss = _baseStopLoss;
            ImbalanceThreshold = _baseImbalanceThreshold;
            MinQualityScore = _baseMinQualityScore;

            Logger.Success($"[SCALPER BOT] ✅ Parameters reset complete");
        }


        /// <summary>
        /// Start ATR calculation timer
        /// </summary>
        private void StartATRCalculationTimer()
        {
            // Update every bar close (1 minute for 1m timeframe)
            _atrCalculationTimer = new System.Timers.Timer(60000); // 60 seconds
            _atrCalculationTimer.Elapsed += (sender, e) => OnATRTimerElapsed();
            _atrCalculationTimer.AutoReset = true;
            _atrCalculationTimer.Start();

            Logger.Info($"[SCALPER BOT] ✅ ATR calculation timer started");
        }

        /// <summary>
        /// Stop ATR calculation timer
        /// </summary>
        private void StopATRCalculationTimer()
        {
            if (_atrCalculationTimer != null)
            {
                _atrCalculationTimer.Stop();
                _atrCalculationTimer.Dispose();
                _atrCalculationTimer = null;
                Logger.Debug($"[SCALPER BOT] ATR calculation timer stopped");
            }
        }

        /// <summary>
        /// ATR timer elapsed handler
        /// </summary>
        private void OnATRTimerElapsed()
        {
            try
            {
                // Update ATR
                if (EnableATRBasedStopLoss)
                {
                    UpdateATR();
                }

                // Update volatility
                if (EnableAdaptiveParameters)
                {
                    UpdateVolatility();
                }

                // Adapt parameters
                if (EnableAdaptiveParameters)
                {
                    AdaptParameters();
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER BOT] ❌ Error in ATR timer: {ex.Message}");
            }
        }


    }
}

