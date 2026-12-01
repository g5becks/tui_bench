using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Benchmarks.Common.State;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PhaseCWorkspaceConfig))]
public sealed partial class WorkspaceJsonContext : JsonSerializerContext;

public sealed record PhaseCWorkspaceConfig(
    string Preset = "Default",
    bool ShowBottomPanel = true,
    double TopRatio = 0.65,
    int VisibleCandles = 48,
    string SelectedSymbol = "AAPL")
{
    public static PhaseCWorkspaceConfig LoadOrDefault(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new PhaseCWorkspaceConfig();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), WorkspaceJsonContext.Default.PhaseCWorkspaceConfig) ?? new PhaseCWorkspaceConfig();
        }
        catch
        {
            return new PhaseCWorkspaceConfig();
        }
    }

    public void Save(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(this, WorkspaceJsonContext.Default.PhaseCWorkspaceConfig));
    }
}

public static class FSharpIndicatorGenerator
{
    public static string GenerateScript(int targetLines)
    {
        targetLines = Math.Max(20, targetLines);
        var sb = new StringBuilder(targetLines * 48);
        string[] header =
        [
            "module SwingTrading.Indicators",
            "",
            "open System",
            "",
            "type Ohlcv = { Open: decimal; High: decimal; Low: decimal; Close: decimal; Volume: decimal }",
            "type Signal = Buy of entry: decimal * stop: decimal | Sell of reason: string | Hold",
            "",
            "let sma (period: int) (bars: Ohlcv[]) : decimal option[] =",
            "    bars |> Array.mapi (fun i _ ->",
            "        if i + 1 < period then None",
            "        else",
            "            let mutable sum = 0m",
            "            for k = i - period + 1 to i do sum <- sum + bars[k].Close",
            "            Some (Math.Round(sum / decimal period, 4)))",
            "",
            "let rsi (period: int) (bars: Ohlcv[]) : decimal option[] =",
            "    let out = Array.create bars.Length None",
            "    for i = period to bars.Length - 1 do",
            "        let mutable gains = 0m",
            "        let mutable losses = 0m",
            "        for k = i - period + 1 to i do",
            "            let diff = bars[k].Close - bars[k - 1].Close",
            "            if diff >= 0m then gains <- gains + diff else losses <- losses - diff",
            "        let rs = if losses = 0m then 100m else gains / losses",
            "        out[i] <- Some (Math.Round(100m - (100m / (1m + rs)), 2))",
            "    out",
            ""
        ];

        int count = 0;
        foreach (var line in header)
        {
            if (count >= targetLines) break;
            sb.AppendLine(line);
            count++;
        }

        int ruleIdx = 1;
        while (count < targetLines)
        {
            string[] block =
            [
                $"let evaluateRule{ruleIdx:D4} (bar: Ohlcv) (sma20: decimal option) (rsi14: decimal option) : Signal =",
                $"    match sma20, rsi14 with",
                $"    | Some m, Some r when bar.Close > m && r > 42m && r < 68m -> Buy (bar.Close, Math.Round(bar.Low * 0.985m, 2))",
                $"    | Some _, Some r when r >= 75m -> Sell \"RSI Overbought {ruleIdx}\"",
                $"    | _ -> Hold",
                ""
            ];
            foreach (var bl in block)
            {
                if (count >= targetLines) break;
                sb.AppendLine(bl);
                count++;
            }
            ruleIdx++;
        }
        return sb.ToString();
    }
}
