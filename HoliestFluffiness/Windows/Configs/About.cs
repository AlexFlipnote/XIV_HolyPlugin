using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private void DrawAboutSection()
    {
        BeginSection("About", "A custom plugin made mostly for our FC, but shared to others too.");
        SectionRow();
        DimWrapped(
            "The plugin is named after our Free Company, when no existing plugin did exactly what we needed, " +
            "building our own felt like the natural next step, so we named it after home. " +
            "The gold-and-dark palette is pulled straight from our FC colours, because the plugin is part of the " +
            "experience and should look the part. As for why it exists: we have too many alts and other plugins " +
            "couldn't keep up with how we play, so we took matters into our own hands.");
        SectionRow();
        DimWrapped(
            "A lot of what's bundled here resembles other standalone plugins you may already know. Rather than " +
            "installing a dozen small plugins that each do one simple job, we folded them into one, cutting down " +
            "on boilerplate, reducing RAM and CPU usage, and keeping the overall code quality higher for better " +
            "performance across the board.");

        SubsectionLabel("Optional 3rd party plugins");
        DrawOptionalPlugin("Lifestream", LifestreamIpc.IsLoaded(),
            "Enables switching to characters and travelling to housing plots directly from this plugin.",
            "Install Lifestream to enable character switching and housing plot travel.");
        DrawOptionalPlugin("Wotsit", InstalledPlugins.IsLoaded(pluginInterface, WotsitHandler.PluginName),
            "Finds our commands and settings in its search, once you turn that on in Client.",
            "Install Wotsit to find our commands and settings from its search.");

        SubsectionLabel("Developer");
        SectionRow();
        ImGui.TextUnformatted("AlexFlipnote");
        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.ExternalLinkAlt, "GitHub##about"))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/AlexFlipnote/XIV_HolyPlugin") { UseShellExecute = true });
        }

        SubsectionLabel("Changelog", "What changed in the last few releases, and why.");
        DrawChangelog();

        SubsectionLabel("Make it yours",
            "You read all the way down here, so here's your reward: a couple of knobs to make the plugin look how you like.");

        ConfigCheckbox(
            "Disable custom theme##themecustom",
            configuration.ThemeDisableCustom,
            v => configuration.ThemeDisableCustom = v,
            "Off keeps our gold-and-dark FC palette. Turn it on to fall back to your default Dalamud theme.");

        ConfigSliderFloat("Window opacity##themeopacity", configuration.ThemeOpacity, 0.30f, 1.00f,
            v => configuration.ThemeOpacity = v,
            format: "%.2f", hint: "(1.00 = solid)",
            desc: "Fades the window backgrounds so you can see through them. Text and highlights stay solid.");

        EndSection(10);
    }

    private static void DrawOptionalPlugin(string name, bool loaded, string does, string missing)
    {
        SectionRow();
        Ui.ColoredText(loaded ? Theme.ColGreen : Theme.ColRed, name);
        ImGui.SameLine();
        DimWrapped(loaded ? does : missing);
    }

    // Newest release starts open, the rest collapsed. The installed version is gold, so it is obvious
    // how far behind (or ahead, on a dev build) the running copy is.
    private void DrawChangelog()
    {
        var entries = Changelog.Entries;
        if (entries.Count == 0)
        {
            SectionRow();
            DimWrapped("The changelog is bundled into release builds. Run 'make changelog' before building to include it in a local build.");
            return;
        }

        var installed = pluginInterface.Manifest.AssemblyVersion;
        for (var i = 0; i < entries.Count; i++)
        {
            var e           = entries[i];
            var isInstalled = Changelog.IsVersion(e.Tag, installed);

            SectionRow();
            var note = e.Date?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "";
            if (isInstalled) note = $"Installed   {note}";
            if (i == 0) note = $"Latest   {note}";

            if (!Widgets.Foldout($"changelog_{e.Tag}", e.Tag, i == 0, note, isInstalled ? Theme.ColGold : null, 8f)) continue;
            ImGui.Indent(20f);
            DrawReleaseNotes(e);
            ImGui.Unindent(20f);
        }
    }

    private static void DrawReleaseNotes(ChangelogEntry e)
    {
        if (e.Lines.Count == 0)
        {
            SectionRow();
            Ui.DimmedText("No notes for this release.");
            ImGui.Dummy(new Vector2(0, 4));
            return;
        }

        foreach (var (kind, text) in e.Lines)
        {
            switch (kind)
            {
                case ChangelogLineKind.Gap:
                    ImGui.Dummy(new Vector2(0, 2));
                    break;
                case ChangelogLineKind.Heading:
                    SectionRow();
                    Ui.GoldText(text);
                    break;
                case ChangelogLineKind.Bullet:
                    SectionRow();
                    ImGui.Bullet();
                    ImGui.SameLine();
                    DimWrapped(text);
                    break;
                default:
                    SectionRow();
                    DimWrapped(text);
                    break;
            }
        }
        ImGui.Dummy(new Vector2(0, 6));
    }
}
