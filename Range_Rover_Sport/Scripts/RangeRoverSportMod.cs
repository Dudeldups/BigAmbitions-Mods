#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using BAModAPI;
using BAModAPI.Services;
using Helpers;
using NWH.VehiclePhysics2.Damage;
using UnityEngine;
using Vehicles.VehicleTypes;

[assembly: RegisterModClass(typeof(RangeRoverSportMod))]
[assembly: RegisterModClass(typeof(RangeRoverSportMainMenuPrefabRegistration))]
[assembly: RegisterModClass(typeof(RangeRoverSportCityPrefabRegistration))]

internal static class RangeRoverSportDiagnostics
{
    internal static bool DebugEnabled { get; set; } = false;
    internal static bool AutoParkingDebugEnabled { get; set; } = false;
    internal static bool WashDebugEnabled { get; set; } = false;
    internal static bool AppearanceDebugEnabled { get; set; } = false;
    internal static bool DrivetrainDebugEnabled { get; set; } = false;
    internal static bool ExitSafetyDebugEnabled { get; set; } = false;
    internal static bool WarehouseExitDebugEnabled { get; set; } = false;
    internal static bool DriverDebugEnabled { get; set; } = false;
    internal static bool LightingDebugEnabled { get; set; } = false;
    internal static bool WheelDebugEnabled { get; set; } = false;

    internal static void Info(ModContext? context, string message)
    {
        if (DebugEnabled) context?.Logger.Info(message);
    }

    internal static void PrefabInfo(ModContext? context, string message)
    {
        Info(context, message);
    }

    internal static void AutoParkingInfo(ModContext? context, string message)
    {
        if (DebugEnabled && AutoParkingDebugEnabled)
            context?.Logger.Info("RangeRoverSport auto-parking: " + message);
    }

    internal static void AutoParkingWarn(ModContext? context, string message)
    {
        context?.Logger.Warn("RangeRoverSport auto-parking: " + message);
    }

    internal static void DrivetrainInfo(ModContext? context, string message)
    {
        if (DebugEnabled && DrivetrainDebugEnabled)
            context?.Logger.Info("RangeRoverSport drivetrain: " + message);
    }

    internal static void ExitSafetyInfo(ModContext? context, string message)
    {
        if (DebugEnabled && ExitSafetyDebugEnabled)
            context?.Logger.Info("RangeRoverSport exit-safety: " + message);
    }

    internal static void WarehouseExitInfo(ModContext? context, string message)
    {
        if (DebugEnabled && WarehouseExitDebugEnabled)
            context?.Logger.Info("RangeRoverSport warehouse-exit: " + message);
    }

    internal static void EnableExitSafetyDiagnostics(ModContext context)
    {
        var config = Path.Combine(Application.persistentDataPath,
            "ModsLocal", "Range_Rover_Sport", "Config");
        RangeRoverSportPrivateDriverSupport.DebugEnabled =
            File.Exists(Path.Combine(config, "private-driver-diagnostics.enabled"));
        AppearanceDebugEnabled = File.Exists(Path.Combine(config, "appearance-diagnostics.enabled"));
        DrivetrainDebugEnabled = File.Exists(Path.Combine(config, "drivetrain-diagnostics.enabled"));
        WashDebugEnabled = File.Exists(Path.Combine(config, "wash-diagnostics.enabled"));
        LightingDebugEnabled = File.Exists(Path.Combine(config, "lighting-diagnostics.enabled"));
        WheelDebugEnabled = File.Exists(Path.Combine(config, "wheel-diagnostics.enabled"));
        RangeRoverSportDamageController.DamageDebugEnabled =
            File.Exists(Path.Combine(config, "damage-diagnostics.enabled"));
        if (RangeRoverSportPrivateDriverSupport.DebugEnabled ||
            AppearanceDebugEnabled || DrivetrainDebugEnabled || WashDebugEnabled ||
            RangeRoverSportDamageController.DamageDebugEnabled || LightingDebugEnabled || WheelDebugEnabled)
        {
            DebugEnabled = true;
            context.Logger.Info("RangeRoverSport local feature diagnostics enabled.");
        }
        WarehouseExitDebugEnabled = File.Exists(
            Path.Combine(config, "warehouse-exit-diagnostics.enabled"));
        if (WarehouseExitDebugEnabled)
        {
            DebugEnabled = true;
            context.Logger.Info("RangeRoverSport warehouse-exit diagnostics enabled.");
        }
        ExitSafetyDebugEnabled = false;
        var marker = Path.Combine(Application.persistentDataPath,
            "ModsLocal", "Range_Rover_Sport", "Config", "exit-safety-diagnostics.enabled");
        if (!File.Exists(marker))
            return;

        DebugEnabled = true;
        ExitSafetyDebugEnabled = true;
        context.Logger.Info("RangeRoverSport exit-safety diagnostics enabled.");
    }

    internal static void DriverInfo(ModContext? context, string message)
    {
        if (DebugEnabled && DriverDebugEnabled)
            context?.Logger.Info("RangeRoverSport driver: " + message);
    }

    internal static void LightingInfo(ModContext? context, string message)
    {
        if (DebugEnabled && LightingDebugEnabled)
            context?.Logger.Info("RangeRoverSport lighting: " + message);
    }

    internal static void WheelInfo(ModContext? context, string message)
    {
        if (DebugEnabled && WheelDebugEnabled)
            context?.Logger.Info("RangeRoverSport wheel-alignment: " + message);
    }

    internal static void WashInfo(ModContext? context, string message)
    {
        if (DebugEnabled && WashDebugEnabled)
            context?.Logger.Info("RangeRoverSport wash: " + message);
    }
}

[ModEntryOnInitializationLoad]
public sealed class RangeRoverSportMod : IModBigAmbitions
{
    internal const string VehicleTypeName = "rangeroversport-vehicle:vehicletype_rangeroversport";
    internal const string BundleKey = "AssetBundles/rangeroversport.unity3d";
    internal const string VehicleAssetPath = "Assets/Mods/Range_Rover_Sport/RangeRoverSport.asset";
    internal const string VehiclePrefabPath = "Assets/Mods/Range_Rover_Sport/RangeRoverSport.prefab";

    private const float DealerPrice = 110475f;
    private const float MaxFuel = 105f;
    private const int MaxCargoCapacity = 12;
    private const int MaxSpeed = 260;
    private const float EnginePower = 405f;
    private const float BrakeForce = 3000f;
    private const int TurnRadius = 25;
    private const float DamageIntensity = 0.64f;

    private VehicleType? registeredType;
    private RangeRoverSportAutoParkingGuard? autoParkingGuard;

    public string[] RelativeAssetBundlePaths => new[] { BundleKey };

    public Task OnLoadAsync(ModContext context)
    {
        if (registeredType != null)
        {
            RangeRoverSportDiagnostics.Info(
                context,
                "RangeRoverSport: duplicate initialization ignored; vehicle is already registered.");
            return Task.CompletedTask;
        }

        RangeRoverSportDiagnostics.EnableExitSafetyDiagnostics(context);

        var bundle = AssetService.GetBundle(context.ModId, BundleKey);
        if (bundle == null)
        {
            context.Logger.Warn("RangeRoverSport: missing bundle; vehicle registration skipped.");
            return Task.CompletedTask;
        }

        var type = bundle.LoadAsset<VehicleType>(VehicleAssetPath);
        var prefab = bundle.LoadAsset<GameObject>(VehiclePrefabPath);
        if (type == null || prefab == null)
        {
            context.Logger.Warn("RangeRoverSport: missing native VehicleType or player prefab; registration skipped.");
            return Task.CompletedTask;
        }

        if (!string.Equals(type.vehicleTypeName, VehicleTypeName, StringComparison.Ordinal))
        {
            context.Logger.Warn("RangeRoverSport: unexpected vehicle identity; registration skipped.");
            return Task.CompletedTask;
        }

        ApplyRuntimeVehicleTypeDefaults(type);

        var controller = prefab.GetComponent<VehicleController>();
        var nwh = prefab.GetComponent<NWH.VehiclePhysics2.VehicleController>();
        var damageHandler = prefab.GetComponentInChildren<DamageHandler>(true);
        if (controller == null || nwh == null || nwh.stateSettings == null || damageHandler == null)
        {
            context.Logger.Warn(
                "RangeRoverSport: missing native controllers, NWH StateSettings, or DamageHandler; registration skipped.");
            return Task.CompletedTask;
        }
        damageHandler.damageIntensity = DamageIntensity;
        RangeRoverSportDiagnostics.Info(
            context,
            $"RangeRoverSport: native damage intensity configured to {damageHandler.damageIntensity:0.##}.");

        RangeRoverSportPrivateDriverSupport.SetContext(context);
        if (!RangeRoverSportPrivateDriverSupport.ConfigurePlayerPrefab(prefab, "mod-load"))
        {
            context.Logger.Warn(
                "RangeRoverSport: vehicle registration skipped because core visual, paint, " +
                "or collider references could not be configured.");
            return Task.CompletedTask;
        }

        RangeRoverSportWashBindings.Configure(controller, context, "mod-load-prefab");

        if (!RangeRoverSportPlayerPrefabRegistration.Bind(context, prefab, "initialization-load"))
            return Task.CompletedTask;

        if (!EnsureVehicleTypeRegistered(context, type, "initialization-load"))
            return Task.CompletedTask;

        registeredType = type;
        RangeRoverSportDiagnostics.Info(context, "RangeRoverSport: native vehicle type registered.");
        var initializedRuntime = RangeRoverSportRuntime.Initialize(
            context, type.vehicleTypeName, prefab);
        runtime = initializedRuntime;
        autoParkingGuard = RangeRoverSportAutoParkingGuard.Install(
            initializedRuntime.gameObject, context, type.vehicleTypeName);
        return Task.CompletedTask;
    }

    private RangeRoverSportRuntime? runtime;

    public Task OnUnloadAsync()
    {
        autoParkingGuard?.Shutdown();
        autoParkingGuard = null;
        runtime?.Shutdown();
        runtime = null;
        if (registeredType != null)
        {
            RangeRoverSportLuxuryDealerStock.RemoveVehicle(registeredType.vehicleTypeName);
            ModdingAPI.UnregisterModVehicleType(registeredType.vehicleTypeName);
            registeredType = null;
        }
        RangeRoverSportPrivateDriverSupport.RemoveVehicle(VehicleTypeName);
        RangeRoverSportPlayerPrefabRegistration.Release();
        return Task.CompletedTask;
    }

    internal static bool EnsureVehicleTypeRegistered(ModContext context, string source)
    {
        var bundle = AssetService.GetBundle(context.ModId, BundleKey);
        if (bundle == null)
        {
            context.Logger.Warn(
                $"RangeRoverSport: vehicle bundle '{BundleKey}' unavailable during lifecycle registration source='{source}'.");
            return false;
        }

        var type = bundle.LoadAsset<VehicleType>(VehicleAssetPath);
        return EnsureVehicleTypeRegistered(context, type, source);
    }

    private static bool EnsureVehicleTypeRegistered(
        ModContext context, VehicleType? type, string source)
    {
        if (type == null)
        {
            context.Logger.Warn(
                $"RangeRoverSport: VehicleType '{VehicleAssetPath}' unavailable during lifecycle registration source='{source}'.");
            return false;
        }
        if (!string.Equals(type.vehicleTypeName, VehicleTypeName, StringComparison.Ordinal))
        {
            context.Logger.Warn(
                $"RangeRoverSport: unexpected VehicleType identity during lifecycle registration source='{source}'.");
            return false;
        }

        ApplyRuntimeVehicleTypeDefaults(type);
        var wasRegistered = VehicleTypeHelper.GetVehicleType(type.vehicleTypeName) != null &&
                            VehicleTypeHelper.IsModVehicleType(type.vehicleTypeName);
        if (!wasRegistered)
            ModdingAPI.RegisterModVehicleType(type);

        var ready = VehicleTypeHelper.GetVehicleType(type.vehicleTypeName) != null &&
                    VehicleTypeHelper.IsModVehicleType(type.vehicleTypeName);
        if (!ready)
        {
            context.Logger.Warn(
                $"RangeRoverSport: VehicleType registration failed source='{source}'.");
        }
        else if (!wasRegistered)
        {
            RangeRoverSportDiagnostics.Info(
                context,
                $"RangeRoverSport: VehicleType registered source='{source}'.");
        }

        return ready;
    }

    private static void ApplyRuntimeVehicleTypeDefaults(VehicleType type)
    {
        // The installed AssetBundle can predate the editor authoring setup.
        // Keep the runtime catalogue data usable until that bundle is rebuilt.
        type.price = DealerPrice;
        type.maxFuel = MaxFuel;
        type.maxCargoCapacity = MaxCargoCapacity;
        type.maxSpeed = MaxSpeed;
        type.enginePower = EnginePower;
        type.brakeForce = BrakeForce;
        type.turnRadius = TurnRadius;
        type.damageIntensity = DamageIntensity;
        type.fitsHandTruck = false;
        type.fitsFlatbed = false;
        type.autoParkSupported = true;
        type.hasRadio = true;
        type.isLuxuryCar = true;
        type.destinationsThatCanDeliver = 2;
        type.enclosed = true;
    }
}

