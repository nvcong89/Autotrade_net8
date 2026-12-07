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
    /// RSITrendBot - RSI Distribution Trend Recognition Strategy
    /// 
    /// CHIẾN THUẬT:
    /// 1. Phân tích phân phối RSI trong lookback period
    /// 2. Xác định trend dựa trên distribution pattern:
    ///    - UPTREND: RSI tập trung ở vùng cao (>50), ít xuống vùng thấp
    ///    - DOWNTREND: RSI tập trung ở vùng thấp (<50), ít lên vùng cao
    ///    - RANGING: RSI phân bố đều, không có xu hướng rõ ràng
    /// 3. Sử dụng statistical measures:
    ///    - Mean RSI: Trung bình RSI trong period
    ///    - RSI Std Dev: Độ lệch chuẩn (volatility)
    ///    - Skewness: Độ lệch phân phối (positive = uptrend, negative = downtrend)
    ///    - Percentile analysis: % thời gian RSI ở các vùng
    /// 4. Entry khi trend rõ ràng + RSI pullback về mean
    /// 5. Exit khi trend distribution thay đổi
    /// 
    /// ENTRY CONDITIONS:
    /// LONG:
    /// - Mean RSI > 50 (bullish bias)
    /// - Skewness > threshold (distribution lệch về vùng cao)
    /// - % time RSI > 60 >= threshold
    /// - Current RSI pullback về mean (buy the dip)
    /// - RSI not overbought (< 70)
    /// 
    /// SHORT:
    /// - Mean RSI < 50 (bearish bias)
    /// - Skewness < -threshold (distribution lệch về vùng thấp)
    /// - % time RSI < 40 >= threshold
    /// - Current RSI pullback về mean (sell the rally)
    /// - RSI not oversold (> 30)
    /// 
    /// EXIT CONDITIONS:
    /// - Distribution pattern reversal
    /// - Target profit reached
    /// - Stop loss hit
    /// - Time-based exit
    /// </summary>
    public class RSITrendBot : TradingBot
    {
        public string botName = "RSITrendBot";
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
            Entrade,
            Both
        }

        public string _platformStr { get; set; } = "entrade";
        public TradingPlatform Platform { get; set; } = TradingPlatform.Entrade;

        // ═══════════════════════════════════════════════════════
        // STRATEGY PARAMETERS - RSI TREND DISTRIBUTION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// RSI Period
        /// </summary>
        public int RSIPeriod { get; set; } = 14;

        /// <summary>
        /// Lookback period for distribution analysis (bars)
        /// </summary>
        public int DistributionLookback { get; set; } = 50;

        /// <summary>
        /// Minimum skewness for trend confirmation
        /// Positive = uptrend, Negative = downtrend
        /// </summary>
        public decimal MinSkewness { get; set; } = 0.3m;

        /// <summary>
        /// Minimum % time RSI in trend zone
        /// For LONG: % time RSI > 60
        /// For SHORT: % time RSI < 40
        /// </summary>
        public decimal MinTrendPercentage { get; set; } = 40m; // 40%

        /// <summary>
        /// RSI overbought level
        /// </summary>
        public decimal RSIOverbought { get; set; } = 70;

        /// <summary>
        /// RSI oversold level
        /// </summary>
        public decimal RSIOversold { get; set; } = 30;

        /// <summary>
        /// RSI pullback threshold (distance from mean)
        /// Entry when RSI within this range from mean
        /// </summary>
        public decimal PullbackThreshold { get; set; } = 5m;

        /// <summary>
        /// Minimum RSI standard deviation (volatility filter)
        /// Too low = ranging market, avoid trading
        /// </summary>
        public decimal MinRSIStdDev { get; set; } = 8m;

        /// <summary>
        /// Maximum RSI standard deviation
        /// Too high = choppy market, avoid trading
        /// </summary>
        public decimal MaxRSIStdDev { get; set; } = 20m;

        /// <summary>
        /// Target profit (points)
        /// </summary>
        public decimal TargetProfit { get; set; } = 5.0m;

        /// <summary>
        /// Stop loss (points)
        /// </summary>
        public decimal StopLoss { get; set; } = 3.0m;

        /// <summary>
        /// Maximum hold time (seconds)
        /// </summary>
        public int MaxHoldTimeSeconds { get; set; } = 600; // 10 minutes

        /// <summary>
        /// Cooldown between trades (seconds)
        /// </summary>
        public int TradeCooldownSeconds { get; set; } = 30;

        /// <summary>
        /// Bar period for analysis (minutes)
        /// </summary>
        public int BarPeriodMinutes { get; set; } = 3;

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
        private decimal _targetPrice = 0;
        private decimal _stopLossPrice = 0;
        private decimal _currentPrice = 0;

        // Position Management
        private bool _hasLongPosition = false;
        private bool _hasShortPosition = false;
        private Deal? _currentDeal_DNSE;
        private Deal? _currentDeal_Entrade;
        private bool _positionRestored = false;

        // Signal tracking
        private bool _lastBuySignal = false;
        private bool _lastSellSignal = false;

        // RSI Distribution tracking
        private decimal _lastMeanRSI = 50;
        private decimal _lastRSIStdDev = 0;
        private decimal _lastSkewness = 0;
        private decimal _lastTrendPercentage = 0;
        private string _lastTrendType = "RANGING";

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
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public RSITrendBot(SoundManager soundManager, DNSEClient? dnseClient = null, EntradeClient? entradeClient = null)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
            _entradeClient = entradeClient;

            // Set bar period
            base.BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);
        }

        // ═══════════════════════════════════════════════════════
        // LIFECYCLE METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnStart()
        {
            base.OnStart();

            Platform = ParseTradingPlatform(_platformStr);

            BarPeriodMinutes = ConfigLoader.ConvertTimeFrameToBarPeriodMinutes(Timeframe);

            Logger.Success($"[RSI TREND] ═══════════════════════════════════════");
            Logger.Success($"[RSI TREND] 🎯 Khởi động RSI Trend Distribution Bot");
            Logger.Success($"[RSI TREND] ═══════════════════════════════════════");
            Logger.Info($"[RSI TREND] Platform: {Platform}");
            Logger.Info($"[RSI TREND] Symbol: {Symbol}");
            Logger.Info($"[RSI TREND] Timeframe: {BarPeriodMinutes} minutes");
            Logger.Info($"[RSI TREND] Volume: {Volume} HĐ");
            Logger.Success($"[RSI TREND] ═══════════════════════════════════════");
            Logger.Info($"[RSI TREND] 📊 STRATEGY PARAMETERS:");
            Logger.Info($"[RSI TREND]    RSI Period: {RSIPeriod}");
            Logger.Info($"[RSI TREND]    Distribution Lookback: {DistributionLookback} bars");
            Logger.Info($"[RSI TREND]    Min Skewness: {MinSkewness:F2}");
            Logger.Info($"[RSI TREND]    Min Trend %: {MinTrendPercentage:F0}%");
            Logger.Info($"[RSI TREND]    RSI Levels: {RSIOversold}/{RSIOverbought}");
            Logger.Info($"[RSI TREND]    Pullback Threshold: {PullbackThreshold:F1}");
            Logger.Info($"[RSI TREND]    RSI StdDev Range: {MinRSIStdDev:F1}-{MaxRSIStdDev:F1}");
            Logger.Info($"[RSI TREND]    Target/SL: {TargetProfit:F1}/{StopLoss:F1} points");
            Logger.Info($"[RSI TREND]    Max Hold: {MaxHoldTimeSeconds}s");

            if (EnableTimeFilter)
            {
                Logger.Info($"[RSI TREND] Time Filter: {TradingStartTime} - {TradingEndTime}");
                if (!IsWithinTradingHours())
                {
                    var timeUntilStart = GetTimeUntilTradingStarts();
                    if (timeUntilStart.HasValue)
                        Logger.Warning($"[RSI TREND] ⏰ Trading will start in {timeUntilStart.Value:hh\\:mm\\:ss}");
                }
                else
                {
                    Logger.Success($"[RSI TREND] ✅ Within trading hours");
                }
            }

            Logger.Success($"[RSI TREND] ═══════════════════════════════════════\n");

            ValidatePlatform();

            // Load historical data
            LoadHistoricalDataAsync().Wait();

            // Restore existing positions
            RestoreExistingPositions().Wait();
        }

        protected override void OnStop()
        {
            base.OnStop();
            Logger.Warning($"[RSI TREND] ⏹️  Bot đã dừng");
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

            Logger.Info($"[RSI TREND] 📊 Bar: O:{closedBar.Open:N2} H:{closedBar.High:N2} L:{closedBar.Low:N2} C:{closedBar.Close:N2}");

            // Need enough data for distribution analysis
            if (_bars.Count < RSIPeriod + DistributionLookback + 10)
            {
                Logger.Info($"[RSI TREND] Đang thu thập dữ liệu... ({_bars.Count} bars)");
                return;
            }

            try
            {
                // Analyze RSI distribution
                var distribution = AnalyzeRSIDistribution();

                if (distribution != null)
                {
                    Logger.Info($"[RSI TREND] 📊 {distribution.ToCompactString()}");

                    // Check entry conditions if no position
                    if (!_hasLongPosition && !_hasShortPosition)
                    {
                        CheckEntryConditions(distribution, closedBar);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ Lỗi khi xử lý bar: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // RSI DISTRIBUTION ANALYSIS
        // ═══════════════════════════════════════════════════════

        private RSIDistributionData? AnalyzeRSIDistribution()
        {
            // Convert bars to quotes
            var quotes = _bars.Select(b => new Quote
            {
                Date = b.OpenTime,
                Open = b.Open,
                High = b.High,
                Low = b.Low,
                Close = b.Close,
                Volume = b.Volume
            }).ToList();

            // Calculate RSI
            var rsiResults = quotes.GetRsi(RSIPeriod).ToList();
            var rsiValues = rsiResults.Select(r => (decimal)(r.Rsi ?? 50)).ToList();

            // Get lookback period
            var lookbackStart = Math.Max(0, rsiValues.Count - DistributionLookback);
            var recentRSI = rsiValues.Skip(lookbackStart).ToList();

            if (recentRSI.Count < DistributionLookback / 2)
                return null;

            // Calculate distribution statistics
            var meanRSI = recentRSI.Average();
            var variance = recentRSI.Select(x => (x - meanRSI) * (x - meanRSI)).Average();
            var stdDev = (decimal)Math.Sqrt((double)variance);

            // Calculate skewness
            var skewness = CalculateSkewness(recentRSI, meanRSI, stdDev);

            // Calculate percentile distributions
            var countAbove60 = recentRSI.Count(x => x > 60);
            var countBelow40 = recentRSI.Count(x => x < 40);
            var countInRange = recentRSI.Count(x => x >= 40 && x <= 60);

            var pctAbove60 = (decimal)countAbove60 / recentRSI.Count * 100;
            var pctBelow40 = (decimal)countBelow40 / recentRSI.Count * 100;
            var pctInRange = (decimal)countInRange / recentRSI.Count * 100;

            // Determine trend type
            string trendType = "RANGING";
            if (meanRSI > 50 && skewness > MinSkewness && pctAbove60 >= MinTrendPercentage)
            {
                trendType = "UPTREND";
            }
            else if (meanRSI < 50 && skewness < -MinSkewness && pctBelow40 >= MinTrendPercentage)
            {
                trendType = "DOWNTREND";
            }

            var currentRSI = rsiValues.Last();

            var distribution = new RSIDistributionData
            {
                CurrentRSI = currentRSI,
                MeanRSI = meanRSI,
                StdDev = stdDev,
                Skewness = skewness,
                PercentAbove60 = pctAbove60,
                PercentBelow40 = pctBelow40,
                PercentInRange = pctInRange,
                TrendType = trendType,
                DistanceFromMean = currentRSI - meanRSI
            };

            // Update tracking
            _lastMeanRSI = meanRSI;
            _lastRSIStdDev = stdDev;
            _lastSkewness = skewness;
            _lastTrendPercentage = trendType == "UPTREND" ? pctAbove60 : pctBelow40;
            _lastTrendType = trendType;

            return distribution;
        }

        private decimal CalculateSkewness(List<decimal> values, decimal mean, decimal stdDev)
        {
            if (stdDev == 0) return 0;

            var n = values.Count;
            var sum = values.Sum(x => (decimal)Math.Pow((double)((x - mean) / stdDev), 3));

            return sum / n;
        }

        // ═══════════════════════════════════════════════════════
        // ENTRY LOGIC
        // ═══════════════════════════════════════════════════════

        private void CheckEntryConditions(RSIDistributionData distribution, Bar bar)
        {
            // ✅ CHECK TIME FILTER
            if (!IsWithinTradingHours())
                return;

            if (IsNearMarketClose())
            {
                Logger.Debug($"[RSI TREND] ⏰ Near market close - No new entries");
                return;
            }

            // Check cooldown
            if ((DateTime.Now - _lastTradeTime).TotalSeconds < TradeCooldownSeconds)
                return;

            // Pre-filters
            if (!PassPreFilters(distribution))
                return;

            // Analyze signals
            var signal = AnalyzeSignal(distribution);

            if (signal != null)
            {
                _totalSignals++;

                if (ValidateSignal(signal, distribution))
                {
                    ExecuteEntry(signal, bar.Close, distribution);
                }
                else
                {
                    _filteredSignals++;
                }
            }
        }

        private bool PassPreFilters(RSIDistributionData distribution)
        {
            // 1. Check RSI volatility (avoid ranging/choppy markets)
            if (distribution.StdDev < MinRSIStdDev)
            {
                Logger.Debug($"[RSI TREND] ❌ RSI StdDev too low (ranging): {distribution.StdDev:F2}");
                return false;
            }

            if (distribution.StdDev > MaxRSIStdDev)
            {
                Logger.Debug($"[RSI TREND] ❌ RSI StdDev too high (choppy): {distribution.StdDev:F2}");
                return false;
            }

            // 2. Check if trend is clear (not ranging)
            if (distribution.TrendType == "RANGING")
            {
                Logger.Debug($"[RSI TREND] ❌ No clear trend (ranging market)");
                return false;
            }

            return true;
        }

        private string? AnalyzeSignal(RSIDistributionData distribution)
        {
            // ═══════════════════════════════════════════════════════
            // LONG SIGNAL
            // ═══════════════════════════════════════════════════════
            if (distribution.TrendType == "UPTREND")
            {
                // Check pullback condition
                bool isPullback = distribution.DistanceFromMean < 0 &&
                                 Math.Abs(distribution.DistanceFromMean) <= PullbackThreshold;

                // Check not overbought
                bool notOverbought = distribution.CurrentRSI < RSIOverbought;

                if (isPullback && notOverbought)
                {
                    Logger.Info($"[RSI TREND] 🟢 LONG SIGNAL DETECTED");
                    Logger.Info($"[RSI TREND]    Trend: {distribution.TrendType}");
                    Logger.Info($"[RSI TREND]    Mean RSI: {distribution.MeanRSI:F2}");
                    Logger.Info($"[RSI TREND]    Current RSI: {distribution.CurrentRSI:F2}");
                    Logger.Info($"[RSI TREND]    Pullback: {distribution.DistanceFromMean:F2}");
                    Logger.Info($"[RSI TREND]    Skewness: {distribution.Skewness:F3}");
                    Logger.Info($"[RSI TREND]    % Above 60: {distribution.PercentAbove60:F1}%");

                    return "LONG";
                }
            }

            // ═══════════════════════════════════════════════════════
            // SHORT SIGNAL
            // ═══════════════════════════════════════════════════════
            if (distribution.TrendType == "DOWNTREND")
            {
                // Check pullback condition
                bool isPullback = distribution.DistanceFromMean > 0 &&
                                 distribution.DistanceFromMean <= PullbackThreshold;

                // Check not oversold
                bool notOversold = distribution.CurrentRSI > RSIOversold;

                if (isPullback && notOversold)
                {
                    Logger.Info($"[RSI TREND] 🔴 SHORT SIGNAL DETECTED");
                    Logger.Info($"[RSI TREND]    Trend: {distribution.TrendType}");
                    Logger.Info($"[RSI TREND]    Mean RSI: {distribution.MeanRSI:F2}");
                    Logger.Info($"[RSI TREND]    Current RSI: {distribution.CurrentRSI:F2}");
                    Logger.Info($"[RSI TREND]    Pullback: {distribution.DistanceFromMean:F2}");
                    Logger.Info($"[RSI TREND]    Skewness: {distribution.Skewness:F3}");
                    Logger.Info($"[RSI TREND]    % Below 40: {distribution.PercentBelow40:F1}%");

                    return "SHORT";
                }
            }

            return null;
        }

        private bool ValidateSignal(string direction, RSIDistributionData distribution)
        {
            // 1. ExRem logic
            if (direction == "LONG" && _lastBuySignal)
            {
                Logger.Info($"[RSI TREND] ❌ Already had buy signal");
                return false;
            }
            else if (direction == "SHORT" && _lastSellSignal)
            {
                Logger.Info($"[RSI TREND] ❌ Already had sell signal");
                return false;
            }

            // 2. Check RSI extreme levels
            if (direction == "LONG" && distribution.CurrentRSI > RSIOverbought)
            {
                Logger.Info($"[RSI TREND] ❌ RSI overbought: {distribution.CurrentRSI:F2}");
                return false;
            }
            else if (direction == "SHORT" && distribution.CurrentRSI < RSIOversold)
            {
                Logger.Info($"[RSI TREND] ❌ RSI oversold: {distribution.CurrentRSI:F2}");
                return false;
            }

            // 3. Check trend strength
            if (direction == "LONG" && distribution.PercentAbove60 < MinTrendPercentage)
            {
                Logger.Info($"[RSI TREND] ❌ Uptrend not strong enough: {distribution.PercentAbove60:F1}%");
                return false;
            }
            else if (direction == "SHORT" && distribution.PercentBelow40 < MinTrendPercentage)
            {
                Logger.Info($"[RSI TREND] ❌ Downtrend not strong enough: {distribution.PercentBelow40:F1}%");
                return false;
            }

            return true;
        }

        private async void ExecuteEntry(string side, decimal currentPrice, RSIDistributionData distribution)
        {
            Logger.Success($"[RSI TREND] ╔═══════════════════════════════════════╗");
            Logger.Success($"[RSI TREND] ║     *** {side} ENTRY ***              ║");
            Logger.Success($"[RSI TREND] ╚═══════════════════════════════════════╝");

            // Calculate prices
            _entryPrice = currentPrice;

            if (side == "LONG")
            {
                _targetPrice = _entryPrice + TargetProfit;
                _stopLossPrice = _entryPrice - StopLoss;
            }
            else
            {
                _targetPrice = _entryPrice - TargetProfit;
                _stopLossPrice = _entryPrice + StopLoss;
            }

            // Log entry details
            Logger.Info($"[RSI TREND] 📊 ENTRY DETAILS:");
            Logger.Info($"[RSI TREND]    Entry Price:    {_entryPrice:F2}");
            Logger.Info($"[RSI TREND]    Target:         {_targetPrice:F2} ({(side == "LONG" ? "+" : "-")}{TargetProfit:F1} pts)");
            Logger.Info($"[RSI TREND]    Stop Loss:      {_stopLossPrice:F2} ({(side == "LONG" ? "-" : "+")}{StopLoss:F1} pts)");
            Logger.Info($"[RSI TREND]    Trend:          {distribution.TrendType}");
            Logger.Info($"[RSI TREND]    Current RSI:    {distribution.CurrentRSI:F2}");
            Logger.Info($"[RSI TREND]    Mean RSI:       {distribution.MeanRSI:F2}");
            Logger.Info($"[RSI TREND]    Skewness:       {distribution.Skewness:F3}");
            Logger.Info($"[RSI TREND]    StdDev:         {distribution.StdDev:F2}");

            if (enableSound)
                _soundManager.PlaySound("open_deal");

            // Execute trade
            decimal orderPrice = side == "LONG" ? currentPrice + 0.0m : currentPrice - 0.0m;
            bool success = await PlaceOrderAsync(side, orderPrice);

            if (success)
            {
                if (side == "LONG")
                {
                    _hasLongPosition = true;
                    _lastBuySignal = true;
                    _lastSellSignal = false;
                }
                else
                {
                    _hasShortPosition = true;
                    _lastSellSignal = true;
                    _lastBuySignal = false;
                }

                _positionEntryTime = DateTime.Now;
                _lastTradeTime = DateTime.Now;

                Logger.Success($"[RSI TREND] ✅ POSITION OPENED: {side} @ {_entryPrice:F2}");
            }
            else
            {
                Logger.Error($"[RSI TREND] ❌ FAILED TO OPEN POSITION");
                if (enableSound)
                    _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // EXIT LOGIC
        // ═══════════════════════════════════════════════════════

        private void CheckExitConditions(TickData tick)
        {
            var currentPrice = tick?.matchPrice?? 0;
            if(currentPrice == 0) { currentPrice = _currentPrice; }
            ;
            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            // ✅ FORCE CLOSE IF NEAR MARKET CLOSE
            if (IsNearMarketClose() && (_hasLongPosition || _hasShortPosition))
            {
                Logger.Warning($"[RSI TREND] ⏰ FORCE CLOSE - Near market close");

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

            // === LONG POSITION EXIT ===
            if (_hasLongPosition)
            {
                var currentPnL = currentPrice - _entryPrice - _tradingFee;

                // 1. Target profit reached
                if (currentPrice >= _targetPrice)
                {
                    Logger.Success($"[RSI TREND] 🎯 TARGET REACHED: {currentPrice:F2} >= {_targetPrice:F2}");
                    ClosePosition("Target Profit", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 2. Stop loss hit
                if (currentPrice <= _stopLossPrice)
                {
                    Logger.Warning($"[RSI TREND] 🛑 STOP LOSS HIT: {currentPrice:F2} <= {_stopLossPrice:F2}");
                    ClosePosition("Stop Loss", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 3. Trend distribution reversal
                if (_lastTrendType == "DOWNTREND")
                {
                    Logger.Warning($"[RSI TREND] ⚠️  TREND REVERSAL: {_lastTrendType}");
                    ClosePosition("Trend Reversal", currentPrice, currentPnL, "LONG");
                    return;
                }

                // 4. Max hold time exceeded
                if (holdTime > MaxHoldTimeSeconds)
                {
                    Logger.Warning($"[RSI TREND] ⏰ MAX HOLD TIME: {holdTime:F0}s");
                    ClosePosition("Time Exit", currentPrice, currentPnL, "LONG");
                    return;
                }

                // Log status periodically
                if ((int)holdTime % 30 == 0 && holdTime > 0)
                {
                    Logger.Info($"[RSI TREND] 📊 LONG | Price: {currentPrice:F2} | PnL: {currentPnL:+0.00;-0.00} | " +
                              $"Hold: {holdTime:F0}s | Trend: {_lastTrendType}");
                }
            }

            // === SHORT POSITION EXIT ===
            if (_hasShortPosition)
            {
                var currentPnL = _entryPrice - currentPrice - _tradingFee;

                // 1. Target profit reached
                if (currentPrice <= _targetPrice)
                {
                    Logger.Success($"[RSI TREND] 🎯 TARGET REACHED: {currentPrice:F2} <= {_targetPrice:F2}");
                    ClosePosition("Target Profit", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 2. Stop loss hit
                if (currentPrice >= _stopLossPrice)
                {
                    Logger.Warning($"[RSI TREND] 🛑 STOP LOSS HIT: {currentPrice:F2} >= {_stopLossPrice:F2}");
                    ClosePosition("Stop Loss", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 3. Trend distribution reversal
                if (_lastTrendType == "UPTREND")
                {
                    Logger.Warning($"[RSI TREND] ⚠️  TREND REVERSAL: {_lastTrendType}");
                    ClosePosition("Trend Reversal", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // 4. Max hold time exceeded
                if (holdTime > MaxHoldTimeSeconds)
                {
                    Logger.Warning($"[RSI TREND] ⏰ MAX HOLD TIME: {holdTime:F0}s");
                    ClosePosition("Time Exit", currentPrice, currentPnL, "SHORT");
                    return;
                }

                // Log status periodically
                if ((int)holdTime % 30 == 0 && holdTime > 0)
                {
                    Logger.Info($"[RSI TREND] 📊 SHORT | Price: {currentPrice:F2} | PnL: {currentPnL:+0.00;-0.00} | " +
                              $"Hold: {holdTime:F0}s | Trend: {_lastTrendType}");
                }
            }
        }

        private async void ClosePosition(string reason, decimal exitPrice, decimal pnl, string side)
        {
            Logger.Info($"[RSI TREND] ╔═══════════════════════════════════════╗");

            if (pnl > 0)
            {
                Logger.Success($"[RSI TREND] ║   *** {reason} - WIN ***          ║");
                _winTrades++;
            }
            else
            {
                Logger.Warning($"[RSI TREND] ║   *** {reason} - LOSS ***         ║");
                _lossTrades++;
            }

            Logger.Info($"[RSI TREND] ╚═══════════════════════════════════════╝");

            var holdTime = (DateTime.Now - _positionEntryTime).TotalSeconds;

            Logger.Info($"[RSI TREND] 📊 EXIT DETAILS:");
            Logger.Info($"[RSI TREND]    Entry:     {_entryPrice:F2}");
            Logger.Info($"[RSI TREND]    Exit:      {exitPrice:F2}");
            Logger.Info($"[RSI TREND]    PnL:       {pnl:+0.00;-0.00} points");
            Logger.Info($"[RSI TREND]    Hold Time: {holdTime:F0}s");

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
                Logger.Error($"[RSI TREND] ❌ FAILED TO CLOSE POSITION");
                if (enableSound)
                    _soundManager.PlayAlert();
            }
        }

        // ═══════════════════════════════════════════════════════
        // POSITION MANAGEMENT (SAME AS TEMPLATE)
        // ═══════════════════════════════════════════════════════

        private void ValidatePlatform()
        {
            if (Platform == TradingPlatform.DNSE && _dnseClient == null)
                throw new InvalidOperationException("DNSE Client is required");

            if (Platform == TradingPlatform.Entrade && _entradeClient == null)
                throw new InvalidOperationException("Entrade Client is required");

            if (Platform == TradingPlatform.Both && (_dnseClient == null || _entradeClient == null))
                throw new InvalidOperationException("Both clients are required");
        }

        private async Task RestoreExistingPositions()
        {
            try
            {
                Logger.Info($"\n[RSI TREND] 🔍 Đang kiểm tra lệnh mở sẵn...");

                if (Platform == TradingPlatform.DNSE || Platform == TradingPlatform.Both)
                    await CheckAndRestoreDNSE();

                if (Platform == TradingPlatform.Entrade || Platform == TradingPlatform.Both)
                    await CheckAndRestoreEntrade();

                if (!_hasLongPosition && !_hasShortPosition)
                {
                    Logger.Success($"[RSI TREND] ✅ Không có lệnh mở sẵn. Sẵn sàng trade!");
                }
                else
                {
                    Logger.Success($"\n[RSI TREND] ✅ Đã restore xong. Bot sẽ tiếp tục quản lý lệnh!");
                    if (enableSound)
                        _soundManager.PlaySound("open_deal");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ Lỗi khi restore lệnh: {ex.Message}");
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
                    Logger.Warning($"\n[RSI TREND] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN DNSE");
                    Logger.Info($"[RSI TREND]    Deal ID: {_currentDeal_DNSE.Id}");
                    Logger.Info($"[RSI TREND]    Side: {_currentDeal_DNSE.Side}");
                    Logger.Info($"[RSI TREND]    Entry Price: {_currentDeal_DNSE.BreakEvenPrice:N2}");

                    if (_currentDeal_DNSE.Side == "NB")
                        await RestoreLongPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                    else if (_currentDeal_DNSE.Side == "NS")
                        await RestoreShortPosition(_currentDeal_DNSE.BreakEvenPrice, "DNSE");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ Lỗi khi kiểm tra DNSE: {ex.Message}");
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
                    Logger.Warning($"\n[RSI TREND] ⚠️ PHÁT HIỆN LỆNH MỞ TRÊN ENTRADE");
                    Logger.Info($"[RSI TREND]    Deal ID: {_currentDeal_Entrade.Id}");
                    Logger.Info($"[RSI TREND]    Side: {_currentDeal_Entrade.Side}");
                    Logger.Info($"[RSI TREND]    Entry Price: {_currentDeal_Entrade.BreakEvenPrice:N2}");

                    if (_currentDeal_Entrade.Side == "NB")
                        await RestoreLongPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                    else if (_currentDeal_Entrade.Side == "NS")
                        await RestoreShortPosition(_currentDeal_Entrade.BreakEvenPrice, "Entrade");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ Lỗi khi kiểm tra Entrade: {ex.Message}");
                throw;
            }
        }

        private async Task RestoreLongPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[RSI TREND] 🔄 Đang restore LONG position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice + TargetProfit;
            _stopLossPrice = _entryPrice - StopLoss;
            _hasLongPosition = true;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = currentPrice - _entryPrice;

            Logger.Info($"[RSI TREND]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[RSI TREND]    Target: {_targetPrice:F2}");
            Logger.Info($"[RSI TREND]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[RSI TREND]    Current Price: {currentPrice:F2}");
            Logger.Info($"[RSI TREND]    Unrealized P&L: {unrealizedPL:N2} points");

            _lastBuySignal = true;
            _lastSellSignal = false;
            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[RSI TREND] ✅ LONG position restored thành công!");

            await Task.CompletedTask;
        }

        private async Task RestoreShortPosition(decimal entryPrice, string platform)
        {
            Logger.Info($"\n[RSI TREND] 🔄 Đang restore SHORT position từ {platform}...");

            _entryPrice = entryPrice;
            _targetPrice = _entryPrice - TargetProfit;
            _stopLossPrice = _entryPrice + StopLoss;
            _hasShortPosition = true;

            var currentPrice = last_tick?.matchPrice ?? entryPrice;
            var unrealizedPL = _entryPrice - currentPrice;

            Logger.Info($"[RSI TREND]    Entry Price: {_entryPrice:F2}");
            Logger.Info($"[RSI TREND]    Target: {_targetPrice:F2}");
            Logger.Info($"[RSI TREND]    Stop Loss: {_stopLossPrice:F2}");
            Logger.Info($"[RSI TREND]    Current Price: {currentPrice:F2}");
            Logger.Info($"[RSI TREND]    Unrealized P&L: {unrealizedPL:N2} points");

            _lastSellSignal = true;
            _lastBuySignal = false;
            _positionRestored = true;
            _positionEntryTime = DateTime.Now;

            Logger.Success($"[RSI TREND] ✅ SHORT position restored thành công!");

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
                Logger.Error($"[RSI TREND] ❌ Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderDNSE(string side, decimal price)
        {
            if (_dnseClient == null)
            {
                Logger.Error("[RSI TREND] ❌ DNSE Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[RSI TREND] 🏦 Đang đặt lệnh DNSE {side}...");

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
                    Logger.Success($"[RSI TREND] ✅ DNSE - Đặt lệnh {side} thành công!");
                    _currentDeal_DNSE = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[RSI TREND] ❌ DNSE - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ DNSE - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> PlaceOrderEntrade(string side, decimal price)
        {
            if (_entradeClient == null)
            {
                Logger.Error("[RSI TREND] ❌ Entrade Client không khả dụng!");
                return false;
            }

            try
            {
                Logger.Info($"[RSI TREND] 🏦 Đang đặt lệnh Entrade {side}...");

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
                    Logger.Success($"[RSI TREND] ✅ Entrade - Đặt lệnh {side} thành công!");
                    _currentDeal_Entrade = result;
                    return true;
                }
                else
                {
                    Logger.Error($"[RSI TREND] ❌ Entrade - Đặt lệnh {side} thất bại!");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ Entrade - Lỗi đặt lệnh: {ex.Message}");
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════
        // TIME FILTER METHODS (SAME AS TEMPLATE)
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
                    Logger.Debug($"[RSI TREND] ❌ Trading disabled on {dayName}");
                    return false;
                }
            }

            if (ExcludedHours.Length > 0)
            {
                if (ExcludedHours.Contains(now.Hour))
                {
                    Logger.Debug($"[RSI TREND] ❌ Trading disabled during hour {now.Hour}");
                    return false;
                }
            }

            if (!TimeSpan.TryParse(TradingStartTime, out var startTime))
            {
                Logger.Warning($"[RSI TREND] ⚠️  Invalid start time format: {TradingStartTime}");
                return true;
            }

            if (!TimeSpan.TryParse(TradingEndTime, out var endTime))
            {
                Logger.Warning($"[RSI TREND] ⚠️  Invalid end time format: {TradingEndTime}");
                return true;
            }

            var currentTime = now.TimeOfDay;

            if (currentTime < startTime)
            {
                Logger.Debug($"[RSI TREND] ⏰ Before trading hours: {now:HH:mm} < {TradingStartTime}");
                return false;
            }

            if (currentTime > endTime)
            {
                Logger.Debug($"[RSI TREND] ⏰ After trading hours: {now:HH:mm} > {TradingEndTime}");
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
                Logger.Debug($"[RSI TREND] ⚠️  Near market close: {now:HH:mm} (Close at {TradingEndTime})");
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
                return startTime - currentTime;

            return null;
        }

        // ═══════════════════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════════════════

        private void DisplayStatistics()
        {
            var winRate = _totalTrades > 0 ? (_winTrades * 100.0m / _totalTrades) : 0;
            var signalQuality = _totalSignals > 0 ? ((_totalSignals - _filteredSignals) * 100.0m / _totalSignals) : 0;

            Logger.Info($"[RSI TREND] ═══════════════════════════════════════");
            Logger.Info($"[RSI TREND] 📊 STATISTICS");
            Logger.Info($"[RSI TREND] ═══════════════════════════════════════");
            Logger.Info($"[RSI TREND] Total Signals:     {_totalSignals}");
            Logger.Info($"[RSI TREND] Filtered Out:      {_filteredSignals}");
            Logger.Info($"[RSI TREND] Signal Quality:    {signalQuality:F1}%");
            Logger.Info($"[RSI TREND] Total Trades:      {_totalTrades}");
            Logger.Info($"[RSI TREND] Win Trades:        {_winTrades}");
            Logger.Info($"[RSI TREND] Loss Trades:       {_lossTrades}");
            Logger.Info($"[RSI TREND] Win Rate:          {winRate:F2}%");
            Logger.Info($"[RSI TREND] Total Profit:      {_totalProfit:N2} points");
            Logger.Info($"[RSI TREND] ═══════════════════════════════════════");
        }

        private async Task LoadHistoricalDataAsync()
        {
            try
            {
                Logger.Info($"[RSI TREND] 📥 Đang load dữ liệu lịch sử...");

                var requiredBars = RSIPeriod + DistributionLookback + 3000;
                var daysNeeded = (requiredBars * BarPeriodMinutes / (4 * 60)) + 1;

                List<Bar>? historicalBars = null;

                if (_dnseClient != null)
                {
                    historicalBars = await _dnseClient.GetBarsAsync(
                        "VN30F1M",
                        $"{BarPeriodMinutes}m",
                        daysNeeded,
                        "derivative"
                    );
                }

                if (historicalBars != null && historicalBars.Count > 0)
                {
                    _bars.Clear();
                    _bars.AddRange(historicalBars);

                    Logger.Success($"[RSI TREND] ✅ Đã load {_bars.Count} bars lịch sử");
                    Logger.Info($"[RSI TREND]    Từ: {_bars.First().OpenTime:yyyy-MM-dd HH:mm}");
                    Logger.Info($"[RSI TREND]    Đến: {_bars.Last().OpenTime:yyyy-MM-dd HH:mm}");
                }
                else
                {
                    Logger.Warning($"[RSI TREND] ⚠️  Không load được dữ liệu lịch sử");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[RSI TREND] ❌ Lỗi load historical data: {ex.Message}");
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

        public void LoadConfiguration(string configName = "RSITrendBot")
        {
            var config = BotConfigLoader.LoadConfig(configName);

            if (config == null)
            {
                Logger.Warning($"[RSI TREND] ⚠️  Không tìm thấy config, sử dụng giá trị mặc định");
                return;
            }

            Logger.Info($"[RSI TREND] 📥 Loading configuration from {configName}.json...");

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
            RSIPeriod = config.GetInt("rsiPeriod", RSIPeriod);
            DistributionLookback = config.GetInt("distributionLookback", DistributionLookback);
            MinSkewness = config.GetDecimal("minSkewness", MinSkewness);
            MinTrendPercentage = config.GetDecimal("minTrendPercentage", MinTrendPercentage);
            RSIOverbought = config.GetDecimal("rsiOverbought", RSIOverbought);
            RSIOversold = config.GetDecimal("rsiOversold", RSIOversold);
            PullbackThreshold = config.GetDecimal("pullbackThreshold", PullbackThreshold);
            MinRSIStdDev = config.GetDecimal("minRSIStdDev", MinRSIStdDev);
            MaxRSIStdDev = config.GetDecimal("maxRSIStdDev", MaxRSIStdDev);
            TargetProfit = config.GetDecimal("targetProfit", TargetProfit);
            StopLoss = config.GetDecimal("stopLoss", StopLoss);
            MaxHoldTimeSeconds = config.GetInt("maxHoldTimeSeconds", MaxHoldTimeSeconds);
            TradeCooldownSeconds = config.GetInt("tradeCooldownSeconds", TradeCooldownSeconds);

            // TIME FILTER SETTINGS
            EnableTimeFilter = config.GetBool("enableTimeFilter", EnableTimeFilter);
            TradingStartTime = config.GetString("tradingStartTime", TradingStartTime);
            TradingEndTime = config.GetString("tradingEndTime", TradingEndTime);
            ExcludedHours = config.GetIntArray("excludedHours");
            ExcludedDays = config.GetStringArray("excludedDays");
            CloseBeforeEndMinutes = config.GetInt("closeBeforeEndMinutes", CloseBeforeEndMinutes);

            Platform = ParseTradingPlatform(_platformStr);

            Logger.Success($"[RSI TREND] ✅ Configuration loaded successfully!");
            PrintConfiguration();
        }

        private void PrintConfiguration()
        {
            Console.WriteLine($"\n📊 RSI TREND BOT CONFIGURATION:");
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
            Console.WriteLine($"   RSI Period:          {RSIPeriod}");
            Console.WriteLine($"   Distribution Lookback: {DistributionLookback} bars");
            Console.WriteLine($"   Min Skewness:        {MinSkewness:F2}");
            Console.WriteLine($"   Min Trend %:         {MinTrendPercentage:F0}%");
            Console.WriteLine($"   RSI Levels:          {RSIOversold}/{RSIOverbought}");
            Console.WriteLine($"   Pullback Threshold:  {PullbackThreshold:F1}");
            Console.WriteLine($"   RSI StdDev Range:    {MinRSIStdDev:F1}-{MaxRSIStdDev:F1}");

            Console.WriteLine($"\n   🛡️  RISK MANAGEMENT:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Target Profit:       {TargetProfit} points");
            Console.WriteLine($"   Stop Loss:           {StopLoss} points");
            Console.WriteLine($"   Risk/Reward Ratio:   1:{(TargetProfit / StopLoss):F2}");
            Console.WriteLine($"   Max Hold Time:       {MaxHoldTimeSeconds}s ({MaxHoldTimeSeconds / 60:F1} minutes)");
            Console.WriteLine($"   Trade Cooldown:      {TradeCooldownSeconds}s");

            Console.WriteLine($"\n   🕐 TIME FILTER:");
            Console.WriteLine($"   {"─",70}");
            Console.WriteLine($"   Enabled:             {(EnableTimeFilter ? "YES" : "NO")}");

            if (EnableTimeFilter)
            {
                Console.WriteLine($"   Trading Hours:       {TradingStartTime} - {TradingEndTime}");
                Console.WriteLine($"   Close Before End:    {CloseBeforeEndMinutes} minutes");

                if (ExcludedHours.Length > 0)
                    Console.WriteLine($"   Excluded Hours:      {string.Join(", ", ExcludedHours)}");

                if (ExcludedDays.Length > 0)
                    Console.WriteLine($"   Excluded Days:       {string.Join(", ", ExcludedDays)}");

                var now = DateTime.Now;
                var isWithin = IsWithinTradingHours();
                var timeUntilStart = GetTimeUntilTradingStarts();

                Console.WriteLine($"\n   Current Time:        {now:HH:mm:ss}");
                Console.WriteLine($"   Trading Allowed:     {(isWithin ? "YES ✅" : "NO ❌")}");

                if (timeUntilStart.HasValue)
                    Console.WriteLine($"   Time Until Start:    {timeUntilStart.Value:hh\\:mm\\:ss}");
            }

            Console.WriteLine($"\n{"═",70}\n");
        }
    }

    // ═══════════════════════════════════════════════════════
    // RSI DISTRIBUTION DATA CLASS
    // ═══════════════════════════════════════════════════════

    internal class RSIDistributionData
    {
        public decimal CurrentRSI { get; set; }
        public decimal MeanRSI { get; set; }
        public decimal StdDev { get; set; }
        public decimal Skewness { get; set; }
        public decimal PercentAbove60 { get; set; }
        public decimal PercentBelow40 { get; set; }
        public decimal PercentInRange { get; set; }
        public string TrendType { get; set; } = "RANGING";
        public decimal DistanceFromMean { get; set; }

        public string ToCompactString()
        {
            return $"RSI:{CurrentRSI:F1} Mean:{MeanRSI:F1} Trend:{TrendType} " +
                   $"Skew:{Skewness:F2} StdDev:{StdDev:F1} " +
                   $"Above60:{PercentAbove60:F0}% Below40:{PercentBelow40:F0}%";
        }

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();

            sb.AppendLine("╔═══════════════════════════════════════════════════════╗");
            sb.AppendLine("║           RSI DISTRIBUTION ANALYSIS                   ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  Current RSI:     {CurrentRSI,10:F2}                        ║");
            sb.AppendLine($"║  Mean RSI:        {MeanRSI,10:F2}                        ║");
            sb.AppendLine($"║  Std Dev:         {StdDev,10:F2}                        ║");
            sb.AppendLine($"║  Skewness:        {Skewness,10:F3}                        ║");
            sb.AppendLine($"║  Distance:        {DistanceFromMean,10:F2}                        ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  % Above 60:      {PercentAbove60,10:F1}%                       ║");
            sb.AppendLine($"║  % Below 40:      {PercentBelow40,10:F1}%                       ║");
            sb.AppendLine($"║  % In Range:      {PercentInRange,10:F1}%                       ║");
            sb.AppendLine("╠═══════════════════════════════════════════════════════╣");
            sb.AppendLine($"║  Trend Type:      {GetTrendIndicator(),10}                        ║");
            sb.AppendLine("╚═══════════════════════════════════════════════════════╝");

            return sb.ToString();
        }

        private string GetTrendIndicator()
        {
            return TrendType switch
            {
                "UPTREND" => "🟢 UP",
                "DOWNTREND" => "🔴 DOWN",
                _ => "⚪ RANGE"
            };
        }
    }
}

