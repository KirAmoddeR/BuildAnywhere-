using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace BuildAnywhere;

public sealed class ModEntry : Mod
{
    private ModConfig Config = null!;
    private Harmony Harmony = null!;

    public override void Entry(IModHelper helper)
    {
        Config = helper.ReadConfig<ModConfig>();
        Harmony = new Harmony(ModManifest.UniqueID);
        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        ApplyPatches();
        Monitor.Log("BuildAnywhere loaded; enabled patches are listed in the log.", LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e) => ApplyPatches();

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        // Keep configuration live when the player edits config.json between days.
        Config = Helper.ReadConfig<ModConfig>();
    }

    private void ApplyPatches()
    {
        PatchBoolMethods(typeof(GameLocation), "CanPlantHere", nameof(AllowLocationAction), Config.AllowPlantingAnywhere);
        PatchBoolMethods(typeof(GameLocation), "CanPlantSeedsHere", nameof(AllowLocationAction), Config.AllowPlantingAnywhere);
        PatchBoolMethods(typeof(GameLocation), "CanPlantTreesHere", nameof(AllowLocationAction), Config.AllowPlantingAnywhere);
        PatchBoolMethods(typeof(GameLocation), "isTilePlaceable", nameof(AllowLocationAction), Config.AllowOutdoorFurniture);
    }

    private void PatchBoolMethods(Type type, string methodName, string prefixName, bool enabled)
    {
        if (!enabled) return;
        foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                     .Where(p => p.Name == methodName && p.ReturnType == typeof(bool)))
        {
            try
            {
                Harmony.Patch(method, prefix: new HarmonyMethod(typeof(ModEntry).GetMethod(prefixName,
                    BindingFlags.Static | BindingFlags.NonPublic)!));
                Monitor.Log($"Patched {type.FullName}.{method.Name}({method.GetParameters().Length} args)", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                Monitor.Log($"Couldn't patch {type.Name}.{methodName}: {ex.Message}", LogLevel.Warn);
            }
        }
    }

    // Returning true from a prefix skips the original method and accepts the action.
    private static bool AllowLocationAction(ref bool __result)
    {
        __result = true;
        return false;
    }
}
