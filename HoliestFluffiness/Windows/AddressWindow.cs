using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace HoliestFluffiness.Windows;

// /ht: saved housing plots to teleport to, with the add/edit form attached on the right
public sealed class AddressWindow : HfThemedWindow
{
    private const ImGuiTableFlags TableFlags = ImGuiTableFlags.Sortable | ImGuiTableFlags.Hideable | ImGuiTableFlags.Reorderable |
        ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;

    private static readonly string[] Districts = [.. HousingDistricts.TerritoryIds.Keys];

    private readonly CharacterDb characterDb;
    private readonly Action<AddressRecord> onTravel;

    private readonly SearchBox search = new("addresssearch");
    private List<AddressRecord> addresses = [];
    private int? loadedVersion;

    // The form; editingId is null while adding a new one
    private bool    formOpen;
    private int?    editingId;
    private string  name = "";
    private int     district;
    private int     ward = 1;
    private int     plot = 1;
    private string? error;

    public AddressWindow(CharacterDb characterDb, Action<AddressRecord> onTravel)
        : base("Addresses##HFAddresses")
    {
        this.characterDb = characterDb;
        this.onTravel    = onTravel;

        Size            = new Vector2(480, 400);
        SizeCondition   = ImGuiCond.FirstUseEver;
        // Tall enough for the form, which copies this window's height
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 340),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void OnClose() => formOpen = false;

    // From the estate placard: everything but the name comes from the plot
    public void ShowNew(string plotDistrict, int plotWard, int plotNumber)
    {
        OpenForm(null, "", plotDistrict, plotWard, plotNumber);
        IsOpen = true;
        BringToFront();
    }

    // From the estate placard when the plot is already saved
    public void ShowEdit(int id)
    {
        if (characterDb.GetAllAddresses().FirstOrDefault(a => a.Id == id) is not { } address) return;
        OpenForm(address);
        IsOpen = true;
        BringToFront();
    }

    private void OpenForm(AddressRecord a) => OpenForm(a.Id, a.Name, a.District, a.Ward, a.Plot);

    private void OpenForm(int? id, string newName, string newDistrict, int newWard, int newPlot)
    {
        formOpen  = true;
        editingId = id;
        name      = newName;
        district  = Math.Max(0, Array.IndexOf(Districts, HousingDistricts.Normalize(newDistrict)));
        ward      = Math.Clamp(newWard, 1, 30);
        plot      = Math.Clamp(newPlot, 1, 60);
        error     = null;
    }

    public override void Draw()
    {
        if (loadedVersion != characterDb.AddressesVersion)
        {
            loadedVersion = characterDb.AddressesVersion;
            addresses     = characterDb.GetAllAddresses();
        }

        DrawList();
        DrawFooter();

        if (formOpen)
            Widgets.AttachedPanel("##addressEditPanel", 280, DrawForm, themedFrames: true);
    }

    // ── List ──────────────────────────────────────────────────────────────────

    private void DrawList()
    {
        var lifestreamOn = LifestreamIpc.IsLoaded();
        if (!lifestreamOn)
        {
            ImGui.Dummy(new Vector2(0, 2));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            Ui.RedText("Lifestream is not loaded, so teleporting is unavailable.");
        }

        var footerH = ImGui.GetStyle().ItemSpacing.Y + ImGui.GetFrameHeightWithSpacing() + 4f;
        var listH   = ImGui.GetContentRegionAvail().Y - footerH;

        if (addresses.Count == 0)
        {
            DrawEmptyState(listH);
            return;
        }

        int? pendingDelete = null;
        ConfigTable.DrawDataTable("##addresses", BuildColumns(lifestreamOn, id => pendingDelete = id), ref addresses, a => a.Id,
            a => search.Matches(a.Name) || search.Matches(a.District), TableFlags, listH);

        if (pendingDelete is not { } deleteId) return;
        if (editingId == deleteId) formOpen = false;
        characterDb.DeleteAddress(deleteId);
    }

    private List<TableColumn<AddressRecord>> BuildColumns(bool lifestreamOn, Action<int> onDelete) =>
    [
        new("Name", 0, ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending | ImGuiTableColumnFlags.NoHide, 2.5f,
            a => a.Name,
            a =>
            {
                if (!lifestreamOn) { ImGui.TextUnformatted(a.Name); return; }
                bool clicked;
                using (ImRaii.PushColor(ImGuiCol.HeaderHovered, Theme.ColGoldSub).Push(ImGuiCol.HeaderActive, Theme.ColGoldMid).Push(ImGuiCol.Text, Theme.ColGold))
                    clicked = ImGui.Selectable($"{a.Name}##addrgo{a.Id}");
                Ui.TooltipOnHover($"Teleport to {a.Label}");
                if (clicked) onTravel(a);
            }),
        new("District", 1, ImGuiTableColumnFlags.WidthStretch, 2f, a => a.District, a => Ui.DimmedText(a.District)),
        new("Ward", 2, ImGuiTableColumnFlags.WidthStretch, 0.8f, a => a.Ward, a => Ui.DimmedText(a.Ward.ToString())),
        new("Plot", 3, ImGuiTableColumnFlags.WidthStretch, 0.8f, a => a.Plot, a => Ui.DimmedText(a.Plot.ToString())),
        new("Actions", 4,
            ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoHeaderLabel, 0,
            null,
            a =>
            {
                using (Styles.GoldButton())
                {
                    if (ImGui.SmallButton($"Edit##addredit{a.Id}")) OpenForm(a);
                    ImGui.SameLine();
                    if (Widgets.CtrlDeleteButton($"addrdel{a.Id}", "this address")) onDelete(a.Id);
                }
            }),
    ];

    // Reserves the same height the table would have used, so the footer never shifts
    private static void DrawEmptyState(float height)
    {
        ImGui.BeginChild("##addressesempty", new Vector2(0, height));
        const string text = "No addresses yet.";
        var avail = ImGui.GetContentRegionAvail();
        var size  = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(new Vector2(Math.Max(0, (avail.X - size.X) / 2f), Math.Max(0, (avail.Y - size.Y) / 2f)));
        Ui.DimmedText(text);
        ImGui.EndChild();
    }

    private void DrawFooter()
    {
        const float margin = 8f;

        ImGui.SetCursorPosX(margin);
        using (Styles.GoldButton())
        {
            if (ImGui.Button("New Address")) OpenForm(null, "", Districts[0], 1, 1);
        }
        ImGui.SameLine();
        search.Draw("Search...", margin);
    }

    // ── Attached form ─────────────────────────────────────────────────────────

    private void DrawForm()
    {
        Ui.GoldText(editingId == null ? "New Address" : "Edit Address");
        ImGui.Separator();
        ImGui.Spacing();

        Ui.DimmedText("Name");
        ImGui.SetNextItemWidth(-1);
        var submit = ImGui.InputTextWithHint("##addrname", "e.g. Home", ref name, 64, ImGuiInputTextFlags.EnterReturnsTrue);

        Ui.DimmedText("District");
        ImGui.SetNextItemWidth(-1);
        using (Styles.GoldCombo())
        {
            if (ImGui.BeginCombo("##addrdistrict", Districts[district]))
            {
                for (int i = 0; i < Districts.Length; i++)
                    if (ImGui.Selectable(Districts[i], i == district))
                        district = i;
                ImGui.EndCombo();
            }
        }

        using (Styles.GreyButton())
        {
            Ui.DimmedText("Ward (1-30)");
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputInt("##addrward", ref ward))
                ward = Math.Clamp(ward, 1, 30);

            Ui.DimmedText("Plot (1-60, 31+ is the subdivision)");
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputInt("##addrplot", ref plot))
                plot = Math.Clamp(plot, 1, 60);
        }

        if (error != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColRed))
            using (ImRaii.TextWrapPos(0f))
                ImGui.TextUnformatted(error);
        }

        ImGui.Spacing();
        using (Styles.GoldButton())
            submit |= ImGui.Button(editingId == null ? "Add##addrsave" : "Save##addrsave", new Vector2(UiConst.DialogButtonWidth, 0));
        ImGui.SameLine();
        using (Styles.GreyButton())
        {
            if (ImGui.Button("Cancel##addrcancel", new Vector2(UiConst.DialogButtonWidth, 0))) formOpen = false;
        }

        if (!submit) return;
        error = Save();
        if (error == null) formOpen = false;
    }

    // Returns what's wrong with the input, or null once saved
    private string? Save()
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return "Give the address a name.";

        // Duplicate names would make /ht ambiguous with no way to pick one
        var all = characterDb.GetAllAddresses();
        if (all.Any(a => a.Id != editingId && string.Equals(a.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
            return $"An address named '{trimmed}' already exists.";

        var existing = all.FirstOrDefault(a => a.Id == editingId);
        var record   = existing ?? new AddressRecord { CreatedAt = DateTime.UtcNow };
        record.Name     = trimmed;
        record.District = Districts[district];
        record.Ward     = ward;
        record.Plot     = plot;

        if (existing != null) characterDb.UpdateAddress(record);
        else characterDb.AddAddress(record);
        Toasts.Show(existing != null ? "Address updated" : "Address added", $"{record.Name}\n{record.Label}");
        return null;
    }
}
