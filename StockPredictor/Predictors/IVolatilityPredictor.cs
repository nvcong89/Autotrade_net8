using System.Collections.Generic;
using System.Threading.Tasks;
using StockPredictor.Models;

namespace StockPredictor.Predictors
{
    /// <summary>
    /// Interface cho Volatility Predictor
    /// </summary>
    public interface IVolatilityPredictor
    {
        /// <summary>
        /// Huấn luyện model
        /// </summary>
        Task TrainAsync(List<BarData> bars);

        /// <summary>
        /// Dự báo 1 ngày
        /// </summary>
        Task<DayPrediction> PredictNextDayAsync(List<BarData> bars);

        /// <summary>
        /// Dự báo N ngày
        /// </summary>
        Task<PredictionResult> PredictNextNDaysAsync(List<BarData> bars, int forecastDays);

        /// <summary>
        /// Backtest
        /// </summary>
        Task<BacktestResult> BacktestAsync(List<BarData> bars, int testDays);

        /// <summary>
        /// Lấy feature importance
        /// </summary>
        Dictionary<string, double> GetFeatureImportance(int topN = 20);

        /// <summary>
        /// Kiểm tra model đã train chưa
        /// </summary>
        bool IsTrained { get; }
    }
}
