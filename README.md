# Autotrade_net8

Automated Trading, Backtesting, and Price Prediction Suite for the Vietnam Derivatives Market built with **.NET 8.0**.

## Projects

- `AutoTrade/` — Real-time derivatives trading bot (DNSE & Entrade APIs, MQTT market stream, Yandex IMAP auto-OTP, optional Telegram notifications)
- `AutoTrade.Backtest/` — Strategy backtesting engine and HTML/CSV/chart exporters
- `StockPredictor/` — ML.NET (`FastTree` / `LightGbm`) price/volatility predictor
- `MQttnet_test/` — Standalone MQTTnet v5 client prototype
- `AutoTrade.Tests/` — Unit tests

## Setup

1. Copy the template config files before running:
   - `AutoTrade/AccountInfo.json.example` -> `AutoTrade/AccountInfo.json`
   - `AutoTrade.Backtest/AccountInfo.json.example` -> `AutoTrade.Backtest/AccountInfo.json`
   - `StockPredictor/AccountInfo1.json.example` -> `StockPredictor/AccountInfo.json`
2. Fill in your own DNSE / Entrade / Yandex credentials in `AccountInfo.json` (ignored by Git).
3. Optional Telegram notifications: set `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID` environment variables.
4. Build and run:
   ```bash
   dotnet restore
   dotnet build --configuration Release
   ```

See [AutoTrade/README.md](AutoTrade/README.md) for detailed bot configuration and strategy documentation.
