using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HoliestFluffiness;

// One line of an alias: a command to run (null for a bare /wait), then a pause before the next line
internal readonly record struct AliasStep(string? Command, TimeSpan Wait);

// Turns alias lines into steps. Waits work like in game macros: a /wait line, or <wait.3> at the end of one.
internal static partial class AliasScript
{
    internal const string ArgsPlaceholder = "<args>";
    internal const int    MaxLineBytes    = 500; // same as the chat box
    private  const double MaxWaitSeconds  = 60;

    [GeneratedRegex(@"^/wait(?:\s+(\d+(?:\.\d+)?))?$", RegexOptions.IgnoreCase)]
    private static partial Regex WaitLine();

    [GeneratedRegex(@"\s*<wait\.(\d+(?:\.\d+)?)>$", RegexOptions.IgnoreCase)]
    private static partial Regex WaitSuffix();

    internal static List<string> SplitLines(string text) =>
        [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    // The command itself, without its arguments
    internal static string FirstWord(string line) => line.Split(' ', 2)[0];

    internal static bool IsTooLong(string line) => Encoding.UTF8.GetByteCount(line) > MaxLineBytes;

    // Typed arguments replace <args>. A single command without it gets them on the end, like a plain alias would.
    internal static List<AliasStep> Build(IReadOnlyList<string> lines, string args)
    {
        args = args.Trim();
        var append = args.Length > 0 && lines.Count == 1 && !lines[0].Contains(ArgsPlaceholder, StringComparison.OrdinalIgnoreCase);

        var steps = new List<AliasStep>(lines.Count);
        foreach (var line in lines)
        {
            if (WaitLine().Match(line) is { Success: true } wait)
            {
                steps.Add(new AliasStep(null, ParseWait(wait.Groups[1], fallback: 1)));
                continue;
            }

            var suffix  = WaitSuffix().Match(line);
            var command = suffix.Success ? line[..suffix.Index] : line;
            command = append ? $"{command} {args}" : command.Replace(ArgsPlaceholder, args, StringComparison.OrdinalIgnoreCase).TrimEnd();
            steps.Add(new AliasStep(command, ParseWait(suffix.Groups[1], fallback: 0)));
        }
        return steps;
    }

    private static TimeSpan ParseWait(Group seconds, double fallback) =>
        TimeSpan.FromSeconds(seconds.Success
            ? Math.Min(double.Parse(seconds.Value, CultureInfo.InvariantCulture), MaxWaitSeconds)
            : fallback);
}
