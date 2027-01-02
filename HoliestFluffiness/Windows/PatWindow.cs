using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// /pats: the totals, both ways
public sealed class PatWindow : HfThemedWindow
{
    private readonly PatHandler handler;

    public PatWindow(PatHandler handler) : base("Pats##HFPats")
    {
        this.handler  = handler;
        Size          = new Vector2(300, 150);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    protected override void DrawContent()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, UiConst.CellPadding);
        using var table   = ImRaii.Table("##pats", 3, ImGuiTableFlags.ScrollY | ConfigTable.Lines | ImGuiTableFlags.PadOuterX);
        if (!table) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Emote", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Received", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Given", ImGuiTableColumnFlags.WidthStretch);

        // ImGui's own header row can only do left
        using (Styles.TableHeader())
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            Cell(0, "Emote");
            Cell(1, "Received");
            Cell(2, "Given");
        }

        foreach (var kind in PatHandler.Kinds)
        {
            if (!handler.IsTracked(kind)) continue;
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            var word = PatHandler.Words(kind).Many;
            Ui.GoldText(char.ToUpperInvariant(word[0]) + word[1..]);
            Cell(1, $"{handler.Total(kind):N0}");
            Cell(2, $"{handler.TotalGiven(kind):N0}");
            ConfigTable.PaintRow();
        }
    }

    // First column sits left, the middle one centered and the last one right
    private static void Cell(int column, string text)
    {
        ImGui.TableSetColumnIndex(column);
        var spare = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        if (spare > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + spare * column / 2f);
        ImGui.TextUnformatted(text);
    }
}
