using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML;
using Microsoft.ML.Data;
using AutoTrade.Models;
using AutoTrade.Utils;

namespace AutoTrade.Bots
{
    /// <summary>
    /// Machine Learning Prediction Engine
    /// </summary>
    public class MLPredictionEngine
    {
        private readonly MLContext _mlContext;
        private ITransformer? _trainedModel;
        private PredictionEngine<MarketFeatures, MarketPrediction>? _predictionEngine;

        private bool _isModelTrained = false;
        private int _trainingDataCount = 0;
        private double _modelAccuracy = 0;

        public bool IsModelTrained => _isModelTrained;
        public double ModelAccuracy => _modelAccuracy;

        public MLPredictionEngine()
        {
            _mlContext = new MLContext(seed: 42);
        }

        // ═══════════════════════════════════════════════════════
        // TRAINING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Train ML model với historical data
        /// </summary>
        /// <summary>
        /// Train ML model với historical data
        /// </summary>
        public void TrainModel(List<Bar> historicalBars)
        {
            try
            {
                Logger.Info($"[ML] ═══════════════════════════════════════");
                Logger.Info($"[ML] 🤖 TRAINING MACHINE LEARNING MODEL");
                Logger.Info($"[ML] ═══════════════════════════════════════");

                if (historicalBars == null || historicalBars.Count < 100)
                {
                    Logger.Error($"[ML] ❌ Not enough data for training (need >= 100 bars)");
                    return;
                }

                // ═══════════════════════════════════════════════════════
                // STEP 1: PREPARE TRAINING DATA
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ML] 📊 Preparing training data from {historicalBars.Count} bars...");

                var trainingData = PrepareTrainingData(historicalBars);

                if (trainingData.Count < 50)
                {
                    Logger.Error($"[ML] ❌ Insufficient training samples: {trainingData.Count}");
                    return;
                }

                Logger.Success($"[ML] ✅ Prepared {trainingData.Count} training samples");

                // Convert to IDataView
                var dataView = _mlContext.Data.LoadFromEnumerable(trainingData);

                // ═══════════════════════════════════════════════════════
                // STEP 2: SPLIT DATA (80% train, 20% test)
                // ═══════════════════════════════════════════════════════

                var trainTestSplit = _mlContext.Data.TrainTestSplit(dataView, testFraction: 0.2);
                var trainData = trainTestSplit.TrainSet;
                var testData = trainTestSplit.TestSet;

                // ✅ FIX - Sử dụng helper method
                var trainCount = GetRowCount(trainData);
                var testCount = GetRowCount(testData);

                Logger.Info($"[ML] 📊 Train set: {trainCount} samples");
                Logger.Info($"[ML] 📊 Test set: {testCount} samples");

                // ═══════════════════════════════════════════════════════
                // STEP 3: BUILD PIPELINE
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ML] 🔧 Building ML pipeline...");

                var pipeline = _mlContext.Transforms.Concatenate(
                        "Features",
                        nameof(MarketFeatures.Open),
                        nameof(MarketFeatures.High),
                        nameof(MarketFeatures.Low),
                        nameof(MarketFeatures.Close),
                        nameof(MarketFeatures.Volume),
                        nameof(MarketFeatures.SMA5),
                        nameof(MarketFeatures.SMA10),
                        nameof(MarketFeatures.SMA20),
                        nameof(MarketFeatures.SMA50),
                        nameof(MarketFeatures.RSI),
                        nameof(MarketFeatures.ATR),
                        nameof(MarketFeatures.BollingerUpper),
                        nameof(MarketFeatures.BollingerLower),
                        nameof(MarketFeatures.BodySize),
                        nameof(MarketFeatures.UpperShadow),
                        nameof(MarketFeatures.LowerShadow),
                        nameof(MarketFeatures.ConsecutiveGreen),
                        nameof(MarketFeatures.ConsecutiveRed),
                        nameof(MarketFeatures.ROC),
                        nameof(MarketFeatures.MomentumScore),
                        nameof(MarketFeatures.VolatilityRatio),
                        nameof(MarketFeatures.ATRRatio),
                        nameof(MarketFeatures.TrendSlope),
                        nameof(MarketFeatures.TrendStrength),
                        nameof(MarketFeatures.RegimeTrending),
                        nameof(MarketFeatures.RegimeVolatility)
                    )
                    .Append(_mlContext.Transforms.NormalizeMinMax("Features"))
                    .Append(_mlContext.BinaryClassification.Trainers.LightGbm(
                        labelColumnName: nameof(MarketFeatures.IsLong),
                        featureColumnName: "Features",
                        numberOfLeaves: 50,
                        minimumExampleCountPerLeaf: 10,
                        learningRate: 0.1,
                        numberOfIterations: 100
                    ));

                // ═══════════════════════════════════════════════════════
                // STEP 4: TRAIN MODEL
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ML] 🎓 Training model...");
                var startTime = DateTime.Now;

                _trainedModel = pipeline.Fit(trainData);

                var trainingDuration = (DateTime.Now - startTime).TotalSeconds;
                Logger.Success($"[ML] ✅ Model trained in {trainingDuration:F2}s");

                // ═══════════════════════════════════════════════════════
                // STEP 5: EVALUATE MODEL
                // ═══════════════════════════════════════════════════════

                Logger.Info($"[ML] 📊 Evaluating model...");

                var predictions = _trainedModel.Transform(testData);
                var metrics = _mlContext.BinaryClassification.Evaluate(
                    predictions,
                    labelColumnName: nameof(MarketFeatures.IsLong)
                );

                _modelAccuracy = metrics.Accuracy * 100;

                Logger.Info($"[ML] ═══════════════════════════════════════");
                Logger.Info($"[ML] 📊 MODEL PERFORMANCE:");
                Logger.Info($"[ML] ═══════════════════════════════════════");
                Logger.Success($"[ML]    Accuracy:         {metrics.Accuracy:P2}");
                Logger.Info($"[ML]    AUC:              {metrics.AreaUnderRocCurve:F4}");
                Logger.Info($"[ML]    F1 Score:         {metrics.F1Score:F4}");
                Logger.Info($"[ML]    Precision:        {metrics.PositivePrecision:F4}");
                Logger.Info($"[ML]    Recall:           {metrics.PositiveRecall:F4}");
                Logger.Info($"[ML] ═══════════════════════════════════════");

                // ═══════════════════════════════════════════════════════
                // STEP 6: CREATE PREDICTION ENGINE
                // ═══════════════════════════════════════════════════════

                _predictionEngine = _mlContext.Model.CreatePredictionEngine<MarketFeatures, MarketPrediction>(_trainedModel);
                _isModelTrained = true;
                _trainingDataCount = trainingData.Count;

                Logger.Success($"[ML] ✅ ML Model ready for predictions!\n");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ML] ❌ Training failed: {ex.Message}");
                Logger.Error($"[ML] Stack trace: {ex.StackTrace}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // HELPER: COUNT ROWS IN DATAVIEW
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Đếm số rows trong IDataView
        /// </summary>
        private long GetRowCount(IDataView dataView)
        {
            try
            {
                // Method 1: Sử dụng Preview (nhanh nhất)
                var preview = dataView.Preview(maxRows: int.MaxValue);
                return preview.RowView.Length;
            }
            catch
            {
                try
                {
                    // Method 2: Enumerate qua cursor
                    long count = 0;
                    using (var cursor = dataView.GetRowCursor(dataView.Schema))
                    {
                        while (cursor.MoveNext())
                        {
                            count++;
                        }
                    }
                    return count;
                }
                catch
                {
                    // Method 3: Fallback - return 0
                    return 0;
                }
            }
        }


        // ═══════════════════════════════════════════════════════
        // PREPARE TRAINING DATA
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Chuẩn bị training data từ historical bars
        /// </summary>
        private List<MarketFeatures> PrepareTrainingData(List<Bar> bars)
        {
            var trainingData = new List<MarketFeatures>();

            // Sắp xếp theo thời gian tăng dần (oldest first)
            var sortedBars = bars.OrderBy(b => b.OpenTime).ToList();

            // Cần ít nhất 51 bars để tính SMA50
            for (int i = 51; i < sortedBars.Count - 1; i++)
            {
                try
                {
                    var currentBar = sortedBars[i];
                    var nextBar = sortedBars[i + 1]; // Bar tiếp theo để tạo label

                    // Extract features
                    var features = ExtractFeatures(sortedBars, i);

                    // Create label: true nếu next bar tăng (LONG), false nếu giảm (SHORT)
                    features.IsLong = nextBar.Close > nextBar.Open;

                    trainingData.Add(features);
                }
                catch (Exception ex)
                {
                    Logger.Warning($"[ML] ⚠️  Error preparing sample {i}: {ex.Message}");
                }
            }

            return trainingData;
        }

        // ═══════════════════════════════════════════════════════
        // EXTRACT FEATURES
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Extract features từ historical bars tại index
        /// </summary>
        private MarketFeatures ExtractFeatures(List<Bar> bars, int index)
        {
            var currentBar = bars[index];
            var features = new MarketFeatures();

            // Basic OHLCV
            features.Open = (float)currentBar.Open;
            features.High = (float)currentBar.High;
            features.Low = (float)currentBar.Low;
            features.Close = (float)currentBar.Close;
            features.Volume = (float)currentBar.Volume;

            // Moving Averages
            var closes = bars.Skip(Math.Max(0, index - 50)).Take(51).Select(b => (float)b.Close).ToList();
            features.SMA5 = CalculateSMA(closes, 5);
            features.SMA10 = CalculateSMA(closes, 10);
            features.SMA20 = CalculateSMA(closes, 20);
            features.SMA50 = CalculateSMA(closes, 50);

            // RSI
            features.RSI = CalculateRSI(bars, index, 14);

            // ATR
            features.ATR = CalculateATR(bars, index, 14);

            // Bollinger Bands
            var (upper, lower) = CalculateBollingerBands(closes, 20);
            features.BollingerUpper = upper;
            features.BollingerLower = lower;

            // Candle patterns
            var bodySize = Math.Abs(currentBar.Close - currentBar.Open);
            var totalRange = currentBar.High - currentBar.Low;
            features.BodySize = (float)bodySize;
            features.UpperShadow = (float)(currentBar.High - Math.Max(currentBar.Open, currentBar.Close));
            features.LowerShadow = (float)(Math.Min(currentBar.Open, currentBar.Close) - currentBar.Low);

            // Consecutive candles
            var (green, red) = CountConsecutiveCandles(bars, index);
            features.ConsecutiveGreen = green;
            features.ConsecutiveRed = red;

            // ROC
            if (index >= 10)
            {
                var price10ago = bars[index - 10].Close;
                features.ROC = (float)(((currentBar.Close - price10ago) / price10ago) * 100);
            }

            // Momentum score
            features.MomentumScore = (features.RSI - 50) / 50; // Normalize to -1 to +1

            // Volatility
            var atr5 = CalculateATR(bars, index, 5);
            features.VolatilityRatio = features.ATR > 0 ? atr5 / features.ATR : 1;
            features.ATRRatio = features.ATR / features.Close;

            // Trend
            var recentBars = bars.Skip(Math.Max(0, index - 20)).Take(20).ToList();
            features.TrendSlope = CalculateTrendSlope(recentBars);
            features.TrendStrength = CalculateTrendStrength(recentBars);

            // Market regime
            var regime = DetectMarketRegime(bars, index);
            features.RegimeTrending = (float)(regime.TrendScore / 100.0);
            features.RegimeVolatility = (float)(regime.VolatilityScore / 100.0);

            return features;
        }

        // ═══════════════════════════════════════════════════════
        // PREDICTION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Predict direction cho next bar
        /// </summary>
        public MarketPrediction? Predict(List<Bar> bars)
        {
            if (!_isModelTrained || _predictionEngine == null)
            {
                Logger.Warning($"[ML] ⚠️  Model not trained yet");
                return null;
            }

            try
            {
                // Extract features từ latest bars
                var sortedBars = bars.OrderBy(b => b.OpenTime).ToList();
                int lastIndex = sortedBars.Count - 1;

                var features = ExtractFeatures(sortedBars, lastIndex);

                // Predict
                var prediction = _predictionEngine.Predict(features);

                Logger.Info($"[ML] 🤖 ML Prediction:");
                Logger.Info($"[ML]    Direction:    {(prediction.IsLong ? "LONG" : "SHORT")}");
                Logger.Info($"[ML]    Probability:  {prediction.Probability:P2}");
                Logger.Info($"[ML]    Score:        {prediction.Score:F4}");

                return prediction;
            }
            catch (Exception ex)
            {
                Logger.Error($"[ML] ❌ Prediction error: {ex.Message}");
                return null;
            }
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        private float CalculateSMA(List<float> values, int period)
        {
            if (values.Count < period) return values.Average();
            return values.TakeLast(period).Average();
        }

        private float CalculateRSI(List<Bar> bars, int index, int period)
        {
            if (index < period) return 50;

            float gainSum = 0;
            float lossSum = 0;

            for (int i = index - period + 1; i <= index; i++)
            {
                var change = (float)(bars[i].Close - bars[i - 1].Close);
                if (change > 0)
                    gainSum += change;
                else
                    lossSum += Math.Abs(change);
            }

            if (lossSum == 0) return 100;

            float avgGain = gainSum / period;
            float avgLoss = lossSum / period;
            float rs = avgGain / avgLoss;
            return 100 - (100 / (1 + rs));
        }

        private float CalculateATR(List<Bar> bars, int index, int period)
        {
            if (index < period) return 0;

            float sum = 0;
            for (int i = index - period + 1; i <= index; i++)
            {
                var current = bars[i];
                var previous = bars[i - 1];

                var tr = Math.Max(
                    (float)(current.High - current.Low),
                    Math.Max(
                        Math.Abs((float)(current.High - previous.Close)),
                        Math.Abs((float)(current.Low - previous.Close))
                    )
                );

                sum += tr;
            }

            return sum / period;
        }

        private (float upper, float lower) CalculateBollingerBands(List<float> values, int period)
        {
            var sma = CalculateSMA(values, period);

            var recentValues = values.TakeLast(period).ToList();
            var variance = recentValues.Sum(v => Math.Pow(v - sma, 2)) / period;
            var stdDev = (float)Math.Sqrt(variance);

            return (sma + 2 * stdDev, sma - 2 * stdDev);
        }

        private (float green, float red) CountConsecutiveCandles(List<Bar> bars, int index)
        {
            float green = 0;
            float red = 0;

            for (int i = index; i >= Math.Max(0, index - 10); i--)
            {
                var bar = bars[i];
                if (bar.Close > bar.Open)
                {
                    green++;
                    if (red > 0) break;
                }
                else
                {
                    red++;
                    if (green > 0) break;
                }
            }

            return (green, red);
        }

        private float CalculateTrendSlope(List<Bar> bars)
        {
            int n = bars.Count;
            if (n < 2) return 0;

            double sumX = 0, sumY = 0, sumXY = 0, sumX2 = 0;

            for (int i = 0; i < n; i++)
            {
                double x = i;
                double y = (double)bars[i].Close;

                sumX += x;
                sumY += y;
                sumXY += x * y;
                sumX2 += x * x;
            }

            double slope = (n * sumXY - sumX * sumY) / (n * sumX2 - sumX * sumX);
            return (float)slope;
        }

        private float CalculateTrendStrength(List<Bar> bars)
        {
            if (bars.Count < 2) return 0;

            var closes = bars.Select(b => (double)b.Close).ToList();
            var sma = closes.Average();

            // R-squared calculation
            double ssTotal = closes.Sum(c => Math.Pow(c - sma, 2));

            var slope = CalculateTrendSlope(bars);
            double ssResidual = 0;

            for (int i = 0; i < bars.Count; i++)
            {
                double predicted = (double)bars[0].Close + slope * i;
                double actual = (double)bars[i].Close;
                ssResidual += Math.Pow(actual - predicted, 2);
            }

            if (ssTotal == 0) return 0;

            double rSquared = 1 - (ssResidual / ssTotal);
            return (float)Math.Max(0, Math.Min(1, rSquared));
        }

        private RegimeDetectionResult DetectMarketRegime(List<Bar> bars, int index)
        {
            // Placeholder - will implement in next section
            return new RegimeDetectionResult
            {
                TrendScore = 0,
                VolatilityScore = 50
            };
        }

        // ═══════════════════════════════════════════════════════
        // MODEL MANAGEMENT
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Save trained model to file
        /// </summary>
        public void SaveModel(string filePath)
        {
            if (_trainedModel == null)
            {
                Logger.Warning($"[ML] ⚠️  No model to save");
                return;
            }

            try
            {
                _mlContext.Model.Save(_trainedModel, null, filePath);
                Logger.Success($"[ML] ✅ Model saved to: {filePath}");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ML] ❌ Failed to save model: {ex.Message}");
            }
        }

        /// <summary>
        /// Load trained model from file
        /// </summary>
        public void LoadModel(string filePath)
        {
            try
            {
                _trainedModel = _mlContext.Model.Load(filePath, out var modelSchema);
                _predictionEngine = _mlContext.Model.CreatePredictionEngine<MarketFeatures, MarketPrediction>(_trainedModel);
                _isModelTrained = true;

                Logger.Success($"[ML] ✅ Model loaded from: {filePath}");
            }
            catch (Exception ex)
            {
                Logger.Error($"[ML] ❌ Failed to load model: {ex.Message}");
            }
        }
    }
}
