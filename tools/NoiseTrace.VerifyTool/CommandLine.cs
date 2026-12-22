using System.Globalization;

namespace NoiseTrace.VerifyTool;

internal enum Command { Help, Import, Report, List, Show, Check, ExportFeedback, Remove, MakeSamples }

internal enum ExitCode
{
    Done = 0,
    /// <summary>Done, but some of the files cannot be used, or a checked file is not valid.</summary>
    BadFiles = 1,
    /// <summary>The command line was not understood. Nothing was done.</summary>
    Usage = 2,
    /// <summary>It could not be done: no such package, a folder that cannot be written.</summary>
    Failed = 3,
}

/// <summary>What the user typed, or dropped onto the program.</summary>
internal sealed record CommandLine
{
    private static readonly Dictionary<string, Command> Commands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["help"] = Command.Help, ["--help"] = Command.Help, ["-h"] = Command.Help, ["-?"] = Command.Help, ["/?"] = Command.Help,
        ["import"] = Command.Import, ["report"] = Command.Report, ["list"] = Command.List, ["show"] = Command.Show, ["check"] = Command.Check,
        ["export-feedback"] = Command.ExportFeedback, ["remove"] = Command.Remove, ["make-samples"] = Command.MakeSamples,
    };

    public Command Command { get; private init; }
    public IReadOnlyList<string> Arguments { get; private init; } = [];
    /// <summary>Null: next to the program.</summary>
    public string? Data { get; private init; }
    public string? Output { get; private init; }
    public string Language { get; private init; } = "en";
    public bool Quiet { get; private init; }
    public bool IncludeSimulated { get; private init; }
    /// <summary>Key and value of the message when something was not understood.</summary>
    public (string Key, string Value)? Error { get; private init; }

    public static CommandLine Parse(IReadOnlyList<string> args, CultureInfo windowsLanguage)
    {
        var result = new CommandLine { Language = windowsLanguage.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en" };
        // Found first, so that also a complaint about the rest comes in the right language.
        for (var i = 0; i < args.Count; i++)
            if (Split(args[i]) is var (name, attached) && name == "--language" && (attached ?? (i + 1 < args.Count ? args[i + 1] : null)) is { } wanted && LanguageOf(wanted) is { } known) result = result with { Language = known };

        var plain = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || Commands.ContainsKey(args[i]))
            {
                plain.Add(args[i]);
                continue;
            }
            var (name, value) = Split(args[i]);
            switch (name)
            {
                case "--quiet":
                    result = result with { Quiet = true };
                    break;
                case "--include-simulated":
                    result = result with { IncludeSimulated = true };
                    break;
                case "--data" or "--output" or "--language":
                    value ??= ++i < args.Count ? args[i] : null;
                    if (string.IsNullOrWhiteSpace(value)) return result with { Error = ("tool.error.value", name) };
                    if (name == "--language" && LanguageOf(value) is null) return result with { Error = ("tool.error.language", value) };
                    result = name switch { "--data" => result with { Data = value }, "--output" => result with { Output = value }, _ => result };
                    break;
                default:
                    return result with { Error = ("tool.error.option", args[i]) };
            }
        }
        if (plain.Count == 0) return result;
        if (Commands.TryGetValue(plain[0], out var command))
        {
            result = result with { Command = command, Arguments = plain[1..] };
            var needed = command is Command.Import or Command.Show or Command.Check or Command.Remove or Command.MakeSamples;
            return needed && result.Arguments.Count == 0 ? result with { Error = ("tool.error.argument", plain[0]) } : result;
        }
        // Dropped files arrive as paths and nothing else.
        return File.Exists(plain[0]) || Directory.Exists(plain[0]) ? result with { Command = Command.Import, Arguments = plain } : result with { Error = ("tool.error.command", plain[0]) };
    }

    private static (string Name, string? Value) Split(string argument) => argument.IndexOf('=') is > 0 and var at ? (argument[..at].ToLowerInvariant(), argument[(at + 1)..]) : (argument.ToLowerInvariant(), null);

    private static string? LanguageOf(string value) =>
        value.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : value.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : null;
}
