namespace StockPredictor.Config
{
    /// <summary>
    /// Cấu hình cho Predictor
    /// </summary>
    public class PredictorConfig
    {
        public int LookbackPeriod { get; set; } = 5;
        public int MaxBarsHistory { get; set; } = 1000;
        public int MinTrainingBars { get; set; } = 50;
        public int DefaultForecastDays { get; set; } = 3;
        public int MaxForecastDays { get; set; } = 10;
        public bool EnableCharts { get; set; } = true;
        public bool EnableJsonExport { get; set; } = false;
        public string OutputDirectory { get; set; } = "predictions";
        public string ChartDirectory { get; set; } = "predictions/charts";
        public bool EnableDebugMode { get; set; } = false;
        public bool EnableVerboseLogging { get; set; } = true;
    }
}
