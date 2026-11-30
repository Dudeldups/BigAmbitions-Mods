#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BAModAPI;
using Helpers;
using UnityEngine;

/// <summary>Reconciles legal parking after the native Range Rover Auto Park iterator.</summary>
internal sealed class RangeRoverSportAutoParkingGuard : MonoBehaviour
{
    private const string PatchId = "Dudeldups.Range_Rover_Sport.AutoParking";
    private const float SpotDistance = 0.75f;
    private const float MaximumGroundCorrection = 0.60f;
    private const float GroundClearance = 0.015f;
    private static readonly BindingFlags InstanceFlags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo? LastNativeSpot =
        typeof(VehicleParkingHelper).GetField("_lastAutoParkPosition", InstanceFlags);
    private static readonly FieldInfo? GroundLayerMask =
        typeof(LayerHelper).GetField("groundLayerMask",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    private static RangeRoverSportAutoParkingGuard? current;

    private readonly HashSet<int> activeHelpers = new();
    private readonly Dictionary<int, Vector3> parkedSpots = new();
    private object? harmony;
    private ModContext? context;
    private string vehicleTypeName = string.Empty;

    internal static RangeRoverSportAutoParkingGuard Install(
        GameObject owner, ModContext context, string vehicleTypeName)
    {
        var guard = owner.GetComponent<RangeRoverSportAutoParkingGuard>();
        if (guard == null)
            guard = owner.AddComponent<RangeRoverSportAutoParkingGuard>();
        guard.context = context;
        guard.vehicleTypeName = vehicleTypeName;

        var marker = Path.Combine(Application.persistentDataPath, "ModsLocal",
            "Range_Rover_Sport", "Config", "auto-parking-diagnostics.enabled");
        if (File.Exists(marker))
        {
            RangeRoverSportDiagnostics.DebugEnabled = true;
            RangeRoverSportDiagnostics.AutoParkingDebugEnabled = true;
        }

        current = guard;
        guard.InstallNativeHook();
        GlobalEvents.onGameUnloaded -= guard.ClearParkingState;
        GlobalEvents.onGameUnloaded += guard.ClearParkingState;
        GlobalEvents.onExitVehicle -= guard.HandleExit;
        GlobalEvents.onExitVehicle += guard.HandleExit;
        GlobalEvents.onEnterVehicle -= guard.HandleEnter;
        GlobalEvents.onEnterVehicle += guard.HandleEnter;
        return guard;
    }

    private void InstallNativeHook()
    {
        if (harmony != null)
            return;
        try
        {
            var original = typeof(VehicleParkingHelper).GetMethod("ParkInClosestSpot",
                InstanceFlags, null, Type.EmptyTypes, null);
            var postfix = typeof(RangeRoverSportAutoParkingGuard)
                .GetMethod(nameof(WrapNativePark), BindingFlags.Static | BindingFlags.NonPublic);
            if (original == null || postfix == null || LastNativeSpot == null ||
                !typeof(IEnumerator).IsAssignableFrom(original.ReturnType))
                throw new MissingMethodException("Native Auto Park iterator or completion marker is unavailable.");

            var assembly = ResolveHarmony();
            var type = assembly.GetType("HarmonyLib.Harmony", true)!;
            var methodType = assembly.GetType("HarmonyLib.HarmonyMethod", true)!;
            var patch = type.GetMethods().First(method => method.Name == "Patch" &&
                method.GetParameters().Length == 5 &&
                method.GetParameters()[0].ParameterType == typeof(MethodBase));
            harmony = Activator.CreateInstance(type, PatchId);
            var wrapper = Activator.CreateInstance(methodType, postfix);
            patch.Invoke(harmony, new[] { original, null, wrapper, null, null });
            RangeRoverSportDiagnostics.AutoParkingInfo(context, "native parking iterator hook installed.");
        }
        catch (Exception error)
        {
            RemoveNativeHook();
            context?.Logger.Warn("RangeRoverSport Auto Park hook failed: " + error.GetBaseException().Message);
        }
    }

    private static Assembly ResolveHarmony()
    {
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
            candidate => candidate.GetName().Name == "0Harmony");
        if (loaded != null)
            return loaded;

        var modDirectory = Path.GetDirectoryName(typeof(RangeRoverSportAutoParkingGuard).Assembly.Location);
        if (!string.IsNullOrEmpty(modDirectory))
        {
            var bundled = Path.Combine(modDirectory, "Dependencies", "0Harmony.dll");
            if (File.Exists(bundled))
                return Assembly.LoadFrom(bundled);
        }
        var local = Path.Combine(Application.persistentDataPath, "ModsLocal",
            "Range_Rover_Sport", "Dependencies", "0Harmony.dll");
        return File.Exists(local) ? Assembly.LoadFrom(local) : Assembly.Load("0Harmony");
    }

    private void RemoveNativeHook()
    {
        if (harmony == null)
            return;
        try
        {
            var unpatch = harmony.GetType().GetMethod("UnpatchAll", new[] { typeof(string) }) ??
                throw new MissingMethodException("Harmony.UnpatchAll(string)");
            unpatch.Invoke(unpatch.IsStatic ? null : harmony, new object[] { PatchId });
        }
        catch (Exception error)
        {
            context?.Logger.Warn("RangeRoverSport Auto Park unpatch failed: " + error.GetBaseException().Message);
        }
        finally { harmony = null; }
    }

    internal void Shutdown() => Destroy(this);

    private void OnDestroy()
    {
        if (ReferenceEquals(current, this))
            current = null;
        GlobalEvents.onGameUnloaded -= ClearParkingState;
        GlobalEvents.onExitVehicle -= HandleExit;
        GlobalEvents.onEnterVehicle -= HandleEnter;
        RemoveNativeHook();
        ClearParkingState();
    }

    private void ClearParkingState()
    {
        StopAllCoroutines();
        activeHelpers.Clear();
        parkedSpots.Clear();
    }

    private bool IsTarget(CarController? car) =>
        car != null && string.Equals(car.vehicleInstance?.vehicleTypeName, vehicleTypeName, StringComparison.Ordinal);

    private static void WrapNativePark(VehicleParkingHelper __instance, ref IEnumerator __result)
    {
        var guard = current;
        var car = __instance.GetComponentInParent<CarController>(true);
        var spot = __instance.availableAutoParkSpot;
        if (guard == null || !guard.IsTarget(car) || spot == null || __result == null)
            return;
        var lane = spot.GetComponentInParent<ParkingLaneGenerator>(true);
        if (lane?.isHandicapParking == true)
            return;
        __result = guard.ObserveNativePark(__result, __instance, car!, spot.transform.position);
    }

    private IEnumerator ObserveNativePark(IEnumerator native, VehicleParkingHelper helper,
        CarController car, Vector3 spot)
    {
        var helperId = helper.GetInstanceID();
        if (!activeHelpers.Add(helperId))
        {
            (native as IDisposable)?.Dispose();
            yield break;
        }

        try
        {
            while (native.MoveNext())
                yield return native.Current;
            yield return new WaitForEndOfFrame();

            // A completed iterator can also be a rejected/occupied spot.
            if (car == null || helper == null || !IsTarget(car))
                yield break;
            var confirmed = LastNativeSpot?.GetValue(helper) is Vector3 nativeSpot &&
                            Vector3.Distance(nativeSpot, spot) <= 0.05f;
            if (!confirmed || car.vehicleInstance.parkingState != ParkingState.Legal || !IsNearSpot(car, spot))
            {
                RangeRoverSportDiagnostics.AutoParkingInfo(context,
                    $"native completion skipped vehicle={car.GetInstanceID()}, confirmed={confirmed}, " +
                    $"saved={car.vehicleInstance.parkingState}, root={car.transform.position}, target={spot}.");
                yield break;
            }

            parkedSpots[car.GetInstanceID()] = spot;
            yield return null;
            yield return new WaitForEndOfFrame();
            Reconcile(car, spot, allowCentering: true, "auto-park");
        }
        finally
        {
            activeHelpers.Remove(helperId);
            (native as IDisposable)?.Dispose();
        }
    }

    private void HandleEnter(VehicleController vehicle)
    {
        if (vehicle is CarController car && IsTarget(car))
            StartCoroutine(ReconcileAfterTransition(car, "enter"));
    }

    private void HandleExit(VehicleController vehicle)
    {
        if (vehicle is CarController car && IsTarget(car))
            StartCoroutine(ReconcileAfterTransition(car, "exit"));
    }

    private IEnumerator ReconcileAfterTransition(CarController car, string phase)
    {
        yield return null;
        yield return new WaitForEndOfFrame();
        if (car == null || !IsTarget(car))
            yield break;
        if (parkedSpots.TryGetValue(car.GetInstanceID(), out var spot))
        {
            if (IsNearSpot(car, spot))
                Reconcile(car, spot, allowCentering: false, phase);
            else
                parkedSpots.Remove(car.GetInstanceID());
        }
        else if (phase == "enter" && Mathf.Abs(car.CurrentSpeed) < 1f)
        {
            Physics.SyncTransforms();
            if (ProbeWheels(car, Vector3.zero, out var neighbourhood, out _, out _))
                SetLegal(car, neighbourhood);
        }
    }

    private static bool IsNearSpot(CarController car, Vector3 spot)
    {
        var delta = car.transform.position - spot;
        return Mathf.Abs(car.CurrentSpeed) < 1f && Mathf.Abs(delta.y) < 1.25f &&
               new Vector2(delta.x, delta.z).sqrMagnitude <= SpotDistance * SpotDistance;
    }

    private void Reconcile(CarController car, Vector3 spot, bool allowCentering, string phase)
    {
        if (!IsTarget(car) || !IsNearSpot(car, spot))
            return;

        Physics.SyncTransforms();
        var legal = ProbeWheels(car, Vector3.zero, out var neighbourhood, out var handicap, out var count);
        if (!legal && !handicap && allowCentering)
        {
            legal = TryGroundOnLane(car, spot, out neighbourhood);
            if (!legal)
                legal = TryCenterOnLane(car, spot, out neighbourhood);
        }

        if (legal)
            SetLegal(car, neighbourhood);
        else if (allowCentering)
            RangeRoverSportDiagnostics.AutoParkingWarn(context,
                $"native park at {spot} had {count}/4 legal wheel probes, handicap={handicap}, root={car.transform.position}.");

        RangeRoverSportDiagnostics.AutoParkingInfo(context,
            $"vehicle={car.GetInstanceID()} phase={phase}, spot={spot}, root={car.transform.position}, " +
            $"legal={legal}, nativeLegalWheels={count}/4, neighbourhood='{neighbourhood}'.");
    }

    private bool TryGroundOnLane(CarController car, Vector3 spot, out string neighbourhood)
    {
        neighbourhood = string.Empty;
        if (GroundLayerMask?.GetValue(null) is not LayerMask mask ||
            car.GetComponent<Rigidbody>() is not Rigidbody body ||
            car.vehicleCollider is not Collider hull || !hull.enabled || hull.isTrigger)
            return false;

        var origin = car.transform.position + Vector3.up * 0.15f;
        var distance = MaximumGroundCorrection + 0.20f;
        var hits = Physics.RaycastAll(origin, Vector3.down, distance, mask, QueryTriggerInteraction.Ignore);
        var ground = hits.OrderBy(hit => hit.distance).FirstOrDefault(hit =>
            hit.collider != null && hit.collider.attachedRigidbody == null &&
            !hit.collider.transform.IsChildOf(car.transform) &&
            hit.collider.GetComponentInParent<VehicleController>(true) == null && hit.normal.y >= 0.70f);
        if (ground.collider == null)
            return false;

        // Use the actual hull floor so the body stays above the validated road.
        var shiftY = ground.point.y + GroundClearance - hull.bounds.min.y;
        if (shiftY > -0.02f || shiftY < -MaximumGroundCorrection)
            return false;
        var shift = Vector3.up * shiftY;
        var blocked = body.SweepTest(Vector3.down, out var obstruction, -shiftY, QueryTriggerInteraction.Ignore) &&
                      obstruction.collider != ground.collider;
        if (!ProbeWheels(car, shift, out var candidateNeighbourhood, out _, out _) || blocked ||
            HasBodyOverlap(car, hull, shift))
        {
            RangeRoverSportDiagnostics.AutoParkingInfo(context,
                $"ground correction rejected vehicle={car.GetInstanceID()}, ground={ground.point}, shift={shiftY:0.000}m.");
            return false;
        }

        var target = car.transform.position + shift;
        body.position = target;
        car.transform.position = target;
        Physics.SyncTransforms();
        neighbourhood = candidateNeighbourhood;
        RangeRoverSportDiagnostics.AutoParkingInfo(context,
            $"ground correction vehicle={car.GetInstanceID()}, spot={spot}, road={ground.point}, shift={shiftY:0.000}m.");
        return true;
    }

    private static bool HasBodyOverlap(CarController car, Collider hull, Vector3 shift)
    {
        var bounds = hull.bounds;
        foreach (var other in Physics.OverlapBox(bounds.center + shift, bounds.extents,
                     Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (other == hull || other.transform.IsChildOf(car.transform))
                continue;
            if (Physics.ComputePenetration(hull, hull.transform.position + shift, hull.transform.rotation,
                    other, other.transform.position, other.transform.rotation, out _, out var depth) && depth > 0.001f)
                return true;
        }
        return false;
    }

    private static bool TryCenterOnLane(CarController car, Vector3 spot, out string neighbourhood)
    {
        neighbourhood = string.Empty;
        var body = car.GetComponent<Rigidbody>();
        if (body == null)
            return false;

        // Only consider small offsets within the confirmed spot. A candidate
        // must fit all four wheels and have a clear collider path before moving.
        foreach (var distance in new[] { 0.08f, 0.16f, 0.24f })
        foreach (var direction in new[] { car.transform.right, -car.transform.right,
                     car.transform.forward, -car.transform.forward })
        {
            var shift = Vector3.ProjectOnPlane(direction, Vector3.up).normalized * distance;
            var candidate = car.transform.position + shift;
            var delta = candidate - spot;
            if (new Vector2(delta.x, delta.z).sqrMagnitude > SpotDistance * SpotDistance ||
                !ProbeWheels(car, shift, out var candidateNeighbourhood, out _, out _) ||
                body.SweepTest(shift.normalized, out _, distance, QueryTriggerInteraction.Ignore))
                continue;

            body.position = candidate;
            car.transform.position = candidate;
            Physics.SyncTransforms();
            neighbourhood = candidateNeighbourhood;
            return true;
        }
        return false;
    }

    private static bool ProbeWheels(CarController car, Vector3 offset, out string neighbourhood,
        out bool handicap, out int legalWheels)
    {
        neighbourhood = string.Empty;
        handicap = false;
        legalWheels = 0;
        var wheels = car.vehicleController?.powertrain?.wheels;
        if (wheels == null || wheels.Count != 4)
            return false;

        foreach (var entry in wheels)
        {
            var wheel = entry?.wheelUAPI;
            if (wheel == null)
                continue;
            var mount = wheel.transform;
            // The mount follows the teleport immediately, unlike the cached
            // world-space wheel position before the next suspension step.
            var hits = Physics.OverlapBox(mount.position - mount.up * 0.1f + offset,
                new Vector3(0.1f, wheel.Radius * 2f, 0.1f), mount.rotation, LayerHelper.parkingAreaLayerMask);
            var wheelLegal = false;
            foreach (var hit in hits)
            {
                var lane = hit.GetComponentInParent<ParkingLaneGenerator>(true);
                if (lane == null)
                    continue;
                if (lane.isHandicapParking)
                {
                    handicap = true;
                    continue;
                }
                wheelLegal = true;
                if (string.IsNullOrEmpty(neighbourhood))
                    neighbourhood = lane.neighbourhood;
            }
            if (wheelLegal) legalWheels++;
        }
        return legalWheels == 4 && !handicap;
    }

    private static void SetLegal(CarController car, string neighbourhood)
    {
        car.vehicleInstance.parkingState = ParkingState.Legal;
        if (!string.IsNullOrWhiteSpace(neighbourhood))
            car.vehicleInstance.parkingNeighbourhood = neighbourhood;
        car.isCheckedForParkingZone = true;

        var references = InstanceBehavior<GlobalReferences>.Instance;
        if (car.poi != null && references != null)
            car.poi.SetBackground(references.vehiclePOIBackgroundColor);
        var panel = UI.UIs.Instance?.playerHUD?.itemPanelUI?.vehicleInfo;
        if (car.controlledByPlayer && ReferenceEquals(GameManager.Instance?.selectedVehicle, car) &&
            panel != null && panel.isActiveAndEnabled)
            panel.SetParkingZone(ParkingState.Legal, car.vehicleInstance.parkingNeighbourhood);
    }
}
