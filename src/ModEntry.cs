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
        ApplyPatches();
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        Monitor.Log("BuildAnywhere initialized.", LogLevel.Info);
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        Config = Helper.ReadConfig<ModConfig>();
        ApplyPatches();
    }

    private void ApplyPatches()
    {
        PatchBoolMethods(typeof(GameLocation), "CanPlantHere", Config.AllowPlantingAnywhere);
        PatchBoolMethods(typeof(GameLocation), "CanPlantSeedsHere", Config.AllowPlantingAnywhere);
        PatchBoolMethods(typeof(GameLocation), "CanPlantTreesHere", Config.AllowPlantingAnywhere);
        PatchBoolMethods(typeof(GameLocation), "IsBuildableLocation", Config.AllowBuildingAnywhere);
    }

    private void PatchBoolMethods(Type type, string methodName, bool enabled)
    {
        if (!enabled) return;

        MethodInfo prefix = typeof(ModEntry).GetMethod(
            nameof(AcceptLocationRule),
            BindingFlags.Static | BindingFlags.NonPublic
        )!;

        foreach (MethodInfo target in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                     .Where(method => method.Name == methodName && method.ReturnType == typeof(bool)))
        {
            try
            {
                if (HarmonyLib.Harmony.GetPatchInfo(target)?.Prefixes.Any(patch => patch.owner == ModManifest.UniqueID) == true)
                    continue;

                Harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Monitor.Log($"Enabled {methodName} override ({target.GetParameters().Length} parameters).", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                Monitor.Log($"Patch failed for {type.Name}.{methodName}: {ex}", LogLevel.Warn);
            }
        }
    }

    private static bool AcceptLocationRule(ref bool __result)
    {
        __result = true;
        return false;
    }
}
