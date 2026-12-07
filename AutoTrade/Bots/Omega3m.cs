using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AutoTrade.Models;
using AutoTrade.Clients;
using AutoTrade.Utils;
using Skender.Stock.Indicators;
using Quote = Skender.Stock.Indicators.Quote;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Omega3m Trading Bot - SuperTrend + TEMA + ADX + MFI Strategy
    /// 
    /// CHIẾN THUẬT:
    /// 1. SuperTrend (Factor=4, Period=35) - Xác định xu hướng chính
    /// 2. TEMA(60) - Triple Exponential Moving Average filter
    /// 3. ADX(14) >= 20 - Đo lường sức mạnh xu hướng
    /// 4. MFI(28) - Money Flow Index (25-75 range)
    /// 
    /// Timeframe: 3 minutes
    /// 
    /// LONG Entry:
    /// - TrendUp (SuperTrend bullish)
    /// - Low > TEMA(60)
    /// - ADX(14) >= 20
    /// - MFI(28) < 75
    /// 
    /// SHORT Entry:
    /// - TrendDown (SuperTrend bearish)
    /// - High < TEMA(60)
    /// - ADX(14) >= 20
    /// - MFI(28) > 25
    /// 
    /// EXIT: Trend reversal
    /// </summary>
    public class Omega3m : TradingBot
    {
        public string botName = "Omega3m";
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
            Entrade,
            Both
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        // ═══════════════════════════════════════════════════════
        // STRATEGY PARAMETERS - OMEGA 3M
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// SuperTrend Factor (multiplier for ATR)
        /// </summary>
        public decimal Factor { get; set; } = 4;

        /// <summary>
        /// ATR Period for SuperTrend
        /// </summary>
        public int ATRPeriod { get; set; } = 35;

        /// <summary>
        /// TEMA Period
        /// </summary>
        public int TEMAPeriod { get; set; } = 60;

        /// <summary>
        /// ADX Period
        /// </summary>
        public int ADXPeriod { get; set; } = 14;

        /// <summary>
        /// ADX Threshold (minimum strength)
        /// </summary>
        public decimal ADXThreshold { get; set; } = 20;

        /// <summary>
        /// MFI Period
        /// </summary>
        public int MFIPeriod { get; set; } = 28;

        /// <summary>
        /// MFI Upper Threshold
        /// </summary>
        public decimal MFI_Upper { get; set; } = 75;

        /// <summary>
        /// MFI Lower Threshold
        /// </summary>
        public decimal MFI_Lower { get; set; } = 25;

        /// <summary>
        /// Stop Loss (optional)
        /// </summary>
        public decimal StopLossPoints { get; set; } = 10;
        public decimal takeProfitPoints { get; set; } = 10;
        public bool UseStopLoss { get; set; } = true;
        public bool useTakeProfit { get; set; } = true;

        // ═══════════════════════════════════════════════════════
        // TIME FILTER CONFIGURATION
        // ═══════════════════════════════════════════════════════

        public bool EnableTimeFilter { get; set; } = true;
        public string TradingStartTime { get; set; } = "09:15";
        public string TradingEndTime { get; set; } = "14:20";
        public int[] ExcludedHours { get; set; } = Array.Empty<int>();
        public string[] ExcludedDays { get; set; } = Array.Empty<string>();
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
        private decimal _stopLossPrice = 0;
        private decimal _takeProfitPrice = 0;
        private decimal _currentPrice = 0;

        // Position Management
        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;
        private bool _positionRestored = false;

        // Signal tracking (ExRem logic)
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

        // Latest tick
        public TickData last_tick = new TickData();

        // SuperTrend state arrays
        private List<decimal> _trendUp = new List<decimal>();
        private List<decimal> _trendDown = new List<decimal>();
        private List<int> _trend = new List<int>();

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public Omega3m(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;

            // 3m timeframe
            //BarPeriodMinutes = 3;
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnStart()
        {
            base.OnStart();

            // Mapping platform
            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[OMEGA 3M] ═══════════════════════════════════════");
            Logger.Success($"[OMEGA 3M] 🎯 Khởi động Omega 3M Bot");
            Logger.Success($"[OMEGA 3M] SuperTrend + TEMA + ADX + MFI Strategy");
            Logger.Success($"[OMEGA 3M] ═══════════════════════════════════════");
            Logger.Info($"[OMEGA 3M] Platform: {Platform}");
            Logger.Info($"[OMEGA 3M] Symbol: {Symbol}");
            Logger.Info($"[OMEGA 3M] TimeFrame: {Timeframe}");
            Logger.Info($"[OMEGA 3M] Volume: {Volume} HĐ");
            Logger.Info($"[OMEGA 3M] MaxOpenPositions: {MaxOpenPositions} HĐ");
            Logger.Success($"[OMEGA 3M] ═══════════════════════════════════════");
            Logger.Info($"[OMEGA 3M] 📊 STRATEGY PARAMETERS:");
            Logger.Info($"[OMEGA 3M]    SuperTrend: Factor={Factor}, ATR Period={ATRPeriod}");
            Logger.Info($"[OMEGA 3M]    TEMA Period: {TEMAPeriod}");
            Logger.Info($"[OMEGA 3M]    ADX({ADXPeriod}) >= {ADXThreshold}");
            Logger.Info($"[OMEGA 3M]    MFI({MFIPeriod}): Range {MFI_Lower}-{MFI_Upper}");
            if (UseStopLoss)
                Logger.Info($"[OMEGA 3M]    Stop Loss: {StopLossPoints} points");

            if (useTakeProfit)
                Logger.Info($"[OMEGA 3M]    Take Profit: {takeProfitPoints} points");

            if (EnableTimeFilter)
            {
                Logger.Info($"[OMEGA 3M] Time Filter: {TradingStartTime} - {TradingEndTime}");

                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                    {
                        Logger.Warning($"[OMEGA 3M] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                    }
                    else
                    {
                        Logger.Warning($"[OMEGA 3M] ⏰ Outside trading hours");
                    }
                }
                else
                {
                    Logger.Success($"[OMEGA 3M] ✅ Within trading hours");
                }
            }

            Logger.Success($"[OMEGA 3M] ═══════════════════════════════════════\n");

            BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);

            ValidatePlatform();

            // Load historical data
            LoadHistoricalDataAsync().Wait();

            // Restore existing positions
            RestoreExistingPositions().Wait();
        }

        protected override void OnStop()
        {
            base.OnStop();
            Logger.Warning($"[OMEGA 3M] ⏹️  Bot đã dừng");
            DisplayStatistics();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            last_tick = tick;

            if (!IsRunning || tick == null) return;

            // Check exit conditions if we have position
            if (_hasLongPosition || _hasShortPosition)
            {
                CheckExitConditions(tick);
            }
        }

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);
            _currentPrice = closedBar.Close;

            // Print bar
            Logger.Info($"[OMEGA 3M] 📊 Bar: O:{closedBar.Open:N2} H:{closedBar.High:N2} L:{closedBar.Low:N2} C:{closedBar.Close:N2} V:{closedBar.Volume}");

            // Need enough data
            if (_bars.Count < Math.Max(ATRPeriod, TEMAPeriod) + 10)
            {
                Logger.Info($"[OMEGA 3M] Đang thu thập dữ liệu... ({_bars.Count} bars)");
                return;
            }

            try
            {
                // Calculate indicators
                var signals = CalculateSignals();
                Logger.Info($"[OMEGA 3M] 🎯 {signals.ToCompactString()}");

                // Process signals
                ProcessSignals(signals, closedBar);
            }
            catch (Exception ex)
            {
                Logger.Error($"[OMEGA 3M] ❌ Lỗi khi xử lý bar: {ex.Message}");
                Logger.Error($"   Stack trace: {ex.StackTrace}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // INDICATOR CALCULATION - OMEGA 3M STRATEGY
        // ═══════════════════════════════════════════════════════

        private OmegaSignalData CalculateSignals()
        {
            // Convert Bar sang Quote format
            var quotes = _bars.Select(b => new Quote
            {
                Date = b.OpenTime,
                Open = b.Open,
                High = b.High,
                Low = b.Low,
                Close = b.Close,
                Volume = b.Volume
            }).ToList();

            // === ATR ===
            var atrResults = quotes.GetAtr(ATRPeriod).ToList();
            var atrValues = atrResults.Select(a => (decimal)(a.Atr ?? 0)).ToList();

            // === TEMA ===
            var temaResults = quotes.GetTema(TEMAPeriod).ToList();
            var temaValues = temaResults.Select(t => (decimal)(t.Tema ?? 0)).ToList();

            // === ADX ===
            var adxResults = quotes.GetAdx(ADXPeriod).ToList();
            var adxValues = adxResults.Select(a => (decimal)(a.Adx ?? 0)).ToList();

            // === MFI ===
            var mfiResults = quotes.GetMfi(MFIPeriod).ToList();
            var mfiValues = mfiResults.Select(m => (decimal)(m.Mfi ?? 50)).ToList();

            // === CALCULATE SUPERTREND ===
            CalculateSuperTrend(atrValues);

            // Get latest values
            var idx = _bars.Count - 1;
            var currentBar = _bars[idx];

            var signals = new OmegaSignalData
            {
                ATR = atrValues[idx],
                TEMA = temaValues[idx],
                ADX = adxValues[idx],
                MFI = mfiValues[idx],
                CurrentHigh = currentBar.High,
                CurrentLow = currentBar.Low,
                CurrentClose = currentBar.Close,
                TrendUp = _trendUp[idx],
                TrendDown = _trendDown[idx],
                Trend = _trend[idx]
            };

            // ═══════════════════════════════════════════════════════
            // OMEGA 3M SIGNAL LOGIC
            // ═══════════════════════════════════════════════════════

            // LONG Conditions
            bool trendUpActive = signals.Trend == 1 && signals.TrendUp > 0;
            bool temaBullish = currentBar.Low > signals.TEMA;
            bool adxStrong = signals.ADX >= ADXThreshold;
            bool mfiBuyOk = signals.MFI < MFI_Upper;

            signals.Buy = trendUpActive && temaBullish && adxStrong && mfiBuyOk;

            // SHORT Conditions
            bool trendDownActive = signals.Trend == -1 && signals.TrendDown > 0;
            bool temaBearish = currentBar.High < signals.TEMA;
            bool mfiSellOk = signals.MFI > MFI_Lower;

            signals.Short = trendDownActive && temaBearish && adxStrong && mfiSellOk;

            // Exit signals (trend reversal)
            signals.Sell = signals.Trend == -1; // Exit LONG when trend turns down
            signals.Cover = signals.Trend == 1; // Exit SHORT when trend turns up

            return signals;
        }

        /// <summary>
        /// Calculate SuperTrend indicator (AFL logic)
        /// </summary>
        private void CalculateSuperTrend(List<decimal> atrValues)
        {
            int barCount = _bars.Count;

            // Initialize arrays
            _trendUp = new List<decimal>(new decimal[barCount]);
            _trendDown = new List<decimal>(new decimal[barCount]);
            _trend = new List<int>(new int[barCount]);

            var up = new List<decimal>(new decimal[barCount]);
            var dn = new List<decimal>(new decimal[barCount]);

            // Calculate initial Up/Dn
            for (int i = 0; i < barCount; i++)
            {
                var aHL = (_bars[i].High + _bars[i].Low) / 2;
                var aFact = Factor * atrValues[i];

                up[i] = aHL + aFact;
                dn[i] = aHL - aFact;
            }

            // Initialize
            _trend[0] = 1;
            int changeOfTrend = 0;
            int flag = 0;
            int flagh = 0;

            // Main loop (AFL logic)
            for (int i = 1; i < barCount; i++)
            {
                _trend[i] = 1;

                // Determine trend
                if (_bars[i].Close > up[i - 1])
                {
                    _trend[i] = 1;
                    if (_trend[i - 1] == -1)
                        changeOfTrend = 1;
                }
                else if (_bars[i].Close < dn[i - 1])
                {
                    _trend[i] = -1;
                    if (_trend[i - 1] == 1)
                        changeOfTrend = 1;
                }
                else if (_trend[i - 1] == 1)
                {
                    _trend[i] = 1;
                    changeOfTrend = 0;
                }
                else if (_trend[i - 1] == -1)
                {
                    _trend[i] = -1;
                    changeOfTrend = 0;
                }

                // Flags
                if (_trend[i] < 0 && _trend[i - 1] > 0)
                    flag = 1;
                else
                    flag = 0;

                if (_trend[i] > 0 && _trend[i - 1] < 0)
                    flagh = 1;
                else
                    flagh = 0;

                // Adjust Dn in uptrend
                if (_trend[i] > 0 && dn[i] < dn[i - 1])
                {
                    dn[i] = dn[i - 1];
                }

                // Adjust Up in downtrend
                if (_trend[i] < 0 && up[i] > up[i - 1])
                {
                    up[i] = up[i - 1];
                }

                // Reset on trend change
                if (flag == 1)
                {
                    up[i] = (_bars[i].High + _bars[i].Low) / 2 + (Factor * atrValues[i]);
                }

                if (flagh == 1)
                {
                    dn[i] = (_bars[i].High + _bars[i].Low) / 2 - (Factor * atrValues[i]);
                }

                // Set TrendUp/TrendDown
                if (_trend[i] == 1)
                {
                    _trendUp[i] = dn[i];
                    if (changeOfTrend == 1)
                    {
                        _trendUp[i - 1] = _trendDown[i - 1];
                        changeOfTrend = 0;
                    }
                }
                else if (_trend[i] == -1)
                {
                    _trendDown[i] = up[i];
                    if (changeOfTrend == 1)
                    {
                        _trendDown[i - 1] = _trendUp[i - 1];
                        changeOfTrend = 0;
                    }
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // SIGNAL PROCESSING
        // ═══════════════════════════════════════════════════════

        private async void ProcessSignals(OmegaSignalData signals, Bar bar)
        {
            // ✅ CHECK TIME FILTER
            if (!IsWithinTradingHours())
            {
                return;
            }

            if (IsNearMarketClose())
            {
                Logger.Debug($"[OMEGA 3M] ⏰ Near market close - No new entries");
                return;
            }

            // ═══════════════════════════════════════════════════════
            // LONG POSITION LOGIC
            // ═══════════════════════════════════════════════════════

            if (_hasLongPosition)
            {
                // Exit: Trend reversal OR Stop Loss
                bool exitSignal = signals.Sell;
                bool stopLossHit = UseStopLoss && bar.Low <= _stopLossPrice;

                if ((exitSignal || stopLossHit) && !_lastSellSignal)
                {
                    var exitReason = stopLossHit ? "STOP LOSS" : "TREND REVERSAL";
                    var profit = bar.Close - _entryPrice - _tradingFee;

                    if (_positionRestored)
                    {
                        Logger.Info($"[OMEGA 3M] 🔄 Đóng lệnh restored: {exitReason}");
                    }

                    if (profit > 0)
                    {
                        Logger.Success($"[OMEGA 3M] ╔═══════════════════════════════════════╗");
                        Logger.Success($"[OMEGA 3M] ║   *** {exitReason} - WIN 🎉 ***       ║");
                        Logger.Success($"[OMEGA 3M] ╚═══════════════════════════════════════╝");
                        _winTrades++;
                    }
                    else
                    {
                        Logger.Warning($"[OMEGA 3M] ╔═══════════════════════════════════════╗");
                        Logger.Warning($"[OMEGA 3M] ║   *** {exitReason} - LOSS 😞 ***      ║");
                        Logger.Warning($"[OMEGA 3M] ╚═══════════════════════════════════════╝");
                        _lossTrades++;
                    }

                    Logger.Info($"[OMEGA 3M] 💰 Entry: {_entryPrice:N2}");
                    Logger.Info($"[OMEGA 3M] 💰 Exit: {bar.Close:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 P&L: {profit:N2} points");

                    if (enableSound)
                        _soundManager.PlaySound("close_deal");

                    // Close LONG position
                    await PlaceOrderAsync("SHORT", last_tick.matchPrice - 0.1m);

                    _hasLongPosition = false;
                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;
                    _lastSellSignal = true;
                    _lastBuySignal = false;

                    DisplayStatistics();
                }
            }
            else if (!_hasShortPosition)
            {
                // Entry: BUY signal with ExRem logic
                bool buySignal = signals.Buy && (!_lastBuySignal || _lastSellSignal);

                if (buySignal)
                {
                    Logger.Success($"[OMEGA 3M] ╔═══════════════════════════════════════╗");
                    Logger.Success($"[OMEGA 3M] ║   🎯 *** BUY SIGNAL (LONG) *** 🎯     ║");
                    Logger.Success($"[OMEGA 3M] ╚═══════════════════════════════════════╝");
                    Logger.Info($"[OMEGA 3M] 💰 Price: {bar.Close:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 Trend: UP (SuperTrend)");
                    Logger.Info($"[OMEGA 3M] 📊 TEMA({TEMAPeriod}): {signals.TEMA:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 ADX({ADXPeriod}): {signals.ADX:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 MFI({MFIPeriod}): {signals.MFI:N2}");

                    if (enableSound)
                        _soundManager.PlaySound("open_deal");

                    _entryPrice = bar.Close;
                    if (UseStopLoss)
                    {
                        _stopLossPrice = bar.Low - StopLossPoints;

                        Logger.Info($"[OMEGA 3M] 🛑 Stop Loss: {_stopLossPrice:N2}");
                    }

                    if (useTakeProfit)
                    {
                        _takeProfitPrice = _entryPrice + takeProfitPoints;
                        Logger.Info($"[OMEGA 3M] 🛑 Take Profit: {_takeProfitPrice:N2}");
                    }


                    bool success = await PlaceOrderAsync("LONG", last_tick.matchPrice + 0.0m);

                    if (success)
                    {
                        _hasLongPosition = true;
                        _lastBuySignal = true;
                        _lastSellSignal = false;
                        _positionEntryTime = DateTime.Now;
                        _lastTradeTime = DateTime.Now;

                        
                    }
                    else
                    {
                        Logger.Error($"[OMEGA 3M] ❌ Đặt lệnh BUY thất bại!");
                        if (enableSound)
                            _soundManager.PlayAlert();
                    }
                }
            }

            // ═══════════════════════════════════════════════════════
            // SHORT POSITION LOGIC
            // ═══════════════════════════════════════════════════════

            if (_hasShortPosition)
            {
                // Exit: Trend reversal OR Stop Loss
                bool exitSignal = signals.Cover;
                bool stopLossHit = UseStopLoss && bar.High >= _stopLossPrice;

                if ((exitSignal || stopLossHit) && !_lastBuySignal)
                {
                    var exitReason = stopLossHit ? "STOP LOSS" : "TREND REVERSAL";
                    var profit = _entryPrice - bar.Close - _tradingFee;

                    if (_positionRestored)
                    {
                        Logger.Info($"[OMEGA 3M] 🔄 Đóng lệnh restored: {exitReason}");
                    }

                    if (profit > 0)
                    {
                        Logger.Success($"[OMEGA 3M] ╔═══════════════════════════════════════╗");
                        Logger.Success($"[OMEGA 3M] ║   *** {exitReason} - WIN 🎉 ***       ║");
                        Logger.Success($"[OMEGA 3M] ╚═══════════════════════════════════════╝");
                        _winTrades++;
                    }
                    else
                    {
                        Logger.Warning($"[OMEGA 3M] ╔═══════════════════════════════════════╗");
                        Logger.Warning($"[OMEGA 3M] ║   *** {exitReason} - LOSS 😞 ***      ║");
                        Logger.Warning($"[OMEGA 3M] ╚═══════════════════════════════════════╝");
                        _lossTrades++;
                    }

                    Logger.Info($"[OMEGA 3M] 💰 Entry: {_entryPrice:N2}");
                    Logger.Info($"[OMEGA 3M] 💰 Exit: {bar.Close:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 P&L: {profit:N2} points");

                    if (enableSound)
                        _soundManager.PlaySound("close_deal");

                    // Close SHORT position
                    await PlaceOrderAsync("LONG", last_tick.matchPrice + 0.1m);

                    _hasShortPosition = false;
                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;
                    _lastBuySignal = true;
                    _lastSellSignal = false;

                    DisplayStatistics();
                }
            }
            else if (!_hasLongPosition)
            {
                // Entry: SHORT signal with ExRem logic
                bool shortSignal = signals.Short && (!_lastSellSignal || _lastBuySignal);

                if (shortSignal)
                {
                    Logger.Success($"[OMEGA 3M] ╔═══════════════════════════════════════╗");
                    Logger.Success($"[OMEGA 3M] ║   🎯 *** SHORT SIGNAL *** 🎯          ║");
                    Logger.Success($"[OMEGA 3M] ╚═══════════════════════════════════════╝");
                    Logger.Info($"[OMEGA 3M] 💰 Price: {bar.Close:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 Trend: DOWN (SuperTrend)");
                    Logger.Info($"[OMEGA 3M] 📊 TEMA({TEMAPeriod}): {signals.TEMA:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 ADX({ADXPeriod}): {signals.ADX:N2}");
                    Logger.Info($"[OMEGA 3M] 📊 MFI({MFIPeriod}): {signals.MFI:N2}");

                    if (enableSound)
                        _soundManager.PlaySound("open_deal");

                    _entryPrice = bar.Close;
                    if (UseStopLoss)
                    {
                        _stopLossPrice = bar.High + StopLossPoints;
                        Logger.Info($"[OMEGA 3M] 🛑 Stop Loss: {_stopLossPrice:N2}");
                    }

                    if (useTakeProfit)
                    {
                        _takeProfitPrice = _entryPrice - takeProfitPoints;
                        Logger.Info($"[OMEGA 3M] 🛑 Take Profit: {_takeProfitPrice:N2}");
                    }

                    bool success = await PlaceOrderAsync("SHORT", last_tick.matchPrice - 0.0m);

                    if (success)
                    {
                        _hasShortPosition = true;
                        _lastSellSignal = true;
                        _lastBuySignal = false;
                        _positionEntryTime = DateTime.Now;
                        _lastTradeTime = DateTime.Now;
                    }
                    else
                    {
                        Logger.Error($"[OMEGA 3M] ❌ Đặt lệnh SELL thất bại!");
                        if (enableSound)
                            _soundManager.PlayAlert();
                    }
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // EXIT LOGIC (TICK-BASED)
        // ═══════════════════════════════════════════════════════

        private void CheckExitConditions(TickData tick)
        {
            var currentPrice = tick?.matchPrice?? 0;
            if (currentPrice == 0) { currentPrice = _currentPrice; }

            // ✅ FORCE CLOSE IF NEAR MARKET CLOSE
            if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
            {
                Logger.Warning($"[OMEGA 3M] ⏰ FORCE CLOSE - Near market close");

                if (_hasLongPosition)
                {
                    var pnl = currentPrice - _entryPrice - _tradingFee;
                    ClosePosition("Market Close", currentPrice, pnl, "LONG");
                    return;
                }

                if (_hasShortPosition)
                {
                    var pnl = _entryPrice - currentPrice - _tradingFee;
                    ClosePosition("Market Close", currentPrice, pnl, "SHORT");
                    return;
                }
            }

            // Stop loss check (tick-based for faster response)
            if (UseStopLoss)
            {
                if (_hasLongPosition && currentPrice <= _stopLossPrice)
                {
                    var pnl = currentPrice - _entryPrice - _tradingFee;
                    Logger.Warning($"[OMEGA 3M] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");
                    ClosePosition("Stop Loss", currentPrice, pnl, "LONG");
                    return;
                }

                if (_hasShortPosition && currentPrice >= _stopLossPrice)
                {
                    var pnl = _entryPrice - currentPrice - _tradingFee;
                    Logger.Warning($"[OMEGA 3M] 🛑 STOP LOSS HIT: {currentPrice:F2} >= {_stopLossPrice:F2}");
                    ClosePosition("Stop Loss", currentPrice, pnl, "SHORT");
                    return;
                }
            }

            // Take Profit check (tick-based for faster response)
            if (useTakeProfit)
            {
                if (_hasLongPosition && currentPrice >= _takeProfitPrice)
                {
                    var pnl = currentPrice - _entryPrice - _tradingFee;
                    Logger.Warning($"[OMEGA 3M] 🛑 TAKE PROFIT HIT: {currentPrice:F2} >= {_takeProfitPrice:F2}");
                    ClosePosition("Take Profit", currentPrice, pnl, "LONG");
                    return;
                }

                if (_hasShortPosition && currentPrice <= _takeProfitPrice)
                {
                    var pnl = _entryPrice - currentPrice - _tradingFee;
                    Logger.Warning($"[OMEGA 3M] 🛑 TAKE PROFIT HIT: {currentPrice:F2} <= {_takeProfitPrice:F2}");
                    ClosePosition("Take Profit", currentPrice, pnl, "SHORT");
                    return;
                }
            }
        }

        private async void ClosePosition(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[OMEGA 3M] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[OMEGA 3M] ║   *** {reason} - WIN ***          ║");
                _winTrades++;
            }
            else
            {
                Logger.Warning($"[OMEGA 3M] ║   *** {reason} - LOSS ***         ║");
                _lossTrades++;
            }

            Logger.Info($"[OMEGA 3M] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[OMEGA 3M] 📊 EXIT DETAILS:");
            Logger.Info($"[OMEGA 3M]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[OMEGA 3M]    Exit:      {exitPrice:F2}");
            Logger.Info($"[OMEGA 3M]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[OMEGA 3M]    Hold Time: {holdTime:F0}s");

            if (enableSound)
                _soundManager.PlaySound("close_deal");

            // Close position
            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            decimal closePrice = side == "LONG" ? exitPrice - 0.1m : exitPrice + 0.1m;

            bool success = await PlaceOrderAsync(closeSide, closePrice);

            if (success)
            {
                _hasLongPosition = false;
                _hasShortPosition = false;
                _positionRestored = false;
                _totalTrades++;
                _totalProfit += pnl;

                DisplayStatistics();
            }
            else
            {
                Logger.Error($"[OMEGA 3M] ❌ FAILED TO CLOSE POSITION");
                if (enableSound)
                    _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT (COPY FROM TEMPLATE)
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

            if (Platform == TradingPlatform.Both && (_dnseClient == null || _entradeClient == null))
            {
                throw new InvalidOperationException("Both clients are required");
            }
        }

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[OMEGA 3M] 🔍 Đang kiểm tra lệnh mở sẵn...");

                if (Platform == TradingPlatform.DNSE || Platform == TradingPlatform.Both)
                {
                    await CheckAndRestoreDNSE();
                }

                if (Platform == TradingPlatform.Entrade || Platform == TradingPlatform.Both)
                {
                    await CheckAndRestoreEntrade();
                }

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[OMEGA 3M] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[OMEGA 3M] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    if (enableSound)
                        _soundManager.PlaySound("open_deal");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[OMEGA 3M] ❌ Lỗi khi restore lệnh: {ex.Message}");
                Logger.Warning($"[OMEGA 3M] ⚠️ Bot sẽ dừng để tránh rủi ro!");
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
                    Logger.Warning($"\n[OMEGA 3M] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Info($"[OMEGA 3M]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[OMEGA 3M]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[OMEGA 3M]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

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
                Logger.Error($"[OMEGA 3M] ❌ Lỗi khi kiểm tra DNSE: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreEntrade()
        {
            try
            {
                _currentDeal_Entrade = await _entradeClient?.GetActiveDealAsync(_entradeClient.InvestorAccountId.ToString(), is_demo);

                if (_currentDeal_Entrade != null)
                {
                    Logger.Warning($"\n[OMEGA 3M] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Info($"[OMEGA 3M]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[OMEGA 3M]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[OMEGA 3M]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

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
                Logger.Error($"[OMEGA 3M] ❌ Lỗi khi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[OMEGA 3M] 🔄 Đang restore LONG position từ {platform}...");

            _entryPrice = entryPrice;
            _hasLongPosition = true;

            var currentBar = _bars.LastOrDefault();
            if (currentBar != null)
            {
                var currentPrice = currentBar.Close;
                var unrealizedPL = currentPrice - _entryPrice;

                Logger.Info($"[OMEGA 3M]    Entry Price: {_entryPrice:F2}");
                Logger.Info($"[OMEGA 3M]    Current Price: {currentPrice:F2}");
                Logger.Info($"[OMEGA 3M]    Unrealized P&L: {unrealizedPL:N2} points");

                _lastBuySignal = true;
                _lastSellSignal = false;
                _positionRestored = true;
                _positionEntryTime = DateTime.Now;

                Logger.Success($"[OMEGA 3M] ✅ LONG position restored thành công!");
            }

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[OMEGA 3M] 🔄 Đang restore SHORT position từ {platform}...");

            _entryPrice = entryPrice;
            _hasShortPosition = true;

            var currentBar = _bars.LastOrDefault();
            if (currentBar != null)
            {
                var currentPrice = currentBar.Close;
                var unrealizedPL = _entryPrice - currentPrice;

                Logger.Info($"[OMEGA 3M]    Entry Price: {_entryPrice:F2}");
                Logger.Info($"[OMEGA 3M]    Current Price: {currentPrice:F2}");
                Logger.Info($"[OMEGA 3M]    Unrealized P&L: {unrealizedPL:N2} points");

                _lastSellSignal = true;
                _lastBuySignal = false;
                _positionRestored = true;
                _positionEntryTime = DateTime.Now;

                Logger.Success($"[OMEGA 3M] ✅ SHORT position restored thành công!");
            }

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
                        var dnseResult = await PlaceOrderDNSE(side, price);
                        var entradeResult = await PlaceOrderEntrade(side, price);
                        return dnseResult && entradeResult;

                    default:
                        return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[OMEGA 3M] ❌ Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[OMEGA 3M] ❌ DNSE Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[OMEGA 3M] 🏦 Đang đặt lệnh DNSE {side}...");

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
                    Logger.Success($"[OMEGA 3M] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _currentDeal_DNSE = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[OMEGA 3M] ❌ DNSE - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[OMEGA 3M] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[OMEGA 3M] ❌ Entrade Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[OMEGA 3M] 🏦 Đang đặt lệnh Entrade {side}...");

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
                    Logger.Success($"[OMEGA 3M] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _currentDeal_Entrade = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[OMEGA 3M] ❌ Entrade - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[OMEGA 3M] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // TIME FILTER METHODS
        // ═══════════════════════════════════════════════════════

        private bool IsWithinTradingHours()
        {
            if (!EnableTimeFilter)
                return true;

            var now = DateTime.Now;

            if (ExcludedDays.Length > 0)
            {
                var dayName = now.DayOfWeek.ToString();
                if (ExcludedDays.Any(d => d.Equals(dayName, StringComparison.OrdinalIgnoreCase)))
                {
                    Logger.Debug($"[OMEGA 3M] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[OMEGA 3M] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[OMEGA 3M] ⚠️  Invalid start time format: {TradingStartTime}");
                return true;
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[OMEGA 3M] ⚠️  Invalid end time format: {TradingEndTime}");
                return true;
            }

            var currentTime = now.TimeOfDay;

            if (currentTime < startTime)
            {
                Logger.Debug($"[OMEGA 3M] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[OMEGA 3M] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
                return false;
            }

            return true;
        }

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
                Logger.Debug($"[OMEGA 3M] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
                return true;
            }

            return false;
        }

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
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;

            Logger.Info($"[OMEGA 3M] ═══════════════════════════════════════");
            Logger.Info($"[OMEGA 3M] 📊 STATISTICS");
            Logger.Info($"[OMEGA 3M] ═══════════════════════════════════════");
            Logger.Info($"[OMEGA 3M] Total Trades:      {_totalTrades}");
            Logger.Info($"[OMEGA 3M] Win Trades:        {_winTrades}");
            Logger.Info($"[OMEGA 3M] Loss Trades:       {_lossTrades}");
            Logger.Info($"[OMEGA 3M] Win Rate:          {winRate:F2}%");
            Logger.Info($"[OMEGA 3M] Total Profit:      {_totalProfit:N2} points");
            Logger.Info($"[OMEGA 3M] ═══════════════════════════════════════");
        }

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                Logger.Info($"[OMEGA 3M] 📥 Đang load dữ liệu lịch sử...");

                var requiredBars = 3000;
                BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);
                var daysNeeded = (requiredBars * BarPeriodMinutes / (4 * 60)) + 1;

                List<Bar>? historicalBars = null;

                if (_dnseClient != null)
                {
                    historicalBars = await _dnseClient.GetBarsAsync(
                        "VN30F1M",
                        "3m",
                        daysNeeded,
                        "derivative"
                    );
                }

                if (historicalBars != null && historicalBars.Count > 0)
                {
                    _bars.Clear();
                    _bars.AddRange(historicalBars);

                    Logger.Success($"[OMEGA 3M] ✅ Đã load {_bars.Count} bars lịch sử");
                    Logger.Info($"[OMEGA 3M]    Từ: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[OMEGA 3M]    Đến: {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                }
                else
                {
                    Logger.Warning($"[OMEGA 3M] ⚠️  Không load được dữ liệu lịch sử");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[OMEGA 3M] ❌ Lỗi load historical data: {ex.Message}");
            }
        }

        public static TradingPlatform ParseTradingPlatform(string platformStr)
        {
            return platformStr.ToLower() switch
            {
                "dnse" => TradingPlatform.DNSE,
                "entrade" => TradingPlatform.Entrade,
                "both" => TradingPlatform.Both,
                _ => throw new ArgumentException($"Invalid trading platform: {platformStr}")
            };
        }

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        public void LoadConfiguration(string configName = "Omega3m")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[OMEGA 3M] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[OMEGA 3M] 📥 Loading configuration from {configName}.json...");

            // TRADING SETTINGS
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);
            Timeframe = config.GetString("TimeFrame", Timeframe);
            //BarPeriodMinutes = config.GetInt("barPeriodMinutes", BarPeriodMinutes);

            // STRATEGY PARAMETERS
            Factor = config.GetDecimal("factor", Factor);
            ATRPeriod = config.GetInt("atrPeriod", ATRPeriod);
            TEMAPeriod = config.GetInt("temaPeriod", TEMAPeriod);
            ADXPeriod = config.GetInt("adxPeriod", ADXPeriod);
            ADXThreshold = config.GetDecimal("adxThreshold", ADXThreshold);
            MFIPeriod = config.GetInt("mfiPeriod", MFIPeriod);
            MFI_Upper = config.GetDecimal("mfi_Upper", MFI_Upper);
            MFI_Lower = config.GetDecimal("mfi_Lower", MFI_Lower);
            UseStopLoss = config.GetBool("useStopLoss", UseStopLoss);
            StopLossPoints = config.GetDecimal("stopLossPoints", StopLossPoints);
            useTakeProfit = config.GetBool("useTakeProfit", useTakeProfit);
            takeProfitPoints = config.GetDecimal("takeProfitPoints", takeProfitPoints);

            // TIME FILTER SETTINGS
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[OMEGA 3M] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 OMEGA 3M CONFIGURATION:");
            Console.WriteLine($"{"═",70}");

            Console.WriteLine($"\n   🔧 TRADING SETTINGS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Symbol:              {Symbol}");
            Console.WriteLine($"   Platform:            {_platformStr} ({Platform})");
            Console.WriteLine($"   Timeframe:           {BarPeriodMinutes} minutes");
            Console.WriteLine($"   Volume:              {Volume} contracts");
            Console.WriteLine($"   Max Open Positions:  {MaxOpenPositions}");
            Console.WriteLine($"   Order Type:          {OrderType}");
            Console.WriteLine($"   Demo Mode:           {(is_demo ? "YES" : "NO")}");

            Console.WriteLine($"\n   📈 STRATEGY PARAMETERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   SuperTrend Factor:   {Factor}");
            Console.WriteLine($"   ATR Period:          {ATRPeriod}");
            Console.WriteLine($"   TEMA Period:         {TEMAPeriod}");
            Console.WriteLine($"   ADX Period:          {ADXPeriod}");
            Console.WriteLine($"   ADX Threshold:       {ADXThreshold}");
            Console.WriteLine($"   MFI Period:          {MFIPeriod}");
            Console.WriteLine($"   MFI Range:           {MFI_Lower} - {MFI_Upper}");

            Console.WriteLine($"\n   🛡️  RISK MANAGEMENT:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Use Stop Loss:       {(UseStopLoss ? "YES" : "NO")}");
            if (UseStopLoss)
            {
                Console.WriteLine($"   Stop Loss Points:    {StopLossPoints}");
            }

            Console.WriteLine($"   Use Take Profit:       {(useTakeProfit ? "YES" : "NO")}");
            if (useTakeProfit)
            {
                Console.WriteLine($"   Take Profit Points:    {takeProfitPoints}");
            }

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

            Console.WriteLine($"\n{"═",70}\n");
        }
    }

    // ═══════════════════════════════════════════════════════
    // SIGNAL DATA CLASS - OMEGA 3M
    // ═══════════════════════════════════════════════════════

    internal class OmegaSignalData
    {
        // Indicators
        public decimal ATR { get; set; }
        public decimal TEMA { get; set; }
        public decimal ADX { get; set; }
        public decimal MFI { get; set; }

        // SuperTrend
        public decimal TrendUp { get; set; }
        public decimal TrendDown { get; set; }
        public int Trend { get; set; } // 1 = uptrend, -1 = downtrend

        // Price data
        public decimal CurrentHigh { get; set; }
        public decimal CurrentLow { get; set; }
        public decimal CurrentClose { get; set; }

        // Signals
        public bool Buy { get; set; }
        public bool Sell { get; set; }
        public bool Short { get; set; }
        public bool Cover { get; set; }

        public string ToCompactString()
        {
            var trendStr = Trend == 1 ? "UP↑" : Trend == -1 ? "DOWN↓" : "FLAT";
            return $"Trend:{trendStr} TEMA:{TEMA:N2} ADX:{ADX:N2} MFI:{MFI:N2} " +
                   $"BUY:{(Buy ? "✓" : "✗")} SELL:{(Sell ? "✓" : "✗")} SHORT:{(Short ? "✓" : "✗")} COVER:{(Cover ? "✓" : "✗")}";
        }

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();

            sb.AppendLine("╔═══════════════════════════════════════════════════════╗");
            sb.AppendLine("║              OMEGA 3M SIGNALS                         ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  Trend:       {GetTrendStatus(),10}                              ║");
            sb.AppendLine($"║  TrendUp:     {TrendUp,10:N2}                              ║");
            sb.AppendLine($"║  TrendDown:   {TrendDown,10:N2}                              ║");
            sb.AppendLine($"║  TEMA:        {TEMA,10:N2}                              ║");
            sb.AppendLine($"║  ADX:         {ADX,10:N2}                              ║");
            sb.AppendLine($"║  MFI:         {MFI,10:N2}                              ║");
            sb.AppendLine($"║  ATR:         {ATR,10:N4}                              ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  BUY:         {GetSignalStatus(Buy)}                          ║");
            sb.AppendLine($"║  SELL:        {GetSignalStatus(Sell)}                          ║");
            sb.AppendLine($"║  SHORT:       {GetSignalStatus(Short)}                          ║");
            sb.AppendLine($"║  COVER:       {GetSignalStatus(Cover)}                          ║");
            sb.AppendLine("╚═══════════════════════════════════════════════════════╝");

            return sb.ToString();
        }

        private string GetTrendStatus()
        {
            return Trend == 1 ? "UP ↑" : Trend == -1 ? "DOWN ↓" : "FLAT";
        }

        private string GetSignalStatus(bool signal)
        {
            return signal ? "✅ ACTIVE  " : "❌ INACTIVE";
        }
    }
}

