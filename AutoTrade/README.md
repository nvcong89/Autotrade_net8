# 🤖 AutoTrade Bot - Automated Trading System

[![.NET Version](https://img.shields.io/badge/.NET-8.0-blue.svg)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![License](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows-lightgrey.svg)](https://www.microsoft.com/windows)
[![Market](https://img.shields.io/badge/market-Vietnam-green.svg)](https://www.hsx.vn)

**Professional Automated Trading System for Vietnam Derivatives Market**

Developed by **Nguyễn Văn Công** | 💼 [GitHub](https://github.com/nvcong89)

---

## 📑 Table of Contents

- [Overview](#-overview)
- [Features](#-features)
- [System Requirements](#-system-requirements)
- [Installation](#-installation)
- [Configuration](#-configuration)
- [Trading Bots](#-trading-bots)
- [Usage Guide](#-usage-guide)
- [Keyboard Commands](#-keyboard-commands)
- [Safety Features](#-safety-features)
- [Troubleshooting](#-troubleshooting)
- [License](#-license)
- [Support](#-support)
- [Disclaimer](#-disclaimer)

---

## 🌟 Overview

**AutoTrade Bot** is a professional-grade automated trading system designed specifically for the **Vietnam Derivatives Market** (VN30F, VN100F futures). Built with **.NET 8.0**, it provides real-time market data analysis, multiple trading strategies, and robust risk management.

### Key Highlights

- ✅ **Real-time Trading**: DNSE & Entrade platform integration
- ✅ **Multiple Strategies**: 10+ pre-built trading bots
- ✅ **Live Market Data**: MQTT-based real-time tick stream
- ✅ **Auto OTP**: Automatic email verification for orders
- ✅ **Risk Management**: Position limits, stop-loss, take-profit
- ✅ **Thread-Safe**: Concurrent operation protection
- ✅ **Live P&L Monitor**: Real-time profit/loss tracking

---

## ⚡ Features

### 🔥 Core Features

| Feature | Description |
|---------|-------------|
| **Multi-Platform Support** | Trade on DNSE and Entrade simultaneously |
| **Real-Time Data** | MQTT streaming for tick, order book, and market info |
| **Smart Order Routing** | Intelligent order placement with price optimization |
| **Position Management** | Auto-detect manual trades, sync bot state |
| **Risk Controls** | Max positions, stop-loss, take-profit, time filters |
| **Live Monitoring** | Real-time P&L, positions, market data display |
| **Sound Alerts** | Audio notifications for trades and alerts |
| **Hotkey Trading** | Quick manual order placement (F4/F5/F8) |
| **Bot Switching** | Stop and restart with different strategies |

### 📊 Trading Strategies

1. **ScalperBot** - Order book imbalance scalping
2. **SmartBot** - Multi-indicator smart trading
3. **VolatilityBot** - Volatility breakout strategy
4. **Omega3m** - 3-minute timeframe strategy
5. **RSITrendBot** - RSI with trend following
6. **Scalper3m** - 3-minute scalping
7. **SniperCool21** - Precision entry strategy
8. **MeanReversionBot** - VWAP/Bollinger Bands mean reversion
9. **GridScalpingBot** - Grid-based scalping
10. **MomentumScalpingBot** - Momentum-based scalping

---

## 💻 System Requirements

### Minimum Requirements

- **OS**: Windows 10/11 (64-bit)
- **CPU**: Intel Core i5 or equivalent
- **RAM**: 8 GB
- **Storage**: 500 MB free space
- **Network**: Stable internet connection (minimum 10 Mbps)
- **.NET Runtime**: .NET 8.0 Runtime

### Recommended Requirements

- **OS**: Windows 11 (64-bit)
- **CPU**: Intel Core i7 or AMD Ryzen 7
- **RAM**: 16 GB
- **Storage**: 1 GB SSD
- **Network**: High-speed internet (50+ Mbps)
- **Display**: 1920x1080 or higher

### Additional Requirements

- **Trading Accounts**: Active DNSE and/or Entrade accounts
- **Email**: Yandex email for OTP verification
- **Telegram Notifications (Optional)**: Set `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID` environment variables

---

## 📥 Installation

### Step 1: Install .NET 8.0 Runtime

Download and install from: https://dotnet.microsoft.com/download/dotnet/8.0

```bash
# Verify installation
dotnet --version
# Should output: 8.0.x

Step 2: Download AutoTrade Bot
Copy
# Clone repository (if available)
git clone https://github.com/nvcong89/Autotrade_net8.git

# Or download release package
# Extract to desired location
Step 3: Install Dependencies
Copy
cd AutoTrade
dotnet restore
Step 4: Build Application
Copy
dotnet build --configuration Release
Step 5: Run Application
Copy
cd bin/Release/net8.0
./AutoTrade.exe
⚙️ Configuration
1. Account Configuration (AccountInfo.json)
Create AccountInfo.json in the application directory:

Copy
{
  "emailDNSE": "your_dnse_email@example.com",
  "passwordDNSE": "your_dnse_password",
  "investorIdDNSE": "your_investor_id",
  "investorAccountIdDNSE": "your_account_id",
  "loanPackageIdDNSE": "your_loan_package_id",

  "usernameEntrade": "your_entrade_username",
  "passwordEntrade": "your_entrade_password",
  "investorIdEntrade": "your_investor_id",
  "investorAccountIdEntrade": "your_account_id",

  "usernameYandex": "your_yandex_email@yandex.com",
  "appPasswordYandex": "your_yandex_app_password"
}
2. Bot Configuration (Example: ScalperBot.json)
Copy
{
  "symbol": "VN30F2501",
  "platform": "entrade",
  "tradingDirection": "both",
  "volume": 1,
  "maxOpenPositions": 2,
  "orderType": "LO",
  "isDemo": true,
  "enableSound": true,
  "tradingFee": 0.03,
  
  "targetProfit": 2.0,
  "stopLoss": 2.0,
  "imbalanceThreshold": 0.2,
  "minQualityScore": 50,
  "foreignNetThreshold": 500,
  "maxHoldTimeSeconds": 300,
  "tradeCooldownSeconds": 10,
  "analysisDepth": 5,
  "maxSpreadPercent": 0.1,
  
  "positionCheckIntervalSeconds": 10,
  
  "enableTimeFilter": true,
  "tradingStartTime": "09:15",
  "tradingEndTime": "14:20",
  "excludedHours": [],
  "excludedDays": ["Saturday", "Sunday"],
  "closeBeforeEndMinutes": 5
}
3. Configuration Parameters Explained
Trading Settings
Parameter	Type	Description	Example
symbol	string	Trading symbol	"VN30F2501"
platform	string	Trading platform	"dnse", "entrade", "both"
tradingDirection	string	Trading direction	"long", "short", "both"
volume	int	Order volume (contracts)	1
maxOpenPositions	int	Maximum open positions	2
orderType	string	Order type	"LO", "MP", "MTL"
isDemo	bool	Demo mode	true/false
enableSound	bool	Sound alerts	true/false
tradingFee	decimal	Trading fee (points)	0.03
Strategy Parameters
Parameter	Type	Description	Range
targetProfit	decimal	Target profit (points)	0.5 - 10.0
stopLoss	decimal	Stop loss (points)	0.5 - 10.0
imbalanceThreshold	decimal	Order book imbalance threshold	0.1 - 0.5
minQualityScore	decimal	Minimum quality score	30 - 80
foreignNetThreshold	long	Foreign net threshold (contracts)	100 - 2000
maxHoldTimeSeconds	int	Maximum hold time (seconds)	60 - 3600
tradeCooldownSeconds	int	Cooldown between trades (seconds)	5 - 60
analysisDepth	int	Order book depth levels	3 - 10
maxSpreadPercent	decimal	Maximum spread (%)	0.05 - 0.5
Time Filter Settings
Parameter	Type	Description	Example
enableTimeFilter	bool	Enable time filter	true/false
tradingStartTime	string	Trading start time	"09:15"
tradingEndTime	string	Trading end time	"14:20"
excludedHours	int[]	Excluded hours	[12, 13]
excludedDays	string[]	Excluded days	["Saturday", "Sunday"]
closeBeforeEndMinutes	int	Close before end (minutes)	5
🤖 Trading Bots
1. ScalperBot 📊
Strategy: Order book imbalance scalping

Best For: High-frequency trading, liquid markets

Key Features:

Real-time order book analysis
Imbalance detection (bid/ask pressure)
Foreign trading flow monitoring
Wall detection and breakout
Fast entry/exit (0.5-2 points target)
Configuration Tips:

Copy
{
  "targetProfit": 1.0,
  "stopLoss": 1.0,
  "imbalanceThreshold": 0.2,
  "minQualityScore": 60,
  "maxHoldTimeSeconds": 180
}
2. SmartBot 🧠
Strategy: Multi-indicator smart trading

Best For: Trend following, medium-term trades

Key Features:

Multiple timeframe analysis
Trend confirmation
Volume analysis
Smart entry timing
Configuration Tips:

Copy
{
  "targetProfit": 3.0,
  "stopLoss": 2.0,
  "maxHoldTimeSeconds": 600
}
3. VolatilityBot 💥
Strategy: Volatility breakout

Best For: High volatility periods, news events

Key Features:

ATR-based volatility detection
Breakout confirmation
Dynamic stop-loss
Momentum filtering
4. MeanReversionBot 📉📈
Strategy: VWAP/Bollinger Bands mean reversion

Best For: Range-bound markets, oversold/overbought conditions

Key Features:

VWAP deviation analysis
Bollinger Bands squeeze
Mean reversion signals
Statistical edge
5. GridScalpingBot 🎯
Strategy: Grid-based scalping

Best For: Sideways markets, consistent small profits

Key Features:

Multiple price levels
Grid order placement
Profit accumulation
Risk distribution
6. MomentumScalpingBot 🚀
Strategy: Momentum-based scalping

Best For: Strong trending markets

Key Features:

Momentum indicators
Trend strength analysis
Quick profit taking
Trailing stops
📖 Usage Guide
First Time Setup
Launch Application

Copy
./AutoTrade.exe
Verify Configuration

Copy `AccountInfo.json.example` to `AccountInfo.json` and fill in your credentials
Application will load AccountInfo.json
Check account credentials are correct
Verify MQTT connection
Select Trading Bot

Copy
🤖 SELECT BOT:
  1. ScalperBot
  2. SmartBot
  3. VolatilityBot
  ...

👉 Choice: 1
Bot Starts Automatically

Bot loads configuration
Connects to market data
Begins monitoring for signals
Daily Operation
Morning Routine (Before Market Open)
✅ Check System Status

Press [S] to view system status
Verify MQTT connection
Check bot configuration
✅ Review Positions

Press [P] to view current positions
Check for overnight positions
Plan exit strategy if needed
✅ Set Trading Direction

Press [D] to change direction if needed
Choose: Long Only, Short Only, or Both
✅ Enable HotKey (Optional)

Press [H] to enable hotkey trading
⚠️ Use with caution - no confirmation!
During Trading Session
Monitor Live P&L

Copy
Press [L] to toggle Live P&L Monitor

╔════════════════════════════════════════╗
║     💰 LIVE PROFIT/LOSS MONITOR       ║
╚════════════════════════════════════════╝

📊 [DNSE]
  Position:        NB x 2 HĐ
  Entry Price:     1250.50
  Current Price:   1252.30
  💰 P&L:  +360,000 VND  (+0.14%) 📈

Press [ESC] to exit
Quick Actions

[F4] - Place Long order (MTL)
[F5] - Place Short order (MTL)
[F8] - Close all positions
[T] - View order book
[M] - View market info
Bot Management

[R] - Restart and select new bot
[D] - Change trading direction
[U] - Toggle sound alerts
End of Day
✅ Close Positions

Bot auto-closes before market close
Or manually close with [F8]
✅ Review Performance

Check bot statistics
Review trades
Analyze P&L
✅ Exit Safely

Press [Q] to quit
Confirm exit
Application cleans up resources
⌨️ Keyboard Commands
Main Commands
Key	Command	Description
[I]	Info	Show developer & contact information
[S]	Status	Display system status
[P]	Positions	Show current positions (DNSE & Entrade)
[L]	Live P&L	Toggle live profit/loss monitor
[R]	Restart	Stop bot and return to bot selection
[Q]	Quit	Exit application
Trading Commands
Key	Command	Description
[F4]	Long	Place manual long order (MTL)
[F5]	Short	Place manual short order (MTL)
[F8]	Close All	Close all open positions
[H]	HotKey	Toggle hotkey mode (enable/disable F4/F5/F8)
[D]	Direction	Change trading direction (Long/Short/Both)
Market Data Commands
Key	Command	Description
[T]	TopPrice	Display order book (top price data)
[M]	Market	Display market info (stock info)
Settings Commands
Key	Command	Description
[U]	Unmute	Toggle sound alerts on/off
Special Keys
Key	Command	Description
[ESC]	Exit	Exit live P&L monitor mode
🛡️ Safety Features
1. Position Limits
Copy
// Maximum open positions check
maxOpenPositions: 2  // Max 2 contracts

// Prevents over-trading
// Checks before each entry
2. Stop Loss & Take Profit
Copy
// Automatic exit conditions
targetProfit: 2.0    // Take profit at +2 points
stopLoss: 2.0        // Stop loss at -2 points

// Protects capital
// Locks in profits
3. Time Filters
Copy
// Trading hours control
tradingStartTime: "09:15"
tradingEndTime: "14:20"

// Excluded hours
excludedHours: [12, 13]  // No trading 12:00-13:59

// Excluded days
excludedDays: ["Saturday", "Sunday"]

// Auto-close before market close
closeBeforeEndMinutes: 5
4. Manual Close Detection
Copy
// Periodic position check (every 10 seconds)
positionCheckIntervalSeconds: 10

// Detects manual closes on mobile app
// Syncs bot state automatically
// Prevents duplicate orders
5. Thread Safety
Copy
// Semaphore locks
_entryLock    // Only 1 entry at a time
_exitLock     // Only 1 exit at a time
_orderLock    // Only 1 order at a time

// Prevents race conditions
// Ensures state consistency
6. HotKey Protection
Copy
// HotKey mode disabled by default
_hotKeyEnabled = false

// Must enable with [H] key
// Warning message displayed
// Prevents accidental trades
7. Order Confirmation
Copy
// Restart bot confirmation
"Do you want to stop current bot? (y/n)"

// Warns about open positions
// Requires explicit confirmation
🔧 Troubleshooting
Common Issues
1. Account Configuration Missing
Problem: Missing or invalid credentials in `AccountInfo.json`

Solution:
Copy `AccountInfo.json.example` to `AccountInfo.json` and verify your DNSE, Entrade, and Yandex credentials.

2. MQTT Connection Failed
Problem: "MQTT Disconnected" or "No tick data"

Solution:

Check internet connection
Verify DNSE account is active
Check firewall settings (allow MQTT port 1883)
Restart application
Copy
# Check MQTT status
Press [S] to view status
MQTT: ❌ Disconnected

# Restart application to reconnect
3. Order Placement Failed
Problem: "Order failed" or "Invalid account"

Solution:

Verify account credentials in AccountInfo.json
Check account balance
Verify trading permissions
Check symbol is correct (VN30F2501, etc.)
Copy
// Check AccountInfo.json
{
  "investorAccountIdDNSE": "correct_account_id",
  "investorAccountIdEntrade": "correct_account_id"
}
4. Bot Not Entering Trades
Problem: Bot running but no trades

Solution:

Check time filter settings

Copy
{
  "enableTimeFilter": true,
  "tradingStartTime": "09:15",
  "tradingEndTime": "14:20"
}
Check trading direction

Copy
Press [D] to view/change direction
Current: LONG ONLY
Check signal filters

Copy
{
  "minQualityScore": 50,  // Lower if too strict
  "imbalanceThreshold": 0.2  // Adjust sensitivity
}
View market data

Copy
Press [T] for order book
Press [M] for market info
5. Position Not Detected After Manual Close
Problem: Bot still thinks position is open after manual close on app

Solution:

Wait for periodic check (10 seconds)

Copy
{
  "positionCheckIntervalSeconds": 10
}
Or restart bot

Copy
Press [R] to restart bot
Bot will re-sync positions
6. High CPU Usage
Problem: Application using too much CPU

Solution:

Increase check intervals

Copy
{
  "positionCheckIntervalSeconds": 30,  // Increase from 10
  "tradeCooldownSeconds": 30  // Increase cooldown
}
Disable live P&L if not needed

Copy
Press [L] to toggle off
Close other applications

7. Sound Not Playing
Problem: No sound alerts

Solution:

Check sound is enabled

Copy
Press [U] to toggle sound
🔊 SOUND ENABLED
Check sound files exist

Copy
/sounds/
  opendeal.mp3
  closedeal.mp3
  alert.wav
Check system volume

8. Configuration Not Loading
Problem: Bot using default values instead of config

Solution:

Check file name matches bot name

Copy
ScalperBot.json  (not scalperbot.json)
SmartBot.json
Check JSON syntax

Copy
# Use online JSON validator
https://jsonlint.com
Check file location

Copy
/AutoTrade/
  /Configs/
    ScalperBot.json
    SmartBot.json
Debug Mode
Enable debug logging for detailed information:

Copy
// In Program.cs
private static bool enableDebug = true;  // Set to true

// Restart application
// Check console for detailed logs
Log Files
Check log files for errors:

Copy
/AutoTrade/
  /Logs/
    autotrade_2025-01-17.log
    errors_2025-01-17.log
Contact Support
If issues persist, open an issue on GitHub:

💼 GitHub: https://github.com/nvcong89/Autotrade_net8

Include:

Error message
Log files
Configuration files (remove sensitive data)
Steps to reproduce
📄 License
Open-source for educational and personal research use. See disclaimer below.
💬 Support
👨‍💻 Developer
Nguyễn Văn Công

💼 GitHub: https://github.com/nvcong89
💼 Services
✅ Trading strategy consultation
✅ Custom bot development
✅ API integration
✅ System optimization
✅ Training & support
🎯 Expertise
Algorithmic Trading
.NET/C# Development
API Integration
Real-time Systems
Risk Management
📞 Support Hours
Monday - Friday: 9:00 AM - 6:00 PM (GMT+7)

Saturday: 9:00 AM - 12:00 PM (GMT+7)

Sunday: Closed

Response Time:

Email: Within 24 hours
Zalo: Within 2 hours (business hours)
Emergency: Call directly
⚠️ Disclaimer
Risk Warning
TRADING INVOLVES SUBSTANTIAL RISK OF LOSS

⚠️ Past performance does NOT guarantee future results
⚠️ You can lose MORE than your initial investment
⚠️ Derivatives trading is highly leveraged and risky
⚠️ Only trade with money you can afford to lose
⚠️ Understand the risks before trading
Software Disclaimer
✋ This software is provided "AS IS" without warranty
✋ Developer is NOT responsible for trading losses
✋ User assumes ALL risks of using this software
✋ Always test strategies before live trading
✋ Use demo mode first to understand the system
✋ Monitor positions actively
✋ Have a risk management plan
Legal Notice
📜 This software is for PERSONAL USE only
📜 Commercial redistribution is PROHIBITED
📜 Reverse engineering is PROHIBITED
📜 Comply with local trading regulations
📜 Ensure you have proper trading licenses
Best Practices
✅ Start with Demo Mode

Test all features
Understand bot behavior
Practice manual controls
✅ Use Small Position Sizes

Start with 1 contract
Gradually increase as you gain confidence
Never risk more than 2% per trade
✅ Monitor Actively

Don't leave bot unattended
Check positions regularly
Be ready to intervene
✅ Have an Exit Plan

Set stop-loss levels
Know when to take profits
Have a maximum daily loss limit
✅ Keep Learning

Study market conditions
Analyze bot performance
Adjust strategies as needed
📚 Additional Resources
Documentation
API Documentation
Strategy Guide
Configuration Reference
Troubleshooting Guide
Tutorials
Getting Started Video
Bot Configuration Tutorial
Risk Management Guide
Community
Telegram Group
Discord Server
Facebook Group
🔄 Version History
Version 1.0.0 (2025-01-17)
Initial Release

✨ New Features:

10 trading bot strategies
DNSE & Entrade integration
Real-time MQTT data streaming
Live P&L monitoring
Position management
License system
Sound alerts
Hotkey trading
Bot restart functionality
Manual close detection
🐛 Bug Fixes:

Thread safety improvements
Position sync issues
Order placement race conditions
📝 Documentation:

Complete README
Configuration guide
Troubleshooting guide
🚀 Roadmap
Version 1.1.0 (Q2 2025)
 Web dashboard
 Mobile app notifications
 Backtesting module
 Strategy optimizer
 Multi-account support
Version 1.2.0 (Q3 2025)
 Machine learning signals
 Advanced risk analytics
 Portfolio management
 Trade journal
 Performance reports
Version 2.0.0 (Q4 2025)
 Cloud-based execution
 Social trading features
 Strategy marketplace
 API for custom bots
 Multi-market support
🙏 Acknowledgments
Special thanks to:

DNSE for API access
Entrade for platform integration
Beta testers for valuable feedback
Community members for support and suggestions
📞 Contact
💼 GitHub: https://github.com/nvcong89

📜 Copyright
© 2025 Nguyễn Văn Công.

Made with ❤️ in Vietnam 🇻🇳

Happy Trading! 🚀📈