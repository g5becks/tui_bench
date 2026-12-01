using Benchmarks.Common.Models;

namespace Benchmarks.Common.MathUtils;

public static class TechnicalIndicators
{
    public static decimal?[] CalculateSma(IReadOnlyList<OhlcvCandle> candles, int period)
    {
        var result = new decimal?[candles.Count];
        if (period <= 0 || candles.Count == 0)
            return result;

        decimal sum = 0m;
        int validCount = 0;
        var window = new Queue<decimal>(period);

        for (int i = 0; i < candles.Count; i++)
        {
            var c = candles[i];
            if (c.IsMissing)
            {
                result[i] = null;
                continue;
            }

            window.Enqueue(c.Close);
            sum += c.Close;
            validCount++;

            if (window.Count > period)
            {
                sum -= window.Dequeue();
            }

            if (window.Count == period)
            {
                result[i] = Math.Round(sum / period, 4);
            }
        }

        return result;
    }

    public static decimal?[] CalculateRsi(IReadOnlyList<OhlcvCandle> candles, int period = 14)
    {
        var result = new decimal?[candles.Count];
        if (period <= 0 || candles.Count <= period)
            return result;

        decimal gainSum = 0m;
        decimal lossSum = 0m;
        decimal? prevClose = null;
        int samples = 0;
        decimal avgGain = 0m;
        decimal avgLoss = 0m;
        bool initialized = false;

        for (int i = 0; i < candles.Count; i++)
        {
            var c = candles[i];
            if (c.IsMissing)
            {
                result[i] = null;
                continue;
            }

            if (prevClose is null)
            {
                prevClose = c.Close;
                continue;
            }

            decimal delta = c.Close - prevClose.Value;
            prevClose = c.Close;
            decimal gain = delta > 0m ? delta : 0m;
            decimal loss = delta < 0m ? -delta : 0m;

            if (!initialized)
            {
                gainSum += gain;
                lossSum += loss;
                samples++;
                if (samples == period)
                {
                    avgGain = gainSum / period;
                    avgLoss = lossSum / period;
                    initialized = true;
                    result[i] = ComputeRsiValue(avgGain, avgLoss);
                }
            }
            else
            {
                avgGain = ((avgGain * (period - 1)) + gain) / period;
                avgLoss = ((avgLoss * (period - 1)) + loss) / period;
                result[i] = ComputeRsiValue(avgGain, avgLoss);
            }
        }

        return result;
    }

    private static decimal ComputeRsiValue(decimal avgGain, decimal avgLoss)
    {
        if (avgLoss == 0m)
            return avgGain == 0m ? 50m : 100m;
        decimal rs = avgGain / avgLoss;
        return Math.Round(100m - (100m / (1m + rs)), 2);
    }
}
