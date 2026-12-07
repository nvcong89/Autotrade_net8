using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AutoTrade.Models;
using AutoTrade.Clients;
using AutoTrade.Utils;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Momentum Scalping Bot
    /// 
    /// CHIẾN THUẬT:
    /// 1. Bắt momentum ngắn hạn (3-10 giây)
    /// 2. Entry nhanh khi phát hiện spike
    /// 3. Exit ngay khi đạt target (0.7-1.0 point)
    /// 4. Time-based exit nếu không đạt target (30s)
    /// 
    /// ENTRY CONDITIONS:
    /// - Imbalance spike (> 0.4)
    /// - Volume surge (> 200% average)
    /// - Price velocity (> 0.1 point/s)
    /// - Upticks/Downticks streak (>= 4/5)
    /// - Wall breakout
    /// - Bid/Ask pressure extreme
    /// 
    /// EXIT CONDITIONS:
    /// - Target profit (0.7-1.0 point)
    /// - Stop loss (0.7 point)
    /// - Time exit (30 seconds)
    /// - Momentum reversal
    /// </summary>
    public class MomentumScalpingBot : TradingBot
    {
        public string botName = "MomentumScalpingBot";
        public bool enableSound = false;
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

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

        // Strategy Parameters
        public decimal TargetProfit { get; set; } = 1.0m;
        public decimal StopLoss { get; set; } = 0.7m;
        public int MaxHoldTimeSeconds { get; set; } = 30;
        public int TradeCooldownSeconds { get; set; } = 2;

        // Momentum Detection
        public decimal ImbalanceSpikeThreshold { get; set; } = 0.4m;
        public decimal VolumeSurgeMultiplier { get; set; } = 2.0m;
        public decimal MinPriceVelocity { get; set; } = 0.1m;
        public int MinUptickStreak { get; set; } = 4;
        public int MinDowntickStreak { get; set; } = 4;
        public int TickStreakWindow { get; set; } = 5;
        public decimal BidAskPressureThreshold { get; set; } = 0.7m;

        // Quality Filters
        public decimal MaxSpread { get; set; } = 0.15m;
        public int MinTicksPerWindow { get; set; } = 3;
        public int MinQualityScore { get; set; } = 60;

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

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private DateTime _lastTradeTime = DateTime.MinValue;
        private DateTime _positionEntryTime = DateTime.MinValue;

        private decimal _entryPrice = 0;
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _breakevenPrice = 0;

        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;

        // Data history
        private List<TickData> _tickHistory = new();
        private const int MAX_TICK_HISTORY = 200;
        private List<decimal> _imbalanceHistory = new();
        private const int MAX_IMBALANCE_HISTORY = 100;
        private List<TopPriceData> _topPriceHistory = new();
        private const int MAX_TOPPRICE_HISTORY = 50;

        // Momentum tracking
        private decimal _lastImbalance = 0;
        private long _lastVolume = 0;
        private decimal _lastPriceVelocity = 0;

        // Statistics
        private int _totalSignals = 0;
        private int _filteredSignals = 0;
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;
        private int _imbalanceSpikes = 0;
        private int _volumeSpikes = 0;
        private int _wallBreakouts = 0;

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public MomentumScalpingBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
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

            Platform = ParseTradingPlatform(_platformStr);
            Direction = ParseTradingDirection(DirectionStr);

            Logger.Success($"[MOMENTUM BOT] ═══════════════════════════════════════");
            Logger.Success($"[MOMENTUM BOT] Momentum Scalping Bot");
            Logger.Success($"[MOMENTUM BOT] ═══════════════════════════════════════");
            Logger.Info($"[MOMENTUM BOT] Platform: {Platform}");
            Logger.Info($"[MOMENTUM BOT] Symbol: {Symbol}");
            Logger.Info($"[MOMENTUM BOT] Volume: {Volume} HĐ");
            Logger.Info($"[MOMENTUM BOT] Max Open: {MaxOpenPositions} HĐ");
            Logger.Info($"[MOMENTUM BOT] Direction: {GetDirectionDisplayString()}");
            Logger.Success($"[MOMENTUM BOT] ═══════════════════════════════════════");
            Logger.Info($"[MOMENTUM BOT] Target Profit: {TargetProfit} points");
            Logger.Info($"[MOMENTUM BOT] Stop Loss: {StopLoss} points");
            Logger.Info($"[MOMENTUM BOT] Max Hold: {MaxHoldTimeSeconds}s");
            Logger.Info($"[MOMENTUM BOT] Imbalance Spike: > {ImbalanceSpikeThreshold}");
            Logger.Info($"[MOMENTUM BOT] Volume Surge: > {VolumeSurgeMultiplier}x");
            Logger.Info($"[MOMENTUM BOT] Price Velocity: > {MinPriceVelocity} pt/s");
            Logger.Info($"[MOMENTUM BOT] Tick Streak: >= {MinUptickStreak}/{TickStreakWindow}");
            Logger.Success($"[MOMENTUM BOT] ═══════════════════════════════════════\n");

            ValidatePlatform();
            RestoreExistingPositions().Wait();
        }

        protected override void OnStop()
        {
            base.OnStop();
            Logger.Warning($"[MOMENTUM BOT] ⏹️  Bot stopped");
            DisplayStatistics();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING
        // ═══════════════════════════════════════════════════════

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);

            if (!IsRunning || tick == null) return;

            // Update tick history
            _tickHistory.Add(tick);
            if (_tickHistory.Count > MAX_TICK_HISTORY)
                _tickHistory.RemoveAt(0);

            // Track volume
            _lastVolume = tick.matchVolume;

            // Check exit if has position
            if (_hasLongPosition || _hasShortPosition)
            {
                CheckExitConditions(tick);
            }
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            if (!IsRunning || topPrice == null) return;

            _latestTopPrice = topPrice;

            // Update histories
            _imbalanceHistory.Add(topPrice.OrderBookImbalance);
            if (_imbalanceHistory.Count > MAX_IMBALANCE_HISTORY)
                _imbalanceHistory.RemoveAt(0);

            _topPriceHistory.Add(topPrice);
            if (_topPriceHistory.Count > MAX_TOPPRICE_HISTORY)
                _topPriceHistory.RemoveAt(0);

            _lastImbalance = topPrice.OrderBookImbalance;

            // Check entry if no position
            if (!_hasLongPosition && !_hasShortPosition)
            {
                CheckEntryConditionsAsync();
            }
        }

        protected override void OnStockInfo(StockInfoData stockInfo)
        {
            if (!IsRunning || stockInfo == null) return;
            _latestStockInfo = stockInfo;
        }

        // ═══════════════════════════════════════════════════════
        // ENTRY LOGIC
        // ═══════════════════════════════════════════════════════

        private async Task CheckEntryConditionsAsync()
        {
            // Time filter
            if (!IsWithinTradingHours()) return;
            if (IsNearMarketClose()) return;

            // Cooldown
            if ((DateTime.Now - _lastTradeTime).TotalSeconds < TradeCooldownSeconds)
                return;

            // Need enough data
            if (_tickHistory.Count < 20 || _imbalanceHistory.Count < 30)
                return;

            // Pre-filters
            if (!PassPreFilters())
                return;

            // Analyze momentum
            var signal = AnalyzeMomentum();

            if (signal != null)
            {
                _totalSignals++;

                if (await ValidateSignal(signal))
                {
                    ExecuteEntry(signal);
                }
                else
                {
                    _filteredSignals++;
                }
            }
        }

        private bool PassPreFilters()
        {
            // 1. Spread check
            if (_latestTopPrice == null || _latestTopPrice.Spread > MaxSpread)
            {
                Logger.Debug($"[MOMENTUM BOT] ❌ Spread too wide: {_latestTopPrice?.Spread:F2}");
                return false;
            }

            // 2. Activity check
            var ticksIn10Sec = TechnicalIndicators.CountRecentTicks(_tickHistory, 10);
            if (ticksIn10Sec < MinTicksPerWindow)
            {
                Logger.Debug($"[MOMENTUM BOT] ❌ Low activity: {ticksIn10Sec} ticks/10s");
                return false;
            }

            // 3. Quality check
            if (_latestTopPrice.DepthQualityScore < MinQualityScore)
            {
                Logger.Debug($"[MOMENTUM BOT] ❌ Low quality: {_latestTopPrice.DepthQualityScore:F0}");
                return false;
            }

            return true;
        }

        private string? AnalyzeMomentum()
        {
            var buyScore = 0;
            var sellScore = 0;

            // ═══════════════════════════════════════════════════════
            // 1. IMBALANCE SPIKE (Weight: 25%)
            // ═══════════════════════════════════════════════════════
            var currentImbalance = _imbalanceHistory[_imbalanceHistory.Count - 1];
            var avgImbalance = TechnicalIndicators.CalculateAverageImbalance(_imbalanceHistory, 30);
            var imbalanceSpike = Math.Abs(currentImbalance - avgImbalance);

            if (imbalanceSpike > 0.3m)
            {
                if (currentImbalance > ImbalanceSpikeThreshold)
                {
                    buyScore += 25;
                    _imbalanceSpikes++;
                    Logger.Debug($"[MOMENTUM BOT] ✅ BUY imbalance spike: {currentImbalance:F4}");
                }
                else if (currentImbalance < -ImbalanceSpikeThreshold)
                {
                    sellScore += 25;
                    _imbalanceSpikes++;
                    Logger.Debug($"[MOMENTUM BOT] ✅ SELL imbalance spike: {currentImbalance:F4}");
                }
            }

            // ═══════════════════════════════════════════════════════
            // 2. VOLUME SURGE (Weight: 20%)
            // ═══════════════════════════════════════════════════════
            var avgVolume = TechnicalIndicators.CalculateAverageVolume(_tickHistory, 20);
            var isVolumeSurge = TechnicalIndicators.IsVolumeSurge(_tickHistory, 20, VolumeSurgeMultiplier);

            if (isVolumeSurge)
            {
                _volumeSpikes++;

                // Determine direction from price movement
                if (_tickHistory.Count >= 2)
                {
                    var lastPrice = _tickHistory[_tickHistory.Count - 1].matchPrice;
                    var prevPrice = _tickHistory[_tickHistory.Count - 2].matchPrice;

                    if (lastPrice > prevPrice)
                    {
                        buyScore += 20;
                        Logger.Debug($"[MOMENTUM BOT] ✅ BUY volume surge: {_lastVolume} > {avgVolume * VolumeSurgeMultiplier:F0}");
                    }
                    else if (lastPrice < prevPrice)
                    {
                        sellScore += 20;
                        Logger.Debug($"[MOMENTUM BOT] ✅ SELL volume surge: {_lastVolume} > {avgVolume * VolumeSurgeMultiplier:F0}");
                    }
                }
            }

            // ═══════════════════════════════════════════════════════
            // 3. PRICE VELOCITY (Weight: 20%)
            // ═══════════════════════════════════════════════════════
            var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(_tickHistory, 5);
            _lastPriceVelocity = priceVelocity;

            if (Math.Abs(priceVelocity) > MinPriceVelocity)
            {
                if (priceVelocity > 0)
                {
                    buyScore += 20;
                    Logger.Debug($"[MOMENTUM BOT] ✅ BUY velocity: {priceVelocity:F3} pt/s");
                }
                else
                {
                    sellScore += 20;
                    Logger.Debug($"[MOMENTUM BOT] ✅ SELL velocity: {priceVelocity:F3} pt/s");
                }
            }

            // ═══════════════════════════════════════════════════════
            // 4. TICK STREAK (Weight: 15%)
            // ═══════════════════════════════════════════════════════
            var upticks = TechnicalIndicators.CountUpticks(_tickHistory, TickStreakWindow);
            var downticks = TechnicalIndicators.CountDownticks(_tickHistory, TickStreakWindow);

            if (upticks >= MinUptickStreak)
            {
                buyScore += 15;
                Logger.Debug($"[MOMENTUM BOT] ✅ Uptick streak: {upticks}/{TickStreakWindow}");
            }
            else if (downticks >= MinDowntickStreak)
            {
                sellScore += 15;
                Logger.Debug($"[MOMENTUM BOT] ✅ Downtick streak: {downticks}/{TickStreakWindow}");
            }

            // ═══════════════════════════════════════════════════════
            // 5. BID/ASK PRESSURE (Weight: 10%)
            // ═══════════════════════════════════════════════════════
            var bidAskPressure = TechnicalIndicators.CalculateBidAskPressure(_latestTopPrice);

            if (bidAskPressure > BidAskPressureThreshold)
            {
                buyScore += 10;
                Logger.Debug($"[MOMENTUM BOT] ✅ BUY pressure: {bidAskPressure:F2}");
            }
            else if (bidAskPressure < (1 - BidAskPressureThreshold))
            {
                sellScore += 10;
                Logger.Debug($"[MOMENTUM BOT] ✅ SELL pressure: {bidAskPressure:F2}");
            }

            // ═══════════════════════════════════════════════════════
            // 6. WALL BREAKOUT (Weight: 10%)
            // ═══════════════════════════════════════════════════════
            if (_tickHistory.Count >= 2 && _latestTopPrice != null)
            {
                var currentPrice = _tickHistory[_tickHistory.Count - 1].matchPrice;
                var prevPrice = _tickHistory[_tickHistory.Count - 2].matchPrice;

                // Ask wall broken (bullish)
                if (_latestTopPrice.HasAskWall && currentPrice >= _latestTopPrice.BestAskPrice && prevPrice < _latestTopPrice.BestAskPrice)
                {
                    buyScore += 10;
                    _wallBreakouts++;
                    Logger.Debug($"[MOMENTUM BOT] ✅ Ask wall broken - BULLISH");
                }
                // Bid wall broken (bearish)
                else if (_latestTopPrice.HasBidWall && currentPrice <= _latestTopPrice.BestBidPrice && prevPrice > _latestTopPrice.BestBidPrice)
                {
                    sellScore += 10;
                    _wallBreakouts++;
                    Logger.Debug($"[MOMENTUM BOT] ✅ Bid wall broken - BEARISH");
                }
            }

            // ═══════════════════════════════════════════════════════
            // DECISION (Need >= 50/100 for momentum)
            // ═══════════════════════════════════════════════════════
            var minScore = 50;

            if (buyScore >= minScore && buyScore > sellScore)
            {
                if (!IsLongAllowed())
                {
                    Logger.Debug($"[MOMENTUM BOT] ❌ LONG ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[MOMENTUM BOT] 🟢 STRONG BUY MOMENTUM: Score={buyScore}/100");
                return "LONG";
            }
            else if (sellScore >= minScore && sellScore > buyScore)
            {
                if (!IsShortAllowed())
                {
                    Logger.Debug($"[MOMENTUM BOT] ❌ SHORT ignored - Direction: {GetDirectionDisplayString()}");
                    return null;
                }

                Logger.Info($"[MOMENTUM BOT] 🔴 STRONG SELL MOMENTUM: Score={sellScore}/100");
                return "SHORT";
            }

            return null;
        }

        private async Task<bool> ValidateSignal(string direction)
        {
            var currentPrice = _tickHistory[_tickHistory.Count - 1].matchPrice;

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
                        Logger.Warning($"[MOMENTUM BOT] ❌ Not enough buying power for LONG");
                        return false;
                    }
                    else if (direction == "SHORT" && buyingPower.QmaxShort < Volume)
                    {
                        Logger.Warning($"[MOMENTUM BOT] ❌ Not enough buying power for SHORT");
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Error checking buying power: {ex.Message}");
            }

            // 2. Check position limits
            await GetCurrentDealAsync(_platformStr);

            int currentOpenQty = 0;
            if (_platformStr.ToLower() == "dnse" && _currentDeal_DNSE != null)
                currentOpenQty = _currentDeal_DNSE.OpenQuantity;
            else if (_platformStr.ToLower() == "entrade" && _currentDeal_Entrade != null)
                currentOpenQty = _currentDeal_Entrade.OpenQuantity;

            if (currentOpenQty + Volume > MaxOpenPositions)
            {
                Logger.Warning($"[MOMENTUM BOT] ❌ Would exceed max positions");
                return false;
            }

            // 3. Confirm momentum still strong
            var recentVelocity = TechnicalIndicators.CalculatePriceVelocity(_tickHistory, 3);

            if (direction == "LONG" && recentVelocity < 0)
            {
                Logger.Info($"[MOMENTUM BOT] ❌ Momentum weakened for LONG");
                return false;
            }
            else if (direction == "SHORT" && recentVelocity > 0)
            {
                Logger.Info($"[MOMENTUM BOT] ❌ Momentum weakened for SHORT");
                return false;
            }

            Logger.Success($"[MOMENTUM BOT] ✅ Signal validated for {direction}");
            return true;
        }

        private async void ExecuteEntry(string side)
        {
            Logger.Success($"[MOMENTUM BOT] ╔═══════════════════════════════════════╗");
            Logger.Success($"[MOMENTUM BOT] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[MOMENTUM BOT] ╚═══════════════════════════════════════╝");

            var currentPrice = _tickHistory[_tickHistory.Count - 1].matchPrice;

            // Aggressive entry at market price
            if (side == "LONG")
            {
                _entryPrice = _latestTopPrice?.BestAskPrice ?? currentPrice;
                _targetPrice = _entryPrice + TargetProfit + _tradingFee;
                _stopLossPrice = _entryPrice - StopLoss - _tradingFee;
            }
            else
            {
                _entryPrice = _latestTopPrice?.BestBidPrice ?? currentPrice;
                _targetPrice = _entryPrice - TargetProfit;
                _stopLossPrice = _entryPrice + StopLoss;
            }

            Logger.Info($"[MOMENTUM BOT] 📊 ENTRY DETAILS:");
            Logger.Info($"[MOMENTUM BOT]    Entry: {_entryPrice:F2}");
            Logger.Info($"[MOMENTUM BOT]    Target: {_targetPrice:F2} ({(side == "LONG" ? "+" : "-")}{TargetProfit:F1} pts)");
            Logger.Info($"[MOMENTUM BOT]    Stop: {_stopLossPrice:F2} ({(side == "LONG" ? "-" : "+")}{StopLoss:F1} pts)");
            Logger.Info($"[MOMENTUM BOT]    Imbalance: {_lastImbalance:F4}");
            Logger.Info($"[MOMENTUM BOT]    Velocity: {_lastPriceVelocity:F3} pt/s");
            Logger.Info($"[MOMENTUM BOT]    Volume: {_lastVolume}");

            _soundManager.PlaySound("open_deal");

            // Place aggressive order
            bool success = await PlaceOrderAsync(side, _entryPrice);

            if (success)
            {
                if (side == "LONG")
                    _hasLongPosition = true;
                else
                    _hasShortPosition = true;

                _positionEntryTime = DateTime.Now;
                _lastTradeTime = DateTime.Now;

                Logger.Success($"[MOMENTUM BOT] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");
                await GetCurrentDealAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[MOMENTUM BOT] ❌ FAILED TO OPEN POSITION");
                _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // EXIT LOGIC
        // ═══════════════════════════════════════════════════════

        private void CheckExitConditions(TickData tick)
        {
            var currentPrice = tick.matchPrice;
            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            // Force close near market end
            if (IsNearMarketClose())
            {
                Logger.Warning($"[MOMENTUM BOT] ⏰ FORCE CLOSE - Near market close");
                var side = _hasLongPosition ? "LONG" : "SHORT";
                var pnl = _hasLongPosition ?
                    currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : _entryPrice) :
                    (_breakevenPrice != 0 ? _breakevenPrice : _entryPrice) - currentPrice;
                ClosePosition("Market Close", currentPrice, pnl, side);
                return;
            }

            // === LONG POSITION ===
            if (_hasLongPosition)
            {
                var currentPnL = currentPrice - (_breakevenPrice != 0 ? _breakevenPrice : _entryPrice);

                // 1. Target profit
                if (currentPrice >= _targetPrice)
                {
                    Logger.Success($"[MOMENTUM BOT] 🎯 TARGET REACHED");
                    ClosePosition("Target Profit", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 2. Stop loss
                if (currentPrice <= _stopLossPrice)
                {
                    Logger.Warning($"[MOMENTUM BOT] 🛑 STOP LOSS HIT");
                    ClosePosition("Stop Loss", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 3. Time exit (quick exit for momentum)
                if (holdTime > MaxHoldTimeSeconds)
                {
                    Logger.Warning($"[MOMENTUM BOT] ⏰ TIME EXIT: {holdTime:F0}s");
                    ClosePosition("Time Exit", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 4. Momentum reversal
                var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(_tickHistory, 3);
                if (priceVelocity < -MinPriceVelocity)
                {
                    Logger.Warning($"[MOMENTUM BOT] 🔄 MOMENTUM REVERSAL: {priceVelocity:F3}");
                    ClosePosition("Momentum Reversal", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 5. Imbalance reversal
                if (_imbalanceHistory.Count > 0)
                {
                    var currentImbalance = _imbalanceHistory[_imbalanceHistory.Count - 1];
                    if (currentImbalance < -ImbalanceSpikeThreshold)
                    {
                        Logger.Warning($"[MOMENTUM BOT] 🔄 IMBALANCE REVERSAL: {currentImbalance:F4}");
                        ClosePosition("Imbalance Reversal", currentPrice, currentPnL, "LONG");
                        return;
                    }
                }

                // Log status every 5 seconds
                if ((int)holdTime % 5 == 0 && holdTime > 0)
                {
                    Logger.Info($"[MOMENTUM BOT] 📊 LONG | Price: {currentPrice:F2} | " +
                              $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s");
                }
            }

            // === SHORT POSITION ===
            if (_hasShortPosition)
            {
                var currentPnL = (_breakevenPrice != 0 ? _breakevenPrice : _entryPrice) - currentPrice;

                // 1. Target profit
                if (currentPrice <= _targetPrice)
                {
                    Logger.Success($"[MOMENTUM BOT] 🎯 TARGET REACHED");
                    ClosePosition("Target Profit", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 2. Stop loss
                if (currentPrice >= _stopLossPrice)
                {
                    Logger.Warning($"[MOMENTUM BOT] 🛑 STOP LOSS HIT");
                    ClosePosition("Stop Loss", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 3. Time exit
                if (holdTime > MaxHoldTimeSeconds)
                {
                    Logger.Warning($"[MOMENTUM BOT] ⏰ TIME EXIT: {holdTime:F0}s");
                    ClosePosition("Time Exit", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 4. Momentum reversal
                var priceVelocity = TechnicalIndicators.CalculatePriceVelocity(_tickHistory, 3);
                if (priceVelocity > MinPriceVelocity)
                {
                    Logger.Warning($"[MOMENTUM BOT] 🔄 MOMENTUM REVERSAL: {priceVelocity:F3}");
                    ClosePosition("Momentum Reversal", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 5. Imbalance reversal
                if (_imbalanceHistory.Count > 0)
                {
                    var currentImbalance = _imbalanceHistory[_imbalanceHistory.Count - 1];
                    if (currentImbalance > ImbalanceSpikeThreshold)
                    {
                        Logger.Warning($"[MOMENTUM BOT] 🔄 IMBALANCE REVERSAL: {currentImbalance:F4}");
                        ClosePosition("Imbalance Reversal", currentPrice, currentPnL, "SHORT");
                        return;
                    }
                }

                // Log status every 5 seconds
                if ((int)holdTime % 5 == 0 && holdTime > 0)
                {
                    Logger.Info($"[MOMENTUM BOT] 📊 SHORT | Price: {currentPrice:F2} | " +
                              $"PnL: {currentPnL:+0.00;-0.00} | Hold: {holdTime:F0}s");
                }
            }
        }

        private async void ClosePosition(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[MOMENTUM BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[MOMENTUM BOT] ║   *** {reason} - WIN ***          ║");
                _winTrades++;
            }
            else
            {
                Logger.Warning($"[MOMENTUM BOT] ║   *** {reason} - LOSS ***         ║");
                _lossTrades++;
            }

            Logger.Info($"[MOMENTUM BOT] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[MOMENTUM BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[MOMENTUM BOT]    Entry: {_entryPrice:F2}");
            Logger.Info($"[MOMENTUM BOT]    Exit: {exitPrice:F2}");
            Logger.Info($"[MOMENTUM BOT]    PnL: {pnl:+0.00;-0.00} points");
            Logger.Info($"[MOMENTUM BOT]    Hold: {holdTime:F1}s");

            _soundManager.PlaySound("close_deal");

            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            bool success = await PlaceOrderAsync(closeSide, exitPrice);

            if (success)
            {
                _hasLongPosition = false;
                _hasShortPosition = false;
                _totalTrades++;
                _totalProfit += pnl;

                DisplayStatistics();
                await GetCurrentDealAsync(_platformStr);
            }
            else
            {
                Logger.Error($"[MOMENTUM BOT] ❌ FAILED TO CLOSE");
                _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT (Similar to previous bots)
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

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[MOMENTUM BOT] 🔍 Checking existing positions...");

                if (Platform == TradingPlatform.DNSE || Platform == TradingPlatform.Both)
                    await CheckAndRestoreDNSE();

                if (Platform == TradingPlatform.Entrade || Platform == TradingPlatform.Both)
                    await CheckAndRestoreEntrade();

                if (!_hasLongPosition && !_hasShortPosition)
                    Logger.Success($"[MOMENTUM BOT] ✅ No existing positions");
                else
                    Logger.Success($"\n[MOMENTUM BOT] ✅ Positions restored");
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Error restoring: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreDNSE()
        {
            try
            {
                _currentDeal_DNSE = await _dnseClient?.GetActiveDealAsync();

                if (_currentDeal_DNSE != null)
                {
                    Logger.Warning($"\n[MOMENTUM BOT] ⚠️  FOUND POSITION ON DNSE");

                    if (_currentDeal_DNSE.Side == "NB")
                        await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    else if (_currentDeal_DNSE.Side == "NS")
                        await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Error checking DNSE: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreEntrade()
        {
            try
            {
                _currentDeal_Entrade = await _entradeClient?.GetActiveDealAsync(
                    _entradeClient.InvestorAccountId.ToString(), is_demo);

                if (_currentDeal_Entrade != null)
                {
                    Logger.Warning($"\n[MOMENTUM BOT] ⚠️  FOUND POSITION ON ENTRADE");

                    if (_currentDeal_Entrade.Side == "NB")
                        await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    else if (_currentDeal_Entrade.Side == "NS")
                        await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Error checking Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            if (!IsLongAllowed())
            {
                Logger.Warning($"[MOMENTUM BOT] ⚠️  LONG position detected but LONG disabled!");
            }

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + TargetProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[MOMENTUM BOT] ✅ LONG restored from {platform}!");
            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            if (!IsShortAllowed())
            {
                Logger.Warning($"[MOMENTUM BOT] ⚠️  SHORT position detected but SHORT disabled!");
            }

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - TargetProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[MOMENTUM BOT] ✅ SHORT restored from {platform}!");
            await Task.CompletedTask;
        }

        private async Task<bool> PlaceOrderAsync(string side, decimal price)
        {
            try
            {
                switch (Platform)
                {
                    case TradingPlatform.DNSE:
                        return await PlaceOrderDNSE(side, price);
                    case TradingPlatform.Entrade:
                        return await PlaceOrderEntrade(side, price);
                    case TradingPlatform.Both:
                        var d = await PlaceOrderDNSE(side, price);
                        var e = await PlaceOrderEntrade(side, price);
                        return d && e;
                    default:
                        return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Order error: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price)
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
                    Logger.Success($"[MOMENTUM BOT] ✅ DNSE order placed");
                    _currentDeal_DNSE = result;
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ DNSE error: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price)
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
                    Logger.Success($"[MOMENTUM BOT] ✅ Entrade order placed");
                    _currentDeal_Entrade = result;
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Entrade error: {ex.Message}");
                return false;
            }
        }

        private async Task GetCurrentDealAsync(string platform)
        {
            try
            {
                if (platform.ToLower() == "dnse" && _dnseClient != null)
                {
                    var deal = await _dnseClient.GetActiveDealAsync();
                    if (deal != null)
                    {
                        _currentDeal_DNSE = deal;
                        _breakevenPrice = deal.BreakEvenPrice;
                        _hasLongPosition = deal.Side == "NB";
                        _hasShortPosition = deal.Side == "NS";
                    }
                    else
                    {
                        _currentDeal_DNSE = null;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _breakevenPrice = 0;
                    }
                }
                else if (platform.ToLower() == "entrade" && _entradeClient != null)
                {
                    var deal = await _entradeClient.GetActiveDealAsync(
                        _entradeClient.InvestorAccountId.ToString(), is_demo);

                    if (deal != null)
                    {
                        _currentDeal_Entrade = deal;
                        _breakevenPrice = deal.BreakEvenPrice;
                        _hasLongPosition = deal.Side == "NB";
                        _hasShortPosition = deal.Side == "NS";
                    }
                    else
                    {
                        _currentDeal_Entrade = null;
                        _hasLongPosition = false;
                        _hasShortPosition = false;
                        _breakevenPrice = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MOMENTUM BOT] ❌ Error getting deal: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;
            var signalQuality = _totalSignals > 0 ? ((_totalSignals - _filteredSignals) * 100.0m / _totalSignals) : 0;

            Logger.Info($"[MOMENTUM BOT] ═══════════════════════════════════════");
            Logger.Info($"[MOMENTUM BOT] 📊 STATISTICS");
            Logger.Info($"[MOMENTUM BOT] ═══════════════════════════════════════");
            Logger.Info($"[MOMENTUM BOT] Total Signals: {_totalSignals}");
            Logger.Info($"[MOMENTUM BOT] Filtered: {_filteredSignals}");
            Logger.Info($"[MOMENTUM BOT] Signal Quality: {signalQuality:F1}%");
            Logger.Info($"[MOMENTUM BOT] Imbalance Spikes: {_imbalanceSpikes}");
            Logger.Info($"[MOMENTUM BOT] Volume Spikes: {_volumeSpikes}");
            Logger.Info($"[MOMENTUM BOT] Wall Breakouts: {_wallBreakouts}");
            Logger.Info($"[MOMENTUM BOT] Total Trades: {_totalTrades}");
            Logger.Info($"[MOMENTUM BOT] Win: {_winTrades} | Loss: {_lossTrades}");
            Logger.Info($"[MOMENTUM BOT] Win Rate: {winRate:F2}%");
            Logger.Info($"[MOMENTUM BOT] Total Profit: {_totalProfit:N2} points");
            Logger.Info($"[MOMENTUM BOT] ═══════════════════════════════════════");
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
                    return false;
            }

            if (ExcludedHours.Length > 0 && ExcludedHours.Contains(now.Hour))
                return false;

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime) ||
                !TimeSpan.TryParse(TradingEndTime, out var endTime))
                return true;

            var currentTime = now.TimeOfDay;
            return currentTime >= startTime && currentTime <= endTime;
        }

        private bool IsNearMarketClose()
        {
            if (!EnableTimeFilter) return false;

            var now = DateTime.Now;
            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
                return false;

            var currentTime = now.TimeOfDay;
            var closeTime = endTime.Subtract(TimeSpan.FromMinutes(CloseBeforeEndMinutes));

            return currentTime >= closeTime && currentTime < endTime;
        }

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        public void LoadConfiguration(string configName = "MomentumScalpingBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[MOMENTUM BOT] ⚠️  Config not found, using defaults");
                return;
            }

            Logger.Info($"[MOMENTUM BOT] 📥 Loading configuration...");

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

            // Strategy parameters
            TargetProfit = config.GetDecimal("targetProfit", TargetProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            MaxHoldTimeSeconds = config.GetInt("maxHoldTimeSeconds", MaxHoldTimeSeconds);
            TradeCooldownSeconds = config.GetInt("tradeCooldownSeconds", TradeCooldownSeconds);

            // Momentum detection
            ImbalanceSpikeThreshold = config.GetDecimal("imbalanceSpikeThreshold", ImbalanceSpikeThreshold);
            VolumeSurgeMultiplier = config.GetDecimal("volumeSurgeMultiplier", VolumeSurgeMultiplier);
            MinPriceVelocity = config.GetDecimal("minPriceVelocity", MinPriceVelocity);
            MinUptickStreak = config.GetInt("minUptickStreak", MinUptickStreak);
            MinDowntickStreak = config.GetInt("minDowntickStreak", MinDowntickStreak);
            TickStreakWindow = config.GetInt("tickStreakWindow", TickStreakWindow);
            BidAskPressureThreshold = config.GetDecimal("bidAskPressureThreshold", BidAskPressureThreshold);

            // Quality filters
            MaxSpread = config.GetDecimal("maxSpread", MaxSpread);
            MinTicksPerWindow = config.GetInt("minTicksPerWindow", MinTicksPerWindow);
            MinQualityScore = config.GetInt("minQualityScore", MinQualityScore);

            // Time filter
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            // Parse enums
            Platform = MomentumScalpingBot.ParseTradingPlatform(_platformStr);
            Direction = ParseTradingDirection(DirectionStr);

            Logger.Success($"[MOMENTUM BOT] ✅ Configuration loaded!");
        }

        public void PrintStatus()
        {
            Console.WriteLine($"\n📊 MOMENTUM SCALPING BOT STATUS:");
            Console.WriteLine($"   Running: {IsRunning}");
            Console.WriteLine($"   Symbol: {Symbol}");
            Console.WriteLine($"   Platform: {Platform}");
            Console.WriteLine($"   Direction: {GetDirectionDisplayString()}");
            Console.WriteLine($"   Position: {(_hasLongPosition ? "LONG" : _hasShortPosition ? "SHORT" : "NONE")}");

            if (_hasLongPosition || _hasShortPosition)
            {
                Console.WriteLine($"\n📊 POSITION:");
                Console.WriteLine($"   Entry: {_entryPrice:F2}");
                Console.WriteLine($"   Target: {_targetPrice:F2}");
                Console.WriteLine($"   Stop: {_stopLossPrice:F2}");

                if (_tickHistory.Count > 0)
                {
                    var currentPrice = _tickHistory[_tickHistory.Count - 1].matchPrice;
                    var pnl = _hasLongPosition ? currentPrice - _entryPrice : _entryPrice - currentPrice;
                    Console.WriteLine($"   Current PnL: {pnl:+0.00;-0.00}");
                }
            }

            Console.WriteLine($"\n📊 MOMENTUM INDICATORS:");
            Console.WriteLine($"   Last Imbalance: {_lastImbalance:F4}");
            Console.WriteLine($"   Last Velocity: {_lastPriceVelocity:F3} pt/s");
            Console.WriteLine($"   Last Volume: {_lastVolume}");

            DisplayStatistics();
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
