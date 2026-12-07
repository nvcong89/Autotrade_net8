using System.Collections.Generic;
using AutoTrade.Models;
using AutoTrade.Backtest.Engine;

namespace AutoTrade.Backtest.Strategies
{
    /// <summary>
    /// Interface for backtest strategies
    /// </summary>
    public interface IBacktestStrategy
    {
        /// <summary>
        /// Strategy name
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Get trading signal based on historical bars
        /// </summary>
        /// <param name="bars">All bars up to current point</param>
        /// <param name="currentIndex">Current bar index</param>
        /// <returns>Signal result (BUY, SELL, SHORT, COVER, HOLD)</returns>
        SignalResult GetSignal(List<Bar> bars, int currentIndex);

        /// <summary>
        /// Initialize strategy (optional)
        /// </summary>
        void Initialize() { }

        /// <summary>
        /// Reset strategy state (optional)
        /// </summary>
        void Reset() { }

        /// <summary>
        /// Get strategy description
        /// </summary>
        string GetDescription() => Name;

        /// <summary>
        /// Get strategy parameters as dictionary
        /// </summary>
        Dictionary<string, object> GetParameters() => new Dictionary<string, object>();
    }
}
