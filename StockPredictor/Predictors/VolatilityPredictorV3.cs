using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.ML;
using Microsoft.ML.Data;
using StockPredictor.Models;
using StockPredictor.Indicators;
using MathNet.Numerics.Statistics;

namespace StockPredictor.Predictors
{
    /// <summary>
    /// Volatility Predictor V3 - Advanced ML Model (Fixed Version)
    /// </summary>
    public class VolatilityPredictorV3 : IVolatilityPredictor
    {
        private readonly MLContext _mlContext;
        private ITransformer? _model;
        private DataViewSchema? _modelSchema;

        private List<string> _featureColumns = new();
        private decimal _volThreshold = 0;

        public bool IsTrained => _model != null;

        public int LookbackPeriod { get; set; } = 5;
        public int MaxBarsHistory { get; set; } = 100;

        public VolatilityPredictorV3()
        {
            _mlContext = new MLContext(seed: 42);
        }

        /// <summary>
        /// Safe division - tránh chia cho 0
        /// </summary>
        private float SafeDivide(decimal numerator, decimal denominator, float defaultValue = 0f)
        {
            // decimal không có IsNaN/IsInfinity, chỉ cần check == 0
            if (denominator == 0)
                return defaultValue;

            try
            {
                var result = numerator / denominator;
                return (float)result;
            }
            catch
            {
                return defaultValue;
            }
        }

        /// <summary>
        /// Safe convert decimal to float
        /// </summary>
        private float SafeFloat(decimal value, float defaultValue = 0f)
        {
            try
            {
                var floatValue = (float)value;

                // Check float result for NaN/Infinity
                if (float.IsNaN(floatValue) || float.IsInfinity(floatValue))
                    return defaultValue;

                return floatValue;
            }
            catch
            {
                return defaultValue;
            }
        }

        /// <summary>
        /// Tính toán các chỉ báo kỹ thuật nâng cao
        /// </summary>
        private List<FeatureRow> CalculateAdvancedIndicators(List<BarData> bars)
        {
            var features = new List<FeatureRow>();

            try
            {
                Console.WriteLine($"📊 Tính toán indicators cho {bars.Count} bars...");

                // Extract basic data
                var closes = bars.Select(b => b.Close).ToList();
                var highs = bars.Select(b => b.High).ToList();
                var lows = bars.Select(b => b.Low).ToList();
                var opens = bars.Select(b => b.Open).ToList();
                var volumes = bars.Select(b => (decimal)b.Volume).ToList();
                var ranges = bars.Select(b => b.Range).ToList();

                // Validate data
                if (closes.Any(c => c <= 0))
                {
                    throw new ArgumentException("Phát hiện giá Close <= 0");
                }

                Console.WriteLine("  ✓ Extracted basic data");

                // === VOLATILITY INDICATORS ===
                var atr14 = TechnicalIndicators.CalculateATR(bars, 14);
                var atr7 = TechnicalIndicators.CalculateATR(bars, 7);
                var atr21 = TechnicalIndicators.CalculateATR(bars, 21);
                Console.WriteLine($"  ✓ Calculated ATR (atr14: {atr14.Count}, atr21: {atr21.Count})");

                var hv10 = VolatilityIndicators.CalculateHistoricalVolatility(closes, 10);
                var hv20 = VolatilityIndicators.CalculateHistoricalVolatility(closes, 20);
                Console.WriteLine($"  ✓ Calculated Historical Volatility (hv10: {hv10.Count}, hv20: {hv20.Count})");

                var gkVol = VolatilityIndicators.CalculateGarmanKlassVolatility(bars, 10);
                var volOfVol = VolatilityIndicators.CalculateVolatilityOfVolatility(hv10, 10);
                Console.WriteLine($"  ✓ Calculated Advanced Volatility (gkVol: {gkVol.Count}, volOfVol: {volOfVol.Count})");

                // === MOVING AVERAGES ===
                var sma5 = TechnicalIndicators.CalculateSMA(closes, 5);
                var sma10 = TechnicalIndicators.CalculateSMA(closes, 10);
                var sma20 = TechnicalIndicators.CalculateSMA(closes, 20);

                var rangeSma5 = TechnicalIndicators.CalculateSMA(ranges, 5);
                var rangeSma10 = TechnicalIndicators.CalculateSMA(ranges, 10);
                var rangeSma20 = TechnicalIndicators.CalculateSMA(ranges, 20);
                Console.WriteLine($"  ✓ Calculated Moving Averages (sma20: {sma20.Count}, rangeSma20: {rangeSma20.Count})");

                // === RSI ===
                var rsi14 = TechnicalIndicators.CalculateRSI(closes, 14);
                var rangeRsi = TechnicalIndicators.CalculateRSI(ranges, 14);
                Console.WriteLine($"  ✓ Calculated RSI (rsi14: {rsi14.Count}, rangeRsi: {rangeRsi.Count})");

                // === BOLLINGER BANDS ===
                var (bbUpper20, bbMiddle20, bbLower20) = TechnicalIndicators.CalculateBollingerBands(closes, 20, 2);
                Console.WriteLine($"  ✓ Calculated Bollinger Bands (bbMiddle20: {bbMiddle20.Count})");

                // BB Width
                var bbWidth20 = new List<decimal>();
                for (int i = 0; i < closes.Count; i++)
                {
                    if (i < bbMiddle20.Count && bbMiddle20[i] != 0)
                    {
                        var width = ((bbUpper20[i] - bbLower20[i]) / bbMiddle20[i]) * 100;
                        bbWidth20.Add(width);
                    }
                    else
                    {
                        bbWidth20.Add(0);
                    }
                }

                // === ROC ===
                var roc5 = TechnicalIndicators.CalculateROC(closes, 5);
                var roc10 = TechnicalIndicators.CalculateROC(closes, 10);
                Console.WriteLine($"  ✓ Calculated ROC (roc5: {roc5.Count}, roc10: {roc10.Count})");

                // === VOLUME ===
                var volumeSma5 = TechnicalIndicators.CalculateSMA(volumes, 5);
                var volumeSma20 = TechnicalIndicators.CalculateSMA(volumes, 20);
                Console.WriteLine($"  ✓ Calculated Volume indicators (volumeSma5: {volumeSma5.Count}, volumeSma20: {volumeSma20.Count})");

                // === BUILD FEATURE ROWS ===
                Console.WriteLine("  🔄 Building feature rows...");

                // FIX: Tìm index bắt đầu an toàn - CHỈ CẦN ĐỦ DỮ LIỆU CHO INDICATORS DÀI NHẤT
                // Không dùng .Count của indicators vì chúng có thể = bars.Count
                int minRequiredBars = 30; // Đủ cho ATR21, HV20, BB20, RSI14
                int startIndex = minRequiredBars;

                Console.WriteLine($"  📍 Start index: {startIndex} (total bars: {bars.Count})");

                // Validate các indicators có đủ dữ liệu không
                int validIndexCount = 0;

                for (int i = startIndex; i < bars.Count; i++)
                {
                    try
                    {
                        // Validate index cho TẤT CẢ indicators
                        if (i >= atr14.Count || i >= atr7.Count || i >= atr21.Count ||
                            i >= hv10.Count || i >= hv20.Count ||
                            i >= gkVol.Count || i >= volOfVol.Count ||
                            i >= sma5.Count || i >= sma10.Count || i >= sma20.Count ||
                            i >= rangeSma5.Count || i >= rangeSma10.Count || i >= rangeSma20.Count ||
                            i >= rsi14.Count || i >= rangeRsi.Count ||
                            i >= bbMiddle20.Count || i >= bbUpper20.Count || i >= bbLower20.Count ||
                            i >= bbWidth20.Count ||
                            i >= roc5.Count || i >= roc10.Count ||
                            i >= volumeSma5.Count || i >= volumeSma20.Count)
                        {
                            Console.WriteLine($"  ⚠️ Index {i} vượt quá bounds của một số indicators");
                            continue;
                        }

                        var bar = bars[i];

                        // Skip invalid bars
                        if (bar.Close <= 0 || bar.Range <= 0)
                        {
                            Console.WriteLine($"  ⚠️ Invalid bar at index {i}: Close={bar.Close}, Range={bar.Range}");
                            continue;
                        }

                        var row = new FeatureRow
                        {
                            // Target (next day range) - Skip nếu là bar cuối
                            TargetRange = i < bars.Count - 1 ? SafeFloat(bars[i + 1].Range) : 0,

                            // Current bar
                            Range = SafeFloat(bar.Range),
                            RangePct = SafeFloat((bar.Range / bar.Close) * 100),
                            BodyPct = SafeDivide(bar.Body * 100, bar.Range, 50f),

                            // ATR
                            ATR14 = SafeFloat(atr14[i]),
                            ATR7 = SafeFloat(atr7[i]),
                            ATR21 = SafeFloat(atr21[i]),
                            ATRPct = SafeDivide(atr14[i] * 100, bar.Close),

                            // Historical Volatility
                            HV10 = SafeFloat(hv10[i]),
                            HV20 = SafeFloat(hv20[i]),

                            // Advanced Volatility
                            GKVol = SafeFloat(gkVol[i]),
                            VolOfVol = SafeFloat(volOfVol[i]),

                            // Range indicators
                            RangeSMA5 = SafeFloat(rangeSma5[i]),
                            RangeSMA10 = SafeFloat(rangeSma10[i]),
                            RangeSMA20 = SafeFloat(rangeSma20[i]),
                            RangeExpansion = SafeDivide(bar.Range, rangeSma5[i], 1f),

                            // RSI
                            RSI14 = SafeFloat(rsi14[i]),
                            RangeRSI = SafeFloat(rangeRsi[i]),

                            // Bollinger Bands
                            BBWidth20 = SafeFloat(bbWidth20[i]),
                            BBPosition = SafeDivide(
                                (bar.Close - bbMiddle20[i]),
                                (bbUpper20[i] - bbLower20[i]),
                                0.5f
                            ),

                            // ROC
                            ROC5 = SafeFloat(roc5[i]),
                            ROC10 = SafeFloat(roc10[i]),

                            // Volume
                            VolumeRatio = SafeDivide(volumes[i], volumeSma5[i], 1f),
                            VolumeZScore = CalculateZScore(volumes, i, 20),

                            // Lag features
                            RangeLag1 = i >= 1 ? SafeFloat(bars[i - 1].Range) : 0,
                            RangeLag2 = i >= 2 ? SafeFloat(bars[i - 2].Range) : 0,
                            RangeLag3 = i >= 3 ? SafeFloat(bars[i - 3].Range) : 0,

                            ATR14Lag1 = i >= 1 && i - 1 < atr14.Count ? SafeFloat(atr14[i - 1]) : 0,
                            HV10Lag1 = i >= 1 && i - 1 < hv10.Count ? SafeFloat(hv10[i - 1]) : 0,
                        };

                        // Validate row - kiểm tra NaN/Infinity
                        if (IsValidFeatureRow(row))
                        {
                            features.Add(row);
                            validIndexCount++;
                        }
                        else
                        {
                            Console.WriteLine($"  ⚠️ Skipped invalid row at index {i}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"  ⚠️ Error at index {i}: {ex.Message}");
                    }
                }

                Console.WriteLine($"  ✅ Created {features.Count} valid feature rows from {validIndexCount} processed indices");
                Console.WriteLine($"  📊 Success rate: {(features.Count * 100.0 / Math.Max(1, bars.Count - startIndex)):F1}%");

                if (features.Count == 0)
                {
                    Console.WriteLine("\n❌ DEBUG INFO:");
                    Console.WriteLine($"   Bars count: {bars.Count}");
                    Console.WriteLine($"   Start index: {startIndex}");
                    Console.WriteLine($"   ATR14 count: {atr14.Count}");
                    Console.WriteLine($"   HV10 count: {hv10.Count}");
                    Console.WriteLine($"   RSI14 count: {rsi14.Count}");
                    Console.WriteLine($"   BB Middle count: {bbMiddle20.Count}");

                    throw new Exception("Không tạo được feature rows nào! Kiểm tra dữ liệu đầu vào.");
                }

                return features;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Lỗi trong CalculateAdvancedIndicators: {ex.Message}");
                Console.WriteLine($"   Stack trace: {ex.StackTrace}");
                throw;
            }
        }


        /// <summary>
        /// Validate feature row - kiểm tra NaN/Infinity
        /// </summary>
        private bool IsValidFeatureRow(FeatureRow row)
        {
            var properties = typeof(FeatureRow).GetProperties();

            foreach (var prop in properties)
            {
                if (prop.PropertyType == typeof(float))
                {
                    var value = (float)prop.GetValue(row)!;

                    if (float.IsNaN(value) || float.IsInfinity(value))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Tính Z-Score (Safe version)
        /// </summary>
        private float CalculateZScore(List<decimal> data, int index, int period)
        {
            try
            {
                if (index < period || data.Count == 0)
                    return 0;

                var slice = data.Skip(Math.Max(0, index - period + 1))
                               .Take(period)
                               .Select(x => (double)x)
                               .ToList();

                if (slice.Count < 2)
                    return 0;

                var mean = slice.Average();
                var std = slice.StandardDeviation();

                if (std == 0 || double.IsNaN(std) || double.IsInfinity(std))
                    return 0;

                var zScore = ((double)data[index] - mean) / std;

                if (double.IsNaN(zScore) || double.IsInfinity(zScore))
                    return 0;

                // Clamp to reasonable range
                return (float)Math.Max(-5, Math.Min(5, zScore));
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Huấn luyện model
        /// </summary>
        public async Task TrainAsync(List<BarData> bars)
        {
            await Task.Run(() =>
            {
                try
                {
                    if (bars == null || bars.Count == 0)
                    {
                        throw new ArgumentException("Danh sách bars rỗng");
                    }

                    if (bars.Count < 50)
                    {
                        throw new ArgumentException($"Cần ít nhất 50 bars, hiện có {bars.Count}");
                    }

                    Console.WriteLine($"\n📊 Bắt đầu training với {bars.Count} bars...");

                    // Calculate features
                    var features = CalculateAdvancedIndicators(bars);

                    if (features.Count == 0)
                    {
                        throw new Exception("Không có feature rows hợp lệ sau khi tính toán");
                    }

                    // Remove last row (no target)
                    features = features.Take(features.Count - 1).ToList();

                    if (features.Count < 20)
                    {
                        throw new Exception($"Không đủ dữ liệu để train (cần >= 20, có {features.Count})");
                    }

                    Console.WriteLine($"✓ Đã tính toán {features.Count} feature rows");

                    // Convert to IDataView
                    var dataView = _mlContext.Data.LoadFromEnumerable(features);

                    // Get feature column names
                    _featureColumns = typeof(FeatureRow)
                        .GetProperties()
                        .Where(p => p.Name != "TargetRange")
                        .Select(p => p.Name)
                        .ToList();

                    Console.WriteLine($"✓ Features: {_featureColumns.Count} columns");

                    // Build pipeline
                    var pipeline = _mlContext.Transforms.Concatenate("Features", _featureColumns.ToArray())
                        .Append(_mlContext.Transforms.NormalizeMinMax("Features"))
                        .Append(_mlContext.Transforms.ReplaceMissingValues("Features"))
                        .Append(_mlContext.Regression.Trainers.FastTree(
                            labelColumnName: "TargetRange",
                            featureColumnName: "Features",
                            numberOfLeaves: 50,
                            numberOfTrees: 300,
                            minimumExampleCountPerLeaf: 10,
                            learningRate: 0.05
                        ));

                    Console.WriteLine("🤖 Đang training model...");

                    // Train
                    _model = pipeline.Fit(dataView);
                    _modelSchema = dataView.Schema;

                    // Calculate volatility threshold
                    var atr14Values = features.Select(f => f.ATR14).Where(v => !float.IsNaN(v) && !float.IsInfinity(v)).ToList();

                    if (atr14Values.Count > 0)
                    {
                        _volThreshold = (decimal)atr14Values.Median();
                    }
                    else
                    {
                        _volThreshold = 10; // Default fallback
                    }

                    Console.WriteLine($"✓ Volatility threshold: {_volThreshold:F2}");
                    Console.WriteLine("✅ Training hoàn tất!");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Lỗi trong TrainAsync: {ex.Message}");
                    Console.WriteLine($"   Type: {ex.GetType().Name}");
                    Console.WriteLine($"   Stack: {ex.StackTrace}");
                    throw;
                }
            });
        }

        /// <summary>
        /// Dự báo 1 ngày
        /// </summary>
        public async Task<DayPrediction> PredictNextDayAsync(List<BarData> bars)
        {
            return await Task.Run(() =>
            {
                try
                {
                    if (!IsTrained)
                    {
                        throw new InvalidOperationException("Model chưa được train");
                    }

                    if (bars == null || bars.Count == 0)
                    {
                        throw new ArgumentException("Danh sách bars rỗng");
                    }

                    // Calculate features
                    var features = CalculateAdvancedIndicators(bars);

                    if (features.Count == 0)
                    {
                        throw new Exception("Không tạo được features cho prediction");
                    }

                    var latestFeature = features.Last();

                    // Create prediction engine
                    var predictionEngine = _mlContext.Model.CreatePredictionEngine<FeatureRow, RangePrediction>(_model!);

                    // Predict
                    var prediction = predictionEngine.Predict(latestFeature);

                    var currentClose = bars.Last().Close;
                    var predictedRange = (decimal)prediction.Score;

                    // Validate prediction (decimal không có IsNaN/IsInfinity)
                    if (predictedRange <= 0)
                    {
                        // Fallback to recent average
                        predictedRange = bars.TakeLast(10).Average(b => b.Range);
                    }

                    // Ensure reasonable values (min 0.1% of close price)
                    var minRange = currentClose * 0.001m;
                    predictedRange = Math.Max(predictedRange, minRange);

                    // Calculate confidence
                    var recentRanges = bars.TakeLast(10).Select(b => b.Range).ToList();
                    var rangeStd = (decimal)recentRanges.Select(r => (double)r).StandardDeviation();
                    var rangeStability = 1 - Math.Min(1, rangeStd / recentRanges.Average());
                    var confidence = rangeStability * 100;
                    confidence = Math.Max(50, Math.Min(95, confidence));

                    return new DayPrediction
                    {
                        PredictedRange = Math.Round(predictedRange, 2),
                        PredictedRangePct = Math.Round((predictedRange / currentClose) * 100, 2),
                        ConfidenceLevel = Math.Round(confidence, 1),
                        ConfidenceIntervalLower = Math.Round(predictedRange * 0.7m, 2),
                        ConfidenceIntervalMedian = Math.Round(predictedRange, 2),
                        ConfidenceIntervalUpper = Math.Round(predictedRange * 1.3m, 2),
                        PredictedHighEstimate = Math.Round(currentClose + predictedRange * 0.6m, 2),
                        PredictedLowEstimate = Math.Round(currentClose - predictedRange * 0.4m, 2)
                    };
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Lỗi trong PredictNextDayAsync: {ex.Message}");
                    throw;
                }
            });
        }

        /// <summary>
        /// Dự báo N ngày
        /// </summary>
        public async Task<PredictionResult> PredictNextNDaysAsync(List<BarData> bars, int forecastDays)
        {
            return await Task.Run(async () =>
            {
                try
                {
                    if (!IsTrained)
                    {
                        throw new InvalidOperationException("Model chưa được train");
                    }

                    if (forecastDays < 1 || forecastDays > 10)
                    {
                        throw new ArgumentException("Forecast days phải từ 1-10");
                    }

                    Console.WriteLine($"\n🔮 Bắt đầu dự báo {forecastDays} ngày...");

                    var result = new PredictionResult
                    {
                        PredictionDate = DateTime.Now,
                        CurrentClose = bars.Last().Close,
                        ForecastDays = forecastDays,
                        ModelType = "ML.NET FastTree Regression"
                    };

                    var simulatedBars = new List<BarData>(bars);
                    var predictions = new List<decimal>();
                    var confidences = new List<decimal>();

                    for (int day = 1; day <= forecastDays; day++)
                    {
                        Console.WriteLine($"  📅 Dự báo ngày {day}/{forecastDays}...");

                        try
                        {
                            // Predict
                            var dayPrediction = await PredictNextDayAsync(simulatedBars);

                            // Confidence decay
                            var confidenceDecay = (decimal)Math.Pow(0.85, day - 1);
                            dayPrediction.ConfidenceLevel *= confidenceDecay;
                            dayPrediction.ConfidenceLevel = Math.Max(40, Math.Min(95, dayPrediction.ConfidenceLevel));

                            predictions.Add(dayPrediction.PredictedRange);
                            confidences.Add(dayPrediction.ConfidenceLevel);

                            result.Days[$"day_{day}"] = dayPrediction;

                            // Simulate next bar
                            if (day < forecastDays)
                            {
                                var lastBar = simulatedBars.Last();
                                var random = new Random(DateTime.Now.Millisecond + day);

                                var nextClose = lastBar.Close + (decimal)(random.NextDouble() - 0.5) * dayPrediction.PredictedRange * 0.3m;
                                var nextOpen = lastBar.Close + (decimal)(random.NextDouble() - 0.5) * dayPrediction.PredictedRange * 0.2m;
                                var nextHigh = Math.Max(nextOpen, nextClose) + dayPrediction.PredictedRange * 0.6m;
                                var nextLow = Math.Min(nextOpen, nextClose) - dayPrediction.PredictedRange * 0.4m;

                                simulatedBars.Add(new BarData
                                {
                                    Date = lastBar.Date.AddDays(1),
                                    Open = Math.Max(0.01m, nextOpen),
                                    High = Math.Max(0.01m, nextHigh),
                                    Low = Math.Max(0.01m, nextLow),
                                    Close = Math.Max(0.01m, nextClose),
                                    Volume = lastBar.Volume
                                });
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"  ⚠️ Lỗi ngày {day}: {ex.Message}");
                            break;
                        }
                    }

                    // Summary
                    if (predictions.Count > 0)
                    {
                        result.Summary = new PredictionSummary
                        {
                            AvgRange = Math.Round(predictions.Average(), 2),
                            TotalRange = Math.Round(predictions.Sum(), 2),
                            AvgConfidence = Math.Round(confidences.Average(), 1),
                            Trend = AnalyzeTrend(predictions),
                            RiskLevel = AssessRisk(predictions, confidences)
                        };
                    }
                    else
                    {
                        result.Summary = new PredictionSummary
                        {
                            AvgRange = 0,
                            TotalRange = 0,
                            AvgConfidence = 0,
                            Trend = "Không có dữ liệu",
                            RiskLevel = "KHÔNG XÁC ĐỊNH"
                        };
                    }

                    Console.WriteLine($"✅ Hoàn tất dự báo {predictions.Count}/{forecastDays} ngày!");

                    return result;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Lỗi trong PredictNextNDaysAsync: {ex.Message}");
                    throw;
                }
            });
        }

        /// <summary>
        /// Phân tích xu hướng
        /// </summary>
        private string AnalyzeTrend(List<decimal> predictions)
        {
            if (predictions.Count < 2) return "Không đủ dữ liệu";

            var firstPred = predictions.First();
            var lastPred = predictions.Last();

            if (firstPred == 0) return "Không xác định";

            var changePct = ((lastPred - firstPred) / firstPred) * 100;

            if (changePct > 20)
                return $"TĂNG MẠNH - Volatility tăng {changePct:F1}%";
            else if (changePct > 10)
                return $"TĂNG - Biến động tăng {changePct:F1}%";
            else if (changePct < -20)
                return $"GIẢM MẠNH - Volatility giảm {Math.Abs(changePct):F1}%";
            else if (changePct < -10)
                return $"GIẢM - Biến động giảm {Math.Abs(changePct):F1}%";
            else
                return $"ỔN ĐỊNH - Biến động dao động ±{Math.Abs(changePct):F1}%";
        }

        /// <summary>
        /// Đánh giá rủi ro
        /// </summary>
        private string AssessRisk(List<decimal> predictions, List<decimal> confidences)
        {
            if (predictions.Count == 0) return "KHÔNG XÁC ĐỊNH";

            var avgPred = predictions.Average();
            var avgConf = confidences.Average();
            var volatilityTrend = predictions.Count >= 2 && predictions.First() > 0
                ? predictions.Last() / predictions.First()
                : 1;

            if (avgPred > 50 && volatilityTrend > 1.2m)
                return "RẤT CAO ⚠️⚠️⚠️";
            else if (avgPred > 40 || volatilityTrend > 1.15m)
                return "CAO ⚠️⚠️";
            else if (avgPred > 30 || avgConf < 60)
                return "TRUNG BÌNH ⚠️";
            else
                return "THẤP ✅";
        }

        /// <summary>
        /// Backtest
        /// </summary>
        public async Task<BacktestResult> BacktestAsync(List<BarData> bars, int testDays)
        {
            return await Task.Run(async () =>
            {
                try
                {
                    Console.WriteLine($"\n🔍 Bắt đầu backtest với {testDays} ngày...");

                    var predictions = new List<decimal>();
                    var actuals = new List<decimal>();

                    for (int i = 0; i < testDays; i++)
                    {
                        var trainEnd = bars.Count - testDays + i;
                        if (trainEnd < 50) continue;

                        var trainBars = bars.Take(trainEnd).ToList();

                        try
                        {
                            // Train
                            await TrainAsync(trainBars);

                            // Predict
                            var prediction = await PredictNextDayAsync(trainBars);
                            var actual = bars[trainEnd].Range;

                            predictions.Add(prediction.PredictedRange);
                            actuals.Add(actual);

                            if ((i + 1) % 5 == 0)
                            {
                                Console.WriteLine($"  ✓ Tested {i + 1}/{testDays} days");
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"  ⚠️ Error at day {i + 1}: {ex.Message}");
                        }
                    }

                    if (predictions.Count == 0)
                    {
                        throw new Exception("Không thể thực hiện backtest");
                    }

                    // Calculate metrics
                    var errors = predictions.Zip(actuals, (p, a) => Math.Abs(p - a)).ToList();
                    var mae = errors.Average();
                    var mape = predictions.Zip(actuals, (p, a) => a > 0 ? Math.Abs((p - a) / a) * 100 : 0).Average();
                    var rmse = (decimal)Math.Sqrt((double)errors.Select(e => e * e).Average());

                    var result = new BacktestResult
                    {
                        MAE = Math.Round(mae, 2),
                        MAPE = Math.Round(mape, 2),
                        RMSE = Math.Round(rmse, 2),
                        Accuracy = Math.Round(Math.Max(0, 100 - mape), 2),
                        Predictions = predictions,
                        Actuals = actuals,
                        AvgPrediction = Math.Round(predictions.Average(), 2),
                        AvgActual = Math.Round(actuals.Average(), 2),
                        StdPrediction = Math.Round((decimal)predictions.Select(p => (double)p).StandardDeviation(), 2),
                        StdActual = Math.Round((decimal)actuals.Select(a => (double)a).StandardDeviation(), 2),
                        MaxError = Math.Round(errors.Max(), 2),
                        MaxErrorDay = errors.IndexOf(errors.Max()) + 1
                    };

                    Console.WriteLine($"✅ Backtest hoàn tất!");
                    Console.WriteLine($"   MAE: {result.MAE} | MAPE: {result.MAPE}% | Accuracy: {result.Accuracy}%");

                    return result;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ Lỗi trong BacktestAsync: {ex.Message}");
                    throw;
                }
            });
        }

        /// <summary>
        /// Lấy feature importance
        /// </summary>
        public Dictionary<string, double> GetFeatureImportance(int topN = 20)
        {
            // ML.NET FastTree doesn't expose feature importance directly
            // Return feature names as placeholder
            var importance = new Dictionary<string, double>();

            foreach (var feature in _featureColumns.Take(topN))
            {
                importance[feature] = 1.0 / _featureColumns.Count;
            }

            return importance;
        }
    }

    // === FEATURE ROW CLASS ===
    public class FeatureRow
    {
        public float TargetRange { get; set; }

        // Basic
        public float Range { get; set; }
        public float RangePct { get; set; }
        public float BodyPct { get; set; }

        // ATR
        public float ATR14 { get; set; }
        public float ATR7 { get; set; }
        public float ATR21 { get; set; }
        public float ATRPct { get; set; }

        // Volatility
        public float HV10 { get; set; }
        public float HV20 { get; set; }
        public float GKVol { get; set; }
        public float VolOfVol { get; set; }

        // Range indicators
        public float RangeSMA5 { get; set; }
        public float RangeSMA10 { get; set; }
        public float RangeSMA20 { get; set; }
        public float RangeExpansion { get; set; }

        // RSI
        public float RSI14 { get; set; }
        public float RangeRSI { get; set; }

        // Bollinger Bands
        public float BBWidth20 { get; set; }
        public float BBPosition { get; set; }

        // ROC
        public float ROC5 { get; set; }
        public float ROC10 { get; set; }

        // Volume
        public float VolumeRatio { get; set; }
        public float VolumeZScore { get; set; }

        // Lag features
        public float RangeLag1 { get; set; }
        public float RangeLag2 { get; set; }
        public float RangeLag3 { get; set; }
        public float ATR14Lag1 { get; set; }
        public float HV10Lag1 { get; set; }
    }

    public class RangePrediction
    {
        [ColumnName("Score")]
        public float Score { get; set; }
    }
}
