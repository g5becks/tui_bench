using Benchmarks.Common.MathUtils;
using Benchmarks.Common.Models;

namespace Benchmarks.Common.Charting;

public sealed record ChartCandleLayout(
    int CandleIndex,
    OhlcvCandle Candle,
    double XCenterNorm,
    double BodyTopNorm,
    double BodyBottomNorm,
    double WickTopNorm,
    double WickBottomNorm,
    double VolumeNorm,
    double? Sma20Norm,
    double? Rsi14Norm,
    bool IsBullish);

public sealed record ChartViewportSnapshot(
    string Symbol,
    int StartIndex,
    int VisibleCount,
    int TotalCandles,
    decimal MinPrice,
    decimal MaxPrice,
    decimal MaxVolume,
    IReadOnlyList<ChartCandleLayout> Candles,
    double? EntryLineNorm,
    double? StopLossLineNorm,
    double? TakeProfitLineNorm,
    int? CrosshairIndex,
    OhlcvCandle? CrosshairCandle,
    decimal? CrosshairSma20,
    decimal? CrosshairRsi14);

/// <summary>
/// Framework-independent financial chart viewport engine.
/// Slices only the visible candle range (so 100,000-candle datasets render in O(visibleBars))
/// and outputs normalized [0..1] coordinates usable by Braille, half-block, or native Canvas renderers.
/// </summary>
public static class ChartViewportEngine
{
    public static ChartViewportSnapshot ComputeViewport(
        string symbol,
        IReadOnlyList<OhlcvCandle> allCandles,
        decimal?[] sma20,
        decimal?[] rsi14,
        int startIndex,
        int visibleCount,
        int? crosshairOffset = null,
        decimal? entryPrice = null,
        decimal? stopLossPrice = null,
        decimal? takeProfitPrice = null)
        => ComputeViewport(
            symbol,
            allCandles,
            (IReadOnlyList<decimal?>)sma20,
            (IReadOnlyList<decimal?>)rsi14,
            startIndex,
            visibleCount,
            crosshairOffset,
            entryPrice,
            stopLossPrice,
            takeProfitPrice);

    public static ChartViewportSnapshot ComputeViewport(
        string symbol,
        IReadOnlyList<OhlcvCandle> allCandles,
        IReadOnlyList<decimal?> sma20,
        IReadOnlyList<decimal?> rsi14,
        int startIndex,
        int visibleCount,
        int? crosshairOffset = null,
        decimal? entryPrice = null,
        decimal? stopLossPrice = null,
        decimal? takeProfitPrice = null)
    {
        if (allCandles.Count == 0 || visibleCount <= 0)
        {
            return new ChartViewportSnapshot(symbol, 0, 0, allCandles.Count, 0m, 1m, 1m, [], null, null, null, null, null, null, null);
        }

        int count = Math.Min(visibleCount, allCandles.Count);
        int start = Math.Clamp(startIndex, 0, Math.Max(0, allCandles.Count - count));
        int end = start + count;

        decimal minP = decimal.MaxValue;
        decimal maxP = decimal.MinValue;
        decimal maxV = 1m;

        for (int i = start; i < end; i++)
        {
            var c = allCandles[i];
            if (c.IsMissing) continue;
            if (c.Low < minP) minP = c.Low;
            if (c.High > maxP) maxP = c.High;
            if (c.Volume > maxV) maxV = c.Volume;
            if (i < sma20.Count && sma20[i].HasValue)
            {
                if (sma20[i]!.Value < minP) minP = sma20[i]!.Value;
                if (sma20[i]!.Value > maxP) maxP = sma20[i]!.Value;
            }
        }

        if (minP == decimal.MaxValue || maxP <= minP)
        {
            minP = 95m;
            maxP = 105m;
        }

        // Expand slightly for padding
        decimal pad = (maxP - minP) * 0.05m;
        if (pad <= 0m) pad = 1m;
        minP -= pad;
        maxP += pad;
        decimal range = maxP - minP;

        double NormPrice(decimal p) => Math.Clamp((double)((maxP - p) / range), 0.0, 1.0);

        var items = new List<ChartCandleLayout>(count);
        for (int i = start; i < end; i++)
        {
            var c = allCandles[i];
            double xNorm = count == 1 ? 0.5 : (i - start + 0.5) / count;
            if (c.IsMissing)
            {
                items.Add(new ChartCandleLayout(i, c, xNorm, 0.5, 0.5, 0.5, 0.5, 0.0, null, null, true));
                continue;
            }

            decimal bodyTop = Math.Max(c.Open, c.Close);
            decimal bodyBot = Math.Min(c.Open, c.Close);
            double? smaNorm = (i < sma20.Count && sma20[i].HasValue) ? NormPrice(sma20[i]!.Value) : null;
            double? rsiNorm = (i < rsi14.Count && rsi14[i].HasValue) ? Math.Clamp((double)(100m - rsi14[i]!.Value) / 100.0, 0.0, 1.0) : null;

            items.Add(new ChartCandleLayout(
                CandleIndex: i,
                Candle: c,
                XCenterNorm: xNorm,
                BodyTopNorm: NormPrice(bodyTop),
                BodyBottomNorm: NormPrice(bodyBot),
                WickTopNorm: NormPrice(c.High),
                WickBottomNorm: NormPrice(c.Low),
                VolumeNorm: Math.Clamp((double)(c.Volume / maxV), 0.0, 1.0),
                Sma20Norm: smaNorm,
                Rsi14Norm: rsiNorm,
                IsBullish: c.Close >= c.Open));
        }

        int? chIdx = null;
        OhlcvCandle? chCandle = null;
        decimal? chSma = null;
        decimal? chRsi = null;
        if (crosshairOffset.HasValue && count > 0)
        {
            int local = Math.Clamp(crosshairOffset.Value, 0, count - 1);
            chIdx = start + local;
            chCandle = allCandles[chIdx.Value];
            chSma = chIdx.Value < sma20.Count ? sma20[chIdx.Value] : null;
            chRsi = chIdx.Value < rsi14.Count ? rsi14[chIdx.Value] : null;
        }

        double? MaybeLine(decimal? price)
        {
            if (!price.HasValue) return null;
            if (price.Value < minP || price.Value > maxP) return null;
            return NormPrice(price.Value);
        }

        return new ChartViewportSnapshot(
            Symbol: symbol,
            StartIndex: start,
            VisibleCount: count,
            TotalCandles: allCandles.Count,
            MinPrice: Math.Round(minP, 4),
            MaxPrice: Math.Round(maxP, 4),
            MaxVolume: maxV,
            Candles: items,
            EntryLineNorm: MaybeLine(entryPrice),
            StopLossLineNorm: MaybeLine(stopLossPrice),
            TakeProfitLineNorm: MaybeLine(takeProfitPrice),
            CrosshairIndex: chIdx,
            CrosshairCandle: chCandle,
            CrosshairSma20: chSma,
            CrosshairRsi14: chRsi);
    }

    /// <summary>
    /// Renders a compact ASCII/Unicode block/Braille-style candle chart into a string grid
    /// when a framework does not expose a native pixel canvas, or as a shared verification helper.
    /// </summary>
    public static string[] RenderUnicodeCandlestickLines(ChartViewportSnapshot snap, int width, int height)
    {
        if (width < 12 || height < 6 || snap.Candles.Count == 0)
            return ["(viewport too small)"];

        int priceCols = Math.Max(8, width - 9);
        int priceRows = Math.Max(3, (int)Math.Floor(height * 0.65));
        int volRows = Math.Max(1, height - priceRows - 2);

        var buf = new char[height, width];
        for (int r = 0; r < height; r++)
            for (int c = 0; c < width; c++)
                buf[r, c] = ' ';

        int n = snap.Candles.Count;
        for (int col = 0; col < priceCols; col++)
        {
            int idx = Math.Min(n - 1, (int)((col + 0.5) * n / priceCols));
            var bar = snap.Candles[idx];
            if (bar.Candle.IsMissing) continue;

            int wt = Math.Clamp((int)Math.Round(bar.WickTopNorm * (priceRows - 1)), 0, priceRows - 1);
            int wb = Math.Clamp((int)Math.Round(bar.WickBottomNorm * (priceRows - 1)), 0, priceRows - 1);
            int bt = Math.Clamp((int)Math.Round(bar.BodyTopNorm * (priceRows - 1)), 0, priceRows - 1);
            int bb = Math.Clamp((int)Math.Round(bar.BodyBottomNorm * (priceRows - 1)), 0, priceRows - 1);

            for (int r = wt; r <= wb; r++)
                buf[r, col] = '│';
            for (int r = bt; r <= bb; r++)
                buf[r, col] = bar.IsBullish ? '┃' : '█';

            if (bar.Sma20Norm.HasValue)
            {
                int sr = Math.Clamp((int)Math.Round(bar.Sma20Norm.Value * (priceRows - 1)), 0, priceRows - 1);
                if (buf[sr, col] == ' ') buf[sr, col] = '·';
            }

            int vHeight = (int)Math.Round(bar.VolumeNorm * volRows);
            for (int vr = 0; vr < vHeight; vr++)
            {
                int row = priceRows + 1 + (volRows - 1 - vr);
                if (row < height - 1) buf[row, col] = '▄';
            }
        }

        // Price axis labels on the right
        for (int r = 0; r < priceRows; r += Math.Max(1, priceRows / 3))
        {
            decimal p = snap.MaxPrice - (snap.MaxPrice - snap.MinPrice) * r / Math.Max(1, priceRows - 1);
            string lbl = $" {p,7:F2}";
            for (int k = 0; k < lbl.Length && priceCols + k < width; k++)
                buf[r, priceCols + k] = lbl[k];
        }

        // Separator & axis footer
        for (int c = 0; c < priceCols; c++) buf[priceRows, c] = '─';
        string footer = $"{snap.Symbol} [{snap.StartIndex}..{snap.StartIndex + snap.VisibleCount - 1}/{snap.TotalCandles}]";
        if (snap.CrosshairCandle is { } ch)
            footer += $" O:{ch.Open:F2} H:{ch.High:F2} L:{ch.Low:F2} C:{ch.Close:F2}";
        for (int k = 0; k < footer.Length && k < width; k++)
            buf[height - 1, k] = footer[k];

        var lines = new string[height];
        for (int r = 0; r < height; r++)
        {
            var chars = new char[width];
            for (int c = 0; c < width; c++) chars[c] = buf[r, c];
            lines[r] = new string(chars);
        }
        return lines;
    }

    /// <summary>
    /// Phase C multi-panel chart renderer: Candlestick + SMA20 + Entry/SL/TP levels + Crosshair + Volume + RSI(14) sub-panel.
    /// </summary>
    public static string[] RenderMultiPanelChartLines(ChartViewportSnapshot snap, int width, int height)
    {
        if (width < 16 || height < 10 || snap.Candles.Count == 0)
            return RenderUnicodeCandlestickLines(snap, width, height);

        int priceCols = Math.Max(10, width - 10);
        int rsiRows = Math.Max(3, height / 5);
        int volRows = Math.Max(2, height / 6);
        int priceRows = Math.Max(4, height - rsiRows - volRows - 3);

        var buf = new char[height, width];
        for (int r = 0; r < height; r++)
            for (int c = 0; c < width; c++)
                buf[r, c] = ' ';

        void DrawHorizontalLevel(double? norm, char ch, string tag)
        {
            if (!norm.HasValue) return;
            int r = Math.Clamp((int)Math.Round(norm.Value * (priceRows - 1)), 0, priceRows - 1);
            for (int c = 0; c < priceCols; c++)
                if (buf[r, c] == ' ') buf[r, c] = ch;
            for (int k = 0; k < tag.Length && priceCols + k + 1 < width; k++)
                buf[r, priceCols + 1 + k] = tag[k];
        }

        DrawHorizontalLevel(snap.EntryLineNorm, '┄', "ENT");
        DrawHorizontalLevel(snap.StopLossLineNorm, '╌', "SL ");
        DrawHorizontalLevel(snap.TakeProfitLineNorm, '┈', "TP ");

        int n = snap.Candles.Count;
        int chCol = -1;
        for (int col = 0; col < priceCols; col++)
        {
            int idx = Math.Min(n - 1, (int)((col + 0.5) * n / priceCols));
            var bar = snap.Candles[idx];
            if (snap.CrosshairIndex == bar.CandleIndex) chCol = col;
            if (bar.Candle.IsMissing) continue;

            int wt = Math.Clamp((int)Math.Round(bar.WickTopNorm * (priceRows - 1)), 0, priceRows - 1);
            int wb = Math.Clamp((int)Math.Round(bar.WickBottomNorm * (priceRows - 1)), 0, priceRows - 1);
            int bt = Math.Clamp((int)Math.Round(bar.BodyTopNorm * (priceRows - 1)), 0, priceRows - 1);
            int bb = Math.Clamp((int)Math.Round(bar.BodyBottomNorm * (priceRows - 1)), 0, priceRows - 1);

            for (int r = wt; r <= wb; r++) buf[r, col] = '│';
            for (int r = bt; r <= bb; r++) buf[r, col] = bar.IsBullish ? '┃' : '█';

            if (bar.Sma20Norm.HasValue)
            {
                int sr = Math.Clamp((int)Math.Round(bar.Sma20Norm.Value * (priceRows - 1)), 0, priceRows - 1);
                if (buf[sr, col] == ' ' || buf[sr, col] == '┄') buf[sr, col] = '·';
            }

            int volTopRow = priceRows + 1;
            int vHeight = (int)Math.Round(bar.VolumeNorm * volRows);
            for (int vr = 0; vr < vHeight; vr++)
            {
                int row = volTopRow + (volRows - 1 - vr);
                if (row < height) buf[row, col] = '▄';
            }

            int rsiSepRow = priceRows + 1 + volRows;
            int rsiStartRow = rsiSepRow + 1;
            if (bar.Rsi14Norm.HasValue && rsiStartRow + rsiRows < height)
            {
                int rr = rsiStartRow + Math.Clamp((int)Math.Round(bar.Rsi14Norm.Value * (rsiRows - 1)), 0, rsiRows - 1);
                buf[rr, col] = '•';
            }
        }

        if (chCol >= 0)
        {
            for (int r = 0; r < priceRows; r++)
                if (buf[r, chCol] == ' ') buf[r, chCol] = '┊';
        }

        for (int r = 0; r < priceRows; r += Math.Max(1, priceRows / 3))
        {
            decimal p = snap.MaxPrice - (snap.MaxPrice - snap.MinPrice) * r / Math.Max(1, priceRows - 1);
            string lbl = $" {p,8:F2}";
            if (buf[r, priceCols] == ' ')
                for (int k = 0; k < lbl.Length && priceCols + k < width; k++)
                    buf[r, priceCols + k] = lbl[k];
        }

        for (int c = 0; c < priceCols; c++) buf[priceRows, c] = '─';
        string volLbl = " VOL";
        for (int k = 0; k < volLbl.Length && priceCols + k < width; k++) buf[priceRows + 1, priceCols + k] = volLbl[k];

        int rsiSep = priceRows + 1 + volRows;
        if (rsiSep < height - 1)
        {
            for (int c = 0; c < priceCols; c++) buf[rsiSep, c] = '─';
            string rsiLbl = " RSI14";
            for (int k = 0; k < rsiLbl.Length && priceCols + k < width; k++) buf[rsiSep, priceCols + k] = rsiLbl[k];
        }

        string footer = $"{snap.Symbol} [{snap.StartIndex}..{snap.StartIndex + snap.VisibleCount - 1}/{snap.TotalCandles}]";
        if (snap.CrosshairCandle is { } ch)
            footer += $" O:{ch.Open:F2} H:{ch.High:F2} L:{ch.Low:F2} C:{ch.Close:F2}";
        if (snap.CrosshairRsi14 is { } rVal)
            footer += $" RSI:{rVal:F1}";
        for (int k = 0; k < footer.Length && k < width; k++)
            buf[height - 1, k] = footer[k];

        var lines = new string[height];
        for (int r = 0; r < height; r++)
        {
            var chars = new char[width];
            for (int c = 0; c < width; c++) chars[c] = buf[r, c];
            lines[r] = new string(chars);
        }
        return lines;
    }

    public readonly record struct ChartCell(char Glyph, byte R, byte G, byte B);

    /// <summary>
    /// Renders spaced half-block truecolor OHLC candlesticks (2 cols/candle, 2 vertical sub-cells/row),
    /// SMA20, Entry/SL/TP levels, crosshair, colored volume bars, and RSI(14) sub-panel.
    /// </summary>
    public static ChartCell[,] RenderColorMultiPanelChart(ChartViewportSnapshot snap, int width, int height)
    {
        var grid = new ChartCell[height, width];
        for (int r = 0; r < height; r++)
            for (int c = 0; c < width; c++)
                grid[r, c] = new ChartCell(' ', 200, 205, 212);

        if (width < 16 || height < 10 || snap.Candles.Count == 0)
        {
            string msg = "(viewport too small)";
            for (int k = 0; k < msg.Length && k < width; k++) grid[0, k] = new ChartCell(msg[k], 180, 180, 180);
            return grid;
        }

        int priceCols = Math.Max(10, width - 10);
        int rsiRows = Math.Max(3, height / 5);
        int volRows = Math.Max(2, height / 6);
        int priceRows = Math.Max(4, height - rsiRows - volRows - 3);
        int halfRows = priceRows * 2;

        void DrawLevel(double? norm, char ch, string tag, byte rCol, byte gCol, byte bCol)
        {
            if (!norm.HasValue) return;
            int r = Math.Clamp((int)Math.Round(norm.Value * (priceRows - 1)), 0, priceRows - 1);
            for (int c = 0; c < priceCols; c += 2)
                grid[r, c] = new ChartCell(ch, rCol, gCol, bCol);
            for (int k = 0; k < tag.Length && priceCols + k + 1 < width; k++)
                grid[r, priceCols + 1 + k] = new ChartCell(tag[k], rCol, gCol, bCol);
        }

        DrawLevel(snap.EntryLineNorm, '┄', "ENT", 96, 165, 250);
        DrawLevel(snap.StopLossLineNorm, '╌', "SL ", 248, 113, 113);
        DrawLevel(snap.TakeProfitLineNorm, '┈', "TP ", 74, 222, 128);

        // Space candles cleanly at 2 columns per candle (candle column + 1 space gap)
        int maxSlots = Math.Max(1, priceCols / 2);
        int n = snap.Candles.Count;
        int offset = Math.Max(0, n - maxSlots);
        int visibleSlots = Math.Min(n, maxSlots);

        int chCol = -1;
        for (int i = 0; i < visibleSlots; i++)
        {
            int col = i * 2;
            var bar = snap.Candles[offset + i];
            if (snap.CrosshairIndex == bar.CandleIndex) chCol = col;
            if (bar.Candle.IsMissing) continue;

            byte cr = bar.IsBullish ? (byte)34 : (byte)239;
            byte cg = bar.IsBullish ? (byte)197 : (byte)68;
            byte cb = bar.IsBullish ? (byte)94 : (byte)68;
            byte wr = bar.IsBullish ? (byte)22 : (byte)220;
            byte wg = bar.IsBullish ? (byte)163 : (byte)50;
            byte wb = bar.IsBullish ? (byte)74 : (byte)50;

            int wtHalf = Math.Clamp((int)Math.Round(bar.WickTopNorm * (halfRows - 1)), 0, halfRows - 1);
            int wbHalf = Math.Clamp((int)Math.Round(bar.WickBottomNorm * (halfRows - 1)), 0, halfRows - 1);
            int btHalf = Math.Clamp((int)Math.Round(bar.BodyTopNorm * (halfRows - 1)), 0, halfRows - 1);
            int bbHalf = Math.Clamp((int)Math.Round(bar.BodyBottomNorm * (halfRows - 1)), 0, halfRows - 1);
            if (bbHalf < btHalf) bbHalf = btHalf;

            for (int r = 0; r < priceRows; r++)
            {
                int top = r * 2;
                int bot = r * 2 + 1;
                bool topBody = top >= btHalf && top <= bbHalf;
                bool botBody = bot >= btHalf && bot <= bbHalf;
                bool topWick = top >= wtHalf && top <= wbHalf;
                bool botWick = bot >= wtHalf && bot <= wbHalf;

                if (topBody && botBody)
                    grid[r, col] = new ChartCell('█', cr, cg, cb);
                else if (topBody)
                    grid[r, col] = new ChartCell('▀', cr, cg, cb);
                else if (botBody)
                    grid[r, col] = new ChartCell('▄', cr, cg, cb);
                else if (topWick || botWick)
                    grid[r, col] = new ChartCell('│', wr, wg, wb);
            }

            if (bar.Sma20Norm.HasValue)
            {
                int sr = Math.Clamp((int)Math.Round(bar.Sma20Norm.Value * (priceRows - 1)), 0, priceRows - 1);
                if (grid[sr, col].Glyph == ' ')
                    grid[sr, col] = new ChartCell('·', 245, 158, 11);
                if (col + 1 < priceCols && grid[sr, col + 1].Glyph == ' ')
                    grid[sr, col + 1] = new ChartCell('─', 245, 158, 11);
            }

            int volTopRow = priceRows + 1;
            int vHeight = Math.Max(1, (int)Math.Round(bar.VolumeNorm * volRows));
            for (int vr = 0; vr < vHeight; vr++)
            {
                int row = volTopRow + (volRows - 1 - vr);
                if (row < height - 1)
                    grid[row, col] = new ChartCell('▄', wr, wg, wb);
            }

            int rsiSepRow = priceRows + 1 + volRows;
            int rsiStartRow = rsiSepRow + 1;
            if (bar.Rsi14Norm.HasValue && rsiStartRow + rsiRows < height)
            {
                int rr = rsiStartRow + Math.Clamp((int)Math.Round(bar.Rsi14Norm.Value * (rsiRows - 1)), 0, rsiRows - 1);
                grid[rr, col] = new ChartCell('•', 56, 189, 248);
                if (col + 1 < priceCols)
                    grid[rr, col + 1] = new ChartCell('─', 56, 189, 248);
            }
        }

        if (chCol >= 0)
        {
            for (int r = 0; r < priceRows; r++)
                if (grid[r, chCol].Glyph == ' ') grid[r, chCol] = new ChartCell('┊', 148, 163, 184);
        }

        for (int r = 0; r < priceRows; r += Math.Max(1, priceRows / 3))
        {
            decimal p = snap.MaxPrice - (snap.MaxPrice - snap.MinPrice) * r / Math.Max(1, priceRows - 1);
            string lbl = $" {p,8:F2}";
            if (grid[r, priceCols].Glyph == ' ')
                for (int k = 0; k < lbl.Length && priceCols + k < width; k++)
                    grid[r, priceCols + k] = new ChartCell(lbl[k], 148, 163, 184);
        }

        for (int c = 0; c < priceCols; c++) grid[priceRows, c] = new ChartCell('─', 71, 85, 105);
        string volLbl = " VOL";
        for (int k = 0; k < volLbl.Length && priceCols + k < width; k++)
            grid[priceRows + 1, priceCols + k] = new ChartCell(volLbl[k], 148, 163, 184);

        int rsiSep = priceRows + 1 + volRows;
        if (rsiSep < height - 1)
        {
            for (int c = 0; c < priceCols; c++) grid[rsiSep, c] = new ChartCell('─', 71, 85, 105);
            string rsiLbl = " RSI14";
            for (int k = 0; k < rsiLbl.Length && priceCols + k < width; k++)
                grid[rsiSep, priceCols + k] = new ChartCell(rsiLbl[k], 56, 189, 248);
        }

        string footer = $"{snap.Symbol} [{snap.StartIndex + offset}..{snap.StartIndex + offset + visibleSlots - 1}/{snap.TotalCandles}]";
        if (snap.CrosshairCandle is { } ch)
            footer += $" O:{ch.Open:F2} H:{ch.High:F2} L:{ch.Low:F2} C:{ch.Close:F2}";
        if (snap.CrosshairRsi14 is { } rVal)
            footer += $" RSI:{rVal:F1}";
        for (int k = 0; k < footer.Length && k < width; k++)
            grid[height - 1, k] = new ChartCell(footer[k], 226, 232, 240);

        return grid;
    }
}
