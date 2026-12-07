//Template để tạo bot mới
using AutoTrade.Models;
using AutoTrade.Utils;
namespace AutoTrade.Bots
{
    public class MyNewBot : TradingBot
    {
        protected override void OnStart()
        {
            base.OnStart();
            Logger.Log("[MY BOT] Khởi động...");
        }

        protected override void OnBarClosed(Bar closedBar)
        {
            base.OnBarClosed(closedBar);
            // Logic của bạn
        }

        protected override void OnTick(TickData tick)
        {
            // Logic của bạn
        }
    }
}
