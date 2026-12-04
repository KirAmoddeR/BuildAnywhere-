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
    private readonly HashSet<MethodBase> Patched = new();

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
        PatchLocationRule("CanPlantSeedsHere", Config.AllowPlantingAnywhere);
        PatchLocationRule("CanPlantTreesHere", Config.AllowPlantingAnywhere);
        PatchLocationRule("SeedsIgnoreSeasonsHere", Config.AllowPlantingAnywhere);
    }

    private void PatchLocationRule(string methodName, bool enabled)
    {
        if (!enabled) return;

        MethodInfo prefix = typeof(ModEntry).GetMethod(
            nameof(AllowLocationRule),
            BindingFlags.Static | BindingFlags.NonPublic
        )!;

        foreach (MethodInfo target in typeof(GameLocation).GetMethods(
                     BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                 .Where(method => method.Name == methodName && method.ReturnType == typeof(bool)))
        {
            if (!Patched.Add(target)) continue;
            try
            {
                Harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Monitor.Log($"Planting rule enabled: GameLocation.{methodName}.", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                Patched.Remove(target);
                Monitor.Log($"Couldn't patch {methodName}: {ex.Message}", LogLevel.Warn);
            }
        }
    }

    private static bool AllowLocationRule(ref bool __result)
    {
        __result = true;
        return false;
    }
}
