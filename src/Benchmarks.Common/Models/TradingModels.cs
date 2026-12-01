using System.Collections.Immutable;

namespace Benchmarks.Common.Models;

public enum AssetClass
{
    Equity,
    Etf,
    Forex,
    Crypto
}

public enum ConnectionStatus
{
    Connected,
    Reconnecting,
    Disconnected,
    Stale
}

public enum AccountMode
{
    Paper,
    SimulatedLive
}

public enum PositionSide
{
    Long,
    Short
}

public enum OrderSide
{
    Buy,
    Sell
}

public enum OrderType
{
    Market,
    Limit,
    Stop
}

public enum OrderStatus
{
    Pending,
    PartiallyFilled,
    Filled,
    Cancelled,
    Rejected,
    Unknown
}

public sealed record AccountSummary(
    string AccountId,
    string Currency,
    AccountMode Mode,
    decimal Equity,
    decimal BuyingPower,
    decimal Cash,
    decimal MarginUsed,
    decimal UnrealizedPnL,
    decimal RealizedPnL,
    ConnectionStatus Connection,
    DateTimeOffset LastUpdatedUtc);

public sealed record InstrumentQuote(
    string Symbol,
    string Name,
    AssetClass AssetClass,
    string QuoteCurrency,
    int PriceDecimals,
    int QuantityDecimals,
    decimal? LastPrice,
    decimal? PreviousClose,
    decimal? Bid,
    decimal? Ask,
    decimal Volume,
    bool IsStale,
    DateTimeOffset UpdatedUtc)
{
    public decimal? Change => LastPrice.HasValue && PreviousClose.HasValue
        ? LastPrice.Value - PreviousClose.Value
        : null;

    public decimal? ChangePercent => LastPrice.HasValue && PreviousClose.HasValue && PreviousClose.Value != 0m
        ? Math.Round((LastPrice.Value - PreviousClose.Value) / PreviousClose.Value * 100m, 2)
        : null;
}

public sealed record Position(
    string PositionId,
    string Symbol,
    PositionSide Side,
    decimal Quantity,
    string QuoteCurrency,
    decimal EntryPrice,
    decimal CurrentPrice,
    decimal? StopLossPrice,
    decimal? TakeProfitPrice,
    decimal RealizedPnL)
{
    public decimal UnrealizedPnL => Side == PositionSide.Long
        ? (CurrentPrice - EntryPrice) * Quantity
        : (EntryPrice - CurrentPrice) * Quantity;
}

public sealed record OrderRecord(
    string OrderId,
    string ClientOrderId,
    string Symbol,
    OrderSide Side,
    OrderType Type,
    decimal Quantity,
    decimal FilledQuantity,
    decimal? LimitPrice,
    decimal? StopPrice,
    decimal? StopLossPrice,
    decimal? TakeProfitPrice,
    string StrategyName,
    OrderStatus Status,
    string? StatusReason,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public sealed record TradeFill(
    string FillId,
    string OrderId,
    string Symbol,
    OrderSide Side,
    decimal Quantity,
    decimal FillPrice,
    decimal Fee,
    decimal RealizedPnL,
    DateTimeOffset ExecutedUtc);

public sealed record OhlcvCandle(
    DateTimeOffset TimestampUtc,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    bool IsMissing = false);

public sealed record OrderRequest(
    string ClientOrderId,
    string Symbol,
    OrderSide Side,
    OrderType Type,
    decimal Quantity,
    decimal? Price,
    decimal? StopLoss,
    decimal? TakeProfit,
    string StrategyName);

public sealed record OrderSubmissionResult(
    bool Accepted,
    OrderStatus Outcome,
    string? OrderId,
    string Message);

public sealed record ActivityEntry(
    long SequenceId,
    DateTimeOffset TimestampUtc,
    string Category,
    string Severity,
    string Message);
