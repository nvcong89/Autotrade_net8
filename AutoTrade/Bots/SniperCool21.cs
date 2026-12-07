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
    /// Sniper Cool 2.1 Trading Bot
    /// Chiến thuật: RSI + MACD + ADX với Volume filter
    /// Timeframe: 1 minute
    /// 
    /// LONG Entry: RSI(8) > 80 AND MACD > Signal AND ADX(8) > 30
    /// LONG Exit: RSI(8) < 20
    /// 
    /// SHORT Entry: RSI(8) < 20 AND MACD < Signal AND ADX(8) > 50 AND Volume > 5000
    /// SHORT Exit: RSI(8) > 80
    /// </summary>
    public class SniperCool21 : TradingBot
    {
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

        // Position restore tracking
        private bool _positionRestored = false;

        // Trading Platform Selection
        public enum TradingPlatform
        {
            DNSE,
            Entrade,
            Both
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        // ═══════════════════════════════════════════════════════
        // STRATEGY PARAMETERS - Sniper Cool 2.1
        // ═══════════════════════════════════════════════════════

        // RSI Settings
        public int RSIPeriod { get; set; } = 8;
        public decimal RSI_Overbought { get; set; } = 80;
        public decimal RSI_Oversold { get; set; } = 20;

        // MACD Settings
        public int MACDFast { get; set; } = 12;
        public int MACDSlow { get; set; } = 26;
        public int MACDSignal { get; set; } = 9;

        // ADX Settings
        public int ADXPeriod { get; set; } = 8;
        public decimal ADX_Long_Threshold { get; set; } = 30;
        public decimal ADX_Short_Threshold { get; set; } = 50;

        // Volume Filter
        public decimal MinVolumeForShort { get; set; } = 5000;

        // Stop Loss (optional - not in original strategy)
        public decimal StopLossPoints { get; set; } = 10;
        public bool UseStopLoss { get; set; } = false;

        // Trading Parameters
        public int Volume { get; set; } = 1;
        public int MaxOpenPositions { get; set; } = 1;
        public string OrderType { get; set; } = "LO";

        public TickData last_tick = new TickData();

        // Position Management
        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private decimal _longEntryPrice = 0;
        private decimal _shortEntryPrice = 0;
        private decimal _stopLossLong = 0;
        private decimal _stopLossShort = 0;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;

        // Signal tracking (ExRem logic)
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;
        private bool _lastShortSignal = false;
        private bool _lastCoverSignal = false;

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

        public SniperCool21(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;

            // 1m timeframe
            BarPeriodMinutes = 1;
        }

        // ═══════════════════════════════════════════════════════
        // CONFIGURATION LOADING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load configuration from JSON file
        /// </summary>
        public void LoadConfiguration(string configName = "SniperCool21")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[SNIPER COOL 2.1] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[SNIPER COOL 2.1] 📥 Loading configuration from {configName}.json...");

            // ═══════════════════════════════════════════════════════
            // TRADING SETTINGS
            // ═══════════════════════════════════════════════════════
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);
            //BarPeriodMinutes = config.GetInt("barPeriodMinutes", BarPeriodMinutes);
            Timeframe = config.GetString("Resolution", Timeframe);

            // ═══════════════════════════════════════════════════════
            // RSI SETTINGS
            // ═══════════════════════════════════════════════════════
            RSIPeriod = config.GetInt("rsiPeriod", RSIPeriod);
            RSI_Overbought = config.GetDecimal("rsi_Overbought", RSI_Overbought);
            RSI_Oversold = config.GetDecimal("rsi_Oversold", RSI_Oversold);

            // ═══════════════════════════════════════════════════════
            // MACD SETTINGS
            // ═══════════════════════════════════════════════════════
            MACDFast = config.GetInt("macdFast", MACDFast);
            MACDSlow = config.GetInt("macdSlow", MACDSlow);
            MACDSignal = config.GetInt("macdSignal", MACDSignal);

            // ═══════════════════════════════════════════════════════
            // ADX SETTINGS
            // ═══════════════════════════════════════════════════════
            ADXPeriod = config.GetInt("adxPeriod", ADXPeriod);
            ADX_Long_Threshold = config.GetDecimal("adx_Long_Threshold", ADX_Long_Threshold);
            ADX_Short_Threshold = config.GetDecimal("adx_Short_Threshold", ADX_Short_Threshold);

            // ═══════════════════════════════════════════════════════
            // VOLUME FILTER
            // ═══════════════════════════════════════════════════════
            MinVolumeForShort = config.GetDecimal("minVolumeForShort", MinVolumeForShort);

            // ═══════════════════════════════════════════════════════
            // RISK MANAGEMENT
            // ═══════════════════════════════════════════════════════
            UseStopLoss = config.GetBool("useStopLoss", UseStopLoss);
            StopLossPoints = config.GetDecimal("stopLossPoints", StopLossPoints);

            // ═══════════════════════════════════════════════════════
            // PARSE PLATFORM ENUM
            // ═══════════════════════════════════════════════════════
            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[SNIPER COOL 2.1] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        /// <summary>
        /// Print current configuration
        /// </summary>
        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 SNIPER COOL 2.1 CONFIGURATION:");
            Console.WriteLine($"{"═",70}");

            Console.WriteLine($"\n   🔧 TRADING SETTINGS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Symbol:              {Symbol}");
            Console.WriteLine($"   Platform:            {_platformStr} ({Platform})");
            Console.WriteLine($"   Timeframe:           {BarPeriodMinutes} minute(s)");
            Console.WriteLine($"   Volume:              {Volume} contracts");
            Console.WriteLine($"   Max Open Positions:  {MaxOpenPositions}");
            Console.WriteLine($"   Order Type:          {OrderType}");
            Console.WriteLine($"   Demo Mode:           {(is_demo ? "YES" : "NO")}");

            Console.WriteLine($"\n   📈 STRATEGY PARAMETERS:");
            Console.WriteLine($"   {"─",70}");

            Console.WriteLine($"\n   RSI Settings:");
            Console.WriteLine($"      Period:           {RSIPeriod}");
            Console.WriteLine($"      Overbought:       {RSI_Overbought}");
            Console.WriteLine($"      Oversold:         {RSI_Oversold}");

            Console.WriteLine($"\n   MACD Settings:");
            Console.WriteLine($"      Fast:             {MACDFast}");
            Console.WriteLine($"      Slow:             {MACDSlow}");
            Console.WriteLine($"      Signal:           {MACDSignal}");

            Console.WriteLine($"\n   ADX Settings:");
            Console.WriteLine($"      Period:           {ADXPeriod}");
            Console.WriteLine($"      LONG Threshold:   {ADX_Long_Threshold}");
            Console.WriteLine($"      SHORT Threshold:  {ADX_Short_Threshold}");

            Console.WriteLine($"\n   📊 FILTERS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Min Volume (SHORT):  {MinVolumeForShort:N0}");

            Console.WriteLine($"\n   🛡️  RISK MANAGEMENT:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Use Stop Loss:       {(UseStopLoss ? "YES" : "NO")}");
            if (UseStopLoss)
            {
                Console.WriteLine($"   Stop Loss Points:    {StopLossPoints}");
            }

            Console.WriteLine($"\n   🎯 ENTRY CONDITIONS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   LONG:  RSI({RSIPeriod}) > {RSI_Overbought} AND");
            Console.WriteLine($"          MACD > Signal AND");
            Console.WriteLine($"          ADX({ADXPeriod}) > {ADX_Long_Threshold}");
            Console.WriteLine($"");
            Console.WriteLine($"   SHORT: RSI({RSIPeriod}) < {RSI_Oversold} AND");
            Console.WriteLine($"          MACD < Signal AND");
            Console.WriteLine($"          ADX({ADXPeriod}) > {ADX_Short_Threshold} AND");
            Console.WriteLine($"          Volume > {MinVolumeForShort:N0}");

            Console.WriteLine($"\n   🚪 EXIT CONDITIONS:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   LONG Exit:  RSI({RSIPeriod}) < {RSI_Oversold}");
            Console.WriteLine($"   SHORT Exit: RSI({RSIPeriod}) > {RSI_Overbought}");

            Console.WriteLine($"\n{"═",70}\n");
        }


        protected override void OnStart()
        {
            base.OnStart();

            // Mapping platform
            Platform = ParseTradingPlatform(_platformStr);
            BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);

            Logger.Success($"[SNIPER COOL 2.1] ═══════════════════════════════════════");
            Logger.Success($"[SNIPER COOL 2.1] 🎯 Khởi động Sniper Cool 2.1 Bot");
            Logger.Success($"[SNIPER COOL 2.1] Using Skender.Stock.Indicators");
            Logger.Success($"[SNIPER COOL 2.1] ═══════════════════════════════════════");
            Logger.Info($"[SNIPER COOL 2.1] Platform: {Platform}");
            Logger.Info($"[SNIPER COOL 2.1] Symbol: {Symbol}");
            Logger.Info($"[SNIPER COOL 2.1] Resolution: {Timeframe} ");
            Logger.Info($"[SNIPER COOL 2.1] Volume: {Volume} HĐ");
            Logger.Info($"[SNIPER COOL 2.1] MaxOpenPositions: {MaxOpenPositions} HĐ");
            Logger.Success($"[SNIPER COOL 2.1] ═══════════════════════════════════════");
            Logger.Info($"[SNIPER COOL 2.1] 📊 STRATEGY PARAMETERS:");
            Logger.Info($"[SNIPER COOL 2.1]    RSI({RSIPeriod}): OB={RSI_Overbought}, OS={RSI_Oversold}");
            Logger.Info($"[SNIPER COOL 2.1]    MACD({MACDFast}, {MACDSlow}, {MACDSignal})");
            Logger.Info($"[SNIPER COOL 2.1]    ADX({ADXPeriod}): Long>{ADX_Long_Threshold}, Short>{ADX_Short_Threshold}");
            Logger.Info($"[SNIPER COOL 2.1]    Volume Filter: {MinVolumeForShort}");
            if (UseStopLoss)
                Logger.Info($"[SNIPER COOL 2.1]    Stop Loss: {StopLossPoints} points");
            Logger.Success($"[SNIPER COOL 2.1] ═══════════════════════════════════════\n");

            // Load historical data
            LoadHistoricalDataAsync().Wait();

            ValidatePlatform();

            // Restore existing positions
            RestoreExistingPositions().Wait();
        }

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

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            last_tick = tick;
        }

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);

            // Print bar
            Logger.Info($"[SNIPER COOL 2.1] 📊 Bar: O:{closedBar.Open:N2} H:{closedBar.High:N2} L:{closedBar.Low:N2} C:{closedBar.Close:N2} V:{closedBar.Volume}");

            // Need enough data (max period = 26 for MACD slow)
            if (_bars.Count < 50)
            {
                Logger.Info($"[SNIPER COOL 2.1] Đang thu thập dữ liệu... ({_bars.Count} bars)");
                return;
            }

            try
            {
                // Calculate indicators
                var signals = CalculateSignals();
                Logger.Info($"[SNIPER COOL 2.1] 🎯 {signals.ToCompactString()}");

                // Check time filter (không trade sau 14:22)
                var currentTime = closedBar.CloseTime;
                bool isTimeAllowed = !(currentTime.Hour == 14 && currentTime.Minute > 22);

                // Process signals
                ProcessSignals(signals, closedBar, isTimeAllowed);
            }
            catch (Exception ex)
            {
                Logger.Error($"[SNIPER COOL 2.1] ❌ Lỗi khi xử lý bar: {ex.Message}");
                Logger.Error($"   Stack trace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Tính toán các chỉ báo - SNIPER COOL 2.1 STRATEGY
        /// </summary>
        private SniperSignalData CalculateSignals()
        {
            // Convert Bar sang Quote format của Skender
            var quotes = _bars.Select(b => new Quote
            {
                Date = b.OpenTime,
                Open = b.Open,
                High = b.High,
                Low = b.Low,
                Close = b.Close,
                Volume = b.Volume
            }).ToList();

            // === RSI(8) ===
            var rsiResults = quotes.GetRsi(RSIPeriod).ToList();
            var rsiValues = rsiResults.Select(r => (decimal)(r.Rsi ?? 50)).ToList();

            // === MACD(12, 26, 9) ===
            var macdResults = quotes.GetMacd(MACDFast, MACDSlow, MACDSignal).ToList();
            var macdValues = macdResults.Select(m => (decimal)(m.Macd ?? 0)).ToList();
            var signalValues = macdResults.Select(m => (decimal)(m.Signal ?? 0)).ToList();

            // === ADX(8) ===
            var adxResults = quotes.GetAdx(ADXPeriod).ToList();
            var adxValues = adxResults.Select(a => (decimal)(a.Adx ?? 0)).ToList();

            // Get latest values
            var idx = _bars.Count - 1;
            var currentBar = _bars[idx];

            var signals = new SniperSignalData
            {
                RSI = rsiValues[idx],
                MACD = macdValues[idx],
                Signal = signalValues[idx],
                ADX = adxValues[idx],
                Volume = currentBar.Volume,
                CurrentHigh = currentBar.High,
                CurrentLow = currentBar.Low,
                CurrentClose = currentBar.Close
            };

            // ═══════════════════════════════════════════════════════
            // SNIPER COOL 2.1 SIGNAL LOGIC
            // ═══════════════════════════════════════════════════════

            // ✅ LONG Entry: RSI(8) > 80 AND MACD > Signal AND ADX(8) > 30
            signals.Buy = signals.RSI > RSI_Overbought &&
                         signals.MACD > signals.Signal &&
                         signals.ADX > ADX_Long_Threshold;

            // ✅ LONG Exit: RSI(8) < 20
            signals.Sell = signals.RSI < RSI_Oversold;

            // ✅ SHORT Entry: RSI(8) < 20 AND MACD < Signal AND ADX(8) > 50 AND Volume > 5000
            signals.Short = signals.RSI < RSI_Oversold &&
                           signals.MACD < signals.Signal &&
                           signals.ADX > ADX_Short_Threshold &&
                           signals.Volume > MinVolumeForShort;

            // ✅ SHORT Exit: RSI(8) > 80
            signals.Cover = signals.RSI > RSI_Overbought;

            // ✅ AFL Logic: Short = Sell; Cover = Buy;
            // (Trong code này tôi giữ riêng LONG và SHORT logic như template)

            return signals;
        }

        /// <summary>
        /// Xử lý tín hiệu giao dịch
        /// </summary>
        private async void ProcessSignals(SniperSignalData signals, Bar bar, bool isTimeAllowed)
        {
            var currentTime = bar.CloseTime;

            // Log if managing restored position
            if (_positionRestored && (_hasLongPosition || _hasShortPosition))
            {
                Logger.Info($"[SNIPER COOL 2.1] 🔄 Quản lý lệnh restored...");
            }

            // ═══════════════════════════════════════════════════════
            // LONG POSITION LOGIC
            // ═══════════════════════════════════════════════════════

            if (_hasLongPosition)
            {
                // Exit conditions: SELL signal OR Stop Loss (if enabled)
                bool sellSignal = signals.Sell && isTimeAllowed;
                bool stopLossHit = UseStopLoss && bar.Low <= _stopLossLong;

                if ((sellSignal || stopLossHit) && !_lastSellSignal)
                {
                    var exitReason = stopLossHit ? "STOP LOSS" : "SELL SIGNAL (RSI < 20)";
                    var profit = bar.Close - _longEntryPrice;

                    if (_positionRestored)
                    {
                        Logger.Info($"[SNIPER COOL 2.1] 🔄 Đóng lệnh restored: {exitReason}");
                    }

                    if (profit > 0)
                    {
                        Logger.Success($"[SNIPER COOL 2.1] ╔═══════════════════════════════════════╗");
                        Logger.Success($"[SNIPER COOL 2.1] ║   *** {exitReason} - WIN 🎉 ***       ║");
                        Logger.Success($"[SNIPER COOL 2.1] ╚═══════════════════════════════════════╝");
                        _winTrades++;
                    }
                    else
                    {
                        Logger.Warning($"[SNIPER COOL 2.1] ╔═══════════════════════════════════════╗");
                        Logger.Warning($"[SNIPER COOL 2.1] ║   *** {exitReason} - LOSS 😞 ***      ║");
                        Logger.Warning($"[SNIPER COOL 2.1] ╚═══════════════════════════════════════╝");
                        _lossTrades++;
                    }

                    Logger.Info($"[SNIPER COOL 2.1] 💰 Entry: {_longEntryPrice:N2}");
                    Logger.Info($"[SNIPER COOL 2.1] 💰 Exit: {bar.Close:N2}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 P&L: {profit:N2} points");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 RSI: {signals.RSI:N2}");

                    _soundManager.PlaySound("close_deal");

                    // Close LONG position
                    await PlaceOrderAsync("SHORT", last_tick.matchPrice - 3);

                    _hasLongPosition = false;
                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;
                    _lastSellSignal = true;
                    _lastBuySignal = false;

                    DisplayStatistics();
                }
            }
            else if (!_hasShortPosition) // Only enter LONG if no SHORT position
            {
                // Entry: BUY signal with ExRem logic
                bool buySignal = signals.Buy && isTimeAllowed &&
                                (!_lastBuySignal || _lastSellSignal);

                if (buySignal)
                {
                    Logger.Success($"[SNIPER COOL 2.1] ╔═══════════════════════════════════════╗");
                    Logger.Success($"[SNIPER COOL 2.1] ║   🎯 *** BUY SIGNAL (LONG) *** 🎯     ║");
                    Logger.Success($"[SNIPER COOL 2.1] ╚═══════════════════════════════════════╝");
                    Logger.Info($"[SNIPER COOL 2.1] 💰 Price: {bar.Close:N2}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 RSI(8): {signals.RSI:N2} > {RSI_Overbought}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 MACD: {signals.MACD:N4} > Signal: {signals.Signal:N4}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 ADX(8): {signals.ADX:N2} > {ADX_Long_Threshold}");

                    _soundManager.PlaySound("open_deal");

                    _longEntryPrice = bar.Close;
                    if (UseStopLoss)
                    {
                        _stopLossLong = bar.Low - StopLossPoints;
                        Logger.Info($"[SNIPER COOL 2.1] 🛑 Stop Loss: {_stopLossLong:N2}");
                    }

                    Logger.Info($"[SNIPER COOL 2.1] 🎯 Entry: {_longEntryPrice:N2}");

                    bool success = await PlaceOrderAsync("LONG", last_tick.matchPrice + 2);

                    if (success)
                    {
                        _hasLongPosition = true;
                        _lastBuySignal = true;
                        _lastSellSignal = false;
                    }
                    else
                    {
                        Logger.Error($"[SNIPER COOL 2.1] ❌ Đặt lệnh BUY thất bại!");
                        _soundManager.PlayAlert();
                    }
                }
            }

            // ═══════════════════════════════════════════════════════
            // SHORT POSITION LOGIC
            // ═══════════════════════════════════════════════════════

            if (_hasShortPosition)
            {
                // Exit conditions: COVER signal OR Stop Loss OR Time exit
                bool coverSignal = signals.Cover && isTimeAllowed;
                bool stopLossHit = UseStopLoss && bar.High >= _stopLossShort;
                bool timeExit = currentTime.Hour == 14 && currentTime.Minute >= 26;

                if ((coverSignal || stopLossHit || timeExit) && !_lastCoverSignal)
                {
                    string exitReason;
                    if (stopLossHit)
                        exitReason = "STOP LOSS";
                    else if (timeExit)
                        exitReason = "TIME EXIT";
                    else
                        exitReason = "COVER SIGNAL (RSI > 80)";

                    var profit = _shortEntryPrice - bar.Close;

                    if (_positionRestored)
                    {
                        Logger.Info($"[SNIPER COOL 2.1] 🔄 Đóng lệnh restored: {exitReason}");
                    }

                    if (profit > 0)
                    {
                        Logger.Success($"[SNIPER COOL 2.1] ╔═══════════════════════════════════════╗");
                        Logger.Success($"[SNIPER COOL 2.1] ║   *** {exitReason} - WIN 🎉 ***       ║");
                        Logger.Success($"[SNIPER COOL 2.1] ╚═══════════════════════════════════════╝");
                        _winTrades++;
                    }
                    else
                    {
                        Logger.Warning($"[SNIPER COOL 2.1] ╔═══════════════════════════════════════╗");
                        Logger.Warning($"[SNIPER COOL 2.1] ║   *** {exitReason} - LOSS 😞 ***      ║");
                        Logger.Warning($"[SNIPER COOL 2.1] ╚═══════════════════════════════════════╝");
                        _lossTrades++;
                    }

                    Logger.Info($"[SNIPER COOL 2.1] 💰 Entry: {_shortEntryPrice:N2}");
                    Logger.Info($"[SNIPER COOL 2.1] 💰 Exit: {bar.Close:N2}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 P&L: {profit:N2} points");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 RSI: {signals.RSI:N2}");

                    _soundManager.PlaySound("close_deal");

                    // Close SHORT position
                    await PlaceOrderAsync("LONG", last_tick.matchPrice + 5);

                    _hasShortPosition = false;
                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;
                    _lastCoverSignal = true;
                    _lastShortSignal = false;

                    DisplayStatistics();
                }
            }
            else if (!_hasLongPosition) // Only enter SHORT if no LONG position
            {
                // Entry: SHORT signal with ExRem logic
                bool shortSignal = signals.Short && isTimeAllowed &&
                                  (!_lastShortSignal || _lastCoverSignal);

                if (shortSignal)
                {
                    Logger.Success($"[SNIPER COOL 2.1] ╔═══════════════════════════════════════╗");
                    Logger.Success($"[SNIPER COOL 2.1] ║   🎯 *** SHORT SIGNAL *** 🎯          ║");
                    Logger.Success($"[SNIPER COOL 2.1] ╚═══════════════════════════════════════╝");
                    Logger.Info($"[SNIPER COOL 2.1] 💰 Price: {bar.Close:N2}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 RSI(8): {signals.RSI:N2} < {RSI_Oversold}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 MACD: {signals.MACD:N4} < Signal: {signals.Signal:N4}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 ADX(8): {signals.ADX:N2} > {ADX_Short_Threshold}");
                    Logger.Info($"[SNIPER COOL 2.1] 📊 Volume: {signals.Volume} > {MinVolumeForShort}");

                    _soundManager.PlaySound("open_deal");

                    _shortEntryPrice = bar.Close;
                    if (UseStopLoss)
                    {
                        _stopLossShort = bar.High + StopLossPoints;
                        Logger.Info($"[SNIPER COOL 2.1] 🛑 Stop Loss: {_stopLossShort:N2}");
                    }

                    Logger.Info($"[SNIPER COOL 2.1] 🎯 Entry: {_shortEntryPrice:N2}");

                    bool success = await PlaceOrderAsync("SHORT", last_tick.matchPrice - 2);

                    if (success)
                    {
                        _hasShortPosition = true;
                        _lastShortSignal = true;
                        _lastCoverSignal = false;
                    }
                    else
                    {
                        Logger.Error($"[SNIPER COOL 2.1] ❌ Đặt lệnh SELL thất bại!");
                        _soundManager.PlayAlert();
                    }
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT (Copy from template)
        // ═══════════════════════════════════════════════════════

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[SNIPER COOL 2.1] 🔍 Đang kiểm tra lệnh mở sẵn...");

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
                    Logger.Success($"[SNIPER COOL 2.1] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[SNIPER COOL 2.1] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    _soundManager.PlaySound("open_deal");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SNIPER COOL 2.1] ❌ Lỗi khi restore lệnh: {ex.Message}");
                Logger.Error($"   Stack trace: {ex.StackTrace}");
                Logger.Warning($"[SNIPER COOL 2.1] ⚠️ Bot sẽ dừng để tránh rủi ro!");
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
                    Logger.Warning($"\n[SNIPER COOL 2.1] ⚠️ ═══════════════════════════════════════");
                    Logger.Warning($"[SNIPER COOL 2.1] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Warning($"[SNIPER COOL 2.1] ⚠️ ═══════════════════════════════════════");
                    Logger.Info($"[SNIPER COOL 2.1]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[SNIPER COOL 2.1]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[SNIPER COOL 2.1]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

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
                Logger.Error($"[SNIPER COOL 2.1] ❌ Lỗi khi kiểm tra DNSE: {ex.Message}");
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
                    Logger.Warning($"\n[SNIPER COOL 2.1] ⚠️ ═══════════════════════════════════════");
                    Logger.Warning($"[SNIPER COOL 2.1] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Warning($"[SNIPER COOL 2.1] ⚠️ ═══════════════════════════════════════");
                    Logger.Info($"[SNIPER COOL 2.1]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[SNIPER COOL 2.1]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[SNIPER COOL 2.1]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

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
                Logger.Error($"[SNIPER COOL 2.1] ❌ Lỗi khi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[SNIPER COOL 2.1] 🔄 Đang restore LONG position từ {platform}...");

            _longEntryPrice = entryPrice;
            _hasLongPosition = true;

            var currentBar = _bars.LastOrDefault();
            if (currentBar != null)
            {
                var currentPrice = currentBar.Close;
                var unrealizedPL = currentPrice - _longEntryPrice;

                Logger.Info($"[SNIPER COOL 2.1]    Entry Price: {_longEntryPrice:N2}");
                Logger.Info($"[SNIPER COOL 2.1]    Current Price: {currentPrice:N2}");
                Logger.Info($"[SNIPER COOL 2.1]    Unrealized P&L: {unrealizedPL:N2} points");

                _lastBuySignal = true;
                _lastSellSignal = false;
                _positionRestored = true;

                Logger.Success($"[SNIPER COOL 2.1] ✅ LONG position restored thành công!");
            }

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[SNIPER COOL 2.1] 🔄 Đang restore SHORT position từ {platform}...");

            _shortEntryPrice = entryPrice;
            _hasShortPosition = true;

            var currentBar = _bars.LastOrDefault();
            if (currentBar != null)
            {
                var currentPrice = currentBar.Close;
                var unrealizedPL = _shortEntryPrice - currentPrice;

                Logger.Info($"[SNIPER COOL 2.1]    Entry Price: {_shortEntryPrice:N2}");
                Logger.Info($"[SNIPER COOL 2.1]    Current Price: {currentPrice:N2}");
                Logger.Info($"[SNIPER COOL 2.1]    Unrealized P&L: {unrealizedPL:N2} points");

                _lastShortSignal = true;
                _lastCoverSignal = false;
                _positionRestored = true;

                Logger.Success($"[SNIPER COOL 2.1] ✅ SHORT position restored thành công!");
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
                Logger.Error($"[SNIPER COOL 2.1] ❌ Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[SNIPER COOL 2.1] ❌ DNSE Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[SNIPER COOL 2.1] 🏦 Đang đặt lệnh DNSE {side}...");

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
                    Logger.Success($"[SNIPER COOL 2.1] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _currentDeal_DNSE = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[SNIPER COOL 2.1] ❌ DNSE - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SNIPER COOL 2.1] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                _soundManager.PlayAlert();
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[SNIPER COOL 2.1] ❌ Entrade Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[SNIPER COOL 2.1] 🏦 Đang đặt lệnh Entrade {side}...");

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
                    Logger.Success($"[SNIPER COOL 2.1] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _currentDeal_Entrade = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[SNIPER COOL 2.1] ❌ Entrade - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SNIPER COOL 2.1] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
                _soundManager.PlayAlert();
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;

            Logger.Info($"[SNIPER COOL 2.1] ═══════════════════════════════════════");
            Logger.Info($"[SNIPER COOL 2.1] 📊 STATISTICS");
            Logger.Info($"[SNIPER COOL 2.1] ═══════════════════════════════════════");
            Logger.Info($"[SNIPER COOL 2.1] Total Trades: {_totalTrades}");
            Logger.Info($"[SNIPER COOL 2.1] Win Trades: {_winTrades}");
            Logger.Info($"[SNIPER COOL 2.1] Loss Trades: {_lossTrades}");
            Logger.Info($"[SNIPER COOL 2.1] Win Rate: {winRate:F2}%");
            Logger.Info($"[SNIPER COOL 2.1] Total Profit: {_totalProfit:N2} points");
            Logger.Info($"[SNIPER COOL 2.1] ═══════════════════════════════════════");
        }

        protected override void OnStop()
        {
            base.OnStop();
            Logger.Warning($"[SNIPER COOL 2.1] ⏹️  Bot đã dừng");
            DisplayStatistics();
        }

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                Logger.Info($"[SNIPER COOL 2.1] 📥 Đang load dữ liệu lịch sử...");

                var requiredBars = 3000;
                var daysNeeded = (requiredBars / (4 * 60)) + 1;

                List<Bar>? historicalBars = null;

                if (_dnseClient != null)
                {
                    historicalBars = await _dnseClient.GetBarsAsync(
                        "VN30F1M",
                        Timeframe,
                        daysNeeded,
                        "derivative"
                    );
                }

                if (historicalBars != null && historicalBars.Count > 0)
                {
                    _bars.Clear();
                    _bars.AddRange(historicalBars);

                    Logger.Success($"[SNIPER COOL 2.1] ✅ Đã load {_bars.Count} bars lịch sử");
                    Logger.Info($"[SNIPER COOL 2.1]    Từ: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[SNIPER COOL 2.1]    Đến: {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                }
                else
                {
                    Logger.Warning($"[SNIPER COOL 2.1] ⚠️  Không load được dữ liệu lịch sử");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SNIPER COOL 2.1] ❌ Lỗi load historical data: {ex.Message}");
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
    }

    // ═══════════════════════════════════════════════════════
    // SIGNAL DATA CLASS - SNIPER COOL 2.1
    // ═══════════════════════════════════════════════════════

    internal class SniperSignalData
    {
        // Indicators
        public decimal RSI { get; set; }
        public decimal MACD { get; set; }
        public decimal Signal { get; set; }
        public decimal ADX { get; set; }
        public decimal Volume { get; set; }

        // Price data
        public decimal CurrentHigh { get; set; }
        public decimal CurrentLow { get; set; }
        public decimal CurrentClose { get; set; }

        // Signals
        public bool Buy { get; set; }
        public bool Sell { get; set; }
        public bool Short { get; set; }
        public bool Cover { get; set; }

        /// <summary>
        /// Format compact cho logging
        /// </summary>
        public string ToCompactString()
        {
            return $"RSI:{RSI:N2} MACD:{MACD:N4} Signal:{Signal:N4} ADX:{ADX:N2} Vol:{Volume} " +
                   $"BUY:{(Buy ? "✓" : "✗")} SELL:{(Sell ? "✓" : "✗")} SHORT:{(Short ? "✓" : "✗")} COVER:{(Cover ? "✓" : "✗")}";
        }

        /// <summary>
        /// Format đầy đủ
        /// </summary>
        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();

            sb.AppendLine("╔═══════════════════════════════════════════════════════╗");
            sb.AppendLine("║              SNIPER COOL 2.1 SIGNALS                  ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  RSI(8):      {RSI,10:N2}                              ║");
            sb.AppendLine($"║  MACD:        {MACD,10:N4}                              ║");
            sb.AppendLine($"║  Signal:      {Signal,10:N4}                              ║");
            sb.AppendLine($"║  ADX(8):      {ADX,10:N2}                              ║");
            sb.AppendLine($"║  Volume:      {Volume,10:N0}                              ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  BUY:         {GetSignalStatus(Buy)}                          ║");
            sb.AppendLine($"║  SELL:        {GetSignalStatus(Sell)}                          ║");
            sb.AppendLine($"║  SHORT:       {GetSignalStatus(Short)}                          ║");
            sb.AppendLine($"║  COVER:       {GetSignalStatus(Cover)}                          ║");
            sb.AppendLine("╚═══════════════════════════════════════════════════════╝");

            return sb.ToString();
        }

        private string GetSignalStatus(bool signal)
        {
            return signal ? "✅ ACTIVE  " : "❌ INACTIVE";
        }
    }
}
