using System.Globalization;
using Benchmarks.Common.Models;

namespace Benchmarks.Common.State;

public enum WatchlistSortColumn
{
    Symbol,
    LastPrice,
    ChangePercent,
    Volume
}

public static class TradingWorkspaceLogic
{
    public static List<InstrumentQuote> FilterAndSortWatchlist(
        IReadOnlyList<InstrumentQuote> source,
        string? filterText,
        WatchlistSortColumn sortColumn,
        bool ascending)
    {
        IEnumerable<InstrumentQuote> query = source;
        if (!string.IsNullOrWhiteSpace(filterText))
        {
            string f = filterText.Trim();
            query = query.Where(q =>
                q.Symbol.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                q.Name.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        IOrderedEnumerable<InstrumentQuote> ordered = sortColumn switch
        {
            WatchlistSortColumn.LastPrice => ascending
                ? query.OrderBy(q => q.LastPrice ?? decimal.MinValue).ThenBy(q => q.Symbol, StringComparer.Ordinal)
                : query.OrderByDescending(q => q.LastPrice ?? decimal.MinValue).ThenBy(q => q.Symbol, StringComparer.Ordinal),
            WatchlistSortColumn.ChangePercent => ascending
                ? query.OrderBy(q => q.ChangePercent ?? decimal.MinValue).ThenBy(q => q.Symbol, StringComparer.Ordinal)
                : query.OrderByDescending(q => q.ChangePercent ?? decimal.MinValue).ThenBy(q => q.Symbol, StringComparer.Ordinal),
            WatchlistSortColumn.Volume => ascending
                ? query.OrderBy(q => q.Volume).ThenBy(q => q.Symbol, StringComparer.Ordinal)
                : query.OrderByDescending(q => q.Volume).ThenBy(q => q.Symbol, StringComparer.Ordinal),
            _ => ascending
                ? query.OrderBy(q => q.Symbol, StringComparer.Ordinal)
                : query.OrderByDescending(q => q.Symbol, StringComparer.Ordinal),
        };

        return ordered.ToList();
    }

    public static int FindSelectedIndex(IReadOnlyList<InstrumentQuote> rows, string? selectedSymbol)
    {
        if (rows.Count == 0 || string.IsNullOrEmpty(selectedSymbol))
            return rows.Count > 0 ? 0 : -1;

        for (int i = 0; i < rows.Count; i++)
        {
            if (string.Equals(rows[i].Symbol, selectedSymbol, StringComparison.Ordinal))
                return i;
        }
        return 0;
    }

    public static (bool IsValid, OrderRequest? Request, string? Error) ValidateOrderForm(
        string clientOrderId,
        string symbol,
        OrderSide side,
        OrderType type,
        string quantityText,
        string priceText,
        string stopLossText,
        string takeProfitText,
        string strategyName)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            return (false, null, "Symbol is required.");

        if (!TryParseExactDecimal(quantityText, out decimal qty) || qty <= 0m)
            return (false, null, "Quantity must be a positive decimal number.");

        decimal? price = null;
        if (type != OrderType.Market)
        {
            if (!TryParseExactDecimal(priceText, out decimal p) || p <= 0m)
                return (false, null, $"{type} order requires a positive limit/stop price.");
            price = p;
        }

        decimal? sl = null;
        if (!string.IsNullOrWhiteSpace(stopLossText))
        {
            if (!TryParseExactDecimal(stopLossText, out decimal parsedSl) || parsedSl <= 0m)
                return (false, null, "Stop-loss must be a positive decimal or blank.");
            sl = parsedSl;
        }

        decimal? tp = null;
        if (!string.IsNullOrWhiteSpace(takeProfitText))
        {
            if (!TryParseExactDecimal(takeProfitText, out decimal parsedTp) || parsedTp <= 0m)
                return (false, null, "Take-profit must be a positive decimal or blank.");
            tp = parsedTp;
        }

        if (string.IsNullOrWhiteSpace(strategyName))
            return (false, null, "Strategy name is required.");

        return (true, new OrderRequest(
            ClientOrderId: clientOrderId,
            Symbol: symbol.Trim().ToUpperInvariant(),
            Side: side,
            Type: type,
            Quantity: qty,
            Price: price,
            StopLoss: sl,
            TakeProfit: tp,
            StrategyName: strategyName.Trim()), null);
    }

    public static bool TryParseExactDecimal(string? text, out decimal value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0m;
            return false;
        }
        return decimal.TryParse(
            text.Trim(),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);
    }
}
