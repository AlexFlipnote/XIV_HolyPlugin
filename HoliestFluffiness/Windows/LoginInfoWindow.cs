using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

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
        RespectCloseHotkey      = true;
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

    private protected override UiScope PushFrameStyle() => Styles.TablePopupTheme()
        .PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12, 10))
        .PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding)
        .PushStyle(ImGuiStyleVar.CellPadding,   UiConst.CellPadding);

    public override void Draw()
    {
        if (changingCharacter)
        {
            ImGui.Dummy(new Vector2(0, 4));
            Ui.GoldText(changingToText);
            ImGui.Dummy(new Vector2(0, 4));
            return;
        }

        var tableFlags = ImGuiTableFlags.BordersOuter | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit;
        if (ImGui.BeginTable("##charinfo", 2, tableFlags))
        {
            ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthFixed, 100f);
            ImGui.TableSetupColumn("##value", ImGuiTableColumnFlags.WidthStretch);

            foreach (var slot in order)
            {
                string? label = null;
                string? value = null;

                switch (slot)
                {
                    case 0 when characterDisplay    != null: label = "Character";     value = characterDisplay;    break;
                    case 1 when plateDisplay        != null: label = "Search info";   value = plateDisplay;        break;
                    case 2 when privateHouseDisplay != null: label = "Private House"; value = privateHouseDisplay; break;
                    case 3 when fcDisplay           != null: label = "Free Company";  value = fcDisplay;           break;
                    case 4 when fcHouseDisplay      != null: label = "FC House";      value = fcHouseDisplay;      break;
                }

                if (label == null) continue;

                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                Ui.GoldText(label);
                ImGui.TableSetColumnIndex(1);
                ImGui.TextUnformatted(value!);
            }

            ImGui.EndTable();
        }

        ImGui.Dummy(new Vector2(0, 2));

        bool showChange = canChangeCharacter?.Invoke() ?? true;

        const float okWidth     = 60f;
        const float changeWidth = 136f;
        const float gap         = 8f;
        Ui.CenterCursorForWidth(showChange ? okWidth + changeWidth + gap : okWidth);

        using (Styles.GoldButton())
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
