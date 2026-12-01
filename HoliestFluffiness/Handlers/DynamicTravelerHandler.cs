using System;
using System.Collections.Generic;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness.Handlers;

public sealed unsafe class DynamicTravelerHandler : IDisposable
{
    private readonly Configuration       config;
    private readonly INamePlateGui       namePlateGui;
    private readonly ExcelSheet<World>?  worldSheet;
    private readonly IPluginLog          log;
    private bool                         broken;

    // Built once per home world; the nameplate update runs for every cross-world player on screen
    private readonly Dictionary<uint, SeString> tags = [];
    private bool subscribed;

    public DynamicTravelerHandler(Configuration config, INamePlateGui namePlateGui, IDataManager dataManager, IPluginLog log)
    {
        this.config       = config;
        this.namePlateGui = namePlateGui;
        this.log          = log;
        worldSheet        = dataManager.GetExcelSheet<World>();
        config.Saved     += SyncSubscription;
        SyncSubscription(redraw: false); // may run off the game thread at load, and nothing is tagged yet
    }

    // Dalamud builds nameplate update contexts for every plate whenever anyone is subscribed, so only
    // subscribe while the feature is on. The redraw applies or clears the tags straight away.
    private void SyncSubscription() => SyncSubscription(redraw: true);

    private void SyncSubscription(bool redraw)
    {
        var want = config.DynamicTravelerEnabled && !broken;
        if (want == subscribed) return;
        subscribed = want;
        if (want) namePlateGui.OnDataUpdate += OnNamePlateDataUpdate;
        else      namePlateGui.OnDataUpdate -= OnNamePlateDataUpdate;
        if (redraw) namePlateGui.RequestRedraw();
    }

    private void OnNamePlateDataUpdate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (!config.DynamicTravelerEnabled || broken) return; // stale event before the unsubscribe lands

        foreach (var handler in handlers)
        {
            if (handler.NamePlateKind != NamePlateKind.PlayerCharacter) continue;

            var player = handler.PlayerCharacter;
            if (player == null) continue;

            var chara = (BattleChara*)player.Address;
            if (chara == null) continue;

            var homeWorld    = chara->Character.HomeWorld;
            var currentWorld = chara->Character.CurrentWorld;
            if (homeWorld == currentWorld) continue;

            if (!tags.TryGetValue(homeWorld, out var tag))
            {
                var homeRow = worldSheet?.GetRowOrDefault(homeWorld);
                if (homeRow == null) continue;

                tag = new SeStringBuilder()
                    .AddText(" «")
                    .AddIcon(BitmapFontIcon.CrossWorld)
                    .AddText(homeRow.Value.Name.ExtractText())
                    .AddText("» ")
                    .Build();
                tags[homeWorld] = tag;
            }

            // Dalamud writes the tag through ClientStructs; when a patch breaks that sig the setter throws
            // on every nameplate every frame. Trip once and stay off until the next load.
            try { handler.FreeCompanyTag = tag; }
            catch (InvalidOperationException ex)
            {
                broken = true;
                FeatureFaults.Report("DynamicTraveler", ex, disabled: true);
                SyncSubscription();
                log.Warning(ex, "[HF] DynamicTraveler: Dalamud could not write the FC tag (ClientStructs sig broken by a patch); disabled until reload.");
                return;
            }
        }
    }

    public void Dispose()
    {
        config.Saved -= SyncSubscription;
        if (subscribed) namePlateGui.OnDataUpdate -= OnNamePlateDataUpdate;
    }
}
