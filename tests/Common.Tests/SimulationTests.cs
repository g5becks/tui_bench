using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
using Benchmarks.Instrumentation;
using Xunit;

namespace Common.Tests;

public class SimulationTests
{
    [Fact]
    public void WatchlistGenerationIsDeterministic()
    {
        var a = DeterministicMarketGenerator.GenerateWatchlist(500);
        var b = DeterministicMarketGenerator.GenerateWatchlist(500);

        Assert.Equal(500, a.Length);
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++)
        {
            Assert.Equal(a[i], b[i]);
        }

        // Edge cases present: missing price and stale price
        Assert.Contains(a, q => q.LastPrice is null);
        Assert.Contains(a, q => q.IsStale);
        Assert.Contains(a, q => q.AssetClass == AssetClass.Forex && q.PriceDecimals == 5);
        Assert.Contains(a, q => q.AssetClass == AssetClass.Crypto && q.QuantityDecimals >= 4);
    }

    [Fact]
    public void CandleAndIndicatorsHandleMissingBarsAndLargeCounts()
    {
        var candles = DeterministicMarketGenerator.GenerateCandles("AAPL", 100_000, 238.60m, 2);
        Assert.Equal(100_000, candles.Length);
        Assert.Contains(candles, c => c.IsMissing);

        var sma20 = TechnicalIndicators.CalculateSma(candles, 20);
        var rsi14 = TechnicalIndicators.CalculateRsi(candles, 14);
        Assert.Equal(candles.Length, sma20.Length);
        Assert.Equal(candles.Length, rsi14.Length);
        Assert.NotNull(sma20[^1]);
        Assert.NotNull(rsi14[^1]);
        Assert.InRange(rsi14[^1]!.Value, 0m, 100m);
    }

    [Fact]
    public async Task SimulatedTradingServiceIsIdempotentOnClientOrderId()
    {
        await using var svc = new SimulatedTradingService(watchlistSize: 50, historySize: 50, candleCount: 200);
        svc.SimulatedOrderLatencyMs = 0;

        var req = new OrderRequest("KEY-DUP-1", "AAPL", OrderSide.Buy, OrderType.Limit, 10m, 230.00m, 220.00m, 250.00m, "TestStrat");
        var r1 = await svc.SubmitOrderAsync(req);
        var r2 = await svc.SubmitOrderAsync(req);

        Assert.True(r1.Accepted);
        Assert.Equal(OrderStatus.Pending, r1.Outcome);
        Assert.Equal(r1.OrderId, r2.OrderId);
        Assert.Contains("Duplicate", r2.Message);
    }

    [Fact]
    public void SyntheticFSharpScriptMatchesTargetLines()
    {
        var s100 = DeterministicMarketGenerator.GenerateFSharpIndicatorScript(100).Split('\n');
        var s1000 = DeterministicMarketGenerator.GenerateFSharpIndicatorScript(1000).Split('\n');
        var s10000 = DeterministicMarketGenerator.GenerateFSharpIndicatorScript(10_000).Split('\n');

        Assert.Equal(100, s100.Length);
        Assert.Equal(1000, s1000.Length);
        Assert.Equal(10_000, s10000.Length);
    }

    [Fact]
    public void CandleSeriesManager_MatchesFullSma20AndRsi14AcrossUpdatesAndAppends()
    {
        var initial = DeterministicMarketGenerator.GenerateCandles("AAPL", 120, 238.60m, 2);
        var manager = new CandleSeriesManager(initial);

        Assert.Equal(initial.Length, manager.Count);
        Assert.Equal(TechnicalIndicators.CalculateSma(manager.Candles, 20), manager.Sma20);
        Assert.Equal(TechnicalIndicators.CalculateRsi(manager.Candles, 14), manager.Rsi14);

        var rng = new Random(99);
        for (int step = 0; step < 60; step++)
        {
            var last = manager.Candles[^1];
            bool isNew = step % 5 == 4;
            decimal nextClose = Math.Round(last.Close * (1m + (decimal)((rng.NextDouble() - 0.5) * 0.02)), 2);
            OhlcvCandle tick = isNew
                ? new OhlcvCandle(last.TimestampUtc.AddHours(1), last.Close, Math.Max(last.Close, nextClose), Math.Min(last.Close, nextClose), nextClose, 1000m, step == 24)
                : last with
                {
                    High = Math.Max(last.High, nextClose),
                    Low = Math.Min(last.Low, nextClose),
                    Close = nextClose,
                    Volume = last.Volume + 250m
                };

            manager.ApplyTick(tick, isNew);

            var expectedSma = TechnicalIndicators.CalculateSma(manager.Candles, 20);
            var expectedRsi = TechnicalIndicators.CalculateRsi(manager.Candles, 14);
            Assert.Equal(expectedSma, manager.Sma20);
            Assert.Equal(expectedRsi, manager.Rsi14);
        }
    }

    [Fact]
    public async Task DualChannelSubscription_PreservesAllControlEventsUnderQuoteSaturation()
    {
        await using var svc = new SimulatedTradingService(watchlistSize: 50, historySize: 20, candleCount: 100);
        svc.SimulatedOrderLatencyMs = 0;
        var sub = svc.SubscribeDual(quoteCapacity: 4);

        // Produce 200 ticks with rapid order submissions interspersed while no consumer drains quotes yet
        for (int i = 0; i < 120; i++)
        {
            svc.StepDeterministicTick(5);
            if (i % 10 == 0)
            {
                await svc.SubmitOrderAsync(new OrderRequest($"CID-{i}", "AAPL", OrderSide.Buy, OrderType.Market, 1m, null, null, null, "Breakout"));
            }
        }

        Assert.True(sub.QuoteBatchesDropped > 0, "Bounded quote channel should drop stale batches under backpressure");

        int controlRead = 0;
        int orderEvents = 0;
        while (sub.ControlReader.TryRead(out var ev))
        {
            controlRead++;
            if (ev is OrdersUpdatedEvent)
                orderEvents++;
        }

        Assert.Equal(sub.ControlEventsPublished, controlRead);
        Assert.Equal(12, orderEvents);
        svc.Unsubscribe(sub);
    }

    [Fact]
    public void LatencyRecorder_ReservoirAndWelfordStatsRemainAccurate()
    {
        var rec = new LatencyRecorder(maxSamples: 512);
        double sum = 0;
        for (int i = 1; i <= 25_000; i++)
        {
            double v = (i % 100) * 0.25;
            rec.RecordMs(v);
            sum += v;
        }

        var s = rec.Summarize();
        Assert.Equal(25_000, s.Count);
        Assert.Equal(0.0, s.MinMs, 3);
        Assert.Equal(24.75, s.MaxMs, 3);
        Assert.InRange(Math.Abs(s.MeanMs - (sum / 25_000)), 0, 0.01);
        Assert.InRange(s.P50Ms, 9.0, 15.5);
        Assert.InRange(s.P95Ms, 21.0, 24.75);
    }
}
