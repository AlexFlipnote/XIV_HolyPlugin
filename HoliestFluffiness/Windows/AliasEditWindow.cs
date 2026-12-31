using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Add or edit a command alias, from the Aliases page
public sealed class AliasEditWindow(Configuration config, AliasHandler aliasHandler) : HfFormWindow("HFAliasEdit", 420f)
{
    private string name     = "";
    private string commands = "";

    // Null while adding a new one
    public CommandAlias? Editing { get; private set; }

    protected override bool IsNew => Editing == null;

    public void Show(CommandAlias? alias)
    {
        Editing  = alias;
        name     = alias?.Name ?? "/!";
        commands = alias == null ? "" : string.Join('\n', alias.Commands);
        OpenForm(alias == null ? "New alias" : "Edit alias");
    }

    protected override bool DrawFields()
    {
        using (Styles.SearchInput())
        {
            Ui.DimmedText("Alias (starting with /! avoids clashes with other commands)");
            ImGui.SetNextItemWidth(ContentWidth);
            ImGui.InputTextWithHint("##aliasname", "e.g. /!psync", ref name, 64);

            Ui.DimmedText("Commands, one per line");
            ImGui.InputTextMultiline("##aliascommands", ref commands, 8192, new Vector2(ContentWidth, 140f));
        }
        Ui.DimmedTextWrapped("Pause between lines with /wait 3, or <wait.3> at the end of a line (60 seconds at most). " +
            "<args> becomes whatever you type after the alias. With a single command it's added to the end by itself.");
        return false;
    }

    protected override string? Save()
    {
        var trimmed = name.Trim();
        if (!trimmed.StartsWith('/')) trimmed = "/" + trimmed;
        var lines = AliasScript.SplitLines(commands);
        if (Check(trimmed, lines) is { } error) return error;

        var alias = Editing ?? new CommandAlias();
        alias.Name     = trimmed;
        alias.Commands = lines;
        if (Editing == null) config.CommandAliases.Add(alias);
        config.Save();
        return null;
    }

    private string? Check(string alias, List<string> lines)
    {
        if (alias.TrimStart('/', '!').Length == 0) return "Give the alias a name, e.g. /!psync.";
        if (alias.Any(char.IsWhiteSpace)) return "The alias can't have spaces in it.";
        if (IsOtherAlias(alias)) return $"{alias} already exists.";
        if (aliasHandler.IsGameCommand(alias)) return $"{alias} is a game command, and the game always wins.";
        if (aliasHandler.IsPluginCommand(alias)) return $"{alias} is already used by a plugin.";

        if (lines.Count == 0) return "Add at least one command.";
        foreach (var line in lines)
        {
            if (!line.StartsWith('/')) return $"Every line has to start with a /, this one doesn't: {line}";
            if (AliasScript.IsTooLong(line)) return $"This line is too long for the game: {line[..40]}...";
            var word = AliasScript.FirstWord(line);
            if (word.Equals(alias, StringComparison.OrdinalIgnoreCase) || IsOtherAlias(word))
                return $"An alias can't run another alias: {word}";
        }
        return null;
    }

    private bool IsOtherAlias(string command) =>
        config.CommandAliases.Any(a => a != Editing && a.Name.Equals(command, StringComparison.OrdinalIgnoreCase));
}
