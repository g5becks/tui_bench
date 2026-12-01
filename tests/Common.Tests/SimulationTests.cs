using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;
using Benchmarks.Common.Simulation;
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
}
