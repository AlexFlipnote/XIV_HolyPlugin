using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private readonly AliasHandler aliasHandler;
    private readonly AliasEditWindow aliasEditWindow;

    private List<CommandAlias>? cachedAliases;
    private string aliasFilter = "";

    private void LoadAliases()
    {
        aliasHandler.Sync();
        cachedAliases = [.. configuration.CommandAliases];
    }

    private List<TableColumn<CommandAlias>> BuildAliasColumns(Action<CommandAlias> onDelete) =>
    [
        new("On", 0, ImGuiTableColumnFlags.NoHide, 0,
            a => a.Enabled,
            a =>
            {
                if (!Widgets.Switch($"##aliason{a.Name}", a.Enabled)) return;
                a.Enabled = !a.Enabled;
                configuration.Save();
            }),
        new("Alias", 1, ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending | ImGuiTableColumnFlags.NoHide, 0,
            a => a.Name,
            a =>
            {
                if (!aliasHandler.IsTaken(a.Name)) { Ui.GoldText(a.Name); return; }
                Ui.RedText(a.Name);
                Ui.TooltipOnHover("Not working, another plugin already uses this command. Pick a different name.");
            }),
        new("Runs", 2, ImGuiTableColumnFlags.None, 0,
            a => a.Commands.FirstOrDefault() ?? "",
            a =>
            {
                var first = a.Commands.FirstOrDefault() ?? "";
                ImGui.TextUnformatted(a.Commands.Count > 1 ? $"{first}  (+{a.Commands.Count - 1} more)" : first);
                if (a.Commands.Count > 1) Ui.TooltipOnHover(string.Join('\n', a.Commands));
            }),
        new("Actions", 3,
            ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoResize | ImGuiTableColumnFlags.NoHeaderLabel, 0,
            null,
            a =>
            {
                using (ButtonStyle())
                {
                    if (Widgets.RowIcon($"aliasedit{a.Name}", FontAwesomeIcon.Pen, "Edit this alias")) aliasEditWindow.Show(a);
                    ImGui.SameLine(0, 2);
                    if (Widgets.CtrlDeleteButton($"aliasdel{a.Name}", "this alias")) onDelete(a);
                }
            }),
    ];

    private void DrawAliasesSection()
    {
        if (cachedAliases == null) LoadAliases();

        BeginSection("Aliases",
            "Make your own commands that run one or more others, like a macro. For example, /!psync could run /xltoggleplugin PlayerSync.");

        DrawTableToolbar(ref aliasFilter, "##aliasfilter", () =>
        {
            using (Styles.GreenButton())
            using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 4f))
            {
                if (Widgets.Button(FontAwesomeIcon.Plus, "Add alias##aliasadd")) aliasEditWindow.Show(null);
            }
        });

        CommandAlias? pendingDelete = null;
        var filter = aliasFilter.Trim();
        var rows   = cachedAliases ?? [];
        ConfigTable.DrawDataTable(
            "##aliastable",
            BuildAliasColumns(a => pendingDelete = a),
            ref rows,
            a => a.Name,
            a => filter.Length == 0
                || a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || a.Commands.Any(c => c.Contains(filter, StringComparison.OrdinalIgnoreCase)),
            tableFlags: ConfigTable.FitScrollFlags);
        cachedAliases = rows;

        if (pendingDelete != null)
        {
            if (aliasEditWindow.Editing == pendingDelete) aliasEditWindow.IsOpen = false;
            configuration.CommandAliases.Remove(pendingDelete);
            configuration.Save();
            LoadAliases();
        }

        EndSection();
    }
}
