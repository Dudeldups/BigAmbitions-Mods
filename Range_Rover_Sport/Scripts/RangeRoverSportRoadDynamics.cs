#nullable enable
using System;
using System.Collections;
using BAModAPI;
using NWH.WheelController3D;
using NWH.VehiclePhysics2.Powertrain;
using UnityEngine;
using PhysicsVehicle = NWH.VehiclePhysics2.VehicleController;

/// <summary>
/// Applies brake grip and reverse clutch tuning on native NWH transitions.
/// </summary>
[DefaultExecutionOrder(80)] // NWH VehicleController solves the powertrain at order 90.
internal sealed class RangeRoverSportRoadDynamics : MonoBehaviour
{
    private const float BrakingForwardGrip = 0.56f;
    private const float ReverseEngagementRpm = 1100f;
    private const float ReverseThrottleOffsetRpm = 300f;
    private const float ReverseLockStartMps = 1.6f;
    private const float ReverseLockEndMps = 5.2f;

    private PhysicsVehicle? physics;
    private ModContext? context;
    private WheelController[] wheels = Array.Empty<WheelController>();
    private float[] baselineForwardGrips = Array.Empty<float>();
    private Coroutine? reapplyCoroutine;
    private bool subscribed;
    private bool shuttingDown;
    private bool? brakingGripApplied;
    private ClutchComponent.ClutchControlType forwardClutchControl;
    private float forwardClutchInput;
    private bool reverseClutchApplied;
    private bool reverseLockLogged;

    internal static RangeRoverSportRoadDynamics? Configure(
        GameObject vehicleRoot,
        ModContext? modContext)
    {
        if (vehicleRoot == null)
            throw new ArgumentNullException(nameof(vehicleRoot));

        var controller = vehicleRoot.GetComponent<PhysicsVehicle>() ??
                         vehicleRoot.GetComponentInChildren<PhysicsVehicle>(true);
        if (controller == null)
        {
            modContext?.Logger.Warn(
                $"RangeRoverSport drivetrain vehicle={vehicleRoot.GetInstanceID()}: " +
                "brake-grip setup could not find the NWH VehicleController.");
            return null;
        }

        var roadDynamics = vehicleRoot.GetComponent<RangeRoverSportRoadDynamics>();
        if (roadDynamics == null)
            roadDynamics = vehicleRoot.AddComponent<RangeRoverSportRoadDynamics>();
        if (roadDynamics.Initialize(controller, modContext))
            return roadDynamics;

        roadDynamics.Shutdown();
        Destroy(roadDynamics);
        return null;
    }

    // The editor physics fixture uses the same setup entry point as player vehicles.
    internal static Component? ConfigureForPhysicsFixture(GameObject vehicleRoot) =>
        Configure(vehicleRoot, null);

    internal bool Initialize(PhysicsVehicle controller, ModContext? modContext)
    {
        if (physics != null && physics != controller)
        {
            Unsubscribe();
            RestoreBaselineGrip("controller-rebind");
            RestoreForwardClutch();
            StopReapplyCoroutine();
            wheels = Array.Empty<WheelController>();
            baselineForwardGrips = Array.Empty<float>();
            brakingGripApplied = null;
        }

        physics = controller;
        context = modContext;
        shuttingDown = false;
        if (wheels.Length == 0)
        {
            wheels = controller.GetComponentsInChildren<WheelController>(true);
            if (wheels.Length == 0)
            {
                context?.Logger.Warn(
                    $"RangeRoverSport drivetrain vehicle={controller.GetInstanceID()}: " +
                    "brake-grip setup found no NWH WheelController components.");
                return false;
            }

            baselineForwardGrips = new float[wheels.Length];
            for (var index = 0; index < wheels.Length; index++)
                baselineForwardGrips[index] = wheels[index].forwardFriction.grip;
        }

        Subscribe();
        ScheduleReapply();
        return true;
    }

    private void OnEnable()
    {
        if (physics == null || shuttingDown)
            return;
        Subscribe();
        ScheduleReapply();
    }

    private void OnDisable()
    {
        StopReapplyCoroutine();
        Unsubscribe();
        RestoreBaselineGrip("component-disabled");
        RestoreForwardClutch();
    }

    private void OnDestroy() => Shutdown();

    internal void Shutdown()
    {
        if (shuttingDown)
            return;
        shuttingDown = true;
        StopReapplyCoroutine();
        Unsubscribe();
        RestoreBaselineGrip("mod-unload");
        RestoreForwardClutch();
        physics = null;
        context = null;
        wheels = Array.Empty<WheelController>();
        baselineForwardGrips = Array.Empty<float>();
    }

    private void Subscribe()
    {
        if (!isActiveAndEnabled || physics == null || subscribed)
            return;

        physics.brakes.onBrakesActivate.RemoveListener(HandleBrakesActivated);
        physics.brakes.onBrakesActivate.AddListener(HandleBrakesActivated);
        physics.brakes.onBrakesDeactivate.RemoveListener(HandleBrakesDeactivated);
        physics.brakes.onBrakesDeactivate.AddListener(HandleBrakesDeactivated);
        physics.onVehicleInitialized.RemoveListener(HandleVehicleInitialized);
        physics.onVehicleInitialized.AddListener(HandleVehicleInitialized);
        physics.onEnable.RemoveListener(HandleVehicleEnabled);
        physics.onEnable.AddListener(HandleVehicleEnabled);
        physics.powertrain.transmission.onShift.AddListener(HandleShift);
        subscribed = true;
        ApplyGrip(physics.brakes.IsBraking, "initialize");
        HandleShift();
    }

    private void Unsubscribe()
    {
        if (physics == null || !subscribed)
            return;

        physics.brakes.onBrakesActivate.RemoveListener(HandleBrakesActivated);
        physics.brakes.onBrakesDeactivate.RemoveListener(HandleBrakesDeactivated);
        physics.onVehicleInitialized.RemoveListener(HandleVehicleInitialized);
        physics.onEnable.RemoveListener(HandleVehicleEnabled);
        physics.powertrain.transmission.onShift.RemoveListener(HandleShift);
        subscribed = false;
    }

    private void HandleBrakesActivated() => ApplyGrip(true, "native-brakes-activate");

    private void HandleBrakesDeactivated() => ApplyGrip(false, "native-brakes-deactivate");

    private void HandleVehicleInitialized() => ScheduleReapply();

    private void HandleVehicleEnabled() => ScheduleReapply();

    private void HandleShift()
    {
        if (physics == null)
            return;
        if (physics.powertrain.transmission.Gear >= 0)
        {
            RestoreForwardClutch();
            return;
        }
        if (reverseClutchApplied)
            return;

        var clutch = physics.powertrain.clutch;
        forwardClutchControl = clutch.controlType;
        forwardClutchInput = clutch.clutchInput;
        clutch.controlType = ClutchComponent.ClutchControlType.Manual;
        reverseClutchApplied = true;
        reverseLockLogged = false;
        FixedUpdate();
        RangeRoverSportDiagnostics.DrivetrainInfo(context,
            $"vehicle={physics.GetInstanceID()} reverse clutch lock ramp={ReverseLockStartMps:0.0}–{ReverseLockEndMps:0.0} m/s.");
    }

    private void FixedUpdate()
    {
        if (!reverseClutchApplied || physics == null)
            return;
        var powertrain = physics.powertrain;
        var clutch = powertrain.clutch;
        var engine = powertrain.engine;
        var transmission = powertrain.transmission;
        if (engine.OutputRPM < engine.idleRPM)
        {
            clutch.clutchInput = 0f;
            return;
        }
        if (transmission.isShifting)
        {
            clutch.clutchInput = Mathf.Abs(Mathf.Cos(Mathf.PI * transmission.shiftProgress));
            return;
        }

        // NWH's automatic clutch forces full engagement above 3 m/s.
        // Replace that step with a speed blend while the reverse gear is engaged.
        var throttle = physics.input.InputSwappedThrottle;
        var threshold = ReverseEngagementRpm + ReverseThrottleOffsetRpm * throttle * throttle;
        var ramp = Mathf.Clamp01((Mathf.Max(clutch.InputRPM, clutch.OutputRPM) - threshold) /
                                 Mathf.Max(1f, clutch.engagementRange));
        var speedBlend = Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(ReverseLockStartMps, ReverseLockEndMps, Mathf.Abs(physics.Speed)));
        clutch.clutchInput = Mathf.Lerp(ramp, 1f, speedBlend);
        if (speedBlend < 1f || reverseLockLogged)
            return;
        reverseLockLogged = true;
        RangeRoverSportDiagnostics.DrivetrainInfo(context,
            $"vehicle={physics.GetInstanceID()} reverse clutch locked at {physics.Speed * 3.6f:0.0} km/h, rpm={engine.OutputRPM:0}.");
    }

    private void RestoreForwardClutch()
    {
        if (physics == null || !reverseClutchApplied)
            return;
        var clutch = physics.powertrain.clutch;
        clutch.controlType = forwardClutchControl;
        clutch.clutchInput = forwardClutchInput;
        reverseClutchApplied = false;
    }

    private void ScheduleReapply()
    {
        if (!isActiveAndEnabled || physics == null || shuttingDown)
            return;

        StopReapplyCoroutine();
        reapplyCoroutine = StartCoroutine(ReapplyAfterNativeLifecycle());
    }

    private IEnumerator ReapplyAfterNativeLifecycle()
    {
        // NWH initialization can reset wheel friction after its lifecycle events.
        yield return null;
        reapplyCoroutine = null;
        if (physics == null || shuttingDown || !isActiveAndEnabled)
            yield break;

        ApplyGrip(physics.brakes.IsBraking, "post-native-lifecycle");
        HandleShift();
    }

    private void StopReapplyCoroutine()
    {
        if (reapplyCoroutine == null)
            return;
        StopCoroutine(reapplyCoroutine);
        reapplyCoroutine = null;
    }

    private void ApplyGrip(bool braking, string reason)
    {
        if (wheels.Length != baselineForwardGrips.Length)
            return;

        for (var index = 0; index < wheels.Length; index++)
        {
            if (wheels[index] == null)
                continue;
            wheels[index].forwardFriction.grip =
                braking ? BrakingForwardGrip : baselineForwardGrips[index];
        }

        if (brakingGripApplied == braking)
            return;

        brakingGripApplied = braking;
        RangeRoverSportDiagnostics.DrivetrainInfo(
            context,
            $"brake grip vehicle={physics?.GetInstanceID()}, braking={braking}, " +
            $"forwardGrip={(braking ? BrakingForwardGrip.ToString("0.00") : "authored baseline")}, " +
            $"wheels={wheels.Length}, source='{reason}'.");
    }

    private void RestoreBaselineGrip(string reason)
    {
        if (wheels.Length != baselineForwardGrips.Length)
            return;
        ApplyGrip(false, reason);
    }
}

