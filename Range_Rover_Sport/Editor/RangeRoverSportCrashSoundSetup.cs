#nullable enable
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using PhysicsVehicle = NWH.VehiclePhysics2.VehicleController;

/// <summary>Assigns target-owned SDK crash clips to NWH's native crash component.</summary>
internal static class RangeRoverSportCrashSoundSetup
{
    private const string AudioRoot = "Assets/Mods/Range_Rover_Sport/Config/Audio/";
    private const int ClipCount = 7;

    internal static void Author(GameObject root)
    {
        var physics = root.GetComponent<PhysicsVehicle>() ??
                      throw new InvalidOperationException("RangeRoverSport crash audio needs its NWH physics controller.");
        var crash = physics.soundManager.crashComponent;
        crash.clips.Clear();
        for (var index = 1; index <= ClipCount; index++)
        {
            var path = AudioRoot + $"Crash{index:D2}.wav";
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path) ??
                       throw new InvalidOperationException("RangeRoverSport crash clip is missing: " + path);
            crash.clips.Add(clip);
        }
        if (crash.baseVolume <= 0f)
            crash.baseVolume = 1f;
        if (crash.velocityMagnitudeEffect <= 0f)
            crash.velocityMagnitudeEffect = 1f;
        EditorUtility.SetDirty(physics);
        VerifyBindings(root);
        Debug.Log($"RangeRoverSport crash audio authored: target clips={crash.clips.Count}, volume={crash.baseVolume:0.00}.");
    }

    internal static void VerifyBindings(GameObject root)
    {
        var physics = root.GetComponent<PhysicsVehicle>() ??
                      throw new InvalidOperationException("RangeRoverSport NWH crash component is missing.");
        var crash = physics.soundManager.crashComponent;
        // NWH creates the spatial AudioSource during VehicleController initialization;
        // prefabs correctly serialize no live AudioSource reference here.
        if (crash.clips.Count != ClipCount || crash.baseVolume <= 0f)
            throw new InvalidOperationException(
                $"RangeRoverSport native crash audio is incomplete: clips={crash.clips.Count}, " +
                $"volume={crash.baseVolume:0.00}.");

        for (var index = 0; index < ClipCount; index++)
        {
            var clip = crash.clips[index];
            var expectedPath = AudioRoot + $"Crash{index + 1:D2}.wav";
            if (clip == null || clip.samples <= 0 || clip.length <= 0f ||
                !string.Equals(AssetDatabase.GetAssetPath(clip), expectedPath, StringComparison.Ordinal))
                throw new InvalidOperationException("RangeRoverSport crash clip binding is invalid: " + expectedPath);
        }
    }
}
