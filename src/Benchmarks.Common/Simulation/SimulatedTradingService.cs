using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Threading.Channels;
using Benchmarks.Common.Models;

namespace Benchmarks.Common.Simulation;

public abstract record SimulationEvent(DateTimeOffset TimestampUtc);

public sealed record MarketTicksBatchEvent(
    DateTimeOffset TimestampUtc,
    IReadOnlyList<InstrumentQuote> UpdatedQuotes,
    long TickSequence) : SimulationEvent(TimestampUtc);

public sealed record AccountUpdatedEvent(
    DateTimeOffset TimestampUtc,
    AccountSummary Account) : SimulationEvent(TimestampUtc);

public sealed record PositionsUpdatedEvent(
    DateTimeOffset TimestampUtc,
    IReadOnlyList<Position> Positions) : SimulationEvent(TimestampUtc);

public sealed record OrdersUpdatedEvent(
    DateTimeOffset TimestampUtc,
    IReadOnlyList<OrderRecord> Orders) : SimulationEvent(TimestampUtc);

public sealed record CandleTickEvent(
    DateTimeOffset TimestampUtc,
    string Symbol,
    OhlcvCandle Candle,
    bool IsNewCandle) : SimulationEvent(TimestampUtc);

public sealed record ConnectionChangedEvent(
    DateTimeOffset TimestampUtc,
    ConnectionStatus Status,
    string Reason) : SimulationEvent(TimestampUtc);

public sealed record ActivityLoggedEvent(
    DateTimeOffset TimestampUtc,
    ActivityEntry Entry) : SimulationEvent(TimestampUtc);

public sealed record TradingStateSnapshot(
    AccountSummary Account,
    ImmutableArray<InstrumentQuote> Watchlist,
    ImmutableArray<Position> Positions,
    ImmutableArray<OrderRecord> Orders,
    ImmutableArray<TradeFill> TradeHistory,
    ImmutableArray<ActivityEntry> Activities);

public sealed record SimulationProducerStats(
    long GeneratedQuoteBatches,
    long GeneratedQuoteUpdates,
    long GeneratedControlEvents,
    long EmittedNewCandles);

public sealed class DualChannelSubscription
{
    private long _quoteBatchesDropped;
    private long _quoteUpdatesDropped;
    private long _controlEventsPublished;

    internal DualChannelSubscription(int quoteCapacity)
    {
        QuoteChannel = Channel.CreateBounded<MarketTicksBatchEvent>(
            new BoundedChannelOptions(Math.Max(4, quoteCapacity))
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            },
            dropped =>
            {
                Interlocked.Increment(ref _quoteBatchesDropped);
                Interlocked.Add(ref _quoteUpdatesDropped, dropped.UpdatedQuotes.Count);
            });

        ControlChannel = Channel.CreateUnbounded<SimulationEvent>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
    }

    internal Channel<MarketTicksBatchEvent> QuoteChannel { get; }
    internal Channel<SimulationEvent> ControlChannel { get; }

    public ChannelReader<MarketTicksBatchEvent> QuoteReader => QuoteChannel.Reader;
    public ChannelReader<SimulationEvent> ControlReader => ControlChannel.Reader;
    public long QuoteBatchesDropped => Interlocked.Read(ref _quoteBatchesDropped);
    public long QuoteUpdatesDropped => Interlocked.Read(ref _quoteUpdatesDropped);
    public long ControlEventsPublished => Interlocked.Read(ref _controlEventsPublished);

    internal void IncrementControlPublished() => Interlocked.Increment(ref _controlEventsPublished);
}

/// <summary>
/// Independent simulated trading backend that operates outside UI control lifecycles.
/// Closing or disconnecting a UI client leaves the service running unless disposed.
/// </summary>
public sealed class SimulatedTradingService : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Random _rng;
    private readonly ConcurrentDictionary<string, OrderSubmissionResult> _idempotencyCache = new(StringComparer.Ordinal);
    private readonly List<Channel<SimulationEvent>> _subscribers = new();
    private readonly List<DualChannelSubscription> _dualSubscribers = new();

    private AccountSummary _account;
    private InstrumentQuote[] _watchlist;
    private List<Position> _positions;
    private List<OrderRecord> _orders;
    private ImmutableArray<TradeFill> _history;
    private readonly List<ActivityEntry> _activities = new();
    private readonly Dictionary<string, List<OhlcvCandle>> _candlesBySymbol = new(StringComparer.Ordinal);

    private long _activitySeq;
    private long _tickSeq;
    private long _generatedQuoteBatches;
    private long _generatedQuoteUpdates;
    private long _generatedControlEvents;
    private long _emittedNewCandles;
    private int _orderSeq = 1007;
    private int _updatesPerSecond;
    private bool _running;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public int SimulatedOrderLatencyMs { get; set; } = 35;
    public bool ForceUnknownNextOrderOutcome { get; set; }
    public bool ForceSlowOrderResponse { get; set; }

    public SimulatedTradingService(int watchlistSize = 500, int historySize = 500, int candleCount = 200, int seed = DeterministicMarketGenerator.DefaultSeed)
    {
        _rng = new Random(seed + 100);
        var now = new DateTimeOffset(2026, 11, 30, 14, 30, 0, TimeSpan.Zero);
        _watchlist = DeterministicMarketGenerator.GenerateWatchlist(watchlistSize, seed).ToArray();
        _positions = DeterministicMarketGenerator.GeneratePositions(_watchlist, seed).ToList();
        _orders = DeterministicMarketGenerator.GenerateOrders(_watchlist, seed).ToList();
        _history = DeterministicMarketGenerator.GenerateTradeHistory(historySize, seed);

        decimal unrealized = _positions.Sum(p => p.UnrealizedPnL);
        decimal realized = _positions.Sum(p => p.RealizedPnL);
        _account = new AccountSummary(
            AccountId: "SWING-SIM-001",
            Currency: "USD",
            Mode: AccountMode.Paper,
            Equity: Math.Round(125_000.00m + unrealized + realized, 2),
            BuyingPower: 84_250.00m,
            Cash: 62_140.50m,
            MarginUsed: 20_859.50m,
            UnrealizedPnL: Math.Round(unrealized, 2),
            RealizedPnL: Math.Round(realized, 2),
            Connection: ConnectionStatus.Connected,
            LastUpdatedUtc: now);

        for (int i = 0; i < Math.Min(10, _watchlist.Length); i++)
        {
            var q = _watchlist[i];
            decimal baseP = q.PreviousClose ?? 100m;
            _candlesBySymbol[q.Symbol] = DeterministicMarketGenerator.GenerateCandles(q.Symbol, candleCount, baseP, q.PriceDecimals, seed).ToList();
        }

        AddActivity("System", "Info", "Simulated trading service initialized (Paper mode).", now);
        AddActivity("Broker", "Info", "Broker feed connected (SWING-SIM-001).", now.AddSeconds(1));
    }

    public TradingStateSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new TradingStateSnapshot(
                _account,
                [.. _watchlist],
                [.. _positions],
                [.. _orders],
                _history,
                [.. _activities]);
        }
    }

    public ImmutableArray<OhlcvCandle> GetCandles(string symbol, int count = 200)
    {
        lock (_gate)
        {
            if (!_candlesBySymbol.TryGetValue(symbol, out var list))
            {
                var q = _watchlist.FirstOrDefault(x => x.Symbol == symbol);
                decimal baseP = q?.PreviousClose ?? 150m;
                int dec = q?.PriceDecimals ?? 2;
                list = DeterministicMarketGenerator.GenerateCandles(symbol, count, baseP, dec).ToList();
                _candlesBySymbol[symbol] = list;
            }
            return [.. list];
        }
    }

    public ChannelReader<SimulationEvent> Subscribe(int boundedCapacity = 512)
    {
        var ch = Channel.CreateBounded<SimulationEvent>(new BoundedChannelOptions(boundedCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        lock (_gate)
        {
            _subscribers.Add(ch);
        }
        return ch.Reader;
    }

    public void Unsubscribe(ChannelReader<SimulationEvent> reader)
    {
        lock (_gate)
        {
            _subscribers.RemoveAll(c => ReferenceEquals(c.Reader, reader));
        }
    }

    public DualChannelSubscription SubscribeDual(int quoteCapacity = 64)
    {
        var sub = new DualChannelSubscription(quoteCapacity);
        lock (_gate)
        {
            _dualSubscribers.Add(sub);
        }
        return sub;
    }

    public void Unsubscribe(DualChannelSubscription subscription)
    {
        lock (_gate)
        {
            _dualSubscribers.Remove(subscription);
        }
        subscription.QuoteChannel.Writer.TryComplete();
        subscription.ControlChannel.Writer.TryComplete();
    }

    public SimulationProducerStats GetProducerStats() => new(
        GeneratedQuoteBatches: Interlocked.Read(ref _generatedQuoteBatches),
        GeneratedQuoteUpdates: Interlocked.Read(ref _generatedQuoteUpdates),
        GeneratedControlEvents: Interlocked.Read(ref _generatedControlEvents),
        EmittedNewCandles: Interlocked.Read(ref _emittedNewCandles));

    public void StartStreaming(int updatesPerSecond)
    {
        lock (_gate)
        {
            _updatesPerSecond = Math.Max(0, updatesPerSecond);
            if (_running)
                return;
            _running = true;
            _loopCts = new CancellationTokenSource();
            _loopTask = Task.Run(() => RunStreamLoopAsync(_loopCts.Token));
        }
    }

    public void SetUpdateRate(int updatesPerSecond)
    {
        lock (_gate)
        {
            _updatesPerSecond = Math.Max(0, updatesPerSecond);
        }
    }

    public void SetConnectionStatus(ConnectionStatus status, string reason)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        AccountSummary acc;
        ActivityEntry act;
        lock (_gate)
        {
            _account = _account with { Connection = status, LastUpdatedUtc = now };
            acc = _account;
            act = AddActivity("Broker", status == ConnectionStatus.Connected ? "Info" : "Warn", reason, now);
        }
        Publish(new ConnectionChangedEvent(now, status, reason));
        Publish(new AccountUpdatedEvent(now, acc));
        Publish(new ActivityLoggedEvent(now, act));
    }

    public void SimulatePositionClosedElsewhere(string symbol)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<Position> posSnapshot;
        ActivityEntry act;
        lock (_gate)
        {
            _positions.RemoveAll(p => p.Symbol == symbol);
            posSnapshot = [.. _positions];
            act = AddActivity("Position", "Warn", $"Position for {symbol} closed externally.", now);
        }
        Publish(new PositionsUpdatedEvent(now, posSnapshot));
        Publish(new ActivityLoggedEvent(now, act));
    }

    public async Task<OrderSubmissionResult> SubmitOrderAsync(OrderRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.ClientOrderId))
            return new OrderSubmissionResult(false, OrderStatus.Rejected, null, "ClientOrderId is required.");

        if (_idempotencyCache.TryGetValue(request.ClientOrderId, out var existing))
            return existing with { Message = $"Duplicate request ignored ({existing.OrderId})" };

        if (request.Quantity <= 0m)
            return new OrderSubmissionResult(false, OrderStatus.Rejected, null, "Quantity must be positive.");

        if (request.Type != OrderType.Market && (!request.Price.HasValue || request.Price.Value <= 0m))
            return new OrderSubmissionResult(false, OrderStatus.Rejected, null, "Limit/Stop price must be positive.");

        int delay = ForceSlowOrderResponse ? 1500 : SimulatedOrderLatencyMs;
        if (delay > 0)
            await Task.Delay(delay, ct);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrderSubmissionResult result;
        List<OrderRecord> ordersSnapshot;
        ActivityEntry act;

        lock (_gate)
        {
            if (_account.Connection == ConnectionStatus.Disconnected)
            {
                result = new OrderSubmissionResult(false, OrderStatus.Rejected, null, "Cannot submit order while disconnected.");
                return result;
            }

            string orderId = $"ORD-{Interlocked.Increment(ref _orderSeq)}";
            OrderStatus status = ForceUnknownNextOrderOutcome
                ? OrderStatus.Unknown
                : (request.Type == OrderType.Market ? OrderStatus.Filled : OrderStatus.Pending);

            if (ForceUnknownNextOrderOutcome)
                ForceUnknownNextOrderOutcome = false;

            string reason = status switch
            {
                OrderStatus.Unknown => "Broker ack timeout; order outcome unknown.",
                OrderStatus.Filled => "Simulated market fill complete.",
                _ => "Accepted by simulated broker."
            };

            var record = new OrderRecord(
                OrderId: orderId,
                ClientOrderId: request.ClientOrderId,
                Symbol: request.Symbol,
                Side: request.Side,
                Type: request.Type,
                Quantity: request.Quantity,
                FilledQuantity: status == OrderStatus.Filled ? request.Quantity : 0m,
                LimitPrice: request.Type == OrderType.Limit ? request.Price : null,
                StopPrice: request.Type == OrderType.Stop ? request.Price : null,
                StopLossPrice: request.StopLoss,
                TakeProfitPrice: request.TakeProfit,
                StrategyName: request.StrategyName,
                Status: status,
                StatusReason: reason,
                CreatedUtc: now,
                UpdatedUtc: now);

            _orders.Insert(0, record);
            ordersSnapshot = [.. _orders];
            act = AddActivity("Order", status == OrderStatus.Unknown ? "Warn" : "Info",
                $"{orderId}: {request.Side} {request.Quantity} {request.Symbol} ({status})", now);

            result = new OrderSubmissionResult(status != OrderStatus.Rejected, status, orderId, reason);
            _idempotencyCache[request.ClientOrderId] = result;
        }

        Publish(new OrdersUpdatedEvent(now, ordersSnapshot));
        Publish(new ActivityLoggedEvent(now, act));
        return result;
    }

    public void StepDeterministicTick(int quoteCountPerStep = 1)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var updatedQuotes = new List<InstrumentQuote>(quoteCountPerStep);
        AccountSummary acc;
        List<Position> posSnapshot;
        CandleTickEvent? candleEvent = null;

        lock (_gate)
        {
            if (_account.Connection == ConnectionStatus.Disconnected)
                return;

            for (int k = 0; k < quoteCountPerStep; k++)
            {
                int idx = _rng.Next(0, _watchlist.Length);
                var q = _watchlist[idx];
                if (!q.LastPrice.HasValue || q.IsStale)
                    continue;

                decimal pctMove = (decimal)((_rng.NextDouble() - 0.5) * 0.004);
                decimal next = Math.Round(Math.Max(0.01m, q.LastPrice.Value * (1m + pctMove)), q.PriceDecimals);
                decimal spread = Math.Round(Math.Max(0.0001m, next * 0.0005m), q.PriceDecimals);
                var updated = q with
                {
                    LastPrice = next,
                    Bid = next - spread,
                    Ask = next + spread,
                    Volume = q.Volume + _rng.Next(10, 500),
                    UpdatedUtc = now
                };
                _watchlist[idx] = updated;
                updatedQuotes.Add(updated);

                for (int p = 0; p < _positions.Count; p++)
                {
                    if (_positions[p].Symbol == updated.Symbol)
                    {
                        _positions[p] = _positions[p] with { CurrentPrice = next };
                    }
                }

                if (_candlesBySymbol.TryGetValue(updated.Symbol, out var candles) && candles.Count > 0)
                {
                    int lastIdx = candles.Count - 1;
                    var lastC = candles[lastIdx];
                    bool isNewCandle = _tickSeq > 0 && _tickSeq % 100 == 0;
                    OhlcvCandle updatedC;
                    if (isNewCandle)
                    {
                        decimal open = lastC.Close;
                        updatedC = new OhlcvCandle(
                            TimestampUtc: lastC.TimestampUtc.AddHours(1),
                            Open: open,
                            High: Math.Max(open, next),
                            Low: Math.Min(open, next),
                            Close: next,
                            Volume: _rng.Next(150, 1500),
                            IsMissing: false);
                        candles.Add(updatedC);
                        Interlocked.Increment(ref _emittedNewCandles);
                        candleEvent = new CandleTickEvent(now, updated.Symbol, updatedC, true);
                    }
                    else
                    {
                        updatedC = lastC with
                        {
                            High = Math.Max(lastC.High, next),
                            Low = Math.Min(lastC.Low, next),
                            Close = next,
                            Volume = lastC.Volume + _rng.Next(50, 900)
                        };
                        candles[lastIdx] = updatedC;
                        if (_tickSeq % 25 == 0)
                        {
                            candleEvent = new CandleTickEvent(now, updated.Symbol, updatedC, false);
                        }
                    }
                }
            }

            decimal unrealized = _positions.Sum(p => p.UnrealizedPnL);
            _account = _account with
            {
                UnrealizedPnL = Math.Round(unrealized, 2),
                Equity = Math.Round(125_000.00m + unrealized + _account.RealizedPnL, 2),
                LastUpdatedUtc = now
            };
            acc = _account;
            posSnapshot = [.. _positions];
            _tickSeq++;
        }

        if (updatedQuotes.Count > 0)
            Publish(new MarketTicksBatchEvent(now, updatedQuotes, _tickSeq));
        if (candleEvent is not null)
            Publish(candleEvent);
        if (_tickSeq % 5 == 0)
        {
            Publish(new PositionsUpdatedEvent(now, posSnapshot));
            Publish(new AccountUpdatedEvent(now, acc));
        }
    }

    private async Task RunStreamLoopAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
            long lastTs = System.Diagnostics.Stopwatch.GetTimestamp();
            double pendingUpdates = 0.0;

            while (await timer.WaitForNextTickAsync(ct))
            {
                long nowTs = System.Diagnostics.Stopwatch.GetTimestamp();
                double dtSec = (nowTs - lastTs) / (double)System.Diagnostics.Stopwatch.Frequency;
                lastTs = nowTs;

                int rate;
                lock (_gate) rate = _updatesPerSecond;

                if (rate <= 0)
                {
                    pendingUpdates = 0.0;
                    continue;
                }

                pendingUpdates += dtSec * rate;
                int batchSize = (int)Math.Floor(pendingUpdates);
                if (batchSize <= 0)
                    continue;

                pendingUpdates -= batchSize;
                // Cap huge catchup bursts cleanly to keep pacing responsive
                if (batchSize > Math.Max(200, rate / 4))
                    batchSize = Math.Max(200, rate / 4);

                StepDeterministicTick(batchSize);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private ActivityEntry AddActivity(string category, string severity, string message, DateTimeOffset ts)
    {
        var entry = new ActivityEntry(Interlocked.Increment(ref _activitySeq), ts, category, severity, message);
        _activities.Insert(0, entry);
        if (_activities.Count > 500)
            _activities.RemoveAt(_activities.Count - 1);
        return entry;
    }

    private void Publish(SimulationEvent ev)
    {
        if (ev is MarketTicksBatchEvent quoteBatch)
        {
            Interlocked.Increment(ref _generatedQuoteBatches);
            Interlocked.Add(ref _generatedQuoteUpdates, quoteBatch.UpdatedQuotes.Count);
        }
        else
        {
            Interlocked.Increment(ref _generatedControlEvents);
        }

        List<Channel<SimulationEvent>> targets;
        List<DualChannelSubscription> dualTargets;
        lock (_gate)
        {
            targets = [.. _subscribers];
            dualTargets = [.. _dualSubscribers];
        }

        foreach (var ch in targets)
        {
            ch.Writer.TryWrite(ev);
        }

        foreach (var sub in dualTargets)
        {
            if (ev is MarketTicksBatchEvent qb)
            {
                sub.QuoteChannel.Writer.TryWrite(qb);
            }
            else
            {
                sub.IncrementControlPublished();
                sub.ControlChannel.Writer.TryWrite(ev);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            _running = false;
            cts = _loopCts;
            loop = _loopTask;
            _loopCts = null;
            _loopTask = null;
            foreach (var ch in _subscribers)
                ch.Writer.TryComplete();
            _subscribers.Clear();
            foreach (var sub in _dualSubscribers)
            {
                sub.QuoteChannel.Writer.TryComplete();
                sub.ControlChannel.Writer.TryComplete();
            }
            _dualSubscribers.Clear();
        }

        if (cts is not null)
        {
            await cts.CancelAsync();
            if (loop is not null)
            {
                try { await loop; } catch (OperationCanceledException) { }
            }
            cts.Dispose();
        }
    }
}
