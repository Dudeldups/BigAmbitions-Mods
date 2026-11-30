#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Prepares the RangeRoverSport's imported appearance on an authoring instance.
/// Call before the setup pipeline persists generated materials so its existing
/// persistence pass can save the isolated copies with the rest of the model.
/// </summary>
public static class RangeRoverSportAppearanceSetup
{
    private const string VisualRootName = "RangeRoverSportVisual";
    private const string BodyPaintMarker = "Paint";
    private const string OemPaintMarker = "OEMPaint";
    private const string CaliperPaintMarker = "CaliperAZonePaint";
    private const string WindshieldMarker = "WindshieldGlass";
    private const string SurroundMarker = "WindowSurround";
    private const string CabinGlassMarker = "GlassMtl";
    private const string PrivacyGlassMarker = "PrivacyGlass";
    private const string PanoramicGlassMarker = "PanoramicGlass";
    private const string RedLensMarker = "GlassRed";
    private const string AmberLensMarker = "GlassAmber";
    private const string VehiclePaintShaderPath = "Assets/_BaDependencies/Shaders/Vehicles/SH_Vehicle.shadergraph";
    private const string VehicleTintProperty = "Color_3d0f0cdbe6b74be28a1a5be5bab71dea";
    private const string VehicleFresnelColorProperty = "Color_f78fac473bac467092fb27521e9f71ea";
    private const string VehicleFresnelPowerProperty = "Vector1_481fa2a8a5e94165a039319bfd512b76";
    private const string VehicleMetAOSmoothTexture = "Texture2D_196dcf5fb385498aa0919d56d7cd684d";
    private const string VehicleDiffuseMaskTexture = "Texture2D_3d0babbacbb04731a784ae3943688e65";
    private const string VehicleNormalTexture = "Texture2D_9b32f246716c41009146a43593b55e3f";
    private const string NeutralMetAOSmoothPath = "Assets/Mods/Range_Rover_Sport/Models/GeneratedMaterials/Textures/RangeRoverSportPaint_MetAOSmooth.asset";
    private const string NeutralDiffuseMaskPath = "Assets/Mods/Range_Rover_Sport/Models/GeneratedMaterials/Textures/RangeRoverSportPaint_DiffuseMask.asset";
    private const string NeutralNormalPath = "Assets/Mods/Range_Rover_Sport/Models/GeneratedMaterials/Textures/RangeRoverSportPaint_Normal.asset";
    private const uint DecalRenderingLayerMask = 0x0000FF00u;

    /// <summary>
    /// Configures target-owned body/caliper paint and authored glass/lens materials.
    /// Source GLB materials are never edited; isolated material copies are
    /// assigned to this model root for the caller's normal asset-persistence pass.
    /// </summary>
    public static void Apply(GameObject root)
    {
        if (root == null) throw new ArgumentNullException(nameof(root));

        var visualRoot = string.Equals(root.name, VisualRootName, StringComparison.Ordinal)
            ? root.transform
            : root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(transform => string.Equals(
                    transform.name, VisualRootName, StringComparison.Ordinal));
        if (visualRoot == null)
            throw new InvalidOperationException(
                $"RangeRoverSport appearance setup could not find the '{VisualRootName}' model root below '{root.name}'.");

        var hdrpLit = ResolveHdrpLitShader();
        if (hdrpLit == null)
            throw new InvalidOperationException(
                "RangeRoverSport appearance setup cannot continue because the HDRP/Lit shader is unavailable.");
        var windowShader = Shader.Find("HDRP/Unlit") ?? AssetDatabase.LoadAssetAtPath<Shader>(
            "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Unlit/Unlit.shader");
        if (windowShader == null)
            throw new InvalidOperationException("RangeRoverSport: HDRP/Unlit glazing shader is unavailable.");
        var vehiclePaint = AssetDatabase.LoadAssetAtPath<Shader>(VehiclePaintShaderPath);
        if (vehiclePaint == null)
            throw new InvalidOperationException(
                $"RangeRoverSport appearance setup cannot load the game's vehicle paint shader at '{VehiclePaintShaderPath}'.");
        var paintTextures = EnsurePaintTextures();
        var appearanceRenderers = GetAppearanceRenderers(root, visualRoot);

        var prepared = new Dictionary<string, Material>(StringComparer.Ordinal);
        var bodySlots = 0;
        var caliperPaintSlots = 0;
        var glassSlots = 0;
        var lensSlots = 0;
        var fixedSlots = 0;

        foreach (var renderer in appearanceRenderers)
        {
            var materials = renderer.sharedMaterials;
            var changed = false;
            var containsBodyPaint = false;
            for (var index = 0; index < materials.Length; index++)
            {
                var source = materials[index];
                if (source == null) continue;

                var materialName = NormalizeMaterialName(source.name);
                var marker = GetSourceMarker(materialName);
                var role = GetRole(marker, renderer);
                var alreadyPrepared = IsPreparedMaterial(materialName);
                if (role == MaterialRole.CaliperPaint && root.transform != visualRoot &&
                    !IsLiveExtractedCaliperRenderer(renderer))
                    continue;
                containsBodyPaint |= role == MaterialRole.BodyPaint;

                var preparedKey = source.GetInstanceID() + ":" + (int)role;
                if (!prepared.TryGetValue(preparedKey, out var material))
                {
                    var metallic = GetFloat(source, "metallicFactor", "_Metallic", 0f);
                    var roughness = GetFloat(source, "roughnessFactor", null, 0.5f);
                    var alphaCutoff = GetFloat(source, "alphaCutoff", "_AlphaCutoff", 0.5f);
                    var preparedMarker = role switch
                    {
                        MaterialRole.WindshieldGlass => WindshieldMarker,
                        MaterialRole.WindowSurround => SurroundMarker,
                        MaterialRole.CabinGlass => CabinGlassMarker,
                        MaterialRole.PrivacyGlass => PrivacyGlassMarker,
                        MaterialRole.PanoramicGlass => PanoramicGlassMarker,
                        _ => marker,
                    };
                    var rolePreparedName = "RangeRoverSport_" + preparedMarker + "_Prepared";
                    // A single imported pane material can serve both front and
                    // rear glass. Never mutate that same prepared asset into two
                    // different opacity roles when the renderer classification
                    // separates it.
                    material = alreadyPrepared && string.Equals(materialName, rolePreparedName, StringComparison.Ordinal)
                        ? source
                        : new Material(source);
                    material.name = $"RangeRoverSport_{preparedMarker}_Prepared";
                    material.shader = UsesVehiclePaintShader(role) ? vehiclePaint : IsWindow(role) ? windowShader : hdrpLit;
                    CopyBaseColorTexture(source, material);
                    CopyNormalTexture(source, material);
                    CopyBaseColor(source, material, role);
                    if (UsesVehiclePaintShader(role))
                        ConfigureVehiclePaint(material, paintTextures);
                    else if (role == MaterialRole.TransparentTrim)
                        ConfigureTransparent(material, marker == "rM_RimBadge_Max1" ? Color.white : null, BlendMode.SrcAlpha);
                    else if (IsWindow(role))
                        ConfigureWindow(material, GetGlassTint(role));
                    else if (role == MaterialRole.WindowSurround)
                    {
                        if (material.HasProperty("_BaseColorMap")) material.SetTexture("_BaseColorMap", null);
                        SetColorIfPresent(material, "_BaseColor", new Color(0.025f, 0.025f, 0.025f, 1f));
                        ConfigureOpaque(material, 0f, 0.60f, false, 0f);
                    }
                    else if (role == MaterialRole.ColoredLens)
                        ConfigureTransparent(material, null);
                    else
                        ConfigureOpaque(material, metallic, roughness,
                            marker == "Grille1A" || marker == "Grille2A", alphaCutoff);

                    EditorUtility.SetDirty(material);

                    prepared.Add(preparedKey, material);
                }

                materials[index] = material;
                changed = true;
                if (role == MaterialRole.BodyPaint) bodySlots++;
                else if (role == MaterialRole.CaliperPaint) caliperPaintSlots++;
                else if (IsWindow(role))
                {
                    renderer.allowOcclusionWhenDynamic = false;
                    glassSlots++;
                }
                else if (role == MaterialRole.ColoredLens) lensSlots++;
                else fixedSlots++;
            }

            if (changed) renderer.sharedMaterials = materials;
            if (containsBodyPaint)
                renderer.renderingLayerMask &= ~DecalRenderingLayerMask;
        }

        if (bodySlots == 0)
            throw new InvalidOperationException(
                "RangeRoverSport appearance setup found no exact Paint/OEMPaint body material slots.");

        var invalidMaterials = appearanceRenderers
            .Where(renderer => renderer != null && renderer.enabled &&
                               renderer.gameObject.activeInHierarchy)
            .SelectMany(renderer => renderer.sharedMaterials
                .Where(material => material != null &&
                    !(root.transform != visualRoot &&
                      GetRole(GetSourceMarker(NormalizeMaterialName(material.name)), renderer) == MaterialRole.CaliperPaint &&
                      !IsLiveExtractedCaliperRenderer(renderer)) &&
                    material.shader != (UsesVehiclePaintShader(
                      GetRole(GetSourceMarker(NormalizeMaterialName(material.name)), renderer))
                        ? vehiclePaint
                        : IsWindow(GetRole(GetSourceMarker(NormalizeMaterialName(material.name)), renderer))
                            ? windowShader : hdrpLit))
                .Select(material => $"{renderer.name}/{material.name} ({material.shader?.name ?? "<missing>"})"))
            .Take(8)
            .ToArray();
        if (invalidMaterials.Length > 0)
            throw new InvalidOperationException(
                "RangeRoverSport appearance setup left visible materials on the wrong role-specific shader: " +
                string.Join(", ", invalidMaterials));

        foreach (var material in prepared.Values.Distinct())
        {
            if (material.HasProperty(VehicleTintProperty))
                VerifyPaintMaterial(material, "prepared appearance material");
            EditorUtility.SetDirty(material);
        }
        Debug.Log(
            $"RangeRoverSport appearance prepared: body paint slots={bodySlots}, transparent glass slots={glassSlots}, " +
            $"caliper paint slots={caliperPaintSlots}, colored lens slots={lensSlots}, " +
            $"fixed trim/interior/wheel slots={fixedSlots}; " +
            "imported source materials remain untouched. " +
            "Lamp-function assignment is not inferred from these materials; no mirror-specific source material exists.");
    }

    private static Renderer[] GetAppearanceRenderers(GameObject root, Transform visualRoot)
    {
        var renderers = visualRoot.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => !renderer.name.StartsWith("RangeRoverSport_Lamp_", StringComparison.Ordinal))
            .ToList();
        if (root.transform == visualRoot)
            return renderers.ToArray();

        // Extracted calipers and hub badges live outside RangeRoverSportVisual.
        renderers.AddRange(root.GetComponentsInChildren<Renderer>(true)
            .Where(renderer => renderer != null && renderer.enabled &&
                               !renderer.transform.IsChildOf(visualRoot) &&
                               ((IsLiveExtractedCaliperRenderer(renderer) &&
                                 renderer.sharedMaterials.Any(IsCaliperPaintMaterial)) ||
                                renderer.sharedMaterials.Any(material => material != null &&
                                    GetSourceMarker(NormalizeMaterialName(material.name)) == "rM_RimBadge_Max1"))));
        return renderers.Distinct().ToArray();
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

    private static bool IsCaliperPaintMaterial(Material? material)
    {
        if (material == null)
            return false;

        var name = NormalizeMaterialName(material.name);
        return string.Equals(name, CaliperPaintMarker, StringComparison.Ordinal) ||
               string.Equals(name, "RangeRoverSport_CaliperAZonePaint_Prepared", StringComparison.Ordinal);
    }

    private static MaterialRole GetRole(string materialName, Renderer renderer)
    {
        var rendererPath = GetRendererPath(renderer.transform);
        if (renderer.name.IndexOf("M_Glass_WindowSurround", StringComparison.OrdinalIgnoreCase) >= 0)
            return MaterialRole.WindowSurround;
        if (renderer.name.IndexOf("Glass6_Mesh_006_M_Opaque_PaintSolidBlack_Max4_r:M_Glass_WindowFront", StringComparison.Ordinal) >= 0)
            return MaterialRole.WindshieldGlass;
        var isGlass = string.Equals(materialName, CabinGlassMarker, StringComparison.Ordinal) ||
                      string.Equals(materialName, PrivacyGlassMarker, StringComparison.Ordinal) ||
                      string.Equals(materialName, PanoramicGlassMarker, StringComparison.Ordinal) ||
                      materialName.IndexOf("Glass_Window", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      (rendererPath.IndexOf("M_Glass_Window", StringComparison.OrdinalIgnoreCase) >= 0 &&
                       IsTargetWindowRenderer(rendererPath));

        // The source importer occasionally replaces an imported glazing
        // material with a generic numeric material. Classify these model
        // windows from their authored mesh path and position first, so a
        // numeric material name cannot turn a window opaque or assign the
        // windshield to the panoramic/Privacy role.
        if (isGlass && rendererPath.IndexOf("Roof6_Mesh_031", StringComparison.OrdinalIgnoreCase) >= 0)
            return MaterialRole.PanoramicGlass;
        if (isGlass && (rendererPath.IndexOf("FenderRL_Part_Door_Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rendererPath.IndexOf("FenderRR_Part_Door_Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rendererPath.IndexOf("Boot_Glass4", StringComparison.OrdinalIgnoreCase) >= 0))
            return MaterialRole.PrivacyGlass;
        if (isGlass && rendererPath.IndexOf("Glass6_Mesh_006", StringComparison.OrdinalIgnoreCase) >= 0 &&
            IsRearFixedSideGlass(renderer))
            return MaterialRole.PrivacyGlass;
        if (isGlass && (rendererPath.IndexOf("DoorL_Glass4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rendererPath.IndexOf("DoorR_Glass4", StringComparison.OrdinalIgnoreCase) >= 0))
            return MaterialRole.CabinGlass;
        if (isGlass && rendererPath.IndexOf("Glass6_Mesh_006", StringComparison.OrdinalIgnoreCase) >= 0)
            return MaterialRole.CabinGlass;
        if (isGlass)
            return IsRearFixedSideGlass(renderer) ? MaterialRole.PrivacyGlass : MaterialRole.CabinGlass;
        if (string.Equals(materialName, BodyPaintMarker, StringComparison.Ordinal))
            return MaterialRole.BodyPaint;
        if (string.Equals(materialName, OemPaintMarker, StringComparison.Ordinal))
            return MaterialRole.BodyPaint;
        if (string.Equals(materialName, CaliperPaintMarker, StringComparison.Ordinal))
            return MaterialRole.CaliperPaint;
        if (string.Equals(materialName, RedLensMarker, StringComparison.Ordinal) ||
            string.Equals(materialName, AmberLensMarker, StringComparison.Ordinal))
            return MaterialRole.ColoredLens;
        if (materialName == "rM_Badge_Max1" || materialName == "rM_RimBadge_Max1")
            return MaterialRole.TransparentTrim;
        // LightA has no emissive factor or function-specific split in the GLB.
        // Keep it in the ordinary authored-material path instead of making it glow.
        return MaterialRole.FixedOpaque;
    }

    private static bool IsRearFixedSideGlass(Renderer renderer) =>
        renderer.transform.root.InverseTransformPoint(renderer.bounds.center).z < -1.25f;

    private static string GetRendererPath(Transform transform)
    {
        var parts = new Stack<string>();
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

    private static bool IsWindow(MaterialRole role) =>
        role == MaterialRole.WindshieldGlass || role == MaterialRole.CabinGlass ||
        role == MaterialRole.PrivacyGlass || role == MaterialRole.PanoramicGlass;

    private static bool UsesVehiclePaintShader(MaterialRole role) =>
        role == MaterialRole.BodyPaint || role == MaterialRole.CaliperPaint;

    private static bool IsPreparedMaterial(string materialName) =>
        materialName.StartsWith("RangeRoverSport_", StringComparison.Ordinal) &&
        materialName.EndsWith("_Prepared", StringComparison.Ordinal);

    private static string GetSourceMarker(string materialName)
    {
        if (!IsPreparedMaterial(materialName))
        {
            // The supplied GLB uses source names rather than the labels used by
            // other vehicle models. Keep those source materials intact and map
            // only their material role for this vehicle's authored copies.
            if (string.Equals(materialName, "carPaint", StringComparison.Ordinal)) return BodyPaintMarker;
            if (string.Equals(materialName, "calip", StringComparison.Ordinal)) return CaliperPaintMarker;
            if (materialName.StartsWith("rM_Glass_Window", StringComparison.Ordinal)) return CabinGlassMarker;
            if (string.Equals(materialName, "glass_N", StringComparison.OrdinalIgnoreCase)) return CabinGlassMarker;
            if (materialName.StartsWith("rM_LightGlassNormal_Red", StringComparison.Ordinal)) return RedLensMarker;
            if (materialName.StartsWith("rM_LightGlassNormal_Orange", StringComparison.Ordinal)) return AmberLensMarker;
            return materialName;
        }
        return materialName.Substring("RangeRoverSport_".Length,
            materialName.Length - "RangeRoverSport_".Length - "_Prepared".Length);
    }

    private static string NormalizeMaterialName(string name)
    {
        var normalized = name.Trim();
        const string cloneSuffix = "(Clone)";
        while (normalized.EndsWith(cloneSuffix, StringComparison.Ordinal))
            normalized = normalized.Substring(0, normalized.Length - cloneSuffix.Length).TrimEnd();
        return normalized;
    }

    private static Shader? ResolveHdrpLitShader()
    {
        var shader = Shader.Find("HDRP/Lit") ??
                     Shader.Find("High Definition Render Pipeline/Lit");
        if (shader != null)
            return shader;

        // Shader.Find can miss package shaders during batch authoring even when
        // the active HDRP package has imported the source asset.
        return AssetDatabase.LoadAssetAtPath<Shader>(
            "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.shader");
    }

    private static void CopyBaseColorTexture(Material source, Material target)
    {
        var sourceProperty = source.HasProperty("baseColorTexture")
            ? "baseColorTexture"
            : source.HasProperty("_BaseColorMap") ? "_BaseColorMap" : string.Empty;
        var texture = sourceProperty.Length > 0 ? source.GetTexture(sourceProperty) : null;
        if (texture == null || !target.HasProperty("_BaseColorMap")) return;

        target.SetTexture("_BaseColorMap", texture);
        target.SetTextureScale("_BaseColorMap", source.GetTextureScale(sourceProperty));
        target.SetTextureOffset("_BaseColorMap", source.GetTextureOffset(sourceProperty));
    }

    private static void CopyNormalTexture(Material source, Material target)
    {
        var sourceProperty = source.HasProperty("normalTexture")
            ? "normalTexture"
            : source.HasProperty("_NormalMap") ? "_NormalMap" : string.Empty;
        if (sourceProperty.Length == 0 || !target.HasProperty("_NormalMap")) return;
        var texture = source.GetTexture(sourceProperty);
        if (texture == null) return;

        target.SetTexture("_NormalMap", texture);
        target.SetTextureScale("_NormalMap", source.GetTextureScale(sourceProperty));
        target.SetTextureOffset("_NormalMap", source.GetTextureOffset(sourceProperty));
        SetFloatIfPresent(target, "_NormalScale", GetFloat(source, "normalTexture_scale", "_NormalScale", 1f));
    }

    private static void CopyBaseColor(Material source, Material target, MaterialRole role)
    {
        var color = Color.white;
        if (source.HasProperty("baseColorFactor"))
            color = source.GetColor("baseColorFactor");
        else if (source.HasProperty("_BaseColor"))
            color = source.GetColor("_BaseColor");
        else if (source.HasProperty("_Color"))
            color = source.GetColor("_Color");

        if (role == MaterialRole.BodyPaint || role == MaterialRole.CaliperPaint)
            color = Color.white;
        else if (role == MaterialRole.CabinGlass)
            color = new Color(0.78f, 0.84f, 0.89f, Mathf.Clamp01(color.a));
        else if (role == MaterialRole.PrivacyGlass || role == MaterialRole.PanoramicGlass)
            color = GetGlassTint(role);

        SetColorIfPresent(target, "_BaseColor", color);
        SetColorIfPresent(target, "_Color", color);
    }

    private static void ConfigureVehiclePaint(Material material, PaintTextures paintTextures)
    {
        if (!material.HasProperty(VehicleTintProperty))
            throw new InvalidOperationException(
                $"RangeRoverSport vehicle paint shader '{material.shader.name}' lacks CarFeatures tint property '{VehicleTintProperty}'.");

        SetFloatIfPresent(material, "_SurfaceType", 0f);
        SetFloatIfPresent(material, "_AlphaCutoffEnable", 0f);
        SetFloatIfPresent(material, "_SupportDecals", 0f);
        // Preserve reference scalar values for any shader variants that expose
        // them. SH_Vehicle's actual metallic/smoothness outputs are texture
        // graph inputs, so the explicit neutral graph maps below own the PBR
        // result; the legacy glTF/HDRP scalar fields alone do not.
        SetFloatIfPresent(material, "_Metallic", 0f);
        SetFloatIfPresent(material, "_MetallicRemapMin", 0f);
        SetFloatIfPresent(material, "_MetallicRemapMax", 1f);
        SetFloatIfPresent(material, "_Smoothness", 0.5f);
        SetFloatIfPresent(material, "_SmoothnessRemapMin", 0f);
        SetFloatIfPresent(material, "_SmoothnessRemapMax", 1f);
        SetFloatIfPresent(material, "_ReceivesSSR", 0f);
        SetFloatIfPresent(material, "_ReceivesSSRTransparent", 0f);
        SetFloatIfPresent(material, "_EnableBlendModePreserveSpecularLighting", 0f);
        SetFloatIfPresent(material, "_ZWrite", 1f);
        // Some authored body panels have reversed or open mesh faces. Keep the
        // car-paint tint visible from either side of those panels.
        SetFloatIfPresent(material, "_CullMode", 0f);
        SetFloatIfPresent(material, "_CullModeForward", 0f);
        SetFloatIfPresent(material, "_OpaqueCullMode", 0f);
        SetFloatIfPresent(material, "_DoubleSidedEnable", 1f);
        material.EnableKeyword("_DOUBLESIDED_ON");
        material.EnableKeyword("_DISABLE_SSR");
        SetColorIfPresent(material, VehicleTintProperty, new Color(1f, 1f, 1f, 0f));
        SetColorIfPresent(material, VehicleFresnelColorProperty, Color.black);
        SetFloatIfPresent(material, VehicleFresnelPowerProperty, 2.04f);
        SetTextureIfPresent(material, VehicleMetAOSmoothTexture, paintTextures.MetAOSmooth);
        SetTextureIfPresent(material, VehicleDiffuseMaskTexture, paintTextures.DiffuseMask);
        SetTextureIfPresent(material, VehicleNormalTexture, paintTextures.Normal);
        material.EnableKeyword("_DISABLE_DECALS");
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");
        material.renderQueue = (int)RenderQueue.Geometry + 225;
        material.SetOverrideTag("RenderType", "Opaque");
    }

    private static PaintTextures EnsurePaintTextures()
    {
        var metAOSmooth = EnsureTextureAsset(
            NeutralMetAOSmoothPath, "RangeRoverSportPaint_MetAOSmooth", new Color(0f, 1f, 0.6f, 1f));
        var diffuseMask = EnsureTextureAsset(
            NeutralDiffuseMaskPath, "RangeRoverSportPaint_DiffuseMask", Color.white);
        var normal = EnsureTextureAsset(
            NeutralNormalPath, "RangeRoverSportPaint_Normal", new Color(0.5f, 0.5f, 1f, 1f));
        return new PaintTextures(metAOSmooth, diffuseMask, normal);
    }

    private static Texture2D EnsureTextureAsset(string path, string name, Color color)
    {
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (texture == null)
        {
            texture = new Texture2D(1, 1, TextureFormat.RGBA32, false, true)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 0,
            };
            texture.SetPixel(0, 0, color);
            texture.Apply(false, false);
            AssetDatabase.CreateAsset(texture, path);
        }

        var importer = AssetImporter.GetAtPath(path);
        if (importer == null)
            throw new InvalidOperationException(
                $"RangeRoverSport appearance setup could not resolve generated paint texture importer '{path}'.");
        importer.assetBundleName = "rangeroversport";
        importer.assetBundleVariant = "unity3d";
        EditorUtility.SetDirty(importer);
        return texture;
    }

    private static void SetTextureIfPresent(Material material, string property, Texture texture)
    {
        if (material.HasProperty(property)) material.SetTexture(property, texture);
    }

    /// <summary>Validates a serialized SH_Vehicle paint material and its graph-owned texture inputs.</summary>
    public static void VerifyPaintMaterial(Material material, string owner)
    {
        if (material == null)
            throw new InvalidOperationException($"RangeRoverSport paint validation found a null material on {owner}.");
        var vehiclePaint = AssetDatabase.LoadAssetAtPath<Shader>(VehiclePaintShaderPath);
        if (vehiclePaint == null || material.shader != vehiclePaint)
            throw new InvalidOperationException(
                $"RangeRoverSport paint validation expected SH_Vehicle on {owner}/{material.name}; " +
                $"actual shader='{material.shader?.name ?? "<missing>"}'.");

        var missingGraphTextures = new[]
            {
                VehicleMetAOSmoothTexture, VehicleDiffuseMaskTexture, VehicleNormalTexture,
            }
            .Where(property => !material.HasProperty(property) || material.GetTexture(property) == null)
            .ToArray();
        if (missingGraphTextures.Length > 0)
            throw new InvalidOperationException(
                $"RangeRoverSport paint validation found unbound SH_Vehicle graph inputs on {owner}/{material.name}: " +
                string.Join(", ", missingGraphTextures));
        var metAOSmooth = (Texture2D)material.GetTexture(VehicleMetAOSmoothTexture);
        if (!metAOSmooth.isReadable)
            throw new InvalidOperationException(
                $"RangeRoverSport paint validation cannot inspect the SH_Vehicle metal map on {owner}/{material.name}.");
        var neutralChannels = metAOSmooth.GetPixel(0, 0);
        if (neutralChannels.r > 0.0001f || neutralChannels.g < 0.999f)
            throw new InvalidOperationException(
                $"RangeRoverSport paint validation found a metallic or occlusion override in the SH_Vehicle map on " +
                $"{owner}/{material.name}: pixel={neutralChannels}.");
        if (!material.HasProperty(VehicleTintProperty) ||
            !MaterialColorEquals(material, VehicleTintProperty, new Color(1f, 1f, 1f, 0f)) ||
            !MaterialFloatEqualsIfPresent(material, "_Metallic", 0f) ||
            !MaterialFloatEqualsIfPresent(material, "_MetallicRemapMin", 0f) ||
            !MaterialFloatEqualsIfPresent(material, "_MetallicRemapMax", 1f) ||
            !MaterialFloatEqualsIfPresent(material, "_Smoothness", 0.5f))
            throw new InvalidOperationException(
                $"RangeRoverSport paint validation found mismatched tint or reference PBR values on {owner}/{material.name}.");
    }

    private static bool MaterialFloatEquals(Material material, string property, float expected) =>
        material.HasProperty(property) && Mathf.Abs(material.GetFloat(property) - expected) <= 0.0001f;

    private static bool MaterialFloatEqualsIfPresent(Material material, string property, float expected) =>
        !material.HasProperty(property) || MaterialFloatEquals(material, property, expected);

    private static bool MaterialColorEquals(Material material, string property, Color expected)
    {
        if (!material.HasProperty(property)) return false;
        var actual = material.GetColor(property);
        return Mathf.Abs(actual.r - expected.r) <= 0.0001f &&
               Mathf.Abs(actual.g - expected.g) <= 0.0001f &&
               Mathf.Abs(actual.b - expected.b) <= 0.0001f &&
               Mathf.Abs(actual.a - expected.a) <= 0.0001f;
    }

    private readonly struct PaintTextures
    {
        internal PaintTextures(Texture2D metAOSmooth, Texture2D diffuseMask, Texture2D normal)
        {
            MetAOSmooth = metAOSmooth;
            DiffuseMask = diffuseMask;
            Normal = normal;
        }

        internal readonly Texture2D MetAOSmooth;
        internal readonly Texture2D DiffuseMask;
        internal readonly Texture2D Normal;
    }

    private static void ConfigureOpaque(
        Material material,
        float metallic,
        float roughness,
        bool alphaClipped,
        float alphaCutoff)
    {
        SetFloatIfPresent(material, "_SurfaceType", 0f);
        SetFloatIfPresent(material, "_Metallic", metallic);
        SetFloatIfPresent(material, "_Smoothness", 1f - Mathf.Clamp01(roughness));
        SetFloatIfPresent(material, "_SmoothnessRemapMin", 0f);
        SetFloatIfPresent(material, "_SmoothnessRemapMax", 1f);
        SetFloatIfPresent(material, "_ZWrite", 1f);
        SetFloatIfPresent(material, "_SupportDecals", 0f);
        SetFloatIfPresent(material, "_ReceivesSSR", 0f);
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        if (alphaClipped)
        {
            SetFloatIfPresent(material, "_AlphaCutoffEnable", 1f);
            SetFloatIfPresent(material, "_AlphaCutoff", alphaCutoff);
            material.EnableKeyword("_ALPHATEST_ON");
            material.renderQueue = (int)RenderQueue.AlphaTest;
            material.SetOverrideTag("RenderType", "TransparentCutout");
        }
        else
        {
            SetFloatIfPresent(material, "_AlphaCutoffEnable", 0f);
            material.DisableKeyword("_ALPHATEST_ON");
            material.renderQueue = (int)RenderQueue.Geometry;
            material.SetOverrideTag("RenderType", "Opaque");
        }
    }

    private static Color GetGlassTint(MaterialRole role) => role switch
    {
        MaterialRole.WindshieldGlass => new Color(0.55f, 0.55f, 0.55f, 0.04f),
        MaterialRole.CabinGlass => new Color(0.90f, 0.90f, 0.90f, 0.035f),
        MaterialRole.PrivacyGlass => new Color(0.27f, 0.27f, 0.27f, 0.56f),
        MaterialRole.PanoramicGlass => new Color(0.035f, 0.045f, 0.055f, 0.85f),
        _ => Color.white,
    };

    private static void ConfigureWindow(Material material, Color tint)
    {
        ConfigureTransparent(material, null);
        SetColorIfPresent(material, "_UnlitColor", tint);
        if (material.HasProperty("_UnlitColorMap")) material.SetTexture("_UnlitColorMap", null);
        SetFloatIfPresent(material, "_EnableFogOnTransparent", 0f);
        material.DisableKeyword("_ENABLE_FOG_ON_TRANSPARENT");
        material.EnableKeyword("_BLENDMODE_ALPHA");
        material.SetShaderPassEnabled("DepthForwardOnly", false);
    }

    private static void ConfigureTransparent(
        Material material, Color? tint, BlendMode sourceBlend = BlendMode.One)
    {
        if (tint.HasValue)
        {
            SetColorIfPresent(material, "_BaseColor", tint.Value);
            SetColorIfPresent(material, "_Color", tint.Value);
        }

        SetFloatIfPresent(material, "_SurfaceType", 1f);
        SetFloatIfPresent(material, "_BlendMode", 0f);
        SetFloatIfPresent(material, "_SrcBlend", (float)sourceBlend);
        SetFloatIfPresent(material, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        SetFloatIfPresent(material, "_AlphaSrcBlend", (float)BlendMode.One);
        SetFloatIfPresent(material, "_AlphaDstBlend", (float)BlendMode.OneMinusSrcAlpha);
        SetFloatIfPresent(material, "_ZWrite", 0f);
        SetFloatIfPresent(material, "_TransparentZWrite", 0f);
        SetFloatIfPresent(material, "_AlphaCutoffEnable", 0f);
        SetFloatIfPresent(material, "_Metallic", 0f);
        SetFloatIfPresent(material, "_Smoothness", 0.62f);
        SetColorIfPresent(material, "_SpecularColor", new Color(0.55f, 0.55f, 0.55f, 1f));
        SetFloatIfPresent(material, "_SupportDecals", 0f);
        SetFloatIfPresent(material, "_ReceivesSSR", 0f);
        SetFloatIfPresent(material, "_ReceivesSSRTransparent", 0f);
        SetFloatIfPresent(material, "_EnableBlendModePreserveSpecularLighting", 0f);
        SetFloatIfPresent(material, "_TransparentCullMode", 0f);
        SetFloatIfPresent(material, "_Cull", 0f);
        SetFloatIfPresent(material, "_CullMode", 0f);
        SetFloatIfPresent(material, "_CullModeForward", 0f);
        SetFloatIfPresent(material, "_DoubleSidedEnable", 1f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.EnableKeyword("_DOUBLESIDED_ON");
        material.DisableKeyword("_ALPHATEST_ON");
        material.EnableKeyword("_DISABLE_DECALS");
        material.EnableKeyword("_DISABLE_SSR");
        material.EnableKeyword("_DISABLE_SSR_TRANSPARENT");
        material.renderQueue = (int)RenderQueue.Transparent;
        material.SetOverrideTag("RenderType", "Transparent");
        material.SetShaderPassEnabled("DepthOnly", false);
        material.SetShaderPassEnabled("ShadowCaster", false);
        material.SetShaderPassEnabled("TransparentDepthPrepass", false);
        material.SetShaderPassEnabled("TransparentDepthPostpass", false);
        material.SetShaderPassEnabled("TransparentBackface", false);
    }

    private static void SetColorIfPresent(Material material, string property, Color value)
    {
        if (material.HasProperty(property)) material.SetColor(property, value);
    }

    private static void SetFloatIfPresent(Material material, string property, float value)
    {
        if (material.HasProperty(property)) material.SetFloat(property, value);
    }

    private static float GetFloat(Material material, string firstProperty, string? secondProperty, float fallback)
    {
        if (material.HasProperty(firstProperty)) return material.GetFloat(firstProperty);
        if (secondProperty != null && material.HasProperty(secondProperty)) return material.GetFloat(secondProperty);
        return fallback;
    }

    private enum MaterialRole
    {
        FixedOpaque,
        TransparentTrim,
        BodyPaint,
        CaliperPaint,
        CabinGlass,
        WindshieldGlass,
        WindowSurround,
        PrivacyGlass,
        PanoramicGlass,
        ColoredLens,
    }
}


