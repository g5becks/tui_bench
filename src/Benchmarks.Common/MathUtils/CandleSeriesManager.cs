using Benchmarks.Common.Models;

namespace Benchmarks.Common.MathUtils;

/// <summary>
/// Maintains an OHLCV candle series together with O(1) incremental SMA(20) and Wilder RSI(14) values.
/// Guarantees bit-for-bit equivalence with full <see cref="TechnicalIndicators"/> recomputation
/// across both forming-bar updates (isNewCandle = false) and new-bar opens (isNewCandle = true).
/// </summary>
public sealed class CandleSeriesManager
{
    public const int SmaPeriod = 20;
    public const int RsiPeriod = 14;

    private readonly List<OhlcvCandle> _candles;
    private readonly List<decimal?> _sma20;
    private readonly List<decimal?> _rsi14;

    // Committed indicator state covering indices [0 .. _candles.Count - 2]
    private readonly Queue<decimal> _smaWindow = new(SmaPeriod + 1);
    private decimal _smaSum;

    private decimal? _rsiPrevClose;
    private decimal _rsiGainSum;
    private decimal _rsiLossSum;
    private int _rsiSamples;
    private decimal _rsiAvgGain;
    private decimal _rsiAvgLoss;
    private bool _rsiInitialized;

    public CandleSeriesManager(IEnumerable<OhlcvCandle> initialCandles)
    {
        var list = initialCandles as List<OhlcvCandle> ?? [.. initialCandles];
        _candles = new List<OhlcvCandle>(list.Count + 16);
        _sma20 = new List<decimal?>(list.Count + 16);
        _rsi14 = new List<decimal?>(list.Count + 16);

        foreach (var candle in list)
        {
            ApplyTick(candle, isNewCandle: true);
        }
    }

    public IReadOnlyList<OhlcvCandle> Candles => _candles;
    public IReadOnlyList<decimal?> Sma20 => _sma20;
    public IReadOnlyList<decimal?> Rsi14 => _rsi14;
    public int Count => _candles.Count;

    public void ApplyTick(OhlcvCandle candle, bool isNewCandle)
    {
        if (_candles.Count == 0)
            isNewCandle = true;

        if (isNewCandle)
        {
            if (_candles.Count > 0)
            {
                CommitCandleToPrefix(_candles[^1]);
            }

            _candles.Add(candle);
            var (sma, rsi) = EvaluateFormingCandle(candle);
            _sma20.Add(sma);
            _rsi14.Add(rsi);
        }
        else
        {
            _candles[^1] = candle;
            var (sma, rsi) = EvaluateFormingCandle(candle);
            _sma20[^1] = sma;
            _rsi14[^1] = rsi;
        }
    }

    private void CommitCandleToPrefix(OhlcvCandle c)
    {
        if (c.IsMissing)
            return;

        // Advance SMA committed window
        _smaWindow.Enqueue(c.Close);
        _smaSum += c.Close;
        if (_smaWindow.Count > SmaPeriod)
            _smaSum -= _smaWindow.Dequeue();

        // Advance RSI committed state
        if (_rsiPrevClose is null)
        {
            _rsiPrevClose = c.Close;
            return;
        }

        decimal delta = c.Close - _rsiPrevClose.Value;
        _rsiPrevClose = c.Close;
        decimal gain = delta > 0m ? delta : 0m;
        decimal loss = delta < 0m ? -delta : 0m;

        if (!_rsiInitialized)
        {
            _rsiGainSum += gain;
            _rsiLossSum += loss;
            _rsiSamples++;
            if (_rsiSamples == RsiPeriod)
            {
                _rsiAvgGain = _rsiGainSum / RsiPeriod;
                _rsiAvgLoss = _rsiLossSum / RsiPeriod;
                _rsiInitialized = true;
            }
        }
        else
        {
            _rsiAvgGain = ((_rsiAvgGain * (RsiPeriod - 1)) + gain) / RsiPeriod;
            _rsiAvgLoss = ((_rsiAvgLoss * (RsiPeriod - 1)) + loss) / RsiPeriod;
        }
    }

    private (decimal? Sma20, decimal? Rsi14) EvaluateFormingCandle(OhlcvCandle c)
    {
        if (c.IsMissing)
            return (null, null);

        decimal? sma = null;
        int winCount = Math.Min(SmaPeriod, _smaWindow.Count + 1);
        if (winCount == SmaPeriod)
        {
            decimal evicted = _smaWindow.Count == SmaPeriod ? _smaWindow.Peek() : 0m;
            decimal sum = _smaSum + c.Close - evicted;
            sma = Math.Round(sum / SmaPeriod, 4);
        }

        decimal? rsi = null;
        if (_rsiPrevClose is not null)
        {
            decimal delta = c.Close - _rsiPrevClose.Value;
            decimal gain = delta > 0m ? delta : 0m;
            decimal loss = delta < 0m ? -delta : 0m;

            if (!_rsiInitialized)
            {
                if (_rsiSamples + 1 == RsiPeriod)
                {
                    decimal avgGain = (_rsiGainSum + gain) / RsiPeriod;
                    decimal avgLoss = (_rsiLossSum + loss) / RsiPeriod;
                    rsi = ComputeRsiValue(avgGain, avgLoss);
                }
            }
            else
            {
                decimal avgGain = ((_rsiAvgGain * (RsiPeriod - 1)) + gain) / RsiPeriod;
                decimal avgLoss = ((_rsiAvgLoss * (RsiPeriod - 1)) + loss) / RsiPeriod;
                rsi = ComputeRsiValue(avgGain, avgLoss);
            }
        }

        return (sma, rsi);
    }

    private static decimal ComputeRsiValue(decimal avgGain, decimal avgLoss)
    {
        if (avgLoss == 0m)
            return avgGain == 0m ? 50m : 100m;
        decimal rs = avgGain / avgLoss;
        return Math.Round(100m - (100m / (1m + rs)), 2);
    }
}
