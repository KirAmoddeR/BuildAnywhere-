using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace BuildAnywhere;

public sealed class ModEntry : Mod
{
    private ModConfig Config = null!;

    public override void Entry(IModHelper helper)
    {
        Config = helper.ReadConfig<ModConfig>();
        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        Monitor.Log("BuildAnywhere loaded. Feature patches are not enabled in this scaffold build.", LogLevel.Warn);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        Monitor.Log("BuildAnywhere configuration loaded. Runtime hooks for construction, crops, furniture and tents still need implementation and Android validation.", LogLevel.Info);
    }
}