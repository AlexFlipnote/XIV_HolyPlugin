using System.Linq;
using Dalamud.Plugin;

namespace HoliestFluffiness;

// Checks on other installed plugins
internal static class InstalledPlugins
{
    internal static bool IsLoaded(IDalamudPluginInterface pluginInterface, string internalName) =>
        pluginInterface.InstalledPlugins.Any(p => p.InternalName == internalName && p.IsLoaded);
}
