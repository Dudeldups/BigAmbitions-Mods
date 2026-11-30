#nullable enable
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Vehicles.VehicleTypes;

public static class RangeRoverSportAssetChecks
{
    private const string Root = "Assets/Mods/Range_Rover_Sport/";
    private const string PrefabPath = Root + "RangeRoverSport.prefab";
    private const string TypePath = Root + "RangeRoverSport.asset";
    private const string MeshFolder = Root + "Models/GeneratedMeshes";
    private const string MaterialFolder = Root + "Models/GeneratedMaterials";
    private const string TextureFolder = MaterialFolder + "/Textures";
    private const string VehiclePaintShaderPath = "Assets/_BaDependencies/Shaders/Vehicles/SH_Vehicle.shadergraph";
    private const uint DecalRenderingLayerMask = 0x0000FF00u;

    [MenuItem("Big Ambitions Mods/Scaffold/Verify RangeRoverSport Assets")]
    public static void Verify()
    {
        var type = AssetDatabase.LoadAssetAtPath<VehicleType>(TypePath);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (type == null || prefab == null)
            throw new InvalidOperationException("RangeRoverSport: target VehicleType asset or player prefab is missing.");
        if (!string.Equals(type.vehicleTypeName, "rangeroversport-vehicle:vehicletype_rangeroversport", StringComparison.Ordinal) ||
            Mathf.Abs(type.price - 110475f) > 0.1f || Mathf.Abs(type.maxFuel - 105f) > 0.1f ||
            type.maxSpeed != 260 || Mathf.Abs(type.enginePower - 405f) > 0.1f ||
            type.maxCargoCapacity != 12)
            throw new InvalidOperationException("RangeRoverSport: target identity or launch catalogue data is invalid.");

        var native = prefab.GetComponent<VehicleController>();
        var nwh = prefab.GetComponent<NWH.VehiclePhysics2.VehicleController>();
        if (native == null || nwh == null || nwh.stateSettings == null || prefab.GetComponent<Rigidbody>() == null)
            throw new InvalidOperationException("RangeRoverSport: native vehicle physics components are incomplete.");
        var primaryBodyCollider = native.vehicleCollider as MeshCollider;
        if (primaryBodyCollider == null || !primaryBodyCollider.enabled || !primaryBodyCollider.convex ||
            primaryBodyCollider.sharedMesh == null || primaryBodyCollider.sharedMesh.vertexCount <= 8 || primaryBodyCollider.isTrigger ||
            primaryBodyCollider.transform.name != "BodyCollider")
            throw new InvalidOperationException("RangeRoverSport: the game vehicle collider must reference the active tapered convex body hull.");
        RangeRoverSportCrashSoundSetup.VerifyBindings(prefab);
        var wheelControllers = prefab.GetComponentsInChildren<Component>(true)
            .Where(component => component != null && component.GetType().Name == "WheelController").ToArray();
        if (wheelControllers.Length != 4)
            throw new InvalidOperationException("RangeRoverSport: expected four native wheel controllers.");
        foreach (var wheel in wheelControllers)
        {
            var serialized = new SerializedObject(wheel);
            var visual = serialized.FindProperty("wheel.visual")?.objectReferenceValue as GameObject;
            var uprightVisual = serialized.FindProperty("wheel.nonRotatingVisual")?.objectReferenceValue as GameObject;
            var visualTransform = serialized.FindProperty("wheel.visualTransform")?.objectReferenceValue as Transform;
            if (visual == null || visual.transform.parent == null || visualTransform != null || uprightVisual == null)
                throw new InvalidOperationException("RangeRoverSport: wheel geometry/binding is incomplete on " + wheel.name);
            VerifyWheelVisual(prefab.transform, visual, wheel.name + " rolling");
            VerifyWheelVisual(prefab.transform, uprightVisual, wheel.name + " upright");
            var hubBadge = visual.GetComponentsInChildren<MeshRenderer>(true)
                .Where(renderer => renderer.enabled)
                .SelectMany(renderer => renderer.sharedMaterials)
                .FirstOrDefault(material => material != null &&
                    material.name == "RangeRoverSport_rM_RimBadge_Max1_Prepared");
            if (hubBadge == null || !hubBadge.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
                hubBadge.GetTexture("_BaseColorMap") == null || hubBadge.GetFloat("_ZWrite") != 0f)
                throw new InvalidOperationException("RangeRoverSport: missing transparent hub badge on " + wheel.name);
            if (visual.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(renderer => renderer != null && renderer.enabled) ||
                uprightVisual.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(renderer => renderer != null && renderer.enabled))
                throw new InvalidOperationException("RangeRoverSport: wheel geometry still depends on skinned source bones on " + wheel.name);
        }

        var visualRoot = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "RangeRoverSportVisual");
        if (visualRoot == null || visualRoot.GetComponentsInChildren<Renderer>(true).Length == 0)
            throw new InvalidOperationException("RangeRoverSport: imported target model geometry is missing.");
        VerifyVisibleRenderers(prefab);
        var measuredBodyBounds = RangeRoverSportDrivingSetup.CalculateVisualBounds(prefab.transform, visualRoot);
        if (!TryGetBodyColliderBounds(prefab.transform, out var serializedBodyBounds) ||
            !BoundsNearlyEqual(measuredBodyBounds, serializedBodyBounds, 0.02f))
            throw new InvalidOperationException(
                $"RangeRoverSport: body hitbox must follow the measured model bounds; " +
                $"visual={measuredBodyBounds}, collider={serializedBodyBounds}.");
        var carFeatures = prefab.GetComponent<CarFeatures>();
        if (carFeatures?.bodyMeshes == null || carFeatures.bodyMeshes.Length == 0 ||
            carFeatures.bodyMeshes.Any(renderer => renderer == null || !renderer.sharedMaterials.Any(material =>
                material != null && (material.name.StartsWith("RangeRoverSport_Paint_Prepared", StringComparison.Ordinal) ||
                                     material.name.StartsWith("RangeRoverSport_OEMPaint_Prepared", StringComparison.Ordinal) ||
                                     material.name.StartsWith("RangeRoverSport_CaliperAZonePaint_Prepared", StringComparison.Ordinal)))))
            throw new InvalidOperationException(
                "RangeRoverSport: native repaint bindings contain a renderer without a target body-paint or caliper-paint slot.");
        var materials = prefab.GetComponentsInChildren<Renderer>(true).SelectMany(renderer => renderer.sharedMaterials)
            .Where(material => material != null).ToArray();
        if (!materials.Any(material => material.name.StartsWith("RangeRoverSport_GlassMtl_Prepared", StringComparison.Ordinal)))
            throw new InvalidOperationException("RangeRoverSport: transparent cabin glass material is missing.");

        var obstacle = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "RangeRoverSport_NavMeshObstacle")
            ?.GetComponent<UnityEngine.AI.NavMeshObstacle>();
        var nativeObstacle = new SerializedObject(native).FindProperty("navMeshObstacle")?.objectReferenceValue as
                             UnityEngine.AI.NavMeshObstacle;
        if (obstacle == null || !obstacle.enabled || nativeObstacle != obstacle ||
            obstacle.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer != null && renderer.enabled))
            throw new InvalidOperationException("RangeRoverSport: target-owned NavMesh exit safeguard is invalid.");
        VerifyExitNavigationGeometry(prefab, obstacle);

        foreach (var dependency in AssetDatabase.GetDependencies(PrefabPath, true)
                     .Concat(AssetDatabase.GetDependencies(TypePath, true)))
        {
            if (dependency.StartsWith("Assets/Mods/", StringComparison.OrdinalIgnoreCase) &&
                !dependency.StartsWith(Root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("RangeRoverSport: foreign mod asset dependency: " + dependency);
        }
        Debug.Log("RangeRoverSport: target assets, drivetrain identity, moving wheel geometry, paint, glass and ownership checks passed; this is not in-game verification.");
    }
    private static void VerifyExitNavigationGeometry(GameObject prefab, UnityEngine.AI.NavMeshObstacle obstacle)
    {
        if (!TryGetBodyColliderBounds(prefab.transform, out var bodyBounds))
            throw new InvalidOperationException("RangeRoverSport: active BodyCollider bounds are missing.");

        var groundedBounds = bodyBounds;
        var groundedMinimum = groundedBounds.min;
        groundedMinimum.y = Mathf.Min(groundedMinimum.y, -0.02f);
        groundedBounds.SetMinMax(groundedMinimum, groundedBounds.max);
        var obstacleBounds = TransformBoxToRoot(
            prefab.transform, obstacle.transform, obstacle.center, obstacle.size);
        if (!BoundsNearlyEqual(groundedBounds, obstacleBounds, 0.005f))
            throw new InvalidOperationException(
                "RangeRoverSport: serialized NavMeshObstacle does not match the grounded BodyCollider footprint. " +
                $"expected={groundedBounds}, actual={obstacleBounds}");

        var driverMarker = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "Driverside");
        var passengerMarker = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "Passengerside");
        var minimumMarkerOffset = bodyBounds.extents.x + 0.75f;
        if (driverMarker == null || passengerMarker == null ||
            prefab.transform.InverseTransformPoint(driverMarker.position).x > bodyBounds.center.x - minimumMarkerOffset ||
            prefab.transform.InverseTransformPoint(passengerMarker.position).x < bodyBounds.center.x + minimumMarkerOffset)
            throw new InvalidOperationException(
                "RangeRoverSport: native exit targets need at least 0.75 m of clearance beyond the body collider.");
    }

    /// <summary>Authors the native exit obstacle and exit target spacing from the active body collider.</summary>
    public static void AuthorExitNavigationGeometry(GameObject prefab)
    {
        if (prefab == null)
            throw new ArgumentNullException(nameof(prefab));
        if (!TryGetBodyColliderBounds(prefab.transform, out var bodyBounds))
            throw new InvalidOperationException("RangeRoverSport: active BodyCollider bounds are missing.");

        var obstacleTransform = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "RangeRoverSport_NavMeshObstacle");
        var obstacle = obstacleTransform != null
            ? obstacleTransform.GetComponent<UnityEngine.AI.NavMeshObstacle>()
            : null;
        if (obstacle == null)
            throw new InvalidOperationException("RangeRoverSport: NavMesh obstacle helper is missing.");

        var groundedBounds = bodyBounds;
        var groundedMinimum = groundedBounds.min;
        groundedMinimum.y = Mathf.Min(groundedMinimum.y, -0.02f);
        groundedBounds.SetMinMax(groundedMinimum, groundedBounds.max);
        var obstacleLocalBounds = TransformBoxToObstacleLocal(
            prefab.transform, obstacle.transform, groundedBounds.center, groundedBounds.size);
        obstacle.center = obstacleLocalBounds.center;
        obstacle.size = obstacleLocalBounds.size;

        var driverMarker = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "Driverside");
        var passengerMarker = prefab.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => transform.name == "Passengerside");
        if (driverMarker == null || passengerMarker == null)
            throw new InvalidOperationException("RangeRoverSport: native exit markers are missing.");

        var minimumMarkerOffset = bodyBounds.extents.x + 0.75f;
        var driverRootPosition = prefab.transform.InverseTransformPoint(driverMarker.position);
        if (driverRootPosition.x > bodyBounds.center.x - minimumMarkerOffset)
        {
            driverRootPosition.x = bodyBounds.center.x - minimumMarkerOffset;
            driverMarker.position = prefab.transform.TransformPoint(driverRootPosition);
        }
        var passengerRootPosition = prefab.transform.InverseTransformPoint(passengerMarker.position);
        if (passengerRootPosition.x < bodyBounds.center.x + minimumMarkerOffset)
        {
            passengerRootPosition.x = bodyBounds.center.x + minimumMarkerOffset;
            passengerMarker.position = prefab.transform.TransformPoint(passengerRootPosition);
        }
    }

    private static bool TryGetBodyColliderBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        var found = false;
        foreach (var child in root.GetComponentsInChildren<Transform>(true))
        {
            if (!string.Equals(child.name, "BodyCollider", StringComparison.Ordinal))
                continue;
            foreach (var collider in child.GetComponentsInChildren<MeshCollider>(true))
            {
                if (collider == null || collider.sharedMesh == null || !collider.enabled || collider.isTrigger ||
                    !IsActiveWithinPrefab(collider.transform, root))
                    continue;
                var localBounds = collider.sharedMesh.bounds;
                var half = localBounds.extents;
                for (var x = -1; x <= 1; x += 2)
                for (var y = -1; y <= 1; y += 2)
                for (var z = -1; z <= 1; z += 2)
                {
                    var local = localBounds.center + Vector3.Scale(half, new Vector3(x, y, z));
                    var rootPoint = root.InverseTransformPoint(collider.transform.TransformPoint(local));
                    if (!found)
                    {
                        bounds = new Bounds(rootPoint, Vector3.zero);
                        found = true;
                    }
                    else
                        bounds.Encapsulate(rootPoint);
                }
            }
        }
        return found;
    }

    private static bool IsActiveWithinPrefab(Transform current, Transform root)
    {
        while (current != null)
        {
            if (!current.gameObject.activeSelf)
                return false;
            if (current == root)
                return true;
            current = current.parent;
        }
        return false;
    }

    private static Bounds TransformBoxToRoot(Transform root, Transform boxTransform, Vector3 center, Vector3 size)
    {
        var bounds = new Bounds();
        var found = false;
        var half = size * 0.5f;
        for (var x = -1; x <= 1; x += 2)
        for (var y = -1; y <= 1; y += 2)
        for (var z = -1; z <= 1; z += 2)
        {
            var local = center + Vector3.Scale(half, new Vector3(x, y, z));
            var rootPoint = root.InverseTransformPoint(boxTransform.TransformPoint(local));
            if (!found)
            {
                bounds = new Bounds(rootPoint, Vector3.zero);
                found = true;
            }
            else
                bounds.Encapsulate(rootPoint);
        }
        return bounds;
    }

    private static Bounds TransformBoxToObstacleLocal(
        Transform root, Transform obstacleTransform, Vector3 center, Vector3 size)
    {
        var bounds = new Bounds();
        var found = false;
        var half = size * 0.5f;
        for (var x = -1; x <= 1; x += 2)
        for (var y = -1; y <= 1; y += 2)
        for (var z = -1; z <= 1; z += 2)
        {
            var rootPoint = center + Vector3.Scale(half, new Vector3(x, y, z));
            var obstaclePoint = obstacleTransform.InverseTransformPoint(root.TransformPoint(rootPoint));
            if (!found)
            {
                bounds = new Bounds(obstaclePoint, Vector3.zero);
                found = true;
            }
            else
                bounds.Encapsulate(obstaclePoint);
        }
        return bounds;
    }

    private static void VerifyWheelVisual(Transform prefabRoot, GameObject? visual, string description)
    {
        if (visual == null || !visual.transform.IsChildOf(prefabRoot))
            throw new InvalidOperationException(
                "RangeRoverSport: " + description + " is missing or outside the prefab.");

        var hasValidRenderer = visual.GetComponentsInChildren<MeshRenderer>(true)
            .Any(renderer => renderer != null && renderer.enabled && !renderer.forceRenderingOff &&
                             IsActiveWithinPrefab(renderer.transform, prefabRoot) &&
                             renderer.GetComponent<MeshFilter>()?.sharedMesh != null);
        if (!hasValidRenderer)
            throw new InvalidOperationException(
                "RangeRoverSport: " + description +
                " needs an active enabled MeshRenderer with a nonempty MeshFilter mesh on the renderer object.");
    }

    private static bool BoundsNearlyEqual(Bounds left, Bounds right, float tolerance) =>
        Vector3.Distance(left.min, right.min) <= tolerance &&
        Vector3.Distance(left.max, right.max) <= tolerance;

    /// <summary>Batch-mode entry point for Unity -executeMethod.</summary>
    public static void VerifyBatch()
    {
        try
        {
            Verify();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("RangeRoverSport asset checks failed: " + exception);
            EditorApplication.Exit(1);
        }
    }

    private static void VerifyVisibleRenderers(GameObject prefab)
    {
        var hdrpLit = Shader.Find("HDRP/Lit");
        var hdrpUnlit = Shader.Find("HDRP/Unlit");
        var vehiclePaint = AssetDatabase.LoadAssetAtPath<Shader>(VehiclePaintShaderPath);
        if (hdrpLit == null || hdrpUnlit == null || vehiclePaint == null)
            throw new InvalidOperationException("RangeRoverSport: expected vehicle appearance shaders are unavailable.");

        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                !IsActiveWithinPrefab(renderer.transform, prefab.transform))
                continue;

            Mesh? mesh = null;
            if (renderer is MeshRenderer)
                mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
            else if (renderer is SkinnedMeshRenderer skinnedRenderer)
                mesh = skinnedRenderer.sharedMesh;
            else
                continue;

            if (mesh == null)
                throw new InvalidOperationException(
                    "RangeRoverSport: visible renderer has no mesh: " + renderer.name);
            VerifyOwnedAsset(mesh, "visible mesh on " + renderer.name);

            var materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0 || materials.Any(material => material == null))
                throw new InvalidOperationException(
                    "RangeRoverSport: visible renderer has missing material references: " + renderer.name);

            foreach (var material in materials)
            {
                VerifyOwnedAsset(material, "visible material on " + renderer.name);
                var materialName = material.name.Replace("(Clone)", string.Empty).Trim();
                var isBodyPaint = materialName.StartsWith("RangeRoverSport_Paint_Prepared", StringComparison.Ordinal) ||
                                  materialName.StartsWith("RangeRoverSport_OEMPaint_Prepared", StringComparison.Ordinal);
                var isCaliperPaint = string.Equals(materialName, "RangeRoverSport_CaliperAZonePaint_Prepared", StringComparison.Ordinal);
                var isWindow = materialName == "RangeRoverSport_WindshieldGlass_Prepared" ||
                               materialName == "RangeRoverSport_GlassMtl_Prepared" ||
                               materialName == "RangeRoverSport_PrivacyGlass_Prepared" ||
                               materialName == "RangeRoverSport_PanoramicGlass_Prepared";
                var expectedShader = isBodyPaint || isCaliperPaint ? vehiclePaint : isWindow ? hdrpUnlit : hdrpLit;
                if (material.shader != expectedShader)
                    throw new InvalidOperationException(
                        "RangeRoverSport: visible material has the wrong role-specific shader: " +
                        renderer.name + "/" + material.name + " (" +
                        (material.shader != null ? material.shader.name : "<missing>") + ")");
                if (isBodyPaint && !material.HasProperty("Color_3d0f0cdbe6b74be28a1a5be5bab71dea"))
                    throw new InvalidOperationException(
                        "RangeRoverSport: body paint shader lacks the native CarFeatures tint property: " +
                        renderer.name + "/" + material.name);
                if (isBodyPaint || isCaliperPaint)
                    RangeRoverSportAppearanceSetup.VerifyPaintMaterial(material, renderer.name);
                if (isBodyPaint &&
                    ((renderer.renderingLayerMask & DecalRenderingLayerMask) != 0 ||
                     !MaterialFloatEquals(material, "_SupportDecals", 0f) ||
                     !MaterialFloatEquals(material, "_Metallic", 0f) ||
                     !MaterialFloatEquals(material, "_Smoothness", 0.5f) ||
                     !MaterialFloatEquals(material, "_ReceivesSSR", 0f) ||
                     !MaterialFloatEquals(material, "_ReceivesSSRTransparent", 0f) ||
                     !MaterialFloatEquals(material, "_EnableBlendModePreserveSpecularLighting", 0f) ||
                     !MaterialFloatEquals(material, "Vector1_481fa2a8a5e94165a039319bfd512b76", 2.04f) ||
                     !MaterialColorEquals(material, "Color_f78fac473bac467092fb27521e9f71ea", Color.black) ||
                     !material.IsKeywordEnabled("_DISABLE_DECALS") ||
                     !material.IsKeywordEnabled("_DISABLE_SSR")))
                    throw new InvalidOperationException(
                        "RangeRoverSport: body paint settings or decal/reflection safeguards are incomplete: " +
                        renderer.name + "/" + material.name);
                var expectedTint = materialName switch
                {
                    "RangeRoverSport_WindshieldGlass_Prepared" => new Color(0.55f, 0.55f, 0.55f, 0.04f),
                    "RangeRoverSport_GlassMtl_Prepared" => new Color(0.90f, 0.90f, 0.90f, 0.035f),
                    "RangeRoverSport_PrivacyGlass_Prepared" => new Color(0.27f, 0.27f, 0.27f, 0.56f),
                    "RangeRoverSport_PanoramicGlass_Prepared" => new Color(0.035f, 0.045f, 0.055f, 0.85f),
                    _ => Color.clear,
                };
                var rendererPath = GetRendererPath(renderer.transform);
                if (renderer.name.Contains("M_Glass_WindowSurround") &&
                    (materialName != "RangeRoverSport_WindowSurround_Prepared" ||
                     material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")))
                    throw new InvalidOperationException("RangeRoverSport: window surround must be opaque: " + rendererPath);
                if (renderer.name.Contains("Glass6_Mesh_006_M_Opaque_PaintSolidBlack_Max4_r:M_Glass_WindowFront") &&
                    materialName != "RangeRoverSport_WindshieldGlass_Prepared")
                    throw new InvalidOperationException("RangeRoverSport: windshield must use its neutral clear glass: " + rendererPath);
                if (rendererPath.Contains("M_Glass_Window") && !renderer.name.Contains("M_Glass_WindowSurround") &&
                    IsTargetWindowRenderer(rendererPath) && expectedTint.a == 0f)
                    throw new InvalidOperationException("RangeRoverSport: glazing role is missing: " + rendererPath);
                if (expectedTint.a > 0f &&
                    (material.shader.name != "HDRP/Unlit" ||
                     !MaterialColorEquals(material, "_UnlitColor", expectedTint) ||
                     !MaterialFloatEquals(material, "_CullMode", 0f) ||
                     !MaterialFloatEquals(material, "_ZWrite", 0f) ||
                     renderer.allowOcclusionWhenDynamic ||
                     !material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")))
                    throw new InvalidOperationException("RangeRoverSport: invalid two-sided window material: " +
                        rendererPath + "/" + material.name + " cull=" + material.GetFloat("_CullMode"));
                foreach (var propertyName in material.GetTexturePropertyNames())
                {
                    var texture = material.GetTexture(propertyName);
                    if (texture != null)
                        VerifyOwnedAsset(texture, "texture '" + propertyName + "' on material " + material.name);
                }
            }
        }
    }

    private static string GetRendererPath(Transform transform)
    {
        var parts = new System.Collections.Generic.Stack<string>();
        for (var current = transform; current != null; current = current.parent)
            parts.Push(current.name);
        return string.Join("/", parts);
    }

    private static bool IsTargetWindowRenderer(string rendererPath) =>
        rendererPath.IndexOf("Roof6_Mesh_031", StringComparison.OrdinalIgnoreCase) >= 0 ||
        rendererPath.IndexOf("FenderRL_Part_Door_Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
        rendererPath.IndexOf("FenderRR_Part_Door_Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
        rendererPath.IndexOf("Boot_Glass4", StringComparison.OrdinalIgnoreCase) >= 0 ||
        rendererPath.IndexOf("DoorL_Glass4", StringComparison.OrdinalIgnoreCase) >= 0 ||
        rendererPath.IndexOf("DoorR_Glass4", StringComparison.OrdinalIgnoreCase) >= 0 ||
        rendererPath.IndexOf("Glass6_Mesh_006", StringComparison.OrdinalIgnoreCase) >= 0;

    private static void VerifyPersistedAssets(string filter, string folder, string label)
    {
        var paths = AssetDatabase.FindAssets(filter, new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .ToArray();
        if (paths.Length == 0)
            throw new InvalidOperationException(
                "RangeRoverSport: no persisted " + label + " assets found under " + folder);

        foreach (var path in paths)
        {
            if (!path.StartsWith(Root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "RangeRoverSport: persisted " + label + " is outside the target mod: " + path);
        }
    }

    private static bool MaterialFloatEquals(Material material, string property, float expected) =>
        !material.HasProperty(property) ||
        Mathf.Abs(material.GetFloat(property) - expected) <= 0.0001f;

    private static bool MaterialColorEquals(Material material, string property, Color expected)
    {
        if (!material.HasProperty(property))
            return true;
        var actual = material.GetColor(property);
        return Mathf.Abs(actual.r - expected.r) <= 0.0001f &&
               Mathf.Abs(actual.g - expected.g) <= 0.0001f &&
               Mathf.Abs(actual.b - expected.b) <= 0.0001f &&
               Mathf.Abs(actual.a - expected.a) <= 0.0001f;
    }

    private static void VerifyOwnedAsset(UnityEngine.Object asset, string description)
    {
        var path = AssetDatabase.GetAssetPath(asset);
        if (!path.StartsWith(Root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "RangeRoverSport: " + description + " is not a persistent RangeRoverSport asset: " + path);
    }
}



