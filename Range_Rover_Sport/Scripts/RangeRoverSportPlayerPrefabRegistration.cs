#nullable enable
using System;
using System.Collections;
using System.Reflection;
using System.Threading.Tasks;
using BAModAPI;
using BAModAPI.Services;
using Helpers;
using UnityEngine;

// The native cache is cleared when leaving a save. These mod lifecycle hooks
// restore the purchase/save-load key before city objects Awake, without polling.
[ModEntryMainMenu]
public sealed class RangeRoverSportMainMenuPrefabRegistration : IModBigAmbitions
{
    private ModContext? context;
    public string[] RelativeAssetBundlePaths => Array.Empty<string>();

    public Task OnLoadAsync(ModContext modContext)
    {
        context = modContext;
        if (RangeRoverSportPlayerPrefabRegistration.LoadAndBind(modContext, "main-menu-load"))
            RangeRoverSportMod.EnsureVehicleTypeRegistered(modContext, "main-menu-load");
        return Task.CompletedTask;
    }

    public Task OnUnloadAsync()
    {
        if (context != null &&
            RangeRoverSportPlayerPrefabRegistration.LoadAndBind(context, "main-menu-unload"))
        {
            RangeRoverSportMod.EnsureVehicleTypeRegistered(context, "main-menu-unload");
        }
        context = null;
        return Task.CompletedTask;
    }
}

[ModEntryOnCityLoad]
public sealed class RangeRoverSportCityPrefabRegistration : IModBigAmbitions
{
    public string[] RelativeAssetBundlePaths => Array.Empty<string>();

    public Task OnLoadAsync(ModContext context)
    {
        if (RangeRoverSportPlayerPrefabRegistration.LoadAndBind(context, "city-load"))
            RangeRoverSportMod.EnsureVehicleTypeRegistered(context, "city-load");
        return Task.CompletedTask;
    }

    public Task OnUnloadAsync() => Task.CompletedTask;
}

internal static class RangeRoverSportPlayerPrefabRegistration
{
    internal const string PrefabName = "Vehicles/PlayerVehicles/rangeroversport";
    private const string CacheKey = "Prefabs/" + PrefabName + ".prefab";
    private static readonly FieldInfo? CacheField = typeof(PrefabHelper).GetField(
        "PrefabCache", BindingFlags.Static | BindingFlags.NonPublic);
    private static GameObject? ownedPrefab;
    private static UnityEngine.Object? previousPrefab;

    internal static bool LoadAndBind(ModContext context, string source)
    {
        var bundle = AssetService.GetBundle(context.ModId, RangeRoverSportMod.BundleKey);
        var prefab = bundle?.LoadAsset<GameObject>(RangeRoverSportMod.VehiclePrefabPath);
        return Bind(context, prefab, source);
    }

    internal static bool Bind(ModContext? context, GameObject? prefab, string source)
    {
        try
        {
            var cache = CacheField?.GetValue(null) as IDictionary;
            if (prefab == null || cache == null)
                throw new InvalidOperationException("RangeRoverSport player prefab or native cache is unavailable.");

            if (!ReferenceEquals(cache[CacheKey], prefab))
            {
                // Capture the current cache generation. A save unload may have
                // removed our old binding; never restore an entry from that save.
                if (!ReferenceEquals(cache[CacheKey], ownedPrefab))
                    previousPrefab = cache[CacheKey] as UnityEngine.Object;
                cache[CacheKey] = prefab;
            }
            ownedPrefab = prefab;

            // Use the game's exact dealer/save-load lookup. It must resolve our
            // loaded asset without the failing cross-bundle filename enumeration.
            if (!ReferenceEquals(PrefabHelper.LoadPrefabAssetByName(PrefabName), prefab))
                throw new InvalidOperationException("Native purchase lookup did not resolve the RangeRoverSport prefab.");

            RangeRoverSportDiagnostics.PrefabInfo(context,
                $"RangeRoverSport: player prefab bound and purchase lookup verified key='{CacheKey}' source='{source}'.");
            return true;
        }
        catch (Exception exception)
        {
            Release();
            var message = $"RangeRoverSport: player prefab binding failed source='{source}': " +
                $"{exception.GetType().Name}: {exception.Message}";
            if (context != null) context.Logger.Warn(message);
            else Debug.LogWarning(message);
            return false;
        }
    }

    internal static void Release()
    {
        var cache = CacheField?.GetValue(null) as IDictionary;
        if (cache != null && ownedPrefab != null && ReferenceEquals(cache[CacheKey], ownedPrefab))
        {
            if (previousPrefab != null) cache[CacheKey] = previousPrefab;
            else cache.Remove(CacheKey);
        }
        ownedPrefab = null;
        previousPrefab = null;
    }
}

