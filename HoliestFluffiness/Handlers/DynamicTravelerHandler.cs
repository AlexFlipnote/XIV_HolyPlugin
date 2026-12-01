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

    public DynamicTravelerHandler(Configuration config, INamePlateGui namePlateGui, IDataManager dataManager, IPluginLog log)
    {
        this.config       = config;
        this.namePlateGui = namePlateGui;
        this.log          = log;
        worldSheet        = dataManager.GetExcelSheet<World>();
        namePlateGui.OnDataUpdate += OnNamePlateDataUpdate;
    }

    private void OnNamePlateDataUpdate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (!config.DynamicTravelerEnabled || broken) return;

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

            var homeRow = worldSheet?.GetRowOrDefault(homeWorld);
            if (homeRow == null) continue;

            var worldName = homeRow.Value.Name.ExtractText();

            var tag = new SeStringBuilder()
                .AddText(" «")
                .AddIcon(BitmapFontIcon.CrossWorld)
                .AddText(worldName)
                .AddText("» ")
                .Build();

            // Dalamud writes the tag through ClientStructs; when a patch breaks that sig the setter throws
            // on every nameplate every frame. Trip once and stay off until the next load.
            try { handler.FreeCompanyTag = tag; }
            catch (InvalidOperationException ex)
            {
                broken = true;
                FeatureFaults.Report("DynamicTraveler", ex, disabled: true);
                log.Warning(ex, "[HF] DynamicTraveler: Dalamud could not write the FC tag (ClientStructs sig broken by a patch); disabled until reload.");
                return;
            }
        }
    }

    public void Dispose()
    {
        namePlateGui.OnDataUpdate -= OnNamePlateDataUpdate;
    }
}
