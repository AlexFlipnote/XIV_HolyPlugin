using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

// /hhelp: every chat command (bar hidden aliases) and its help text, read from the table in Plugin.Commands.cs so new ones show up by themselves
public sealed class CommandListWindow : HfThemedWindow
{
    private readonly Func<IReadOnlyList<(string Name, CommandInfo Info)>> getCommands;
    private readonly SearchBox search = new("commandsearch");

    public CommandListWindow(Func<IReadOnlyList<(string Name, CommandInfo Info)>> getCommands)
        : base("Commands##HFCommands")
    {
        this.getCommands = getCommands;

        Size          = new Vector2(620, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        search.Draw("Search commands...");

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, UiConst.CellPadding);
        using var table   = ImRaii.Table("##commands", 2, ImGuiTableFlags.ScrollY | ConfigTable.Lines | ImGuiTableFlags.PadOuterX);
        if (!table) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Command", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("What it does", ImGuiTableColumnFlags.WidthStretch);
        Styles.TableHeadersRow();

        foreach (var (name, info) in getCommands())
        {
            if (!info.ShowInHelp) continue; // aliases, named in the main command's text
            if (!search.Matches(name) && !search.Matches(info.HelpMessage)) continue;

            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            Ui.GoldText(name);

            ImGui.TableSetColumnIndex(1);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(info.HelpMessage);
            ImGui.PopTextWrapPos();
            ConfigTable.HoverRow();
        }
    }
}
