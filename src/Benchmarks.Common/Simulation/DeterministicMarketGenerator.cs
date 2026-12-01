using System.Collections.Immutable;
using Benchmarks.Common.Models;

namespace Benchmarks.Common.Simulation;

/// <summary>
/// Produces deterministic synthetic market data, portfolios, OHLCV series, and F# scripts.
/// Uses SplitMix64 / Xorshift32-style deterministic PRNG so outputs are identical across runs and platforms.
/// </summary>
public static class DeterministicMarketGenerator
{
    public const int DefaultSeed = 20261130;

    private static readonly (string Symbol, string Name, AssetClass AssetClass, string Quote, int PriceDecimals, int QtyDec, decimal BasePrice)[] CoreInstruments =
    [
        ("AAPL", "Apple Inc.", AssetClass.Equity, "USD", 2, 2, 238.60m),
        ("NVDA", "NVIDIA Corp.", AssetClass.Equity, "USD", 2, 2, 184.28m),
        ("MSFT", "Microsoft Corp.", AssetClass.Equity, "USD", 2, 2, 472.11m),
        ("AMD", "Advanced Micro Devices", AssetClass.Equity, "USD", 2, 2, 172.05m),
        ("SPY", "SPDR S&P 500 ETF", AssetClass.Etf, "USD", 2, 2, 608.42m),
        ("QQQ", "Invesco QQQ Trust", AssetClass.Etf, "USD", 2, 2, 524.18m),
        ("TLT", "iShares 20+ Yr Treasury", AssetClass.Etf, "USD", 2, 2, 91.34m),
        ("EUR/USD", "Euro / US Dollar", AssetClass.Forex, "USD", 5, 0, 1.08425m),
        ("USD/JPY", "US Dollar / Japanese Yen", AssetClass.Forex, "JPY", 3, 0, 151.420m),
        ("GBP/USD", "British Pound / US Dollar", AssetClass.Forex, "USD", 5, 0, 1.27180m),
        ("BTC/USD", "Bitcoin / US Dollar", AssetClass.Crypto, "USD", 2, 6, 96420.50m),
        ("ETH/USD", "Ethereum / US Dollar", AssetClass.Crypto, "USD", 2, 5, 3685.75m),
        ("SOL/USD", "Solana / US Dollar", AssetClass.Crypto, "USD", 3, 4, 218.450m),
        ("TSLA", "Tesla Inc.", AssetClass.Equity, "USD", 2, 2, 342.15m),
        ("AMZN", "Amazon.com Inc.", AssetClass.Equity, "USD", 2, 2, 214.80m),
        ("META", "Meta Platforms Inc.", AssetClass.Equity, "USD", 2, 2, 612.30m),
        ("GOOGL", "Alphabet Inc.", AssetClass.Equity, "USD", 2, 2, 186.90m),
        ("GLD", "SPDR Gold Shares", AssetClass.Etf, "USD", 2, 2, 246.10m),
        ("AVGO", "Broadcom Inc.", AssetClass.Equity, "USD", 2, 2, 178.40m),
        ("COIN", "Coinbase Global", AssetClass.Equity, "USD", 2, 2, 294.75m)
    ];

    public static ImmutableArray<InstrumentQuote> GenerateWatchlist(int count, int seed = DefaultSeed)
    {
        var rng = new Random(seed);
        var builder = ImmutableArray.CreateBuilder<InstrumentQuote>(count);
        var baseTime = new DateTimeOffset(2026, 11, 30, 14, 30, 0, TimeSpan.Zero);

        for (int i = 0; i < count; i++)
        {
            if (i < CoreInstruments.Length)
            {
                var c = CoreInstruments[i];
                decimal deltaPct = (decimal)(rng.NextDouble() * 0.06 - 0.03);
                decimal prev = Math.Round(c.BasePrice, c.PriceDecimals);
                bool missing = i == 18; // deterministic missing price edge case
                bool stale = i == 19;   // deterministic stale price edge case
                decimal? last = missing ? null : Math.Round(prev * (1m + deltaPct), c.PriceDecimals);
                decimal spread = Math.Round(Math.Max(0.01m, prev * 0.0005m), c.PriceDecimals);

                builder.Add(new InstrumentQuote(
                    Symbol: c.Symbol,
                    Name: c.Name,
                    AssetClass: c.AssetClass,
                    QuoteCurrency: c.Quote,
                    PriceDecimals: c.PriceDecimals,
                    QuantityDecimals: c.QtyDec,
                    LastPrice: last,
                    PreviousClose: prev,
                    Bid: last.HasValue ? last.Value - spread : null,
                    Ask: last.HasValue ? last.Value + spread : null,
                    Volume: Math.Round((decimal)(rng.Next(50_000, 12_000_000)), 0),
                    IsStale: stale,
                    UpdatedUtc: stale ? baseTime.AddMinutes(-18) : baseTime.AddSeconds(-rng.Next(0, 10))));
            }
            else
            {
                var assetClass = (AssetClass)(i % 4);
                int priceDec = assetClass == AssetClass.Forex ? 5 : 2;
                int qtyDec = assetClass == AssetClass.Crypto ? 4 : (assetClass == AssetClass.Forex ? 0 : 2);
                string quote = assetClass == AssetClass.Forex && i % 8 == 2 ? "EUR" : "USD";
                string sym = assetClass switch
                {
                    AssetClass.Equity => $"EQ{i:D5}",
                    AssetClass.Etf => $"ETF{i:D4}",
                    AssetClass.Forex => $"FX{i:D4}/USD",
                    AssetClass.Crypto => $"CR{i:D4}/USD",
                    _ => $"SYM{i:D5}"
                };

                decimal prev = assetClass == AssetClass.Forex
                    ? Math.Round((decimal)(0.75 + rng.NextDouble() * 1.1), priceDec)
                    : Math.Round((decimal)(15.0 + rng.NextDouble() * 850.0), priceDec);
                bool missing = i % 97 == 0;
                bool stale = !missing && i % 53 == 0;
                decimal deltaPct = (decimal)(rng.NextDouble() * 0.08 - 0.04);
                decimal? last = missing ? null : Math.Round(prev * (1m + deltaPct), priceDec);
                decimal spread = Math.Round(Math.Max(0.0001m, prev * 0.0008m), priceDec);

                builder.Add(new InstrumentQuote(
                    Symbol: sym,
                    Name: $"Synthetic {assetClass} #{i}",
                    AssetClass: assetClass,
                    QuoteCurrency: quote,
                    PriceDecimals: priceDec,
                    QuantityDecimals: qtyDec,
                    LastPrice: last,
                    PreviousClose: prev,
                    Bid: last.HasValue ? last.Value - spread : null,
                    Ask: last.HasValue ? last.Value + spread : null,
                    Volume: Math.Round((decimal)rng.Next(1_000, 5_000_000), 0),
                    IsStale: stale,
                    UpdatedUtc: stale ? baseTime.AddMinutes(-15) : baseTime.AddSeconds(-rng.Next(0, 30))));
            }
        }

        return builder.MoveToImmutable();
    }

    public static ImmutableArray<Position> GeneratePositions(IReadOnlyList<InstrumentQuote> quotes, int seed = DefaultSeed)
    {
        var rng = new Random(seed + 1);
        var list = ImmutableArray.CreateBuilder<Position>();
        var specs = new (string Symbol, PositionSide Side, decimal Qty, decimal EntryOffsetPct, decimal StopPct, decimal TakePct)[]
        {
            ("AAPL", PositionSide.Long, 125m, -0.024m, 0.035m, 0.075m),
            ("NVDA", PositionSide.Long, 180.5m, -0.041m, 0.050m, 0.120m),
            ("MSFT", PositionSide.Short, 40m, 0.015m, 0.030m, 0.060m),
            ("BTC/USD", PositionSide.Long, 0.4250m, -0.032m, 0.045m, 0.100m),
            ("EUR/USD", PositionSide.Short, 25000m, -0.004m, 0.010m, 0.020m),
            ("AMD", PositionSide.Long, 210m, 0.018m, 0.040m, 0.090m),
            ("SPY", PositionSide.Long, 65m, -0.011m, 0.025m, 0.055m)
        };

        var quoteBySym = quotes.ToDictionary(q => q.Symbol, StringComparer.Ordinal);
        int idx = 1;
        foreach (var s in specs)
        {
            if (!quoteBySym.TryGetValue(s.Symbol, out var q) || !q.LastPrice.HasValue)
                continue;

            decimal current = q.LastPrice.Value;
            decimal entry = Math.Round(current * (1m + s.EntryOffsetPct), q.PriceDecimals);
            decimal stop = s.Side == PositionSide.Long
                ? Math.Round(entry * (1m - s.StopPct), q.PriceDecimals)
                : Math.Round(entry * (1m + s.StopPct), q.PriceDecimals);
            decimal take = s.Side == PositionSide.Long
                ? Math.Round(entry * (1m + s.TakePct), q.PriceDecimals)
                : Math.Round(entry * (1m - s.TakePct), q.PriceDecimals);

            list.Add(new Position(
                PositionId: $"POS-{idx++:D4}",
                Symbol: s.Symbol,
                Side: s.Side,
                Quantity: s.Qty,
                QuoteCurrency: q.QuoteCurrency,
                EntryPrice: entry,
                CurrentPrice: current,
                StopLossPrice: stop,
                TakeProfitPrice: take,
                RealizedPnL: Math.Round((decimal)(rng.Next(-350, 950)), 2)));
        }

        return list.DrainToImmutable();
    }

    public static ImmutableArray<OrderRecord> GenerateOrders(IReadOnlyList<InstrumentQuote> quotes, int seed = DefaultSeed)
    {
        var baseTime = new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);
        var quoteBySym = quotes.ToDictionary(q => q.Symbol, StringComparer.Ordinal);

        decimal PriceOf(string sym, decimal factor) =>
            quoteBySym.TryGetValue(sym, out var q) && q.LastPrice.HasValue
                ? Math.Round(q.LastPrice.Value * factor, q.PriceDecimals)
                : 100.00m;

        return
        [
            new OrderRecord("ORD-1001", "CLI-1001", "AAPL", OrderSide.Buy, OrderType.Limit, 50m, 0m, PriceOf("AAPL", 0.985m), null, PriceOf("AAPL", 0.95m), PriceOf("AAPL", 1.06m), "SwingPullback", OrderStatus.Pending, "Working on exchange", baseTime.AddMinutes(-12), baseTime.AddMinutes(-12)),
            new OrderRecord("ORD-1002", "CLI-1002", "NVDA", OrderSide.Buy, OrderType.Limit, 100m, 40m, PriceOf("NVDA", 0.992m), null, PriceOf("NVDA", 0.94m), PriceOf("NVDA", 1.10m), "MomentumBreakout", OrderStatus.PartiallyFilled, "40/100 filled", baseTime.AddMinutes(-9), baseTime.AddMinutes(-2)),
            new OrderRecord("ORD-1003", "CLI-1003", "TSLA", OrderSide.Sell, OrderType.Stop, 35m, 0m, null, PriceOf("TSLA", 0.965m), null, null, "TrailingRiskGuard", OrderStatus.Pending, "Stop trigger armed", baseTime.AddMinutes(-7), baseTime.AddMinutes(-7)),
            new OrderRecord("ORD-1004", "CLI-1004", "ETH/USD", OrderSide.Buy, OrderType.Market, 2.5m, 2.5m, null, null, null, null, "CryptoMeanRev", OrderStatus.Filled, "Filled at market", baseTime.AddMinutes(-25), baseTime.AddMinutes(-25)),
            new OrderRecord("ORD-1005", "CLI-1005", "AMD", OrderSide.Sell, OrderType.Limit, 60m, 0m, PriceOf("AMD", 1.04m), null, null, null, "TakeProfitLadder", OrderStatus.Cancelled, "Cancelled by user", baseTime.AddMinutes(-18), baseTime.AddMinutes(-15)),
            new OrderRecord("ORD-1006", "CLI-1006", "COIN", OrderSide.Buy, OrderType.Limit, 5000m, 0m, PriceOf("COIN", 0.99m), null, null, null, "ManualTicket", OrderStatus.Rejected, "Insufficient buying power", baseTime.AddMinutes(-5), baseTime.AddMinutes(-5)),
            new OrderRecord("ORD-1007", "CLI-1007", "META", OrderSide.Buy, OrderType.Limit, 15m, 0m, PriceOf("META", 0.975m), null, null, null, "SwingPullback", OrderStatus.Unknown, "Broker ack timeout; verify fill", baseTime.AddMinutes(-1), baseTime.AddSeconds(-20))
        ];
    }

    public static ImmutableArray<TradeFill> GenerateTradeHistory(int count, int seed = DefaultSeed)
    {
        var rng = new Random(seed + 2);
        var builder = ImmutableArray.CreateBuilder<TradeFill>(count);
        var baseTime = new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);

        for (int i = 0; i < count; i++)
        {
            var c = CoreInstruments[i % CoreInstruments.Length];
            var side = (i % 2 == 0) ? OrderSide.Buy : OrderSide.Sell;
            decimal price = Math.Round(c.BasePrice * (decimal)(0.90 + rng.NextDouble() * 0.20), c.PriceDecimals);
            decimal qty = c.AssetClass == AssetClass.Crypto
                ? Math.Round((decimal)(0.05 + rng.NextDouble() * 2.5), 4)
                : Math.Round((decimal)rng.Next(5, 250), 2);
            decimal pnl = side == OrderSide.Sell ? Math.Round((decimal)(rng.NextDouble() * 1400.0 - 480.0), 2) : 0m;
            decimal fee = Math.Round(Math.Max(0.50m, price * qty * 0.0005m), 2);

            builder.Add(new TradeFill(
                FillId: $"TRD-{i + 1:D6}",
                OrderId: $"ORD-{(i % 9000) + 1000:D4}",
                Symbol: c.Symbol,
                Side: side,
                Quantity: qty,
                FillPrice: price,
                Fee: fee,
                RealizedPnL: pnl,
                ExecutedUtc: baseTime.AddMinutes(-i * 3)));
        }

        return builder.MoveToImmutable();
    }

    public static ImmutableArray<OhlcvCandle> GenerateCandles(
        string symbol,
        int count,
        decimal startPrice = 200.00m,
        int priceDecimals = 2,
        int seed = DefaultSeed,
        TimeSpan? barInterval = null)
    {
        var interval = barInterval ?? TimeSpan.FromHours(4);
        int symHash = symbol.Aggregate(seed, (acc, ch) => unchecked(acc * 31 + ch));
        var rng = new Random(symHash);
        var builder = ImmutableArray.CreateBuilder<OhlcvCandle>(count);

        var startTime = new DateTimeOffset(2026, 11, 30, 16, 0, 0, TimeSpan.Zero) - TimeSpan.FromTicks(interval.Ticks * count);
        decimal price = startPrice;

        for (int i = 0; i < count; i++)
        {
            var ts = startTime + TimeSpan.FromTicks(interval.Ticks * i);
            // Deterministic missing bar gap every 157th bar (except near start/end)
            if (i > 10 && i < count - 5 && i % 157 == 0)
            {
                builder.Add(new OhlcvCandle(ts, price, price, price, price, 0m, IsMissing: true));
                continue;
            }

            decimal drift = (decimal)(Math.Sin(i * 0.07) * 0.004 + (rng.NextDouble() - 0.492) * 0.022);
            decimal open = Math.Round(price, priceDecimals);
            decimal close = Math.Round(Math.Max(0.01m, open * (1m + drift)), priceDecimals);
            decimal range = Math.Max(0.01m, Math.Abs(close - open) + open * (decimal)(0.003 + rng.NextDouble() * 0.012));
            decimal high = Math.Round(Math.Max(open, close) + range * (decimal)rng.NextDouble(), priceDecimals);
            decimal low = Math.Round(Math.Max(0.01m, Math.Min(open, close) - range * (decimal)rng.NextDouble()), priceDecimals);
            decimal volume = Math.Round((decimal)(25_000 + rng.NextDouble() * 450_000 * (1.0 + Math.Abs((double)drift) * 30.0)), 0);

            builder.Add(new OhlcvCandle(ts, open, high, low, close, volume, IsMissing: false));
            price = close;
        }

        return builder.MoveToImmutable();
    }

    public static string GenerateFSharpIndicatorScript(int targetLines)
    {
        var header = """
        namespace SwingStudio.Indicators

        open System

        /// Deterministic synthetic F# swing-trading indicator script for editor benchmarking.
        module MomentumRibbon =

            [<Struct>]
            type Candle =
                { Timestamp: DateTimeOffset
                  Open: decimal
                  High: decimal
                  Low: decimal
                  Close: decimal
                  Volume: decimal }

            [<Struct>]
            type Signal =
                | Neutral
                | LongEntry of confidence: decimal
                | ShortEntry of confidence: decimal

            let sma (period: int) (values: decimal[]) : decimal option[] =
                let n = values.Length
                let result = Array.create n None
                if period > 0 && n >= period then
                    let mutable sum = 0m
                    for i = 0 to n - 1 do
                        sum <- sum + values.[i]
                        if i >= period then
                            sum <- sum - values.[i - period]
                        if i >= period - 1 then
                            result.[i] <- Some (sum / decimal period)
                result

        """;

        var lines = header.Replace("\r\n", "\n").Split('\n').ToList();
        int blockIdx = 1;
        while (lines.Count < targetLines)
        {
            lines.Add($"    let evaluateBand{blockIdx:D4} (fastPeriod: int) (slowPeriod: int) (candles: Candle[]) : Signal[] =");
            lines.Add($"        let closes = candles |> Array.map (fun c -> c.Close)");
            lines.Add($"        let fast = sma fastPeriod closes");
            lines.Add($"        let slow = sma slowPeriod closes");
            lines.Add($"        Array.init candles.Length (fun i ->");
            lines.Add($"            match fast.[i], slow.[i] with");
            lines.Add($"            | Some f, Some s when f > s * 1.002m -> LongEntry ((f - s) / s)");
            lines.Add($"            | Some f, Some s when f < s * 0.998m -> ShortEntry ((s - f) / s)");
            lines.Add($"            | _ -> Neutral)");
            lines.Add("");
            blockIdx++;
        }

        return string.Join('\n', lines.Take(targetLines));
    }
}
