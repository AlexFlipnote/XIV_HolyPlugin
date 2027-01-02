using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace HoliestFluffiness.Windows;

public class LoginInfoWindow : HfPopupWindow
{
    private string? characterDisplay;
    private string? fcDisplay;
    private string? plateDisplay;
    private string? privateHouseDisplay;
    private string? fcHouseDisplay;
    private List<int> order = [0, 1, 2, 3];
    private bool   changingCharacter;
    private string changingToText = "Changing character...";

    private readonly Action? onOpenCharList;
    private readonly Func<bool>? canChangeCharacter;

    public LoginInfoWindow(Action? onOpenCharList = null, Func<bool>? canChangeCharacter = null)
        : base("Character info##LoginInfoPopup",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse)
    {
        this.onOpenCharList     = onOpenCharList;
        this.canChangeCharacter = canChangeCharacter;
    }

    public void SetChangingState(string name, string world)
    {
        changingToText    = $"Changing to {name} @ {world}...";
        changingCharacter = true;
    }

    public void SetData(string? character, string? fc, string? plate, string? privateHouse, string? fcHouse, List<int> displayOrder)
    {
        changingCharacter = false;
        changingToText    = "Changing character...";
        characterDisplay    = character;
        fcDisplay           = fc;
        plateDisplay        = plate;
        privateHouseDisplay = privateHouse;
        fcHouseDisplay      = fcHouse;
        order               = displayOrder;
        IsOpen              = true;
    }

    private protected override UiScope PushFrameStyle() => Styles.WindowTheme()
        .PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12, 10))
        .PushStyle(ImGuiStyleVar.CellPadding,   new Vector2(8, 4));

    protected override void DrawContent()
    {
        if (changingCharacter)
        {
            ImGui.Dummy(new Vector2(0, 4));
            Ui.Title(changingToText);
            ImGui.Dummy(new Vector2(0, 4));
            return;
        }

        var tableFlags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit;
        if (ImGui.BeginTable("##charinfo", 2, tableFlags))
        {
            ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthFixed, 124f);
            ImGui.TableSetupColumn("##value", ImGuiTableColumnFlags.WidthStretch);

            foreach (var slot in order)
            {
                string? label = null;
                string? value = null;
                var icon = FontAwesomeIcon.User;

                switch (slot)
                {
                    case 0 when characterDisplay    != null: label = "Character"; icon = FontAwesomeIcon.User; value = characterDisplay;    break;
                    case 1 when plateDisplay        != null: label = "Search info"; icon = FontAwesomeIcon.Comment; value = plateDisplay;        break;
                    case 2 when privateHouseDisplay != null: label = "Private House"; icon = FontAwesomeIcon.Home; value = privateHouseDisplay; break;
                    case 3 when fcDisplay           != null: label = "Free Company"; icon = FontAwesomeIcon.Users; value = fcDisplay;           break;
                    case 4 when fcHouseDisplay      != null: label = "FC House"; icon = FontAwesomeIcon.Building; value = fcHouseDisplay;      break;
                }

                if (label == null) continue;

                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                var pos = ImGui.GetCursorScreenPos();
                Widgets.Icon(ImGui.GetWindowDrawList(), icon, pos + new Vector2(8f, ImGui.GetTextLineHeight() / 2f), Theme.ColGold, 0.8f);
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 24f);
                Ui.DimmedText(label);
                ImGui.TableSetColumnIndex(1);
                if (slot == 0) Ui.GoldText(value!);
                else ImGui.TextUnformatted(value!);
            }

            ImGui.EndTable();
        }

        ImGui.Dummy(new Vector2(0, 4));

        bool showChange = canChangeCharacter?.Invoke() ?? true;

        const float okWidth     = 60f;
        const float changeWidth = 136f;
        const float gap         = 8f;
        Ui.CenterCursorForWidth(showChange ? okWidth + changeWidth + gap : okWidth);

        using (Styles.PrimaryButton())
        {
            if (ImGui.Button("OK", new Vector2(okWidth, 0)))
                IsOpen = false;
        }

        if (showChange)
        {
            ImGui.SameLine(0, gap);

            using (Styles.GreyButton())
            {
                if (ImGui.Button("Change character", new Vector2(changeWidth, 0)))
                    onOpenCharList?.Invoke();
            }
        }
    }
}
