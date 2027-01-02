using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private CancellationTokenSource? testAllCts;
    private CancellationTokenSource? accessoryCts;

    private static readonly string[] InfoItemLabels = ["Character", "Search info", "Private house", "Free Company", "FC house"];

    private void DrawLoginSection()
    {
        BeginSection("Login", "The title screen, the login queue, and what happens when you log in with a character.", filter: true);

        Feature("Character picker##charPicker", configuration.CharacterPickerOnMainMenu,
            v => configuration.CharacterPickerOnMainMenu = v, "Shows a character picker popup when you enter the main menu");

        if (BeginFeatureGroup("Title screen", "Less waiting around before you get to play.",
                configuration.LoginSkipLogo, configuration.PreloadTerritory, configuration.TitleMovieDisabled))
        {
            ConfigCheckbox(
                "Skip logo on launch##skiplogo",
                configuration.LoginSkipLogo,
                v => configuration.LoginSkipLogo = v,
                "Jumps straight to the title screen, skipping the intro movie");

            ConfigCheckbox(
                "Preload territory on character select##preloadterritory",
                configuration.PreloadTerritory,
                v => configuration.PreloadTerritory = v,
                "Starts loading the destination zone in the background while in the login queue");

            ConfigCheckbox(
                "Disable idle movie##titlemovie",
                configuration.TitleMovieDisabled,
                v => configuration.TitleMovieDisabled = v,
                "Prevents the intro video from playing on the title screen");
            EndFeature();
        }

        Feature("Congestion queue timer##queuetimer", configuration.QueueTimerEnabled, v => configuration.QueueTimerEnabled = v,
            "Adds a countdown to the \"server is currently congested\" dialog. The refresh rate is measured " +
            "while you wait, so it shows time since the queue started or last updated until it is known.");

        if (BeginFeatureGroup("Login info", "Information that will be shown when you login to a character.",
                configuration.ShowCharacterInfo, configuration.InfoEnabled, configuration.AdventurePlateEnabled,
                configuration.ShowPrivateHouseLocation, configuration.ShowFcHouseLocation))
        {
            DrawInfoOrderList();

            bool anyEnabled = configuration.ShowCharacterInfo
                || configuration.InfoEnabled
                || configuration.AdventurePlateEnabled
                || configuration.ShowPrivateHouseLocation
                || configuration.ShowFcHouseLocation;

            ImGui.BeginDisabled(!anyEnabled);

            SectionRow();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Show as");
            ImGui.SameLine();
            var loginDisplayModes = new[] { "Echo text", "Popup", "Toast" };
            ConfigCombo("##logininfodisplay", (int)configuration.LoginInfoDisplay, loginDisplayModes,
                v => configuration.LoginInfoDisplay = (LoginInfoDisplay)v, width: 120, padding: false,
                title: "Login info display mode", desc: "Echo text, popup, or toast");

            SectionRow();
            using (ButtonStyle())
            using (ImRaii.Disabled(configuration.LoginInfoOrder.SequenceEqual([0, 1, 2, 3, 4])))
            {
                if (Widgets.Button(FontAwesomeIcon.Undo, "Reset order##loginorder"))
                {
                    configuration.LoginInfoOrder = [0, 1, 2, 3, 4];
                    configuration.Save();
                }
            }

            ImGui.SameLine();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Play, "Test##loginall"))
                {
                    Async.CancelAndDispose(ref testAllCts);
                    testAllCts = new CancellationTokenSource();
                    var token = testAllCts.Token; // read now: a second click disposes the source before the task runs
                    Task.Run(() => loginInfoHandler.RunAsync(token, instant: true));
                }
            }
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("No-kill##nokill", configuration.NoKillEnabled,
                v =>
                {
                    configuration.NoKillEnabled = v;
                    noKillHandler.SetEnabled(v);
                },
                "Intercepts lobby errors and converts them to a reconnect attempt instead of closing the game."))
        {
            ImGui.BeginDisabled(!configuration.NoKillEnabled);
            ConfigCheckbox(
                "Disable popup on lobby error##nokillpopup",
                configuration.NoKillDisablePopup,
                v => configuration.NoKillDisablePopup = v);
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("Fashion accessory##accessoryenabled", configuration.AccessoryEnabled,
                v => configuration.AccessoryEnabled = v, "Puts on a fashion accessory of your choice when you log in."))
        {
            var accessoryEnabled = configuration.AccessoryEnabled;

            ImGui.BeginDisabled(!accessoryEnabled);

            SectionRow();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Play, "Test##accessory"))
                {
                    Async.CancelAndDispose(ref accessoryCts);
                    accessoryCts = new CancellationTokenSource();
                    var token = accessoryCts.Token;
                    Task.Run(() => accessoryHandler.RunAsync(token));
                }
            }

            ConfigInputText("Accessory name##accessoryname", configuration.AccessoryName,
                v => configuration.AccessoryName = v, width: 200);

            ImGui.EndDisabled();

            DrawRestrictionsSubsection(accessoryEnabled);
            EndFeature();
        }

        EndSection(10);
    }

    private bool loginOrderDirty;

    // One strip per item: checkbox and name, drag it anywhere past the checkbox to move it
    private void DrawInfoOrderList()
    {
        var order = configuration.LoginInfoOrder;
        const float pad = 6f;
        const float gap = 2f;
        var frameH = ImGui.GetFrameHeight();
        var rowH   = frameH + 6f;
        var step   = rowH + gap;

        SectionRow();
        var origin = ImGui.GetCursorScreenPos();
        var width  = MathF.Min(360f, featureRight - origin.X);
        var dl     = ImGui.GetWindowDrawList();

        int moveFrom = -1, moveTo = -1;

        for (int i = 0; i < order.Count; i++)
        {
            int slot   = order[i];
            var rowMin = origin + new Vector2(0, i * step);
            var rowMax = rowMin + new Vector2(width, rowH);
            var textX  = rowMin.X + pad + frameH + 8f;

            ImGui.SetCursorScreenPos(new Vector2(textX - 4f, rowMin.Y));
            ImGui.BeginGroup();

            // The id follows the slot, not the index, so the drag stays active as the row moves
            ImGui.InvisibleButton($"##logininfodrag{slot}", new Vector2(rowMax.X - textX + 4f, rowH));
            var hovered = ImGui.IsItemHovered();
            var active  = ImGui.IsItemActive();

            if (hovered || active) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNs);
            dl.AddRectFilled(rowMin, rowMax, ImGui.GetColorU32(Theme.Fade(hovered || active ? Theme.ColCardHov : Theme.ColCard)), UiConst.Rounding);
            if (active) dl.AddRectFilled(rowMin, rowMax, ImGui.GetColorU32(Theme.ColGoldSub), UiConst.Rounding);

            if (active)
            {
                var target = (int)MathF.Floor((ImGui.GetIO().MousePos.Y - origin.Y) / step);
                target = Math.Clamp(target, 0, order.Count - 1);
                if (target != i) { moveFrom = i; moveTo = target; }
            }
            if (ImGui.IsItemDeactivated() && loginOrderDirty)
            {
                loginOrderDirty = false;
                configuration.Save();
            }

            var midY = rowMin.Y + rowH / 2f;
            Widgets.Icon(dl, FontAwesomeIcon.GripVertical, new Vector2(rowMax.X - 14f, midY),
                hovered || active ? Theme.ColWhite : Theme.ColWhiteDim, 0.75f);

            bool enabled = slot switch
            {
                0 => configuration.ShowCharacterInfo,
                1 => configuration.AdventurePlateEnabled,
                2 => configuration.ShowPrivateHouseLocation,
                3 => configuration.InfoEnabled,
                4 => configuration.ShowFcHouseLocation,
                _ => false,
            };
            var label = InfoItemLabels[slot];
            dl.AddText(new Vector2(textX, midY - ImGui.GetTextLineHeight() / 2f),
                ImGui.GetColorU32(enabled ? Theme.ColWhite : Theme.ColWhiteDim), label);

            ImGui.SetCursorScreenPos(new Vector2(rowMin.X + pad, rowMin.Y + (rowH - frameH) / 2f));
            using (CheckboxStyle())
            {
                bool newEnabled = enabled;
                if (ImGui.Checkbox($"##logininfocheck{slot}", ref newEnabled) && newEnabled != enabled)
                {
                    switch (slot)
                    {
                        case 0: configuration.ShowCharacterInfo          = newEnabled; break;
                        case 1: configuration.AdventurePlateEnabled      = newEnabled; break;
                        case 2: configuration.ShowPrivateHouseLocation   = newEnabled; break;
                        case 3: configuration.InfoEnabled                = newEnabled; break;
                        case 4: configuration.ShowFcHouseLocation        = newEnabled; break;
                    }
                    configuration.Save();
                }
            }

            ImGui.EndGroup();
            Anchor($"logininfo{slot}", $"Login info: {label}", "Shown when logging in with a character");
        }

        // Applied after the loop so the list is not mutated mid-draw; saved once the drag is released
        if (moveFrom >= 0)
        {
            var moved = order[moveFrom];
            order.RemoveAt(moveFrom);
            order.Insert(moveTo, moved);
            loginOrderDirty = true;
        }

        // Claim the list's full area in the layout
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, order.Count * step - gap));
        ImGui.Dummy(new Vector2(0, 4));
    }

    private void DrawRestrictionsSubsection(bool enabled)
    {
        SubsectionLabel("Restrictions", "When to leave the accessory off.");
        ImGui.BeginDisabled(!enabled);
        ConfigInputInt("Stop if N or fewer free inventory slots (0-140)##max", configuration.AccessoryInventory, 0, 140,
            v => configuration.AccessoryInventory = v, hint: "(0 = skip check)",
            desc: "Accessory equip is skipped if you have this many free inventory slots or fewer");

        ConfigInputInt("Stop if N or more free inventory slots (0-140)##min", configuration.AccessoryInventoryMin, 0, 140,
            v => configuration.AccessoryInventoryMin = v, hint: "(0 = skip check)",
            desc: "Accessory equip is skipped if you have this many free inventory slots or more");

        RowGap(4);
        Ui.DimmedText("Characters listed here will bypass all restrictions.");
        int removeIdx = -1;
        for (int i = 0; i < configuration.AccessoryWhitelist.Count; i++)
        {
            SectionRow();
            if (Widgets.RowIcon($"accessoryremove{i}", FontAwesomeIcon.Times, "Remove from the list", Theme.ColRed))
                removeIdx = i;
            ImGui.SameLine(0, 6);
            ImGui.TextUnformatted(configuration.AccessoryWhitelist[i]);
        }
        if (removeIdx >= 0)
        {
            configuration.AccessoryWhitelist.RemoveAt(removeIdx);
            configuration.Save();
        }

        SectionRow();
        var player = objectTable.LocalPlayer;
        ImGui.BeginDisabled(player == null);
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.UserPlus, "Add current character"))
            {
                var key = Player.CharacterKey(player!);
                if (!configuration.AccessoryWhitelist.Contains(key))
                {
                    configuration.AccessoryWhitelist.Add(key);
                    configuration.Save();
                }
            }
        }
        ImGui.EndDisabled();

        ImGui.EndDisabled();
    }
}
