namespace BuildAnywhere;

public sealed class ModConfig
{
    public bool AllowBuildingAnywhere { get; set; } = true;
    public bool AllowTillingAnywhere { get; set; } = true;
    public bool AllowPlantingAnywhere { get; set; } = true;
    public bool AllowCropsOutsideSeason { get; set; } = true;
    public bool PreserveTilledSoilOutsideFarm { get; set; } = true;
    public bool AllowOutdoorFurniture { get; set; } = true;
    public bool AllowBedsAndFridgesOutdoors { get; set; } = true;
    public bool InfinitePlayerTentUse { get; set; } = true;
    public bool AllowSleepingInLinusTent { get; set; } = true;
    public bool AllowSpawningInLinusTent { get; set; } = false;
}