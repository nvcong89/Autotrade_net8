using System.Collections.Generic;

namespace StockPredictor.Models
{
    /// <summary>
    /// Kết quả backtest
    /// </summary>
    public class BacktestResult
    {
        public decimal MAE { get; set; }
        public decimal MAPE { get; set; }
        public decimal RMSE { get; set; }
        public decimal Accuracy { get; set; }
        public decimal DirectionalAccuracy { get; set; }
        public decimal ConfidenceIntervalCoverage { get; set; }

        // Regime-specific
        public decimal MAELowVolatility { get; set; }
        public decimal MAEHighVolatility { get; set; }
        public int LowVolDays { get; set; }
        public int HighVolDays { get; set; }

        // Bias
        public decimal Bias { get; set; }
        public decimal BiasPct { get; set; }

        // Extremes
        public decimal MaxError { get; set; }
        public int MaxErrorDay { get; set; }

        // Summary
        public List<decimal> Predictions { get; set; } = new();
        public List<decimal> Actuals { get; set; } = new();
        public decimal AvgPrediction { get; set; }
        public decimal AvgActual { get; set; }
        public decimal StdPrediction { get; set; }
        public decimal StdActual { get; set; }
    }
}
