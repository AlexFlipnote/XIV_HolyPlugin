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

    public override void Draw()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, UiConst.CellPadding);
        using var table   = ImRaii.Table("##pats", 3, ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX);
        if (!table) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Emote", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Received", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Given", ImGuiTableColumnFlags.WidthStretch);
        Styles.TableHeadersRow();

        foreach (var kind in PatHandler.Kinds)
        {
            if (!handler.IsTracked(kind)) continue;
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            var word = PatHandler.Words(kind).Many;
            Ui.GoldText(char.ToUpperInvariant(word[0]) + word[1..]);
            ImGui.TableSetColumnIndex(1);
            ImGui.TextUnformatted($"{handler.Total(kind):N0}");
            ImGui.TableSetColumnIndex(2);
            ImGui.TextUnformatted($"{handler.TotalGiven(kind):N0}");
        }
    }
}
