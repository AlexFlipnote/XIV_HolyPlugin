using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Social page: the pat counter, its rewards and the combo
public partial class ConfigWindow
{
    private readonly PatHandler patHandler;

    private void DrawPatSettings()
    {
        if (!BeginFeatureGroup("Pats and hugs",
                "Counts the pats, dotes and hugs other players give you, per character. See the totals with /pats." +
                (patHandler.IsAvailable ? "" : " Unavailable right now: the game function could not be hooked."),
                configuration.PatTrackPats, configuration.PatTrackDotes, configuration.PatTrackHugs)) return;

        ImGui.BeginDisabled(!patHandler.IsAvailable);
        ConfigCheckbox("Track pats##pattrackpats", configuration.PatTrackPats, v => configuration.PatTrackPats = v);
        ConfigCheckbox("Track dotes##pattrackdotes", configuration.PatTrackDotes, v => configuration.PatTrackDotes = v);
        ConfigCheckbox("Track hugs and embraces##pattrackhugs", configuration.PatTrackHugs, v => configuration.PatTrackHugs = v);
        ImGui.EndDisabled();

        RowGap();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.FileImport, "Import from Pat Me##patimport"))
                Toasts.Show("Pat Me import", patHandler.ImportPatMe());
        }
        Ui.TooltipOnHover("Copies your totals over from the Pat Me plugin. The higher number is kept, so importing twice is fine.");

        NestedLabel("Our own overlay", "What you see when someone gives you pats, dotes or hugs. Use this, the vanilla style, or both.");
        ImGui.Indent(NestedIndent);
        ImGui.BeginDisabled(!configuration.PatAny);
        ConfigCheckbox("Show the combo##patcomboshow", configuration.PatComboShow, v => configuration.PatComboShow = v,
            "Big text from the first one, with a line that runs out when nobody keeps it going. Counts from x2.");
        ConfigCheckbox("Show who did it##patfeed", configuration.PatFeedShow, v => configuration.PatFeedShow = v,
            "\"+1 Name\" lines to the right of the combo. Each one is gone after 5 seconds, with 5 at most.");
        ConfigCheckbox("Show your total##pattotal", configuration.PatTotalShow, v => configuration.PatTotalShow = v,
            "Your lifetime total under the combo, going up with every one you get. Shows for a moment on single ones too.");
        ConfigCheckbox("Milestone splash##patmilestonetext", configuration.PatMilestoneText, v => configuration.PatMilestoneText = v,
            "Big sparkly text at 5, 15 and every 25.");
        ConfigCheckbox("Play combo sounds##patcombosound", configuration.PatComboSound, v => configuration.PatComboSound = v,
            "Each one sounds a step higher than the last, with a finish when the combo is over.");

        ImGui.BeginDisabled(!configuration.PatComboAny && !configuration.PatGivenCombo);
        ConfigSliderInt("Combo window (s)##patcombowindow", configuration.PatComboWindowSeconds, 1, 15,
            v => configuration.PatComboWindowSeconds = v,
            hint: "(default 4)", desc: "How long you have until the next one before the combo is over.");
        ConfigSliderFloat("Volume##patcombovol", configuration.PatComboVolume * 100f, 0f, 100f,
            v => configuration.PatComboVolume = v / 100f, format: "%.0f%%");
        ImGui.EndDisabled();

        ImGui.BeginDisabled(!configuration.PatComboAny && !configuration.PatFeedShow && !configuration.PatTotalShow);
        RowGap();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, "Test combo##patcombotest")) patHandler.TestCombo();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!configuration.PatMilestoneText);
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, "Test splash##patsplashtest")) patHandler.TestSplash();
        }
        ImGui.EndDisabled();

        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);

        NestedLabel("Size and position", "For our own pats overlay.");
        ImGui.Indent(NestedIndent);
        ImGui.BeginDisabled(!configuration.PatAny);
        ConfigSliderFloat("Combo size##patscale", configuration.PatTextScale, 0.3f, 3f,
            v => configuration.PatTextScale = v, format: "%.2fx");
        ConfigSliderFloat("+1 name size##patfeedscale", configuration.PatFeedScale, 0.3f, 3f,
            v => configuration.PatFeedScale = v, format: "%.2fx");
        ConfigSliderFloat("Milestone splash size##patsplashscale", configuration.PatSplashScale, 0.3f, 3f,
            v => configuration.PatSplashScale = v, format: "%.2fx");
        ConfigSliderFloat("Height on screen##patheight", configuration.PatTextHeight * 100f, 5f, 90f,
            v => configuration.PatTextHeight = v / 100f, format: "%.0f%% from top");
        RowGap();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Undo, "Reset sizes to default##patsizereset"))
            {
                configuration.PatTextScale   = Configuration.DefaultPatTextScale;
                configuration.PatFeedScale   = Configuration.DefaultPatFeedScale;
                configuration.PatSplashScale = Configuration.DefaultPatSplashScale;
                configuration.PatTextHeight  = Configuration.DefaultPatTextHeight;
                configuration.Save();
            }
        }

        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);

        NestedLabel("Vanilla style", "Your pats in the same pop-ups the game itself uses.");
        ImGui.Indent(NestedIndent);
        ImGui.BeginDisabled(!configuration.PatAny);
        ConfigCheckbox("Fly text##patflytext", configuration.PatFlyText, v => configuration.PatFlyText = v,
            "Pops up over your character like a damage number, with your total.");
        ImGui.BeginDisabled(!configuration.PatFlyText);
        ConfigCheckbox("Names in fly text##patflytextnames", configuration.PatFlyTextNames, v => configuration.PatFlyTextNames = v);
        ImGui.EndDisabled();
        ConfigCheckbox("Milestone notice##patmilestonetoast", configuration.PatMilestoneToast, v => configuration.PatMilestoneToast = v,
            "The game's own quest style notice at 5, 15 and every 25.");
        RowGap();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, "Test vanilla##patvanillatest")) patHandler.TestVanilla();
        }
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);

        NestedLabel("Over other people's heads",
            "For the pats, dotes and hugs you give. With any of these on, it also remembers how many you've given each person.");
        ImGui.Indent(NestedIndent);
        ImGui.BeginDisabled(!configuration.PatAny);
        ConfigCheckbox("Combo over their head##patgivenshow", configuration.PatGivenShow, v => configuration.PatGivenShow = v,
            "A smaller combo above whoever you're patting. Uses the combo window from above.");
        ConfigCheckbox("Total over their head##patgiventotal", configuration.PatGivenTotal, v => configuration.PatGivenTotal = v,
            "How many you've given this person, ever.");
        ConfigCheckbox("Fly text over their head##patgivenfly", configuration.PatGivenFlyText, v => configuration.PatGivenFlyText = v,
            "The game's own fly text on them, with how many you've given. Players only, plus the odd NPC that can fight.");
        ConfigCheckbox("Play combo sounds when giving##patgivensound", configuration.PatGivenSound, v => configuration.PatGivenSound = v,
            "The same sounds and volume as your own combo.");
        ConfigSliderFloat("Over their head size##patgivenscale", configuration.PatGivenScale, 0.2f, 2f,
            v => configuration.PatGivenScale = v, format: "%.2fx", hint: "(default 0.60)");
        ImGui.BeginDisabled(!configuration.PatGivenAny);
        RowGap();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, "Test on yourself##patgiventest")) patHandler.TestGiven();
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);
        EndFeature();
    }
}
