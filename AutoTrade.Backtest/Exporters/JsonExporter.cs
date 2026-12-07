using AutoTrade.Backtest.Engine;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Xml;
using Formatting = Newtonsoft.Json.Formatting;

namespace AutoTrade.Backtest.Exporters
{
    /// <summary>
    /// Export backtest results to JSON
    /// </summary>
    public static class JsonExporter
    {
        public static void Export(BacktestResult result, string outputPath)
        {
            try
            {
                var json = JsonConvert.SerializeObject(result, Formatting.Indented);
                File.WriteAllText(outputPath, json);

                Console.WriteLine($"✅ JSON exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting JSON: {ex.Message}");
            }
        }

        public static void ExportSignals(BacktestResult result, string outputPath)
        {
            try
            {
                var json = JsonConvert.SerializeObject(result.SignalLogs, Formatting.Indented);
                File.WriteAllText(outputPath, json);

                Console.WriteLine($"✅ Signals exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting signals: {ex.Message}");
            }
        }

        public static void ExportTrades(BacktestResult result, string outputPath)
        {
            try
            {
                var json = JsonConvert.SerializeObject(result.Trades, Formatting.Indented);
                File.WriteAllText(outputPath, json);

                Console.WriteLine($"✅ Trades exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting trades: {ex.Message}");
            }
        }

        public static void ExportEquityCurve(BacktestResult result, string outputPath)
        {
            try
            {
                var json = JsonConvert.SerializeObject(result.EquityCurve, Formatting.Indented);
                File.WriteAllText(outputPath, json);

                Console.WriteLine($"✅ Equity curve exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting equity curve: {ex.Message}");
            }
        }
    }
}
