using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private static readonly string[] AddressDistricts = [.. HousingDistricts.TerritoryIds.Keys];

    private List<AddressRecord>? cachedAddresses;
    private string addressFilter = "";

    // Add/edit form; editingAddressId is null while adding a new one
    private int?   editingAddressId;
    private string addressName     = "";
    private int    addressDistrict;
    private int    addressWard     = 1;
    private int    addressPlot     = 1;
    private string? addressError;

    private void LoadAddresses() =>
        cachedAddresses = [.. characterDb.GetAllAddresses().OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];

    private void ResetAddressForm()
    {
        editingAddressId = null;
        addressName      = "";
        addressDistrict  = 0;
        addressWard      = 1;
        addressPlot      = 1;
        addressError     = null;
    }

    private void BeginEditAddress(AddressRecord a)
    {
        editingAddressId = a.Id;
        addressName      = a.Name;
        addressDistrict  = Math.Max(0, Array.IndexOf(AddressDistricts, a.District));
        addressWard      = a.Ward;
        addressPlot      = a.Plot;
        addressError     = null;
    }

    private void SaveAddressForm()
    {
        var name = addressName.Trim();
        if (name.Length == 0) { addressError = "Give the address a name."; return; }

        // Duplicate names would make /ht ambiguous with no way to pick one
        if ((cachedAddresses ?? []).Any(a => a.Id != editingAddressId &&
                string.Equals(a.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            addressError = $"An address named '{name}' already exists.";
            return;
        }

        var district = AddressDistricts[Math.Clamp(addressDistrict, 0, AddressDistricts.Length - 1)];
        var ward     = Math.Clamp(addressWard, 1, 30);
        var plot     = Math.Clamp(addressPlot, 1, 60);

        if (editingAddressId is { } id && characterDb.GetAllAddresses().FirstOrDefault(a => a.Id == id) is { } existing)
        {
            existing.Name     = name;
            existing.District = district;
            existing.Ward     = ward;
            existing.Plot     = plot;
            characterDb.UpdateAddress(existing);
            Toasts.Show("Address updated", $"{existing.Name}\n{existing.Label}");
        }
        else
        {
            var added = new AddressRecord
            {
                Name      = name,
                District  = district,
                Ward      = ward,
                Plot      = plot,
                CreatedAt = DateTime.UtcNow,
            };
            characterDb.AddAddress(added);
            Toasts.Show("Address added", $"{added.Name}\n{added.Label}");
        }

        ResetAddressForm();
        LoadAddresses();
    }

    private const string AddressModalId = "Address##addrmodal";

    // Set from table cells and the toolbar; OpenPopup has to run at the same ID-stack level as BeginPopupModal
    private bool openAddressModal;

    private void OpenAddAddress()
    {
        ResetAddressForm();
        openAddressModal = true;
    }

    private void OpenEditAddress(AddressRecord a)
    {
        BeginEditAddress(a);
        openAddressModal = true;
    }

    // From the estate placard quick-add: everything but the name comes from the plot
    public void OpenAddAddressPrefilled(string district, int ward, int plot)
    {
        IsOpen = true;
        ExitSearchMode();
        NavigateTo(ConfigSection.Addresses);
        ResetAddressForm();
        addressDistrict  = Math.Max(0, Array.IndexOf(AddressDistricts, HousingDistricts.Normalize(district)));
        addressWard      = Math.Clamp(ward, 1, 30);
        addressPlot      = Math.Clamp(plot, 1, 60);
        openAddressModal = true;
    }

    // From the estate placard when the plot is already saved
    public void OpenEditAddressPrefilled(int id)
    {
        IsOpen = true;
        ExitSearchMode();
        NavigateTo(ConfigSection.Addresses);
        if (characterDb.GetAllAddresses().FirstOrDefault(a => a.Id == id) is { } a)
            OpenEditAddress(a);
    }

    private void DrawAddButton()
    {
        using (Styles.GreenButton())
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 4f))
        {
            if (ImGui.Button("Add address##addradd")) OpenAddAddress();
        }
    }

    private void DrawAddressModal()
    {
        if (openAddressModal)
        {
            ImGui.OpenPopup(AddressModalId);
            openAddressModal = false;
        }

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(300, 0), ImGuiCond.Always);
        // The config window pushes zero padding for its own layout, which the popup would inherit.
        // Padding is captured at Begin, so it can be popped right after.
        bool open;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(16, 14)))
        {
            open = ImGui.BeginPopupModal(AddressModalId, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoTitleBar);
        }
        if (!open) return;

        Ui.GoldText(editingAddressId == null ? "New address" : "Edit address");
        ImGui.Dummy(new Vector2(0, 2));

        var width = ImGui.GetContentRegionAvail().X;
        bool submit;
        using (InputStyle())
        {

            Ui.DimmedText("Name");
            ImGui.SetNextItemWidth(width);
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            submit = ImGui.InputTextWithHint("##addrname", "e.g. Home", ref addressName, 64, ImGuiInputTextFlags.EnterReturnsTrue);

            Ui.DimmedText("District");
            ImGui.SetNextItemWidth(width);
            if (ImGui.BeginCombo("##addrdistrict", AddressDistricts[Math.Clamp(addressDistrict, 0, AddressDistricts.Length - 1)]))
            {
                for (int i = 0; i < AddressDistricts.Length; i++)
                    if (ImGui.Selectable(AddressDistricts[i], i == addressDistrict))
                        addressDistrict = i;
                ImGui.EndCombo();
            }

            Ui.DimmedText("Ward (1-30)");
            ImGui.SetNextItemWidth(width);
            if (ImGui.InputInt("##addrward", ref addressWard))
                addressWard = Math.Clamp(addressWard, 1, 30);

            Ui.DimmedText("Plot (1-60, 31+ is the subdivision)");
            ImGui.SetNextItemWidth(width);
            if (ImGui.InputInt("##addrplot", ref addressPlot))
                addressPlot = Math.Clamp(addressPlot, 1, 60);
        }

        if (addressError != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColRed))
            {
                ImGui.TextWrapped(addressError);
            }
        }

        ImGui.Dummy(new Vector2(0, 4));
        var btnW = (width - ImGui.GetStyle().ItemSpacing.X) / 2f;
        using (ButtonStyle())
        {
            if (ImGui.Button(editingAddressId == null ? "Add##addrsave" : "Save##addrsave", new Vector2(btnW, 0)) || submit)
            {
                SaveAddressForm();
                if (addressError == null) ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel##addrcancel", new Vector2(btnW, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                ResetAddressForm();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    private List<TableColumn<AddressRecord>> BuildAddressColumns(bool lifestreamOn, Action<int> onDelete)
    {
        return
        [
            new("Name", 0, ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending | ImGuiTableColumnFlags.NoHide, 0,
                a => a.Name,
                a =>
                {
                    if (!lifestreamOn) { ImGui.TextUnformatted(a.Name); return; }
                    using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColGold))
                    {
                        if (ImGui.Selectable($"{a.Name}##addrgo{a.Id}", false, ImGuiSelectableFlags.None))
                            onTravelToAddress(a);
                    }
                    if (ImGui.IsItemHovered()) Ui.Tooltip($"Teleport to {a.Label}");
                }),
            new("District", 1, ImGuiTableColumnFlags.None, 0,
                a => a.District,
                a => ImGui.TextUnformatted(a.District)),
            new("Ward", 2, ImGuiTableColumnFlags.None, 0,
                a => a.Ward,
                a => ImGui.TextUnformatted(a.Ward.ToString())),
            new("Plot", 3, ImGuiTableColumnFlags.None, 0,
                a => a.Plot,
                a => ImGui.TextUnformatted(a.Plot.ToString())),
            new("Actions", 4,
                ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoResize | ImGuiTableColumnFlags.NoHeaderLabel, 0,
                null,
                a =>
                {
                    using (ButtonStyle())
                    {
                        if (ImGui.SmallButton($"Edit##addredit{a.Id}")) OpenEditAddress(a);
                        ImGui.SameLine();
                        bool armed = ImGui.GetIO().KeyCtrl;
                        using (ImRaii.PushColor(ImGuiCol.Text, armed ? Theme.ColRed : Theme.ColWhiteDim))
                        {
                            if (ImGui.SmallButton($"X##addrdel{a.Id}") && armed) onDelete(a.Id);
                        }
                        if (ImGui.IsItemHovered()) Ui.Tooltip("Hold Ctrl and click to delete this address");
                    }
                }),
        ];
    }

    private void DrawAddressesSection()
    {
        if (cachedAddresses == null) LoadAddresses();

        bool lifestreamOn = LifestreamIpc.IsLoaded();

        int count = cachedAddresses?.Count ?? 0;
        BeginSection(
            count > 0 ? $"Addresses ({count})" : "Addresses",
            "Save housing plots under a name, then teleport there with /ht NAME. Partial names work, " +
            "so /ht mist finds \"Mist home\". Click a name below to go there right away. Addresses are on your current world.",
            id: "Addresses");

        if (!lifestreamOn)
        {
            SectionRow();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColRed))
            {
                ImGui.TextUnformatted("Lifestream is not loaded, so teleporting is unavailable.");
            }
        }

        DrawTableToolbar(ref addressFilter, "##addrfilter", LoadAddresses, "Refresh##addrrefresh", "##addrtable", DrawAddButton);

        int? pendingDelete = null;
        var columns = BuildAddressColumns(lifestreamOn, id => pendingDelete = id);

        var filter = addressFilter.Trim();
        var rows = cachedAddresses ?? [];
        ConfigTable.DrawDataTable(
            "##addrtable",
            columns,
            ref rows,
            a => a.Id,
            a => filter.Length == 0
                || a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || a.District.Contains(filter, StringComparison.OrdinalIgnoreCase),
            tableFlags: ConfigTable.FitScrollFlags);
        cachedAddresses = rows;

        if (pendingDelete != null)
        {
            if (editingAddressId == pendingDelete) ResetAddressForm();
            characterDb.DeleteAddress(pendingDelete.Value);
            LoadAddresses();
        }

        DrawAddressModal();
        EndSection();
    }
}
