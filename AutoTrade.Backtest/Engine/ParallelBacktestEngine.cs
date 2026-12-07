using AutoTrade.Backtest.Data;
using AutoTrade.Models;
using AutoTrade.Utils;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace AutoTrade.Backtest.Engine
{
    /// <summary>
    /// Parallel Backtest Engine - Chia bars thành chunks và chạy song song
    /// </summary>
    public class ParallelBacktestEngine
    {
        // Configuration
        public decimal InitialCapital { get; set; } = 100_000_000;
        public int PositionSize { get; set; } = 1;
        public bool UseStopLoss { get; set; } = true;
        public decimal StopLossPoints { get; set; } = 6;
        public bool UseTakeProfit { get; set; } = false;
        public decimal TakeProfitPoints { get; set; } = 12;
        public decimal CommissionRate { get; set; } = 0.23m;
        public bool LogAllSignals { get; set; } = false; // ✅ Tắt mặc định cho parallel

        // Parallel settings
        public int ChunkSize { get; set; } = 1000;
        public int MaxDegreeOfParallelism { get; set; } = Environment.ProcessorCount - 1;

        private readonly List<Bar> _bars;
        private readonly string _strategyName;
        private readonly string _symbol;

        // Progress tracking
        private int _processedChunks = 0;
        private int _totalChunks = 0;

        public ParallelBacktestEngine(List<Bar> bars, string strategyName, string symbol)
        {
            _bars = bars ?? throw new ArgumentNullException(nameof(bars));
            _strategyName = strategyName;
            _symbol = symbol;
        }

        /// <summary>
        /// Chạy backtest song song
        /// </summary>
        public BacktestResult Run(Func<List<Bar>, int, SignalResult> getSignal)
        {
            var stopwatch = Stopwatch.StartNew();

            Console.WriteLine($"\n{'═',60}");
            Console.WriteLine($"🚀 STARTING PARALLEL BACKTEST: {_strategyName}");
            Console.WriteLine($"{'═',60}");
            Console.WriteLine($"Symbol: {_symbol}");
            Console.WriteLine($"Total bars: {_bars.Count:N0}");
            Console.WriteLine($"Chunk size: {ChunkSize}");
            Console.WriteLine($"CPU cores: {MaxDegreeOfParallelism}");
            Console.WriteLine($"Period: {_bars[0].OpenTime:yyyy-MM-dd} → {_bars[^1].OpenTime:yyyy-MM-dd}");
            Console.WriteLine($"{'─',60}\n");

            // ============================================
            // STEP 1: Chia bars thành chunks với overlap
            // ============================================
            var chunks = SplitIntoChunksWithOverlap(_bars, ChunkSize);
            _totalChunks = chunks.Count;

            Console.WriteLine($"📦 Total chunks: {_totalChunks}");
            Console.WriteLine($"⏳ Processing...\n");

            // ============================================
            // STEP 2: Chạy parallel backtest
            // ============================================
            var chunkResults = new ConcurrentBag<ChunkResult>();

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxDegreeOfParallelism
            };

            Parallel.ForEach(chunks, parallelOptions, (chunk, state, index) =>
            {
                try
                {
                    var chunkResult = ProcessChunk(chunk, getSignal, (int)index);
                    chunkResults.Add(chunkResult);

                    // Progress reporting
                    var processed = System.Threading.Interlocked.Increment(ref _processedChunks);
                    var progress = (double)processed / _totalChunks * 100;
                    Console.Write($"\r⏳ Progress: {progress:F1}% ({processed}/{_totalChunks} chunks) | Trades: {chunkResult.BacktestResult.Trades.Count}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"\n❌ Error processing chunk {index}: {ex.Message}");
                }
            });

            Console.WriteLine("\n");

            // ============================================
            // STEP 3: Merge results
            // ============================================
            Console.WriteLine("🔄 Merging results...");
            var finalResult = MergeChunkResults(chunkResults.OrderBy(r => r.ChunkIndex).ToList());

            stopwatch.Stop();
            finalResult.ExecutionTimeMs = stopwatch.ElapsedMilliseconds;

            Console.WriteLine($"\n{'═',60}");
            Console.WriteLine($"✅ BACKTEST COMPLETED");
            Console.WriteLine($"{'═',60}");
            Console.WriteLine($"⏱️  Execution time: {stopwatch.ElapsedMilliseconds:N0}ms ({stopwatch.Elapsed.TotalSeconds:F2}s)");
            Console.WriteLine($"🚀 Speed: {_bars.Count / stopwatch.Elapsed.TotalSeconds:N0} bars/second");
            Console.WriteLine($"📊 Total trades: {finalResult.Trades.Count}");
            Console.WriteLine($"{'─',60}\n");

            return finalResult;
        }

        /// <summary>
        /// Chia bars thành chunks với overlap để đảm bảo indicators chính xác
        /// </summary>
        private List<ChunkData> SplitIntoChunksWithOverlap(List<Bar> bars, int chunkSize)
        {
            var chunks = new List<ChunkData>();
            int overlapSize = 200; // Số bars overlap để tính indicators

            for (int i = 0; i < bars.Count; i += chunkSize)
            {
                int startIndex = Math.Max(0, i - overlapSize);
                int endIndex = Math.Min(bars.Count, i + chunkSize);

                var chunkBars = bars.Skip(startIndex).Take(endIndex - startIndex).ToList();

                chunks.Add(new ChunkData
                {
                    Index = chunks.Count,
                    Bars = chunkBars,
                    StartIndex = startIndex,
                    ActualStartIndex = i, // Index thực sự bắt đầu trade (không tính overlap)
                    EndIndex = endIndex
                });
            }

            return chunks;
        }

        /// <summary>
        /// Xử lý một chunk
        /// </summary>
        private ChunkResult ProcessChunk(ChunkData chunk, Func<List<Bar>, int, SignalResult> getSignal, int chunkIndex)
        {
            var result = new ChunkResult
            {
                ChunkIndex = chunkIndex,
                StartTime = chunk.Bars[0].OpenTime,
                EndTime = chunk.Bars[^1].OpenTime
            };

            // Tạo engine cho chunk này
            var engine = new BacktestEngine(chunk.Bars, _strategyName, _symbol)
            {
                InitialCapital = InitialCapital,
                PositionSize = PositionSize,
                UseStopLoss = UseStopLoss,
                StopLossPoints = StopLossPoints,
                UseTakeProfit = UseTakeProfit,
                TakeProfitPoints = TakeProfitPoints,
                CommissionRate = CommissionRate,
                LogAllSignals = false, // Tắt log để tăng tốc
                LogTradesOnly = false
            };

            // Chạy backtest cho chunk
            result.BacktestResult = engine.Run(getSignal);

            return result;
        }

        /// <summary>
        /// Merge kết quả từ các chunks
        /// </summary>
        private BacktestResult MergeChunkResults(List<ChunkResult> chunkResults)
        {
            if (chunkResults.Count == 0)
            {
                throw new InvalidOperationException("No chunk results to merge");
            }

            var merged = new BacktestResult
            {
                StrategyName = _strategyName,
                Symbol = _symbol,
                StartDate = _bars[0].OpenTime,
                EndDate = _bars[^1].CloseTime,
                TotalBars = _bars.Count,
                InitialCapital = InitialCapital,
                FinalCapital = InitialCapital,
                PeakCapital = InitialCapital,
                LowestCapital = InitialCapital
            };

            decimal runningCapital = InitialCapital;
            decimal peakCapital = InitialCapital;
            decimal lowestCapital = InitialCapital;

            var allTrades = new List<Trade>();
            var allSignals = new List<BacktestResult.SignalLog>();
            var allEquityPoints = new List<BacktestResult.EquityPoint>();

            // Merge từng chunk
            foreach (var chunk in chunkResults)
            {
                var chunkResult = chunk.BacktestResult;

                // ============================================
                // Merge trades
                // ============================================
                foreach (var trade in chunkResult.Trades)
                {
                    // Điều chỉnh capital dựa trên chunks trước
                    var capitalBefore = runningCapital;
                    runningCapital += trade.NetProfitLoss;

                    // Update peak/lowest
                    if (runningCapital > peakCapital)
                        peakCapital = runningCapital;
                    if (runningCapital < lowestCapital)
                        lowestCapital = runningCapital;

                    allTrades.Add(trade);
                }

                // ============================================
                // Merge signals (loại bỏ duplicate)
                // ============================================
                foreach (var signal in chunkResult.SignalLogs)
                {
                    // Chỉ thêm nếu chưa có signal tại thời điểm này
                    if (!allSignals.Any(s => s.Time == signal.Time && s.Action == signal.Action))
                    {
                        allSignals.Add(signal);
                    }
                }

                // ============================================
                // Merge equity curve
                // ============================================
                foreach (var point in chunkResult.EquityCurve)
                {
                    // Điều chỉnh equity dựa trên capital hiện tại
                    var adjustedEquity = runningCapital + (point.Equity - chunkResult.InitialCapital);

                    allEquityPoints.Add(new BacktestResult.EquityPoint
                    {
                        Time = point.Time,
                        Equity = adjustedEquity,
                        Drawdown = peakCapital - adjustedEquity,
                        DrawdownPercent = peakCapital > 0 ? ((peakCapital - adjustedEquity) / peakCapital * 100) : 0
                    });
                }
            }

            // ============================================
            // Gán kết quả đã merge
            // ============================================
            merged.Trades = allTrades;
            merged.SignalLogs = allSignals.OrderBy(s => s.Time).ToList();
            merged.EquityCurve = allEquityPoints.OrderBy(e => e.Time).ToList();
            merged.FinalCapital = runningCapital;
            merged.PeakCapital = peakCapital;
            merged.LowestCapital = lowestCapital;

            // ============================================
            // Tính lại metrics
            // ============================================
            merged.RecalculateMetrics();

            Console.WriteLine($"✅ Merged {chunkResults.Count} chunks:");
            Console.WriteLine($"   Total trades: {merged.Trades.Count}");
            Console.WriteLine($"   Total signals: {merged.SignalLogs.Count}");
            Console.WriteLine($"   Equity points: {merged.EquityCurve.Count}");

            return merged;
        }
    }

    /// <summary>
    /// Dữ liệu của một chunk
    /// </summary>
    internal class ChunkData
    {
        public int Index { get; set; }
        public List<Bar> Bars { get; set; } = new();
        public int StartIndex { get; set; }
        public int ActualStartIndex { get; set; }
        public int EndIndex { get; set; }
    }

    /// <summary>
    /// Kết quả của một chunk
    /// </summary>
    internal class ChunkResult
    {
        public int ChunkIndex { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        public BacktestResult BacktestResult { get; set; } = new();
    }
}
