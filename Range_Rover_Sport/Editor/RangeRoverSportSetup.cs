#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BAModTemplate.Editor;
using GLTFast;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Vehicles.VehicleTypes;

/// <summary>
/// Repeatable target-only authoring entry point for the RangeRoverSport's Unity assets.
/// The native rig is unpacked before saving so no vehicle-mod prefab becomes a
/// serialized dependency of this mod.
/// </summary>
public static class RangeRoverSportSetup
{
    private const string Root = "Assets/Mods/Range_Rover_Sport";
    private const string NativeRigPath = "Assets/Mods/McLaren_Senna/McLarenSennaTemplate.prefab";
    private const string PrefabPath = Root + "/RangeRoverSport.prefab";
    private const string VehicleTypePath = Root + "/RangeRoverSport.asset";
    private const string ManifestPath = Root + "/ModManifest.asset";
    private const string MeshFolder = Root + "/Models/GeneratedMeshes";
    private const string MaterialFolder = Root + "/Models/GeneratedMaterials";
    private const string TextureFolder = MaterialFolder + "/Textures";
    private const string AssemblyPath = Root + "/RangeRoverSport.asmdef";
    private const string LocalePath = Root + "/Locales";
    private const string VehicleTypeName =
        "rangeroversport-vehicle:vehicletype_rangeroversport";
    private const string NavigationObstacleName = "RangeRoverSport_NavMeshObstacle";
    private const string DriverSteeringAnchorName = "RangeRoverSportPlayerSteeringWheelAnchor";
    private const string DriverSeatAnchorName = "RangeRoverSportDriverSeatAnchor";
    private const float TargetLength = 4.850f;
    private const float TargetWidth = 1.983f;
    private const float TargetHeight = 1.780f;
    private const float VisualGroundingOffsetMeters = 0f;
    private const float VisualBodyRaiseMeters = 0.09f;
    private const float VisualRearwardOffsetMeters = 0.10f;
    private const float VisualCenteringOffsetZ = 0.095647745f;
    private const float AxleCorrectionMeters = 0.01f;
    private const float WheelOutwardOffsetMeters = 0.04f;

    private static readonly (string Corner, string PivotFragment, string VisualName)[] WheelPivots =
    {
        ("FrontLeft", "WheelFL6", "3DWheel Front L"),
        ("FrontRight", "WheelFR6", "3DWheel Front R"),
        ("RearLeft", "WheelRL6", "3DWheel Rear L"),
        ("RearRight", "WheelRR6", "3DWheel Rear R"),
    };

    [MenuItem("Big Ambitions Mods/Setup 2015 Range Rover Sport SVR")]
    public static async void Generate()
    {
        try
        {
            await GenerateAsync();
        }
        catch (Exception exception)
        {
            Debug.LogError("RangeRoverSport setup failed: " + exception);
        }
    }

    /// <summary>Batch-mode entry point; exits only after the asynchronous GLB import finishes.</summary>
    public static async void GenerateBatch()
    {
        try
        {
            await GenerateAsync();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("RangeRoverSport setup failed: " + exception);
            EditorApplication.Exit(1);
        }
    }

    /// <summary>Regenerates authored assets, builds both platform bundles, then exits batch mode.</summary>
    public static async void GenerateAndBuildAssetBundlesBatch()
    {
        try
        {
            await GenerateAsync();
            RangeRoverSportAssetChecks.Verify();
            BuildAssetBundles();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("RangeRoverSport setup/bundle build failed: " + exception);
            EditorApplication.Exit(1);
        }
    }

    [MenuItem("Big Ambitions Mods/Repair RangeRoverSport Runtime Assets and Build Bundles")]
    public static void RepairRuntimeAssets()
    {
        try
        {
            RepairCurrentPrefab();
            BuildAssetBundles();
        }
        catch (Exception exception)
        {
            Debug.LogError("RangeRoverSport repair failed: " + exception);
        }
    }

    public static void RepairAndBuildAssetBundlesBatch()
    {
        try
        {
            RepairCurrentPrefab();
            BuildAssetBundles();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("RangeRoverSport repair/bundle build failed: " + exception);
            EditorApplication.Exit(1);
        }
    }

    private static void RepairCurrentPrefab()
    {
        EnsureFolders();
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null)
            throw new InvalidOperationException("The existing RangeRoverSport player prefab is missing: " + PrefabPath);
        var vehicleType = AssetDatabase.LoadAssetAtPath<VehicleType>(VehicleTypePath);
        if (vehicleType == null)
            throw new InvalidOperationException("The existing RangeRoverSport VehicleType asset is missing: " + VehicleTypePath);
        try
        {
            var visualRoot = FindTransform(root.transform, "RangeRoverSportVisual") ??
                             throw new InvalidOperationException("Existing RangeRoverSport prefab lacks RangeRoverSportVisual.");
            ConfigureNavigationObstacle(root.transform);
            SetVisualGroundingOffset(visualRoot, -VisualBodyRaiseMeters);
            SetVisualRearwardOffset(visualRoot, VisualRearwardOffsetMeters);
            RangeRoverSportAppearanceSetup.Apply(root);
            PersistNewAppearanceMaterials(visualRoot);
            AuthorPaintRendererBindings(root, visualRoot);
            PlaceNativeWheelControllers(root, visualRoot, visualRoot.localScale.x,
                VisualGroundingOffsetMeters);
            RangeRoverSportWheelGeometrySetup.CorrectRollingMesh(root.transform);
            RangeRoverSportLightingSetup.Configure(root);
            ConfigureDriverAnchors(root.transform);
            DisableNativeVehicleDeformation(root.transform);
            if (root.GetComponent<RangeRoverSportAppearanceRuntime>() == null)
                root.AddComponent<RangeRoverSportAppearanceRuntime>();
            RangeRoverSportDrivingSetup.Configure(root, vehicleType);
            RangeRoverSportWashSetup.Author(root);
            RangeRoverSportCrashSoundSetup.Author(root);
            RangeRoverSportAssetChecks.AuthorExitNavigationGeometry(root);
            SavePrefab(root);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        VerifyTargetAssetOwnership();
        RangeRoverSportAssetChecks.Verify();
        Debug.Log("RangeRoverSport existing prefab repaired: saved paint/glass, " +
                  "NWH-owned rolling/steering wheels, runtime driver anchors, legal AutoPark preservation, " +
                  "target-only visual cleanup, NavMesh obstacle safeguards, provisional dynamics " +
                  "and foreign-reference validation complete.");
    }

    private static void BuildAssetBundles()
    {
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var authoredAssets = AssetDatabase.FindAssets(string.Empty, new[] { Root })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(path => new[] { ".asset", ".prefab", ".mat", ".wav", ".png", ".json" }
                .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        foreach (var path in authoredAssets)
        {
            var importer = AssetImporter.GetAtPath(path);
            if (importer == null) continue;
            importer.assetBundleName = "rangeroversport";
            importer.assetBundleVariant = "unity3d";
            EditorUtility.SetDirty(importer);
        }
        AssetDatabase.SaveAssets();

        var assetPaths = authoredAssets.Where(path =>
            {
                var importer = AssetImporter.GetAtPath(path);
                return importer != null &&
                       string.Equals(importer.assetBundleName, "rangeroversport", StringComparison.Ordinal) &&
                       string.Equals(importer.assetBundleVariant, "unity3d", StringComparison.Ordinal);
            })
            .ToArray();
        if (assetPaths.Length == 0 || !assetPaths.Contains(PrefabPath, StringComparer.Ordinal) ||
            !assetPaths.Contains(VehicleTypePath, StringComparer.Ordinal))
            throw new InvalidOperationException(
                "RangeRoverSport bundle build is missing the target prefab, VehicleType, or assigned bundle assets.");

        var build = new AssetBundleBuild
        {
            assetBundleName = "rangeroversport",
            assetBundleVariant = "unity3d",
            assetNames = assetPaths,
        };
        var targets = new[]
        {
            (BuildTarget.StandaloneWindows64, "Windows"),
            (BuildTarget.StandaloneOSX, "Mac"),
        };
        foreach (var (target, folder) in targets)
        {
            var outputPath = Path.Combine(Root, "AssetBundles", folder);
            Directory.CreateDirectory(outputPath);
            var manifest = BuildPipeline.BuildAssetBundles(
                outputPath,
                new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                target);
            var bundleName = "rangeroversport.unity3d";
            var bundlePath = Path.Combine(outputPath, bundleName);
            if (manifest == null || !manifest.GetAllAssetBundles().Contains(bundleName) ||
                !File.Exists(bundlePath) || new FileInfo(bundlePath).Length < 256)
                throw new InvalidOperationException(
                    "RangeRoverSport " + folder + " AssetBundle did not build correctly: " + bundlePath);

            var dependencies = manifest.GetDirectDependencies(bundleName);
            if (dependencies.Length != 0)
                throw new InvalidOperationException(
                    "RangeRoverSport " + folder + " bundle has external bundle dependencies: " +
                    string.Join(", ", dependencies));
            Debug.Log(
                $"RangeRoverSport {folder} AssetBundle built: {bundlePath}, " +
                $"size={new FileInfo(bundlePath).Length:N0} bytes, assigned assets={assetPaths.Length}.");
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }

    private static async Task GenerateAsync()
    {
        EnsureFolders();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var modelFile = Path.GetFullPath(Path.Combine(
            Application.dataPath,
            "Mods/Range_Rover_Sport/Models/2015_land_rover_range_rover_sport_svr.glb"));
        if (!File.Exists(modelFile))
            throw new FileNotFoundException("RangeRoverSport source GLB was not found.", modelFile);

        var rig = AssetDatabase.LoadAssetAtPath<GameObject>(NativeRigPath);
        if (rig == null)
            throw new InvalidOperationException("The neutral native vehicle rig is missing: " + NativeRigPath);

        var vehicleType = GetOrCreateVehicleType();
        var manifest = GetOrCreateManifest();
        var prefabRoot = InstantiateUnpackedRig(rig);
        // The GLB is imported from an editor authoring command, where creating
        // glTFast's persistent runtime defer-agent object is not allowed.
        var importer = new GltfImport(deferAgent: new UninterruptedDeferAgent());
        GameObject? visualRoot = null;
        try
        {
            var modelUri = new Uri(modelFile, UriKind.Absolute);
            if (!await importer.Load(modelUri))
                throw new InvalidOperationException("glTFast 6.14.1 could not load the RangeRoverSport GLB.");

            visualRoot = new GameObject("RangeRoverSportVisual");
            visualRoot.transform.SetParent(prefabRoot.transform, false);
            if (!await importer.InstantiateMainSceneAsync(visualRoot.transform))
                throw new InvalidOperationException("glTFast 6.14.1 could not instantiate the RangeRoverSport scene.");

            RemoveImportedCamerasAndLights(visualRoot);
            var modelBounds = GetRendererBounds(visualRoot.transform);
            if (modelBounds.size.z <= modelBounds.size.x || modelBounds.size.z <= modelBounds.size.y)
                throw new InvalidOperationException(
                    "The imported RangeRoverSport GLB is not oriented X-left/Y-up/Z-forward; measured bounds=" +
                    modelBounds.size + ".");

            var uniformScale = TargetLength / modelBounds.size.z;
            visualRoot.transform.localScale = Vector3.one * uniformScale;
            visualRoot.transform.localPosition = new Vector3(
                -modelBounds.center.x * uniformScale,
                -modelBounds.min.y * uniformScale - VisualGroundingOffsetMeters,
                -modelBounds.center.z * uniformScale);

            RangeRoverSportAppearanceSetup.Apply(visualRoot);
            PersistGeometryAndMaterials(visualRoot.transform);
            ConfigureNavigationObstacle(prefabRoot.transform);
            AssignVehicleType(prefabRoot, vehicleType);
            PlaceNativeWheelControllers(prefabRoot, visualRoot.transform, uniformScale,
                VisualGroundingOffsetMeters);
            RangeRoverSportWheelGeometrySetup.ExtractAndBind(
                prefabRoot.transform, visualRoot.transform);
            RangeRoverSportWheelGeometrySetup.CorrectRollingMesh(prefabRoot.transform);
            RangeRoverSportLightingSetup.Configure(prefabRoot);
            SetVisualGroundingOffset(visualRoot.transform, -VisualBodyRaiseMeters);
            SetVisualRearwardOffset(visualRoot.transform, VisualRearwardOffsetMeters);
            AuthorPaintRendererBindings(prefabRoot, visualRoot.transform);
            ConfigureDriverAnchors(prefabRoot.transform);
            DisableNativeVehicleDeformation(prefabRoot.transform);
            if (prefabRoot.GetComponent<RangeRoverSportAppearanceRuntime>() == null)
                prefabRoot.AddComponent<RangeRoverSportAppearanceRuntime>();
            RangeRoverSportDrivingSetup.Configure(prefabRoot, vehicleType);
            RangeRoverSportWashSetup.Author(prefabRoot);
            RangeRoverSportCrashSoundSetup.Author(prefabRoot);
            RangeRoverSportAssetChecks.AuthorExitNavigationGeometry(prefabRoot);
            SavePrefab(prefabRoot);
        }
        finally
        {
            importer.Dispose();
            if (prefabRoot != null)
                UnityEngine.Object.DestroyImmediate(prefabRoot);
            if (visualRoot != null && visualRoot != null)
                UnityEngine.Object.DestroyImmediate(visualRoot);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        VerifyTargetAssetOwnership();
        EditorUtility.SetDirty(vehicleType);
        EditorUtility.SetDirty(manifest);
        Debug.Log(
            "RangeRoverSport authoring complete: target-owned GLB meshes/materials, native " +
            "player rig, four measured wheel centers, VehicleType identity and manifest saved. " +
            "Runtime features and contract evidence remain unverified.");
    }

    private static void EnsureFolders()
    {
        EnsureFolder(Root + "/Config/Audio");
        EnsureFolder(Root + "/Audio");
        EnsureFolder(Root + "/Models/GeneratedMeshes");
        EnsureFolder(Root + "/Models/GeneratedMaterials/Textures");
    }

    private static void EnsureFolder(string path)
    {
        var parts = path.Split('/');
        var current = parts[0];
        for (var index = 1; index < parts.Length; index++)
        {
            var next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }

    private static GameObject InstantiateUnpackedRig(GameObject rig)
    {
        var root = PrefabUtility.InstantiatePrefab(rig) as GameObject ??
                   throw new InvalidOperationException("Could not instantiate the neutral native vehicle rig.");
        PrefabUtility.UnpackPrefabInstance(
            root,
            PrefabUnpackMode.Completely,
            InteractionMode.AutomatedAction);
        root.name = "RangeRoverSport";
        return root;
    }

    private static void RemoveImportedCamerasAndLights(GameObject model)
    {
        foreach (var camera in model.GetComponentsInChildren<Camera>(true))
            UnityEngine.Object.DestroyImmediate(camera);
        foreach (var light in model.GetComponentsInChildren<Light>(true))
            UnityEngine.Object.DestroyImmediate(light);
    }

    private static Bounds GetRendererBounds(Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer != null && renderer.enabled)
            .ToArray();
        if (renderers.Length == 0)
            throw new InvalidOperationException("The RangeRoverSport model has no renderable mesh geometry.");

        var bounds = renderers[0].bounds;
        for (var index = 1; index < renderers.Length; index++)
            bounds.Encapsulate(renderers[index].bounds);
        return bounds;
    }

    private static void PersistGeometryAndMaterials(Transform model)
    {
        var meshAssets = new Dictionary<Mesh, Mesh>();
        var materialAssets = new Dictionary<Material, Material>();
        var textureAssets = new Dictionary<Texture2D, Texture2D>();
        var meshIndex = 0;
        var materialIndex = 0;
        var textureIndex = 0;

        foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null)
                continue;
            if (!meshAssets.TryGetValue(filter.sharedMesh, out var persisted))
            {
                var meshName = "RangeRoverSportMesh_" + meshIndex++.ToString("D3");
                var mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                mesh.name = meshName;
                persisted = PersistAsset(
                    mesh,
                    MeshFolder + "/" + meshName + ".asset");
                meshAssets.Add(filter.sharedMesh, persisted);
            }
            filter.sharedMesh = persisted;
        }

        foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (renderer.sharedMesh == null)
                continue;
            if (!meshAssets.TryGetValue(renderer.sharedMesh, out var persisted))
            {
                var meshName = "RangeRoverSportMesh_" + meshIndex++.ToString("D3");
                var mesh = UnityEngine.Object.Instantiate(renderer.sharedMesh);
                mesh.name = meshName;
                persisted = PersistAsset(
                    mesh,
                    MeshFolder + "/" + meshName + ".asset");
                meshAssets.Add(renderer.sharedMesh, persisted);
            }
            renderer.sharedMesh = persisted;
        }

        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (var slot = 0; slot < materials.Length; slot++)
            {
                var source = materials[slot];
                if (source == null)
                    continue;
                if (!materialAssets.TryGetValue(source, out var persisted))
                {
                    var copy = UnityEngine.Object.Instantiate(source);
                    foreach (var propertyName in copy.GetTexturePropertyNames())
                    {
                        if (copy.GetTexture(propertyName) is not Texture2D sourceTexture)
                            continue;
                        if (!textureAssets.TryGetValue(sourceTexture, out var texture))
                        {
                            texture = PersistAsset(
                                UnityEngine.Object.Instantiate(sourceTexture),
                                TextureFolder + "/RangeRoverSportTexture_" + textureIndex++.ToString("D3") + ".asset");
                            textureAssets.Add(sourceTexture, texture);
                        }
                        copy.SetTexture(propertyName, texture);
                    }
                    persisted = PersistAsset(
                        copy,
                        MaterialFolder + "/RangeRoverSportMaterial_" + materialIndex++.ToString("D3") + ".mat");
                    materialAssets.Add(source, persisted);
                }
                materials[slot] = persisted;
            }
            renderer.sharedMaterials = materials;
        }
    }

    private static T PersistAsset<T>(T source, string path) where T : UnityEngine.Object
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(source, existing);
            existing.name = source.name;
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(source);
            return existing;
        }

        AssetDatabase.CreateAsset(source, path);
        EditorUtility.SetDirty(source);
        return source;
    }

    private static void PersistNewAppearanceMaterials(Transform model)
    {
        var materialFiles = Directory.GetFiles(MaterialFolder, "RangeRoverSportMaterial_*.mat");
        var nextIndex = materialFiles
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Select(name => name.Substring("RangeRoverSportMaterial_".Length))
            .Where(suffix => int.TryParse(suffix, out _))
            .Select(int.Parse)
            .DefaultIfEmpty(-1)
            .Max() + 1;
        var persisted = new Dictionary<Material, Material>();
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null)
                continue;
            var materials = renderer.sharedMaterials;
            var changed = false;
            for (var slot = 0; slot < materials.Length; slot++)
            {
                var material = materials[slot];
                if (material == null || !material.name.StartsWith("RangeRoverSport_", StringComparison.Ordinal) ||
                    !material.name.EndsWith("_Prepared", StringComparison.Ordinal) ||
                    !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(material)))
                    continue;
                if (!persisted.TryGetValue(material, out var asset))
                {
                    var path = MaterialFolder + "/RangeRoverSportMaterial_" + nextIndex++.ToString("D3") + ".mat";
                    var preparedRoleName = material.name;
                    AssetDatabase.CreateAsset(material, path);
                    // Unity initially derives an asset object's name from the
                    // numbered filename. Restore the explicit role so future
                    // repair/runtime passes can still distinguish cabin,
                    // privacy, and panoramic glass materials.
                    material.name = preparedRoleName;
                    EditorUtility.SetDirty(material);
                    persisted.Add(material, material);
                    asset = material;
                }
                materials[slot] = asset;
                changed = true;
            }
            if (changed)
                renderer.sharedMaterials = materials;
        }
    }

    private static void AssignVehicleType(GameObject root, VehicleType vehicleType)
    {
        var found = false;
        foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component == null)
                continue;
            var serialized = new SerializedObject(component);
            var vehicleTypeProperty = serialized.FindProperty("vehicleType");
            if (vehicleTypeProperty?.propertyType == SerializedPropertyType.ObjectReference)
                vehicleTypeProperty.objectReferenceValue = vehicleType;
            if (string.Equals(component.GetType().FullName,
                    "NWH.VehiclePhysics2.VehicleController", StringComparison.Ordinal))
                found = true;
            var vehicleInstance = serialized.FindProperty("vehicleInstance");
            var nameProperty = vehicleInstance?.FindPropertyRelative("vehicleTypeName");
            if (nameProperty?.propertyType == SerializedPropertyType.String)
                nameProperty.stringValue = VehicleTypeName;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        if (!found)
            throw new InvalidOperationException("Native NWH VehicleController is missing from the rig.");

        var nativeVehicle = root.GetComponent<VehicleController>();
        if (nativeVehicle == null)
            throw new InvalidOperationException("Native game VehicleController is missing from the rig.");

        RemoveForeignModReferences(root);
    }

    private static void AuthorPaintRendererBindings(GameObject root, Transform visualRoot)
    {
        var features = root.GetComponent<CarFeatures>() ??
                       throw new InvalidOperationException("RangeRoverSport CarFeatures is missing.");
        // Extracted calipers live beside RangeRoverSportVisual under the native uprights.
        var renderers = root.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer.sharedMaterials.Any(material => material != null &&
                (material.name.StartsWith("RangeRoverSport_Paint_Prepared", StringComparison.Ordinal) ||
                 material.name.StartsWith("RangeRoverSport_OEMPaint_Prepared", StringComparison.Ordinal) ||
                 (string.Equals(material.name, "RangeRoverSport_CaliperAZonePaint_Prepared", StringComparison.Ordinal) &&
                  IsLiveExtractedCaliperRenderer(renderer)))))
            .ToArray();
        if (renderers.Length == 0)
            throw new InvalidOperationException("RangeRoverSport paint renderer bindings are empty.");
        var serialized = new SerializedObject(features);
        var meshes = serialized.FindProperty("bodyMeshes");
        if (meshes == null || !meshes.isArray)
            throw new InvalidOperationException("Native CarFeatures bodyMeshes array is missing.");
        meshes.arraySize = renderers.Length;
        for (var index = 0; index < renderers.Length; index++)
            meshes.GetArrayElementAtIndex(index).objectReferenceValue = renderers[index];
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static bool IsLiveExtractedCaliperRenderer(Renderer renderer)
    {
        if (renderer == null || !renderer.enabled || !renderer.gameObject.activeSelf ||
            renderer.sharedMaterials.Length != 1)
            return false;

        for (var node = renderer.transform.parent; node != null; node = node.parent)
        {
            if (!node.gameObject.activeSelf) return false;
            if (node.name == "FrontLeft_UprightVisual" || node.name == "FrontRight_UprightVisual" ||
                node.name == "RearLeft_UprightVisual" || node.name == "RearRight_UprightVisual")
                return true;
        }
        return false;
    }

    private static void RemoveForeignModReferences(GameObject root)
    {
        foreach (var component in root.GetComponentsInChildren<Component>(true))
        {
            if (component == null || component is Transform)
                continue;
            var serialized = new SerializedObject(component);
            var property = serialized.GetIterator();
            var changed = false;
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference ||
                    property.objectReferenceValue == null)
                    continue;
                var referencedPath = AssetDatabase.GetAssetPath(property.objectReferenceValue);
                if (!referencedPath.StartsWith("Assets/Mods/", StringComparison.OrdinalIgnoreCase) ||
                    referencedPath.StartsWith(Root + "/", StringComparison.OrdinalIgnoreCase))
                    continue;
                property.objectReferenceValue = null;
                changed = true;
            }
            if (changed)
                serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void PlaceNativeWheelControllers(GameObject root, Transform visualRoot, float scale, float visualGroundingOffsetMeters)
    {
        var nwhWheelCount = root.GetComponentsInChildren<Component>(true)
            .Count(component => component != null && component.GetType().Name == "WheelController");
        if (nwhWheelCount != 4)
            throw new InvalidOperationException("Expected four native wheel controllers, found " + nwhWheelCount + ".");

        const float halfTrack = 0.839f;
        const float halfWheelbase = 1.4615f;
        const float nominalTireRadius = 0.39045f;
        foreach (var wheel in WheelPivots)
        {
            var front = wheel.Corner.StartsWith("Front", StringComparison.Ordinal);
            var left = wheel.Corner.EndsWith("Left", StringComparison.Ordinal);
            var axleZ = front
                ? halfWheelbase - AxleCorrectionMeters
                : -halfWheelbase + AxleCorrectionMeters;
            var center = new Vector3(left ? -halfTrack : halfTrack, nominalTireRadius, axleZ);
            var controller = FindTransform(root.transform, wheel.Corner + "_WheelController") ??
                             throw new InvalidOperationException("Native wheel controller transform is missing: " + wheel.Corner);
            controller.localPosition = center;

            var visual = FindTransform(root.transform, wheel.VisualName) ??
                         throw new InvalidOperationException("RangeRoverSport wheel visual is missing: " + wheel.VisualName);
            visual.SetParent(root.transform, false);
            visual.localPosition = center;
            visual.localRotation = Quaternion.identity;
            visual.localScale = Vector3.one;
            var upright = FindTransform(root.transform, wheel.Corner + "_UprightVisual");
            if (upright == null)
            {
                upright = new GameObject(wheel.Corner + "_UprightVisual").transform;
                upright.SetParent(root.transform, false);
            }
            upright.localPosition = center;
            upright.localRotation = Quaternion.identity;
            upright.localScale = Vector3.one;

            var wheelController = controller.GetComponents<Component>()
                .FirstOrDefault(component => component != null && component.GetType().Name == "WheelController") ??
                throw new InvalidOperationException("Native WheelController component is missing: " + wheel.Corner);
            var serializedWheel = new SerializedObject(wheelController);
            var visualBinding = serializedWheel.FindProperty("wheel.visual");
            var visualTransformBinding = serializedWheel.FindProperty("wheel.visualTransform");
            if (visualBinding == null || visualTransformBinding == null)
                throw new InvalidOperationException("Native wheel visual binding is missing: " + wheel.Corner);
            visualBinding.objectReferenceValue = visual.gameObject;
            visualTransformBinding.objectReferenceValue = null;
            serializedWheel.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log($"RangeRoverSport authored {wheel.Corner} wheel center={center} m, modelScale={scale:F4}.");
        }
    }
    private static void ConfigureNavigationObstacle(Transform root)
    {
        var controller = root.GetComponent<VehicleController>() ??
                         throw new InvalidOperationException("Native VehicleController is missing.");
        var serialized = new SerializedObject(controller);
        var obstacleProperty = serialized.FindProperty("navMeshObstacle");
        var obstacle = obstacleProperty?.objectReferenceValue as UnityEngine.AI.NavMeshObstacle;
        if (obstacle == null)
            throw new InvalidOperationException("Native VehicleController has no NavMesh obstacle reference.");

        var helper = obstacle.transform;
        helper.name = NavigationObstacleName;
        helper.gameObject.SetActive(true);
        // Keep the native navigation safeguard, but strip every inherited visual
        // and collider component from the helper hierarchy before saving.
        foreach (var renderer in helper.GetComponentsInChildren<Renderer>(true))
            UnityEngine.Object.DestroyImmediate(renderer);
        foreach (var filter in helper.GetComponentsInChildren<MeshFilter>(true))
            UnityEngine.Object.DestroyImmediate(filter);
        foreach (var collider in helper.GetComponentsInChildren<Collider>(true))
            if (collider != obstacle) UnityEngine.Object.DestroyImmediate(collider);
        foreach (var child in helper.Cast<Transform>().Skip(1).ToArray())
            UnityEngine.Object.DestroyImmediate(child.gameObject);
        if (!obstacle.enabled)
            throw new InvalidOperationException("RangeRoverSport NavMesh obstacle is disabled.");
    }

    private static void DisableNativeVehicleDeformation(Transform root)
    {
        foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component == null || !string.Equals(
                    component.GetType().Name, "VehicleDeformationController", StringComparison.Ordinal))
                continue;
            component.enabled = false;
            EditorUtility.SetDirty(component);
        }
    }

    private static void ConfigureDriverAnchors(Transform root)
    {
        var wheelPivot = root.GetComponentsInChildren<Transform>(true)
                             .FirstOrDefault(transform => transform.name.Contains("SteeringWheel5_Mesh_008", StringComparison.Ordinal)) ??
                         throw new InvalidOperationException("RangeRoverSport steering-wheel anchor source is missing.");
        var steeringWheelRenderer = wheelPivot.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer != null && renderer.enabled)
            .OrderByDescending(renderer => renderer.bounds.size.sqrMagnitude)
            .FirstOrDefault() ??
            throw new InvalidOperationException("RangeRoverSport steering-wheel renderer bounds are missing.");
        var steeringAnchor = FindTransform(root, DriverSteeringAnchorName);
        if (steeringAnchor == null)
        {
            steeringAnchor = new GameObject(DriverSteeringAnchorName).transform;
            steeringAnchor.SetParent(root, false);
        }
        // The GLB steering node is a geometry-group pivot at the model origin,
        // not the wheel itself. Anchor to the visible mesh bounds so the driver
        // sits at the cabin wheel instead of below the chassis.
        steeringAnchor.localPosition = root.InverseTransformPoint(steeringWheelRenderer.bounds.center);
        steeringAnchor.localRotation = Quaternion.Inverse(root.rotation) * steeringWheelRenderer.transform.rotation;

        var seatAnchor = FindTransform(root, DriverSeatAnchorName);
        if (seatAnchor == null)
        {
            seatAnchor = new GameObject(DriverSeatAnchorName).transform;
            seatAnchor.SetParent(root, false);
        }
        // The player pelvis sits below and behind the wheel center; keep this
        // target in vehicle axes so it follows the model's lowered cabin.
        seatAnchor.localPosition = steeringAnchor.localPosition + new Vector3(0f, -0.32f, -0.35f);
        seatAnchor.localRotation = steeringAnchor.localRotation;
    }

    private static void SetVisualRearwardOffset(Transform visualRoot, float offsetMeters)
    {
        var position = visualRoot.localPosition;
        // Vehicle forward is +Z. Move only the body/model hierarchy; extracted
        // rolling and upright wheel visuals are siblings on the native rig.
        position.z = VisualCenteringOffsetZ - offsetMeters;
        visualRoot.localPosition = position;
    }

    private static void SetVisualGroundingOffset(Transform visualRoot, float offsetMeters)
    {
        // Assign absolute targets so repair/build runs do not accumulate offsets.
        const float groundedRootY = 0f;
        var position = visualRoot.localPosition;
        position.y = groundedRootY - offsetMeters;
        visualRoot.localPosition = position;
    }

    private static Transform? FindTransform(Transform root, string name) =>
        root.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(transform => string.Equals(transform.name, name, StringComparison.Ordinal));

    private static void SavePrefab(GameObject root)
    {
        if (PrefabUtility.SaveAsPrefabAsset(root, PrefabPath) == null)
            throw new InvalidOperationException("Could not save target-owned player prefab: " + PrefabPath);
    }

    private static VehicleType GetOrCreateVehicleType()
    {
        var vehicleType = AssetDatabase.LoadAssetAtPath<VehicleType>(VehicleTypePath);
        if (vehicleType == null)
        {
            vehicleType = ScriptableObject.CreateInstance<VehicleType>();
            AssetDatabase.CreateAsset(vehicleType, VehicleTypePath);
        }
        vehicleType.name = "RangeRoverSport";
        var serialized = new SerializedObject(vehicleType);
        SetString(serialized, "vehicleTypeName", VehicleTypeName);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(vehicleType);
        return vehicleType;
    }

    private static BAModManifest GetOrCreateManifest()
    {
        var manifest = AssetDatabase.LoadAssetAtPath<BAModManifest>(ManifestPath);
        if (manifest == null)
        {
            manifest = ScriptableObject.CreateInstance<BAModManifest>();
            AssetDatabase.CreateAsset(manifest, ManifestPath);
        }
        manifest.ModId = "RangeRoverSport";
        manifest.DisplayName = "2015 Range Rover Sport SVR";
        manifest.Author = "Dudeldups";
        manifest.Version = "0.1.0";
        manifest.AssetBundleName = "rangeroversport.unity3d";
        manifest.ModAssembly = AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(AssemblyPath);
        manifest.LocalesFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(LocalePath);
        manifest.DependenciesFolder = null;
        manifest.EnumsFile = null;
        manifest.TargetPlatforms = ModTargetPlatforms.Windows | ModTargetPlatforms.Mac;
        if (manifest.ModAssembly == null || manifest.LocalesFolder == null)
            throw new InvalidOperationException("RangeRoverSport manifest is missing target assembly or localization folder.");
        EditorUtility.SetDirty(manifest);
        return manifest;
    }

    private static void VerifyTargetAssetOwnership()
    {
        foreach (var path in new[] { PrefabPath, VehicleTypePath })
        {
            foreach (var dependency in AssetDatabase.GetDependencies(path, true))
            {
                if (dependency.StartsWith("Assets/Mods/", StringComparison.OrdinalIgnoreCase) &&
                    !dependency.StartsWith(Root + "/", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "Saved RangeRoverSport asset contains a foreign mod dependency: " + path + " -> " + dependency);
            }
        }
    }

    private static void SetString(SerializedObject serialized, string propertyName, string value)
    {
        var property = serialized.FindProperty(propertyName);
        if (property?.propertyType == SerializedPropertyType.String)
            property.stringValue = value;
    }
}



