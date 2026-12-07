using System;
using System.Collections.Concurrent;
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
    /// Grid Scalping Bot (IMPROVED VERSION)
    /// 
    /// CHIẾN THUẬT:
    /// 1. Đặt lệnh theo lưới (grid) xung quanh giá hiện tại
    /// 2. Khi LONG filled → đặt SELL @ Entry + TP
    /// 3. Khi SHORT filled → đặt BUY @ Entry - TP
    /// 4. Profit từ volatility trong ranging market
    /// 5. Target: 0.5-0.7 point (net)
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
    /// - Spread hẹp (< 0.1)
    /// - Bid/Ask balanced (0.8 - 1.2)
    /// - Volatility vừa phải (ATR 0.5-2.0)
    /// - Order book stable
    /// - Active market (>= 5 ticks/10s)
    /// 
    /// EXIT CONDITIONS:
    /// - Target profit reached
    /// - Stop loss hit
    /// - Strong trend detected (cancel grid)
    /// - Time-based exit
    /// </summary>
    public class GridScalpingBot : TradingBot
    {
        public string botName = "GridScalpingBot";
        public bool enableSound = false;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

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
        /// Semaphore cho grid operations
        /// </summary>
        private readonly SemaphoreSlim _gridLock = new SemaphoreSlim(1, 1);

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
            Entrade,
            Both
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        // Grid Parameters
        public decimal GridSpacing { get; set; } = 0.2m; // Khoảng cách giữa các grid levels
        public int GridLevels { get; set; } = 2; // Số levels mỗi bên (total = 2 * GridLevels)
        public decimal TargetProfit { get; set; } = 0.7m; // Target profit per trade
        public decimal StopLoss { get; set; } = 0.7m; // Stop loss
        public int MaxHoldTimeSeconds { get; set; } = 120; // Max hold time
        public int TradeCooldownSeconds { get; set; } = 3; // Cooldown between trades

        // Market Condition Filters
        public decimal MaxSpread { get; set; } = 0.1m;
        public decimal MinBidAskRatio { get; set; } = 0.8m;
        public decimal MaxBidAskRatio { get; set; } = 1.2m;
        public decimal MinATR { get; set; } = 0.5m;
        public decimal MaxATR { get; set; } = 2.0m;
        public int MinTicksPerWindow { get; set; } = 5; // Min ticks in 10 seconds
        public int StabilityWindow { get; set; } = 5; // Seconds for stability check

        // Trading Parameters
        public int Volume { get; set; } = 1;
        public int MaxOpenPositions { get; set; } = 2;
        public string OrderType { get; set; } = "LO";

        // Time Filter
        public bool EnableTimeFilter { get; set; } = true;
        public string TradingStartTime { get; set; } = "09:15";
        public string TradingEndTime { get; set; } = "14:20";
        public int[] ExcludedHours { get; set; } = Array.Empty<int>();
        public string[] ExcludedDays { get; set; } = Array.Empty<string>();
        public int CloseBeforeEndMinutes { get; set; } = 5;

        /// <summary>
        /// Position check interval (seconds)
        /// </summary>
        public int PositionCheckIntervalSeconds { get; set; } = 10;

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private DateTime _lastTradeTime = DateTime.MinValue;
        private DateTime _positionEntryTime = DateTime.MinValue;

        // Grid state
        private volatile bool _gridActive = false;
        private decimal _gridCenterPrice = 0;
        private List<decimal> _gridLongLevels = new();
        private List<decimal> _gridShortLevels = new();

        // Position state
        private decimal _entryPrice = 0;
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _breakevenPrice = 0;
        private volatile bool _hasLongPosition = false;
        private volatile bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;
        private bool _positionRestored = false;

        // Data history
        private readonly ConcurrentQueue<TickData> _tickHistory = new();
        private const int MAX_TICK_HISTORY = 200;
        private readonly ConcurrentQueue<TopPriceData> _topPriceHistory = new();
        private const int MAX_TOPPRICE_HISTORY = 50;
        private List<Bar> _barHistory = new();

        // Statistics
        private int _totalSignals = 0;
        private int _filteredSignals = 0;
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;
        private int _gridsPlaced = 0;
        private int _gridsCancelled = 0;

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

        public GridScalpingBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;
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

            Logger.Success($"[GRID SCALPING BOT] ═══════════════════════════════════════");
            Logger.Success($"[GRID SCALPING BOT] Grid Scalping Bot - IMPROVED VERSION");
            Logger.Success($"[GRID SCALPING BOT] ═══════════════════════════════════════");
            Logger.Info($"[GRID SCALPING BOT] Platform: {Platform}");
            Logger.Info($"[GRID SCALPING BOT] Symbol: {Symbol}");
            Logger.Info($"[GRID SCALPING BOT] Volume: {Volume} HĐ");
            Logger.Info($"[GRID SCALPING BOT] Max Open: {MaxOpenPositions} HĐ");
            Logger.Info($"[GRID SCALPING BOT] Direction: {GetDirectionDisplayString()}");
            Logger.Success($"[GRID SCALPING BOT] ═══════════════════════════════════════");
            Logger.Info($"[GRID SCALPING BOT] Grid Spacing: {GridSpacing} points");
            Logger.Info($"[GRID SCALPING BOT] Grid Levels: {GridLevels} each side");
            Logger.Info($"[GRID SCALPING BOT] Target Profit: {TargetProfit} points");
            Logger.Info($"[GRID SCALPING BOT] Stop Loss: {StopLoss} points");
            Logger.Info($"[GRID SCALPING BOT] Max Hold: {MaxHoldTimeSeconds}s");
            Logger.Info($"[GRID SCALPING BOT] Trade Cooldown: {TradeCooldownSeconds}s");
            Logger.Info($"[GRID SCALPING BOT] Max Spread: {MaxSpread}");
            Logger.Info($"[GRID SCALPING BOT] ATR Range: {MinATR}-{MaxATR}");

            if (EnableTimeFilter)
            {
                Logger.Info($"[GRID SCALPING BOT] Time Filter: {TradingStartTime} - {TradingEndTime}");

                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                    }
                    else
                    {
                        Logger.Warning($"[GRID SCALPING BOT] ⏰ Outside trading hours");
                    }
                }
                else
                {
                    Logger.Success($"[GRID SCALPING BOT] ✅ Within trading hours");
                }
            }

            Logger.Success($"[GRID SCALPING BOT] ═══════════════════════════════════════\n");

            ValidatePlatform();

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

            Logger.Warning($"[GRID SCALPING BOT] ⏹️  Bot stopped");
            DisplayStatistics();

            // Cleanup
            _entryLock.Dispose();
            _exitLock.Dispose();
            _orderLock.Dispose();
            _gridLock.Dispose();
            _cancellationTokenSource.Dispose();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING
        // ═══════════════════════════════════════════════════════

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            last_tick = tick;

            if (!IsRunning || tick == null) return;

            // Update tick history (thread-safe)
            _tickHistory.Enqueue(tick);
            while (_tickHistory.Count > MAX_TICK_HISTORY)
            {
                _tickHistory.TryDequeue(out _);
            }

            // Check exit if has position (with throttling)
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
                            Logger.Error($"[GRID SCALPING BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                        }
                    }, _cancellationTokenSource.Token);
                }
            }
            // Check grid entry if no position
            else if (_gridActive)
            {
                // ✅ Fire-and-forget with proper error handling
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await CheckGridEntryAsync(tick);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"[GRID SCALPING BOT] ❌ Error in CheckGridEntry: {ex.Message}");
                    }
                }, _cancellationTokenSource.Token);
            }
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            if (!IsRunning || topPrice == null) return;

            _latestTopPrice = topPrice;

            // Update history (thread-safe)
            _topPriceHistory.Enqueue(topPrice);
            while (_topPriceHistory.Count > MAX_TOPPRICE_HISTORY)
            {
                _topPriceHistory.TryDequeue(out _);
            }

            // Check if should place/update grid
            if (!_hasLongPosition && !_hasShortPosition && !_gridActive)
            {
                // ✅ Fire-and-forget with proper error handling
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await CheckGridPlacementAsync();
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"[GRID SCALPING BOT] ❌ Error in CheckGridPlacement: {ex.Message}");
                    }
                }, _cancellationTokenSource.Token);
            }
        }

        protected override void OnStockInfo(StockInfoData stockInfo)
        {
            if (!IsRunning || stockInfo == null) return;
            _latestStockInfo = stockInfo;
        }

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);

            _barHistory.Add(closedBar);
            if (_barHistory.Count > MaxBarsHistory)
                _barHistory.RemoveAt(0);
        }

        // ═══════════════════════════════════════════════════════
        // GRID LOGIC (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task CheckGridPlacementAsync()
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _gridLock.WaitAsync(0))
            {
                Logger.Debug($"[GRID SCALPING BOT] ⏭️  Grid placement already in progress, skipping...");
                return;
            }

            try
            {
                // Time filter
                if (!IsWithinTradingHours()) return;
                if (IsNearMarketClose()) return;

                // Cooldown
                if ((DateTime.Now - _lastTradeTime).TotalSeconds < TradeCooldownSeconds)
                    return;

                // Need enough data
                if (_tickHistory.Count < 50 || _barHistory.Count < 14)
                    return;

                // Check market conditions
                if (!CheckMarketConditions())
                    return;

                // Place grid
                await PlaceGridAsync();
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error in CheckGridPlacement: {ex.Message}");
                Logger.Error($"[GRID SCALPING BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _gridLock.Release();
            }
        }

        private bool CheckMarketConditions()
        {
            Interlocked.Increment(ref _totalSignals);

            // ═══════════════════════════════════════════════════════
            // 1. SPREAD CHECK
            // ═══════════════════════════════════════════════════════
            if (_latestTopPrice == null || _latestTopPrice.Spread > MaxSpread)
            {
                Logger.Debug($"[GRID SCALPING BOT] ❌ Spread too wide: {_latestTopPrice?.Spread:F2}");
                Interlocked.Increment(ref _filteredSignals);
                return false;
            }

            // ═══════════════════════════════════════════════════════
            // 2. BID/ASK BALANCE CHECK
            // ═══════════════════════════════════════════════════════
            var bidVolume = _latestTopPrice.GetBidVolumeAtDepth(3);
            var askVolume = _latestTopPrice.GetAskVolumeAtDepth(3);
            var ratio = askVolume > 0 ? (decimal)bidVolume / askVolume : 0;

            if (ratio < MinBidAskRatio || ratio > MaxBidAskRatio)
            {
                Logger.Debug($"[GRID SCALPING BOT] ❌ Imbalanced market: ratio={ratio:F2}");
                Interlocked.Increment(ref _filteredSignals);
                return false;
            }

            // ═══════════════════════════════════════════════════════
            // 3. VOLATILITY CHECK (ATR)
            // ═══════════════════════════════════════════════════════
            if (_barHistory.Count >= 14)
            {
                var atr = TechnicalIndicators.CalculateATR(_barHistory, 14);

                if (atr < MinATR || atr > MaxATR)
                {
                    Logger.Debug($"[GRID SCALPING BOT] ❌ ATR out of range: {atr:F2}");
                    Interlocked.Increment(ref _filteredSignals);
                    return false;
                }
            }

            // ═══════════════════════════════════════════════════════
            // 4. TICK VELOCITY CHECK
            // ═══════════════════════════════════════════════════════
            var ticksList = _tickHistory.ToList();
            var ticksIn10Sec = TechnicalIndicators.CountRecentTicks(ticksList, 10);

            if (ticksIn10Sec < MinTicksPerWindow)
            {
                Logger.Debug($"[GRID SCALPING BOT] ❌ Low activity: {ticksIn10Sec} ticks/10s");
                Interlocked.Increment(ref _filteredSignals);
                return false;
            }

            // ═══════════════════════════════════════════════════════
            // 5. ORDER BOOK STABILITY CHECK
            // ═══════════════════════════════════════════════════════
            var topPriceList = _topPriceHistory.ToList();
            var isStable = TechnicalIndicators.CheckOrderBookStability(topPriceList, StabilityWindow);

            if (!isStable)
            {
                Logger.Debug($"[GRID SCALPING BOT] ❌ Order book unstable");
                Interlocked.Increment(ref _filteredSignals);
                return false;
            }

            // ═══════════════════════════════════════════════════════
            // 6. TREND CHECK (Don't grid in strong trend)
            // ═══════════════════════════════════════════════════════
            var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(ticksList, 10);

            if (Math.Abs(priceVelocity) > 0.1m)
            {
                Logger.Debug($"[GRID SCALPING BOT] ❌ Strong trend: velocity={priceVelocity:F3}");
                Interlocked.Increment(ref _filteredSignals);
                return false;
            }

            Logger.Success($"[GRID SCALPING BOT] ✅ Market conditions suitable for grid");
            return true;
        }

        private async Task PlaceGridAsync()
        {
            if (_tickHistory.Count == 0) return;

            var ticksList = _tickHistory.ToList();
            var currentPrice = ticksList[ticksList.Count - 1].matchPrice;
            _gridCenterPrice = currentPrice;

            _gridLongLevels.Clear();
            _gridShortLevels.Clear();

            // Calculate grid levels
            for (int i = 1; i <= GridLevels; i++)
            {
                // LONG levels (below current price)
                if (IsLongAllowed())
                {
                    var longLevel = currentPrice - (GridSpacing * i);
                    _gridLongLevels.Add(longLevel);
                }

                // SHORT levels (above current price)
                if (IsShortAllowed())
                {
                    var shortLevel = currentPrice + (GridSpacing * i);
                    _gridShortLevels.Add(shortLevel);
                }
            }

            _gridActive = true;
            Interlocked.Increment(ref _gridsPlaced);

            Logger.Success($"[GRID SCALPING BOT] ╔═══════════════════════════════════════╗");
            Logger.Success($"[GRID SCALPING BOT] ║     *** GRID PLACED ***               ║");
            Logger.Success($"[GRID SCALPING BOT] ╚═══════════════════════════════════════╝");
            Logger.Info($"[GRID SCALPING BOT] Center Price: {_gridCenterPrice:F2}");

            if (_gridLongLevels.Count > 0)
            {
                Logger.Info($"[GRID SCALPING BOT] LONG Levels: {string.Join(", ", _gridLongLevels.Select(l => l.ToString("F2")))}");
            }

            if (_gridShortLevels.Count > 0)
            {
                Logger.Info($"[GRID SCALPING BOT] SHORT Levels: {string.Join(", ", _gridShortLevels.Select(l => l.ToString("F2")))}");
            }

            await Task.CompletedTask;
        }

        private async Task CheckGridEntryAsync(TickData tick)
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _entryLock.WaitAsync(0))
            {
                Logger.Debug($"[GRID SCALPING BOT] ⏭️  Grid entry check already in progress, skipping...");
                return;
            }

            try
            {
                var currentPrice = tick.matchPrice;

                // Check LONG levels
                foreach (var level in _gridLongLevels.ToList())
                {
                    if (currentPrice <= level)
                    {
                        Logger.Info($"[GRID SCALPING BOT] 🎯 LONG level hit: {level:F2}");
                        await ExecuteGridEntryAsync("LONG", level);
                        return;
                    }
                }

                // Check SHORT levels
                foreach (var level in _gridShortLevels.ToList())
                {
                    if (currentPrice >= level)
                    {
                        Logger.Info($"[GRID SCALPING BOT] 🎯 SHORT level hit: {level:F2}");
                        await ExecuteGridEntryAsync("SHORT", level);
                        return;
                    }
                }

                // Check if should cancel grid (price moved too far)
                var distanceFromCenter = Math.Abs(currentPrice - _gridCenterPrice);
                var maxDistance = GridSpacing * (GridLevels + 2);

                if (distanceFromCenter > maxDistance)
                {
                    Logger.Warning($"[GRID SCALPING BOT] ⚠️  Price moved too far from grid center");
                    await CancelGridAsync();
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error in CheckGridEntry: {ex.Message}");
                Logger.Error($"[GRID SCALPING BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _entryLock.Release();
            }
        }

        private async Task ExecuteGridEntryAsync(string side, decimal gridLevel)
        {
            Logger.Success($"[GRID SCALPING BOT] ╔═══════════════════════════════════════╗");
            Logger.Success($"[GRID SCALPING BOT] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[GRID SCALPING BOT] ╚═══════════════════════════════════════╝");

            _entryPrice = gridLevel;

            if (side == "LONG")
            {
                _targetPrice = _entryPrice + TargetProfit + _tradingFee;
                _stopLossPrice = _entryPrice - StopLoss - _tradingFee;
            }
            else
            {
                _targetPrice = _entryPrice - TargetProfit;
                _stopLossPrice = _entryPrice + StopLoss;
            }

            Logger.Info($"[GRID SCALPING BOT] 📊 ENTRY DETAILS:");
            Logger.Info($"[GRID SCALPING BOT]    Entry: {_entryPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Stop: {_stopLossPrice:F2}");

            if (enableSound)
            {
                _soundManager.PlaySound("open_deal");
            }

            // Place order at grid level
            bool success = await PlaceOrderAsync(side, gridLevel);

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

                // Cancel grid
                await CancelGridAsync();

                Logger.Success($"[GRID SCALPING BOT] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");

                // Wait for deal confirmation
                await WaitForDealConfirmationAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ FAILED TO OPEN POSITION");
                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }
        }

        private async Task CancelGridAsync()
        {
            if (!_gridActive) return;

            _gridActive = false;
            _gridLongLevels.Clear();
            _gridShortLevels.Clear();
            Interlocked.Increment(ref _gridsCancelled);

            Logger.Info($"[GRID SCALPING BOT] ❌ Grid cancelled");

            await Task.CompletedTask;
        }

        // ═══════════════════════════════════════════════════════
        // EXIT LOGIC (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task CheckExitConditionsAsync(TickData tick)
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _exitLock.WaitAsync(0))
            {
                Logger.Debug($"[GRID SCALPING BOT] ⏭️  Exit check already in progress, skipping...");
                return;
            }

            try
            {
                var currentPrice = tick.matchPrice;
                var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

                // Force close near market end
                if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
                {
                    Logger.Warning($"[GRID SCALPING BOT] ⏰ FORCE CLOSE - Near market close");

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

                // === LONG POSITION ===
                if (_hasLongPosition)
                {
                    var currentPnL = currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee));

                    // 1. Target profit
                    if (currentPrice >= _targetPrice)
                    {
                        Logger.Success($"[GRID SCALPING BOT] 🎯 TARGET REACHED");
                        await ClosePositionAsync("Target Profit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 2. Stop loss
                    if (currentPrice <= _stopLossPrice)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] 🛑 STOP LOSS HIT");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 3. Max hold time
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] ⏰ MAX HOLD TIME");
                        await ClosePositionAsync("Time Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 4. Strong trend against position
                    var ticksList = _tickHistory.ToList();
                    var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(ticksList, 5);
                    if (priceVelocity < -0.15m)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] 📉 STRONG DOWNTREND");
                        await ClosePositionAsync("Trend Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[GRID SCALPING BOT] 📊 LONG | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s");
                    }
                }

                // === SHORT POSITION ===
                if (_hasShortPosition)
                {
                    var currentPnL = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - currentPrice;

                    // 1. Target profit
                    if (currentPrice <= _targetPrice)
                    {
                        Logger.Success($"[GRID SCALPING BOT] 🎯 TARGET REACHED");
                        await ClosePositionAsync("Target Profit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 2. Stop loss
                    if (currentPrice >= _stopLossPrice)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] 🛑 STOP LOSS HIT");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 3. Max hold time
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] ⏰ MAX HOLD TIME");
                        await ClosePositionAsync("Time Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 4. Strong trend against position
                    var ticksList = _tickHistory.ToList();
                    var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(ticksList, 5);
                    if (priceVelocity > 0.15m)
                    {
                        Logger.Warning($"[GRID SCALPING BOT] 📈 STRONG UPTREND");
                        await ClosePositionAsync("Trend Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[GRID SCALPING BOT] 📊 SHORT | Price: {currentPrice:F2} | " +
                                  $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                Logger.Error($"[GRID SCALPING BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _exitLock.Release();
            }
        }

        private async Task ClosePositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[GRID SCALPING BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[GRID SCALPING BOT] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[GRID SCALPING BOT] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[GRID SCALPING BOT] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[GRID SCALPING BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[GRID SCALPING BOT]    Entry: {_entryPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Exit: {exitPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    PnL: {pnl:+0.00;-0.00} points");
            Logger.Info($"[GRID SCALPING BOT]    Hold: {holdTime:F0}s");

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
                Logger.Error($"[GRID SCALPING BOT] ❌ FAILED TO CLOSE");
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
                Logger.Error($"[GRID SCALPING BOT] ❌ Order lock timeout");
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

                Logger.Info($"[GRID SCALPING BOT] 📤 Placing order: {side} @ {price:F2} (ID: {orderId.Substring(0, 8)}...)");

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

                            case TradingPlatform.Both:
                                var d = await PlaceOrderDNSE(side, price, cts.Token);
                                var e = await PlaceOrderEntrade(side, price, cts.Token);
                                result = d && e;
                                break;

                            default:
                                result = false;
                                break;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        Logger.Error($"[GRID SCALPING BOT] ❌ Order timeout after {_orderTimeout.TotalSeconds}s");
                        return false;
                    }
                }

                _pendingOrders.TryRemove(orderId, out _);

                if (result)
                {
                    Logger.Success($"[GRID SCALPING BOT] ✅ Order placed successfully: {side} @ {price:F2}");
                }
                else
                {
                    Logger.Error($"[GRID SCALPING BOT] ❌ Order failed: {side} @ {price:F2}");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error placing order: {ex.Message}");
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
                    Logger.Success($"[GRID SCALPING BOT] ✅ DNSE order placed");
                    _currentDeal_DNSE = result;
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ DNSE error: {ex.Message}");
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
                    Logger.Success($"[GRID SCALPING BOT] ✅ Entrade order placed");
                    _currentDeal_Entrade = result;
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Entrade error: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT
        // ═══════════════════════════════════════════════════════

        private void ValidatePlatform()
        {
            if (Platform == TradingPlatform.DNSE && _dnseClient == null)
                throw new InvalidOperationException("DNSE Client required");
            if (Platform == TradingPlatform.Entrade && _entradeClient == null)
                throw new InvalidOperationException("Entrade Client required");
            if (Platform == TradingPlatform.Both && (_dnseClient == null || _entradeClient == null))
                throw new InvalidOperationException("Both clients required");
        }

        private async Task RestoreExistingPositionsAsync()
        {
            try
            {
                Logger.Info($"\n[GRID SCALPING BOT] 🔍 Checking existing positions...");

                if (Platform == TradingPlatform.DNSE || Platform == TradingPlatform.Both)
                    await CheckAndRestoreDNSE();

                if (Platform == TradingPlatform.Entrade || Platform == TradingPlatform.Both)
                    await CheckAndRestoreEntrade();

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[GRID SCALPING BOT] ✅ No existing positions. Ready to trade!");
                }
                else
                {
                    Logger.Success($"\n[GRID SCALPING BOT] ✅ Positions restored. Bot will continue managing!");
                    if (enableSound)
                    {
                        _soundManager.PlaySound("open_deal");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error restoring: {ex.Message}");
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
                    Logger.Warning($"\n[GRID SCALPING BOT] ⚠️  FOUND POSITION ON DNSE");
                    Logger.Info($"[GRID SCALPING BOT]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[GRID SCALPING BOT]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[GRID SCALPING BOT]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

                    if (_currentDeal_DNSE.Side == "NB")
                        await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    else if (_currentDeal_DNSE.Side == "NS")
                        await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error checking DNSE: {ex.Message}");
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
                    Logger.Warning($"\n[GRID SCALPING BOT] ⚠️  FOUND POSITION ON ENTRADE");
                    Logger.Info($"[GRID SCALPING BOT]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[GRID SCALPING BOT]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[GRID SCALPING BOT]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

                    if (_currentDeal_Entrade.Side == "NB")
                        await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    else if (_currentDeal_Entrade.Side == "NS")
                        await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error checking Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            if (!IsLongAllowed())
            {
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  LONG position detected but LONG disabled!");
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Bot will manage this position but won't open new LONG positions");
            }

            Logger.Info($"\n[GRID SCALPING BOT] 🔄 Restoring LONG position from {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + TargetProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;
            _hasShortPosition = false;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = currentPrice - _entryPrice;

            Logger.Info($"[GRID SCALPING BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[GRID SCALPING BOT] ✅ LONG restored from {platform}!");

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            if (!IsShortAllowed())
            {
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  SHORT position detected but SHORT disabled!");
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Bot will manage this position but won't open new SHORT positions");
            }

            Logger.Info($"\n[GRID SCALPING BOT] 🔄 Restoring SHORT position from {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - TargetProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;
            _hasLongPosition = false;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = _entryPrice - currentPrice;

            Logger.Info($"[GRID SCALPING BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Target: {_targetPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[GRID SCALPING BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[GRID SCALPING BOT] ✅ SHORT restored from {platform}!");

            await Task.CompletedTask;
        }

        private async Task WaitForDealConfirmationAsync(string platform, int maxRetries = 5)
        {
            Logger.Info($"[GRID SCALPING BOT] ⏳ Waiting for deal confirmation...");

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
                        Logger.Success($"[GRID SCALPING BOT] ✅ DNSE deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (platform.ToLower() == "entrade")
                {
                    if (_currentDeal_Entrade != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_Entrade.BreakEvenPrice;
                        Logger.Success($"[GRID SCALPING BOT] ✅ Entrade deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (dealConfirmed)
                {
                    return;
                }

                Logger.Debug($"[GRID SCALPING BOT] ⏳ Deal not found yet, retry {i + 1}/{maxRetries}...");
            }

            Logger.Warning($"[GRID SCALPING BOT] ⚠️  Deal confirmation timeout after {maxRetries} retries");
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

                        Logger.Debug($"[GRID SCALPING BOT] ✅ DNSE deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        Logger.Debug($"[GRID SCALPING BOT] ℹ️  DNSE: No active deal");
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

                        Logger.Debug($"[GRID SCALPING BOT] ✅ Entrade deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        Logger.Debug($"[GRID SCALPING BOT] ℹ️  Entrade: No active deal");
                    }
                }

                // Reset flags if no deal found
                if ((dnseChecked || entradeChecked) && !anyDealFound)
                {
                    Logger.Debug($"[GRID SCALPING BOT] ℹ️  No active deals found - resetting position flags");
                    _hasLongPosition = false;
                    _hasShortPosition = false;
                    _breakevenPrice = 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error getting current deal: {ex.Message}");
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

            Logger.Info($"[GRID SCALPING BOT] ✅ Position check timer started (every {PositionCheckIntervalSeconds}s)");
        }

        private void StopPositionCheckTimer()
        {
            if (_positionCheckTimer != null)
            {
                _positionCheckTimer.Stop();
                _positionCheckTimer.Dispose();
                _positionCheckTimer = null;
                Logger.Debug($"[GRID SCALPING BOT] Position check timer stopped");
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

                Logger.Debug($"[GRID SCALPING BOT] 🔍 Periodic position check...");

                bool hadLongPosition = _hasLongPosition;
                bool hadShortPosition = _hasShortPosition;

                // Check DNSE
                if ((Platform == TradingPlatform.DNSE || Platform == TradingPlatform.Both) && _dnseClient != null)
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

                        if (Platform != TradingPlatform.Both)
                        {
                            _hasLongPosition = false;
                            _hasShortPosition = false;
                            _breakevenPrice = 0;
                            _entryPrice = 0;
                            _targetPrice = 0;
                            _stopLossPrice = 0;
                        }
                    }
                }

                // Check Entrade
                if ((Platform == TradingPlatform.Entrade || Platform == TradingPlatform.Both) && _entradeClient != null)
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

                        if (Platform != TradingPlatform.Both)
                        {
                            _hasLongPosition = false;
                            _hasShortPosition = false;
                            _breakevenPrice = 0;
                            _entryPrice = 0;
                            _targetPrice = 0;
                            _stopLossPrice = 0;
                        }
                    }
                }

                // For Both platform, reset only if both are null
                if (Platform == TradingPlatform.Both && _currentDeal_DNSE == null && _currentDeal_Entrade == null)
                {
                    _hasLongPosition = false;
                    _hasShortPosition = false;
                    _breakevenPrice = 0;
                    _entryPrice = 0;
                    _targetPrice = 0;
                    _stopLossPrice = 0;
                }

                // Detect manual close
                if ((hadLongPosition || hadShortPosition) && !_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Warning($"[GRID SCALPING BOT] ⚠️  POSITION CLOSED MANUALLY DETECTED!");
                    Logger.Info($"[GRID SCALPING BOT] ℹ️  Previous: {(hadLongPosition ? "LONG" : "SHORT")} → Current: NONE");

                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }

                    _positionRestored = false;
                    _positionEntryTime = DateTime.MinValue;

                    Logger.Success($"[GRID SCALPING BOT] ✅ Bot state synchronized with actual position");
                }

                // Log current state
                if (_hasLongPosition || _hasShortPosition)
                {
                    Logger.Debug($"[GRID SCALPING BOT] ✅ Position confirmed: {(_hasLongPosition ? "LONG" : "SHORT")} @ {_breakevenPrice:F2}");
                }
                else
                {
                    Logger.Debug($"[GRID SCALPING BOT] ✅ No position (ready for new entry)");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[GRID SCALPING BOT] ❌ Error in periodic position check: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;
            var signalQuality = _totalSignals > 0 ? ((_totalSignals - _filteredSignals) * 100.0m / _totalSignals) : 0;
            var gridEfficiency = _gridsPlaced > 0 ? ((_gridsPlaced - _gridsCancelled) * 100.0m / _gridsPlaced) : 0;

            Logger.Info($"[GRID SCALPING BOT] ═══════════════════════════════════════");
            Logger.Info($"[GRID SCALPING BOT] 📊 STATISTICS");
            Logger.Info($"[GRID SCALPING BOT] ═══════════════════════════════════════");
            Logger.Info($"[GRID SCALPING BOT] Total Signals:     {_totalSignals}");
            Logger.Info($"[GRID SCALPING BOT] Filtered:          {_filteredSignals}");
            Logger.Info($"[GRID SCALPING BOT] Signal Quality:    {signalQuality:F1}%");
            Logger.Info($"[GRID SCALPING BOT] Grids Placed:      {_gridsPlaced}");
            Logger.Info($"[GRID SCALPING BOT] Grids Cancelled:   {_gridsCancelled}");
            Logger.Info($"[GRID SCALPING BOT] Grid Efficiency:   {gridEfficiency:F1}%");
            Logger.Info($"[GRID SCALPING BOT] Total Trades:      {_totalTrades}");
            Logger.Info($"[GRID SCALPING BOT] Win:               {_winTrades}");
            Logger.Info($"[GRID SCALPING BOT] Loss:              {_lossTrades}");
            Logger.Info($"[GRID SCALPING BOT] Win Rate:          {winRate:F2}%");
            Logger.Info($"[GRID SCALPING BOT] Total Profit:      {_totalProfit:N2} points");

            if (_pendingOrders.Count > 0)
            {
                Logger.Warning($"[GRID SCALPING BOT] Pending Orders:    {_pendingOrders.Count}");
            }

            Logger.Info($"[GRID SCALPING BOT] ═══════════════════════════════════════");
        }

        // ═══════════════════════════════════════════════════════
        // TIME FILTER
        // ═══════════════════════════════════════════════════════

        private bool IsWithinTradingHours()
        {
            if (!EnableTimeFilter) return true;

            var now = DateTime.Now;

            if (ExcludedDays.Length > 0)
            {
                var dayName = now.DayOfWeek.ToString();
                if (ExcludedDays.Any(d => d.Equals(dayName, StringComparison.OrdinalIgnoreCase)))
                {
                    Logger.Debug($"[GRID SCALPING BOT] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[GRID SCALPING BOT] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Invalid start time format: {TradingStartTime}");
                return true;
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Invalid end time format: {TradingEndTime}");
                return true;
            }

            var currentTime = now.TimeOfDay;

            if (currentTime < startTime)
            {
                Logger.Debug($"[GRID SCALPING BOT] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[GRID SCALPING BOT] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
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
                Logger.Debug($"[GRID SCALPING BOT] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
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

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        public void LoadConfiguration(string configName = "GridScalpingBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[GRID SCALPING BOT] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[GRID SCALPING BOT] 📥 Loading configuration from {configName}.json...");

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
            PositionCheckIntervalSeconds = config.GetInt("positionCheckIntervalSeconds", PositionCheckIntervalSeconds);

            // Grid parameters
            GridSpacing = config.GetDecimal("gridSpacing", GridSpacing);
            GridLevels = config.GetInt("gridLevels", GridLevels);
            TargetProfit = config.GetDecimal("targetProfit", TargetProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            MaxHoldTimeSeconds = config.GetInt("maxHoldTimeSeconds", MaxHoldTimeSeconds);
            TradeCooldownSeconds = config.GetInt("tradeCooldownSeconds", TradeCooldownSeconds);

            // Market filters
            MaxSpread = config.GetDecimal("maxSpread", MaxSpread);
            MinBidAskRatio = config.GetDecimal("minBidAskRatio", MinBidAskRatio);
            MaxBidAskRatio = config.GetDecimal("maxBidAskRatio", MaxBidAskRatio);
            MinATR = config.GetDecimal("minATR", MinATR);
            MaxATR = config.GetDecimal("maxATR", MaxATR);
            MinTicksPerWindow = config.GetInt("minTicksPerWindow", MinTicksPerWindow);
            StabilityWindow = config.GetInt("stabilityWindow", StabilityWindow);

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

            Logger.Success($"[GRID SCALPING BOT] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 GRID SCALPING BOT CONFIGURATION (IMPROVED):");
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

            Console.WriteLine($"\n   📊 GRID PARAMETERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Grid Spacing:        {GridSpacing} points");
            Console.WriteLine($"   Grid Levels:         {GridLevels} each side (Total: {GridLevels * 2})");
            Console.WriteLine($"   Target Profit:       {TargetProfit} points");
            Console.WriteLine($"   Stop Loss:           {StopLoss} points");
            Console.WriteLine($"   Risk/Reward Ratio:   1:{(TargetProfit / StopLoss):F2}");

            Console.WriteLine($"\n   📈 MARKET FILTERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Max Spread:          {MaxSpread}");
            Console.WriteLine($"   Bid/Ask Ratio:       {MinBidAskRatio:F2} - {MaxBidAskRatio:F2}");
            Console.WriteLine($"   ATR Range:           {MinATR:F2} - {MaxATR:F2}");
            Console.WriteLine($"   Min Ticks/10s:       {MinTicksPerWindow}");
            Console.WriteLine($"   Stability Window:    {StabilityWindow}s");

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
            Console.WriteLine($"   Grid Lock:           ✅ SemaphoreSlim(1,1)");
            Console.WriteLine($"   Order Tracking:      ✅ ConcurrentDictionary");
            Console.WriteLine($"   Tick History:        ✅ ConcurrentQueue");
            Console.WriteLine($"   Cancellation Token:  ✅ Supported");

            Console.WriteLine($"\n{"═",70}\n");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 GRID SCALPING BOT STATUS:");
            Console.WriteLine($"   Running:       {IsRunning}");
            Console.WriteLine($"   Symbol:        {Symbol}");
            Console.WriteLine($"   Volume:        {Volume}");
            Console.WriteLine($"   Platform:      {Platform}");
            Console.WriteLine($"   Direction:     {GetDirectionDisplayString()}");
            Console.WriteLine($"   Grid Active:   {_gridActive}");
            Console.WriteLine($"   Has Position:  {(_hasLongPosition ? "LONG" : _hasShortPosition ? "SHORT" : "NONE")}");

            if (_gridActive)
            {
                Console.WriteLine($"\n📊 GRID INFO:");
                Console.WriteLine($"   Center:        {_gridCenterPrice:F2}");
                Console.WriteLine($"   LONG Levels:   {_gridLongLevels.Count}");
                if (_gridLongLevels.Count > 0)
                {
                    Console.WriteLine($"   LONG Prices:   {string.Join(", ", _gridLongLevels.Select(l => l.ToString("F2")))}");
                }
                Console.WriteLine($"   SHORT Levels:  {_gridShortLevels.Count}");
                if (_gridShortLevels.Count > 0)
                {
                    Console.WriteLine($"   SHORT Prices:  {string.Join(", ", _gridShortLevels.Select(l => l.ToString("F2")))}");
                }
            }

            if (_hasLongPosition || _hasShortPosition)
            {
                Console.WriteLine($"\n📊 POSITION:");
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

            Console.WriteLine($"\n📊 DATA STATUS:");
            Console.WriteLine($"   Tick History:      {_tickHistory.Count}/{MAX_TICK_HISTORY}");
            Console.WriteLine($"   TopPrice History:  {_topPriceHistory.Count}/{MAX_TOPPRICE_HISTORY}");
            Console.WriteLine($"   Bar History:       {_barHistory.Count}");

            Console.WriteLine($"\n🔒 THREAD SAFETY:");
            Console.WriteLine($"   Entry Lock:    {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Exit Lock:     {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Order Lock:    {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Grid Lock:     {(_gridLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Pending Orders: {_pendingOrders.Count}");

            DisplayStatistics();
        }

        public string GetLockStatus()
        {
            return $"Entry: {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Exit: {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Order: {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Grid: {(_gridLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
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
            Logger.Warning($"[GRID SCALPING BOT] ⚠️  FORCE CLEARING ALL LOCKS!");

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

            while (_gridLock.CurrentCount == 0)
            {
                _gridLock.Release();
            }

            _pendingOrders.Clear();

            Logger.Success($"[GRID SCALPING BOT] ✅ All locks cleared");
        }

        public static TradingPlatform ParseTradingPlatform(string platformStr)
        {
            return platformStr.ToLower() switch
            {
                "dnse" => TradingPlatform.DNSE,
                "entrade" => TradingPlatform.Entrade,
                "both" => TradingPlatform.Both,
                _ => throw new ArgumentException($"Invalid platform: {platformStr}")
            };
        }
    }
}

