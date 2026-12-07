using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Utils;
using Skender.Stock.Indicators;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Quote = Skender.Stock.Indicators.Quote; // ✅ Thêm thư viện

namespace AutoTrade.Bots
{
    /// <summary>
    /// SMART Trading Bot - Advanced Strategy
    /// Chiến thuật: MACD + RSI + ADX với KJ lines
    /// Timeframe: 1 minute
    /// Using Skender.Stock.Indicators library
    /// </summary>
    public class SmartBot : TradingBot
    {
        public string botName = "SMARTBOT";
        private readonly SoundManager _soundManager;
        private readonly DNSEClient? _dnseClient;
        private readonly EntradeClient? _entradeClient;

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
        public string TradingEndTime { get; set; } = "14:22";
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

        // Position restore tracking
        private bool _positionRestored = false;

        // Trading Platform Selection
        public enum TradingPlatform
        {
            DNSE,
            Entrade
        }

        public string _platformStr { get; set; } = "entrade";   //Chỉ chọn entrade hoặc dnse, ko hỗ trợ chạy both đồng thời 2 platform.
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        // Strategy Parameters
        public int MACDFast { get; set; } = 1;

        public int MACDSlow { get; set; } = 100;

        public int MACDSignal { get; set; } = 9; // Standard MACD signal period

        public int RSIPeriod { get; set; } = 14;

        public int ADXPeriod { get; set; } = 8;

        public int M_MACD { get; set; } = 20;

        public int N_MACD { get; set; } = 240;

        public int M_RSI { get; set; } = 3;

        public int N_RSI { get; set; } = 23;

        public int RSI_EMA_Fast { get; set; } = 3;

        public int RSI_EMA_Slow { get; set; } = 34;

        public decimal ADX_Buy_Threshold { get; set; } = 35;

        public decimal ADX_Sell_Threshold { get; set; } = 45;

        public decimal StopLossPoints { get; set; } = 6;

        public int Volume { get; set; } = 1;

        public int MaxOpenPositions { get; set; } = 1;

        public string OrderType { get; set; } = "MTL";


        // Position Management
        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private decimal _longEntryPrice = 0;
        private decimal _shortEntryPrice = 0;
        private decimal _stopLossLong = 0;
        private decimal _stopLossShort = 0;
        private Deal? _activeDeal;

        private decimal _trailingStopLong = 0;
        private decimal _trailingStopShort = 0;
        private bool _trailingActivatedLong = false;
        private bool _trailingActivatedShort = false;

        //Trailing Stop Loss
        public bool EnableTrailingStop { get; set; } = true;
        public decimal TrailingStopPoints { get; set; } = 4.0m;  // Khoảng cách trailing
        public decimal TrailingStopActivation { get; set; } = 5.0m;  // Kích hoạt sau khi lời bao nhiêu 


        // Signal tracking
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;
        private bool _lastShortSignal = false;
        private bool _lastCoverSignal = false;

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

        public SmartBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;

            // 1m timeframe
            BarPeriodMinutes = 1;
        }

        protected override void OnStart()
        {
            base.OnStart();

            // Mapping platform
            Platform = ParseTradingPlatform(_platformStr);
            BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);

            Logger.Success($"[SMART BOT] ═══════════════════════════════════════");
            Logger.Success($"[SMART BOT] Khởi động SMART Trading Bot");
            Logger.Success($"[SMART BOT] Using Skender.Stock.Indicators");
            Logger.Success($"[SMART BOT] ═══════════════════════════════════════");
            Logger.Info($"[SMART BOT] Platform: {Platform}");
            Logger.Info($"[SMART BOT] Symbol: {Symbol}");
            Logger.Info($"[SMART BOT] TimeFrame: {Timeframe}");
            Logger.Info($"[SMART BOT] Volume: {Volume} HĐ");
            Logger.Info($"[SMART BOT] MaxOpenPositions: {MaxOpenPositions} HĐ");
            Logger.Success($"[SMART BOT] ═══════════════════════════════════════");
            Logger.Info($"[SMART BOT] MACD: ({MACDFast}, {MACDSlow}, {MACDSignal})");
            Logger.Info($"[SMART BOT] RSI: {RSIPeriod}");
            Logger.Info($"[SMART BOT] ADX: {ADXPeriod}");
            Logger.Info($"[SMART BOT] Stop Loss: {StopLossPoints} points");

            // ✅ TIME FILTER INFO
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

            Logger.Success($"[SMART BOT] ═══════════════════════════════════════\n");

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
        }

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            //Logger.Info($"[SCALPING BOT] 🕒 Tick Received: {tick.matchPrice:N2}");

            // ✅ CẬP NHẬT TRAILING STOP THEO TICK
            if (_hasLongPosition)
            {
                UpdateTrailingStopLong(tick.matchPrice);

                // Kiểm tra trailing stop hit
                if (CheckTrailingStopHit(tick.matchPrice, "LONG"))
                {
                    ClosePositionByTrailingStop("LONG", tick.matchPrice);
                }
            }

            if (_hasShortPosition)
            {
                UpdateTrailingStopShort(tick.matchPrice);

                // Kiểm tra trailing stop hit
                if (CheckTrailingStopHit(tick.matchPrice, "SHORT"))
                {
                    ClosePositionByTrailingStop("SHORT", tick.matchPrice);
                }
            }
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            if (topPrice == null) return;
            _latestTopPrice = topPrice;
        }

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);

            

            // Print bar
            Logger.Info($"[SMART BOT] Last_Bar O: {closedBar.Open:N2} H: {closedBar.High:N2} C: {closedBar.Close:N2} L: {closedBar.Low:N2} V: {closedBar.Volume}");

            // ✅ Hiển thị Trailing Stop status
            DisplayTrailingStopStatus();

            // Need enough data
            if (_bars.Count < Math.Max(N_MACD, N_RSI) + 50)
            {
                Logger.Info($"[SMART BOT] Đang thu thập dữ liệu... ({_bars.Count} bars)");
                return;
            }

            try
            {
                // ✅ CHECK TIME FILTER FIRST
                if (!IsWithinTradingHours())
                {
                    return;
                }

                CheckExitConditions();


                // Calculate indicators
                var signals = CalculateSignals();
                Logger.Info($"[SMART BOT] Signals: {signals.ToCompactString()}");

                // Process signals
                ProcessSignals(signals, closedBar);
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] Lỗi khi xử lý bar: {ex.Message}");
                Logger.Error($"   Stack trace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Xử lý tín hiệu giao dịch
        /// </summary>
        private async void ProcessSignals(SignalData signals, Bar bar)
        {
            var currentTime = bar.CloseTime;

            // Log if managing restored position
            if (_positionRestored && (_hasLongPosition || _hasShortPosition))
            {
                Logger.Info($"[SMART BOT] 🔄 Quản lý lệnh restored...");
            }

            // === LONG POSITION LOGIC ===
            if (_hasLongPosition)
            {
                // Check exit conditions
                bool sellSignal = signals.Sell0 || bar.Low <= _stopLossLong;

                if (sellSignal && !_lastSellSignal)
                {
                    var exitReason = bar.Low <= _stopLossLong ? "STOP LOSS" : "SELL SIGNAL";
                    var profit = bar.Close - _longEntryPrice;

                    if (_positionRestored)
                    {
                        Logger.Info($"[SMART BOT] 🔄 Đóng lệnh restored: {exitReason}");
                    }

                    if (profit > 0)
                    {
                        Logger.Success($"[SMART BOT] ╔═══════════════════════════════════════╗");
                        Logger.Success($"[SMART BOT] ║   *** {exitReason} - WIN ***          ║");
                        Logger.Success($"[SMART BOT] ╚═══════════════════════════════════════╝");
                        _winTrades++;
                    }
                    else
                    {
                        Logger.Warning($"[SMART BOT] ╔═══════════════════════════════════════╗");
                        Logger.Warning($"[SMART BOT] ║   *** {exitReason} - LOSS ***         ║");
                        Logger.Warning($"[SMART BOT] ╚═══════════════════════════════════════╝");
                        _lossTrades++;
                    }

                    Logger.Info($"[SMART BOT] 💰 Entry: {_activeDeal!.BreakEvenPrice:N2}");
                    Logger.Info($"[SMART BOT] 💰 Exit: {bar.Close:N2}");
                    Logger.Info($"[SMART BOT] 📊 P&L: {profit:N2} points");

                    _soundManager.PlaySound("close_deal");

                    //await CloseLongPositionAsync();

                    await PlaceOrderAsync("SHORT", _latestTick!.matchPrice - 3.0m); // Close Long Position, dùng lastick.matchPrice để đóng lệnh chính xác hơn

                    _hasLongPosition = false;
                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;
                    _lastSellSignal = true;
                    _lastBuySignal = false;

                    // ✅ RESET TRAILING STOP
                    ResetTrailingStop("LONG");

                    DisplayStatistics();
                }
            }
            else if (!_hasShortPosition)
            {
                // Buy signal with ExRem logic
                bool buySignal = signals.Buy0 &&
                                (!_lastBuySignal || _lastSellSignal);

                if (buySignal)
                {
                    Logger.Success($"[SMART BOT] ╔═══════════════════════════════════════╗");
                    Logger.Success($"[SMART BOT] ║     *** BUY SIGNAL (LONG) ***         ║");
                    Logger.Success($"[SMART BOT] ╚═══════════════════════════════════════╝");
                    Logger.Info($"[SMART BOT] 💰 Price: {bar.Close:N2}");
                    Logger.Info($"[SMART BOT] 📊 KJA_MACD: {signals.KJA_MACD:N4} > KJB_MACD: {signals.KJB_MACD:N4}");
                    Logger.Info($"[SMART BOT] 📊 KJA_RSI: {signals.KJA_RSI:N2} > KJB_RSI: {signals.KJB_RSI:N2}");
                    Logger.Info($"[SMART BOT] 📊 ADX: {signals.ADX:N2}");
                    Logger.Info($"[SMART BOT] 📊 EMA_RSI: {signals.EMA_RSI_Fast:N2} > {signals.EMA_RSI_Slow:N2}");

                    _soundManager.PlaySound("open_deal");
                    _longEntryPrice = _activeDeal?.BreakEvenPrice ?? bar.Close;
                    _stopLossLong = bar.Low - StopLossPoints;

                    Logger.Info($"[SMART BOT] 🎯 Entry: {_longEntryPrice:N2}");
                    Logger.Info($"[SMART BOT] 🛑 Stop Loss: {_stopLossLong:N2}");

                    bool success = await PlaceOrderAsync("LONG", _latestTick!.matchPrice + 2.0m);

                    if (success)
                    {
                        _hasLongPosition = true;
                        _lastBuySignal = true;
                        _lastSellSignal = false;
                    }
                    else
                    {
                        Logger.Error($"[SMART BOT] ❌ Đặt lệnh BUY thất bại!");
                        _soundManager.PlayAlert();
                    }
                }
            }

            // === SHORT POSITION LOGIC ===
            if (_hasShortPosition)
            {
                // Check exit conditions
                bool coverSignal = signals.Buy0 ||
                                  bar.High >= _stopLossShort ||
                                  (currentTime.Hour == 14 && currentTime.Minute >= 26);

                if (coverSignal && !_lastCoverSignal)
                {
                    string exitReason;
                    if (bar.High >= _stopLossShort)
                        exitReason = "STOP LOSS";
                    else if (currentTime.Hour == 14 && currentTime.Minute >= 26)
                        exitReason = "TIME EXIT";
                    else
                        exitReason = "COVER SIGNAL";

                    var profit = _shortEntryPrice - bar.Close;

                    if (_positionRestored)
                    {
                        Logger.Info($"[SMART BOT] 🔄 Đóng lệnh restored: {exitReason}");
                    }

                    if (profit > 0)
                    {
                        Logger.Success($"[SMART BOT] ╔═══════════════════════════════════════╗");
                        Logger.Success($"[SMART BOT] ║   *** {exitReason} - WIN ***          ║");
                        Logger.Success($"[SMART BOT] ╚═══════════════════════════════════════╝");
                        _winTrades++;
                    }
                    else
                    {
                        Logger.Warning($"[SMART BOT] ╔═══════════════════════════════════════╗");
                        Logger.Warning($"[SMART BOT] ║   *** {exitReason} - LOSS ***         ║");
                        Logger.Warning($"[SMART BOT] ╚═══════════════════════════════════════╝");
                        _lossTrades++;
                    }

                    Logger.Info($"[SMART BOT] 💰 Entry: {_shortEntryPrice:N2}");
                    Logger.Info($"[SMART BOT] 💰 Exit: {bar.Close:N2}");
                    Logger.Info($"[SMART BOT] 📊 P&L: {profit:N2} points");

                    _soundManager.PlaySound("close_deal");

                    await PlaceOrderAsync("LONG", _latestTick!.matchPrice + 5.0m);

                    _hasShortPosition = false;
                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;
                    _lastCoverSignal = true;
                    _lastShortSignal = false;

                    // ✅ RESET TRAILING STOP
                    ResetTrailingStop("SHORT");

                    DisplayStatistics();
                }
            }
            else if (!_hasLongPosition)
            {
                // Short signal with ExRem logic
                bool shortSignal = signals.Sell0 &&
                                  (!_lastShortSignal || _lastCoverSignal);

                if (shortSignal)
                {
                    Logger.Success($"[SMART BOT] ╔═══════════════════════════════════════╗");
                    Logger.Success($"[SMART BOT] ║     *** SHORT SIGNAL ***              ║");
                    Logger.Success($"[SMART BOT] ╚═══════════════════════════════════════╝");
                    Logger.Info($"[SMART BOT] 💰 Price: {bar.Close:N2}");
                    Logger.Info($"[SMART BOT] 📊 KJA_MACD: {signals.KJA_MACD:N4} < KJB_MACD: {signals.KJB_MACD:N4}");
                    Logger.Info($"[SMART BOT] 📊 KJA_RSI: {signals.KJA_RSI:N2} < KJB_RSI: {signals.KJB_RSI:N2}");
                    Logger.Info($"[SMART BOT] 📊 ADX: {signals.ADX:N2}");

                    _soundManager.PlaySound("open_deal");
                    _shortEntryPrice = _activeDeal?.BreakEvenPrice ?? bar.Close;
                    _stopLossShort = bar.High + StopLossPoints;

                    Logger.Info($"[SMART BOT] 🎯 Entry: {_shortEntryPrice:N2}");
                    Logger.Info($"[SMART BOT] 🛑 Stop Loss: {_stopLossShort:N2}");

                    bool success = await PlaceOrderAsync("SHORT", _latestTick!.matchPrice - 2.0m);

                    if (success)
                    {
                        _hasShortPosition = true;
                        _lastShortSignal = true;
                        _lastCoverSignal = false;
                    }
                    else
                    {
                        Logger.Error($"[SMART BOT] ❌ Đặt lệnh SELL thất bại!");
                        _soundManager.PlayAlert();
                    }
                }
            }
        }

        private async void CheckExitConditions()
        {
            //await RestoreExistingPositions();

            decimal BestBidPrice = _latestTopPrice!.BestBidPrice;
            decimal BestAskPrice = _latestTopPrice!.BestAskPrice;

            if (_platformStr.ToLower() == "dnse")
            {

                 _activeDeal = await _dnseClient!.GetActiveDealAsync();
            }
            else
            {
                _activeDeal = await _entradeClient!.GetActiveDealAsync(_entradeClient.InvestorAccountId.ToString(), is_demo);
            }

            if (_activeDeal == null) { return; }

            // ✅ FORCE CLOSE IF NEAR MARKET CLOSE
            if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
            {
                Logger.Warning($"[SMART BOT] ⏰ FORCE CLOSE - Near market close");

                if (_hasLongPosition)
                {
                    var pnl = BestBidPrice - _activeDeal.BreakEvenPrice - _tradingFee;
                    ClosePosition("Market Close", BestBidPrice, pnl, "LONG");
                    return;
                }

                if (_hasShortPosition)
                {
                    var pnl = _activeDeal!.BreakEvenPrice - BestAskPrice - _tradingFee;
                    ClosePosition("Market Close", BestAskPrice, pnl, "SHORT");
                    return;
                }
            }
        }



        /// <summary>
        /// Tính toán các chỉ báo và tín hiệu - SỬ DỤNG SKENDER
        /// </summary>
        private SignalData CalculateSignals()
        {
            // ✅ Convert Bar sang Quote format của Skender
            var quotes = _bars.Select(b => new Quote
            {
                Date = b.OpenTime,
                Open = b.Open,
                High = b.High,
                Low = b.Low,
                Close = b.Close,
                Volume = b.Volume
            }).ToList();

            // === MACD - Using Skender ===
            var macdResults = quotes.GetMacd(MACDFast, MACDSlow, MACDSignal).ToList();
            var macdValues = macdResults.Select(m => m.Macd ?? 0).ToList();

            // KJ lines for MACD (custom function)
            var kja_macd = CalculateKJ(macdValues.ConvertAll(Convert.ToDecimal), M_MACD);
            var kjb_macd = CalculateKJ(macdValues.ConvertAll(Convert.ToDecimal), N_MACD);

            // === RSI - Using Skender ===
            var rsiResults = quotes.GetRsi(RSIPeriod).ToList();
            var rsiValues = rsiResults.Select(r => (decimal)(r.Rsi ?? 50)).ToList();

            // KJ lines for RSI (custom function)
            var kja_rsi = CalculateKJ(rsiValues, M_RSI);
            var kjb_rsi = CalculateKJ(rsiValues, N_RSI);

            // === ADX - Using Skender ===
            var adxResults = quotes.GetAdx(ADXPeriod).ToList();
            var adxValues = adxResults.Select(a => (decimal)(a.Adx ?? 0)).ToList();

            // === EMA of RSI - Using Skender ===
            var rsiQuotes = rsiValues.Select((value, index) => new Quote
            {
                Date = _bars[index].OpenTime,
                Close = value
            }).ToList();

            var emaRsiFastResults = rsiQuotes.GetEma(RSI_EMA_Fast).ToList();
            var emaRsiSlowResults = rsiQuotes.GetEma(RSI_EMA_Slow).ToList();

            var emaRsiFast = emaRsiFastResults.Select(e => e.Ema ?? 0).ToList();
            var emaRsiSlow = emaRsiSlowResults.Select(e => e.Ema ?? 0).ToList();

            // Get latest values
            var idx = _bars.Count - 1;

            var signals = new SignalData
            {
                KJA_MACD = kja_macd[idx],
                KJB_MACD = kjb_macd[idx],
                KJA_RSI = kja_rsi[idx],
                KJB_RSI = kjb_rsi[idx],
                ADX = adxValues[idx],
                EMA_RSI_Fast = (decimal)emaRsiFast[idx],
                EMA_RSI_Slow = (decimal)emaRsiSlow[idx],
                CurrentHigh = _bars[idx].High,
                CurrentLow = _bars[idx].Low
            };

            // === CALCULATE BUY/SELL CONDITIONS ===
            signals.Buy0 = signals.KJA_MACD > signals.KJB_MACD &&
                          signals.KJA_RSI > signals.KJB_RSI &&
                          signals.ADX > ADX_Buy_Threshold &&
                          signals.EMA_RSI_Fast > signals.EMA_RSI_Slow;

            signals.Sell0 = signals.KJA_MACD < signals.KJB_MACD &&
                           signals.KJA_RSI < signals.KJB_RSI &&
                           signals.ADX > ADX_Sell_Threshold &&
                           signals.EMA_RSI_Fast < signals.EMA_RSI_Slow;

            return signals;
        }

        /// <summary>
        /// Calculate KJ line: (HHV + LLV) / 2
        /// Custom function - Not available in Skender
        /// </summary>
        private List<decimal> CalculateKJ(List<decimal> data, int period)
        {
            var result = new List<decimal>();

            for (int i = 0; i < data.Count; i++)
            {
                if (i < period - 1)
                {
                    result.Add(0);
                    continue;
                }

                var slice = data.Skip(i - period + 1).Take(period).ToList();
                var hhv = slice.Max();
                var llv = slice.Min();
                var kj = (hhv + llv) / 2;

                result.Add(kj);
            }

            return result;
        }


        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT
        // ═══════════════════════════════════════════════════════

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[SMART BOT] 🔍 Đang kiểm tra lệnh mở sẵn...");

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
                    Logger.Success($"[SMART BOT] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[SMART BOT] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    _soundManager.PlaySound("open_deal");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi khi restore lệnh: {ex.Message}");
                Logger.Error($"   Stack trace: {ex.StackTrace}");
                Logger.Warning($"[SMART BOT] ⚠️ Bot sẽ dừng để tránh rủi ro!");
                throw;
            }
        }

        private async Task CheckAndRestoreDNSE()
        {
            try
            {
                _activeDeal = await _dnseClient?.GetActiveDealAsync();

                if (_activeDeal != null)
                {
                    Logger.Warning($"\n[SMART BOT] ⚠️ ═══════════════════════════════════════");
                    Logger.Warning($"[SMART BOT] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Warning($"[SMART BOT] ⚠️ ═══════════════════════════════════════");
                    Logger.Info($"[SMART BOT]    Deal ID: {_activeDeal.Id}");
                    Logger.Info($"[SMART BOT]    Side: {_activeDeal.Side}");
                    Logger.Info($"[SMART BOT]    Entry Price: {_activeDeal.BreakEvenPrice:N2}");

                    if (_activeDeal.Side == "NB")
                    {
                        await RestoreLongPosition(_activeDeal.BreakEvenPrice, "DNSE");
                    }
                    else if (_activeDeal.Side == "NS")
                    {
                        await RestoreShortPosition(_activeDeal.BreakEvenPrice, "DNSE");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi khi kiểm tra DNSE: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreEntrade()
        {
            try
            {
                _activeDeal = await _entradeClient?.GetActiveDealAsync(
                    _entradeClient.InvestorAccountId.ToString(), is_demo);

                if (_activeDeal != null)
                {
                    Logger.Warning($"\n[SMART BOT] ⚠️ ═══════════════════════════════════════");
                    Logger.Warning($"[SMART BOT] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Warning($"[SMART BOT] ⚠️ ═══════════════════════════════════════");
                    Logger.Info($"[SMART BOT]    Deal ID: {_activeDeal.Id}");
                    Logger.Info($"[SMART BOT]    Side: {_activeDeal.Side}");
                    Logger.Info($"[SMART BOT]    Entry Price: {_activeDeal.BreakEvenPrice:N2}");

                    if (_activeDeal.Side == "NB")
                    {
                        await RestoreLongPosition(_activeDeal.BreakEvenPrice, "Entrade");
                    }
                    else if (_activeDeal.Side == "NS")
                    {
                        await RestoreShortPosition(_activeDeal.BreakEvenPrice, "Entrade");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi khi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[SMART BOT] 🔄 Đang restore LONG position từ {platform}...");

            _longEntryPrice = entryPrice;
            _hasLongPosition = true;

            var currentBar = _bars.LastOrDefault();
            if (currentBar != null)
            {
                var currentPrice = currentBar.Close;
                var unrealizedPL = currentPrice - _longEntryPrice;

                Logger.Info($"[SMART BOT]    Entry Price: {_longEntryPrice:N2}");
                Logger.Info($"[SMART BOT]    Current Price: {currentPrice:N2}");
                Logger.Info($"[SMART BOT]    Unrealized P&L: {unrealizedPL:N2} points");

                _lastBuySignal = true;
                _lastSellSignal = false;
                _positionRestored = true;

                Logger.Success($"[SMART BOT] ✅ LONG position restored thành công!");
            }

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[SMART BOT] 🔄 Đang restore SHORT position từ {platform}...");

            _shortEntryPrice = entryPrice;
            _hasShortPosition = true;

            var currentBar = _bars.LastOrDefault();
            if (currentBar != null)
            {
                var currentPrice = currentBar.Close;
                var unrealizedPL = _shortEntryPrice - currentPrice;

                Logger.Info($"[SMART BOT]    Entry Price: {_shortEntryPrice:N2}");
                Logger.Info($"[SMART BOT]    Current Price: {currentPrice:N2}");
                Logger.Info($"[SMART BOT]    Unrealized P&L: {unrealizedPL:N2} points");

                _lastShortSignal = true;
                _lastCoverSignal = false;
                _positionRestored = true;

                Logger.Success($"[SMART BOT] ✅ SHORT position restored thành công!");
            }

            await Task.CompletedTask;
        }

        private async Task<bool> CloseLongPositionAsync()
        {
            try
            {
                Logger.Info($"[SMART BOT] 🔄 Đang đóng LONG position...");

                switch (Platform)
                {
                    case TradingPlatform.DNSE:
                        if (_activeDeal?.Side == "NB")
                        {
                            await _dnseClient.CloseDealAsync(_activeDeal.Id);
                            Logger.Success($"[SMART BOT] ✅ Đã đóng LONG trên DNSE");
                        }
                        break;

                    case TradingPlatform.Entrade:
                        if (_activeDeal?.Side == "NB")
                        {
                            await _entradeClient.CloseDealAsync(_activeDeal.Id, is_demo);
                            Logger.Success($"[SMART BOT] ✅ Đã đóng LONG trên Entrade");
                        }
                        break;
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi đóng LONG: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> CloseShortPositionAsync()
        {
            try
            {
                Logger.Info($"[SMART BOT] 🔄 Đang đóng SHORT position...");

                switch (Platform)
                {
                    case TradingPlatform.DNSE:
                        if (_activeDeal?.Side == "NS")
                        {
                            await _dnseClient.CloseDealAsync(_activeDeal.Id);
                            Logger.Success($"[SMART BOT] ✅ Đã đóng SHORT trên DNSE");
                        }
                        break;

                    case TradingPlatform.Entrade:
                        if (_activeDeal?.Side == "NS")
                        {
                            await _entradeClient.CloseDealAsync(_activeDeal.Id, is_demo);
                            Logger.Success($"[SMART BOT] ✅ Đã đóng SHORT trên Entrade");
                        }
                        break;
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi đóng SHORT: {ex.Message}");
                return false;
            }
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

                    default:
                        return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[SMART BOT] ❌ DNSE Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[SMART BOT] 🏦 Đang đặt lệnh DNSE {side}...");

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
                    Logger.Success($"[SMART BOT] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _activeDeal = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[SMART BOT] ❌ DNSE - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                _soundManager.PlayAlert();
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[SMART BOT] ❌ Entrade Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[SMART BOT] 🏦 Đang đặt lệnh Entrade {side}...");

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
                    Logger.Success($"[SMART BOT] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _activeDeal = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[SMART BOT] ❌ Entrade - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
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

            Logger.Info($"[SMART BOT] ═══════════════════════════════════════");
            Logger.Info($"[SMART BOT] 📊 STATISTICS");
            Logger.Info($"[SMART BOT] ═══════════════════════════════════════");
            Logger.Info($"[SMART BOT] Total Trades: {_totalTrades}");
            Logger.Info($"[SMART BOT] Win Trades: {_winTrades}");
            Logger.Info($"[SMART BOT] Loss Trades: {_lossTrades}");
            Logger.Info($"[SMART BOT] Win Rate: {winRate:F2}%");
            Logger.Info($"[SMART BOT] Total Profit: {_totalProfit:N2} points");
            Logger.Info($"[SMART BOT] ═══════════════════════════════════════");
        }

        protected override void OnStop()
        {
            base.OnStop();
            Logger.Warning($"[SMART BOT] ⏹️  Bot đã dừng");
            DisplayStatistics();
        }

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                Logger.Info($"[SMART BOT] 📥 Đang load dữ liệu lịch sử...");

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

                    Logger.Success($"[SMART BOT] ✅ Đã load {_bars.Count} bars lịch sử");
                    Logger.Info($"[SMART BOT]    Từ: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[SMART BOT]    Đến: {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                }
                else
                {
                    Logger.Warning($"[SMART BOT] ⚠️  Không load được dữ liệu lịch sử");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi load historical data: {ex.Message}");
            }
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
        /// Load configuration from JSON
        /// </summary>
        public void LoadConfiguration(string configName = "ADXBot1m")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[SMART BOT] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[SMART BOT] 📥 Loading configuration...");

            // === TRADING SETTINGS ===
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            Timeframe = config.GetString("TimeFrame", Timeframe);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);

            // === STRATEGY PARAMETERS ===
            MACDFast = config.GetInt("macdFast", MACDFast);
            MACDSlow = config.GetInt("macdSlow", MACDSlow);
            MACDSignal = config.GetInt("macdSignal", MACDSignal);
            RSIPeriod = config.GetInt("rsiPeriod", RSIPeriod);
            ADXPeriod = config.GetInt("adxPeriod", ADXPeriod);
            M_MACD = config.GetInt("m_MACD", M_MACD);
            N_MACD = config.GetInt("n_MACD", N_MACD);
            M_RSI = config.GetInt("m_RSI", M_RSI);
            N_RSI = config.GetInt("n_RSI", N_RSI);
            RSI_EMA_Fast = config.GetInt("rsi_EMA_Fast", RSI_EMA_Fast);
            RSI_EMA_Slow = config.GetInt("rsi_EMA_Slow", RSI_EMA_Slow);
            ADX_Buy_Threshold = config.GetDecimal("adx_Buy_Threshold", ADX_Buy_Threshold);
            ADX_Sell_Threshold = config.GetDecimal("adx_Sell_Threshold", ADX_Sell_Threshold);
            StopLossPoints = config.GetDecimal("stopLossPoints", StopLossPoints);

            // ═══════════════════════════════════════════════════════
            // TIME FILTER SETTINGS
            // ═══════════════════════════════════════════════════════
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            // Parse platform enum
            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[SMART BOT] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        /// <summary>
        /// Print current configuration
        /// </summary>
        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 SMART BOT CONFIGURATION:");
            Console.WriteLine($"{"═",60}");
            Console.WriteLine($"   Symbol:            {Symbol}");
            Console.WriteLine($"   Platform:          {_platformStr}");
            Console.WriteLine($"   Time Frame:        {BarPeriodMinutes}");
            Console.WriteLine($"   MaxOpenPositions:  {MaxOpenPositions}");
            Console.WriteLine($"   Volume:            {Volume}");
            Console.WriteLine($"   OderType:          {OrderType}");
            Console.WriteLine($"   Demo Mode:         {is_demo}");
            Console.WriteLine($"\n   MACD:              ({MACDFast}, {MACDSlow}, {MACDSignal})");
            Console.WriteLine($"   RSI Period:        {RSIPeriod}");
            Console.WriteLine($"   ADX Period:        {ADXPeriod}");
            Console.WriteLine($"   KJ MACD:           M={M_MACD}, N={N_MACD}");
            Console.WriteLine($"   KJ RSI:            M={M_RSI}, N={N_RSI}");
            Console.WriteLine($"   RSI EMA:           Fast={RSI_EMA_Fast}, Slow={RSI_EMA_Slow}");
            Console.WriteLine($"   ADX Thresholds:    Buy={ADX_Buy_Threshold}, Sell={ADX_Sell_Threshold}");
            Console.WriteLine($"   Stop Loss:         {StopLossPoints} points");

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
            Console.WriteLine($"{"═",60}\n");
        }
        // ═══════════════════════════════════════════════════════
        // HELPER CLASSES
        // ═══════════════════════════════════════════════════════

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
                    Logger.Debug($"[SMART BOT] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            // Check excluded hours
            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[SMART BOT] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            // Parse start and end times
            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[SMART BOT] ⚠️  Invalid start time format: {TradingStartTime}");
                return true; // Allow trading if invalid format
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[SMART BOT] ⚠️  Invalid end time format: {TradingEndTime}");
                return true; // Allow trading if invalid format
            }

            var currentTime = now.TimeOfDay;

            // Check if within trading hours
            if (currentTime < startTime)
            {
                Logger.Debug($"[SMART BOT] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[SMART BOT] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
                return false;
            }

            return true;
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

        private async void ClosePosition(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[SCALPER BOT] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[SCALPER BOT] ║   *** {reason} - WIN ***          ║");
                _winTrades++;
            }
            else
            {
                Logger.Warning($"[SCALPER BOT] ║   *** {reason} - LOSS ***         ║");
                _lossTrades++;
            }

            Logger.Info($"[SCALPER BOT] ╚═══════════════════════════════════════╝");


            Logger.Info($"[SCALPER BOT] 📊 EXIT DETAILS:");
            Logger.Info($"[SCALPER BOT]    Entry:     {_activeDeal!.BreakEvenPrice:F2}");
            Logger.Info($"[SCALPER BOT]    Exit:      {exitPrice:F2}");
            Logger.Info($"[SCALPER BOT]    PnL:       {pnl:+0.00;-0.00} points");


            _soundManager.PlaySound("close_deal");

            // Close position
            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            decimal closePrice = side == "LONG" ? exitPrice : exitPrice;

            bool success = await PlaceOrderAsync(closeSide, closePrice);

            if (success)
            {
                _hasLongPosition = false;
                _hasShortPosition = false;
                _lastBuySignal = false;
                _lastSellSignal = false;

                _positionRestored = false;
                _totalTrades++;
                _totalProfit += pnl;

                DisplayStatistics();

                //GetCurrentDealAsync(_platformStr); //cập nhật deal sau khi đóng lệnh.
            }
            else
            {
                Logger.Error($"[SCALPER BOT] ❌ FAILED TO CLOSE POSITION");
                _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // TRAILING STOP FUNCTION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Update Trailing Stop for Long Position
        /// </summary>
        private void UpdateTrailingStopLong(Bar bar)
        {
            if (!EnableTrailingStop || !_hasLongPosition)
                return;

            decimal currentPrice = bar.Close;
            decimal unrealizedProfit = currentPrice - _longEntryPrice;

            // Kích hoạt trailing stop khi đạt mức lời tối thiểu
            if (!_trailingActivatedLong && unrealizedProfit >= TrailingStopActivation)
            {
                _trailingActivatedLong = true;
                _trailingStopLong = currentPrice - TrailingStopPoints;

                Logger.Success($"[SMART BOT] 🎯 Trailing Stop ACTIVATED (LONG)");
                Logger.Info($"[SMART BOT]    Entry: {_longEntryPrice:N2}");
                Logger.Info($"[SMART BOT]    Current: {currentPrice:N2}");
                Logger.Info($"[SMART BOT]    Profit: +{unrealizedProfit:N2}");
                Logger.Info($"[SMART BOT]    Trailing Stop: {_trailingStopLong:N2}");
                return;
            }

            // Cập nhật trailing stop khi giá tăng
            if (_trailingActivatedLong)
            {
                decimal newTrailingStop = currentPrice - TrailingStopPoints;

                if (newTrailingStop > _trailingStopLong)
                {
                    decimal oldStop = _trailingStopLong;
                    _trailingStopLong = newTrailingStop;

                    Logger.Info($"[SMART BOT] 📈 Trailing Stop UPDATED (LONG)");
                    Logger.Info($"[SMART BOT]    Old Stop: {oldStop:N2} → New Stop: {_trailingStopLong:N2}");
                    Logger.Info($"[SMART BOT]    Current Price: {currentPrice:N2}");
                    Logger.Info($"[SMART BOT]    Locked Profit: +{(_trailingStopLong - _longEntryPrice):N2}");
                }
            }
        }

        /// <summary>
        /// Update Trailing Stop for Short Position
        /// </summary>
        private void UpdateTrailingStopShort(Bar bar)
        {
            if (!EnableTrailingStop || !_hasShortPosition)
                return;

            decimal currentPrice = bar.Close;
            decimal unrealizedProfit = _shortEntryPrice - currentPrice;

            // Kích hoạt trailing stop khi đạt mức lời tối thiểu
            if (!_trailingActivatedShort && unrealizedProfit >= TrailingStopActivation)
            {
                _trailingActivatedShort = true;
                _trailingStopShort = currentPrice + TrailingStopPoints;

                Logger.Success($"[SMART BOT] 🎯 Trailing Stop ACTIVATED (SHORT)");
                Logger.Info($"[SMART BOT]    Entry: {_shortEntryPrice:N2}");
                Logger.Info($"[SMART BOT]    Current: {currentPrice:N2}");
                Logger.Info($"[SMART BOT]    Profit: +{unrealizedProfit:N2}");
                Logger.Info($"[SMART BOT]    Trailing Stop: {_trailingStopShort:N2}");
                return;
            }

            // Cập nhật trailing stop khi giá giảm
            if (_trailingActivatedShort)
            {
                decimal newTrailingStop = currentPrice + TrailingStopPoints;

                if (newTrailingStop < _trailingStopShort)
                {
                    decimal oldStop = _trailingStopShort;
                    _trailingStopShort = newTrailingStop;

                    Logger.Info($"[SMART BOT] 📉 Trailing Stop UPDATED (SHORT)");
                    Logger.Info($"[SMART BOT]    Old Stop: {oldStop:N2} → New Stop: {_trailingStopShort:N2}");
                    Logger.Info($"[SMART BOT]    Current Price: {currentPrice:N2}");
                    Logger.Info($"[SMART BOT]    Locked Profit: +{(_shortEntryPrice - _trailingStopShort):N2}");
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // TRAILING STOP FUNCTION (TICK-BASED)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Update Trailing Stop for Long Position (using Tick)
        /// </summary>
        private void UpdateTrailingStopLong(decimal currentPrice)
        {
            if (!EnableTrailingStop || !_hasLongPosition)
                return;

            decimal unrealizedProfit = currentPrice - _longEntryPrice;

            // Kích hoạt trailing stop khi đạt mức lời tối thiểu
            if (!_trailingActivatedLong && unrealizedProfit >= TrailingStopActivation)
            {
                _trailingActivatedLong = true;
                _trailingStopLong = currentPrice - TrailingStopPoints;

                Logger.Success($"[SMART BOT] 🎯 Trailing Stop ACTIVATED (LONG)");
                Logger.Info($"[SMART BOT]    Entry: {_longEntryPrice:N2}");
                Logger.Info($"[SMART BOT]    Current: {currentPrice:N2}");
                Logger.Info($"[SMART BOT]    Profit: +{unrealizedProfit:N2}");
                Logger.Info($"[SMART BOT]    Trailing Stop: {_trailingStopLong:N2}");
                _soundManager.PlaySound("trailing_activated"); // Optional
                return;
            }

            // Cập nhật trailing stop khi giá tăng
            if (_trailingActivatedLong)
            {
                decimal newTrailingStop = currentPrice - TrailingStopPoints;

                if (newTrailingStop > _trailingStopLong)
                {
                    decimal oldStop = _trailingStopLong;
                    _trailingStopLong = newTrailingStop;

                    Logger.Info($"[SMART BOT] 📈 Trailing Stop UPDATED (LONG)");
                    Logger.Info($"[SMART BOT]    {oldStop:N2} → {_trailingStopLong:N2} (+{(newTrailingStop - oldStop):N2})");
                    Logger.Info($"[SMART BOT]    Current: {currentPrice:N2} | Locked: +{(_trailingStopLong - _longEntryPrice):N2}");
                }
            }
        }

        /// <summary>
        /// Update Trailing Stop for Short Position (using Tick)
        /// </summary>
        private void UpdateTrailingStopShort(decimal currentPrice)
        {
            if (!EnableTrailingStop || !_hasShortPosition)
                return;

            decimal unrealizedProfit = _shortEntryPrice - currentPrice;

            // Kích hoạt trailing stop khi đạt mức lời tối thiểu
            if (!_trailingActivatedShort && unrealizedProfit >= TrailingStopActivation)
            {
                _trailingActivatedShort = true;
                _trailingStopShort = currentPrice + TrailingStopPoints;

                Logger.Success($"[SMART BOT] 🎯 Trailing Stop ACTIVATED (SHORT)");
                Logger.Info($"[SMART BOT]    Entry: {_shortEntryPrice:N2}");
                Logger.Info($"[SMART BOT]    Current: {currentPrice:N2}");
                Logger.Info($"[SMART BOT]    Profit: +{unrealizedProfit:N2}");
                Logger.Info($"[SMART BOT]    Trailing Stop: {_trailingStopShort:N2}");
                _soundManager.PlaySound("alert"); // Optional
                return;
            }

            // Cập nhật trailing stop khi giá giảm
            if (_trailingActivatedShort)
            {
                decimal newTrailingStop = currentPrice + TrailingStopPoints;

                if (newTrailingStop < _trailingStopShort)
                {
                    decimal oldStop = _trailingStopShort;
                    _trailingStopShort = newTrailingStop;

                    Logger.Info($"[SMART BOT] 📉 Trailing Stop UPDATED (SHORT)");
                    Logger.Info($"[SMART BOT]    {oldStop:N2} → {_trailingStopShort:N2} (-{(oldStop - newTrailingStop):N2})");
                    Logger.Info($"[SMART BOT]    Current: {currentPrice:N2} | Locked: +{(_shortEntryPrice - _trailingStopShort):N2}");
                }
            }
        }

        /// <summary>
        /// Check if Trailing Stop is hit (using Tick)
        /// </summary>
        private bool CheckTrailingStopHit(decimal currentPrice, string side)
        {
            if (!EnableTrailingStop)
                return false;

            if (side == "LONG" && _trailingActivatedLong)
            {
                if (currentPrice <= _trailingStopLong)
                {
                    Logger.Warning($"[SMART BOT] 🛑 TRAILING STOP HIT (LONG)");
                    Logger.Info($"[SMART BOT]    Stop Level: {_trailingStopLong:N2}");
                    Logger.Info($"[SMART BOT]    Current Price: {currentPrice:N2}");
                    Logger.Info($"[SMART BOT]    Entry: {_longEntryPrice:N2}");
                    Logger.Info($"[SMART BOT]    Final Profit: +{(currentPrice - _longEntryPrice):N2}");
                    return true;
                }
            }

            if (side == "SHORT" && _trailingActivatedShort)
            {
                if (currentPrice >= _trailingStopShort)
                {
                    Logger.Warning($"[SMART BOT] 🛑 TRAILING STOP HIT (SHORT)");
                    Logger.Info($"[SMART BOT]    Stop Level: {_trailingStopShort:N2}");
                    Logger.Info($"[SMART BOT]    Current Price: {currentPrice:N2}");
                    Logger.Info($"[SMART BOT]    Entry: {_shortEntryPrice:N2}");
                    Logger.Info($"[SMART BOT]    Final Profit: +{(_shortEntryPrice - currentPrice):N2}");
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Reset Trailing Stop variables
        /// </summary>
        private void ResetTrailingStop(string side)
        {
            if (side == "LONG")
            {
                _trailingStopLong = 0;
                _trailingActivatedLong = false;
                Logger.Debug($"[SMART BOT] 🔄 Trailing Stop RESET (LONG)");
            }
            else if (side == "SHORT")
            {
                _trailingStopShort = 0;
                _trailingActivatedShort = false;
                Logger.Debug($"[SMART BOT] 🔄 Trailing Stop RESET (SHORT)");
            }
        }

        /// <summary>
        /// Close position when Trailing Stop is hit
        /// </summary>
        private async void ClosePositionByTrailingStop(string side, decimal exitPrice)
        {
            try
            {
                if (side == "LONG" && !_hasLongPosition)
                    return;

                if (side == "SHORT" && !_hasShortPosition)
                    return;

                decimal profit = side == "LONG"
                    ? exitPrice - _longEntryPrice
                    : _shortEntryPrice - exitPrice;

                Logger.Success($"[SMART BOT] ╔═══════════════════════════════════════╗");

                if (profit > 0)
                {
                    Logger.Success($"[SMART BOT] ║   *** TRAILING STOP - WIN ***        ║");
                    _winTrades++;
                }
                else
                {
                    Logger.Warning($"[SMART BOT] ║   *** TRAILING STOP - LOSS ***       ║");
                    _lossTrades++;
                }

                Logger.Success($"[SMART BOT] ╚═══════════════════════════════════════╝");

                decimal entryPrice = side == "LONG" ? _longEntryPrice : _shortEntryPrice;

                Logger.Info($"[SMART BOT] 💰 Entry: {entryPrice:N2}");
                Logger.Info($"[SMART BOT] 💰 Exit: {exitPrice:N2}");
                Logger.Info($"[SMART BOT] 📊 P&L: {profit:N2} points");

                _soundManager.PlaySound("close_deal");

                // Đặt lệnh đóng
                string closeSide = side == "LONG" ? "SHORT" : "LONG";
                decimal closePrice = side == "LONG"
                    ? exitPrice  // Sell thấp hơn 1 chút
                    : exitPrice; // Buy cao hơn 1 chút

                bool success = await PlaceOrderAsync(closeSide, closePrice);

                if (success)
                {
                    if (side == "LONG")
                    {
                        _hasLongPosition = false;
                        _lastBuySignal = false;
                        _lastSellSignal = true;
                    }
                    else
                    {
                        _hasShortPosition = false;
                        _lastShortSignal = false;
                        _lastCoverSignal = true;
                    }

                    _positionRestored = false;
                    _totalTrades++;
                    _totalProfit += profit;

                    ResetTrailingStop(side);
                    DisplayStatistics();
                }
                else
                {
                    Logger.Error($"[SMART BOT] ❌ Đóng lệnh Trailing Stop thất bại!");
                    _soundManager.PlayAlert();
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SMART BOT] ❌ Lỗi đóng lệnh Trailing Stop: {ex.Message}");
            }
        }

        /// <summary>
        /// Display current Trailing Stop status
        /// </summary>
        private void DisplayTrailingStopStatus()
        {
            if (!EnableTrailingStop)
                return;

            if (_hasLongPosition && _trailingActivatedLong)
            {
                decimal currentProfit = _latestTick.matchPrice - _longEntryPrice;
                decimal lockedProfit = _trailingStopLong - _longEntryPrice;

                Logger.Info($"[SMART BOT] 🎯 TRAILING STOP (LONG):");
                Logger.Info($"[SMART BOT]    Current: {_latestTick.matchPrice:N2} | Stop: {_trailingStopLong:N2}");
                Logger.Info($"[SMART BOT]    Profit: +{currentProfit:N2} | Locked: +{lockedProfit:N2}");
            }

            if (_hasShortPosition && _trailingActivatedShort)
            {
                decimal currentProfit = _shortEntryPrice - _latestTick.matchPrice;
                decimal lockedProfit = _shortEntryPrice - _trailingStopShort;

                Logger.Info($"[SMART BOT] 🎯 TRAILING STOP (SHORT):");
                Logger.Info($"[SMART BOT]    Current: {_latestTick.matchPrice:N2} | Stop: {_trailingStopShort:N2}");
                Logger.Info($"[SMART BOT]    Profit: +{currentProfit:N2} | Locked: +{lockedProfit:N2}");
            }
        }

        internal class SignalData
        {
            public decimal KJA_MACD { get; set; }
            public decimal KJB_MACD { get; set; }
            public decimal KJA_RSI { get; set; }
            public decimal KJB_RSI { get; set; }
            public decimal ADX { get; set; }
            public decimal EMA_RSI_Fast { get; set; }
            public decimal EMA_RSI_Slow { get; set; }
            public decimal CurrentHigh { get; set; }
            public decimal CurrentLow { get; set; }
            public bool Buy0 { get; set; }
            public bool Sell0 { get; set; }

            /// <summary>
            /// Hiển thị tín hiệu dạng compact (1 dòng)
            /// </summary>
            public string ToCompactString()
            {
                var parts = new List<string>();

                // Signal status
                if (Buy0)
                    parts.Add("🟢 BUY");
                else if (Sell0)
                    parts.Add("🔴 SELL");
                else
                    parts.Add("⚪ NEUTRAL");

                // MACD comparison
                var macdDiff = KJA_MACD - KJB_MACD;
                var macdStatus = macdDiff > 0 ? "↑" : "↓";
                parts.Add($"MACD:{macdStatus}({macdDiff:+0.0000;-0.0000})");

                // RSI comparison
                var rsiDiff = KJA_RSI - KJB_RSI;
                var rsiStatus = rsiDiff > 0 ? "↑" : "↓";
                parts.Add($"RSI:{rsiStatus}({rsiDiff:+0.00;-0.00})");

                // ADX value
                parts.Add($"ADX:{ADX:F1}");

                // EMA RSI comparison
                var emaRsiDiff = EMA_RSI_Fast - EMA_RSI_Slow;
                var emaRsiStatus = emaRsiDiff > 0 ? "↑" : "↓";
                parts.Add($"EMA_RSI:{emaRsiStatus}({emaRsiDiff:+0.00;-0.00})");

                // Price range
                parts.Add($"H/L:{CurrentHigh:F2}/{CurrentLow:F2}");

                return string.Join(" | ", parts);
            }

            /// <summary>
            /// Hiển thị tín hiệu dạng chi tiết (nhiều dòng)
            /// </summary>
            public string ToDetailedString()
            {
                var sb = new System.Text.StringBuilder();

                sb.AppendLine("═══════════════════════════════════════");
                sb.AppendLine("           SIGNAL ANALYSIS");
                sb.AppendLine("═══════════════════════════════════════");

                // Signal status
                if (Buy0)
                    sb.AppendLine("🟢 SIGNAL:        BUY (LONG)");
                else if (Sell0)
                    sb.AppendLine("🔴 SIGNAL:        SELL (SHORT)");
                else
                    sb.AppendLine("⚪ SIGNAL:        NEUTRAL");

                sb.AppendLine("───────────────────────────────────────");

                // MACD
                sb.AppendLine($"📊 MACD:");
                sb.AppendLine($"   KJA (M={KJA_MACD:F4})");
                sb.AppendLine($"   KJB (N={KJB_MACD:F4})");
                sb.AppendLine($"   Diff:     {(KJA_MACD - KJB_MACD):+0.0000;-0.0000} {(KJA_MACD > KJB_MACD ? "↑ Bullish" : "↓ Bearish")}");

                // RSI
                sb.AppendLine($"\n📊 RSI:");
                sb.AppendLine($"   KJA (M={KJA_RSI:F2})");
                sb.AppendLine($"   KJB (N={KJB_RSI:F2})");
                sb.AppendLine($"   Diff:     {(KJA_RSI - KJB_RSI):+0.00;-0.00} {(KJA_RSI > KJB_RSI ? "↑ Bullish" : "↓ Bearish")}");

                // ADX
                sb.AppendLine($"\n📊 ADX:");
                sb.AppendLine($"   Value:    {ADX:F2}");
                if (ADX > 45)
                    sb.AppendLine($"   Strength: 🔥 VERY STRONG");
                else if (ADX > 35)
                    sb.AppendLine($"   Strength: 💪 STRONG");
                else if (ADX > 25)
                    sb.AppendLine($"   Strength: 👍 MODERATE");
                else
                    sb.AppendLine($"   Strength: 👎 WEAK");

                // EMA RSI
                sb.AppendLine($"\n📊 EMA RSI:");
                sb.AppendLine($"   Fast (3): {EMA_RSI_Fast:F2}");
                sb.AppendLine($"   Slow (34):{EMA_RSI_Slow:F2}");
                sb.AppendLine($"   Diff:     {(EMA_RSI_Fast - EMA_RSI_Slow):+0.00;-0.00} {(EMA_RSI_Fast > EMA_RSI_Slow ? "↑ Bullish" : "↓ Bearish")}");

                // Price Range
                sb.AppendLine($"\n📊 PRICE RANGE:");
                sb.AppendLine($"   High:     {CurrentHigh:F2}");
                sb.AppendLine($"   Low:      {CurrentLow:F2}");
                sb.AppendLine($"   Range:    {(CurrentHigh - CurrentLow):F2}");

                sb.AppendLine("═══════════════════════════════════════");

                return sb.ToString();
            }

            /// <summary>
            /// Hiển thị tín hiệu dạng table (aligned)
            /// </summary>
            public string ToTableString()
            {
                var sb = new System.Text.StringBuilder();

                sb.AppendLine("┌─────────────────────────────────────────────────────┐");
                sb.AppendLine("│              SIGNAL INDICATORS                      │");
                sb.AppendLine("├─────────────────┬───────────┬───────────┬───────────┤");
                sb.AppendLine("│ Indicator       │   Value   │  Compare  │  Status   │");
                sb.AppendLine("├─────────────────┼───────────┼───────────┼───────────┤");

                // MACD
                var macdStatus = KJA_MACD > KJB_MACD ? "🟢 Bull" : "🔴 Bear";
                sb.AppendLine($"│ MACD KJA        │ {KJA_MACD,9:F4} │           │           │");
                sb.AppendLine($"│ MACD KJB        │ {KJB_MACD,9:F4} │ {(KJA_MACD - KJB_MACD),9:+0.00;-0.00} │ {macdStatus,-9} │");

                sb.AppendLine("├─────────────────┼───────────┼───────────┼───────────┤");

                // RSI
                var rsiStatus = KJA_RSI > KJB_RSI ? "🟢 Bull" : "🔴 Bear";
                sb.AppendLine($"│ RSI KJA         │ {KJA_RSI,9:F2} │           │           │");
                sb.AppendLine($"│ RSI KJB         │ {KJB_RSI,9:F2} │ {(KJA_RSI - KJB_RSI),9:+0.00;-0.00} │ {rsiStatus,-9} │");

                sb.AppendLine("├─────────────────┼───────────┼───────────┼───────────┤");

                // ADX
                var adxStrength = ADX > 45 ? "🔥 VStrong" :
                                 ADX > 35 ? "💪 Strong" :
                                 ADX > 25 ? "👍 Moderate" : "👎 Weak";
                sb.AppendLine($"│ ADX             │ {ADX,9:F2} │           │ {adxStrength,-9} │");

                sb.AppendLine("├─────────────────┼───────────┼───────────┼───────────┤");

                // EMA RSI
                var emaRsiStatus = EMA_RSI_Fast > EMA_RSI_Slow ? "🟢 Bull" : "🔴 Bear";
                sb.AppendLine($"│ EMA RSI Fast    │ {EMA_RSI_Fast,9:F2} │           │           │");
                sb.AppendLine($"│ EMA RSI Slow    │ {EMA_RSI_Slow,9:F2} │ {(EMA_RSI_Fast - EMA_RSI_Slow),9:+0.00;-0.00} │ {emaRsiStatus,-9} │");

                sb.AppendLine("├─────────────────┼───────────┼───────────┼───────────┤");

                // Final Signal
                var finalSignal = Buy0 ? "🟢 BUY" : Sell0 ? "🔴 SELL" : "⚪ NEUTRAL";
                sb.AppendLine($"│ FINAL SIGNAL    │           │           │ {finalSignal,-9} │");

                sb.AppendLine("└─────────────────┴───────────┴───────────┴───────────┘");

                return sb.ToString();
            }

            /// <summary>
            /// Override ToString() để dùng ToCompactString() mặc định
            /// </summary>
            public override string ToString()
            {
                return ToCompactString();
            }

            /// <summary>
            /// Tính điểm tổng hợp (0-100)
            /// </summary>
            public int GetSignalScore()
            {
                int score = 0;

                // MACD (25 points)
                if (KJA_MACD > KJB_MACD)
                {
                    var diff = Math.Abs(KJA_MACD - KJB_MACD);
                    score += diff > 0.01m ? 25 : diff > 0.005m ? 20 : 15;
                }

                // RSI (25 points)
                if (KJA_RSI > KJB_RSI)
                {
                    var diff = Math.Abs(KJA_RSI - KJB_RSI);
                    score += diff > 5 ? 25 : diff > 2 ? 20 : 15;
                }

                // ADX (30 points)
                if (ADX > 45)
                    score += 30;
                else if (ADX > 35)
                    score += 25;
                else if (ADX > 25)
                    score += 15;

                // EMA RSI (20 points)
                if (EMA_RSI_Fast > EMA_RSI_Slow)
                {
                    var diff = Math.Abs(EMA_RSI_Fast - EMA_RSI_Slow);
                    score += diff > 5 ? 20 : diff > 2 ? 15 : 10;
                }

                return score;
            }

            /// <summary>
            /// Lấy mức độ tín hiệu
            /// </summary>
            public string GetSignalStrength()
            {
                var score = GetSignalScore();

                if (score >= 80)
                    return "🔥 VERY STRONG";
                else if (score >= 60)
                    return "💪 STRONG";
                else if (score >= 40)
                    return "👍 MODERATE";
                else if (score >= 20)
                    return "👎 WEAK";
                else
                    return "⚠️  VERY WEAK";
            }

        }

    }
}
