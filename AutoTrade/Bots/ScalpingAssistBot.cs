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
    /// Scalping Assist Bot - Hỗ trợ scalping với Trailing Stop + Hotkey Control
    /// Logic:
    /// 1. User đặt lệnh manual hoặc qua HOTKEY (L/S)
    /// 2. Bot detect position → Auto đặt TP order
    /// 3. Trailing Stop: TP tự động di chuyển theo giá
    /// 4. Hotkey: L=LONG, S=SHORT, V=Volume, F8=Close All
    /// </summary>
    public class ScalpingAssistBot : TradingBot
    {
        public string botName = "ScalpingAssistBot";
        public bool enableSound = true;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION
        // ═══════════════════════════════════════════════════════

        public enum TradingPlatform
        {
            DNSE,
            Entrade
        }

        /// <summary>
        /// Trailing Stop Mode
        /// </summary>
        public enum TrailingMode
        {
            Fixed,      // TP cố định (original behavior)
            Trailing,   // Pure trailing stop
            Hybrid      // Fixed TP → Trailing khi đạt trigger
        }

        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        /// <summary>
        /// Trailing Stop Configuration
        /// </summary>
        public TrailingMode Mode { get; set; } = TrailingMode.Trailing;

        // Fixed TP settings
        public decimal TakeProfitPoints { get; set; } = 1.0m; // Default 1 point

        // Trailing Stop settings
        public decimal TrailingDistance { get; set; } = 1.0m; // Khoảng cách trailing (points)
        public decimal TrailingStep { get; set; } = 0.1m; // Bước di chuyển tối thiểu (points)

        // Hybrid mode settings
        public decimal HybridTrigger { get; set; } = 0.5m; // Profit để kích hoạt trailing (points)

        // Monitoring
        public int MonitorIntervalMs { get; set; } = 1000; // Check every 1s for trailing

        // ✅ NEW: Hotkey Configuration
        public bool EnableHotkey { get; set; } = true;
        public int DefaultVolume { get; set; } = 1;
        public string DefaultOrderType { get; set; } = "LO"; // LO, ATO, ATC, MP

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private Deal? _currentDeal;
        private bool _tpOrderPlaced = false;
        private string _entryDirection = ""; // "LONG" or "SHORT"
        private decimal _entryPrice = 0;
        private int _entryVolume = 0;

        // Trailing Stop State
        private decimal _currentTPPrice = 0;
        private decimal _highestPrice = 0; // For LONG trailing
        private decimal _lowestPrice = 0;  // For SHORT trailing
        private bool _trailingActivated = false;
        private string? _lastTPOrderId = null;

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;
        private decimal _totalLoss = 0;
        private decimal _maxProfit = 0; // Track max unrealized profit

        // Thread safety
        private readonly SemaphoreSlim _orderLock = new SemaphoreSlim(1, 1);
        private CancellationTokenSource _cancellationTokenSource = new();

        // Monitoring
        private Task? _monitorTask;
        private volatile bool _isMonitoring = false;

        // ✅ NEW: Hotkey State
        private Task? _hotkeyTask;
        private volatile bool _hotkeyEnabled = false;
        private int _currentVolume;
        private decimal _lastTickPrice = 0;

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public ScalpingAssistBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;
            _currentVolume = DefaultVolume;
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnStart()
        {
            base.OnStart();

            // Reset flags
            _tpOrderPlaced = false;
            _isMonitoring = false;
            _trailingActivated = false;
            _currentDeal = null;
            _highestPrice = 0;
            _lowestPrice = 0;
            _maxProfit = 0;
            _currentVolume = DefaultVolume;

            _cancellationTokenSource = new CancellationTokenSource();
            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Success($"[Scalping Assistant Bot] 🎯 Scalping Assist Bot Started");
            Logger.Success($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] Platform: {Platform}");
            Logger.Info($"[Scalping Assistant Bot] Symbol: {Symbol}");
            Logger.Info($"[Scalping Assistant Bot] Monitor Interval: {MonitorIntervalMs}ms");

            // Display mode-specific config
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            switch (Mode)
            {
                case TrailingMode.Fixed:
                    Logger.Info($"[Scalping Assistant Bot] 📌 Mode: FIXED TP");
                    Logger.Info($"[Scalping Assistant Bot]    Take Profit: {TakeProfitPoints} points");
                    break;

                case TrailingMode.Trailing:
                    Logger.Success($"[Scalping Assistant Bot] 📈 Mode: TRAILING STOP");
                    Logger.Info($"[Scalping Assistant Bot]    Trailing Distance: {TrailingDistance} points");
                    Logger.Info($"[Scalping Assistant Bot]    Trailing Step: {TrailingStep} points");
                    break;

                case TrailingMode.Hybrid:
                    Logger.Warning($"[Scalping Assistant Bot] 🔄 Mode: HYBRID (Fixed → Trailing)");
                    Logger.Info($"[Scalping Assistant Bot]    Initial TP: {TakeProfitPoints} points");
                    Logger.Info($"[Scalping Assistant Bot]    Trailing Trigger: {HybridTrigger} points");
                    Logger.Info($"[Scalping Assistant Bot]    Trailing Distance: {TrailingDistance} points");
                    Logger.Info($"[Scalping Assistant Bot]    Trailing Step: {TrailingStep} points");
                    break;
            }

            // ✅ NEW: Display Hotkey Config
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            if (EnableHotkey)
            {
                Logger.Success($"[Scalping Assistant Bot] 🎮 HOTKEY ENABLED");
                Logger.Info($"[Scalping Assistant Bot]    F4         = LONG order");
                Logger.Info($"[Scalping Assistant Bot]    F5         = SHORT order");
                Logger.Info($"[Scalping Assistant Bot]    F8        = Close All + Cancel All");
                Logger.Info($"[Scalping Assistant Bot]    V         = Set Volume");
                Logger.Info($"[Scalping Assistant Bot]    P         = Set take profit (points)");
                Logger.Info($"[Scalping Assistant Bot]    Default Volume: {DefaultVolume}");
                Logger.Info($"[Scalping Assistant Bot]    Order Type: {DefaultOrderType}");
            }
            else
            {
                Logger.Info($"[Scalping Assistant Bot] 🎮 HOTKEY DISABLED");
            }
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");

            ValidatePlatform();

            // Start monitoring for manual entries
            StartMonitoring();

            // ✅ NEW: Start hotkey listener
            if (EnableHotkey)
            {
                StartHotkeyListener();
            }

            Logger.Success($"[Scalping Assistant Bot] ✅ Bot initialized successfully!");
            Logger.Info($"[Scalping Assistant Bot] 👀 Waiting for manual entry or hotkey...\n");
        }

        protected override void OnStop()
        {
            base.OnStop();

            // Stop monitoring
            _isMonitoring = false;
            _hotkeyEnabled = false;
            _cancellationTokenSource.Cancel();

            Logger.Warning($"[Scalping Assistant Bot] ⏹️  Bot stopped");
            DisplayStatistics();

            // Cleanup
            _orderLock.Dispose();
            _cancellationTokenSource.Dispose();
        }

        // ═══════════════════════════════════════════════════════
        // ✅ NEW: HOTKEY LISTENER
        // ═══════════════════════════════════════════════════════

        private void StartHotkeyListener()
        {
            _hotkeyEnabled = true;
            _hotkeyTask = Task.Run(async () => await HotkeyListenerAsync());
            Logger.Success($"[Scalping Assistant Bot] 🎮 Hotkey listener started\n");
        }

        private async Task HotkeyListenerAsync()
        {
            Logger.Info($"[Scalping Assistant Bot] 🎮 Press F4=LONG, F5=SHORT, V=Volume, F8=Close All");

            while (_hotkeyEnabled && IsRunning)
            {
                try
                {
                    if (Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(intercept: true);

                        switch (key.Key)
                        {
                            case ConsoleKey.F4:
                                await HandleHotkeyLongAsync();
                                break;

                            case ConsoleKey.F5:
                                await HandleHotkeyShortAsync();
                                break;

                            case ConsoleKey.V:
                                HandleHotkeyVolume();
                                break;

                            case ConsoleKey.P:
                                HandleHotkeyTP();
                                break;

                            case ConsoleKey.F8:
                                await HandleHotkeyCloseAllAsync();
                                break;

                            default:
                                // Ignore other keys
                                break;
                        }
                    }

                    //await Task.Delay(100, _cancellationTokenSource.Token);
                }
                catch (OperationCanceledException)
                {
                    Logger.Info($"[Scalping Assistant Bot] Hotkey listener cancelled");
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ Hotkey error: {ex.Message}");
                }
            }

            Logger.Info($"[Scalping Assistant Bot] 🎮 Hotkey listener stopped");
        }

        // ═══════════════════════════════════════════════════════
        // ✅ NEW: HOTKEY HANDLERS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// L = Place LONG order
        /// </summary>
        private async Task HandleHotkeyLongAsync()
        {
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Success($"[Scalping Assistant Bot] 🎮 HOTKEY: F4 (LONG)");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");

            //if (_currentDeal != null)
            //{
            //    Logger.Warning($"[Scalping Assistant Bot] ⚠️  Position already exists!");
            //    Logger.Info($"[Scalping Assistant Bot]    Current: {_entryDirection} @ {_entryPrice:F2}");
            //    Logger.Info($"[Scalping Assistant Bot]    Use F8 to close first\n");

            //    if (enableSound)
            //    {
            //        _soundManager.PlayAlert();
            //    }
            //    return;
            //}

            var price = _lastTickPrice > 0 ? _lastTickPrice : 0;

            Logger.Info($"[Scalping Assistant Bot] Placing LONG order...");
            Logger.Info($"[Scalping Assistant Bot]    Volume: {_currentVolume}");
            Logger.Info($"[Scalping Assistant Bot]    Price: {(price > 0 ? price.ToString("F2") : DefaultOrderType)}");
            Logger.Info($"[Scalping Assistant Bot]    Type: {DefaultOrderType}");

            bool success = await PlaceOrderAsync("LONG", price, _currentVolume, DefaultOrderType);

            if (success)
            {
                Logger.Success($"[Scalping Assistant Bot] ✅ LONG order placed!");

                if (enableSound)
                {
                    _soundManager.PlaySound("open_deal");
                }

                // Wait a bit for position to be created
                await Task.Delay(100);

                // Trigger position detection
                await GetCurrentDealAsync();
            }
            else
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Failed to place LONG order");

                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");
        }

        /// <summary>
        /// S = Place SHORT order
        /// </summary>
        private async Task HandleHotkeyShortAsync()
        {
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Warning($"[Scalping Assistant Bot] 🎮 HOTKEY: F5 (SHORT)");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");

            //if (_currentDeal != null)
            //{
            //    Logger.Warning($"[Scalping Assistant Bot] ⚠️  Position already exists!");
            //    Logger.Info($"[Scalping Assistant Bot]    Current: {_entryDirection} @ {_entryPrice:F2}");
            //    Logger.Info($"[Scalping Assistant Bot]    Use F8 to close first\n");

            //    if (enableSound)
            //    {
            //        _soundManager.PlayAlert();
            //    }
            //    return;
            //}

            var price = _lastTickPrice > 0 ? _lastTickPrice : 0;

            Logger.Info($"[Scalping Assistant Bot] Placing SHORT order...");
            Logger.Info($"[Scalping Assistant Bot]    Volume: {_currentVolume}");
            Logger.Info($"[Scalping Assistant Bot]    Price: {(price > 0 ? price.ToString("F2") : DefaultOrderType)}");
            Logger.Info($"[Scalping Assistant Bot]    Type: {DefaultOrderType}");

            bool success = await PlaceOrderAsync("SHORT", price, _currentVolume, DefaultOrderType);

            if (success)
            {
                Logger.Success($"[Scalping Assistant Bot] ✅ SHORT order placed!");

                if (enableSound)
                {
                    _soundManager.PlaySound("open_deal");
                }

                // Wait a bit for position to be created
                await Task.Delay(100);

                // Trigger position detection
                await GetCurrentDealAsync();
            }
            else
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Failed to place SHORT order");

                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");
        }

        /// <summary>
        /// V = Set Volume
        /// </summary>
        private void HandleHotkeyVolume()
        {
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] 🎮 HOTKEY: V (Set Volume)");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] Current Volume: {_currentVolume}");

            Console.Write($"[Scalping Assistant Bot] Enter new volume: ");

            if (int.TryParse(Console.ReadLine(), out int newVolume) && newVolume > 0)
            {
                _currentVolume = newVolume;
                Logger.Success($"[Scalping Assistant Bot] ✅ Volume updated to: {_currentVolume}");

                if (enableSound)
                {
                    _soundManager.PlaySound("notification");
                }
            }
            else
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Invalid volume");

                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");
        }

        /// <summary>
        /// V = Set Volume
        /// </summary>
        private void HandleHotkeyTP()
        {
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] 🎮 HOTKEY: P (Set TP points)");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] Current TP points: {TakeProfitPoints}");

            Console.Write($"[Scalping Assistant Bot] Enter new Take Profit (points): ");

            if (decimal.TryParse(Console.ReadLine(), out decimal newTP) && newTP > 0.0m)
            {
                //_currentVolume = newVolume;0
                TakeProfitPoints = newTP;
                Logger.Success($"[Scalping Assistant Bot] ✅ TP updated to: {TakeProfitPoints}");

                if (enableSound)
                {
                    _soundManager.PlaySound("notification");
                }
            }
            else
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Invalid volume");

                if (enableSound)
                {
                    _soundManager.PlayAlert();
                }
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");
        }

        /// <summary>
        /// F8 = Close All + Cancel All
        /// </summary>
        private async Task HandleHotkeyCloseAllAsync()
        {
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Error($"[Scalping Assistant Bot] 🎮 HOTKEY: F8 (CANCEL PENDING ORDERS & CLOSE ALL)");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");

            if (enableSound)
            {
                _soundManager.PlaySound("notification");
            }

            // Step 1: Cancel all pending orders
            Logger.Warning($"[Scalping Assistant Bot] 🚫 Canceling all pending orders...");
            bool cancelSuccess = await CancelAllPendingOrdersAsync();

            if (cancelSuccess)
            {
                Logger.Success($"[Scalping Assistant Bot] ✅ All pending orders canceled");
            }
            else
            {
                Logger.Warning($"[Scalping Assistant Bot] ⚠️  No pending orders or cancel failed");
            }

            // Step 2: Close active position
            await GetCurrentDealAsync();

            if (_currentDeal != null)
            {
                Logger.Warning($"[Scalping Assistant Bot] 🚫 Closing active position...");
                Logger.Info($"[Scalping Assistant Bot]    Position: {_entryDirection} @ {_entryPrice:F2}");
                Logger.Info($"[Scalping Assistant Bot]    Volume: {_entryVolume}");

                var closeDirection = _entryDirection == "LONG" ? "SHORT" : "LONG";
                var closePrice = _lastTickPrice > 0 ? _lastTickPrice : 0;

                bool closeSuccess = await PlaceOrderAsync(closeDirection, closePrice, _entryVolume, "MP");

                if (closeSuccess)
                {
                    Logger.Success($"[Scalping Assistant Bot] ✅ Position closed!");

                    if (enableSound)
                    {
                        _soundManager.PlaySound("close_deal");
                    }

                    // Calculate P&L
                    var pnl = _entryDirection == "LONG"
                        ? closePrice - _entryPrice
                        : _entryPrice - closePrice;

                    Logger.Info($"[Scalping Assistant Bot]    P&L: {pnl:+0.00;-0.00} points");

                    // Update stats
                    _totalTrades++;
                    if (pnl > 0)
                    {
                        _winTrades++;
                        _totalProfit += pnl;
                    }
                    else
                    {
                        _lossTrades++;
                        _totalLoss += Math.Abs(pnl);
                    }

                    // Reset state
                    _tpOrderPlaced = false;
                    _trailingActivated = false;
                    _entryDirection = "";
                    _entryPrice = 0;
                    _entryVolume = 0;
                    _currentTPPrice = 0;
                    _highestPrice = 0;
                    _lowestPrice = 0;
                    _maxProfit = 0;
                    _currentDeal = null;
                }
                else
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ Failed to close position");

                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }
                }
            }
            else
            {
                Logger.Info($"[Scalping Assistant Bot] ℹ️  No active position to close");
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");
            DisplayStatistics();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN MONITORING LOOP
        // ═══════════════════════════════════════════════════════

        private void StartMonitoring()
        {
            _isMonitoring = true;
            _monitorTask = Task.Run(async () => await MonitorPositionAsync());
        }

        private async Task MonitorPositionAsync()
        {
            Logger.Info($"[Scalping Assistant Bot] 🔍 Position monitoring started...\n");

            while (_isMonitoring && IsRunning)
            {
                try
                {
                    await Task.Delay(MonitorIntervalMs, _cancellationTokenSource.Token);

                    // Get current position
                    await GetCurrentDealAsync();

                    // ═══════════════════════════════════════════════════════
                    // CASE 1: NEW POSITION DETECTED (No TP placed yet)
                    // ═══════════════════════════════════════════════════════
                    if (_currentDeal != null && !_tpOrderPlaced)
                    {
                        Logger.Success($"[Scalping Assistant Bot] 🎯 NEW POSITION DETECTED!");
                        Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
                        Logger.Info($"[Scalping Assistant Bot] Symbol:       {_currentDeal.Symbol}");
                        Logger.Info($"[Scalping Assistant Bot] Side:         {_currentDeal.Side}");
                        Logger.Info($"[Scalping Assistant Bot] Entry Price:  {_currentDeal.BreakEvenPrice:F2}");
                        Logger.Info($"[Scalping Assistant Bot] Volume:       {_currentDeal.OpenQuantity}");
                        Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");

                        // Store entry info
                        _entryPrice = _currentDeal.BreakEvenPrice;
                        _entryVolume = _currentDeal.OpenQuantity;
                        _entryDirection = _currentDeal.Side.ToUpper() == "NB" ? "LONG" : "SHORT";

                        // Initialize tracking prices
                        _highestPrice = _entryPrice;
                        _lowestPrice = _entryPrice;
                        _maxProfit = 0;
                        _trailingActivated = (Mode == TrailingMode.Trailing); // Auto activate for pure trailing

                        if (enableSound)
                        {
                            _soundManager.PlaySound("open_deal");
                        }

                        // Place initial TP order
                        await PlaceInitialTPOrderAsync();
                    }
                    // ═══════════════════════════════════════════════════════
                    // CASE 2: POSITION ACTIVE - UPDATE TRAILING STOP
                    // ═══════════════════════════════════════════════════════
                    else if (_currentDeal != null && _tpOrderPlaced)
                    {
                        await UpdateTrailingStopAsync();
                    }
                    // ═══════════════════════════════════════════════════════
                    // CASE 3: POSITION CLOSED (TP hit or manual close)
                    // ═══════════════════════════════════════════════════════
                    else if (_currentDeal == null && _tpOrderPlaced)
                    {
                        await HandlePositionClosedAsync();
                    }
                }
                catch (OperationCanceledException)
                {
                    Logger.Info($"[Scalping Assistant Bot] Monitoring cancelled");
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ Monitoring error: {ex.Message}");
                }
            }

            Logger.Info($"[Scalping Assistant Bot] 🔍 Position monitoring stopped");
        }

        // ═══════════════════════════════════════════════════════
        // INITIAL TP ORDER PLACEMENT
        // ═══════════════════════════════════════════════════════

        private async Task PlaceInitialTPOrderAsync()
        {
            await _orderLock.WaitAsync();

            try
            {
                if (_tpOrderPlaced)
                {
                    Logger.Warning($"[Scalping Assistant Bot] ⚠️  TP order already placed");
                    return;
                }

                if (_currentDeal == null)
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ No active deal to place TP");
                    return;
                }

                // Calculate initial TP price based on mode
                var tpDirection = _entryDirection == "LONG" ? "SHORT" : "LONG";
                decimal tpPrice;

                if (Mode == TrailingMode.Trailing)
                {
                    // Pure trailing: Start with trailing distance from entry
                    tpPrice = _entryDirection == "LONG"
                        ? _entryPrice + TrailingDistance
                        : _entryPrice - TrailingDistance;
                }
                else
                {
                    // Fixed or Hybrid: Start with fixed TP
                    tpPrice = _entryDirection == "LONG"
                        ? _entryPrice + TakeProfitPoints
                        : _entryPrice - TakeProfitPoints;
                }

                _currentTPPrice = tpPrice;

                Logger.Info($"[Scalping Assistant Bot] ╔═══════════════════════════════════════╗");
                Logger.Success($"[Scalping Assistant Bot] ║   *** AUTO PLACING TP ORDER ***      ║");
                Logger.Info($"[Scalping Assistant Bot] ╚═══════════════════════════════════════╝");
                Logger.Info($"[Scalping Assistant Bot] Entry:        {_entryDirection} @ {_entryPrice:F2}");
                Logger.Info($"[Scalping Assistant Bot] TP Direction: {tpDirection}");
                Logger.Info($"[Scalping Assistant Bot] TP Price:     {tpPrice:F2}");
                Logger.Info($"[Scalping Assistant Bot] Volume:       {_entryVolume}");
                Logger.Info($"[Scalping Assistant Bot] Order Type:   LO (Limit Order)");

                if (Mode == TrailingMode.Trailing)
                {
                    Logger.Success($"[Scalping Assistant Bot] 📈 Trailing ACTIVE from start");
                }
                else if (Mode == TrailingMode.Hybrid)
                {
                    Logger.Warning($"[Scalping Assistant Bot] 🔄 Trailing will activate at +{HybridTrigger:F2} points");
                }

                await CancelAllPendingOrdersAsync();

                bool success = await PlaceOrderAsync(tpDirection, tpPrice, _entryVolume, "LO");

                if (success)
                {
                    _tpOrderPlaced = true;

                    var targetProfit = tpPrice - _entryPrice;
                    if (_entryDirection == "SHORT")
                        targetProfit = _entryPrice - tpPrice;

                    Logger.Success($"[Scalping Assistant Bot] ✅ TP order placed successfully!");
                    Logger.Info($"[Scalping Assistant Bot] 🎯 Target: {tpPrice:F2} (+{targetProfit:F2} points)\n");

                    if (enableSound)
                    {
                        _soundManager.PlaySound("notification");
                    }
                }
                else
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ Failed to place TP order");
                    if (enableSound)
                    {
                        _soundManager.PlayAlert();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Error placing TP order: {ex.Message}");
            }
            finally
            {
                _orderLock.Release();
            }
        }

        // ═══════════════════════════════════════════════════════
        // UPDATE TRAILING STOP
        // ═══════════════════════════════════════════════════════

        private async Task UpdateTrailingStopAsync()
        {
            if (_currentDeal == null || !_tpOrderPlaced)
                return;

            // Get current price from tick data
            var currentPrice = _currentDeal.BreakEvenPrice; // Or use latest tick price

            // Update highest/lowest price
            if (_entryDirection == "LONG")
            {
                if (currentPrice > _highestPrice)
                {
                    _highestPrice = currentPrice;

                    // Calculate unrealized profit
                    var unrealizedProfit = _highestPrice - _entryPrice;
                    if (unrealizedProfit > _maxProfit)
                    {
                        _maxProfit = unrealizedProfit;
                    }
                }
            }
            else // SHORT
            {
                if (currentPrice < _lowestPrice || _lowestPrice == 0)
                {
                    _lowestPrice = currentPrice;

                    // Calculate unrealized profit
                    var unrealizedProfit = _entryPrice - _lowestPrice;
                    if (unrealizedProfit > _maxProfit)
                    {
                        _maxProfit = unrealizedProfit;
                    }
                }
            }

            // ═══════════════════════════════════════════════════════
            // HYBRID MODE: Check if should activate trailing
            // ═══════════════════════════════════════════════════════
            if (Mode == TrailingMode.Hybrid && !_trailingActivated)
            {
                var currentProfit = _entryDirection == "LONG"
                    ? _highestPrice - _entryPrice
                    : _entryPrice - _lowestPrice;

                if (currentProfit >= HybridTrigger)
                {
                    Logger.Success($"[Scalping Assistant Bot] 🔄 TRAILING ACTIVATED!");
                    Logger.Info($"[Scalping Assistant Bot]    Current Profit: {currentProfit:F2} points");
                    Logger.Info($"[Scalping Assistant Bot]    Trigger Level: {HybridTrigger:F2} points");
                    Logger.Info($"[Scalping Assistant Bot]    Switching to trailing mode...\n");

                    _trailingActivated = true;

                    if (enableSound)
                    {
                        _soundManager.PlaySound("notification");
                    }
                }
            }

            // ═══════════════════════════════════════════════════════
            // UPDATE TRAILING STOP (if activated)
            // ═══════════════════════════════════════════════════════
            if ((Mode == TrailingMode.Trailing || _trailingActivated) && _tpOrderPlaced)
            {
                decimal newTPPrice;

                if (_entryDirection == "LONG")
                {
                    // Trail from highest price
                    newTPPrice = _highestPrice - TrailingDistance;
                }
                else // SHORT
                {
                    // Trail from lowest price
                    newTPPrice = _lowestPrice + TrailingDistance;
                }

                // Check if TP should be moved
                var tpDiff = Math.Abs(newTPPrice - _currentTPPrice);

                if (tpDiff >= TrailingStep)
                {
                    // Only move TP in favorable direction
                    bool shouldMove = false;

                    if (_entryDirection == "LONG" && newTPPrice > _currentTPPrice)
                    {
                        shouldMove = true;
                    }
                    else if (_entryDirection == "SHORT" && newTPPrice < _currentTPPrice)
                    {
                        shouldMove = true;
                    }

                    if (shouldMove)
                    {
                        Logger.Info($"[Scalping Assistant Bot] 📈 TRAILING STOP UPDATE");
                        Logger.Info($"[Scalping Assistant Bot]    Old TP: {_currentTPPrice:F2}");
                        Logger.Info($"[Scalping Assistant Bot]    New TP: {newTPPrice:F2}");
                        Logger.Info($"[Scalping Assistant Bot]    Move: {(newTPPrice - _currentTPPrice):+0.00;-0.00} points");

                        if (_entryDirection == "LONG")
                        {
                            Logger.Info($"[Scalping Assistant Bot]    Highest: {_highestPrice:F2}");
                        }
                        else
                        {
                            Logger.Info($"[Scalping Assistant Bot]    Lowest: {_lowestPrice:F2}");
                        }

                        await ModifyTPOrderAsync(newTPPrice);
                    }
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // MODIFY TP ORDER
        // ═══════════════════════════════════════════════════════

        private async Task ModifyTPOrderAsync(decimal newTPPrice)
        {
            await _orderLock.WaitAsync();

            try
            {
                // Cancel old TP order
                bool cancelSuccess = await CancelTPOrderAsync();

                if (!cancelSuccess)
                {
                    Logger.Warning($"[Scalping Assistant Bot] ⚠️  Failed to cancel old TP order");
                    return;
                }

                // Place new TP order
                var tpDirection = _entryDirection == "LONG" ? "SHORT" : "LONG";

                bool placeSuccess = await PlaceOrderAsync(tpDirection, newTPPrice, _entryVolume, "LO");

                if (placeSuccess)
                {
                    _currentTPPrice = newTPPrice;

                    var newProfit = _entryDirection == "LONG"
                        ? newTPPrice - _entryPrice
                        : _entryPrice - newTPPrice;

                    Logger.Success($"[Scalping Assistant Bot] ✅ TP updated to {newTPPrice:F2} (+{newProfit:F2} points)\n");
                }
                else
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ Failed to place new TP order");
                    _tpOrderPlaced = false; // Reset flag
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Error modifying TP order: {ex.Message}");
            }
            finally
            {
                _orderLock.Release();
            }
        }

        // ═══════════════════════════════════════════════════════
        // CANCEL TP ORDER
        // ═══════════════════════════════════════════════════════

        private async Task<bool> CancelTPOrderAsync()
        {
            try
            {
                if (Platform == TradingPlatform.DNSE && _dnseClient != null)
                {
                    await _dnseClient.CancelAllPendingOrdersAsync();
                    return true;
                }
                else if (Platform == TradingPlatform.Entrade && _entradeClient != null)
                {
                    await _entradeClient.CancelAllOrdersAsync(is_demo);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Error canceling TP order: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // HANDLE POSITION CLOSED
        // ═══════════════════════════════════════════════════════

        private async Task HandlePositionClosedAsync()
        {
            Logger.Success($"[Scalping Assistant Bot] 🎉 POSITION CLOSED!");

            // Calculate actual P&L
            var actualProfit = _currentTPPrice - _entryPrice;
            if (_entryDirection == "SHORT")
                actualProfit = _entryPrice - _currentTPPrice;

            _totalProfit += actualProfit;
            _totalTrades++;

            if (actualProfit > 0)
            {
                _winTrades++;
            }
            else
            {
                _lossTrades++;
                _totalLoss += Math.Abs(actualProfit);
            }

            if (enableSound)
            {
                _soundManager.PlaySound("close_deal");
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Success($"[Scalping Assistant Bot] ✅ Trade Completed!");
            Logger.Info($"[Scalping Assistant Bot] Entry:        {_entryDirection} @ {_entryPrice:F2}");
            Logger.Info($"[Scalping Assistant Bot] Exit:         {_currentTPPrice:F2}");
            Logger.Info($"[Scalping Assistant Bot] Profit:       {actualProfit:+0.00;-0.00} points");

            if (Mode != TrailingMode.Fixed && _maxProfit > 0)
            {
                Logger.Info($"[Scalping Assistant Bot] Max Profit:   {_maxProfit:F2} points");
                Logger.Info($"[Scalping Assistant Bot] Captured:     {(actualProfit / _maxProfit * 100):F1}% of max");
            }

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");

            DisplayStatistics();

            // Reset flags
            _tpOrderPlaced = false;
            _trailingActivated = false;
            _entryDirection = "";
            _entryPrice = 0;
            _entryVolume = 0;
            _currentTPPrice = 0;
            _highestPrice = 0;
            _lowestPrice = 0;
            _maxProfit = 0;

            Logger.Info($"[Scalping Assistant Bot] 👀 Waiting for next manual entry or hotkey...\n");

            await Task.CompletedTask;
        }

        // ═══════════════════════════════════════════════════════
        // ORDER EXECUTION
        // ═══════════════════════════════════════════════════════

        private async Task<bool> PlaceOrderAsync(string side, decimal price, int volume, string orderType)
        {
            try
            {
                Logger.Info($"[Scalping Assistant Bot] 📤 Placing {orderType} order: {side} @ {(price > 0 ? price.ToString("F2") : orderType)}");

                bool result = Platform switch
                {
                    TradingPlatform.DNSE => await PlaceOrderDNSE(side, price, volume, orderType),
                    TradingPlatform.Entrade => await PlaceOrderEntrade(side, Math.Round(price, 1), volume, orderType),
                    _ => false
                };

                if (result)
                {
                    Logger.Success($"[Scalping Assistant Bot] ✅ Order placed successfully");
                }
                else
                {
                    Logger.Error($"[Scalping Assistant Bot] ❌ Order failed");
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Error placing order: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price, int volume, string orderType)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[Scalping Assistant Bot] ❌ DNSE Client not available");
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

                return result != null;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ DNSE order error: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price, int volume, string orderType)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[Scalping Assistant Bot] ❌ Entrade Client not available");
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

                return result != null;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Scalping Assistant Bot] ❌ Entrade order error: {ex.Message}");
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
                Logger.Error($"[Scalping Assistant Bot] ❌ Error getting current deal: {ex.Message}");
                _currentDeal = null;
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
                Logger.Error($"[Scalping Assistant Bot] ❌ Error canceling orders: {ex.Message}");
                return false;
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
            var avgProfit = _totalTrades > 0 ? (_totalProfit / _totalTrades) : 0;
            var avgWin = _winTrades > 0 ? (_totalProfit / _winTrades) : 0;
            var avgLoss = _lossTrades > 0 ? (_totalLoss / _lossTrades) : 0;
            var profitFactor = _totalLoss > 0 ? (_totalProfit / _totalLoss) : 0;

            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] 📊 STATISTICS");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════");
            Logger.Info($"[Scalping Assistant Bot] Total Trades:    {_totalTrades}");
            Logger.Info($"[Scalping Assistant Bot] Win Trades:      {_winTrades} ({winRate:F1}%)");
            Logger.Info($"[Scalping Assistant Bot] Loss Trades:     {_lossTrades}");
            Logger.Info($"[Scalping Assistant Bot] ───────────────────────────────────────");
            Logger.Info($"[Scalping Assistant Bot] Total Profit:    {_totalProfit:F2} points");
            Logger.Info($"[Scalping Assistant Bot] Total Loss:      {_totalLoss:F2} points");
            Logger.Info($"[Scalping Assistant Bot] Net Profit:      {(_totalProfit - _totalLoss):F2} points");
            Logger.Info($"[Scalping Assistant Bot] ───────────────────────────────────────");
            Logger.Info($"[Scalping Assistant Bot] Avg Profit:      {avgProfit:F2} points/trade");
            Logger.Info($"[Scalping Assistant Bot] Avg Win:         {avgWin:F2} points");
            Logger.Info($"[Scalping Assistant Bot] Avg Loss:        {avgLoss:F2} points");
            Logger.Info($"[Scalping Assistant Bot] Profit Factor:   {profitFactor:F2}");
            Logger.Info($"[Scalping Assistant Bot] ═══════════════════════════════════════\n");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 SCALPING ASSIST BOT STATUS:");
            Console.WriteLine($"   Running:          {IsRunning}");
            Console.WriteLine($"   Symbol:           {Symbol}");
            Console.WriteLine($"   Platform:         {Platform}");
            Console.WriteLine($"   Mode:             {Mode}");
            Console.WriteLine($"   Monitor Interval: {MonitorIntervalMs}ms");

            // ✅ NEW: Hotkey Status
            Console.WriteLine($"\n🎮 HOTKEY STATUS:");
            Console.WriteLine($"   Enabled:          {(EnableHotkey ? "YES ✅" : "NO")}");
            if (EnableHotkey)
            {
                Console.WriteLine($"   Current Volume:   {_currentVolume}");
                Console.WriteLine($"   Order Type:       {DefaultOrderType}");
            }

            Console.WriteLine($"\n📊 MODE CONFIGURATION:");
            switch (Mode)
            {
                case TrailingMode.Fixed:
                    Console.WriteLine($"   Take Profit:      {TakeProfitPoints} points");
                    break;
                case TrailingMode.Trailing:
                    Console.WriteLine($"   Trailing Distance: {TrailingDistance} points");
                    Console.WriteLine($"   Trailing Step:     {TrailingStep} points");
                    break;
                case TrailingMode.Hybrid:
                    Console.WriteLine($"   Initial TP:        {TakeProfitPoints} points");
                    Console.WriteLine($"   Trailing Trigger:  {HybridTrigger} points");
                    Console.WriteLine($"   Trailing Distance: {TrailingDistance} points");
                    Console.WriteLine($"   Trailing Step:     {TrailingStep} points");
                    break;
            }

            Console.WriteLine($"\n📊 CURRENT STATE:");
            Console.WriteLine($"   Has Position:     {(_currentDeal != null ? "YES ✅" : "NO")}");
            Console.WriteLine($"   TP Placed:        {(_tpOrderPlaced ? "YES ✅" : "NO")}");
            Console.WriteLine($"   Trailing Active:  {(_trailingActivated ? "YES ✅" : "NO")}");

            if (_currentDeal != null)
            {
                Console.WriteLine($"   Entry Direction:  {_entryDirection}");
                Console.WriteLine($"   Entry Price:      {_entryPrice:F2}");
                Console.WriteLine($"   Current TP:       {_currentTPPrice:F2}");
                Console.WriteLine($"   Entry Volume:     {_entryVolume}");

                if (_entryDirection == "LONG")
                {
                    Console.WriteLine($"   Highest Price:    {_highestPrice:F2}");
                    var unrealized = _highestPrice - _entryPrice;
                    Console.WriteLine($"   Unrealized P&L:   {unrealized:+0.00;-0.00} points");
                }
                else if (_entryDirection == "SHORT")
                {
                    Console.WriteLine($"   Lowest Price:     {_lowestPrice:F2}");
                    var unrealized = _entryPrice - _lowestPrice;
                    Console.WriteLine($"   Unrealized P&L:   {unrealized:+0.00;-0.00} points");
                }

                Console.WriteLine($"   Max Profit:       {_maxProfit:F2} points");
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

        public static TrailingMode ParseTrailingMode(string modeStr)
        {
            return modeStr.ToLower() switch
            {
                "fixed" => TrailingMode.Fixed,
                "trailing" => TrailingMode.Trailing,
                "hybrid" => TrailingMode.Hybrid,
                _ => TrailingMode.Trailing
            };
        }

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        public void LoadConfiguration(string configName = "ScalpingAssistBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[Scalping Assistant Bot] ⚠️  Config not found, using defaults");
                return;
            }

            Logger.Info($"[Scalping Assistant Bot] 📥 Loading configuration from {configName}.json...");

            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);

            // Mode configuration
            var modeStr = config.GetString("mode", "trailing");
            Mode = ParseTrailingMode(modeStr);

            // Fixed TP settings
            TakeProfitPoints = config.GetDecimal("takeProfitPoints", TakeProfitPoints);

            // Trailing settings
            TrailingDistance = config.GetDecimal("trailingDistance", TrailingDistance);
            TrailingStep = config.GetDecimal("trailingStep", TrailingStep);

            // Hybrid settings
            HybridTrigger = config.GetDecimal("hybridTrigger", HybridTrigger);

            // Monitoring
            MonitorIntervalMs = config.GetInt("monitorIntervalMs", MonitorIntervalMs);

            // ✅ NEW: Hotkey settings
            EnableHotkey = config.GetBool("enableHotkey", EnableHotkey);
            DefaultVolume = config.GetInt("defaultVolume", DefaultVolume);
            DefaultOrderType = config.GetString("defaultOrderType", DefaultOrderType);

            Platform = ParseTradingPlatform(_platformStr);
            _currentVolume = DefaultVolume;

            Logger.Success($"[Scalping Assistant Bot] ✅ Configuration loaded successfully!\n");
        }

        // ═══════════════════════════════════════════════════════
        // TICK DATA - For real-time price updates
        // ═══════════════════════════════════════════════════════

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);

            // ✅ NEW: Update last tick price for hotkey orders
            if (tick != null && tick.matchPrice > 0)
            {
                _lastTickPrice = tick.matchPrice;
            }

            // Update current price for trailing calculations
            if (tick != null && tick.matchPrice > 0 && _tpOrderPlaced)
            {
                // Can use tick.matchPrice for more accurate trailing
                // Currently using position's BreakEvenPrice in UpdateTrailingStopAsync
            }
        }
    }
}
