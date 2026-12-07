using System;
using System.Collections.Generic;

namespace StockPredictor.Models
{
    /// <summary>
    /// Kết quả dự báo cho 1 ngày
    /// </summary>
    public class DayPrediction
    {
        public decimal PredictedRange { get; set; }
        public decimal PredictedRangePct { get; set; }
        public decimal ConfidenceLevel { get; set; }
        public decimal ConfidenceIntervalLower { get; set; }
        public decimal ConfidenceIntervalMedian { get; set; }
        public decimal ConfidenceIntervalUpper { get; set; }
        public decimal PredictedHighEstimate { get; set; }
        public decimal PredictedLowEstimate { get; set; }
    }

    /// <summary>
    /// Kết quả dự báo N ngày
    /// </summary>
    public class PredictionResult
    {
        public DateTime PredictionDate { get; set; }
        public decimal CurrentClose { get; set; }
        public int ForecastDays { get; set; }
        public string ModelType { get; set; } = string.Empty;

        public Dictionary<string, DayPrediction> Days { get; set; } = new();

        public PredictionSummary Summary { get; set; } = new();
    }

    /// <summary>
    /// Tổng kết dự báo
    /// </summary>
    public class PredictionSummary
    {
        public decimal AvgRange { get; set; }
        public decimal TotalRange { get; set; }
        public decimal AvgConfidence { get; set; }
        public string Trend { get; set; } = string.Empty;
        public string RiskLevel { get; set; } = string.Empty;
    }
}
