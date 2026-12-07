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
    /// Mean Reversion Scalping Bot (IMPROVED VERSION)
    /// 
    /// CHIẾN THUẬT:
    /// 1. Phát hiện giá quá xa trung bình (VWAP, Bollinger Bands)
    /// 2. Entry khi overbought/oversold
    /// 3. Exit khi giá quay về trung bình
    /// 4. Target: 0.5-1.0 point (net)
    /// 5. Max hold: 60 seconds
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
    /// - Price > VWAP + 2*StdDev → SHORT
    /// - Price < VWAP - 2*StdDev → LONG
    /// - RSI > 75 → SHORT
    /// - RSI < 25 → LONG
    /// - Imbalance exhaustion
    /// 
    /// EXIT CONDITIONS:
    /// - Price returns to VWAP (target profit)
    /// - Stop loss hit (0.5 point)
    /// - Max hold time (60 seconds)
    /// - Trend confirmation (don't fight strong trend)
    /// </summary>
    public class MeanReversionBot : TradingBot
    {
        public string botName = "MeanReversionBot";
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

        // Strategy Parameters
        public decimal TargetProfit { get; set; } = 1.0m;
        public decimal StopLoss { get; set; } = 1.0m;
        public int VWAPPeriod { get; set; } = 60;
        public int BBPeriod { get; set; } = 20;
        public decimal BBMultiplier { get; set; } = 2.0m;
        public int RSIPeriod { get; set; } = 10;
        public decimal RSIOverbought { get; set; } = 75m;
        public decimal RSIOversold { get; set; } = 25m;
        public decimal MaxDistancePercent { get; set; } = 0.15m;
        public decimal ImbalanceExhaustionThreshold { get; set; } = 0.5m;
        public int MaxHoldTimeSeconds { get; set; } = 60;
        public int TradeCooldownSeconds { get; set; } = 5;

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

        private decimal _entryPrice = 0;
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _breakevenPrice = 0;

        private volatile bool _hasLongPosition = false;
        private volatile bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;
        private bool _positionRestored = false;

        // Tick history for indicators (thread-safe)
        private readonly ConcurrentQueue<TickData> _tickHistory = new();
        private const int MAX_TICK_HISTORY = 200;

        // Imbalance history (thread-safe)
        private readonly ConcurrentQueue<decimal> _imbalanceHistory = new();
        private const int MAX_IMBALANCE_HISTORY = 100;

        // TopPrice history (thread-safe)
        private readonly ConcurrentQueue<TopPriceData> _topPriceHistory = new();
        private const int MAX_TOPPRICE_HISTORY = 50;

        // Statistics
        private int _totalSignals = 0;
        private int _filteredSignals = 0;
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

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

        public MeanReversionBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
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

            Logger.Success($"[MEAN REVERSION BOT] ═══════════════════════════════════════");
            Logger.Success($"[MEAN REVERSION BOT] Mean Reversion Bot - IMPROVED VERSION");
            Logger.Success($"[MEAN REVERSION BOT] ═══════════════════════════════════════");
            Logger.Info($"[MEAN REVERSION BOT] Platform: {Platform}");
            Logger.Info($"[MEAN REVERSION BOT] Symbol: {Symbol}");
            Logger.Info($"[MEAN REVERSION BOT] Volume: {Volume} HĐ");
            Logger.Info($"[MEAN REVERSION BOT] Max Open: {MaxOpenPositions} HĐ");
            Logger.Info($"[MEAN REVERSION BOT] Direction: {GetDirectionDisplayString()}");
            Logger.Success($"[MEAN REVERSION BOT] ═══════════════════════════════════════");
            Logger.Info($"[MEAN REVERSION BOT] Target Profit: {TargetProfit} points");
            Logger.Info($"[MEAN REVERSION BOT] Stop Loss: {StopLoss} points");
            Logger.Info($"[MEAN REVERSION BOT] VWAP Period: {VWAPPeriod} ticks");
            Logger.Info($"[MEAN REVERSION BOT] BB Period: {BBPeriod} ticks");
            Logger.Info($"[MEAN REVERSION BOT] BB Multiplier: {BBMultiplier}");
            Logger.Info($"[MEAN REVERSION BOT] RSI Period: {RSIPeriod} ticks");
            Logger.Info($"[MEAN REVERSION BOT] RSI Levels: {RSIOversold}/{RSIOverbought}");
            Logger.Info($"[MEAN REVERSION BOT] Max Hold: {MaxHoldTimeSeconds}s");
            Logger.Info($"[MEAN REVERSION BOT] Trade Cooldown: {TradeCooldownSeconds}s");

            if (EnableTimeFilter)
            {
                Logger.Info($"[MEAN REVERSION BOT] Time Filter: {TradingStartTime} - {TradingEndTime}");

                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                    }
                    else
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] ⏰ Outside trading hours");
                    }
                }
                else
                {
                    Logger.Success($"[MEAN REVERSION BOT] ✅ Within trading hours");
                }
            }

            Logger.Success($"[MEAN REVERSION BOT] ═══════════════════════════════════════\n");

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

            Logger.Warning($"[MEAN REVERSION BOT] ⏹️  Bot stopped");
            DisplayStatistics();

            // Cleanup
            _entryLock.Dispose();
            _exitLock.Dispose();
            _orderLock.Dispose();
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
                            Logger.Error($"[MEAN REVERSION BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                        }
                    }, _cancellationTokenSource.Token);
                }
            }
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            if (!IsRunning || topPrice == null) return;

            _latestTopPrice = topPrice;

            // Update histories (thread-safe)
            _imbalanceHistory.Enqueue(topPrice.OrderBookImbalance);
            while (_imbalanceHistory.Count > MAX_IMBALANCE_HISTORY)
            {
                _imbalanceHistory.TryDequeue(out _);
            }

            _topPriceHistory.Enqueue(topPrice);
            while (_topPriceHistory.Count > MAX_TOPPRICE_HISTORY)
            {
                _topPriceHistory.TryDequeue(out _);
            }

            // Check entry if no position
            if (!_hasLongPosition && !_hasShortPosition)
            {
                // ✅ Fire-and-forget with proper error handling
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await CheckEntryConditionsAsync();
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"[MEAN REVERSION BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                    }
                }, _cancellationTokenSource.Token);
            }
        }

        protected override void OnStockInfo(StockInfoData stockInfo)
        {
            if (!IsRunning || stockInfo == null) return;
            _latestStockInfo = stockInfo;
        }

        // ═══════════════════════════════════════════════════════
        // ENTRY LOGIC (THREAD-SAFE)
        // ═══════════════════════════════════════════════════════

        private async Task CheckEntryConditionsAsync()
        {
            // ✅ NON-BLOCKING LOCK CHECK
            if (!await _entryLock.WaitAsync(0))
            {
                Logger.Debug($"[MEAN REVERSION BOT] ⏭️  Entry check already in progress, skipping...");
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
                if (_tickHistory.Count < Math.Max(VWAPPeriod, BBPeriod))
                    return;

                // Analyze
                var signal = AnalyzeMarket();

                if (signal != null)
                {
                    Interlocked.Increment(ref _totalSignals);

                    if (await ValidateSignalAsync(signal))
                    {
                        await ExecuteEntryAsync(signal);
                    }
                    else
                    {
                        Interlocked.Increment(ref _filteredSignals);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error in CheckEntryConditions: {ex.Message}");
                Logger.Error($"[MEAN REVERSION BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _entryLock.Release();
            }
        }

        private string? AnalyzeMarket()
        {
            var ticksList = _tickHistory.ToList();
            if (ticksList.Count == 0) return null;

            var currentPrice = ticksList[ticksList.Count - 1].matchPrice;
            var buyScore = 0;
            var sellScore = 0;

            // ═══════════════════════════════════════════════════════
            // 1. VWAP DEVIATION (Weight: 30%)
            // ═══════════════════════════════════════════════════════
            var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);
            var stdDev = TechnicalIndicators.CalculateStdDev(ticksList, VWAPPeriod);

            if (vwap > 0 && stdDev > 0)
            {
                var deviation = currentPrice - vwap;
                var deviationInStdDev = deviation / stdDev;

                if (deviationInStdDev > 2.0m)
                {
                    sellScore += 30;
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Price above VWAP+2SD: {currentPrice:F2} > {vwap + 2 * stdDev:F2}");
                }
                else if (deviationInStdDev < -2.0m)
                {
                    buyScore += 30;
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Price below VWAP-2SD: {currentPrice:F2} < {vwap - 2 * stdDev:F2}");
                }
            }

            // ═══════════════════════════════════════════════════════
            // 2. BOLLINGER BANDS (Weight: 25%)
            // ═══════════════════════════════════════════════════════
            var bb = TechnicalIndicators.CalculateBollingerBands(ticksList, BBPeriod, BBMultiplier);

            if (bb.upper > 0 && bb.lower > 0)
            {
                if (currentPrice >= bb.upper)
                {
                    sellScore += 25;
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Touch upper BB: {currentPrice:F2} >= {bb.upper:F2}");
                }
                else if (currentPrice <= bb.lower)
                {
                    buyScore += 25;
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Touch lower BB: {currentPrice:F2} <= {bb.lower:F2}");
                }
            }

            // ═══════════════════════════════════════════════════════
            // 3. RSI (Weight: 25%)
            // ═══════════════════════════════════════════════════════
            var rsi = TechnicalIndicators.CalculateRSI(ticksList, RSIPeriod);

            if (rsi > RSIOverbought)
            {
                sellScore += 25;
                Logger.Debug($"[MEAN REVERSION BOT] ✅ RSI overbought: {rsi:F1} > {RSIOverbought}");
            }
            else if (rsi < RSIOversold)
            {
                buyScore += 25;
                Logger.Debug($"[MEAN REVERSION BOT] ✅ RSI oversold: {rsi:F1} < {RSIOversold}");
            }

            // ═══════════════════════════════════════════════════════
            // 4. IMBALANCE EXHAUSTION (Weight: 20%)
            // ═══════════════════════════════════════════════════════
            var imbalanceList = _imbalanceHistory.ToList();
            if (imbalanceList.Count >= 5)
            {
                var currentImbalance = imbalanceList[imbalanceList.Count - 1];
                var previousImbalance = TechnicalIndicators.GetPreviousImbalance(imbalanceList, 5);

                if (currentImbalance > ImbalanceExhaustionThreshold && currentImbalance < previousImbalance)
                {
                    sellScore += 20;
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Buy pressure exhausted: {currentImbalance:F4} < {previousImbalance:F4}");
                }
                else if (currentImbalance < -ImbalanceExhaustionThreshold && currentImbalance > previousImbalance)
                {
                    buyScore += 20;
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Sell pressure exhausted: {currentImbalance:F4} > {previousImbalance:F4}");
                }
            }

            // ═══════════════════════════════════════════════════════
            // DECISION (Need >= 60/100)
            // ═══════════════════════════════════════════════════════
            var minScore = 60;

            if (buyScore >= minScore && buyScore > sellScore)
            {
                if (!IsLongAllowed())
                {
                    Logger.Debug($"[MEAN REVERSION BOT] ❌ LONG ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[MEAN REVERSION BOT] 🟢 BUY SIGNAL: Score={buyScore}/100");
                return "LONG";
            }
            else if (sellScore >= minScore && sellScore > buyScore)
            {
                if (!IsShortAllowed())
                {
                    Logger.Debug($"[MEAN REVERSION BOT] ❌ SHORT ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[MEAN REVERSION BOT] 🔴 SELL SIGNAL: Score={sellScore}/100");
                return "SHORT";
            }

            return null;
        }

        private async Task<bool> ValidateSignalAsync(string direction)
        {
            var ticksList = _tickHistory.ToList();
            if (ticksList.Count == 0) return false;

            var currentPrice = ticksList[ticksList.Count - 1].matchPrice;

            // 1. Check buying power
            try
            {
                BuyingPower? buyingPower = null;

                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {
                    buyingPower = await _dnseClient.GetBuyingPowerAsync(Symbol, currentPrice);
                }
                else if (Platform == TradingPlatform.Entrade && _entradeClient != null)
                {
                    buyingPower = await _entradeClient.GetBuyingPowerAsync(
                        Symbol, currentPrice, direction == "LONG" ? "NB" : "NS", null, is_demo);
                }

                if (buyingPower != null)
                {
                    if (direction == "LONG" && buyingPower.QmaxLong < Volume)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] ❌ Not enough buying power for LONG");
                        return false;
                    }
                    else if (direction == "SHORT" && buyingPower.QmaxShort < Volume)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] ❌ Not enough buying power for SHORT");
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error checking buying power: {ex.Message}");
            }

            // 2. Check position limits
            try
            {
                await GetCurrentDealAsync(_platformStr);

                int currentOpenQty = 0;

                if (_platformStr.ToLower() == "dnse" && _currentDeal_DNSE != null)
                {
                    currentOpenQty = Math.Max(currentOpenQty, _currentDeal_DNSE.OpenQuantity);
                }

                if ((_platformStr.ToLower() == "entrade" ) && _currentDeal_Entrade != null)
                {
                    currentOpenQty = Math.Max(currentOpenQty, _currentDeal_Entrade.OpenQuantity);
                }

                if (currentOpenQty + Volume > MaxOpenPositions)
                {
                    Logger.Warning($"[MEAN REVERSION BOT] ❌ Would exceed max positions: {currentOpenQty} + {Volume} > {MaxOpenPositions}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error checking position limits: {ex.Message}");
            }

            // 3. Check not in strong trend
            var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);
            var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(ticksList, 5);

            if (Math.Abs(priceVelocity) > 0.2m)
            {
                Logger.Info($"[MEAN REVERSION BOT] ❌ Strong trend detected: velocity={priceVelocity:F3}");
                return false;
            }

            Logger.Success($"[MEAN REVERSION BOT] ✅ Signal validated for {direction}");
            return true;
        }

        private async Task ExecuteEntryAsync(string side)
        {
            Logger.Success($"[MEAN REVERSION BOT] ╔═══════════════════════════════════════╗");
            Logger.Success($"[MEAN REVERSION BOT] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[MEAN REVERSION BOT] ╚═══════════════════════════════════════╝");

            var ticksList = _tickHistory.ToList();
            if (ticksList.Count == 0) return;

            var currentPrice = ticksList[ticksList.Count - 1].matchPrice;
            var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);

            if (side == "LONG")
            {
                _entryPrice = _latestTopPrice?.BestAskPrice ?? currentPrice;
                _targetPrice = vwap; // Target is VWAP
                _stopLossPrice = _entryPrice - StopLoss - _tradingFee;
            }
            else
            {
                _entryPrice = _latestTopPrice?.BestBidPrice ?? currentPrice;
                _targetPrice = vwap; // Target is VWAP
                _stopLossPrice = _entryPrice + StopLoss + _tradingFee;
            }

            Logger.Info($"[MEAN REVERSION BOT] 📊 ENTRY DETAILS:");
            Logger.Info($"[MEAN REVERSION BOT]    Entry: {_entryPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Target (VWAP): {_targetPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Expected: {Math.Abs(_targetPrice - _entryPrice):F2} points");

            if (enableSound)
            {
                _soundManager.PlaySound("open_deal");
            }

            decimal orderPrice = _entryPrice;
            bool success = await PlaceOrderAsync(side, orderPrice);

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

                Logger.Success($"[MEAN REVERSION BOT] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");

                // Wait for deal confirmation
                await WaitForDealConfirmationAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ FAILED TO OPEN POSITION");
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
                Logger.Debug($"[MEAN REVERSION BOT] ⏭️  Exit check already in progress, skipping...");
                return;
            }

            try
            {
                var currentPrice = tick.matchPrice;
                var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

                var ticksList = _tickHistory.ToList();
                var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);

                // Force close near market end
                if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
                {
                    Logger.Warning($"[MEAN REVERSION BOT] ⏰ FORCE CLOSE - Near market close");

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

                    // 1. Target reached (price returns to VWAP)
                    if (currentPrice >= vwap && currentPnL >= TargetProfit * 0.5m)
                    {
                        Logger.Success($"[MEAN REVERSION BOT] 🎯 TARGET REACHED: Price returned to VWAP");
                        await ClosePositionAsync("Target Profit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 2. Stop loss
                    if (currentPrice <= _stopLossPrice)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] 🛑 STOP LOSS HIT");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 3. Max hold time
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] ⏰ MAX HOLD TIME");
                        await ClosePositionAsync("Time Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // 4. Trend confirmation (price continues down)
                    var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(ticksList, 5);
                    if (priceVelocity < -0.15m)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] 📉 STRONG DOWNTREND");
                        await ClosePositionAsync("Trend Exit", currentPrice, currentPnL, "LONG");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[MEAN REVERSION BOT] 📊 LONG | Price: {currentPrice:F2} | " +
                                  $"VWAP: {vwap:F2} | PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s");
                    }
                }

                // === SHORT POSITION ===
                if (_hasShortPosition)
                {
                    var currentPnL = (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - currentPrice;

                    // 1. Target reached
                    if (currentPrice <= vwap && currentPnL >= TargetProfit * 0.5m)
                    {
                        Logger.Success($"[MEAN REVERSION BOT] 🎯 TARGET REACHED: Price returned to VWAP");
                        await ClosePositionAsync("Target Profit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 2. Stop loss
                    if (currentPrice >= _stopLossPrice)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] 🛑 STOP LOSS HIT");
                        await ClosePositionAsync("Stop Loss", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 3. Max hold time
                    if (holdTime > MaxHoldTimeSeconds)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] ⏰ MAX HOLD TIME");
                        await ClosePositionAsync("Time Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // 4. Trend confirmation
                    var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(ticksList, 5);
                    if (priceVelocity > 0.15m)
                    {
                        Logger.Warning($"[MEAN REVERSION BOT] 📈 STRONG UPTREND");
                        await ClosePositionAsync("Trend Exit", currentPrice, currentPnL, "SHORT");
                        return;
                    }

                    // Log status every 10 seconds
                    if ((int)holdTime % 10 == 0 && holdTime > 0)
                    {
                        Logger.Info($"[MEAN REVERSION BOT] 📊 SHORT | Price: {currentPrice:F2} | " +
                                  $"VWAP: {vwap:F2} | PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error in CheckExitConditions: {ex.Message}");
                Logger.Error($"[MEAN REVERSION BOT] Stack trace: {ex.StackTrace}");
            }
            finally
            {
                _exitLock.Release();
            }
        }

        private async Task ClosePositionAsync(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[MEAN REVERSION BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[MEAN REVERSION BOT] ║   *** {reason} - WIN ***          ║");
                Interlocked.Increment(ref _winTrades);
            }
            else
            {
                Logger.Warning($"[MEAN REVERSION BOT] ║   *** {reason} - LOSS ***         ║");
                Interlocked.Increment(ref _lossTrades);
            }

            Logger.Info($"[MEAN REVERSION BOT] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[MEAN REVERSION BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[MEAN REVERSION BOT]    Entry: {_entryPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Exit: {exitPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    PnL: {pnl:+0.00;-0.00} points");
            Logger.Info($"[MEAN REVERSION BOT]    Hold: {holdTime:F0}s");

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
                Logger.Error($"[MEAN REVERSION BOT] ❌ FAILED TO CLOSE");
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
                Logger.Error($"[MEAN REVERSION BOT] ❌ Order lock timeout");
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

                Logger.Info($"[MEAN REVERSION BOT] 📤 Placing order: {side} @ {price:F2} (ID: {orderId.Substring(0, 8)}...)");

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
                        Logger.Error($"[MEAN REVERSION BOT] ❌ Order timeout after {_orderTimeout.TotalSeconds}s");
                        return false;
                    }
                }

                _pendingOrders.TryRemove(orderId, out _);

                if (result)
                {
                    Logger.Success($"[MEAN REVERSION BOT] ✅ Order placed successfully: {side} @ {price:F2}");
                }
                else
                {
                    Logger.Error($"[MEAN REVERSION BOT] ❌ Order failed: {side} @ {price:F2}");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error placing order: {ex.Message}");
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
                    Logger.Success($"[MEAN REVERSION BOT] ✅ DNSE order placed");
                    _currentDeal_DNSE = result;
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ DNSE error: {ex.Message}");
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
                    Logger.Success($"[MEAN REVERSION BOT] ✅ Entrade order placed");
                    _currentDeal_Entrade = result;
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Entrade error: {ex.Message}");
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

        }

        private async Task RestoreExistingPositionsAsync()
        {
            try
            {
                Logger.Info($"\n[MEAN REVERSION BOT] 🔍 Checking existing positions...");

                if (Platform == TradingPlatform.DNSE )
                    await CheckAndRestoreDNSE();

                if (Platform == TradingPlatform.Entrade)
                    await CheckAndRestoreEntrade();

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[MEAN REVERSION BOT] ✅ No existing positions. Ready to trade!");
                }
                else
                {
                    Logger.Success($"\n[MEAN REVERSION BOT] ✅ Positions restored. Bot will continue managing!");
                    if (enableSound)
                    {
                        _soundManager.PlaySound("open_deal");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error restoring: {ex.Message}");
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
                    Logger.Warning($"\n[MEAN REVERSION BOT] ⚠️  FOUND POSITION ON DNSE");
                    Logger.Info($"[MEAN REVERSION BOT]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[MEAN REVERSION BOT]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[MEAN REVERSION BOT]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

                    if (_currentDeal_DNSE.Side == "NB")
                        await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    else if (_currentDeal_DNSE.Side == "NS")
                        await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error checking DNSE: {ex.Message}");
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
                    Logger.Warning($"\n[MEAN REVERSION BOT] ⚠️  FOUND POSITION ON ENTRADE");
                    Logger.Info($"[MEAN REVERSION BOT]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[MEAN REVERSION BOT]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[MEAN REVERSION BOT]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

                    if (_currentDeal_Entrade.Side == "NB")
                        await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    else if (_currentDeal_Entrade.Side == "NS")
                        await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error checking Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            if (!IsLongAllowed())
            {
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  LONG position detected but LONG disabled!");
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Bot will manage this position but won't open new LONG positions");
            }

            Logger.Info($"\n[MEAN REVERSION BOT] 🔄 Restoring LONG position from {platform}...");

            _entryPrice = entryPrice;

            var ticksList = _tickHistory.ToList();
            var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);
            _targetPrice = vwap > 0 ? vwap : _entryPrice + TargetProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;
            _hasShortPosition = false;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = currentPrice - _entryPrice;

            Logger.Info($"[MEAN REVERSION BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Target (VWAP): {_targetPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[MEAN REVERSION BOT] ✅ LONG restored from {platform}!");

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            if (!IsShortAllowed())
            {
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  SHORT position detected but SHORT disabled!");
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Current direction: {GetDirectionDisplayString()}");
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Bot will manage this position but won't open new SHORT positions");
            }

            Logger.Info($"\n[MEAN REVERSION BOT] 🔄 Restoring SHORT position from {platform}...");

            _entryPrice = entryPrice;

            var ticksList = _tickHistory.ToList();
            var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);
            _targetPrice = vwap > 0 ? vwap : _entryPrice - TargetProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;
            _hasLongPosition = false;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = _entryPrice - currentPrice;

            Logger.Info($"[MEAN REVERSION BOT]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Target (VWAP): {_targetPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Current Price: {currentPrice:F2}");
            Logger.Info($"[MEAN REVERSION BOT]    Unrealized P&L: {unrealizedPL:N2} points");

            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[MEAN REVERSION BOT] ✅ SHORT restored from {platform}!");

            await Task.CompletedTask;
        }

        private async Task WaitForDealConfirmationAsync(string platform, int maxRetries = 5)
        {
            Logger.Info($"[MEAN REVERSION BOT] ⏳ Waiting for deal confirmation...");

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
                        Logger.Success($"[MEAN REVERSION BOT] ✅ DNSE deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (platform.ToLower() == "entrade")
                {
                    if (_currentDeal_Entrade != null)
                    {
                        dealConfirmed = true;
                        _breakevenPrice = _currentDeal_Entrade.BreakEvenPrice;
                        Logger.Success($"[MEAN REVERSION BOT] ✅ Entrade deal confirmed: Breakeven = {_breakevenPrice:F2}");
                    }
                }

                if (dealConfirmed)
                {
                    return;
                }

                Logger.Debug($"[MEAN REVERSION BOT] ⏳ Deal not found yet, retry {i + 1}/{maxRetries}...");
            }

            Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Deal confirmation timeout after {maxRetries} retries");
        }

        private async Task GetCurrentDealAsync(string platform)
        {
            try
            {
                bool dnseChecked = false;
                bool entradeChecked = false;
                bool anyDealFound = false;

                // Check DNSE
                if ((platform.ToLower() == "dnse") && _dnseClient != null)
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

                        Logger.Debug($"[MEAN REVERSION BOT] ✅ DNSE deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        Logger.Debug($"[MEAN REVERSION BOT] ℹ️  DNSE: No active deal");
                    }
                }

                // Check Entrade
                if ((platform.ToLower() == "entrade") && _entradeClient != null)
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

                        Logger.Debug($"[MEAN REVERSION BOT] ✅ Entrade deal found: {deal.Side} x {deal.OpenQuantity} @ {deal.BreakEvenPrice:F2}");
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        Logger.Debug($"[MEAN REVERSION BOT] ℹ️  Entrade: No active deal");
                    }
                }

                // Reset flags if no deal found
                if ((dnseChecked || entradeChecked) && !anyDealFound)
                {
                    Logger.Debug($"[MEAN REVERSION BOT] ℹ️  No active deals found - resetting position flags");
                    _hasLongPosition = false;
                    _hasShortPosition = false;
                    _breakevenPrice = 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error getting current deal: {ex.Message}");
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

            Logger.Info($"[MEAN REVERSION BOT] ✅ Position check timer started (every {PositionCheckIntervalSeconds}s)");
        }

        private void StopPositionCheckTimer()
        {
            if (_positionCheckTimer != null)
            {
                _positionCheckTimer.Stop();
                _positionCheckTimer.Dispose();
                _positionCheckTimer = null;
                Logger.Debug($"[MEAN REVERSION BOT] Position check timer stopped");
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

                Logger.Debug($"[MEAN REVERSION BOT] 🔍 Periodic position check...");

                bool hadLongPosition = _hasLongPosition;
                bool hadShortPosition = _hasShortPosition;

                // Check DNSE
                if ((Platform == TradingPlatform.DNSE) && _dnseClient != null)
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
                if ((Platform == TradingPlatform.Entrade) && _entradeClient != null)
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

                
                if (_currentDeal_DNSE == null && _currentDeal_Entrade == null)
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
                    Logger.Warning($"[MEAN REVERSION BOT] ⚠️  POSITION CLOSED MANUALLY DETECTED!");
                    Logger.Info($"[MEAN REVERSION BOT] ℹ️  Previous: {(hadLongPosition ? "LONG" : "SHORT")} → Current: NONE");

                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }

                    _positionRestored = false;
                    _positionEntryTime = DateTime.MinValue;

                    Logger.Success($"[MEAN REVERSION BOT] ✅ Bot state synchronized with actual position");
                }

                // Log current state
                if (_hasLongPosition || _hasShortPosition)
                {
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ Position confirmed: {(_hasLongPosition ? "LONG" : "SHORT")} @ {_breakevenPrice:F2}");
                }
                else
                {
                    Logger.Debug($"[MEAN REVERSION BOT] ✅ No position (ready for new entry)");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MEAN REVERSION BOT] ❌ Error in periodic position check: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;
            var signalQuality = _totalSignals > 0 ? ((_totalSignals - _filteredSignals) * 100.0m / _totalSignals) : 0;

            Logger.Info($"[MEAN REVERSION BOT] ═══════════════════════════════════════");
            Logger.Info($"[MEAN REVERSION BOT] 📊 STATISTICS");
            Logger.Info($"[MEAN REVERSION BOT] ═══════════════════════════════════════");
            Logger.Info($"[MEAN REVERSION BOT] Total Signals:     {_totalSignals}");
            Logger.Info($"[MEAN REVERSION BOT] Filtered:          {_filteredSignals}");
            Logger.Info($"[MEAN REVERSION BOT] Signal Quality:    {signalQuality:F1}%");
            Logger.Info($"[MEAN REVERSION BOT] Total Trades:      {_totalTrades}");
            Logger.Info($"[MEAN REVERSION BOT] Win:               {_winTrades}");
            Logger.Info($"[MEAN REVERSION BOT] Loss:              {_lossTrades}");
            Logger.Info($"[MEAN REVERSION BOT] Win Rate:          {winRate:F2}%");
            Logger.Info($"[MEAN REVERSION BOT] Total Profit:      {_totalProfit:N2} points");

            if (_pendingOrders.Count > 0)
            {
                Logger.Warning($"[MEAN REVERSION BOT] Pending Orders:    {_pendingOrders.Count}");
            }

            Logger.Info($"[MEAN REVERSION BOT] ═══════════════════════════════════════");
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
                    Logger.Debug($"[MEAN REVERSION BOT] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[MEAN REVERSION BOT] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Invalid start time format: {TradingStartTime}");
                return true;
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Invalid end time format: {TradingEndTime}");
                return true;
            }

            var currentTime = now.TimeOfDay;

            if (currentTime < startTime)
            {
                Logger.Debug($"[MEAN REVERSION BOT] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[MEAN REVERSION BOT] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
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
                Logger.Debug($"[MEAN REVERSION BOT] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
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

        public void LoadConfiguration(string configName = "MeanReversionBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[MEAN REVERSION BOT] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[MEAN REVERSION BOT] 📥 Loading configuration from {configName}.json...");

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

            // Strategy parameters
            TargetProfit = config.GetDecimal("targetProfit", TargetProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            VWAPPeriod = config.GetInt("vwapPeriod", VWAPPeriod);
            BBPeriod = config.GetInt("bbPeriod", BBPeriod);
            BBMultiplier = config.GetDecimal("bbMultiplier", BBMultiplier);
            RSIPeriod = config.GetInt("rsiPeriod", RSIPeriod);
            RSIOverbought = config.GetDecimal("rsiOverbought", RSIOverbought);
            RSIOversold = config.GetDecimal("rsiOversold", RSIOversold);
            MaxDistancePercent = config.GetDecimal("maxDistancePercent", MaxDistancePercent);
            ImbalanceExhaustionThreshold = config.GetDecimal("imbalanceExhaustionThreshold", ImbalanceExhaustionThreshold);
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

            Logger.Success($"[MEAN REVERSION BOT] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 MEAN REVERSION BOT CONFIGURATION (IMPROVED):");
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

            Console.WriteLine($"\n   📊 MEAN REVERSION PARAMETERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Target Profit:       {TargetProfit} points");
            Console.WriteLine($"   Stop Loss:           {StopLoss} points");
            Console.WriteLine($"   Risk/Reward Ratio:   1:{(TargetProfit / StopLoss):F2}");

            Console.WriteLine($"\n   📈 INDICATORS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   VWAP Period:         {VWAPPeriod} ticks");
            Console.WriteLine($"   BB Period:           {BBPeriod} ticks");
            Console.WriteLine($"   BB Multiplier:       {BBMultiplier}");
            Console.WriteLine($"   RSI Period:          {RSIPeriod} ticks");
            Console.WriteLine($"   RSI Oversold:        {RSIOversold}");
            Console.WriteLine($"   RSI Overbought:      {RSIOverbought}");
            Console.WriteLine($"   Max Distance:        {MaxDistancePercent:F2}%");
            Console.WriteLine($"   Imbalance Threshold: {ImbalanceExhaustionThreshold:F2}");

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
            Console.WriteLine($"   Order Tracking:      ✅ ConcurrentDictionary");
            Console.WriteLine($"   Tick History:        ✅ ConcurrentQueue");
            Console.WriteLine($"   Imbalance History:   ✅ ConcurrentQueue");
            Console.WriteLine($"   TopPrice History:    ✅ ConcurrentQueue");
            Console.WriteLine($"   Cancellation Token:  ✅ Supported");

            Console.WriteLine($"\n{"═",70}\n");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 MEAN REVERSION BOT STATUS:");
            Console.WriteLine($"   Running:       {IsRunning}");
            Console.WriteLine($"   Symbol:        {Symbol}");
            Console.WriteLine($"   Volume:        {Volume}");
            Console.WriteLine($"   Platform:      {Platform}");
            Console.WriteLine($"   Direction:     {GetDirectionDisplayString()}");
            Console.WriteLine($"   Has Position:  {(_hasLongPosition ? "LONG" : _hasShortPosition ? "SHORT" : "NONE")}");

            if (_hasLongPosition || _hasShortPosition)
            {
                Console.WriteLine($"\n📊 POSITION:");
                Console.WriteLine($"   Entry Price:   {_entryPrice:F2}");
                Console.WriteLine($"   Breakeven:     {(_breakevenPrice != 0 ? _breakevenPrice.ToString("F2") : "N/A")}");
                Console.WriteLine($"   Target (VWAP): {_targetPrice:F2}");
                Console.WriteLine($"   Stop Loss:     {_stopLossPrice:F2}");

                if (last_tick != null)
                {
                    var currentPnL = _hasLongPosition ?
                        last_tick.matchPrice - (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice + _tradingFee)) :
                        (_breakevenPrice != 0 ? _breakevenPrice : (_entryPrice - _tradingFee)) - last_tick.matchPrice;
                    Console.WriteLine($"   Current PnL:   {currentPnL:+0.00;-0.00}");
                }
            }

            var ticksList = _tickHistory.ToList();
            if (ticksList.Count >= VWAPPeriod)
            {
                var vwap = TechnicalIndicators.CalculateVWAP(ticksList, VWAPPeriod);
                var rsi = TechnicalIndicators.CalculateRSI(ticksList, RSIPeriod);
                var bb = TechnicalIndicators.CalculateBollingerBands(ticksList, BBPeriod, BBMultiplier);

                Console.WriteLine($"\n📊 INDICATORS:");
                Console.WriteLine($"   VWAP:          {vwap:F2}");
                Console.WriteLine($"   RSI:           {rsi:F1}");
                Console.WriteLine($"   BB Upper:      {bb.upper:F2}");
                Console.WriteLine($"   BB Middle:     {bb.middle:F2}");
                Console.WriteLine($"   BB Lower:      {bb.lower:F2}");
            }

            Console.WriteLine($"\n📊 DATA STATUS:");
            Console.WriteLine($"   Tick History:      {_tickHistory.Count}/{MAX_TICK_HISTORY}");
            Console.WriteLine($"   Imbalance History: {_imbalanceHistory.Count}/{MAX_IMBALANCE_HISTORY}");
            Console.WriteLine($"   TopPrice History:  {_topPriceHistory.Count}/{MAX_TOPPRICE_HISTORY}");

            Console.WriteLine($"\n🔒 THREAD SAFETY:");
            Console.WriteLine($"   Entry Lock:    {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Exit Lock:     {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Order Lock:    {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}");
            Console.WriteLine($"   Pending Orders: {_pendingOrders.Count}");

            DisplayStatistics();
        }

        public string GetLockStatus()
        {
            return $"Entry: {(_entryLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Exit: {(_exitLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
                   $"Order: {(_orderLock.CurrentCount == 0 ? "LOCKED" : "FREE")}, " +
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
            Logger.Warning($"[MEAN REVERSION BOT] ⚠️  FORCE CLEARING ALL LOCKS!");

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

            Logger.Success($"[MEAN REVERSION BOT] ✅ All locks cleared");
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
    }
}
