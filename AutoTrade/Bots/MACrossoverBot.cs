using System;
using AutoTrade.Models;
using AutoTrade.Clients;
using AutoTrade.Utils;

namespace AutoTrade.Bots
{
    /// <summary>
    /// MA Crossover Trading Bot
    /// </summary>
    public class MACrossoverBot : TradingBot
    {
        private readonly SoundManager _soundManager;
        private readonly DNSEClient _dnseClient;

        // MA Parameters
        public int FastPeriod { get; set; } = 10;
        public int SlowPeriod { get; set; } = 20;

        private decimal _lastFastMA = 0;
        private decimal _lastSlowMA = 0;
        private bool _hasPosition = false;

        public MACrossoverBot(SoundManager soundManager, DNSEClient dnseClient)
        {
            _soundManager = soundManager;
            _dnseClient = dnseClient;
        }

        protected override void OnStart()
        {
            base.OnStart();
            Logger.Success($"[MA BOT] Khởi động với MA({FastPeriod}/{SlowPeriod})");
        }

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);

            if (_bars.Count < SlowPeriod) return;

            var fastMA = CalculateSMA(FastPeriod);
            var slowMA = CalculateSMA(SlowPeriod);

            Logger.Info($"[MA BOT] FastMA={fastMA:N2}, SlowMA={slowMA:N2}");

            CheckCrossover(fastMA, slowMA, closedBar);

            _lastFastMA = fastMA;
            _lastSlowMA = slowMA;
        }

        private void CheckCrossover(decimal fastMA, decimal slowMA, Bar bar)
        {
            // Golden Cross - Tín hiệu MUA
            if (_lastFastMA <= _lastSlowMA && fastMA > slowMA && !_hasPosition)
            {
                Logger.Success($"[MA BOT] *** GOLDEN CROSS - MUA *** Giá={bar.Close:N2}");
                _soundManager.PlaySound("open_deal");
                PlaceOrder("BUY", bar.Close);
                _hasPosition = true;
            }
            // Death Cross - Tín hiệu BÁN
            else if (_lastFastMA >= _lastSlowMA && fastMA < slowMA && _hasPosition)
            {
                Logger.Warning($"[MA BOT] *** DEATH CROSS - BÁN *** Giá={bar.Close:N2}");
                _soundManager.PlaySound("close_deal");
                PlaceOrder("SELL", bar.Close);
                _hasPosition = false;
            }
        }

        private async void PlaceOrder(string side, decimal price)
        {
            try
            {
                var result = await _dnseClient.OrderAsync(
                    symbol: Symbol,
                    account: _dnseClient.InvestorAccountId!,
                    side: side == "BUY" ? "NB" : "NS",
                    price: price,
                    volume: 1,
                    orderType: "LO"
                );

                if (result != null)
                {
                    Logger.Success($"[MA BOT] Đặt lệnh {side} thành công!");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[MA BOT] Lỗi đặt lệnh: {ex.Message}");
            }
        }
    }
}
