using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Utils;
//using StockPredictor.Clients;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Base class cho tất cả trading bots
    /// </summary>
    public abstract class TradingBot
    {


        // ═══════════════════════════════════════════════════════
        // TRADING DIRECTION CONFIGURATION (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Trading Direction Options
        /// </summary>
        public enum TradingDirection
        {
            Both,       // Giao dịch cả Long và Short
            LongOnly,   // Chỉ giao dịch Long
            ShortOnly   // Chỉ giao dịch Short
        }

        /// <summary>
        /// Current trading direction setting
        /// </summary>
        public TradingDirection Direction { get; set; } = TradingDirection.Both;

        /// <summary>
        /// Direction string for config loading
        /// </summary>
        public string DirectionStr { get; set; } = "both";

        public string _platformStr { get; set; } = "entrade";


        // Configuration
        public string Symbol { get; set; } = "";
        public string Timeframe { get; set; } = "1"; //khung time
        public int BarPeriodMinutes { get; set; } = 1;      //set time frame theo minutes
        public int MaxBarsHistory { get; set; } = 5000;
        public bool is_demo { get; set; } = true;
        
        public decimal _tradingFee = 0.46m; // Phí giao dịch mặc định 0.23pointx2

        // Data
        protected List<Bar> _bars = new();
        protected Bar? _currentBar = null;
        protected long _tickCount = 0;

        // ═══════════════════════════════════════════════════════
        // REAL-TIME DATA (NEW)

        protected TopPriceData? _latestTopPrice;
        private OHLCData _latestOHLCdata;
        protected StockInfoData? _latestStockInfo;
        protected TickData? _latestTick;
        private Bar? _latestBar=null;

        // State
        public bool IsRunning { get; private set; } = false;

        // Events
        public event Action? OnStartEvent;
        public event Action<Bar>? OnBarClosedEvent;
        public event Action<TickData>? OnTickEvent;
        public event Action<TopPriceData>? OnTopPriceEvent;      // ← NEW
        public event Action<StockInfoData>? OnStockInfoEvent;    // ← NEW

        /// <summary>
        /// Khởi động bot
        /// </summary>
        /// 
        public virtual void Start()
        {
            if (IsRunning) return;

            IsRunning = true;
            Logger.Info($"[BOT] Đang khởi động {GetType().Name}...");

            OnStart();
            OnStartEvent?.Invoke();

            Logger.Success($"[BOT] {GetType().Name} đã khởi động thành công!");
        }


        /// <summary>
        /// Dừng bot
        /// </summary>
        public virtual void Stop()
        {
            if (!IsRunning) return;

            IsRunning = false;
            OnStop();
            Logger.Warning($"[BOT] {GetType().Name} đã dừng.");
        }

        /// <summary>
        /// Xử lý tick mới
        /// </summary>
        public void ProcessTick(TickData tick)
        {
            if (!IsRunning) return;

            _latestTick = tick;
            _tickCount++;

            // Tạo/cập nhật bar
            UpdateBars(tick);

            // Gọi OnTick
            OnTick(tick);
            OnTickEvent?.Invoke(tick);
        }
        /// <summary>
        /// Xử lý Top Price data (NEW)
        /// </summary>
        public void ProcessTopPrice(TopPriceData topPrice)
        {
            if (!IsRunning) return;

            _latestTopPrice = topPrice;

            // Gọi OnTopPrice
            OnTopPrice(topPrice);
            OnTopPriceEvent?.Invoke(topPrice);
        }

        /// <summary>
        /// Xử lý Stock Info data (NEW)
        /// </summary>
        public void ProcessStockInfo(StockInfoData stockInfo)
        {
            if (!IsRunning) return;

            _latestStockInfo = stockInfo;

            // Gọi OnStockInfo
            OnStockInfo(stockInfo);
            OnStockInfoEvent?.Invoke(stockInfo);
        }

        /// <summary>
        /// Xử lý OHLC data
        /// </summary>
        public void ProcessOHLCdata(OHLCData _OHLCData)
        {
            if (!IsRunning) return;

            if (_OHLCData == null) return;

            _bars.Add(_OHLCData.ToBar());

            if (_bars.Count > MaxBarsHistory)
            {
                _bars.RemoveAt(0);
            }

            _latestBar = _OHLCData.ToBar();
            // Gọi OnStockOHLCdata
            OnBarClosed(_OHLCData.ToBar());
            OnBarClosedEvent?.Invoke(_OHLCData.ToBar());
        }

        /// <summary>
        /// Xử lý bar mới
        /// </summary>
        public void ProcessBar(Bar bar)
        {
            if (!IsRunning) return;

            OnBar(bar);
        }

        /// <summary>
        /// Cập nhật bars từ tick
        /// </summary>
        private void UpdateBars(TickData tick)
        {
            if (_currentBar == null)
            {
                CreateNewBar(tick);
            }
            else
            {
                var barEndTime = _currentBar.OpenTime.AddMinutes(BarPeriodMinutes);
                if (DateTime.Now >= barEndTime)
                {
                    CloseCurrentBar();
                    CreateNewBar(tick);
                }
                else
                {
                    UpdateCurrentBar(tick);
                }
            }
        }

        private void CreateNewBar(TickData tick)
        {
            var now = DateTime.Now;
            var barOpenTime = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);

            _currentBar = new Bar
            {
                OpenTime = barOpenTime,
                CloseTime = barOpenTime.AddMinutes(BarPeriodMinutes),
                Open = tick.matchPrice,
                High = tick.matchPrice,
                Low = tick.matchPrice,
                Close = tick.matchPrice,
                Volume = tick.matchVolume
            };
        }

        private void UpdateCurrentBar(TickData tick)
        {
            if (_currentBar == null) return;

            _currentBar.High = Math.Max(_currentBar.High, tick.matchPrice);
            _currentBar.Low = Math.Min(_currentBar.Low, tick.matchPrice);
            _currentBar.Close = tick.matchPrice;
            _currentBar.Volume += tick.matchVolume;
        }

        private void CloseCurrentBar()
        {
            if (_currentBar == null) return;

            _bars.Add(_currentBar);

            if (_bars.Count > MaxBarsHistory)
            {
                _bars.RemoveAt(0);
            }

            OnBarClosed(_currentBar);
            OnBarClosedEvent?.Invoke(_currentBar);

            _currentBar = null;
        }

        /// <summary>
        /// Lấy danh sách bars
        /// </summary>
        public List<Bar> GetBars(int count = 0)
        {
            if (count <= 0 || count > _bars.Count)
                return new List<Bar>(_bars);

            return _bars.Skip(_bars.Count - count).ToList();
        }

        /// <summary>
        /// Lấy bar hiện tại
        /// </summary>
        public Bar? GetCurrentBar() => _currentBar;

        /// <summary>
        /// Lấy Top Price mới nhất (NEW)
        /// </summary>
        public TopPriceData? GetLatestTopPrice() => _latestTopPrice;

        /// <summary>
        /// Lấy Stock Info mới nhất (NEW)
        /// </summary>
        public StockInfoData? GetLatestStockInfo() => _latestStockInfo;

        /// <summary>
        /// Lấy Tick mới nhất (NEW)
        /// </summary>
        public TickData? GetLatestTick() => _latestTick;

        // ═══════════════════════════════════════════════════════
        // ABSTRACT METHODS - Override trong các bot con
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Được gọi khi bot khởi động
        /// </summary>
        protected virtual void OnStart()
        {
            Logger.Info($"[{GetType().Name}] OnStart - Khởi tạo bot");
            
        }

        /// <summary>
        /// Được gọi khi bot dừng
        /// </summary>
        protected virtual void OnStop()
        {
            Logger.Info($"[{GetType().Name}] OnStop - Dừng bot");
        }

        /// <summary>
        /// Được gọi khi có tick mới
        /// </summary>
        protected virtual void OnTick(TickData tick)
        {
            // Override trong bot con nếu cần
        }

        /// <summary>
        /// Được gọi khi có Top Price mới (NEW)
        /// </summary>
        protected virtual void OnTopPrice(TopPriceData topPrice)
        {
            // Override trong bot con để sử dụng order book data
        }

        /// <summary>
        /// Được gọi khi có Stock Info mới (NEW)
        /// </summary>
        protected virtual void OnStockInfo(StockInfoData stockInfo)
        {
            // Override trong bot con để sử dụng market info
        }
        /// <summary>
        /// Được gọi khi có bar mới
        /// </summary>
        protected virtual void OnBar(Bar bar)
        {
            // Override trong bot con nếu cần
        }

        /// <summary>
        /// Được gọi khi bar đóng
        /// </summary>
        protected virtual void OnBarClosed(Bar closedBar)
        {
            // Override trong bot con nếu cần
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS - ORDER BOOK ANALYSIS (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Kiểm tra áp lực mua mạnh
        /// </summary>
        protected bool IsStrongBuyPressure()
        {
            return _latestTopPrice?.OrderBookImbalance > 0.3m;
        }

        /// <summary>
        /// Kiểm tra áp lực bán mạnh
        /// </summary>
        protected bool IsStrongSellPressure()
        {
            return _latestTopPrice?.OrderBookImbalance < -0.3m;
        }

        /// <summary>
        /// Kiểm tra spread hẹp (thanh khoản tốt)
        /// </summary>
        protected bool IsTightSpread(decimal threshold = 0.1m)
        {
            return _latestTopPrice?.Spread <= threshold;
        }

        /// <summary>
        /// Kiểm tra gần trần
        /// </summary>
        protected bool IsNearCeiling()
        {
            return _latestStockInfo?.IsNearCeiling == true;
        }

        /// <summary>
        /// Kiểm tra gần sàn
        /// </summary>
        protected bool IsNearFloor()
        {
            return _latestStockInfo?.IsNearFloor == true;
        }

        /// <summary>
        /// Kiểm tra Open Interest tăng mạnh
        /// </summary>
        protected bool IsOIIncreasing(long threshold = 1000)
        {
            return _latestStockInfo?.OpenInterestChange > threshold;
        }

        /// <summary>
        /// Kiểm tra Open Interest giảm mạnh
        /// </summary>
        protected bool IsOIDecreasing(long threshold = 1000)
        {
            return _latestStockInfo?.OpenInterestChange < -threshold;
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Tính SMA
        /// </summary>
        protected decimal CalculateSMA(int period)
        {
            if (_bars.Count < period) return 0;

            var sum = _bars.Skip(_bars.Count - period).Sum(b => b.Close);
            return sum / period;
        }

        /// <summary>
        /// Tính EMA
        /// </summary>
        protected decimal CalculateEMA(int period)
        {
            if (_bars.Count < period) return 0;

            var multiplier = 2m / (period + 1);
            var ema = _bars[_bars.Count - period].Close;

            for (int i = _bars.Count - period + 1; i < _bars.Count; i++)
            {
                ema = (_bars[i].Close - ema) * multiplier + ema;
            }

            return ema;
        }

        /// <summary>
        /// Tính RSI
        /// </summary>
        protected decimal CalculateRSI(int period = 14)
        {
            if (_bars.Count < period + 1) return 50;

            var gains = new List<decimal>();
            var losses = new List<decimal>();

            for (int i = _bars.Count - period; i < _bars.Count; i++)
            {
                var change = _bars[i].Close - _bars[i - 1].Close;
                if (change > 0)
                {
                    gains.Add(change);
                    losses.Add(0);
                }
                else
                {
                    gains.Add(0);
                    losses.Add(Math.Abs(change));
                }
            }

            var avgGain = gains.Average();
            var avgLoss = losses.Average();

            if (avgLoss == 0) return 100;

            var rs = avgGain / avgLoss;
            var rsi = 100 - (100 / (1 + rs));

            return rsi;
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS - FOREIGN TRADING ANALYSIS (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Kiểm tra khối ngoại đang mua ròng mạnh
        /// </summary>
        protected bool IsStrongForeignBuying(long threshold = 1000)
        {
            return _latestStockInfo?.ForeignNet > threshold;
        }

        /// <summary>
        /// Kiểm tra khối ngoại đang bán ròng mạnh
        /// </summary>
        protected bool IsStrongForeignSelling(long threshold = 1000)
        {
            return _latestStockInfo?.ForeignNet < -threshold;
        }

        /// <summary>
        /// Kiểm tra room còn tốt
        /// </summary>
        protected bool HasGoodRoom()
        {
            return _latestStockInfo?.HasGoodRoom == true;
        }

        /// <summary>
        /// Kiểm tra room sắp hết
        /// </summary>
        protected bool IsRoomLow()
        {
            return _latestStockInfo?.IsRoomLow == true;
        }

        /// <summary>
        /// Lấy foreign net
        /// </summary>
        protected long GetForeignNet()
        {
            return _latestStockInfo?.ForeignNet ?? 0;
        }

        /// <summary>
        /// Lấy foreign net %
        /// </summary>
        protected decimal GetForeignNetPercent()
        {
            return _latestStockInfo?.ForeignNetPercent ?? 0;
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS - TRADING DIRECTION (NEW)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Check if LONG trading is allowed
        /// </summary>
        protected bool IsLongAllowed()
        {
            return Direction == TradingDirection.Both || Direction == TradingDirection.LongOnly;
        }

        /// <summary>
        /// Check if SHORT trading is allowed
        /// </summary>
        protected bool IsShortAllowed()
        {
            return Direction == TradingDirection.Both || Direction == TradingDirection.ShortOnly;
        }

        /// <summary>
        /// Check if a specific direction is allowed
        /// </summary>
        protected bool IsDirectionAllowed(string direction)
        {
            if (direction.Equals("LONG", StringComparison.OrdinalIgnoreCase))
            {
                return IsLongAllowed();
            }
            else if (direction.Equals("SHORT", StringComparison.OrdinalIgnoreCase))
            {
                return IsShortAllowed();
            }

            return false;
        }

        /// <summary>
        /// Parse direction string to enum
        /// </summary>
        public static TradingDirection ParseTradingDirection(string directionStr)
        {
            return directionStr.ToLower() switch
            {
                "long" or "longonly" or "long_only" => TradingDirection.LongOnly,
                "short" or "shortonly" or "short_only" => TradingDirection.ShortOnly,
                "both" or "all" => TradingDirection.Both,
                _ => throw new ArgumentException($"Invalid trading direction: {directionStr}")
            };
        }

        /// <summary>
        /// Get direction display string
        /// </summary>
        public string GetDirectionDisplayString()
        {
            return Direction switch
            {
                TradingDirection.LongOnly => "📈 LONG ONLY",
                TradingDirection.ShortOnly => "📉 SHORT ONLY",
                TradingDirection.Both => "📊 BOTH (Long & Short)",
                _ => "❓ UNKNOWN"
            };
        }

        
    }

}

