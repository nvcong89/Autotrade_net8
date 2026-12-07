using AutoTrade.Models;
using AutoTrade.Utils;
using System;
using System.IO;
using System.Text;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Bot ghi tick data và order book ra file CSV (Simplified)
    /// </summary>
    public class TickDataLoggerBot : TradingBot
    {
        // ═══════════════════════════════════════════════════════
        // CONFIGURATION
        // ═══════════════════════════════════════════════════════

        public string OutputDirectory { get; set; } = "TickData";
        public string? CustomFileName { get; set; } = null;
        public bool WriteHeader { get; set; } = true;
        public bool LogToConsole { get; set; } = true;
        public int ConsoleLogInterval { get; set; } = 100;
        public int FlushInterval { get; set; } = 10;
        public bool IncludeOrderBook { get; set; } = true;

        // ═══════════════════════════════════════════════════════
        // PRIVATE FIELDS
        // ═══════════════════════════════════════════════════════

        private StreamWriter? _writer;
        private string _currentFilePath = "";
        private long _ticksWritten = 0;
        private DateTime _sessionStartTime;
        private TopPriceData? _latestOrderBook;

        // ═══════════════════════════════════════════════════════
        // OVERRIDE METHODS
        // ═══════════════════════════════════════════════════════

        protected override void OnStart()
        {
            base.OnStart();

            _sessionStartTime = DateTime.Now;
            _ticksWritten = 0;

            if (!Directory.Exists(OutputDirectory))
            {
                Directory.CreateDirectory(OutputDirectory);
                Logger.Info($"[LOGGER] Đã tạo thư mục: {OutputDirectory}");
            }

            _currentFilePath = GetFilePath();

            try
            {
                _writer = new StreamWriter(_currentFilePath, append: true, Encoding.UTF8);

                if (WriteHeader && new FileInfo(_currentFilePath).Length == 0)
                {
                    WriteHeaderLine();
                    _writer.Flush();
                }

                Logger.Success($"[LOGGER] Đã mở file: {_currentFilePath}");
                Logger.Info($"[LOGGER] Symbol: {Symbol}");
                Logger.Info($"[LOGGER] Include OrderBook: {IncludeOrderBook}");
            }
            catch (Exception ex)
            {
                Logger.Error($"[LOGGER] Lỗi mở file: {ex.Message}");
                throw;
            }
        }

        protected override void OnStop()
        {
            base.OnStop();

            if (_writer != null)
            {
                _writer.Flush();
                _writer.Close();
                _writer.Dispose();
                _writer = null;

                var duration = DateTime.Now - _sessionStartTime;
                Logger.Success($"[LOGGER] Đã đóng file: {_currentFilePath}");
                Logger.Info($"[LOGGER] Tổng số tick: {_ticksWritten:N0}");
                Logger.Info($"[LOGGER] Thời gian: {duration:hh\\:mm\\:ss}");

                if (_ticksWritten > 0 && duration.TotalSeconds > 0)
                {
                    Logger.Info($"[LOGGER] Tốc độ: {_ticksWritten / duration.TotalSeconds:F2} ticks/s");
                }
            }
        }

        protected override void OnTick(TickData tick)
        {
            base.OnTick(tick);

            if (_writer == null) return;

            try
            {
                WriteTick(tick);
                _ticksWritten++;

                if (_ticksWritten % FlushInterval == 0)
                {
                    _writer.Flush();
                }

                if (LogToConsole && _ticksWritten % ConsoleLogInterval == 0)
                {
                    LogTickInfo(tick);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[LOGGER] Lỗi ghi tick: {ex.Message}");
            }
        }

        protected override void OnTopPrice(TopPriceData topPrice)
        {
            base.OnTopPrice(topPrice);
            _latestOrderBook = topPrice;
        }

        // ═══════════════════════════════════════════════════════
        // PRIVATE METHODS
        // ═══════════════════════════════════════════════════════

        private void WriteHeaderLine()
        {
            if (_writer == null) return;

            var header = new StringBuilder();
            header.Append("Timestamp,Symbol,MatchPrice,MatchVolume,Side,MatchValue");

            if (IncludeOrderBook)
            {
                header.Append(",BestBidPrice,BestBidVolume,BestAskPrice,BestAskVolume");
                header.Append(",Spread,MidPrice,Imbalance");
            }

            _writer.WriteLine(header.ToString());
        }

        private void WriteTick(TickData tick)
        {
            if (_writer == null) return;

            var line = new StringBuilder();

            // Tick data
            line.Append($"{tick.timestamp:yyyy-MM-dd HH:mm:ss.fff}");
            line.Append($",{tick.Symbol}");
            line.Append($",{tick.matchPrice}");
            line.Append($",{tick.matchVolume}");
            line.Append($",{tick.SideName}");
            line.Append($",{tick.MatchValue}");

            // Order book data
            if (IncludeOrderBook)
            {
                if (_latestOrderBook != null)
                {
                    line.Append($",{_latestOrderBook.BestBidPrice}");
                    line.Append($",{_latestOrderBook.BestBidQuantity}");
                    line.Append($",{_latestOrderBook.BestAskPrice}");
                    line.Append($",{_latestOrderBook.BestAskQuantity}");
                    line.Append($",{_latestOrderBook.Spread}");
                    line.Append($",{_latestOrderBook.MidPrice}");
                    line.Append($",{_latestOrderBook.OrderBookImbalance:F6}");
                }
                else
                {
                    line.Append(",,,,,,,");
                }
            }

            _writer.WriteLine(line.ToString());
        }

        private void LogTickInfo(TickData tick)
        {
            var info = new StringBuilder();
            info.Append($"[LOGGER] #{_ticksWritten:N0} | ");
            info.Append($"{tick.timestamp:HH:mm:ss.fff} | ");
            info.Append($"{tick.SideIndicator} {tick.matchPrice:F2} x {tick.matchVolume:N0}");

            if (IncludeOrderBook && _latestOrderBook != null)
            {
                info.Append($" | Bid: {_latestOrderBook.BestBidPrice:F2}");
                info.Append($" | Ask: {_latestOrderBook.BestAskPrice:F2}");
            }

            Logger.Info(info.ToString());
        }

        private string GetFilePath()
        {
            string fileName = !string.IsNullOrEmpty(CustomFileName)
                ? CustomFileName
                : $"{Symbol}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";

            if (!fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                fileName += ".csv";

            return Path.Combine(OutputDirectory, fileName);
        }

        // ═══════════════════════════════════════════════════════
        // PUBLIC METHODS
        // ═══════════════════════════════════════════════════════

        public string GetSessionInfo()
        {
            var duration = DateTime.Now - _sessionStartTime;
            var ticksPerSecond = duration.TotalSeconds > 0 ? _ticksWritten / duration.TotalSeconds : 0;

            return $"File: {Path.GetFileName(_currentFilePath)}\n" +
                   $"Ticks: {_ticksWritten:N0}\n" +
                   $"Duration: {duration:hh\\:mm\\:ss}\n" +
                   $"Speed: {ticksPerSecond:F2} ticks/s";
        }

        public void ForceFlush()
        {
            _writer?.Flush();
            Logger.Info($"[LOGGER] Flushed: {_ticksWritten:N0} ticks");
        }
    }
}
