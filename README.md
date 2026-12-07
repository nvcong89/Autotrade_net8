# Autotrade_net8

Automated Trading, Backtesting, and Price Prediction Suite for the **Vietnam Derivatives Market** (`VN30F` / `VN100F` futures) built with **.NET 8.0**.

> **Risk Disclaimer:** Trading derivatives involves substantial risk of loss. This software is provided for educational and personal research purposes **"AS IS"** without warranty. Always test with demo/paper mode (`"IsDemo": true`) before live trading.

---

## Table of Contents

- [Project Structure](#project-structure)
- [Prerequisites](#prerequisites)
- [Installation & Build](#installation--build)
- [Configuration](#configuration)
  - [1. Trading Credentials (`AccountInfo.json`)](#1-trading-credentials-accountinfojson)
  - [2. Bot Strategy Configs (`AutoTrade/Bots_Config/*.json`)](#2-bot-strategy-configs-autotradebots_configjson)
  - [3. Optional Telegram Notifications](#3-optional-telegram-notifications)
- [Running the Projects](#running-the-projects)
  - [AutoTrade (Live / Demo Trading Bot)](#1-autotrade-live--demo-trading-bot)
  - [AutoTrade.Backtest (Strategy Backtesting)](#2-autotradebacktest-strategy-backtesting)
  - [StockPredictor (ML.NET Range & Volatility Predictor)](#3-stockpredictor-mlnet-range--volatility-predictor)
  - [MQttnet_test (MQTT Stream Prototype)](#4-mqttnet_test-mqtt-stream-prototype)
- [Available Bots & Keyboard Commands (`AutoTrade`)](#available-bots--keyboard-commands-autotrade)
- [Troubleshooting](#troubleshooting)

---

## Project Structure

```text
Autotrade_net8/
├── AutoTrade.sln                        # Main Visual Studio / .NET 8 solution
├── AutoTrade/                           # Real-time trading engine (DNSE + Entrade + MQTT)
│   ├── AccountInfo.json.example         # Credentials template
│   ├── AutoTrade-Huong dan tao email Yandex.pdf  # Guide to set up Yandex Mail for IMAP OTP
│   ├── Bots/                            # 16 trading strategies + TickDataLoggerBot
│   ├── Bots_Config/                     # Per-bot JSON configuration files
│   ├── Clients/                         # DNSE & Entrade REST API clients
│   ├── Services/                        # AuthService & MqttService (WSS market feed)
│   ├── Sounds/                          # Audio alerts (.wav / .mp3)
│   └── Utils/                           # ConfigLoader, MailReader (IMAP), TelegramBot, Indicators
├── AutoTrade.Backtest/                  # Historical strategy backtester & HTML/CSV/Chart exporters
│   └── AccountInfo.json.example         # DNSE credentials template for API data download
├── StockPredictor/                      # ML.NET (FastTree / LightGbm) volatility & price predictor
│   └── AccountInfo1.json.example        # DNSE credentials template
├── MQttnet_test/                        # Standalone MQTTnet v5 DNSE tick stream test console
└── AutoTrade.Tests/                     # Legacy unit test project (not included in AutoTrade.sln)
```

---

## Prerequisites

- **OS**: Windows 10/11 64-bit recommended (full audio support via `NAudio`; core projects also build on macOS/Linux)
- **.NET SDK**: [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or newer
  ```bash
  dotnet --version
  ```
- **Trading Accounts**:
  - **DNSE** account (`https://api.dnse.com.vn/`) for market data (MQTT/OHLC) and DNSE order execution
  - **Entrade** account (`https://services.entrade.com.vn/`) for Entrade live/demo execution
- **Yandex Email (for Auto-OTP)**:
  - DNSE sends email OTPs to verify trading tokens (`noreply@mail.dnse.com.vn`). `AutoTrade` reads them automatically over IMAP (`imap.yandex.com:993`).
  - See [AutoTrade/AutoTrade-Huong dan tao email Yandex.pdf](AutoTrade/AutoTrade-Huong%20dan%20tao%20email%20Yandex.pdf) to create a Yandex Mail account and generate an **App Password**.

---

## Installation & Build

1. **Clone the repository**:
   ```bash
   git clone https://github.com/nvcong89/Autotrade_net8.git
   cd Autotrade_net8
   ```

2. **Restore NuGet packages and build the solution**:
   ```bash
   dotnet restore AutoTrade.sln
   dotnet build AutoTrade.sln --configuration Release
   ```

> **Note:** `AutoTrade.Tests/` is a legacy test project not referenced in `AutoTrade.sln` and does not currently compile against the updated bot/model signatures.

---

## Configuration

All `AccountInfo.json`, `token_dnse.json`, `bin/`, `obj/`, `TickData/`, `Results/`, and `Logs/` paths are excluded by `.gitignore` so credentials and runtime outputs are never committed.

### 1. Trading Credentials (`AccountInfo.json`)

Copy the example templates to `AccountInfo.json` in each project you want to run (when present, `.csproj` copies `AccountInfo.json` to the build output folder automatically):

- **For `AutoTrade`**:
  Copy [AutoTrade/AccountInfo.json.example](AutoTrade/AccountInfo.json.example) to `AutoTrade/AccountInfo.json`:
  ```json
  {
    "UsernameEntrade": "your_entrade_username",
    "PasswordEntrade": "your_entrade_password",
    "EmailDNSE": "your_dnse_email@example.com",
    "PasswordDNSE": "your_dnse_password",
    "UsernameYandex": "your_yandex_email@yandex.com",
    "AppPasswordYandex": "your_yandex_app_password",
    "LoanPackageIdDNSE": 1306,
    "InvestorIdDNSE": "your_investor_id",
    "InvestorAccountIdDNSE": "your_account_id",
    "InvestorIdEntrade": "your_investor_id",
    "InvestorAccountIdEntrade": "your_account_id"
  }
  ```
  - `InvestorIdDNSE`, `InvestorAccountIdDNSE`, `InvestorIdEntrade`, and `InvestorAccountIdEntrade` can be fetched automatically on login if left empty, or pre-filled for faster startup.
  - On first authentication, `DNSEClient` caches the JWT and trading token in `token_dnse.json` inside the application directory for **7 hours** (`Token` / `TradingToken` auto-refresh timer runs periodically).

- **For `AutoTrade.Backtest`** (only needed when downloading bars from DNSE API):
  Copy [AutoTrade.Backtest/AccountInfo.json.example](AutoTrade.Backtest/AccountInfo.json.example) to `AutoTrade.Backtest/AccountInfo.json`:
  ```json
  {
    "EmailDNSE": "your_dnse_email@example.com",
    "PasswordDNSE": "your_dnse_password"
  }
  ```

- **For `StockPredictor`**:
  Copy [StockPredictor/AccountInfo1.json.example](StockPredictor/AccountInfo1.json.example) to `StockPredictor/AccountInfo.json` (or enter DNSE credentials interactively at runtime).

### 2. Bot Strategy Configs (`AutoTrade/Bots_Config/*.json`)

Each trading bot loads its parameters from `Bots_Config/<BotName>.json` (automatically copied to output on build). Example (`ScalperBot.json`):

```json
{
  "BotName": "ScalperBot",
  "Symbol": "",
  "Platform": "entrade",
  "tradingDirection": "both",
  "Volume": 1,
  "MaxOpenPositions": 10,
  "OrderType": "MTL",
  "IsDemo": true,
  "enableSound": false,
  "tradingFee": 0.46,
  "TargetProfit": 40.0,
  "StopLoss": 20.0,
  "enableTimeFilter": true,
  "tradingStartTime": "09:05",
  "tradingEndTime": "14:30"
}
```

- Set `"Symbol": ""` to auto-select the active front-month derivative contract via `FutureKRXHelper`, or specify a contract explicitly (e.g., `"VN30F2512"`).
- Keep `"IsDemo": true` while testing strategies.

### 3. Optional Telegram Notifications

`AutoTrade` and `AlphaBot` can send trade/status alerts to Telegram if you configure both environment variables before launching:

**PowerShell (Windows):**
```powershell
$env:TELEGRAM_BOT_TOKEN = "your_bot_token"
$env:TELEGRAM_CHAT_ID = "your_chat_id"
```

**Bash (macOS/Linux):**
```bash
export TELEGRAM_BOT_TOKEN="your_bot_token"
export TELEGRAM_CHAT_ID="your_chat_id"
```

If unset, Telegram notifications are safely skipped.

---

## Running the Projects

### 1. `AutoTrade` (Live / Demo Trading Bot)

```bash
dotnet run --project AutoTrade/AutoTrade.csproj --configuration Release
```
Or run the compiled executable directly from `AutoTrade/bin/Release/net8.0/`:
```bash
cd AutoTrade/bin/Release/net8.0
./AutoTrade.exe
```

**Startup flow:**
1. Resolves the current derivative contract symbol.
2. Loads `AccountInfo.json` from the working/output directory.
3. Authenticates with DNSE (auto-reading OTP via Yandex IMAP if token refresh is required) and Entrade.
4. Connects to DNSE's real-time MQTT WebSocket stream (`wss://datafeed-lts-krx.dnse.com.vn:443/wss`).
5. Prompts you to select a bot (`1`–`16`, `99`, or `0` for Manual Mode).

### 2. `AutoTrade.Backtest` (Strategy Backtesting)

```bash
dotnet run --project AutoTrade.Backtest/AutoTrade.Backtest.csproj --configuration Release
```
Interactive menu options:
1. **Run Backtest (From File)** — Load historical `.json` or `.csv` OHLC bar data.
2. **Run Backtest (From API)** — Fetch historical bars from DNSE using `AccountInfo.json`.
3. **Compare Strategies** — Benchmark multiple strategies side by side.
4. **Optimize Parameters** — Grid-search strategy parameters.

Outputs (CSV, JSON, interactive HTML reports, and ScottPlot charts) are written under `Results/`.

### 3. `StockPredictor` (ML.NET Range & Volatility Predictor)

```bash
dotnet run --project StockPredictor/StockPredictor.csproj --configuration Release
```
Interactive menu options:
1. **Predict with real data (from DNSE API)** — Uses `AccountInfo.json` or interactive DNSE login to download bars, train ML.NET models (`FastTree` / `LightGbm`), and forecast 1–10 days ahead.
2. **Configure settings** — Adjust lookback period, history length, forecast horizon, and chart/JSON export options (outputs written to `predictions/`).

### 4. `MQttnet_test` (MQTT Stream Prototype)

```powershell
$env:DNSE_EMAIL = "your_dnse_email@example.com"
$env:DNSE_PASSWORD = "your_dnse_password"
dotnet run --project MQttnet_test/QMTTnet_test.csproj --configuration Release
```
If `DNSE_EMAIL` / `DNSE_PASSWORD` are not set, the app prompts you in the console.

---

## Available Bots & Keyboard Commands (`AutoTrade`)

### Bot Selection Menu

| Choice | Bot | Config File |
|---|---|---|
| `1` | `ScalperBot` | `Bots_Config/ScalperBot.json` |
| `2` | `SmartBot` | `Bots_Config/SmartBot.json` |
| `3` | `VolatilityBot` | `Bots_Config/VolatilityBot.json` |
| `4` | `Omega3m` | `Bots_Config/Omega3m.json` |
| `5` | `RSITrendBot` | `Bots_Config/RSITrendBot.json` |
| `6` | `Scalper3m` | `Bots_Config/Scalper3m.json` |
| `7` | `SniperCool21` | `Bots_Config/SniperCool21.json` |
| `8` | `MeanReversionBot` | `Bots_Config/MeanReversionBot.json` |
| `9` | `GridScalpingBot` | `Bots_Config/GridScalpingBot.json` |
| `10` | `MomentumScalpingBot` | `Bots_Config/MomentumScalpingBot.json` |
| `11` | `MiniBot` | `Bots_Config/MiniBot.json` |
| `12` | `QuantTradeBot` | `Bots_Config/QuantTradeBot.json` |
| `13` | `MicroRangeBounceScalper` | `Bots_Config/MicroRangeBounceScalper.json` |
| `14` | `AlphaBot` | `Bots_Config/AlphaBot.json` |
| `15` | `ATObot` | `Bots_Config/ATObot.json` |
| `16` | `ScalpingAssistBot` | `Bots_Config/ScalpingAssistBot.json` |
| `99` | `TickDataLoggerBot` | Logs live ticks & order book to `TickData/*.csv` |
| `0` | Manual Mode | No automated bot; use keyboard hotkeys |

### Runtime Keyboard Commands

| Key | Action |
|---|---|
| `S` | Show system & bot status |
| `P` | Show current open positions |
| `L` | Toggle live P&L monitor |
| `T` | Display latest order book (`TopPrice`) |
| `M` | Display latest market info (`StockInfo`) |
| `D` | Change trading direction (`LongOnly` / `ShortOnly` / `Both`) |
| `U` | Toggle sound alerts on/off |
| `H` | Toggle manual HotKey trading mode (`F4` / `F5` / `F8`) |
| `F4` | Place manual `LONG` order (requires HotKey enabled) |
| `F5` | Place manual `SHORT` order (requires HotKey enabled) |
| `F8` | Close all open positions (requires HotKey enabled) |
| `R` | Stop current bot and return to bot selection |
| `K` | Show current token info |
| `F9` | Force reconnect MQTT stream |
| `F10` | Force refresh DNSE token |
| `I` | Show developer & GitHub info |
| `Q` | Quit application cleanly |

---

## Troubleshooting

- **`AccountInfo.json` missing or invalid**: Ensure you copied `AccountInfo.json.example` to `AccountInfo.json` in the project directory (or working directory) and filled in valid DNSE and Entrade credentials.
- **OTP timeout / IMAP authentication failed**: Verify `UsernameYandex` is your full `@yandex.com` address, `AppPasswordYandex` is an IMAP App Password (not your main Yandex login password), and IMAP access is enabled in Yandex Mail settings.
- **MQTT disconnected**: Check outbound HTTPS/WSS connectivity to `datafeed-lts-krx.dnse.com.vn:443` and press `F9` to force reconnect.
- **Expired/corrupt DNSE token cache**: Delete `token_dnse.json` from the `bin/` output directory (or press `F10`) to trigger a fresh login and OTP verification.

For bot parameter details, see [AutoTrade/README.md](AutoTrade/README.md).
