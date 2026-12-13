using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private List<(HousingBidRecord Bid, CharacterRecord? Char)>? cachedBids;
    private string bidFilter = "";

    private void LoadBids()
    {
        var allBids  = characterDb.GetAllBids();
        var allChars = characterDb.GetAll();
        cachedBids   = [.. allBids.Select(b => (b, allChars.FirstOrDefault(c => c.Key == b.CharacterKey))).OrderBy(x => x.Item1.BidDate)];
    }

    private List<TableColumn<(HousingBidRecord Bid, CharacterRecord? Char)>> BuildBidColumns(bool lifestreamOn, string? currentKey, Action<int> onDelete)
    {
        return
        [
            new("Bid placed", 0, ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending, 0,
                t => t.Bid.BidDate,
                t => ImGui.TextUnformatted(t.Bid.BidDate.ToLocalTime().ToString("yyyy-MM-dd"))),
            new("Character", 1, ImGuiTableColumnFlags.NoHide, 0,
                t => t.Char?.Name ?? t.Bid.CharacterKey,
                t =>
                {
                    var (bid, rec) = t;
                    if (rec != null)
                    {
                        bool isCurrent = currentKey != null && rec.Key == currentKey;
                        if (isCurrent)
                        {
                            Ui.GreenText(rec.Name);
                        }
                        else if (lifestreamOn)
                        {
                            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColGold))
                            {
                                if (ImGui.Selectable($"{rec.Name}##sel{bid.Id}", false, ImGuiSelectableFlags.None))
                                    onGoToBid(rec, bid);
                            }
                            if (ImGui.IsItemHovered()) Ui.Tooltip($"Switch to {rec.Name} and teleport to {bid.District} W{bid.Ward} P{bid.Plot}");
                        }
                        else
                        {
                            ImGui.TextUnformatted(rec.Name);
                        }
                    }
                    else
                    {
                        Ui.DimmedText(bid.CharacterKey);
                    }
                }),
            new("World", 2, ImGuiTableColumnFlags.None, 0,
                t => t.Char?.World ?? "",
                t =>
                {
                    if (t.Char == null) return;
                    ImGui.TextUnformatted(t.Char.WorldSlot);
                }),
            new("Location", 3, ImGuiTableColumnFlags.None, 0,
                t => t.Bid.District,
                t => ImGui.TextUnformatted($"{t.Bid.District} W{t.Bid.Ward} P{t.Bid.Plot}")),
            new("Bid#", 4, ImGuiTableColumnFlags.None, 0,
                t => t.Bid.BidNumber,
                t => ImGui.TextUnformatted(t.Bid.BidNumber.ToString())),
            new("Type", 5, ImGuiTableColumnFlags.None, 0,
                t => t.Bid.BidType,
                t => ImGui.TextUnformatted(t.Bid.BidType == BidType.Private ? "Private" : "FC")),
            new("Actions", 6,
                ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoResize | ImGuiTableColumnFlags.NoHeaderLabel, 0,
                null,
                t =>
                {
                    using (ButtonStyle())
                    {
                        bool armed = ImGui.GetIO().KeyCtrl;
                        using (ImRaii.PushColor(ImGuiCol.Text, armed ? Theme.ColRed : Theme.ColWhiteDim))
                        {
                            if (ImGui.SmallButton($"X##{t.Bid.Id}") && armed) onDelete(t.Bid.Id);
                        }
                        if (ImGui.IsItemHovered()) Ui.Tooltip("Hold Ctrl and click to delete this bid");
                    }
                }),
        ];
    }

    private void DrawBidsSection()
    {
        if (cachedBids == null) LoadBids();

        bool lifestreamOn  = LifestreamIpc.IsLoaded();
        string? currentKey = Player.CurrentKey(objectTable);

        int bidCount = cachedBids?.Count ?? 0;
        BeginSection(
            bidCount > 0 ? $"Bids ({bidCount})" : "Bids",
            "Housing lottery bids are tracked automatically when you place or confirm a bid. " +
            "Once the lottery concludes, whether you win and claim the plot, get refunded, or simply lose, the entry is removed automatically, anything still listed here is still an active, unresolved bid.",
            id: "Bids");

        DrawTableToolbar(ref bidFilter, "##bidfilter", LoadBids, "Refresh##bidrefresh", "##bidtable");

        int? pendingDelete = null;
        var columns = BuildBidColumns(lifestreamOn, currentKey, id => pendingDelete = id);

        var filter = bidFilter.Trim();
        var rows = cachedBids ?? [];
        ConfigTable.DrawDataTable(
            "##bidtable",
            columns,
            ref rows,
            t => t.Bid.Id,
            t => filter.Length == 0
                || (t.Char?.Name ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)
                || (t.Char?.World ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)
                || t.Bid.District.Contains(filter, StringComparison.OrdinalIgnoreCase),
            tableFlags: ConfigTable.FitScrollFlags);
        cachedBids = rows;

        if (pendingDelete != null) { characterDb.DeleteBid(pendingDelete.Value); LoadBids(); }

        EndSection();
    }
}
