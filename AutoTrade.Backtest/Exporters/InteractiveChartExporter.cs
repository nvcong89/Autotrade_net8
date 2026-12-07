using System;
using System.IO;
using System.Linq;
using System.Text;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Exporters
{
    /// <summary>
    /// Export interactive HTML charts using Chart.js
    /// </summary>
    public static class InteractiveChartExporter
    {
        public static void ExportInteractiveChart(BacktestResult result, string outputPath)
        {
            try
            {
                var html = GenerateInteractiveHtml(result);
                File.WriteAllText(outputPath, html);

                Console.WriteLine($"✅ Interactive chart exported to: {outputPath}");
                Console.WriteLine($"   Open in browser to view interactive chart");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting interactive chart: {ex.Message}");
            }
        }

        private static string GenerateInteractiveHtml(BacktestResult result)
        {
            var sb = new StringBuilder();

            // Prepare data
            var times = string.Join(",", result.EquityCurve.Select(e => $"'{e.Time:yyyy-MM-dd HH:mm}'"));
            var equity = string.Join(",", result.EquityCurve.Select(e => e.Equity));
            var drawdown = string.Join(",", result.EquityCurve.Select(e => -e.DrawdownPercent));

            var tradeTimes = string.Join(",", result.Trades.Select(t => $"'{t.EntryTime:yyyy-MM-dd HH:mm}'"));
            var tradePL = string.Join(",", result.Trades.Select(t => t.NetProfitLoss));

            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html>");
            sb.AppendLine("<head>");
            sb.AppendLine("    <meta charset='UTF-8'>");
            sb.AppendLine($"    <title>Interactive Chart - {result.StrategyName}</title>");
            sb.AppendLine("    <script src='https://cdn.jsdelivr.net/npm/chart.js@4.4.0/dist/chart.umd.min.js'></script>");
            sb.AppendLine("    <style>");
            sb.AppendLine("        body { font-family: Arial, sans-serif; margin: 20px; background: #f5f5f5; }");
            sb.AppendLine("        .container { max-width: 1400px; margin: 0 auto; background: white; padding: 30px; border-radius: 10px; box-shadow: 0 2px 10px rgba(0,0,0,0.1); }");
            sb.AppendLine("        h1 { color: #333; text-align: center; }");
            sb.AppendLine("        .chart-container { position: relative; height: 500px; margin: 30px 0; }");
            sb.AppendLine("        .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 20px; margin: 30px 0; }");
            sb.AppendLine("        .stat-card { background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); color: white; padding: 20px; border-radius: 8px; text-align: center; }");
            sb.AppendLine("        .stat-card h3 { margin: 0 0 10px 0; font-size: 14px; opacity: 0.9; }");
            sb.AppendLine("        .stat-card p { margin: 0; font-size: 24px; font-weight: bold; }");
            sb.AppendLine("    </style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body>");
            sb.AppendLine("    <div class='container'>");
            sb.AppendLine($"        <h1>📊 {result.StrategyName}</h1>");

            // Stats cards
            sb.AppendLine("        <div class='stats'>");
            sb.AppendLine($"            <div class='stat-card'><h3>Net Profit</h3><p>{result.NetProfit:N0} VND</p></div>");
            sb.AppendLine($"            <div class='stat-card'><h3>Win Rate</h3><p>{result.WinRate:F2}%</p></div>");
            sb.AppendLine($"            <div class='stat-card'><h3>Profit Factor</h3><p>{result.ProfitFactor:F2}</p></div>");
            sb.AppendLine($"            <div class='stat-card'><h3>Max Drawdown</h3><p>{result.MaxDrawdownPercent:F2}%</p></div>");
            sb.AppendLine($"            <div class='stat-card'><h3>Total Trades</h3><p>{result.TotalTrades}</p></div>");
            sb.AppendLine("        </div>");

            // Equity chart
            sb.AppendLine("        <div class='chart-container'>");
            sb.AppendLine("            <canvas id='equityChart'></canvas>");
            sb.AppendLine("        </div>");

            // Drawdown chart
            sb.AppendLine("        <div class='chart-container'>");
            sb.AppendLine("            <canvas id='drawdownChart'></canvas>");
            sb.AppendLine("        </div>");

            // Trade P&L chart
            sb.AppendLine("        <div class='chart-container'>");
            sb.AppendLine("            <canvas id='tradePLChart'></canvas>");
            sb.AppendLine("        </div>");

            sb.AppendLine("    </div>");

            // JavaScript
            sb.AppendLine("    <script>");

            // Equity Chart
            sb.AppendLine("        const equityCtx = document.getElementById('equityChart').getContext('2d');");
            sb.AppendLine("        new Chart(equityCtx, {");
            sb.AppendLine("            type: 'line',");
            sb.AppendLine("            data: {");
            sb.AppendLine($"                labels: [{times}],");
            sb.AppendLine("                datasets: [{");
            sb.AppendLine("                    label: 'Equity',");
            sb.AppendLine($"                    data: [{equity}],");
            sb.AppendLine("                    borderColor: 'rgb(76, 175, 80)',");
            sb.AppendLine("                    backgroundColor: 'rgba(76, 175, 80, 0.1)',");
            sb.AppendLine("                    borderWidth: 2,");
            sb.AppendLine("                    fill: true,");
            sb.AppendLine("                    tension: 0.4");
            sb.AppendLine("                }, {");
            sb.AppendLine("                    label: 'Initial Capital',");
            sb.AppendLine($"                    data: Array({result.EquityCurve.Count}).fill({result.InitialCapital}),");
            sb.AppendLine("                    borderColor: 'rgb(33, 150, 243)',");
            sb.AppendLine("                    borderWidth: 2,");
            sb.AppendLine("                    borderDash: [5, 5],");
            sb.AppendLine("                    fill: false");
            sb.AppendLine("                }]");
            sb.AppendLine("            },");
            sb.AppendLine("            options: {");
            sb.AppendLine("                responsive: true,");
            sb.AppendLine("                maintainAspectRatio: false,");
            sb.AppendLine("                plugins: {");
            sb.AppendLine("                    title: { display: true, text: 'Equity Curve', font: { size: 18 } },");
            sb.AppendLine("                    legend: { display: true }");
            sb.AppendLine("                },");
            sb.AppendLine("                scales: {");
            sb.AppendLine("                    y: { ticks: { callback: function(value) { return value.toLocaleString() + ' VND'; } } }");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine("        });");

            // Drawdown Chart
            sb.AppendLine("        const drawdownCtx = document.getElementById('drawdownChart').getContext('2d');");
            sb.AppendLine("        new Chart(drawdownCtx, {");
            sb.AppendLine("            type: 'line',");
            sb.AppendLine("            data: {");
            sb.AppendLine($"                labels: [{times}],");
            sb.AppendLine("                datasets: [{");
            sb.AppendLine("                    label: 'Drawdown',");
            sb.AppendLine($"                    data: [{drawdown}],");
            sb.AppendLine("                    borderColor: 'rgb(244, 67, 54)',");
            sb.AppendLine("                    backgroundColor: 'rgba(244, 67, 54, 0.2)',");
            sb.AppendLine("                    borderWidth: 2,");
            sb.AppendLine("                    fill: true");
            sb.AppendLine("                }]");
            sb.AppendLine("            },");
            sb.AppendLine("            options: {");
            sb.AppendLine("                responsive: true,");
            sb.AppendLine("                maintainAspectRatio: false,");
            sb.AppendLine("                plugins: {");
            sb.AppendLine("                    title: { display: true, text: 'Drawdown (%)', font: { size: 18 } }");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine("        });");

            // Trade P&L Chart
            sb.AppendLine("        const tradePLCtx = document.getElementById('tradePLChart').getContext('2d');");
            sb.AppendLine("        new Chart(tradePLCtx, {");
            sb.AppendLine("            type: 'bar',");
            sb.AppendLine("            data: {");
            sb.AppendLine($"                labels: [{tradeTimes}],");
            sb.AppendLine("                datasets: [{");
            sb.AppendLine("                    label: 'Trade P&L',");
            sb.AppendLine($"                    data: [{tradePL}],");
            sb.AppendLine($"                    backgroundColor: [{string.Join(",", result.Trades.Select(t => t.IsWinner ? "'rgba(76, 175, 80, 0.8)'" : "'rgba(244, 67, 54, 0.8)'"))}],");
            sb.AppendLine("                    borderWidth: 0");
            sb.AppendLine("                }]");
            sb.AppendLine("            },");
            sb.AppendLine("            options: {");
            sb.AppendLine("                responsive: true,");
            sb.AppendLine("                maintainAspectRatio: false,");
            sb.AppendLine("                plugins: {");
            sb.AppendLine("                    title: { display: true, text: 'Trade P&L', font: { size: 18 } }");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine("        });");

            sb.AppendLine("    </script>");
            sb.AppendLine("</body>");
            sb.AppendLine("</html>");

            return sb.ToString();
        }
    }
}
