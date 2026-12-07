using System.Collections.Generic;

namespace AutoTrade.Models
{
    /// <summary>
    /// VN30 configuration and weights
    /// </summary>
    public class VN30Config
    {
        /// <summary>
        /// Enable VN30 basket balance check
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>
        /// Balance threshold for trade signals (-1.0 to 1.0)
        /// </summary>
        public decimal BalanceThreshold { get; set; } = 0.3m;

        /// <summary>
        /// Update interval in seconds
        /// </summary>
        public int UpdateIntervalSeconds { get; set; } = 60;

        /// <summary>
        /// Minimum number of stocks required for valid calculation
        /// </summary>
        public int MinStocksRequired { get; set; } = 25;

        /// <summary>
        /// Days of historical data to load
        /// </summary>
        public int HistoricalDays { get; set; } = 5;

        /// <summary>
        /// Resolution for historical data (1m, 5m, 15m, etc.)
        /// </summary>
        public string Resolution { get; set; } = "1";

        /// <summary>
        /// Short-term momentum period (bars)
        /// </summary>
        public int ShortMomentumPeriod { get; set; } = 5;

        /// <summary>
        /// Medium-term momentum period (bars)
        /// </summary>
        public int MediumMomentumPeriod { get; set; } = 15;

        /// <summary>
        /// Volume average period (bars)
        /// </summary>
        public int VolumeAveragePeriod { get; set; } = 20;

        /// <summary>
        /// Price weight in final score (0-1)
        /// </summary>
        public decimal PriceWeight { get; set; } = 0.6m;

        /// <summary>
        /// Volume weight in final score (0-1)
        /// </summary>
        public decimal VolumeWeight { get; set; } = 0.4m;

        /// <summary>
        /// VN30 component symbols with their index weights
        /// Source: https://www.hsx.vn/Modules/Listed/Web/SymbolList/VN30
        /// Updated: 2024
        /// </summary>
        public Dictionary<string, decimal> Weights { get; set; } = new Dictionary<string, decimal>
        {
            // Top 10 weights (approximate as of 2024)
            { "VCB", 0.0850m },  // Vietcombank - ~8.5%
            { "VHM", 0.0820m },  // Vinhomes - ~8.2%
            { "VIC", 0.0780m },  // Vingroup - ~7.8%
            { "GAS", 0.0750m },  // PetroVietnam Gas - ~7.5%
            { "HPG", 0.0720m },  // Hoa Phat Group - ~7.2%
            { "VPB", 0.0680m },  // VPBank - ~6.8%
            { "TCB", 0.0650m },  // Techcombank - ~6.5%
            { "MWG", 0.0620m },  // Mobile World - ~6.2%
            { "VNM", 0.0590m },  // Vinamilk - ~5.9%
            { "BID", 0.0560m },  // BIDV - ~5.6%
            
            // Mid weights
            { "MSN", 0.0530m },  // Masan Group
            { "FPT", 0.0500m },  // FPT Corporation
            { "PLX", 0.0480m },  // Petrolimex
            { "CTG", 0.0450m },  // VietinBank
            { "MBB", 0.0420m },  // MB Bank
            { "VRE", 0.0400m },  // Vincom Retail
            { "SAB", 0.0380m },  // Sabeco
            { "HDB", 0.0360m },  // HDBank
            { "STB", 0.0340m },  // Sacombank
            { "GVR", 0.0320m },  // Viet Nam Rubber
            
            // Lower weights
            { "VJC", 0.0300m },  // VietJet Air
            { "TPB", 0.0280m },  // TPBank
            { "SSI", 0.0260m },  // SSI Securities
            { "VIB", 0.0240m },  // VIB Bank
            { "BCM", 0.0220m },  // Becamex IDC
            { "LPB", 0.0200m },  // LienViet PostBank
            { "SHB", 0.0180m },  // SHB Bank
            { "SSB", 0.0160m },  // Southeast Asia Bank
            { "ACB", 0.0140m },  // ACB Bank
            { "DGC", 0.0120m }   // Hoa Sen Group
        };

        /// <summary>
        /// Validate configuration
        /// </summary>
        public bool IsValid()
        {
            if (BalanceThreshold < 0 || BalanceThreshold > 1)
                return false;

            if (MinStocksRequired < 1 || MinStocksRequired > 30)
                return false;

            if (PriceWeight + VolumeWeight != 1.0m)
                return false;

            return true;
        }
    }
}
