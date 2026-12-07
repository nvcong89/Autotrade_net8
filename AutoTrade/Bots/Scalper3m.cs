using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Utils;
using ScottPlot;
using Skender.Stock.Indicators;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Bar = AutoTrade.Models.Bar;
using Quote = Skender.Stock.Indicators.Quote;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Scalper3m - EMA Crossover + RSI + Stochastic + VWAP Strategy
    /// 
    /// CHIẾN THUẬT (AFL Amibroker converted):
    /// 1. EMA Fast (5) cross EMA Slow (13)
    /// 2. RSI (7) confirmation
    /// 3. Stochastic (14,3,3) momentum
    /// 4. VWAP filter
    /// 5. Time filter (09:15 - 14:26)
    /// 
    /// ENTRY CONDITIONS:
    /// BUY:
    /// - EMA(5) cross above EMA(13)
    /// - RSI(7) > 50
    /// - StochK > StochD
    /// - Close > VWAP
    /// - Within trading hours
    /// 
    /// SHORT:
    /// - EMA(5) cross below EMA(13)
    /// - RSI(7) < 50
    /// - StochK < StochD
    /// - Close < VWAP
    /// - Within trading hours
    /// 
    /// EXIT CONDITIONS:
    /// - Take Profit: 5 points
    /// - Stop Loss: 50 points
    /// - Signal reversal
    /// </summary>
    public class Scalper3m : TradingBot
    {
        public string botName = "Scalper3m";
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
            Entrade
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        /// <summary>
        /// Timeframe for strategy (default: 3m)
        /// </summary>
        public string Resolution { get; set; } = "3";

        /// <summary>
        /// EMA Fast period
        /// </summary>
        public int EMAFastPeriod { get; set; } = 5;

        /// <summary>
        /// EMA Slow period
        /// </summary>
        public int EMASlowPeriod { get; set; } = 13;

        /// <summary>
        /// RSI period
        /// </summary>
        public int RSIPeriod { get; set; } = 7;

        /// <summary>
        /// RSI bullish threshold
        /// </summary>
        public decimal RSIBullish { get; set; } = 50m;

        /// <summary>
        /// Stochastic K period
        /// </summary>
        public int StochKPeriod { get; set; } = 14;

        /// <summary>
        /// Stochastic signal period
        /// </summary>
        public int StochSignalPeriod { get; set; } = 3;

        /// <summary>
        /// Stochastic smooth period
        /// </summary>
        public int StochSmoothPeriod { get; set; } = 3;

        /// <summary>
        /// Take profit (points)
        /// </summary>
        public decimal TakeProfit { get; set; } = 5m;

        /// <summary>
        /// Stop loss (points)
        /// </summary>
        public decimal StopLoss { get; set; } = 50m;

        /// <summary>
        /// Number of bars to load
        /// </summary>
        public int BarsToLoad { get; set; } = 3000;

        // Trading Parameters
        public int Volume { get; set; } = 1;
        public int MaxOpenPositions { get; set; } = 1;
        public string OrderType { get; set; } = "LO";

        // Time Filter
        public bool EnableTimeFilter { get; set; } = true;
        public string TradingStartTime { get; set; } = "09:15";
        public string TradingEndTime { get; set; } = "14:26";
        public int[] ExcludedHours { get; set; } = Array.Empty<int>();
        public string[] ExcludedDays { get; set; } = Array.Empty<string>();
        public int CloseBeforeEndMinutes { get; set; } = 1;

        // ═══════════════════════════════════════════════════════
        // STATE TRACKING
        // ═══════════════════════════════════════════════════════

        private DateTime _lastTradeTime = DateTime.MinValue;
        private DateTime _positionEntryTime = DateTime.MinValue;

        private decimal _entryPrice = 0;
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _currentPrice = 0;

        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;

        // Historical data for indicators (Skender format)
        private List<Quote> _quotes = new();
        private DateTime _lastBarTime = DateTime.MinValue;

        // Indicator results
        private List<EmaResult>? _emaFastResults;
        private List<EmaResult>? _emaSlowResults;
        private List<RsiResult>? _rsiResults;
        private List<StochResult>? _stochResults;
        private List<VwapResult>? _vwapResults;

        // Signal tracking (ExRem logic)
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;

        // Statistics
        private int _totalTrades = 0;
        private int _winTrades = 0;
        private int _lossTrades = 0;
        private decimal _totalProfit = 0;

        public TickData last_tick = new TickData();

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public Scalper3m(
            SoundManager soundManager,
            DNSEClient? dnseClient = null,
            EntradeClient? entradeClient = null)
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

            BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Resolution);

            Logger.Success($"[SCALPER 3M] ═══════════════════════════════════════");
            Logger.Success($"[SCALPER 3M] Khởi động Scalper 3M - EMA Strategy");
            Logger.Success($"[SCALPER 3M] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER 3M] Platform: {Platform}");
            Logger.Info($"[SCALPER 3M] Symbol: {Symbol}");
            Logger.Info($"[SCALPER 3M] Resolution: {Resolution}");
            Logger.Info($"[SCALPER 3M] Volume: {Volume} HĐ");
            Logger.Success($"[SCALPER 3M] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER 3M] EMA: {EMAFastPeriod}/{EMASlowPeriod}");
            Logger.Info($"[SCALPER 3M] RSI: {RSIPeriod}");
            Logger.Info($"[SCALPER 3M] Stochastic: {StochKPeriod},{StochSignalPeriod},{StochSmoothPeriod}");
            Logger.Info($"[SCALPER 3M] Take Profit: {TakeProfit} points");
            Logger.Info($"[SCALPER 3M] Stop Loss: {StopLoss} points");

            if (EnableTimeFilter)
            {
                Logger.Info($"[SCALPER 3M] Time Filter: {TradingStartTime} - {TradingEndTime}");
            }

            Logger.Success($"[SCALPER 3M] ═══════════════════════════════════════\n");

            ValidatePlatform();

            // Load historical data
            _ = LoadHistoricalDataAsync();


            // Restore existing positions
            RestoreExistingPositions().Wait();
        }

        protected override void OnStop()
        {
            base.OnStop();
            Logger.Warning($"[SCALPER 3M] ⏹️  Bot đã dừng");
            DisplayStatistics();
        }

        // ═══════════════════════════════════════════════════════
        // DATA LOADING
        // ═══════════════════════════════════════════════════════

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                //Logger.Info($"[SCALPER 3M] 📥 Loading historical data...");

                //if (_dnseClient != null)
                //{
                //    var bars = await _dnseClient.GetBarsAsync(
                //        "VN30F1M",
                //        TimeFrame,
                //        BarsToLoad,
                //        "derivative"
                //    );

                //    if (bars != null && bars.Count > 0)
                //    {
                //        _quotes = ConvertToQuotes(bars);
                //        Logger.Success($"[SCALPER 3M] ✅ Loaded {_quotes.Count} bars");

                //        // Calculate initial indicators
                //        CalculateIndicators();
                //    }
                //}


                Logger.Info($"[SCALPER 3M] 📥 Đang load dữ liệu lịch sử...");
                var daysNeeded = 50;

                List<Bar>? historicalBars = null;

                if (_dnseClient != null)
                {
                    historicalBars = await _dnseClient.GetBarsAsync(
                        "VN30F1M",
                        Resolution,
                        daysNeeded,
                        "derivative"
                    );
                }

                if (historicalBars != null && historicalBars.Count > 0)
                {
                    _bars.Clear();
                    _bars.AddRange(historicalBars);

                    _quotes = ConvertToQuotes(_bars);
                    Logger.Success($"[SCALPER 3M] ✅ Loaded {_quotes.Count} bars");

                    // Calculate initial indicators
                    CalculateIndicators();

                    Logger.Success($"[SCALPER 3M] ✅ Đã load {_bars.Count} bars lịch sử");
                    Logger.Info($"[SCALPER 3M]    Từ: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[SCALPER 3M]    Đến: {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");


                }
                else
                {
                    Logger.Warning($"[SCALPER 3M] ⚠️  Không load được dữ liệu lịch sử");
                }


            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER 3M] ❌ Lỗi load data: {ex.Message}");
            }
        }

        /// <summary>
        /// Convert AutoTrade.Models.Bar to Skender Quote
        /// </summary>
        private List<Quote> ConvertToQuotes(List<AutoTrade.Models.Bar> bars)
        {
            return bars.Select(bar => new Quote
            {
                Date = bar.CloseTime,
                Open = bar.Open,
                High = bar.High,
                Low = bar.Low,
                Close = bar.Close,
                Volume = bar.Volume
            }).OrderBy(q => q.Date).ToList();
        }

        // ═══════════════════════════════════════════════════════
        // MAIN PROCESSING
        // ═══════════════════════════════════════════════════════

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);

            _currentPrice = closedBar.Close;

            _quotes = ConvertToQuotes(_bars);

            // Recalculate indicators on new bar
            CalculateIndicators();

            

            // Check entry conditions if no position
            if (!_hasLongPosition && !_hasShortPosition)
            {
                CheckEntryConditionsAsync();
            }

            
        }
        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);
            last_tick = tick;

            if (!IsRunning || tick == null) return;

            //// Update current bar
            //UpdateCurrentBar(tick);

            // Check exit conditions if we have position
            if (_hasLongPosition || _hasShortPosition)
            {
                CheckExitConditions();
            }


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
        // BAR MANAGEMENT
        // ═══════════════════════════════════════════════════════

        private void UpdateCurrentBar(TickData tick)
        {
            if (tick.matchPrice <= 0) return;

            var now = DateTime.Now;
            var barMinutes = GetTimeFrameMinutes(Resolution);
            var currentBarTime = GetBarTime(now, barMinutes);

            if (currentBarTime != _lastBarTime)
            {
                // New bar - finalize previous and create new
                if (_lastBarTime != DateTime.MinValue && _quotes.Count > 0)
                {
                    // Create new quote
                    _quotes.Add(new Quote
                    {
                        Date = currentBarTime,
                        Open = tick.matchPrice,
                        High = tick.matchPrice,
                        Low = tick.matchPrice,
                        Close = tick.matchPrice,
                        Volume = tick.matchVolume
                    });

                    // Keep only last N bars
                    if (_quotes.Count > BarsToLoad)
                    {
                        _quotes.RemoveAt(0);
                    }

                    // Recalculate indicators on new bar
                    CalculateIndicators();

                    Logger.Debug($"[SCALPER 3M] 📊 New bar created at {currentBarTime:HH:mm}");
                }
                else if (_quotes.Count == 0)
                {
                    // First bar
                    _quotes.Add(new Quote
                    {
                        Date = currentBarTime,
                        Open = tick.matchPrice,
                        High = tick.matchPrice,
                        Low = tick.matchPrice,
                        Close = tick.matchPrice,
                        Volume = tick.matchVolume
                    });
                }

                _lastBarTime = currentBarTime;
            }
            else
            {
                // Update current bar
                if (_quotes.Count > 0)
                {
                    var currentQuote = _quotes[_quotes.Count - 1];
                    currentQuote.High = Math.Max(currentQuote.High, tick.matchPrice);
                    currentQuote.Low = Math.Min(currentQuote.Low, tick.matchPrice);
                    currentQuote.Close = tick.matchPrice;
                    currentQuote.Volume += tick.matchVolume;
                }
            }
        }

        private DateTime GetBarTime(DateTime time, int minutes)
        {
            var totalMinutes = time.Hour * 60 + time.Minute;
            var barIndex = totalMinutes / minutes;
            var barStartMinute = barIndex * minutes;

            return new DateTime(
                time.Year,
                time.Month,
                time.Day,
                barStartMinute / 60,
                barStartMinute % 60,
                0
            );
        }

        private int GetTimeFrameMinutes(string timeFrame)
        {
            return timeFrame.ToUpper() switch
            {
                "M1" => 1,
                "M3" => 3,
                "M5" => 5,
                "M15" => 15,
                "M30" => 30,
                "H1" => 60,
                "H4" => 240,
                "D1" => 1440,
                _ => 3 // Default to 3 minutes
            };
        }

        // ═══════════════════════════════════════════════════════
        // INDICATOR CALCULATION (SKENDER)
        // ═══════════════════════════════════════════════════════

        private void CalculateIndicators()
        {
            if (_quotes.Count < Math.Max(EMASlowPeriod, StochKPeriod) + 10)
            {
                Logger.Debug($"[SCALPER 3M] ⚠️  Chưa đủ bars để tính indicators ({_quotes.Count})");
                return;
            }

            try
            {
                // EMA Fast & Slow
                _emaFastResults = _quotes.GetEma(EMAFastPeriod).ToList();
                _emaSlowResults = _quotes.GetEma(EMASlowPeriod).ToList();

                // RSI
                _rsiResults = _quotes.GetRsi(RSIPeriod).ToList();

                // Stochastic
                _stochResults = _quotes.GetStoch(
                    lookbackPeriods: StochKPeriod,
                    signalPeriods: StochSignalPeriod,
                    smoothPeriods: StochSmoothPeriod
                ).ToList();

                // VWAP
                _vwapResults = _quotes.GetVwap().ToList();

                Logger.Debug($"[SCALPER 3M] ✅ Indicators calculated");
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER 3M] ❌ Lỗi tính indicators: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // ENTRY LOGIC
        // ═══════════════════════════════════════════════════════

        private async Task CheckEntryConditionsAsync()
        {
            // Time filter
            if (!IsWithinTradingHours()) return;
            if (IsNearMarketClose()) return;

            // Check if indicators are ready
            if (_emaFastResults == null || _emaSlowResults == null ||
                _rsiResults == null || _stochResults == null || _vwapResults == null)
            {
                return;
            }

            if (_emaFastResults.Count < 2 || _emaSlowResults.Count < 2)
            {
                return;
            }

            // Get latest values (skip nulls)
            var emaFastCurrent = _emaFastResults.LastOrDefault(x => x.Ema.HasValue)?.Ema;
            var emaFastPrev = _emaFastResults.TakeLast(2).FirstOrDefault(x => x.Ema.HasValue)?.Ema;
            var emaSlowCurrent = _emaSlowResults.LastOrDefault(x => x.Ema.HasValue)?.Ema;
            var emaSlowPrev = _emaSlowResults.TakeLast(2).FirstOrDefault(x => x.Ema.HasValue)?.Ema;

            var rsiCurrent = _rsiResults.LastOrDefault(x => x.Rsi.HasValue)?.Rsi;
            var stochCurrent = _stochResults.LastOrDefault(x => x.K.HasValue && x.D.HasValue);
            var vwapCurrent = _vwapResults.LastOrDefault(x => x.Vwap.HasValue)?.Vwap;

            if (!emaFastCurrent.HasValue || !emaFastPrev.HasValue ||
                !emaSlowCurrent.HasValue || !emaSlowPrev.HasValue ||
                !rsiCurrent.HasValue || stochCurrent == null ||
                !stochCurrent.K.HasValue || !stochCurrent.D.HasValue ||
                !vwapCurrent.HasValue)
            {
                return;
            }

            var closeCurrent = last_tick.matchPrice;

            // Convert to decimal
            var emaFastCurrentDec = (decimal)emaFastCurrent.Value;
            var emaFastPrevDec = (decimal)emaFastPrev.Value;
            var emaSlowCurrentDec = (decimal)emaSlowCurrent.Value;
            var emaSlowPrevDec = (decimal)emaSlowPrev.Value;
            var rsiCurrentDec = (decimal)rsiCurrent.Value;
            var stochKDec = (decimal)stochCurrent.K.Value;
            var stochDDec = (decimal)stochCurrent.D.Value;
            var vwapCurrentDec = (decimal)vwapCurrent.Value;

            // Detect EMA crossover
            bool emaCrossUp = emaFastPrevDec <= emaSlowPrevDec && emaFastCurrentDec > emaSlowCurrentDec;
            bool emaCrossDown = emaFastPrevDec >= emaSlowPrevDec && emaFastCurrentDec < emaSlowCurrentDec;

            // BUY Signal
            bool buySignal = emaCrossUp &&
                           rsiCurrentDec > RSIBullish &&
                           stochKDec > stochDDec &&
                           closeCurrent > vwapCurrentDec;

            // SHORT Signal
            bool shortSignal = emaCrossDown &&
                             rsiCurrentDec < RSIBullish &&
                             stochKDec < stochDDec &&
                             closeCurrent < vwapCurrentDec;

            // ExRem logic
            if (buySignal && !_lastBuySignal)
            {
                Logger.Success($"[SCALPER 3M] 🟢 BUY SIGNAL:");
                Logger.Info($"[SCALPER 3M]    EMA Cross Up: {emaFastCurrentDec:F2} > {emaSlowCurrentDec:F2}");
                Logger.Info($"[SCALPER 3M]    RSI: {rsiCurrentDec:F2} > {RSIBullish}");
                Logger.Info($"[SCALPER 3M]    Stoch: K({stochKDec:F2}) > D({stochDDec:F2})");
                Logger.Info($"[SCALPER 3M]    Price: {closeCurrent:F2} > VWAP({vwapCurrentDec:F2})");

                await ExecuteEntry("LONG", closeCurrent);
                _lastBuySignal = true;
                _lastSellSignal = false;
            }
            else if (shortSignal && !_lastSellSignal)
            {
                Logger.Success($"[SCALPER 3M] 🔴 SHORT SIGNAL:");
                Logger.Info($"[SCALPER 3M]    EMA Cross Down: {emaFastCurrentDec:F2} < {emaSlowCurrentDec:F2}");
                Logger.Info($"[SCALPER 3M]    RSI: {rsiCurrentDec:F2} < {RSIBullish}");
                Logger.Info($"[SCALPER 3M]    Stoch: K({stochKDec:F2}) < D({stochDDec:F2})");
                Logger.Info($"[SCALPER 3M]    Price: {closeCurrent:F2} < VWAP({vwapCurrentDec:F2})");

                await ExecuteEntry("SHORT", closeCurrent);
                _lastSellSignal = true;
                _lastBuySignal = false;
            }
        }

        private async Task ExecuteEntry(string side, decimal currentPrice)
        {
            Logger.Success($"[SCALPER 3M] ╔═══════════════════════════════════════╗");
            Logger.Success($"[SCALPER 3M] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[SCALPER 3M] ╚═══════════════════════════════════════╝");

            _entryPrice = currentPrice;

            if (side == "LONG")
            {
                _targetPrice = _entryPrice + TakeProfit;
                _stopLossPrice = _entryPrice - StopLoss;
            }
            else
            {
                _targetPrice = _entryPrice - TakeProfit;
                _stopLossPrice = _entryPrice + StopLoss;
            }

            Logger.Info($"[SCALPER 3M] 📊 ENTRY DETAILS:");
            Logger.Info($"[SCALPER 3M]    Entry Price:    {_entryPrice:F2}");
            Logger.Info($"[SCALPER 3M]    Target:         {_targetPrice:F2} ({(side == "LONG" ? "+" : "-")}{TakeProfit:F1} pts)");
            Logger.Info($"[SCALPER 3M]    Stop Loss:      {_stopLossPrice:F2} ({(side == "LONG" ? "-" : "+")}{StopLoss:F1} pts)");

            _soundManager.PlaySound("open_deal");

            bool success = await PlaceOrderAsync(side, currentPrice);

            if (success)
            {
                if (side == "LONG")
                    _hasLongPosition = true;
                else
                    _hasShortPosition = true;

                _positionEntryTime = DateTime.Now;
                _lastTradeTime = DateTime.Now;

                Logger.Success($"[SCALPER 3M] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");
            }
            else
            {
                Logger.Error($"[SCALPER 3M] ❌ FAILED TO OPEN POSITION");
                _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // EXIT LOGIC
        // ═══════════════════════════════════════════════════════

        private void CheckExitConditions()
        {
            var currentPrice = _latestTick!.matchPrice;
            if (currentPrice == 0) { currentPrice = _currentPrice; }

            // Force close near market close
            if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
            {
                Logger.Warning($"[SCALPER 3M] ⏰ FORCE CLOSE - Near market close");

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

            // Check for signal reversal
            bool emaCrossDown = false;
            bool emaCrossUp = false;

            if (_emaFastResults != null && _emaSlowResults != null &&
                _emaFastResults.Count >= 2 && _emaSlowResults.Count >= 2)
            {
                var emaFastCurrent = _emaFastResults.LastOrDefault(x => x.Ema.HasValue)?.Ema;
                var emaFastPrev = _emaFastResults.TakeLast(2).FirstOrDefault(x => x.Ema.HasValue)?.Ema;
                var emaSlowCurrent = _emaSlowResults.LastOrDefault(x => x.Ema.HasValue)?.Ema;
                var emaSlowPrev = _emaSlowResults.TakeLast(2).FirstOrDefault(x => x.Ema.HasValue)?.Ema;

                if (emaFastCurrent.HasValue && emaFastPrev.HasValue &&
                    emaSlowCurrent.HasValue && emaSlowPrev.HasValue)
                {
                    emaCrossDown = emaFastPrev >= emaSlowPrev && emaFastCurrent < emaSlowCurrent;
                    emaCrossUp = emaFastPrev <= emaSlowPrev && emaFastCurrent > emaSlowCurrent;
                }
            }

            // LONG position exit
            if (_hasLongPosition)
            {
                var currentPnL = currentPrice - _entryPrice - _tradingFee;

                // 1. Take profit
                if (currentPrice >= _targetPrice)
                {
                    Logger.Success($"[SCALPER 3M] 🎯 TAKE PROFIT: {currentPrice:F2} >= {_targetPrice:F2}");
                    ClosePosition("Take Profit", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 2. Stop loss
                if (currentPrice <= _stopLossPrice)
                {
                    Logger.Warning($"[SCALPER 3M] 🛑 STOP LOSS: {currentPrice:F2} <= {_stopLossPrice:F2}");
                    ClosePosition("Stop Loss", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 3. Signal reversal (EMA cross down)
                if (emaCrossDown)
                {
                    Logger.Warning($"[SCALPER 3M] ⚠️  EMA CROSS DOWN - Exit LONG");
                    ClosePosition("Signal Reversal", currentPrice, currentPnL, "LONG");
                    return;
                }
            }

            // SHORT position exit
            if (_hasShortPosition)
            {
                var currentPnL = _entryPrice - currentPrice - _tradingFee;

                // 1. Take profit
                if (currentPrice <= _targetPrice)
                {
                    Logger.Success($"[SCALPER 3M] 🎯 TAKE PROFIT: {currentPrice:F2} <= {_targetPrice:F2}");
                    ClosePosition("Take Profit", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 2. Stop loss
                if (currentPrice >= _stopLossPrice)
                {
                    Logger.Warning($"[SCALPER 3M] 🛑 STOP LOSS: {currentPrice:F2} >= {_stopLossPrice:F2}");
                    ClosePosition("Stop Loss", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 3. Signal reversal (EMA cross up)
                if (emaCrossUp)
                {
                    Logger.Warning($"[SCALPER 3M] ⚠️  EMA CROSS UP - Exit SHORT");
                    ClosePosition("Signal Reversal", currentPrice, currentPnL, "SHORT");
                    return;
                }
            }
        }

        private async void ClosePosition(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[SCALPER 3M] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[SCALPER 3M] ║   *** {reason} - WIN ***          ║");
                _winTrades++;
            }
            else
            {
                Logger.Warning($"[SCALPER 3M] ║   *** {reason} - LOSS ***         ║");
                _lossTrades++;
            }

            Logger.Info($"[SCALPER 3M] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[SCALPER 3M] 📊 EXIT DETAILS:");
            Logger.Info($"[SCALPER 3M]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[SCALPER 3M]    Exit:      {exitPrice:F2}");
            Logger.Info($"[SCALPER 3M]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[SCALPER 3M]    Hold Time: {holdTime:F0}s");

            _soundManager.PlaySound("close_deal");

            string closeSide = side == "LONG" ? "SHORT" : "LONG";
            bool success = await PlaceOrderAsync(closeSide, exitPrice);

            if (success)
            {
                _hasLongPosition = false;
                _hasShortPosition = false;
                _lastBuySignal = false;
                _lastSellSignal = false;

                _totalTrades++;
                _totalProfit += pnl;

                DisplayStatistics();
            }
            else
            {
                Logger.Error($"[SCALPER 3M] ❌ FAILED TO CLOSE POSITION");
                _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // ORDER EXECUTION
        // ═══════════════════════════════════════════════════════

        private void ValidatePlatform()
        {
            if (Platform == TradingPlatform.DNSE && _dnseClient == null)
                throw new InvalidOperationException("DNSE Client is required");

            if (Platform == TradingPlatform.Entrade && _entradeClient == null)
                throw new InvalidOperationException("Entrade Client is required");
        }

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[SCALPER 3M] 🔍 Đang kiểm tra lệnh mở sẵn...");

                if (Platform == TradingPlatform.DNSE)
                    await CheckAndRestoreDNSE();

                if (Platform == TradingPlatform.Entrade)
                    await CheckAndRestoreEntrade();

                if (!_hasLongPosition && !_hasShortPosition)
                    Logger.Success($"[SCALPER 3M] ✅ Không có lệnh mở sẵn");
                else
                {
                    Logger.Success($"\n[SCALPER 3M] ✅ Đã restore xong!");
                    _soundManager.PlaySound("open_deal");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER 3M] ❌ Lỗi restore: {ex.Message}");
                throw;
            }
        }

        private async Task CheckAndRestoreDNSE()
        {
            _currentDeal_DNSE = await _dnseClient?.GetActiveDealAsync();

            if (_currentDeal_DNSE != null)
            {
                Logger.Warning($"\n[SCALPER 3M] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                Logger.Info($"[SCALPER 3M]    Side: {_currentDeal_DNSE.Side}");
                Logger.Info($"[SCALPER 3M]    Entry: {_currentDeal_DNSE.BreakEvenPrice:N2}");

                if (_currentDeal_DNSE.Side == "NB")
                    await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice);
                else if (_currentDeal_DNSE.Side == "NS")
                    await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice);
            }
        }

        private async Task CheckAndRestoreEntrade()
        {
            _currentDeal_Entrade = await _entradeClient?.GetActiveDealAsync(
                _entradeClient.InvestorAccountId.ToString(), is_demo);

            if (_currentDeal_Entrade != null)
            {
                Logger.Warning($"\n[SCALPER 3M] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                Logger.Info($"[SCALPER 3M]    Side: {_currentDeal_Entrade.Side}");
                Logger.Info($"[SCALPER 3M]    Entry: {_currentDeal_Entrade.BreakEvenPrice:N2}");

                if (_currentDeal_Entrade.Side == "NB")
                    await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice);
                else if (_currentDeal_Entrade.Side == "NS")
                    await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice);
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice)
        {
            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + TakeProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;
            _lastBuySignal = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[SCALPER 3M] ✅ LONG position restored!");
            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice)
        {
            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - TakeProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;
            _lastSellSignal = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[SCALPER 3M] ✅ SHORT position restored!");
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
                    default:
                        return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[SCALPER 3M] ❌ Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price)
        {
            if (_dnseClient == null) return false;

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
                Logger.Success($"[SCALPER 3M] ✅ DNSE - Đặt lệnh {side} thành công!");
                _currentDeal_DNSE = result;
                return true;
            }

            return false;
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price)
        {
            if (_entradeClient == null) return false;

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
                Logger.Success($"[SCALPER 3M] ✅ Entrade - Đặt lệnh {side} thành công!");
                _currentDeal_Entrade = result;
                return true;
            }

            return false;
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;

            Logger.Info($"[SCALPER 3M] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER 3M] 📊 STATISTICS");
            Logger.Info($"[SCALPER 3M] ═══════════════════════════════════════");
            Logger.Info($"[SCALPER 3M] Total Trades:      {_totalTrades}");
            Logger.Info($"[SCALPER 3M] Win Trades:        {_winTrades}");
            Logger.Info($"[SCALPER 3M] Loss Trades:       {_lossTrades}");
            Logger.Info($"[SCALPER 3M] Win Rate:          {winRate:F2}%");
            Logger.Info($"[SCALPER 3M] Total Profit:      {_totalProfit:N2} points");
            Logger.Info($"[SCALPER 3M] ═══════════════════════════════════════");
        }

        private bool IsWithinTradingHours()
        {
            if (!EnableTimeFilter) return true;

            var now = DateTime.Now;

            if (ExcludedDays.Length > 0 && ExcludedDays.Contains(now.DayOfWeek.ToString()))
                return false;

            if (ExcludedHours.Length > 0 && ExcludedHours.Contains(now.Hour))
                return false;

            if (!TimeSpan.TryParse(TradingStartTime, out var start) ||
                !TimeSpan.TryParse(TradingEndTime, out var end))
                return true;

            var current = now.TimeOfDay;
            return current >= start && current <= end;
        }

        private bool IsNearMarketClose()
        {
            if (!EnableTimeFilter) return false;

            if (!TimeSpan.TryParse(TradingEndTime, out var end))
                return false;

            var current = DateTime.Now.TimeOfDay;
            var closeTime = end.Subtract(TimeSpan.FromMinutes(CloseBeforeEndMinutes));

            return current >= closeTime && current < end;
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

        public void LoadConfiguration(string configName = "Scalper3m")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[SCALPER 3M] ⚠️  Using default config");
                return;
            }

            Logger.Info($"[SCALPER 3M] 📥 Loading configuration...");

            // Trading settings
            Symbol = config.GetString("symbol", Symbol);
            _platformStr = config.GetString("platform", _platformStr);
            Volume = config.GetInt("volume", Volume);
            MaxOpenPositions = config.GetInt("maxOpenPositions", MaxOpenPositions);
            OrderType = config.GetString("orderType", OrderType);
            is_demo = config.GetBool("isDemo", is_demo);
            enableSound = config.GetBool("enableSound", enableSound);

            // Strategy parameters
            Resolution = config.GetString("Resolution", Resolution);
            EMAFastPeriod = config.GetInt("emaFastPeriod", EMAFastPeriod);
            EMASlowPeriod = config.GetInt("emaSlowPeriod", EMASlowPeriod);
            RSIPeriod = config.GetInt("rsiPeriod", RSIPeriod);
            RSIBullish = config.GetDecimal("rsiBullish", RSIBullish);
            StochKPeriod = config.GetInt("stochKPeriod", StochKPeriod);
            StochSignalPeriod = config.GetInt("stochSignalPeriod", StochSignalPeriod);
            StochSmoothPeriod = config.GetInt("stochSmoothPeriod", StochSmoothPeriod);
            TakeProfit = config.GetDecimal("takeProfit", TakeProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            BarsToLoad = config.GetInt("barsToLoad", BarsToLoad);

            // Time filter
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[SCALPER 3M] ✅ Configuration loaded!");
        }
    }
}
