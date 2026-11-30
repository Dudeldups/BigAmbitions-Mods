#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Vehicles.VehicleTypes;

/// <summary>
/// Applies RangeRoverSport-specific catalogue and serialized NWH targets to the
/// generated native vehicle rig. Keep this separate from the GLB generator so
/// the model import and the vehicle-dynamics decisions remain independently
/// reviewable.
/// </summary>
public static class RangeRoverSportDrivingSetup
{
    // Keep the 405 kW OEM peak while softening the midrange and restoring the
    // upper-rpm power the latest run lacked beyond 110 km/h. The user will
    // validate the resulting 0-100 and high-speed times in the next test drive.
    private const float SystemPowerKilowatts = 405f;
    private const float TargetTopSpeedKph = 260f;
    private const float UnladenMassKg = 2335f;
    // Game economy and damage-response tuning targets, not RangeRoverSport specs.
    private const float DealerPriceTarget = 110475f;
    private const float DamageIntensityTarget = 0.64f;
    // VehicleType.brakeForce is the game catalogue value. NWH's physical brake
    // torque is configured separately below because the two APIs use different
    // scales.
    private const float VehicleTypeBrakeForceTarget = 3000f;
    // The latest CSV braking intervals average about 1.35-1.45 g, around the
    // requested 25% increase over the reference braking level.
    private const float NwhBrakeTorqueTarget = 4200f;
    // The SVR's rear steering behavior is not modeled by this NWH chassis.
    // Retain the target's measured front steering lock for this mod.
    private const float VehicleSteeringAngleTarget = 25.4f;
    // Native NWH TCS sharply limits engine output above threshold. Use its 0.10
    // default: it keeps near-redline time below 0.30 s per gear, while a 0.05
    // comparison gave up more acceleration for only a small first-gear gain.
    private const float TcsSlipThreshold = 0.10f;
    private const float EngineRevLimiterTargetRpm = 6500f;
    private const float SystemPowerPeakTargetRpm = 6000f;
    private const float WheelbaseMeters = 2.923f;
    private const float PublishedFrontWeightFraction = 0.50f;

    private const float FrontTireWidthMeters = 0.275f;
    private const float RearTireWidthMeters = 0.275f;
    private const float FrontTireAspectRatio = 0.45f;
    private const float RearTireAspectRatio = 0.45f;
    private const float RimDiameterInches = 21f;
    private const float FrontLoadRatingKg = 950f;
    private const float RearLoadRatingKg = 950f;
    private const float GravityMetersPerSecondSquared = 9.81f;

    // NWH starting points for a heavy, wide-tired GT. These are game tuning
    // values, not published RangeRoverSport spring, damper, or tire-friction data.
    private const float FrontSuspensionTravelMeters = 0.18f;
    private const float RearSuspensionTravelMeters = 0.18f;
    private const float FrontSpringForceLimitNewtons = 22000f;
    private const float RearSpringForceLimitNewtons = 23000f;
    private const float SuspensionBumpRate = 16000f;
    private const float SuspensionReboundRate = 18500f;
    private const float FrontLateralGrip = 1.30f;
    private const float RearLateralGrip = 1.35f;
    // Native arcade preset D=2 and NWH's longitudinal load factor=1.35;
    // Authored .50 caps contact force near 1.35 times load during acceleration.
    // RoadDynamics switches to .56 on native brake activation and restores this
    // baseline on release, preserving full power and the native TCS behavior.
    private const float ForwardGrip = 0.50f;
    private const float TireFrictionCircleStrength = 0.88f;
    private const float AntiRollBarForce = 8000f;
    private const float NwhEngineInertia = 0.28f;
    private const float NwhEngineLossPercent = 0.22f;
    private const float NwhClutchSlipTorque = 1600f;
    private const float NwhFinalDriveRatio = 3.2f;

    /// <summary>
    /// Configure the VehicleType and the generated RangeRoverSport prefab before it is
    /// saved. The caller owns asset loading/saving and prefab persistence.
    /// </summary>
    public static void Configure(GameObject vehicleRoot, VehicleType vehicleType)
    {
        if (vehicleRoot == null)
            throw new ArgumentNullException(nameof(vehicleRoot));
        if (vehicleType == null)
            throw new ArgumentNullException(nameof(vehicleType));

        ConfigureVehicleType(vehicleType);
        ConfigureConditionDamage(vehicleRoot);
        ConfigureMass(vehicleRoot);
        ConfigureBodyColliders(vehicleRoot);
        ConfigureWheels(vehicleRoot);
        ConfigurePowertrain(vehicleRoot);
        ConfigureTractionControl(vehicleRoot);
        ConfigureAerodynamics(vehicleRoot);
        ConfigureFuelCapacity(vehicleRoot);
    }

    private static void ConfigureConditionDamage(GameObject root)
    {
        var handler = FindComponent(root, "NWH.VehiclePhysics2.Damage.DamageHandler") ??
                      throw new InvalidOperationException("RangeRoverSport prefab has no native DamageHandler.");
        var serialized = new SerializedObject(handler);
        SetNumber(serialized, "damageIntensity", DamageIntensityTarget);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(handler);
    }
    private static void ConfigureVehicleType(VehicleType vehicleType)
    {
        var serialized = new SerializedObject(vehicleType);
        SetString(serialized, "vehicleTypeName",
            "rangeroversport-vehicle:vehicletype_rangeroversport");
        SetNumber(serialized, "price", DealerPriceTarget);
        SetNumber(serialized, "maxFuel", 105f); // published fuel capacity, litres
        SetNumber(serialized, "maxSpeed", TargetTopSpeedKph);
        SetNumber(serialized, "enginePower", SystemPowerKilowatts);
        SetNumber(serialized, "brakeForce", VehicleTypeBrakeForceTarget);
        SetNumber(serialized, "damageIntensity", DamageIntensityTarget);
        // Comparable vehicle setups set turnRadius to the
        // same degree value as NWH steering.maximumSteerAngle. This is a mod
        // target; the native rig has no RangeRoverSport rear-wheel-steer model.
        SetNumber(serialized, "turnRadius", Mathf.RoundToInt(VehicleSteeringAngleTarget));
        SetNumber(serialized, "maxCargoCapacity", 12f);
        SetBool(serialized, "fitsHandTruck", false);
        SetBool(serialized, "fitsFlatbed", false);
        SetBool(serialized, "autoParkSupported", true);
        SetBool(serialized, "hasRadio", true);
        SetBool(serialized, "isLuxuryCar", true);
        SetBool(serialized, "enclosed", true);
        SetNumber(serialized, "destinationsThatCanDeliver", 2f);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(vehicleType);
    }

    private static void ConfigureMass(GameObject vehicleRoot)
    {
        var body = vehicleRoot.GetComponent<Rigidbody>() ??
                   throw new InvalidOperationException("RangeRoverSport prefab has no Rigidbody.");
        body.mass = UnladenMassKg;

        // RangeRoverSport reports 49:51 front/rear weight distribution. With the
        // published wheelbase, this places the longitudinal centre of mass
        // 28.5 mm rearward of axle-midpoint (vehicle forward is +Z).
        var centerOfMass = new Vector3(
            0f,
            body.centerOfMass.y,
            -(0.5f - PublishedFrontWeightFraction) * WheelbaseMeters);
        body.centerOfMass = centerOfMass;

        var massComponent = FindComponentWithProperty(vehicleRoot, "baseMass") ??
                            throw new InvalidOperationException("RangeRoverSport prefab has no NWH mass component.");
        var serialized = new SerializedObject(massComponent);
        SetBool(serialized, "useDefaultMass", false);
        SetNumber(serialized, "baseMass", UnladenMassKg);
        SetNumber(serialized, "combinedMass", UnladenMassKg);
        SetBool(serialized, "useDefaultCenterOfMass", false);
        SetVector3(serialized, "centerOfMass", centerOfMass);
        SetVector3(serialized, "combinedCenterOfMass", centerOfMass);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureBodyColliders(GameObject vehicleRoot)
    {
        var bodyTransform = FindTransform(vehicleRoot.transform, "BodyCollider") ??
                            throw new InvalidOperationException("RangeRoverSport native BodyCollider object is missing.");
        var visualRoot = FindTransform(vehicleRoot.transform, "RangeRoverSportVisual") ??
                         throw new InvalidOperationException("RangeRoverSport model visual root is missing for collider fitting.");
        var bounds = CalculateVisualBounds(vehicleRoot.transform, visualRoot);
        var bumperPoints = new List<Vector2>();
        foreach (var filter in visualRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!filter.name.Contains("BumperF6_Mesh_012") || filter.sharedMesh == null ||
                !filter.TryGetComponent<MeshRenderer>(out var renderer) || !renderer.enabled)
                continue;
            using var meshData = MeshUtility.AcquireReadOnlyMeshData(filter.sharedMesh);
            using var vertices = new Unity.Collections.NativeArray<Vector3>(
                meshData[0].vertexCount, Unity.Collections.Allocator.Temp);
            meshData[0].GetVertices(vertices);
            var toRoot = vehicleRoot.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var vertex in vertices)
            {
                var point = toRoot.MultiplyPoint3x4(vertex);
                bumperPoints.Add(new Vector2(point.x, point.z));
            }
        }
        if (bumperPoints.Count == 0)
            throw new InvalidOperationException("RangeRoverSport: no front bumper mesh vertices for the collision hull.");

        var shoulderZ = bumperPoints.Min(point => point.y);
        var outline = new List<Vector2>
        {
            new Vector2(bounds.min.x, bounds.min.z), new Vector2(bounds.max.x, bounds.min.z),
            new Vector2(bounds.min.x, shoulderZ), new Vector2(bounds.max.x, shoulderZ),
        };
        // Sample the bumper in plan view so the convex hull follows both rounded
        // corners and the forward face without cooking individual grille details.
        for (var degrees = -90; degrees <= 90; degrees += 15)
        {
            var angle = degrees * Mathf.Deg2Rad;
            var normal = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            var support = bumperPoints[0];
            foreach (var point in bumperPoints)
                if (Vector2.Dot(point, normal) > Vector2.Dot(support, normal)) support = point;
            outline.Add(support);
            if (degrees == 0) outline.Add(new Vector2(support.x, bounds.max.z));
        }

        const string hullPath = "Assets/Mods/Range_Rover_Sport/Models/GeneratedMeshes/RangeRoverSportCollisionHull.asset";
        var hull = AssetDatabase.LoadAssetAtPath<Mesh>(hullPath);
        if (hull == null)
        {
            hull = new Mesh { name = "RangeRoverSportCollisionHull" };
            AssetDatabase.CreateAsset(hull, hullPath);
        }
        WriteCollisionHull(hull, outline, bounds.min.y, bounds.max.y,
            bodyTransform.worldToLocalMatrix * vehicleRoot.transform.localToWorldMatrix);
        EditorUtility.SetDirty(hull);

        foreach (var box in bodyTransform.GetComponents<BoxCollider>())
            box.enabled = false;
        var collider = bodyTransform.GetComponent<MeshCollider>();
        if (collider == null)
            collider = bodyTransform.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = null;
        collider.convex = true;
        collider.sharedMesh = hull;
        collider.enabled = true;
        collider.contactOffset = 0.002f;
        var nativeVehicle = vehicleRoot.GetComponent<VehicleController>() ??
                            throw new InvalidOperationException("RangeRoverSport native VehicleController is missing.");
        nativeVehicle.vehicleCollider = collider;
        EditorUtility.SetDirty(nativeVehicle);
        Debug.Log($"RangeRoverSport front bumper hull: shoulder z={shoulderZ:F3} m, " +
                  $"front z={bounds.max.z:F3} m, outline samples={outline.Count}.");
    }

    private static void WriteCollisionHull(Mesh mesh, List<Vector2> points, float bottom, float top, Matrix4x4 toCollider)
    {
        var sorted = points.Distinct().OrderBy(point => point.x).ThenBy(point => point.y).ToArray();
        var outline = new List<Vector2>();
        AddHullChain(outline, sorted);
        outline.RemoveAt(outline.Count - 1);
        AddHullChain(outline, sorted.Reverse());
        outline.RemoveAt(outline.Count - 1);
        if (outline.Count < 5)
            throw new InvalidOperationException("RangeRoverSport: the bumper hull has no tapered corners.");

        var vertices = new List<Vector3>(outline.Count * 2);
        foreach (var height in new[] { bottom, top })
            foreach (var point in outline)
                vertices.Add(toCollider.MultiplyPoint3x4(new Vector3(point.x, height, point.y)));

        var triangles = new List<int>();
        var count = outline.Count;
        for (var i = 1; i < count - 1; i++)
        {
            triangles.AddRange(new[] { 0, i, i + 1 });
            triangles.AddRange(new[] { count, count + i + 1, count + i });
        }
        for (var i = 0; i < count; i++)
        {
            var next = (i + 1) % count;
            triangles.AddRange(new[] { i, i + count, next, next, i + count, next + count });
        }
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
    }

    private static void AddHullChain(List<Vector2> outline, IEnumerable<Vector2> points)
    {
        var start = outline.Count;
        foreach (var point in points)
        {
            while (outline.Count >= start + 2)
            {
                var previous = outline[outline.Count - 1] - outline[outline.Count - 2];
                var next = point - outline[outline.Count - 1];
                if (previous.x * next.y - previous.y * next.x > 0.00001f)
                    break;
                outline.RemoveAt(outline.Count - 1);
            }
            outline.Add(point);
        }
    }

    internal static Bounds CalculateVisualBounds(Transform vehicleRoot, Transform visualRoot)
    {
        var bounds = new Bounds();
        var found = false;
        var front = float.NegativeInfinity;
        foreach (var renderer in visualRoot.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || !renderer.enabled || renderer.forceRenderingOff)
                continue;
            var mesh = renderer is SkinnedMeshRenderer skinned
                ? skinned.sharedMesh
                : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null)
                continue;
            var localBounds = renderer is SkinnedMeshRenderer skinnedRenderer
                ? skinnedRenderer.localBounds
                : mesh.bounds;
            var half = localBounds.extents;
            var meshToVehicle = vehicleRoot.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            if (mesh.isReadable)
            {
                foreach (var vertex in mesh.vertices)
                    front = Mathf.Max(front, meshToVehicle.MultiplyPoint3x4(vertex).z);
            }
            else
            {
                // Keep the conservative bound for any mesh that cannot be inspected.
                for (var x = -1; x <= 1; x += 2)
                for (var y = -1; y <= 1; y += 2)
                for (var z = -1; z <= 1; z += 2)
                    front = Mathf.Max(front, meshToVehicle.MultiplyPoint3x4(
                        localBounds.center + Vector3.Scale(half, new Vector3(x, y, z))).z);
            }
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var vertex = localBounds.center + Vector3.Scale(half, new Vector3(x, y, z));
                var rootPoint = vehicleRoot.InverseTransformPoint(renderer.transform.TransformPoint(vertex));
                if (!found)
                {
                    bounds = new Bounds(rootPoint, Vector3.zero);
                    found = true;
                }
                else
                    bounds.Encapsulate(rootPoint);
            }
        }
        if (!found)
            throw new InvalidOperationException("RangeRoverSport visual model contains no mesh bounds for collider fitting.");
        // Rotated mesh AABBs can put empty space in front of the bumper.
        // Keep the established rear, width and height, and fit the nose to vertices.
        var maximum = bounds.max;
        maximum.z = front;
        bounds.SetMinMax(bounds.min, maximum);
        return bounds;
    }

    private static void ConfigureWheels(GameObject vehicleRoot)
    {
        var wheels = new Dictionary<string, (float Radius, float Width, float LoadRating)>();
        var frontRadius = NominalTireRadiusMeters(FrontTireWidthMeters, FrontTireAspectRatio);
        var rearRadius = NominalTireRadiusMeters(RearTireWidthMeters, RearTireAspectRatio);
        wheels.Add("FrontLeft_WheelController", (frontRadius, FrontTireWidthMeters, FrontLoadRatingKg));
        wheels.Add("FrontRight_WheelController", (frontRadius, FrontTireWidthMeters, FrontLoadRatingKg));
        wheels.Add("RearLeft_WheelController", (rearRadius, RearTireWidthMeters, RearLoadRatingKg));
        wheels.Add("RearRight_WheelController", (rearRadius, RearTireWidthMeters, RearLoadRatingKg));

        foreach (var pair in wheels)
        {
            var wheelTransform = FindTransform(vehicleRoot.transform, pair.Key) ??
                                 throw new InvalidOperationException("RangeRoverSport wheel controller is missing: " + pair.Key);
            var wheelController = FindComponent(wheelTransform.gameObject, "WheelController") ??
                                  throw new InvalidOperationException("RangeRoverSport NWH wheel component is missing: " + pair.Key);
            var serialized = new SerializedObject(wheelController);
            SetRelativeNumber(serialized, "wheel.radius", pair.Value.Radius);
            SetRelativeNumber(serialized, "wheel.width", pair.Value.Width);
            SetNumber(serialized, "loadRating", pair.Value.LoadRating * GravityMetersPerSecondSquared);
            var isFront = pair.Key.StartsWith("Front", StringComparison.Ordinal);
            SetRelativeNumber(
                serialized,
                "spring.maxLength",
                isFront ? FrontSuspensionTravelMeters : RearSuspensionTravelMeters);
            SetRelativeNumber(
                serialized,
                "spring.maxForce",
                isFront ? FrontSpringForceLimitNewtons : RearSpringForceLimitNewtons);
            SetRelativeNumber(serialized, "damper.bumpRate", SuspensionBumpRate);
            SetRelativeNumber(serialized, "damper.reboundRate", SuspensionReboundRate);
            SetRelativeNumber(
                serialized,
                "sideFriction.grip",
                isFront ? FrontLateralGrip : RearLateralGrip);
            SetRelativeNumber(serialized, "forwardFriction.grip", ForwardGrip);
            SetRelativeNumber(serialized, "frictionCircleStrength", TireFrictionCircleStrength);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static float NominalTireRadiusMeters(float widthMeters, float aspectRatio)
    {
        var rimDiameterMeters = RimDiameterInches * 0.0254f;
        var sidewallHeightMeters = widthMeters * aspectRatio;
        // Nominal unloaded radius from the published 275/45 R21 fitment.
        return (rimDiameterMeters + 2f * sidewallHeightMeters) * 0.5f;
    }

    private static void ConfigurePowertrain(GameObject vehicleRoot)
    {
        var controller = FindComponent(vehicleRoot, "NWH.VehiclePhysics2.VehicleController") ??
                         throw new InvalidOperationException("RangeRoverSport prefab has no NWH VehicleController.");
        var serialized = new SerializedObject(controller);

        SetRelativeNumber(serialized, "brakes.maxTorque", NwhBrakeTorqueTarget);
        SetRelativeNumber(serialized, "powertrain.engine.maxPower", SystemPowerKilowatts);
        SetRelativeNumber(serialized, "powertrain.engine.inertia", NwhEngineInertia);
        SetRelativeNumber(serialized, "powertrain.engine.engineLossPercent", NwhEngineLossPercent);
        SetRelativeNumber(serialized, "powertrain.engine.idleRPM", 900f);
        SetRelativeNumber(serialized, "powertrain.engine.revLimiterRPM", EngineRevLimiterTargetRpm);
        SetRelativeBool(serialized, "powertrain.engine.stallingEnabled", false);
        // Model the published combined system output through one NWH engine.
        // Avoid multiplying the native power curve by a launch-time ratio: that
        // incorrectly removed more than half the power at every road speed.
        SetRelativeBool(serialized, "powertrain.engine.forcedInduction.useForcedInduction", false);
        SetRelativeNumber(serialized, "powertrain.engine.forcedInduction.powerGainMultiplier", 1f);

        var powerCurve = FindRelativeProperty(serialized, "powertrain.engine.powerCurve");
        if (powerCurve?.propertyType != SerializedPropertyType.AnimationCurve)
            throw new InvalidOperationException("RangeRoverSport NWH engine power curve is missing.");
        powerCurve.animationCurveValue = CreateSystemPowerCurve();

        SetRelativeNumber(serialized, "powertrain.clutch.engagementRPM", 1200f);
        SetRelativeNumber(serialized, "powertrain.clutch.throttleEngagementOffsetRPM", 500f);
        SetRelativeNumber(serialized, "powertrain.clutch.slipTorque", NwhClutchSlipTorque);
        SetRelativeNumber(serialized, "powertrain.transmission.forwardGearCount", 8f);
        SetRelativeNumber(serialized, "powertrain.transmission.reverseGearCount", 1f);
        // No authoritative individual ratio set was found. Retain the template's
        // 8-speed ratios and use its 3.20 final drive as an explicit NWH start.
        SetRelativeNumber(serialized, "powertrain.transmission.finalGearRatio", NwhFinalDriveRatio);
        SetRelativeNumber(serialized, "powertrain.transmission.shiftDuration", 0.08f);
        SetRelativeNumber(serialized, "powertrain.transmission._downshiftRPM", 3800f);
        SetRelativeNumber(serialized, "powertrain.transmission._upshiftRPM", 6200f);
        SetRelativeNumber(serialized, "powertrain.transmission.transmissionType", 1f);
        SetRelativeNumber(serialized, "steering.maximumSteerAngle", VehicleSteeringAngleTarget);

        var wheelGroups = FindRelativeProperty(serialized, "powertrain.wheelGroups");
        if (wheelGroups == null || !wheelGroups.isArray || wheelGroups.arraySize != 2)
            throw new InvalidOperationException("RangeRoverSport NWH front and rear axle groups are missing.");
        for (var index = 0; index < wheelGroups.arraySize; index++)
        {
            var antiRoll = wheelGroups.GetArrayElementAtIndex(index)
                .FindPropertyRelative("antiRollBarForce");
            if (antiRoll?.propertyType != SerializedPropertyType.Float)
                throw new InvalidOperationException("RangeRoverSport NWH axle anti-roll setting is missing.");
            antiRoll.floatValue = AntiRollBarForce;
        }

        var differentials = FindRelativeProperty(serialized, "powertrain.differentials");
        if (differentials == null || !differentials.isArray || differentials.arraySize != 3)
            throw new InvalidOperationException("RangeRoverSport AWD front, rear and centre differentials are missing.");
        var gears = FindRelativeProperty(serialized, "powertrain.transmission.gears");
        if (gears == null || !gears.isArray || gears.arraySize < 10)
            throw new InvalidOperationException("RangeRoverSport eight-speed gear array is missing or incomplete.");
        // Shorter reverse gearing increases wheel torque after the clutch engages.
        // Leave the forward ratios and final drive at their existing values.
        gears.GetArrayElementAtIndex(0).floatValue = -3.40f;
        // Retain the existing AWD topology and neutral center bias.
        var centerDifferential = FindDifferentialByName(differentials, "Center Differential");
        var centerBias = centerDifferential?.FindPropertyRelative("biasAB");
        if (centerBias?.propertyType != SerializedPropertyType.Float)
            throw new InvalidOperationException("RangeRoverSport NWH center differential bias is missing.");
        centerBias.floatValue = 0.5f;

        serialized.ApplyModifiedPropertiesWithoutUndo();
        ConfigureSpeedLimiter(vehicleRoot);
    }

    private static SerializedProperty? FindDifferentialByName(SerializedProperty differentials, string name)
    {
        for (var index = 0; index < differentials.arraySize; index++)
        {
            var differential = differentials.GetArrayElementAtIndex(index);
            var differentialName = differential.FindPropertyRelative("name");
            if (differentialName?.propertyType == SerializedPropertyType.String &&
                string.Equals(differentialName.stringValue, name, StringComparison.Ordinal))
                return differential;
        }
        return null;
    }

    private static AnimationCurve CreateSystemPowerCurve()
    {
        // Approximate the SVR's supercharged V8 curve. The latest CSV reached
        // 0-100 km/h in 3.51 s (faster than the 4.7 s factory figure) while
        // restoring the 200-250 km/h pull to about 11.1 s and the 260 km/h
        // limiter. Reduce low/mid RPM output while preserving upper-end power.
        return new AnimationCurve(
            new Keyframe(0f, 0f),
            new Keyframe(1000f / EngineRevLimiterTargetRpm, 0.04f),
            new Keyframe(2000f / EngineRevLimiterTargetRpm, 0.10f),
            new Keyframe(3500f / EngineRevLimiterTargetRpm, 0.24f),
            new Keyframe(4000f / EngineRevLimiterTargetRpm, 0.38f),
            new Keyframe(4500f / EngineRevLimiterTargetRpm, 0.68f),
            new Keyframe(4750f / EngineRevLimiterTargetRpm, 0.80f),
            new Keyframe(5000f / EngineRevLimiterTargetRpm, 0.88f),
            new Keyframe(5400f / EngineRevLimiterTargetRpm, 0.95f),
            new Keyframe(5600f / EngineRevLimiterTargetRpm, 0.98f),
            new Keyframe(5800f / EngineRevLimiterTargetRpm, 1.00f),
            new Keyframe(SystemPowerPeakTargetRpm / EngineRevLimiterTargetRpm, 1.00f),
            new Keyframe(1f, 0.86f));
    }

    private static void ConfigureAerodynamics(GameObject vehicleRoot)
    {
        // Use NWH's existing quadratic drag model. These are explicit tuning
        // parameters, not claimed OEM wind-tunnel data. No artificial downforce.
        var wrapper = vehicleRoot.GetComponent<NWH.VehiclePhysics2.Modules.Aerodynamics.AerodynamicsModuleWrapper>() ??
                      vehicleRoot.AddComponent<NWH.VehiclePhysics2.Modules.Aerodynamics.AerodynamicsModuleWrapper>();
        var serialized = new SerializedObject(wrapper);
        SetRelativeBool(serialized, "module.simulateDrag", true);
        SetRelativeBool(serialized, "module.simulateDownforce", false);
        SetVector3(serialized, "module.dimensions", new Vector3(1.983f, 1.780f, 4.850f));
        SetRelativeNumber(serialized, "module.frontalCd", 0.35f);
        SetRelativeNumber(serialized, "module.sideCd", 0f);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureTractionControl(GameObject vehicleRoot)
    {
        // This NWH build has no configurable TCS enable flag: the module wrapper
        // registers its native power modifier with the vehicle when enabled.
        // `module.active` is runtime telemetry, so only configure its threshold.
        var wrapper = vehicleRoot.GetComponent<NWH.VehiclePhysics2.Modules.TCS.TCSModuleWrapper>() ??
                      vehicleRoot.AddComponent<NWH.VehiclePhysics2.Modules.TCS.TCSModuleWrapper>();
        var serialized = new SerializedObject(wrapper);
        SetRelativeNumber(serialized, "module.slipThreshold", TcsSlipThreshold);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureSpeedLimiter(GameObject vehicleRoot)
    {
        var limiter = FindComponent(vehicleRoot, "SpeedLimiterModuleWrapper") ??
                      throw new InvalidOperationException("RangeRoverSport prefab has no NWH speed limiter module.");
        var serialized = new SerializedObject(limiter);
        SetRelativeNumber(serialized, "module.speedLimit", TargetTopSpeedKph);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureFuelCapacity(GameObject vehicleRoot)
    {
        var fuel = FindComponent(vehicleRoot, "FuelModuleWrapper") ??
                   throw new InvalidOperationException("RangeRoverSport prefab has no NWH fuel module.");
        var serialized = new SerializedObject(fuel);
        SetRelativeBool(serialized, "module.useFuel", true);
        SetRelativeNumber(serialized, "module.amount", 105f);
        SetRelativeNumber(serialized, "module.capacity", 105f);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Component? FindComponent(GameObject root, string fullNameOrTypeName)
    {
        foreach (var component in root.GetComponents<MonoBehaviour>())
        {
            if (component != null &&
                (string.Equals(component.GetType().FullName, fullNameOrTypeName, StringComparison.Ordinal) ||
                 string.Equals(component.GetType().Name, fullNameOrTypeName, StringComparison.Ordinal)))
                return component;
        }
        return null;
    }

    private static Component? FindComponentWithProperty(GameObject root, string propertyName)
    {
        foreach (var component in root.GetComponents<MonoBehaviour>())
        {
            if (component == null)
                continue;
            var serialized = new SerializedObject(component);
            if (serialized.FindProperty(propertyName) != null)
                return component;
        }
        return null;
    }

    private static Transform? FindTransform(Transform root, string name)
    {
        foreach (var candidate in root.GetComponentsInChildren<Transform>(true))
        {
            if (string.Equals(candidate.name, name, StringComparison.Ordinal))
                return candidate;
        }
        return null;
    }

    private static SerializedProperty? FindRelativeProperty(SerializedObject serialized, string path)
    {
        SerializedProperty? current = null;
        foreach (var segment in path.Split('.'))
        {
            current = current == null
                ? serialized.FindProperty(segment)
                : current.FindPropertyRelative(segment);
            if (current == null)
                return null;
        }
        return current;
    }

    private static void SetString(SerializedObject serialized, string name, string value)
    {
        var property = serialized.FindProperty(name);
        if (property?.propertyType != SerializedPropertyType.String)
            throw new InvalidOperationException("RangeRoverSport VehicleType string field is missing: " + name);
        property.stringValue = value;
    }

    private static void SetBool(SerializedObject serialized, string name, bool value)
    {
        var property = serialized.FindProperty(name);
        if (property?.propertyType != SerializedPropertyType.Boolean)
            throw new InvalidOperationException("RangeRoverSport VehicleType Boolean field is missing: " + name);
        property.boolValue = value;
    }

    private static void SetNumber(SerializedObject serialized, string name, float value)
    {
        var property = serialized.FindProperty(name);
        if (property == null)
            throw new InvalidOperationException("RangeRoverSport serialized number field is missing: " + name);
        if (property.propertyType == SerializedPropertyType.Float)
            property.floatValue = value;
        else if (property.propertyType == SerializedPropertyType.Integer)
            property.intValue = Mathf.RoundToInt(value);
        else if (property.propertyType == SerializedPropertyType.Enum)
            property.intValue = Mathf.RoundToInt(value);
        else
            throw new InvalidOperationException("RangeRoverSport serialized field is not numeric: " + name);
    }

    private static void SetVector3(SerializedObject serialized, string name, Vector3 value)
    {
        var property = serialized.FindProperty(name);
        if (property?.propertyType != SerializedPropertyType.Vector3)
            throw new InvalidOperationException("RangeRoverSport serialized Vector3 field is missing: " + name);
        property.vector3Value = value;
    }

    private static void SetRelativeBool(SerializedObject serialized, string path, bool value)
    {
        var property = FindRelativeProperty(serialized, path);
        if (property?.propertyType != SerializedPropertyType.Boolean)
            throw new InvalidOperationException("RangeRoverSport serialized Boolean field is missing: " + path);
        property.boolValue = value;
    }

    private static void SetRelativeNumber(SerializedObject serialized, string path, float value)
    {
        var property = FindRelativeProperty(serialized, path);
        if (property == null)
            throw new InvalidOperationException("RangeRoverSport serialized number field is missing: " + path);
        if (property.propertyType == SerializedPropertyType.Float)
            property.floatValue = value;
        else if (property.propertyType == SerializedPropertyType.Integer)
            property.intValue = Mathf.RoundToInt(value);
        else if (property.propertyType == SerializedPropertyType.Enum)
            property.intValue = Mathf.RoundToInt(value);
        else
            throw new InvalidOperationException("RangeRoverSport serialized field is not numeric: " + path);
    }
}



