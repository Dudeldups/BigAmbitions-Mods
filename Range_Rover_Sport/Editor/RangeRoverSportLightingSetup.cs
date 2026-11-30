#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Validates and binds the supplied Blender lamp selections.</summary>
internal static class RangeRoverSportLightingSetup
{
    private const string Root = "Assets/Mods/Range_Rover_Sport/";
    private const string OverlayPath = Root + "Models/RangeRoverSportLightOverlays.glb";
    private const string SelectionPath = Root + "Models/RangeRoverSportLightSelections.json";
    private const string SourcePath = Root + "Models/2015_land_rover_range_rover_sport_svr.glb";
    private const string LampPrefix = "RangeRoverSport_Lamp_";

    [Serializable]
    private sealed class SelectionDocument
    {
        public int version;
        public string productionGlbSha256 = string.Empty;
        public OverlaySelection[] overlays = Array.Empty<OverlaySelection>();
    }

    [Serializable]
    private sealed class OverlaySelection
    {
        public string objectName = string.Empty;
        public string sourceObjectName = string.Empty;
        public string groupName = string.Empty;
        public int sourceVertexCount;
        public int sourcePolygonCount;
        public int overlayVertexCount;
        public int overlayFaceCount;
    }

    internal static void Configure(GameObject root)
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var selections = ReadSelections();
        var imported = AssetDatabase.LoadAssetAtPath<GameObject>(OverlayPath);
        if (imported == null)
            throw new InvalidOperationException("RangeRoverSport Blender lamp overlay GLB is missing or not imported.");

        // Rebuilding replaces generated lamp overlay objects as it iterates.
        // Exclude renderers destroyed by an earlier iteration before reading
        // their names from this captured snapshot.
        var renderers = root.GetComponentsInChildren<MeshRenderer>(true)
            .Where(renderer => renderer != null)
            .ToArray();
        foreach (var item in selections.overlays)
        {
            var source = renderers.Where(renderer => renderer != null).SingleOrDefault(renderer =>
                string.Equals(renderer.name, item.sourceObjectName, StringComparison.Ordinal)) ??
                throw new InvalidOperationException("RangeRoverSport lamp source renderer missing: " + item.sourceObjectName);
            var sourceMesh = source.GetComponent<MeshFilter>()?.sharedMesh ??
                throw new InvalidOperationException("RangeRoverSport lamp source mesh missing: " + item.sourceObjectName);
            var overlayFilter = imported.GetComponentsInChildren<MeshFilter>(true).SingleOrDefault(filter =>
                string.Equals(filter.name, item.objectName, StringComparison.Ordinal)) ??
                throw new InvalidOperationException("RangeRoverSport exported Blender lamp mesh missing: " + item.objectName);
            var overlayMesh = overlayFilter.sharedMesh ??
                throw new InvalidOperationException("RangeRoverSport exported Blender lamp mesh is empty: " + item.objectName);
            ValidateSelection(sourceMesh, overlayMesh, item);
            var lampName = LampPrefix + item.groupName;
            var existing = root.GetComponentsInChildren<MeshRenderer>(true).SingleOrDefault(renderer =>
                string.Equals(renderer.name, lampName, StringComparison.Ordinal));
            if (existing != null)
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            var host = new GameObject(lampName);
            host.transform.SetParent(source.transform, false);
            host.transform.localPosition = Vector3.zero;
            host.transform.localRotation = Quaternion.identity;
            host.transform.localScale = Vector3.one;
            host.layer = source.gameObject.layer;

            var mesh = SaveMesh(UnityEngine.Object.Instantiate(overlayMesh), item.groupName);
            var filter = host.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = SaveMaterial(null, item.groupName);
            renderer.renderingLayerMask = source.renderingLayerMask;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
        }

        ConfigureBeam(root, "RangeRoverSport_LeftHeadlightBeam", -0.66f);
        ConfigureBeam(root, "RangeRoverSport_RightHeadlightBeam", 0.66f);
        if (root.GetComponent<RangeRoverSportLightingController>() == null)
            root.AddComponent<RangeRoverSportLightingController>();
        VerifyAuthored(root, selections);
        Debug.Log($"RangeRoverSport Blender lamps bound: selections={selections.overlays.Length}, sourceHash={selections.productionGlbSha256}.");
    }

    private static SelectionDocument ReadSelections()
    {
        if (!File.Exists(SelectionPath) || !File.Exists(SourcePath))
            throw new FileNotFoundException("RangeRoverSport Blender light selection metadata or production model is missing.");
        var document = JsonUtility.FromJson<SelectionDocument>(File.ReadAllText(SelectionPath));
        if (document == null || document.version != 1 || document.overlays.Length != 17)
            throw new InvalidOperationException("RangeRoverSport Blender light selection metadata is incomplete.");
        using var sha = SHA256.Create();
        var actual = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(SourcePath))).Replace("-", "").ToLowerInvariant();
        if (!string.Equals(actual, document.productionGlbSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("RangeRoverSport Blender light groups target a different production GLB revision.");
        return document;
    }

    private static void ValidateSelection(Mesh source, Mesh overlay, OverlaySelection item)
    {
        if (source.vertexCount != item.sourceVertexCount || overlay.triangles.Length != item.overlayFaceCount * 3)
            throw new InvalidOperationException(
                $"RangeRoverSport Blender selection topology/count mismatch: {item.groupName}, " +
                $"source vertices {source.vertexCount}/{item.sourceVertexCount}, " +
                $"overlay imported vertices {overlay.vertexCount} (Blender source subset {item.overlayVertexCount}), " +
                $"overlay faces {overlay.triangles.Length / 3}/{item.overlayFaceCount}.");

        var sourceVertices = source.vertices;
        var sourceTriangles = source.triangles;
        var sourceFaces = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < sourceTriangles.Length; i += 3)
            sourceFaces.Add(FaceKey(sourceVertices[sourceTriangles[i]], sourceVertices[sourceTriangles[i + 1]], sourceVertices[sourceTriangles[i + 2]]));
        var vertices = overlay.vertices;
        var triangles = overlay.triangles;
        for (var i = 0; i < triangles.Length; i += 3)
            if (!sourceFaces.Contains(FaceKey(vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]])))
                throw new InvalidOperationException("RangeRoverSport Blender lamp face is not in production topology: " + item.groupName);
    }

    private static string FaceKey(Vector3 a, Vector3 b, Vector3 c) => string.Join("/", new[] { PointKey(a), PointKey(b), PointKey(c) }.OrderBy(value => value, StringComparer.Ordinal));
    private static string PointKey(Vector3 p) =>
        $"{Mathf.RoundToInt(p.x * 100000f)},{Mathf.RoundToInt(p.y * 100000f)},{Mathf.RoundToInt(p.z * 100000f)}";

    private static Mesh SaveMesh(Mesh mesh, string name)
    {
        var path = Root + "Models/GeneratedMeshes/Lamp_" + Safe(name) + ".asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            UnityEngine.Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        mesh.name = "RangeRoverSportLamp_" + name;
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static Material SaveMaterial(Material? current, string name)
    {
        var path = Root + "Models/GeneratedMaterials/Lamp_" + Safe(name) + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            var shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Hidden/HDRP/Unlit");
            if (shader == null) throw new InvalidOperationException("HDRP/Unlit shader unavailable for lamp overlays.");
            material = current != null ? new Material(current) : new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        var emission = name switch
        {
            "DRL_FL" or "DRL_FR" => new Color(0.90f, 0.95f, 1f, 1f) * 3f,
            "Indicator_FL" or "Indicator_FR" or "Indicator_Mirror_Left" or "Indicator_Mirror_Right" or "Indicator_RL" or "Indicator_RR" => new Color(1f, 0.35f, 0.005f, 1f) * 4f,
            "Rear_Driving_Light_RL" or "Rear_Driving_Light_RR" => new Color(1f, 0.005f, 0.002f, 1f) * 2.8f,
            "Brake_RL" or "Brake_RR" or "High_Mounted_Brake_Light" => new Color(1f, 0.005f, 0.002f, 1f) * 5f,
            "Reverse_RL" or "Reverse_RR" or "Headlights_FL" or "Headlights_FR" => new Color(0.90f, 0.95f, 1f, 1f) * 5f,
            _ => Color.white,
        };
        material.shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Hidden/HDRP/Unlit");
        if (material.HasProperty("_UnlitColor")) material.SetColor("_UnlitColor", emission);
        if (material.HasProperty("_EmissiveColor")) material.SetColor("_EmissiveColor", emission);
        if (material.HasProperty("_UseEmissiveIntensity")) material.SetFloat("_UseEmissiveIntensity", 1f);
        if (material.HasProperty("_EmissiveIntensity")) material.SetFloat("_EmissiveIntensity", 2f);
        if (material.HasProperty("_SurfaceType")) material.SetFloat("_SurfaceType", 0f);
        if (material.HasProperty("_CullMode")) material.SetFloat("_CullMode", 0f);
        material.renderQueue = 2450;
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void ConfigureBeam(GameObject root, string name, float x)
    {
        var beam = root.GetComponentsInChildren<Light>(true).SingleOrDefault(light =>
            string.Equals(light.name, name, StringComparison.Ordinal));
        if (beam == null)
        {
            var host = new GameObject(name);
            host.transform.SetParent(root.transform, false);
            beam = host.AddComponent<Light>();
        }
        beam.type = LightType.Spot;
        beam.transform.localPosition = new Vector3(x, 0.98f, 2.46f);
        beam.transform.localRotation = Quaternion.Euler(3f, 0f, 0f);
        beam.range = 55f;
        beam.spotAngle = 34f;
        beam.innerSpotAngle = 22f;
        beam.colorTemperature = 5600f;
        beam.useColorTemperature = true;
        beam.intensity = 3f;
        beam.shadows = LightShadows.None;
        beam.enabled = false;
    }

    private static void VerifyAuthored(GameObject root, SelectionDocument selections)
    {
        var lamps = root.GetComponentsInChildren<MeshRenderer>(true)
            .Where(renderer => renderer.name.StartsWith(LampPrefix, StringComparison.Ordinal))
            .ToArray();
        if (lamps.Length != 17 || lamps.Any(renderer => renderer.enabled ||
            renderer.transform.localPosition != Vector3.zero ||
            renderer.transform.localRotation != Quaternion.identity ||
            renderer.transform.localScale != Vector3.one ||
            renderer.GetComponent<MeshFilter>()?.sharedMesh == null || renderer.sharedMaterial == null))
            throw new InvalidOperationException("RangeRoverSport Blender lamp surfaces did not persist as 17 disabled, identity-bound overlays.");
        foreach (var renderer in lamps)
        {
            var selection = selections.overlays.Single(item =>
                string.Equals(LampPrefix + item.groupName, renderer.name, StringComparison.Ordinal));
            if (!string.Equals(renderer.transform.parent?.name, selection.sourceObjectName, StringComparison.Ordinal))
                throw new InvalidOperationException("RangeRoverSport lamp is not parented to its source renderer: " + renderer.name);
        }
    }

    private static string Safe(string value) => string.Concat(value.Select(character => char.IsLetterOrDigit(character) ? character : '_'));
}
