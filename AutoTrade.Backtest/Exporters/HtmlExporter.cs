using System;
using System.IO;
using System.Linq;
using System.Text;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Exporters
{
    /// <summary>
    /// Export backtest results to HTML report
    /// </summary>
    public static class HtmlExporter
    {
        public static void ExportReport(BacktestResult result, string outputPath)
        {
            try
            {
                var html = GenerateHtmlReport(result);
                File.WriteAllText(outputPath, html);

                Console.WriteLine($"✅ HTML report exported to: {outputPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error exporting HTML report: {ex.Message}");
            }
        }

        private static string GenerateHtmlReport(BacktestResult result)
        {
            var sb = new StringBuilder();

            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang='en'>");
            sb.AppendLine("<head>");
            sb.AppendLine("    <meta charset='UTF-8'>");
            sb.AppendLine("    <meta name='viewport' content='width=device-width, initial-scale=1.0'>");
            sb.AppendLine($"    <title>Backtest Report - {result.StrategyName}</title>");
            sb.AppendLine("    <style>");
            sb.AppendLine(GetCss());
            sb.AppendLine("    </style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body>");

            // Header
            sb.AppendLine("    <div class='container'>");
            sb.AppendLine("        <header>");
            sb.AppendLine($"            <h1>📊 Backtest Report</h1>");
            sb.AppendLine($"            <h2>{result.StrategyName} - {result.Symbol}</h2>");
            sb.AppendLine($"            <p>Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}</p>");
            sb.AppendLine("        </header>");

            // Summary Cards
            sb.AppendLine("        <div class='summary-cards'>");
            sb.AppendLine($"            <div class='card {(result.NetProfit >= 0 ? "positive" : "negative")}'>");
            sb.AppendLine($"                <h3>Net Profit</h3>");
            sb.AppendLine($"                <p class='big-number'>{result.NetProfit:N0} VND</p>");
            sb.AppendLine($"                <p class='percentage'>{result.NetProfitPercent:F2}%</p>");
            sb.AppendLine("            </div>");

            sb.AppendLine($"            <div class='card'>");
            sb.AppendLine($"                <h3>Win Rate</h3>");
            sb.AppendLine($"                <p class='big-number'>{result.WinRate:F1}%</p>");
            sb.AppendLine($"                <p class='sub-text'>{result.WinningTrades}/{result.TotalTrades} trades</p>");
            sb.AppendLine("            </div>");

            sb.AppendLine($"            <div class='card'>");
            sb.AppendLine($"                <h3>Profit Factor</h3>");
            sb.AppendLine($"                <p class='big-number'>{result.ProfitFactor:F2}</p>");
            sb.AppendLine($"                <p class='sub-text'>Sharpe: {result.SharpeRatio:F2}</p>");
            sb.AppendLine("            </div>");

            sb.AppendLine($"            <div class='card negative'>");
            sb.AppendLine($"                <h3>Max Drawdown</h3>");
            sb.AppendLine($"                <p class='big-number'>{result.MaxDrawdownPercent:F2}%</p>");
            sb.AppendLine($"                <p class='sub-text'>{result.MaxDrawdown:N0} VND</p>");
            sb.AppendLine("            </div>");
            sb.AppendLine("        </div>");

            // Detailed Statistics
            sb.AppendLine("        <div class='section'>");
            sb.AppendLine("            <h2>📈 Detailed Statistics</h2>");
            sb.AppendLine("            <div class='stats-grid'>");

            sb.AppendLine("                <div class='stat-group'>");
            sb.AppendLine("                    <h3>Period Information</h3>");
            sb.AppendLine("                    <table>");
            sb.AppendLine($"                        <tr><td>Start Date:</td><td>{result.StartDate:yyyy-MM-dd}</td></tr>");
            sb.AppendLine($"                        <tr><td>End Date:</td><td>{result.EndDate:yyyy-MM-dd}</td></tr>");
            sb.AppendLine($"                        <tr><td>Duration:</td><td>{result.TotalDuration.Days} days</td></tr>");
            sb.AppendLine($"                        <tr><td>Total Bars:</td><td>{result.TotalBars:N0}</td></tr>");
            sb.AppendLine("                    </table>");
            sb.AppendLine("                </div>");

            sb.AppendLine("                <div class='stat-group'>");
            sb.AppendLine("                    <h3>Capital</h3>");
            sb.AppendLine("                    <table>");
            sb.AppendLine($"                        <tr><td>Initial:</td><td>{result.InitialCapital:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Final:</td><td>{result.FinalCapital:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Peak:</td><td>{result.PeakCapital:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Lowest:</td><td>{result.LowestCapital:N0} VND</td></tr>");
            sb.AppendLine("                    </table>");
            sb.AppendLine("                </div>");

            sb.AppendLine("                <div class='stat-group'>");
            sb.AppendLine("                    <h3>Trade Performance</h3>");
            sb.AppendLine("                    <table>");
            sb.AppendLine($"                        <tr><td>Total Trades:</td><td>{result.TotalTrades}</td></tr>");
            sb.AppendLine($"                        <tr><td>Winning:</td><td class='positive'>{result.WinningTrades}</td></tr>");
            sb.AppendLine($"                        <tr><td>Losing:</td><td class='negative'>{result.LosingTrades}</td></tr>");
            sb.AppendLine($"                        <tr><td>Avg Bars/Trade:</td><td>{result.AverageBarsInTrade:F1}</td></tr>");
            sb.AppendLine("                    </table>");
            sb.AppendLine("                </div>");

            sb.AppendLine("                <div class='stat-group'>");
            sb.AppendLine("                    <h3>Profit & Loss</h3>");
            sb.AppendLine("                    <table>");
            sb.AppendLine($"                        <tr><td>Total Profit:</td><td class='positive'>{result.TotalProfit:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Total Loss:</td><td class='negative'>{result.TotalLoss:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Average Trade:</td><td>{result.AverageTrade:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Expectancy:</td><td>{result.Expectancy:N0} VND</td></tr>");
            sb.AppendLine("                    </table>");
            sb.AppendLine("                </div>");

            sb.AppendLine("                <div class='stat-group'>");
            sb.AppendLine("                    <h3>Win/Loss Analysis</h3>");
            sb.AppendLine("                    <table>");
            sb.AppendLine($"                        <tr><td>Average Win:</td><td class='positive'>{result.AverageWin:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Average Loss:</td><td class='negative'>{result.AverageLoss:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Largest Win:</td><td class='positive'>{result.LargestWin:N0} VND</td></tr>");
            sb.AppendLine($"                        <tr><td>Largest Loss:</td><td class='negative'>{result.LargestLoss:N0} VND</td></tr>");
            sb.AppendLine("                    </table>");
            sb.AppendLine("                </div>");

            sb.AppendLine("                <div class='stat-group'>");
            sb.AppendLine("                    <h3>Risk Metrics</h3>");
            sb.AppendLine("                    <table>");
            sb.AppendLine($"                        <tr><td>Profit Factor:</td><td>{result.ProfitFactor:F2}</td></tr>");
            sb.AppendLine($"                        <tr><td>Sharpe Ratio:</td><td>{result.SharpeRatio:F2}</td></tr>");
            sb.AppendLine($"                        <tr><td>Max Consecutive Wins:</td><td>{result.MaxConsecutiveWins}</td></tr>");
            sb.AppendLine($"                        <tr><td>Max Consecutive Losses:</td><td>{result.MaxConsecutiveLosses}</td></tr>");
            sb.AppendLine("                    </table>");
            sb.AppendLine("                </div>");

            sb.AppendLine("            </div>");
            sb.AppendLine("        </div>");

            // Equity Curve Chart
            sb.AppendLine("        <div class='section'>");
            sb.AppendLine("            <h2>📈 Equity Curve</h2>");
            sb.AppendLine("            <div class='chart-container'>");
            sb.AppendLine(GenerateEquityChart(result));
            sb.AppendLine("            </div>");
            sb.AppendLine("        </div>");

            // Trade List
            sb.AppendLine("        <div class='section'>");
            sb.AppendLine("            <h2>📋 Trade History</h2>");
            sb.AppendLine("            <div class='table-container'>");
            sb.AppendLine("                <table class='trade-table'>");
            sb.AppendLine("                    <thead>");
            sb.AppendLine("                        <tr>");
            sb.AppendLine("                            <th>ID</th>");
            sb.AppendLine("                            <th>Type</th>");
            sb.AppendLine("                            <th>Entry Time</th>");
            sb.AppendLine("                            <th>Entry Price</th>");
            sb.AppendLine("                            <th>Exit Time</th>");
            sb.AppendLine("                            <th>Exit Price</th>");
            sb.AppendLine("                            <th>P&L</th>");
            sb.AppendLine("                            <th>P&L %</th>");
            sb.AppendLine("                            <th>Reason</th>");
            sb.AppendLine("                        </tr>");
            sb.AppendLine("                    </thead>");
            sb.AppendLine("                    <tbody>");

            foreach (var trade in result.Trades)
            {
                var rowClass = trade.IsWinner ? "positive-row" : "negative-row";
                sb.AppendLine($"                        <tr class='{rowClass}'>");
                sb.AppendLine($"                            <td>{trade.TradeId}</td>");
                sb.AppendLine($"                            <td>{trade.Type}</td>");
                sb.AppendLine($"                            <td>{trade.EntryTime:yyyy-MM-dd HH:mm}</td>");
                sb.AppendLine($"                            <td>{trade.EntryPrice:N2}</td>");
                sb.AppendLine($"                            <td>{trade.ExitTime:yyyy-MM-dd HH:mm}</td>");
                sb.AppendLine($"                            <td>{trade.ExitPrice:N2}</td>");
                sb.AppendLine($"                            <td>{trade.NetProfitLoss:N0}</td>");
                sb.AppendLine($"                            <td>{trade.ProfitLossPercent:F2}%</td>");
                sb.AppendLine($"                            <td>{trade.ExitReason}</td>");
                sb.AppendLine("                        </tr>");
            }

            sb.AppendLine("                    </tbody>");
            sb.AppendLine("                </table>");
            sb.AppendLine("            </div>");
            sb.AppendLine("        </div>");

            // Footer
            sb.AppendLine("        <footer>");
            sb.AppendLine($"            <p>Report generated by AutoTrade Backtest Engine</p>");
            sb.AppendLine($"            <p>{DateTime.Now:yyyy-MM-dd HH:mm:ss}</p>");
            sb.AppendLine("        </footer>");

            sb.AppendLine("    </div>");
            sb.AppendLine("</body>");
            sb.AppendLine("</html>");

            return sb.ToString();
        }

        private static string GenerateEquityChart(BacktestResult result)
        {
            var sb = new StringBuilder();

            sb.AppendLine("<svg width='100%' height='400' style='border: 1px solid #ddd; background: #fff;'>");

            if (result.EquityCurve.Count == 0)
            {
                sb.AppendLine("    <text x='50%' y='50%' text-anchor='middle' fill='#999'>No equity data available</text>");
                sb.AppendLine("</svg>");
                return sb.ToString();
            }

            var points = result.EquityCurve;
            var minEquity = points.Min(p => p.Equity);
            var maxEquity = points.Max(p => p.Equity);
            var range = maxEquity - minEquity;

            var width = 1000;
            var height = 350;
            var padding = 50;

            // Draw axes
            sb.AppendLine($"    <line x1='{padding}' y1='{height - padding}' x2='{width - padding}' y2='{height - padding}' stroke='#333' stroke-width='2'/>");
            sb.AppendLine($"    <line x1='{padding}' y1='{padding}' x2='{padding}' y2='{height - padding}' stroke='#333' stroke-width='2'/>");

            // Draw grid
            for (int i = 0; i <= 5; i++)
            {
                var y = padding + (height - 2 * padding) * i / 5;
                sb.AppendLine($"    <line x1='{padding}' y1='{y}' x2='{width - padding}' y2='{y}' stroke='#eee' stroke-width='1'/>");

                var value = maxEquity - (range * i / 5);
                sb.AppendLine($"    <text x='{padding - 10}' y='{y + 5}' text-anchor='end' font-size='12' fill='#666'>{value:N0}</text>");
            }

            // Draw equity line
            var pathData = "M ";
            for (int i = 0; i < points.Count; i++)
            {
                var x = padding + (width - 2 * padding) * i / (points.Count - 1);
                var normalizedY = range > 0 ? (points[i].Equity - minEquity) / range : 0.5m;
                var y = height - padding - (height - 2 * padding) * (float)normalizedY;

                pathData += $"{x},{y} ";
            }

            sb.AppendLine($"    <path d='{pathData}' fill='none' stroke='#4CAF50' stroke-width='2'/>");

            // Draw initial capital line
            var initialY = height - padding - (height - 2 * padding) * (float)((result.InitialCapital - minEquity) / range);
            sb.AppendLine($"    <line x1='{padding}' y1='{initialY}' x2='{width - padding}' y2='{initialY}' stroke='#2196F3' stroke-width='1' stroke-dasharray='5,5'/>");
            sb.AppendLine($"    <text x='{width - padding - 5}' y='{initialY - 5}' text-anchor='end' font-size='12' fill='#2196F3'>Initial Capital</text>");

            // Labels
            sb.AppendLine($"    <text x='{width / 2}' y='{height - 10}' text-anchor='middle' font-size='14' fill='#333'>Time</text>");
            sb.AppendLine($"    <text x='20' y='{height / 2}' text-anchor='middle' font-size='14' fill='#333' transform='rotate(-90, 20, {height / 2})'>Equity (VND)</text>");

            sb.AppendLine("</svg>");

            return sb.ToString();
        }

        private static string GetCss()
        {
            return @"
                * {
                    margin: 0;
                    padding: 0;
                    box-sizing: border-box;
                }
                
                body {
                    font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif;
                    background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
                    padding: 20px;
                    color: #333;
                }
                
                .container {
                    max-width: 1400px;
                    margin: 0 auto;
                    background: white;
                    border-radius: 10px;
                    box-shadow: 0 10px 40px rgba(0,0,0,0.2);
                    overflow: hidden;
                }
                
                header {
                    background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
                    color: white;
                    padding: 40px;
                    text-align: center;
                }
                
                header h1 {
                    font-size: 2.5em;
                    margin-bottom: 10px;
                }
                
                header h2 {
                    font-size: 1.5em;
                    font-weight: normal;
                    opacity: 0.9;
                }
                
                header p {
                    margin-top: 10px;
                    opacity: 0.8;
                }
                
                .summary-cards {
                    display: grid;
                    grid-template-columns: repeat(auto-fit, minmax(250px, 1fr));
                    gap: 20px;
                    padding: 40px;
                    background: #f8f9fa;
                }
                
                .card {
                    background: white;
                    padding: 30px;
                    border-radius: 10px;
                    box-shadow: 0 2px 10px rgba(0,0,0,0.1);
                    text-align: center;
                    transition: transform 0.3s;
                }
                
                .card:hover {
                    transform: translateY(-5px);
                    box-shadow: 0 5px 20px rgba(0,0,0,0.15);
                }
                
                .card h3 {
                    color: #666;
                    font-size: 0.9em;
                    text-transform: uppercase;
                    letter-spacing: 1px;
                    margin-bottom: 15px;
                }
                
                .card .big-number {
                    font-size: 2em;
                    font-weight: bold;
                    margin: 10px 0;
                }
                
                .card.positive .big-number {
                    color: #4CAF50;
                }
                
                .card.negative .big-number {
                    color: #f44336;
                }
                
                .card .percentage {
                    font-size: 1.2em;
                    color: #666;
                }
                
                .card .sub-text {
                    color: #999;
                    font-size: 0.9em;
                }
                
                .section {
                    padding: 40px;
                }
                
                .section h2 {
                    margin-bottom: 30px;
                    color: #667eea;
                    border-bottom: 3px solid #667eea;
                    padding-bottom: 10px;
                }
                
                .stats-grid {
                    display: grid;
                    grid-template-columns: repeat(auto-fit, minmax(300px, 1fr));
                    gap: 30px;
                }
                
                .stat-group {
                    background: #f8f9fa;
                    padding: 20px;
                    border-radius: 8px;
                }
                
                .stat-group h3 {
                    color: #667eea;
                    margin-bottom: 15px;
                    font-size: 1.1em;
                }
                
                .stat-group table {
                    width: 100%;
                    border-collapse: collapse;
                }
                
                .stat-group table td {
                    padding: 8px 0;
                    border-bottom: 1px solid #e0e0e0;
                }
                
                .stat-group table td:first-child {
                    color: #666;
                    font-weight: 500;
                }
                
                .stat-group table td:last-child {
                    text-align: right;
                    font-weight: bold;
                }
                
                .positive {
                    color: #4CAF50 !important;
                }
                
                .negative {
                    color: #f44336 !important;
                }
                
                .chart-container {
                    background: white;
                    padding: 20px;
                    border-radius: 8px;
                    overflow-x: auto;
                }
                
                .table-container {
                    overflow-x: auto;
                }
                
                .trade-table {
                    width: 100%;
                    border-collapse: collapse;
                    background: white;
                }
                
                .trade-table thead {
                    background: #667eea;
                    color: white;
                }
                
                .trade-table th,
                .trade-table td {
                    padding: 12px;
                    text-align: left;
                    border-bottom: 1px solid #e0e0e0;
                }
                
                .trade-table th {
                    font-weight: 600;
                    text-transform: uppercase;
                    font-size: 0.85em;
                    letter-spacing: 0.5px;
                }
                
                .trade-table tbody tr:hover {
                    background: #f8f9fa;
                }
                
                .positive-row {
                    background: rgba(76, 175, 80, 0.05);
                }
                
                .negative-row {
                    background: rgba(244, 67, 54, 0.05);
                }
                
                footer {
                    background: #333;
                    color: white;
                    padding: 30px;
                    text-align: center;
                }
                
                footer p {
                    margin: 5px 0;
                    opacity: 0.8;
                }
                
                @media print {
                    body {
                        background: white;
                        padding: 0;
                    }
                    
                    .container {
                        box-shadow: none;
                    }
                }
            ";
        }
    }
}
