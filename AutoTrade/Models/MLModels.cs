using Microsoft.ML.Data;

namespace AutoTrade.Models
{
    // ═══════════════════════════════════════════════════════
    // ML INPUT DATA
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Input features cho ML model
    /// </summary>
    public class MarketFeatures
    {
        // Price features
        [LoadColumn(0)] public float Open { get; set; }
        [LoadColumn(1)] public float High { get; set; }
        [LoadColumn(2)] public float Low { get; set; }
        [LoadColumn(3)] public float Close { get; set; }
        [LoadColumn(4)] public float Volume { get; set; }

        // Technical indicators
        [LoadColumn(5)] public float SMA5 { get; set; }
        [LoadColumn(6)] public float SMA10 { get; set; }
        [LoadColumn(7)] public float SMA20 { get; set; }
        [LoadColumn(8)] public float SMA50 { get; set; }
        [LoadColumn(9)] public float RSI { get; set; }
        [LoadColumn(10)] public float ATR { get; set; }
        [LoadColumn(11)] public float BollingerUpper { get; set; }
        [LoadColumn(12)] public float BollingerLower { get; set; }

        // Pattern features
        [LoadColumn(13)] public float BodySize { get; set; }
        [LoadColumn(14)] public float UpperShadow { get; set; }
        [LoadColumn(15)] public float LowerShadow { get; set; }
        [LoadColumn(16)] public float ConsecutiveGreen { get; set; }
        [LoadColumn(17)] public float ConsecutiveRed { get; set; }

        // Momentum features
        [LoadColumn(18)] public float ROC { get; set; }
        [LoadColumn(19)] public float MomentumScore { get; set; }

        // Volatility features
        [LoadColumn(20)] public float VolatilityRatio { get; set; }
        [LoadColumn(21)] public float ATRRatio { get; set; }

        // Trend features
        [LoadColumn(22)] public float TrendSlope { get; set; }
        [LoadColumn(23)] public float TrendStrength { get; set; }

        // Market regime
        [LoadColumn(24)] public float RegimeTrending { get; set; }
        [LoadColumn(25)] public float RegimeVolatility { get; set; }

        // Label (target)
        [LoadColumn(26)] public bool IsLong { get; set; } // true = LONG, false = SHORT
    }

    // ═══════════════════════════════════════════════════════
    // ML OUTPUT PREDICTION
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Output prediction từ ML model
    /// </summary>
    public class MarketPrediction
    {
        [ColumnName("PredictedLabel")]
        public bool IsLong { get; set; }

        [ColumnName("Probability")]
        public float Probability { get; set; }

        [ColumnName("Score")]
        public float Score { get; set; }
    }

    // ═══════════════════════════════════════════════════════
    // MARKET REGIME
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// Market regime classification
    /// </summary>
    public enum MarketRegime
    {
        StrongUptrend,      // Xu hướng tăng mạnh
        WeakUptrend,        // Xu hướng tăng yếu
        Sideways,           // Đi ngang
        WeakDowntrend,      // Xu hướng giảm yếu
        StrongDowntrend,    // Xu hướng giảm mạnh
        HighVolatility,     // Biến động cao
        LowVolatility       // Biến động thấp
    }

    /// <summary>
    /// Market regime detection result
    /// </summary>
    public class RegimeDetectionResult
    {
        public MarketRegime PrimaryRegime { get; set; }
        public MarketRegime SecondaryRegime { get; set; }
        public double TrendScore { get; set; }          // -100 to +100
        public double VolatilityScore { get; set; }     // 0 to 100
        public double RegimeConfidence { get; set; }    // 0 to 100
        public string Description { get; set; } = "";
        public Dictionary<MarketRegime, double> RegimeScores { get; set; } = new();
    }
}
