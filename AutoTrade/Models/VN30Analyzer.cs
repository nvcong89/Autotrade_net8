using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AutoTrade.Clients;
using AutoTrade.Utils;

namespace AutoTrade.Models
{
    /// <summary>
    /// VN30 Basket Balance Analyzer
    /// Analyzes VN30 component stocks to determine market balance
    /// </summary>
    public class VN30Analyzer
    {
        // ═══════════════════════════════════════════════════════
        // CONFIGURATION
        // ═══════════════════════════════════════════════════════

        private readonly VN30Config _config;
        private readonly DNSEClient? _dnseClient;

        // ═══════════════════════════════════════════════════════
        // DATA STORAGE
        // ═══════════════════════════════════════════════════════

        private readonly ConcurrentDictionary<string, VN30StockData> _stockData = new();
        private VN30BasketBalance _currentBalance = new VN30BasketBalance();

        // ═══════════════════════════════════════════════════════
        // STATE
        // ═══════════════════════════════════════════════════════

        private volatile bool _isInitialized = false;
        private DateTime _lastUpdate = DateTime.MinValue;
        private System.Timers.Timer? _updateTimer;

        // ═══════════════════════════════════════════════════════
        // EVENTS
        // ═══════════════════════════════════════════════════════

        public event Action<VN30BasketBalance>? OnBalanceUpdated;

        // ═══════════════════════════════════════════════════════
        // PROPERTIES
        // ═══════════════════════════════════════════════════════

        public VN30BasketBalance CurrentBalance => _currentBalance;
        public bool IsInitialized => _isInitialized;
        public int LoadedStocks => _stockData.Count(s => s.Value.IsDataValid);

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        public VN30Analyzer(VN30Config config, DNSEClient? dnseClient = null)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _dnseClient = dnseClient;

            if (!_config.IsValid())
            {
                throw new ArgumentException("Invalid VN30 configuration");
            }

            InitializeStockData();
        }

        // ═══════════════════════════════════════════════════════
        // INITIALIZATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Initialize stock data structure
        /// </summary>
        private void InitializeStockData()
        {
            foreach (var kvp in _config.Weights)
            {
                _stockData[kvp.Key] = new VN30StockData
                {
                    Symbol = kvp.Key,
                    Weight = kvp.Value,
                    LastUpdate = DateTime.MinValue,
                    IsDataValid = false
                };
            }

            Logger.Info($"[VN30 ANALYZER] Initialized {_stockData.Count} stocks");
        }

        /// <summary>
        /// Load historical data for all VN30 stocks
        /// </summary>
        public async Task<bool> LoadHistoricalDataAsync()
        {
            if (_dnseClient == null)
            {
                Logger.Error("[VN30 ANALYZER] ❌ DNSE Client not available");
                return false;
            }

            Logger.Info($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Info($"[VN30 ANALYZER] 📥 LOADING VN30 HISTORICAL DATA");
            Logger.Info($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Info($"[VN30 ANALYZER] Total Stocks: {_config.Weights.Count}");
            Logger.Info($"[VN30 ANALYZER] Days: {_config.HistoricalDays}");
            Logger.Info($"[VN30 ANALYZER] Resolution: {_config.Resolution}");

            var startTime = DateTime.Now;
            int successCount = 0;
            int failCount = 0;

            var tasks = new List<Task>();

            foreach (var symbol in _config.Weights.Keys)
            {
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        Logger.Debug($"[VN30 ANALYZER] Loading {symbol}...");

                        var bars = await _dnseClient.GetBarsAsync(
                            symbol,
                            _config.Resolution,
                            _config.HistoricalDays,
                            "stock"
                        );

                        if (bars != null && bars.Count > 0)
                        {
                            if (_stockData.TryGetValue(symbol, out var stockData))
                            {
                                stockData.Bars = bars;
                                stockData.IsDataValid = true;

                                // Set reference price from first bar
                                stockData.ReferencePrice = bars.First().Open;

                                // Set current price from last bar
                                var lastBar = bars.Last();
                                stockData.CurrentPrice = lastBar.Close;
                                stockData.OpenPrice = lastBar.Open;
                                stockData.HighPrice = lastBar.High;
                                stockData.LowPrice = lastBar.Low;
                                stockData.CurrentVolume = lastBar.Volume;

                                // Calculate metrics
                                stockData.CalculateAverageVolume(_config.VolumeAveragePeriod);
                                stockData.CalculateMomentum(_config.ShortMomentumPeriod, _config.MediumMomentumPeriod);
                                stockData.UpdateCurrentData(stockData.CurrentPrice, stockData.CurrentVolume);

                                stockData.LastUpdate = DateTime.Now;

                                System.Threading.Interlocked.Increment(ref successCount);
                                Logger.Success($"[VN30 ANALYZER] ✅ {symbol}: {bars.Count} bars loaded");
                            }
                        }
                        else
                        {
                            System.Threading.Interlocked.Increment(ref failCount);
                            Logger.Warning($"[VN30 ANALYZER] ⚠️  {symbol}: No data");
                        }

                        // Rate limiting
                        await Task.Delay(10);
                    }
                    catch (Exception ex)
                    {
                        System.Threading.Interlocked.Increment(ref failCount);
                        Logger.Error($"[VN30 ANALYZER] ❌ {symbol}: {ex.Message}");
                    }
                }));
            }

            // Wait for all tasks
            await Task.WhenAll(tasks);

            var duration = (DateTime.Now - startTime).TotalSeconds;

            Logger.Info($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Info($"[VN30 ANALYZER] 📊 LOADING COMPLETE");
            Logger.Info($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Success($"[VN30 ANALYZER] ✅ Success: {successCount}/{_config.Weights.Count}");

            if (failCount > 0)
            {
                Logger.Warning($"[VN30 ANALYZER] ⚠️  Failed: {failCount}/{_config.Weights.Count}");
            }

            Logger.Info($"[VN30 ANALYZER] ⏱️  Duration: {duration:F2}s");
            Logger.Info($"[VN30 ANALYZER] ═══════════════════════════════════════\n");

            _isInitialized = successCount >= _config.MinStocksRequired;

            if (_isInitialized)
            {
                // Calculate initial balance
                CalculateBalance();
                Logger.Success($"[VN30 ANALYZER] ✅ Analyzer initialized successfully!");
            }
            else
            {
                Logger.Error($"[VN30 ANALYZER] ❌ Insufficient data: {successCount} < {_config.MinStocksRequired}");
            }

            return _isInitialized;
        }

        /// <summary>
        /// Update historical data for all VN30 stocks
        /// </summary>
        public async Task<bool> UpdateHistoricalDataAsync()
        {
            if (_dnseClient == null)
            {
                Logger.Error("[VN30 ANALYZER] ❌ DNSE Client not available");
                return false;
            }

            Logger.Debug($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Debug($"[VN30 ANALYZER] 📥 LOADING VN30 HISTORICAL DATA");
            Logger.Debug($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Debug($"[VN30 ANALYZER] Total Stocks: {_config.Weights.Count}");
            Logger.Debug($"[VN30 ANALYZER] Days: {_config.HistoricalDays}");
            Logger.Debug($"[VN30 ANALYZER] Resolution: {_config.Resolution}");

            var startTime = DateTime.Now;
            int successCount = 0;
            int failCount = 0;

            var tasks = new List<Task>();

            foreach (var symbol in _config.Weights.Keys)
            {
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        Logger.Debug($"[VN30 ANALYZER] Loading {symbol}...");

                        var bars = await _dnseClient.GetBarsAsync(
                            symbol,
                            _config.Resolution,
                            _config.HistoricalDays,
                            "stock"
                        );

                        if (bars != null && bars.Count > 0)
                        {
                            if (_stockData.TryGetValue(symbol, out var stockData))
                            {
                                stockData.Bars = bars;
                                stockData.IsDataValid = true;

                                // Set reference price from first bar
                                stockData.ReferencePrice = bars.First().Open;

                                // Set current price from last bar
                                var lastBar = bars.Last();
                                stockData.CurrentPrice = lastBar.Close;
                                stockData.OpenPrice = lastBar.Open;
                                stockData.HighPrice = lastBar.High;
                                stockData.LowPrice = lastBar.Low;
                                stockData.CurrentVolume = lastBar.Volume;

                                // Calculate metrics
                                stockData.CalculateAverageVolume(_config.VolumeAveragePeriod);
                                stockData.CalculateMomentum(_config.ShortMomentumPeriod, _config.MediumMomentumPeriod);
                                stockData.UpdateCurrentData(stockData.CurrentPrice, stockData.CurrentVolume);

                                stockData.LastUpdate = DateTime.Now;

                                System.Threading.Interlocked.Increment(ref successCount);
                                Logger.Debug($"[VN30 ANALYZER] ✅ {symbol}: {bars.Count} bars loaded");
                            }
                        }
                        else
                        {
                            System.Threading.Interlocked.Increment(ref failCount);
                            Logger.Warning($"[VN30 ANALYZER] ⚠️  {symbol}: No data");
                        }

                        // Rate limiting
                        await Task.Delay(10);
                    }
                    catch (Exception ex)
                    {
                        System.Threading.Interlocked.Increment(ref failCount);
                        Logger.Error($"[VN30 ANALYZER] ❌ {symbol}: {ex.Message}");
                    }
                }));
            }

            // Wait for all tasks
            await Task.WhenAll(tasks);

            var duration = (DateTime.Now - startTime).TotalSeconds;

            Logger.Debug($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Debug($"[VN30 ANALYZER] 📊 LOADING COMPLETE");
            Logger.Debug($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Logger.Debug($"[VN30 ANALYZER] ✅ Success: {successCount}/{_config.Weights.Count}");

            if (failCount > 0)
            {
                Logger.Warning($"[VN30 ANALYZER] ⚠️  Failed: {failCount}/{_config.Weights.Count}");
            }

            Logger.Debug($"[VN30 ANALYZER] ⏱️  Duration: {duration:F2}s");
            Logger.Debug($"[VN30 ANALYZER] ═══════════════════════════════════════\n");

            _isInitialized = successCount >= _config.MinStocksRequired;

            if (_isInitialized)
            {
                // Calculate initial balance
                //CalculateBalance();
                Logger.Debug($"[VN30 ANALYZER] ✅ Analyzer initialized successfully!");
            }
            else
            {
                Logger.Error($"[VN30 ANALYZER] ❌ Insufficient data: {successCount} < {_config.MinStocksRequired}");
            }

            return _isInitialized;
        }
        // ═══════════════════════════════════════════════════════
        // CALCULATION ENGINE
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Calculate VN30 basket balance
        /// </summary>
        public VN30BasketBalance CalculateBalance()
        {
            var balance = new VN30BasketBalance
            {
                CalculatedAt = DateTime.Now
            };

            try
            {
                // Get valid stocks (data not older than 5 minutes)
                var validStocks = _stockData.Values
                    .Where(s => s.IsDataValid && s.IsFresh(5))
                    .ToList();

                if (validStocks.Count < _config.MinStocksRequired)
                {
                    balance.IsValid = false;
                    Logger.Debug($"[VN30 ANALYZER] ⚠️  Insufficient valid stocks: {validStocks.Count} < {_config.MinStocksRequired}");
                    return balance;
                }

                decimal totalPriceScore = 0;
                decimal totalVolumeScore = 0;
                decimal totalWeight = 0;

                int bullish = 0;
                int bearish = 0;
                int neutral = 0;

                decimal weightedBullish = 0;
                decimal weightedBearish = 0;

                foreach (var stock in validStocks)
                {
                    // ═══════════════════════════════════════════════════
                    // CALCULATE PRICE SCORE (-1 to 1)
                    // ═══════════════════════════════════════════════════
                    decimal priceScore = CalculatePriceScore(stock);
                    stock.PriceScore = priceScore;

                    // ═══════════════════════════════════════════════════
                    // CALCULATE VOLUME SCORE (-1 to 1)
                    // ═══════════════════════════════════════════════════
                    decimal volumeScore = CalculateVolumeScore(stock, priceScore);
                    stock.VolumeScore = volumeScore;

                    // ═══════════════════════════════════════════════════
                    // COMBINE SCORES
                    // ═══════════════════════════════════════════════════
                    var combinedScore = (priceScore * _config.PriceWeight) +
                                       (volumeScore * _config.VolumeWeight);
                    stock.CombinedScore = combinedScore;

                    // Weighted accumulation
                    totalPriceScore += priceScore * stock.Weight;
                    totalVolumeScore += volumeScore * stock.Weight;
                    totalWeight += stock.Weight;

                    // Count sentiment
                    if (combinedScore > 0.2m)
                    {
                        bullish++;
                        weightedBullish += stock.Weight;
                    }
                    else if (combinedScore < -0.2m)
                    {
                        bearish++;
                        weightedBearish += stock.Weight;
                    }
                    else
                    {
                        neutral++;
                    }
                }

                // ═══════════════════════════════════════════════════
                // CALCULATE FINAL BALANCE SCORE
                // ═══════════════════════════════════════════════════
                if (totalWeight > 0)
                {
                    balance.PriceScore = totalPriceScore / totalWeight;
                    balance.VolumeScore = totalVolumeScore / totalWeight;
                    balance.BalanceScore = (balance.PriceScore * 0.7m) + (balance.VolumeScore * 0.3m);

                    balance.BullishStocks = bullish;
                    balance.BearishStocks = bearish;
                    balance.NeutralStocks = neutral;
                    balance.WeightedBullish = weightedBullish;
                    balance.WeightedBearish = weightedBearish;
                    balance.IsValid = true;

                    _currentBalance = balance;

                    // Trigger event
                    OnBalanceUpdated?.Invoke(balance);
                }
                else
                {
                    balance.IsValid = false;
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VN30 ANALYZER] ❌ Error calculating balance: {ex.Message}");
                balance.IsValid = false;
            }

            return balance;
        }

        /// <summary>
        /// Calculate price momentum score
        /// </summary>
        private decimal CalculatePriceScore(VN30StockData stock)
        {
            // Combine short-term and medium-term momentum
            // Short-term has more weight (0.6) vs medium-term (0.4)
            var shortWeight = 0.6m;
            var mediumWeight = 0.4m;

            var combinedMomentum = (stock.ShortTermMomentum * shortWeight) +
                                  (stock.MediumTermMomentum * mediumWeight);

            // Normalize to -1 to 1 range (assuming max ±7% change)
            var normalizedScore = Math.Max(-1m, Math.Min(1m, combinedMomentum / 0.07m));

            return normalizedScore;
        }

        /// <summary>
        /// Calculate volume strength score
        /// </summary>
        private decimal CalculateVolumeScore(VN30StockData stock, decimal priceScore)
        {
            if (stock.AverageVolume == 0)
                return 0;

            // Volume ratio strength
            var volumeRatio = stock.VolumeRatio;

            // Normalize volume strength (-1 to 1)
            // VolumeRatio > 2 = very high volume
            // VolumeRatio < 0.5 = very low volume
            var volumeStrength = Math.Max(-1m, Math.Min(1m, (volumeRatio - 1m) / 1m));

            // Volume score = volume strength × price direction
            // High volume + price up = bullish (positive)
            // High volume + price down = bearish (negative)
            // Low volume = neutral (close to 0)
            var volumeScore = volumeStrength * Math.Sign(priceScore);

            stock.VolumeStrength = volumeStrength;

            return volumeScore;
        }

        // ═══════════════════════════════════════════════════════
        // UPDATE METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Update single stock data (real-time)
        /// </summary>
        public void UpdateStockData(string symbol, decimal price, long volume)
        {
            if (!_stockData.TryGetValue(symbol, out var stockData))
                return;

            stockData.UpdateCurrentData(price, volume);
        }

        /// <summary>
        /// Start automatic balance updates
        /// </summary>
        public void StartAutoUpdate()
        {
            if (!_config.Enabled || !_isInitialized)
                return;

            _updateTimer = new System.Timers.Timer(_config.UpdateIntervalSeconds * 1000);
            _updateTimer.Elapsed += (sender, e) => OnUpdateTimerElapsed();
            _updateTimer.AutoReset = true;
            _updateTimer.Start();

            Logger.Info($"[VN30 ANALYZER] ✅ Auto-update started (interval: {_config.UpdateIntervalSeconds}s)");
        }

        /// <summary>
        /// Stop automatic updates
        /// </summary>
        public void StopAutoUpdate()
        {
            if (_updateTimer != null)
            {
                _updateTimer.Stop();
                _updateTimer.Dispose();
                _updateTimer = null;
                Logger.Debug("[VN30 ANALYZER] Auto-update stopped");
            }
        }

        private async void OnUpdateTimerElapsed()
        {
            try
            {
                var now = DateTime.Now;
                if ((now - _lastUpdate).TotalSeconds < _config.UpdateIntervalSeconds)
                    return;

                _lastUpdate = now;

                Logger.Debug("[VN30 ANALYZER] 🔄 Updating balance...");

                await UpdateHistoricalDataAsync();

                var balance = CalculateBalance();

                if (balance.IsValid)
                {
                    Logger.Info($"[VN30 ANALYZER] 📊 Balance: {balance.BalanceScore:+0.00;-0.00} ({balance.Sentiment})");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[VN30 ANALYZER] ❌ Update error: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // QUERY METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Check if balance supports trade direction
        /// </summary>
        public bool SupportsDirection(string direction)
        {
            if (!_config.Enabled || !_currentBalance.IsValid)
                return true; // Allow if disabled or invalid

            if (direction == "LONG")
            {
                return _currentBalance.SupportsLong(_config.BalanceThreshold);
            }
            else if (direction == "SHORT")
            {
                return _currentBalance.SupportsShort(_config.BalanceThreshold);
            }

            return true;
        }

        /// <summary>
        /// Get top performing stocks
        /// </summary>
        public List<VN30StockData> GetTopPerformers(int count = 5)
        {
            return _stockData.Values
                .Where(s => s.IsDataValid && s.IsFresh())
                .OrderByDescending(s => s.CombinedScore)
                .Take(count)
                .ToList();
        }

        /// <summary>
        /// Get worst performing stocks
        /// </summary>
        public List<VN30StockData> GetWorstPerformers(int count = 5)
        {
            return _stockData.Values
                .Where(s => s.IsDataValid && s.IsFresh())
                .OrderBy(s => s.CombinedScore)
                .Take(count)
                .ToList();
        }

        /// <summary>
        /// Get stock data by symbol
        /// </summary>
        public VN30StockData? GetStockData(string symbol)
        {
            return _stockData.TryGetValue(symbol, out var data) ? data : null;
        }

        // ═══════════════════════════════════════════════════════
        // DISPLAY METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Print detailed balance report
        /// </summary>
        public void PrintBalanceReport()
        {
            if (!_currentBalance.IsValid)
            {
                Logger.Warning("[VN30 ANALYZER] ⚠️  Balance data invalid");
                return;
            }

            Console.WriteLine($"\n[VN30 ANALYZER] ═══════════════════════════════════════");
            Console.WriteLine($"[VN30 ANALYZER] 📊 VN30 BASKET BALANCE REPORT");
            Console.WriteLine($"[VN30 ANALYZER] ═══════════════════════════════════════");
            Console.WriteLine($"[VN30 ANALYZER] Balance Score:    {_currentBalance.BalanceScore:+0.00;-0.00} ({_currentBalance.Sentiment})");
            Console.WriteLine($"[VN30 ANALYZER] Price Score:      {_currentBalance.PriceScore:+0.00;-0.00}");
            Console.WriteLine($"[VN30 ANALYZER] Volume Score:     {_currentBalance.VolumeScore:+0.00;-0.00}");
            Console.WriteLine($"[VN30 ANALYZER] ───────────────────────────────────────");
            Console.WriteLine($"[VN30 ANALYZER] Bullish Stocks:   {_currentBalance.BullishStocks} ({_currentBalance.BullishPercent:F1}%)");
            Console.WriteLine($"[VN30 ANALYZER] Bearish Stocks:   {_currentBalance.BearishStocks} ({_currentBalance.BearishPercent:F1}%)");
            Console.WriteLine($"[VN30 ANALYZER] Neutral Stocks:   {_currentBalance.NeutralStocks}");
            Console.WriteLine($"[VN30 ANALYZER] ───────────────────────────────────────");
            Console.WriteLine($"[VN30 ANALYZER] Weighted Bullish: {_currentBalance.WeightedBullish:P1}");
            Console.WriteLine($"[VN30 ANALYZER] Weighted Bearish: {_currentBalance.WeightedBearish:P1}");
            Console.WriteLine($"[VN30 ANALYZER] Weighted Net:     {_currentBalance.WeightedNet:+0.00;-0.00}");
            Console.WriteLine($"[VN30 ANALYZER] ───────────────────────────────────────");
            Console.WriteLine($"[VN30 ANALYZER] Total Stocks:     {_currentBalance.TotalStocks}/30");
            Console.WriteLine($"[VN30 ANALYZER] Calculated At:    {_currentBalance.CalculatedAt:HH:mm:ss}");
            Console.WriteLine($"[VN30 ANALYZER] ═══════════════════════════════════════\n");

            // Top performers
            var topPerformers = GetTopPerformers(5);
            if (topPerformers.Any())
            {
                Console.WriteLine($"[VN30 ANALYZER] 🔝 TOP 5 PERFORMERS:");
                foreach (var stock in topPerformers)
                {
                    Console.WriteLine($"[VN30 ANALYZER]    {stock.Symbol,-6} {stock.CombinedScore:+0.00;-0.00} ({stock.Sentiment})");
                }
            }

            // Worst performers
            var worstPerformers = GetWorstPerformers(5);
            if (worstPerformers.Any())
            {
                Console.WriteLine($"\n[VN30 ANALYZER] 📉 WORST 5 PERFORMERS:");
                foreach (var stock in worstPerformers)
                {
                    Console.WriteLine($"[VN30 ANALYZER]    {stock.Symbol,-6} {stock.CombinedScore:+0.00;-0.00} ({stock.Sentiment})");
                }
            }

            Console.WriteLine();
        }

        // ═══════════════════════════════════════════════════════
        // CLEANUP
        // ═══════════════════════════════════════════════════════

        public void Dispose()
        {
            StopAutoUpdate();
            _stockData.Clear();
            Logger.Debug("[VN30 ANALYZER] Disposed");
        }
    }
}
