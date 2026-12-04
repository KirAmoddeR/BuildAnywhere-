using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.LocationContexts;
using StardewValley.Objects;
using StardewValley.Network;
using StardewValley.Tools;
using StardewValley.TerrainFeatures;

namespace BuildAnywhere;

public sealed class ModEntry : Mod
{
    private static ModEntry? Instance;
    private static readonly HashSet<(GameLocation Location, int X, int Y)> TemporaryDiggableTiles = new();
    private static readonly MethodInfo? TilesAffectedMethod = AccessTools.Method(typeof(Tool), "tilesAffected");
    private static (GameLocation? Location, Furniture? Furniture) CurrentFurnitureValidation;
    private static GameLocation? CurrentBuildingValidationLocation;

    private ModConfig Config = new();
    private Harmony Harmony = null!;
    private readonly HashSet<MethodBase> PatchedMethods = new();

    public override void Entry(IModHelper helper)
    {
        Instance = this;
        Config = helper.ReadConfig<ModConfig>();
        Harmony = new Harmony(ModManifest.UniqueID);

        ApplyPatches();
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
        helper.Events.Player.Warped += OnWarped;
        helper.Events.Content.AssetRequested += OnAssetRequested;

        Monitor.Log(Helper.Translation.Get("mod-loaded"), LogLevel.Info);
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        Config = Helper.ReadConfig<ModConfig>();
        ApplyBuildingSettingsToLoadedLocations();
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        ApplyBuildingSettingsToLoadedLocations();
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        ApplyBuildingSettings(e.NewLocation);
    }

    private void ApplyBuildingSettingsToLoadedLocations()
    {
        if (!Context.IsWorldReady)
            return;

        foreach (GameLocation location in Game1.locations)
            ApplyBuildingSettings(location);
    }

    private void ApplyBuildingSettings(GameLocation location)
    {
        if (location == null || !location.IsOutdoors)
            return;

        SetMapProperty(location, "CanBuildHere", Config.AllowBuildingAnywhere);
        SetMapProperty(location, "LooserBuildRestrictions", Config.AllowBuildingAnywhere);

        string activeKey = $"{ModManifest.UniqueID}/OriginalAlwaysActive";
        if (Config.AllowBuildingAnywhere)
        {
            if (!location.modData.ContainsKey(activeKey))
                location.modData[activeKey] = location.isAlwaysActive.Value ? "true" : "false";

            // Stardew Valley 1.6 synchronizes locations containing buildings only when
            // they're marked always-active. This is also needed for multiplayer builds.
            location.isAlwaysActive.Value = true;
        }
        else if (location.modData.TryGetValue(activeKey, out string? originalActive))
        {
            location.isAlwaysActive.Value = string.Equals(originalActive, "true", StringComparison.OrdinalIgnoreCase);
            location.modData.Remove(activeKey);
        }
    }

    private void SetMapProperty(GameLocation location, string propertyName, bool enabled)
    {
        string key = $"{ModManifest.UniqueID}/OriginalMapProperty/{propertyName}";
        if (enabled)
        {
            if (!location.modData.ContainsKey(key))
            {
                if (location.Map.Properties.TryGetValue(propertyName, out var originalValue))
                    location.modData[key] = "present:" + originalValue;
                else
                    location.modData[key] = "missing";
            }

            location.Map.Properties[propertyName] = "T";
        }
        else if (location.modData.TryGetValue(key, out string? original))
        {
            if (original.StartsWith("present:", StringComparison.Ordinal))
                location.Map.Properties[propertyName] = original["present:".Length..];
            else
                location.Map.Properties.Remove(propertyName);

            location.modData.Remove(key);
        }
    }

    private void ApplyPatches()
    {
        // Stardew Valley 1.6.15 uses integer crop/sapling IDs and three arguments here.
        // The previous string/out-parameter signatures never matched the game methods,
        // so the planting prefixes were silently never installed.
        PatchLocationOverrides(
            "CanPlantSeedsHere",
            new[] { typeof(int), typeof(int), typeof(int) },
            nameof(CanPlantSeedsPrefix)
        );
        PatchLocationOverrides(
            "CanPlantTreesHere",
            new[] { typeof(int), typeof(int), typeof(int) },
            nameof(CanPlantTreesPrefix)
        );
        // HoeDirt performs a second farm-only validation after GameLocation has
        // accepted the seed. Scope the farm flag only while the vanilla validation
        // and planting methods execute, then restore it immediately.
        PatchSingle(
            AccessTools.Method(typeof(HoeDirt), "canPlantThisSeedHere"),
            prefixName: nameof(BeginOutdoorPlantingPrefix),
            postfixName: nameof(EndOutdoorPlantingPostfix),
            finalizerName: nameof(EndOutdoorPlantingFinalizer)
        );
        PatchSingle(
            AccessTools.Method(typeof(HoeDirt), "plant"),
            prefixName: nameof(BeginOutdoorPlantingPrefix),
            postfixName: nameof(EndOutdoorPlantingPostfix),
            finalizerName: nameof(EndOutdoorPlantingFinalizer)
        );
        PatchLocationOverrides(
            "SeedsIgnoreSeasonsHere",
            Type.EmptyTypes,
            nameof(SeedsIgnoreSeasonsPrefix)
        );
        PatchLocationOverrides(
            "GetDirtDecayChance",
            new[] { typeof(Vector2) },
            nameof(DirtDecayPrefix)
        );
        PatchLocationOverrides(
            "IsBuildableLocation",
            Type.EmptyTypes,
            nameof(BuildableLocationPrefix)
        );
        PatchLocationOverrides(
            "isTilePlaceable",
            new[] { typeof(Vector2), typeof(bool) },
            nameof(OutdoorFurnitureTilePlaceablePrefix)
        );
        PatchLocationOverrides(
            "CanPlaceThisFurnitureHere",
            new[] { typeof(Furniture) },
            nameof(FurniturePlacementPrefix)
        );
        PatchLocationOverrides(
            "checkAction",
            new[] { typeof(xTile.Dimensions.Location), typeof(xTile.Dimensions.Rectangle), typeof(Farmer) },
            nameof(LinusTentSleepPrefix)
        );

        PatchSingle(
            AccessTools.Method(typeof(GameLocation), "isBuildable", new[] { typeof(Vector2), typeof(bool) }),
            nameof(IsBuildablePrefix)
        );
        PatchSingle(
            AccessTools.Method(typeof(Furniture), nameof(Furniture.canBePlacedHere), new[] { typeof(GameLocation), typeof(Vector2), typeof(CollisionMask), typeof(bool) }),
            prefixName: nameof(BeginOutdoorFurnitureValidationPrefix),
            finalizerName: nameof(EndOutdoorFurnitureValidationFinalizer)
        );
        PatchSingle(
            AccessTools.Method(typeof(GameLocation), "isTilePlaceable", new[] { typeof(Vector2), typeof(bool) }),
            nameof(OutdoorFurnitureTilePlaceablePrefix)
        );
        PatchFurnitureOverrides(
            "GetAdditionalFurniturePlacementStatus",
            new[] { typeof(GameLocation), typeof(int), typeof(int), typeof(Farmer) },
            nameof(OutdoorFurnitureAdditionalStatusPrefix)
        );
        PatchSingle(
            AccessTools.Method(typeof(StardewValley.Object), nameof(StardewValley.Object.canBePlacedHere), new[] { typeof(GameLocation), typeof(Vector2), typeof(CollisionMask), typeof(bool) }),
            nameof(OutdoorMiniFridgeCanBePlacedPrefix)
        );
        PatchSingle(
            AccessTools.Method(typeof(GameLocation), "doesTileHaveProperty", new[] { typeof(int), typeof(int), typeof(string), typeof(string), typeof(bool) }),
            nameof(FakeDiggablePrefix)
        );
        PatchSingle(
            AccessTools.Method(typeof(Hoe), nameof(Hoe.DoFunction), new[] { typeof(GameLocation), typeof(int), typeof(int), typeof(int), typeof(Farmer) }),
            nameof(BeginHoeDoFunctionPrefix),
            finalizerName: nameof(EndHoeDoFunctionFinalizer)
        );
        PatchSingle(
            AccessTools.Method(typeof(StardewValley.Object), nameof(StardewValley.Object.placementAction), new[] { typeof(GameLocation), typeof(int), typeof(int), typeof(Farmer) }),
            prefixName: nameof(OutdoorMiniFridgePlacementPrefix)
        );
        PatchSingle(
            AccessTools.Method(typeof(Farmer), "reduceActiveItemByOne", Type.EmptyTypes),
            nameof(PreserveTentKitPrefix)
        );
        PatchSingle(
            AccessTools.Method(typeof(Multiplayer), "_receivePassoutRequest", new[] { typeof(Farmer) }),
            prefixName: nameof(ForceLinusRespawnPrefix),
            finalizerName: nameof(RestoreSleepLocationFinalizer)
        );
    }

    private void PatchLocationOverrides(string methodName, Type[] argumentTypes, string prefixName)
    {
        IEnumerable<Type> types;
        try
        {
            types = typeof(GameLocation).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.OfType<Type>();
        }

        foreach (Type type in types)
        {
            if (!typeof(GameLocation).IsAssignableFrom(type))
                continue;

            MethodInfo? target;
            try
            {
                target = AccessTools.DeclaredMethod(type, methodName, argumentTypes);
            }
            catch
            {
                continue;
            }

            if (target == null || target.IsAbstract)
                continue;

            PatchSingle(target, prefixName);
        }
    }

    private void PatchFurnitureOverrides(string methodName, Type[] argumentTypes, string prefixName)
    {
        IEnumerable<Type> types;
        try
        {
            types = typeof(Furniture).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.OfType<Type>();
        }

        foreach (Type type in types)
        {
            if (!typeof(Furniture).IsAssignableFrom(type))
                continue;

            MethodInfo? target;
            try
            {
                target = AccessTools.DeclaredMethod(type, methodName, argumentTypes);
            }
            catch
            {
                continue;
            }

            if (target == null || target.IsAbstract)
                continue;

            PatchSingle(target, prefixName);
        }
    }

    private void PatchSingle(
        MethodBase? target,
        string? prefixName = null,
        string? postfixName = null,
        string? finalizerName = null
    )
    {
        if (target == null || !PatchedMethods.Add(target))
            return;

        try
        {
            Harmony.Patch(
                target,
                prefix: prefixName == null ? null : new HarmonyMethod(AccessTools.Method(typeof(ModEntry), prefixName)),
                postfix: postfixName == null ? null : new HarmonyMethod(AccessTools.Method(typeof(ModEntry), postfixName)),
                finalizer: finalizerName == null ? null : new HarmonyMethod(AccessTools.Method(typeof(ModEntry), finalizerName))
            );
            Monitor.Log($"Patched {target.DeclaringType?.Name}.{target.Name}.", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            PatchedMethods.Remove(target);
            Monitor.Log($"Patch failed for {target.DeclaringType?.Name}.{target.Name}: {ex}", LogLevel.Warn);
        }
    }

    private static bool IsLocationAlwaysActive(GameLocation location)
    {
        return !Game1.IsMultiplayer || location.isAlwaysActive.Value;
    }

    private static bool CanPlantSeedsPrefix(
        GameLocation __instance,
        int cropIndex,
        int tileX,
        int tileY,
        ref bool __result
    )
    {
        if (Instance?.Config.AllowPlantingAnywhere != true || !__instance.IsOutdoors)
            return true;

        // Let the vanilla planting code validate the seed and the target HoeDirt.
        // This method only controls whether this location permits planting.
        __result = __instance.isTileOnMap(tileX, tileY)
            && !__instance.isWaterTile(tileX, tileY);
        return false;
    }

    private static bool CanPlantTreesPrefix(
        GameLocation __instance,
        int saplingIndex,
        int tileX,
        int tileY,
        ref bool __result
    )
    {
        if (Instance?.Config.AllowPlantingAnywhere != true || !__instance.IsOutdoors)
            return true;

        __result = __instance.isTileOnMap(tileX, tileY)
            && !__instance.isWaterTile(tileX, tileY);
        return false;
    }

    private static void BeginOutdoorPlantingPrefix(
        object[] __args,
        out (GameLocation? Location, bool WasFarm) __state
    )
    {
        __state = (null, false);
        if (Instance?.Config.AllowPlantingAnywhere != true)
            return;

        Farmer? farmer = __args.OfType<Farmer>().FirstOrDefault();
        GameLocation? location = farmer?.currentLocation ?? Game1.currentLocation;
        if (location == null || !location.IsOutdoors || location.isFarm.Value)
            return;

        __state = (location, location.isFarm.Value);
        location.isFarm.Value = true;
    }

    private static void EndOutdoorPlantingPostfix(
        (GameLocation? Location, bool WasFarm) __state
    )
    {
        if (__state.Location != null)
            __state.Location.isFarm.Value = __state.WasFarm;
    }

    private static Exception? EndOutdoorPlantingFinalizer(
        Exception? __exception,
        (GameLocation? Location, bool WasFarm) __state
    )
    {
        if (__state.Location != null)
            __state.Location.isFarm.Value = __state.WasFarm;

        return __exception;
    }

    private static bool SeedsIgnoreSeasonsPrefix(ref bool __result)
    {
        if (Instance?.Config.AllowCropsOutsideSeason != true)
            return true;

        __result = true;
        return false;
    }

    private static bool DirtDecayPrefix(GameLocation __instance, Vector2 tile, ref double __result)
    {
        if (Instance?.Config.PreserveTilledSoilOutsideFarm != true || !__instance.IsOutdoors)
            return true;

        __result = 0.0;
        return false;
    }

    private static bool BuildableLocationPrefix(GameLocation __instance, ref bool __result)
    {
        if (Instance?.Config.AllowBuildingAnywhere != true || !__instance.IsOutdoors)
            return true;

        if (!IsLocationAlwaysActive(__instance))
            return true;

        __result = true;
        return false;
    }

    private static bool IsBuildablePrefix(
        GameLocation __instance,
        Vector2 tileLocation,
        bool onlyNeedsToBePassable,
        ref bool __result
    )
    {
        if (Instance?.Config.AllowBuildingAnywhere != true || !__instance.IsOutdoors)
            return true;

        if (!IsLocationAlwaysActive(__instance))
            return true;

        if (onlyNeedsToBePassable)
        {
            __result = __instance.isTilePassable(tileLocation)
                && !__instance.IsTileOccupiedBy(tileLocation, CollisionMask.All, CollisionMask.All);
            return false;
        }

        var existingBuilding = __instance.getBuildingAt(tileLocation);
        if (existingBuilding != null && !existingBuilding.isMoving)
        {
            __result = false;
            return false;
        }

        GameLocation? previousBuildingScope = CurrentBuildingValidationLocation;
        CurrentBuildingValidationLocation = __instance;
        try
        {
            __result = __instance.CanItemBePlacedHere(
                    tileLocation,
                    itemIsPassable: false,
                    CollisionMask.All,
                    ~CollisionMask.Objects,
                    useFarmerTile: true
                )
                || __instance.objects.TryGetValue(tileLocation, out StardewValley.Object? tileObject)
                    && tileObject?.QualifiedItemId == "(O)590";
        }
        finally
        {
            CurrentBuildingValidationLocation = previousBuildingScope;
        }

        return false;
    }

    private static bool IsOutdoorFurnitureAllowed(Furniture furniture, GameLocation location)
    {
        ModConfig? config = Instance?.Config;
        if (config?.AllowOutdoorFurniture != true || !location.IsOutdoors)
            return false;

        bool isBed = furniture.furniture_type.Value == 15;
        bool isFridge = furniture.QualifiedItemId.Contains("Fridge", StringComparison.OrdinalIgnoreCase)
            || furniture.Name.Contains("Fridge", StringComparison.OrdinalIgnoreCase);

        return !(isBed || isFridge) || config.AllowBedsAndFridgesOutdoors;
    }

    private static void BeginOutdoorFurnitureValidationPrefix(
        Furniture __instance,
        GameLocation __0,
        out (GameLocation? Location, Furniture? Furniture) __state
    )
    {
        __state = CurrentFurnitureValidation;
        if (IsOutdoorFurnitureAllowed(__instance, __0))
            CurrentFurnitureValidation = (__0, __instance);
    }

    private static Exception? EndOutdoorFurnitureValidationFinalizer(
        Exception? __exception,
        (GameLocation? Location, Furniture? Furniture) __state
    )
    {
        CurrentFurnitureValidation = __state;
        return __exception;
    }

    private static bool OutdoorFurnitureTilePlaceablePrefix(
        GameLocation __instance,
        Vector2 __0,
        ref bool __result
    )
    {
        bool furnitureScope = ReferenceEquals(CurrentFurnitureValidation.Location, __instance)
            && CurrentFurnitureValidation.Furniture != null;
        bool buildingScope = ReferenceEquals(CurrentBuildingValidationLocation, __instance);
        if (!furnitureScope && !buildingScope)
            return true;

        int x = (int)__0.X;
        int y = (int)__0.Y;
        __result = __instance.isTileOnMap(__0)
            && __instance.getTileIndexAt(x, y, "Back") >= 0
            && !__instance.isWaterTile(x, y)
            && !__instance.IsLocationSpecificPlacementRestriction(__0)
            && !__instance.IsTileOccupiedBy(__0, CollisionMask.All, CollisionMask.All);
        return false;
    }

    private static bool OutdoorFurnitureAdditionalStatusPrefix(
        Furniture __instance,
        GameLocation __0,
        int __1,
        int __2,
        ref int __result
    )
    {
        if (!IsOutdoorFurnitureAllowed(__instance, __0))
            return true;

        Vector2 tile = new(__1 / 64, __2 / 64);
        if (!__0.isTileOnMap(tile)
            || __0.isWaterTile((int)tile.X, (int)tile.Y)
            || __0.IsTileOccupiedBy(tile, CollisionMask.All, CollisionMask.All))
        {
            __result = -1;
            return false;
        }

        __result = 0;
        return false;
    }

    private static bool FurniturePlacementPrefix(
        GameLocation __instance,
        Furniture furniture,
        ref bool __result
    )
    {
        if (!IsOutdoorFurnitureAllowed(furniture, __instance))
            return true;

        __result = true;
        return false;
    }

    private static bool FakeDiggablePrefix(
        GameLocation __instance,
        int __0,
        int __1,
        string __2,
        string __3,
        ref string __result
    )
    {
        if (__2 == "Diggable"
            && __3 == "Back"
            && TemporaryDiggableTiles.Contains((__instance, __0, __1)))
        {
            __result = "T";
            return false;
        }

        return true;
    }

    private static void BeginHoeDoFunctionPrefix(
        Hoe __instance,
        GameLocation location,
        int x,
        int y,
        int power,
        Farmer who,
        out HashSet<(GameLocation Location, int X, int Y)> __state
    )
    {
        __state = new HashSet<(GameLocation Location, int X, int Y)>();

        if (Instance?.Config.AllowTillingAnywhere != true || !location.IsOutdoors || who == null)
            return;

        try
        {
            List<Vector2>? affected = TilesAffectedMethod?.Invoke(
                __instance,
                new object[] { new Vector2(x / 64, y / 64), who.toolPower.Value, who }
            ) as List<Vector2>;

            if (affected == null)
                return;

            foreach (Vector2 tile in affected)
            {
                int tileX = (int)tile.X;
                int tileY = (int)tile.Y;

                if (!location.isTileOnMap(tileX, tileY)
                    || location.getTileIndexAt(tileX, tileY, "Back") < 0
                    || location.isWaterTile(tileX, tileY)
                    || location.terrainFeatures.ContainsKey(tile)
                    || location.objects.ContainsKey(tile)
                    || location.doesTileHaveProperty(tileX, tileY, "Diggable", "Back") != null
                    || location.doesTileHaveProperty(tileX, tileY, "NoHoeDirt", "Back") != null
                    || location.doesTileHaveProperty(tileX, tileY, "NoTilling", "Back") != null)
                {
                    continue;
                }

                var key = (location, tileX, tileY);
                if (TemporaryDiggableTiles.Add(key))
                    __state.Add(key);
            }
        }
        catch (Exception ex)
        {
            Instance?.Monitor.Log($"Couldn't prepare outdoor tilling: {ex.Message}", LogLevel.Warn);
        }
    }

    private static Exception? EndHoeDoFunctionFinalizer(
        Exception? __exception,
        HashSet<(GameLocation Location, int X, int Y)> __state
    )
    {
        if (__state != null)
        {
            foreach (var tile in __state)
                TemporaryDiggableTiles.Remove(tile);
        }

        return __exception;
    }

    private static bool LinusTentSleepPrefix(
        GameLocation __instance,
        xTile.Dimensions.Location tileLocation,
        xTile.Dimensions.Rectangle viewport,
        Farmer who,
        ref bool __result
    )
    {
        if (Instance?.Config.AllowSleepingInLinusTent != true
            || !string.Equals(__instance.Name, "Tent", StringComparison.OrdinalIgnoreCase)
            || who == null
            || !who.IsLocalPlayer)
        {
            return true;
        }

        // The vanilla Tent map is 6x6. The right/central floor is kept clear of the entrance.
        if (tileLocation.X < 2 || tileLocation.X > 4 || tileLocation.Y < 2 || tileLocation.Y > 4)
            return true;

        Vector2 tile = new(tileLocation.X, tileLocation.Y);
        if (__instance.IsTileOccupiedBy(tile, CollisionMask.Characters, CollisionMask.None)
            || __instance.objects.ContainsKey(tile)
            || __instance.GetFurnitureAt(tile) != null)
        {
            return true;
        }

        foreach (string layer in new[] { "Buildings", "Back", "Front", "AlwaysFront" })
        {
            if (__instance.doesTileHaveProperty(tileLocation.X, tileLocation.Y, "Action", layer) != null)
                return true;
        }

        if (Game1.newDay || !Game1.shouldTimePass() || !who.hasMoved || who.passedOut)
            return true;

        __instance.createQuestionDialogue(
            Game1.content.LoadString("Strings\\Locations:FarmHouse_Bed_GoToSleep"),
            __instance.createYesNoResponses(),
            AfterLinusTentSleepQuestion
        );
        __result = true;
        return false;
    }

    private static void AfterLinusTentSleepQuestion(Farmer who, string answer)
    {
        if (who == null || !who.IsLocalPlayer || !string.Equals(answer, "Yes", StringComparison.OrdinalIgnoreCase))
            return;

        GameLocation? location = who.currentLocation;
        if (location == null)
        {
            Instance?.Monitor.Log("Couldn't start sleep in Linus's tent: current location is null.", LogLevel.Error);
            return;
        }

        // Linus's tent has no BedFurniture. The vanilla NewDay transition checks isInBed
        // immediately, while Farmer.Update normally recomputes it from the current tile.
        // Set both flags before dispatching the game's own Sleep_Yes action. The temporary
        // bed flag keeps isInBed true on subsequent updates and lets the game save the tent
        // as lastSleepLocation/lastSleepPoint for the morning wake-up.
        bool wasInBed = who.isInBed.Value;
        bool wasSleepingInTemporaryBed = who.sleptInTemporaryBed.Value;
        who.isInBed.Value = true;
        who.sleptInTemporaryBed.Value = true;
        try
        {
            if (!location.answerDialogueAction("Sleep_Yes", Array.Empty<string>()))
            {
                who.isInBed.Value = wasInBed;
                who.sleptInTemporaryBed.Value = wasSleepingInTemporaryBed;
                Instance?.Monitor.Log("The game refused the Sleep_Yes action in Linus's tent; restored the previous sleep flags.", LogLevel.Warn);
            }
            else
            {
                Instance?.Monitor.Log("Dispatched the vanilla Sleep_Yes action from Linus's tent with temporary-bed state.", LogLevel.Trace);
            }
        }
        catch (Exception ex)
        {
            // Don't roll back here: the exception may have happened after the game opened
            // its sleep ready-check or started the new-day transition.
            Instance?.Monitor.Log($"Sleep_Yes threw while starting sleep in Linus's tent: {ex}", LogLevel.Error);
        }
    }

    private static bool CanPlaceOutdoorMiniFridge(GameLocation location, Vector2 tile)
    {
        int x = (int)tile.X;
        int y = (int)tile.Y;

        return location.isTileOnMap(tile)
            && location.getTileIndexAt(x, y, "Back") >= 0
            && !location.isWaterTile(x, y)
            && !location.IsLocationSpecificPlacementRestriction(tile)
            && !location.objects.ContainsKey(tile)
            && !location.IsTileOccupiedBy(tile, CollisionMask.All, CollisionMask.All)
            && !location.IsTileBlockedBy(tile, CollisionMask.All, CollisionMask.None);
    }

    private static bool OutdoorMiniFridgeCanBePlacedPrefix(
        StardewValley.Object __instance,
        GameLocation l,
        Vector2 tile,
        CollisionMask collisionMask,
        bool showError,
        ref bool __result
    )
    {
        ModConfig? config = Instance?.Config;
        if (config?.AllowOutdoorFurniture != true
            || config.AllowBedsAndFridgesOutdoors != true
            || !l.IsOutdoors
            || __instance.QualifiedItemId != "(BC)216")
            return true;

        __result = CanPlaceOutdoorMiniFridge(l, tile);
        return false;
    }

    private static bool OutdoorMiniFridgePlacementPrefix(
        StardewValley.Object __instance,
        GameLocation location,
        int x,
        int y,
        Farmer who,
        ref bool __result
    )
    {
        ModConfig? config = Instance?.Config;
        if (config?.AllowOutdoorFurniture != true
            || config.AllowBedsAndFridgesOutdoors != true
            || location == null
            || !location.IsOutdoors
            || __instance.QualifiedItemId != "(BC)216")
        {
            return true;
        }

        Vector2 tile = new(x / 64, y / 64);
        if (!CanPlaceOutdoorMiniFridge(location, tile))
        {
            __result = false;
            return false;
        }

        Chest fridge = new Chest("216", tile, 217, 2)
        {
            shakeTimer = 50
        };
        fridge.fridge.Value = true;
        location.objects.Add(tile, fridge);
        location.playSound("hammer");
        __result = true;
        return false;
    }

    private static bool PreserveTentKitPrefix(Farmer __instance)
    {
        if (Instance?.Config.InfinitePlayerTentUse != true)
            return true;

        // The game consumes placed items in Farmer.reduceActiveItemByOne after
        // placementAction returns. Suppress that exact consumption step so Android
        // inventory wrappers or copied item instances can't bypass infinite use.
        return __instance.ActiveObject?.QualifiedItemId != "(O)TentKit";
    }

    private static void ForceLinusRespawnPrefix(Farmer farmer, out string? __state)
    {
        __state = null;
        if (Instance?.Config.AllowSpawningInLinusTent != true || farmer == null)
            return;

        __state = farmer.lastSleepLocation.Value;
        farmer.lastSleepLocation.Value = null;
    }

    private static Exception? RestoreSleepLocationFinalizer(Exception? __exception, Farmer farmer, string? __state)
    {
        if (farmer != null && Instance?.Config.AllowSpawningInLinusTent == true)
            farmer.lastSleepLocation.Value = __state;

        return __exception;
    }

    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        // Russian translations for missing labels in Robin's construction UI.
        if (e.Name.Name.EndsWith(".ru-RU", StringComparison.OrdinalIgnoreCase))
        {
            if (e.NameWithoutLocale.IsEquivalentTo("Strings/UI"))
            {
                e.Edit(asset =>
                {
                    var strings = asset.AsDictionary<string, string>().Data;
                    strings["NextPage"] = "Следующая страница";
                    strings["PreviousPage"] = "Предыдущая страница";
                    strings["Carpenter_ChangeAppearance"] = "Изменить внешний вид";
                });
            }
            else if (e.NameWithoutLocale.IsEquivalentTo("Strings/Buildings"))
            {
                e.Edit(asset =>
                {
                    var strings = asset.AsDictionary<string, string>().Data;
                    strings["Construction_ChooseLocation"] = "Где вы хотите построить это здание?";
                    strings["BuildingSkinMenu_ChooseAppearance"] = "Выберите внешний вид здания";
                });
            }
        }

        if (!Config.AllowSpawningInLinusTent)
            return;

        if (e.NameWithoutLocale.IsEquivalentTo("Data/LocationContexts"))
        {
            e.Edit(asset =>
            {
                var contexts = asset.AsDictionary<string, LocationContextData>().Data;
                foreach (LocationContextData context in contexts.Values)
                {
                    context.PassOutLocations ??= new List<ReviveLocation>();
                    context.ReviveLocations ??= new List<ReviveLocation>();

                    context.PassOutLocations.RemoveAll(p => p.Id == "BuildAnywhere.LinusTent");
                    context.ReviveLocations.RemoveAll(p => p.Id == "BuildAnywhere.LinusTent");

                    context.PassOutLocations.Insert(0, new ReviveLocation
                    {
                        Id = "BuildAnywhere.LinusTent",
                        Location = "Tent",
                        Position = new Point(3, 4)
                    });
                    context.ReviveLocations.Insert(0, new ReviveLocation
                    {
                        Id = "BuildAnywhere.LinusTent",
                        Location = "Tent",
                        Position = new Point(3, 4)
                    });
                }
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Maps/Tent"))
        {
            e.Edit(asset =>
            {
                asset.AsMap().Data.Properties["AllowWakeUpWithoutBed"] = "T";
            });
        }
    }
}
