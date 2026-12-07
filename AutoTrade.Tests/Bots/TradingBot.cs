using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrade.Clients;
using AutoTrade.Models;
using AutoTrade.Utils;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Base class cho tất cả trading bots
    /// </summary>
    public abstract class TradingBot
    {
        // Configuration
        public string Symbol { get; set; } = "VN30F2512";
        public int BarPeriodMinutes { get; set; } = 1;
        public int MaxBarsHistory { get; set; } = 5000;

        public bool is_demo { get; set; } = true;

        // Data
        protected List<Bar> _bars = new();
        protected Bar? _currentBar = null;
        protected long _tickCount = 0;

        // State
        public bool IsRunning { get; private set; } = false;

        // Events
        public event Action? OnStartEvent;
        public event Action<Bar>? OnBarClosedEvent;
        public event Action<TickData>? OnTickEvent;

        /// <summary>
        /// Khởi động bot
        /// </summary>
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

            _tickCount++;

            // Tạo/cập nhật bar
            UpdateBars(tick);

            // Gọi OnTick
            OnTick(tick);
            OnTickEvent?.Invoke(tick);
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
    }
}
