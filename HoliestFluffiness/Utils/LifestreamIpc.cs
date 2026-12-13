using Dalamud.Plugin;

namespace HoliestFluffiness;

// Lifestream plugin name and the IPC gates we call on it
internal static class LifestreamIpc
{
    internal const string PluginName = "Lifestream";

    internal const string IsBusy                        = "Lifestream.IsBusy";
    internal const string Abort                         = "Lifestream.Abort";
    internal const string ChangeCharacter               = "Lifestream.ChangeCharacter";
    internal const string GoToHousingAddress            = "Lifestream.GoToHousingAddress";
    internal const string HousingAethernetTeleportById  = "Lifestream.HousingAethernetTeleportById";
    internal const string GetActiveResidentialAetheryte = "Lifestream.GetActiveResidentialAetheryte";

    internal static readonly string[] All =
    [
        IsBusy, Abort, ChangeCharacter, GoToHousingAddress, HousingAethernetTeleportById, GetActiveResidentialAetheryte,
    ];

    internal static bool IsLoaded(IDalamudPluginInterface pi) => InstalledPlugins.IsLoaded(pi, PluginName);
}
