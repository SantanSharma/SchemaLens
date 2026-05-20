using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SchemaLens.Core;
using SchemaLens.Core.Artifacts;
using SchemaLens.Core.Domain;
using SchemaLens.Core.Engine;

namespace SchemaLens.Cli;

/// <summary>
/// Pure entry point for the SchemaLens CLI. Kept testable by accepting the
/// argv, stdout and stderr writers explicitly — so xUnit can drive the
/// surface in-process without spawning a child process.
/// </summary>
public static class CliApp
{
    private const string Usage =
        "schemalens — local-only DacFx schema diff" + "\n" +
        "" + "\n" +
        "Usage:" + "\n" +
        "  schemalens engine" + "\n" +
        "  schemalens compare --source <path> --target <path>" + "\n" +
        "                     [--format json|markdown|table] [--out <path>]" + "\n" +
        "                     [--out-html <path>] [--out-json <path>] [--out-script <path>]" + "\n" +
        "                     [--fail-on low|medium|high|critical|destructive]" + "\n" +
        "                     [--quiet]" + "\n" +
        "" + "\n" +
        "Artifact flags can coexist; each writes a self-contained file:" + "\n" +
        "  --out-html    Self-contained HTML compare report." + "\n" +
        "  --out-json    Canonical compare JSON (same shape as the API)." + "\n" +
        "  --out-script  T-SQL deploy script (target updated to match source)." + "\n" +
        "" + "\n" +
        "Compare exit codes:" + "\n" +
        "  0  success and no change met the --fail-on threshold" + "\n" +
        "  1  argument or I/O error" + "\n" +
        "  2  one or more changes met or exceeded --fail-on (default: critical)" + "\n";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args.Length == 0 || IsHelp(args[0]))
        {
            stdout.WriteLine(Usage);
            return 0;
        }

        var verb = args[0];
        var rest = args.Skip(1).ToArray();

        return verb switch
        {
            "engine" => RunEngine(stdout),
            "compare" => RunCompare(rest, stdout, stderr),
            _ => Fail(stderr, "Unknown command: " + verb + "\n\n" + Usage)
        };
    }

    private static int RunEngine(TextWriter stdout)
    {
        var info = new EngineInfo(SchemaLensEngineInfo.EngineName, SchemaLensEngineInfo.Version);
        stdout.WriteLine(info.Name + " " + info.Version);
        return 0;
    }

    private static int RunCompare(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParseCompareOptions(args, stderr, out var options))
        {
            return 1;
        }

        if (!File.Exists(options.SourcePath))
        {
            return Fail(stderr, "Source dacpac not found: " + options.SourcePath);
        }
        if (!File.Exists(options.TargetPath))
        {
            return Fail(stderr, "Target dacpac not found: " + options.TargetPath);
        }

        CompareResult result;
        Microsoft.SqlServer.Dac.Compare.SchemaComparisonResult? rawResult = null;
        try
        {
            var engine = new DacFxCompareEngine();
            var needsRaw = options.OutScriptPath is not null;
            if (needsRaw)
            {
                var (normalized, raw) = engine.RunCompare(options.SourcePath, options.TargetPath, CancellationToken.None);
                result = normalized;
                rawResult = raw;
            }
            else
            {
                result = engine.CompareDacpacs(options.SourcePath, options.TargetPath, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            return Fail(stderr, "Compare failed: " + ex.Message);
        }

        // Optional artifact files (each independent of --format/--out).
        if (!TryWriteArtifacts(options, result, rawResult, stdout, stderr))
        {
            return 1;
        }

        var rendered = options.Format switch
        {
            OutputFormat.Json => RenderJson(result),
            OutputFormat.Markdown => RenderMarkdown(result),
            OutputFormat.Table => RenderTable(result),
            _ => RenderJson(result)
        };

        if (options.OutPath is not null)
        {
            try
            {
                File.WriteAllText(options.OutPath, rendered);
                if (!options.Quiet)
                {
                    stdout.WriteLine("Wrote " + result.Summary.Total + " change(s) to " + options.OutPath);
                }
            }
            catch (Exception ex)
            {
                return Fail(stderr, "Failed to write " + options.OutPath + ": " + ex.Message);
            }
        }
        else
        {
            stdout.Write(rendered);
            if (!rendered.EndsWith('\n'))
            {
                stdout.WriteLine();
            }
        }

        return ExceedsThreshold(result, options.FailOn) ? 2 : 0;
    }

    // ----- parsing -------------------------------------------------------

    private static bool TryParseCompareOptions(string[] args, TextWriter stderr, out CompareOptions options)
    {
        options = new CompareOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--source":
                case "-s":
                    if (!TryNextValue(args, ref i, arg, stderr, out var sourceValue)) return false;
                    options.SourcePath = sourceValue;
                    break;
                case "--target":
                case "-t":
                    if (!TryNextValue(args, ref i, arg, stderr, out var targetValue)) return false;
                    options.TargetPath = targetValue;
                    break;
                case "--format":
                case "-f":
                    if (!TryNextValue(args, ref i, arg, stderr, out var formatValue)) return false;
                    if (!Enum.TryParse<OutputFormat>(formatValue, ignoreCase: true, out var format))
                    {
                        Fail(stderr, "Invalid --format: " + formatValue + " (expected json|markdown|table)");
                        return false;
                    }
                    options.Format = format;
                    break;
                case "--out":
                case "-o":
                    if (!TryNextValue(args, ref i, arg, stderr, out var outValue)) return false;
                    options.OutPath = outValue;
                    break;
                case "--fail-on":
                    if (!TryNextValue(args, ref i, arg, stderr, out var failValue)) return false;
                    if (failValue.Equals("destructive", StringComparison.OrdinalIgnoreCase))
                    {
                        options.FailOn = RiskLevel.High;
                        break;
                    }
                    if (!Enum.TryParse<RiskLevel>(failValue, ignoreCase: true, out var risk))
                    {
                        Fail(stderr, "Invalid --fail-on: " + failValue + " (expected low|medium|high|critical|destructive)");
                        return false;
                    }
                    options.FailOn = risk;
                    break;
                case "--out-html":
                    if (!TryNextValue(args, ref i, arg, stderr, out var outHtml)) return false;
                    options.OutHtmlPath = outHtml;
                    break;
                case "--out-json":
                    if (!TryNextValue(args, ref i, arg, stderr, out var outJson)) return false;
                    options.OutJsonPath = outJson;
                    break;
                case "--out-script":
                    if (!TryNextValue(args, ref i, arg, stderr, out var outScript)) return false;
                    options.OutScriptPath = outScript;
                    break;
                case "--quiet":
                case "-q":
                    options.Quiet = true;
                    break;
                default:
                    Fail(stderr, "Unknown argument: " + arg);
                    return false;
            }
        }

        if (string.IsNullOrWhiteSpace(options.SourcePath))
        {
            Fail(stderr, "--source <path> is required.");
            return false;
        }
        if (string.IsNullOrWhiteSpace(options.TargetPath))
        {
            Fail(stderr, "--target <path> is required.");
            return false;
        }
        return true;
    }

    private static bool TryNextValue(string[] args, ref int i, string flag, TextWriter stderr, out string value)
    {
        if (i + 1 >= args.Length)
        {
            Fail(stderr, "Missing value for " + flag);
            value = string.Empty;
            return false;
        }
        i++;
        value = args[i];
        return true;
    }

    private static bool TryWriteArtifacts(
        CompareOptions options,
        CompareResult result,
        Microsoft.SqlServer.Dac.Compare.SchemaComparisonResult? raw,
        TextWriter stdout,
        TextWriter stderr)
    {
        try
        {
            if (options.OutHtmlPath is not null)
            {
                var writer = new HtmlReportWriter();
                var html = writer.RenderReport(result, new ReportMetadata(
                    Path.GetFileName(options.SourcePath),
                    Path.GetFileName(options.TargetPath),
                    DateTimeOffset.Now));
                File.WriteAllText(options.OutHtmlPath, html);
                if (!options.Quiet) stdout.WriteLine("Wrote HTML report to " + options.OutHtmlPath);
            }
            if (options.OutJsonPath is not null)
            {
                File.WriteAllText(options.OutJsonPath, RenderJson(result));
                if (!options.Quiet) stdout.WriteLine("Wrote JSON to " + options.OutJsonPath);
            }
            if (options.OutScriptPath is not null)
            {
                if (raw is null)
                {
                    Fail(stderr, "Internal error: deploy script requested but raw compare result is unavailable.");
                    return false;
                }
                var generator = new SqlScriptGenerator();
                var script = generator.GenerateDeployScript(raw);
                File.WriteAllText(options.OutScriptPath, script);
                if (!options.Quiet) stdout.WriteLine("Wrote deploy script to " + options.OutScriptPath);
            }
            return true;
        }
        catch (Exception ex)
        {
            Fail(stderr, "Failed to write artifact: " + ex.Message);
            return false;
        }
    }

    // ----- rendering -----------------------------------------------------

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static string RenderJson(CompareResult result)
    {
        return JsonSerializer.Serialize(result, _jsonOptions);
    }

    private static string RenderMarkdown(CompareResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# SchemaLens compare");
        sb.AppendLine();
        sb.AppendLine("- Engine: `" + result.Engine.Name + "` " + result.Engine.Version);
        sb.AppendLine("- Total changes: " + result.Summary.Total);
        sb.AppendLine(
            CultureInfo.InvariantCulture,
            $"- Risk: Low={result.Summary.RiskLow}, Medium={result.Summary.RiskMedium}, High={result.Summary.RiskHigh}, Critical={result.Summary.RiskCritical}");
        sb.AppendLine();

        if (result.Changes.Count == 0)
        {
            sb.AppendLine("_No differences detected._");
        }
        else
        {
            sb.AppendLine("| Action | Object | Type | Risk | Summary |");
            sb.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var c in result.Changes)
            {
                sb.AppendLine(
                    "| " + c.Action +
                    " | `[" + c.Schema + "].[" + c.Name + "]`" +
                    " | " + c.ObjectType +
                    " | " + c.Risk +
                    " | " + EscapePipes(c.Summary) +
                    " |");
            }
        }

        if (result.Warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Warnings");
            foreach (var w in result.Warnings)
            {
                sb.AppendLine("- **" + w.Severity + "**: " + w.Message);
            }
        }

        return sb.ToString();
    }

    private static string RenderTable(CompareResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine(
            CultureInfo.InvariantCulture,
            $"Engine : {result.Engine.Name} {result.Engine.Version}");
        sb.AppendLine(
            CultureInfo.InvariantCulture,
            $"Total  : {result.Summary.Total} (low={result.Summary.RiskLow} med={result.Summary.RiskMedium} high={result.Summary.RiskHigh} crit={result.Summary.RiskCritical})");
        sb.AppendLine();

        if (result.Changes.Count == 0)
        {
            sb.AppendLine("(no differences)");
            return sb.ToString();
        }

        var rows = result.Changes
            .Select(c => new[]
            {
                c.Action.ToString(),
                "[" + c.Schema + "].[" + c.Name + "]",
                c.ObjectType.ToString(),
                c.Risk.ToString()
            })
            .ToList();
        var headers = new[] { "ACTION", "OBJECT", "TYPE", "RISK" };
        var widths = new int[headers.Length];
        for (var i = 0; i < headers.Length; i++)
        {
            widths[i] = headers[i].Length;
        }
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
            {
                if (row[i].Length > widths[i]) widths[i] = row[i].Length;
            }
        }

        sb.AppendLine(FormatRow(headers, widths));
        sb.AppendLine(FormatRow(widths.Select(w => new string('-', w)).ToArray(), widths));
        foreach (var row in rows)
        {
            sb.AppendLine(FormatRow(row, widths));
        }
        return sb.ToString();
    }

    private static string FormatRow(string[] cells, int[] widths)
    {
        var parts = new string[cells.Length];
        for (var i = 0; i < cells.Length; i++)
        {
            parts[i] = cells[i].PadRight(widths[i]);
        }
        return string.Join("  ", parts);
    }

    private static string EscapePipes(string value) => value.Replace("|", "\\|", StringComparison.Ordinal);

    // ----- helpers -------------------------------------------------------

    private static bool ExceedsThreshold(CompareResult result, RiskLevel threshold)
    {
        foreach (var c in result.Changes)
        {
            if ((int)c.Risk >= (int)threshold)
            {
                return true;
            }
        }
        return false;
    }

    private static int Fail(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        return 1;
    }

    private static bool IsHelp(string arg) =>
        arg is "-h" or "--help" or "help" or "/?";

    private sealed class CompareOptions
    {
        public string SourcePath { get; set; } = string.Empty;
        public string TargetPath { get; set; } = string.Empty;
        public OutputFormat Format { get; set; } = OutputFormat.Json;
        public string? OutPath { get; set; }
        public string? OutHtmlPath { get; set; }
        public string? OutJsonPath { get; set; }
        public string? OutScriptPath { get; set; }
        public RiskLevel FailOn { get; set; } = RiskLevel.Critical;
        public bool Quiet { get; set; }
    }

    private enum OutputFormat
    {
        Json = 0,
        Markdown = 1,
        Table = 2
    }
}
