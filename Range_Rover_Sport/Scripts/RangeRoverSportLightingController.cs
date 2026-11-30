#nullable enable
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using BAModAPI;
using GleyTrafficSystem;
using NWH.VehiclePhysics2;
using UnityEngine;

public sealed class RangeRoverSportLightingController : MonoBehaviour
{
    private const float BlinkerHalfPeriod = .42f;
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Prefix = "RangeRoverSport_Lamp_";
    private readonly Dictionary<string, MeshRenderer> lamps = new Dictionary<string, MeshRenderer>(StringComparer.Ordinal);
    private VehicleController? vehicle;
    private ModContext? context;
    private Light? leftBeam, rightBeam;
    private Func<bool> lightsOn = () => false, braking = () => false, left = () => false, right = () => false;
    private Func<int> gear = () => 0, trafficPhase = () => 0;
    private Func<bool> trafficReverse = () => false;
    private bool npc, initialized, failed, wasBlinking;
    private float phaseStart;
    private int lastState = -1;

    internal void Initialize(VehicleController controller, ModContext? modContext)
    {
        if (initialized) return;
        vehicle = controller;
        context = modContext;
        var physics = controller.GetComponent<NWH.VehiclePhysics2.VehicleController>();
        var blinker = controller.GetComponentInChildren<Vehicles.Components.VehicleBlinker>(true);
        lightsOn = Read<bool>(controller, "ShouldLightsBeOn");
        braking = Read<bool>(physics?.brakes, "IsBraking");
        gear = Read<int>(physics?.powertrain.transmission, "Gear");
        left = Read<bool>(blinker, "_isLeftBlinkerOn");
        right = Read<bool>(blinker, "_isRightBlinkerOn");
        Bind();
        leftBeam = FindBeam("RangeRoverSport_LeftHeadlightBeam");
        rightBeam = FindBeam("RangeRoverSport_RightHeadlightBeam");
        initialized = true;
        ApplyState();
    }

    internal void InitializeForAmbientTraffic(ModContext? modContext)
    {
        if (initialized) return;
        context = modContext;
        npc = true;
        var source = GetComponentInChildren<VehicleLightsComponent>(true);
        lightsOn = Read<bool>(source, "_main");
        braking = Read<bool>(source, "_brake");
        left = Read<bool>(source, "_leftBlinker");
        right = Read<bool>(source, "_rightBlinker");
        trafficReverse = Read<bool>(source, "_reverse");
        trafficPhase = Read<int>(source, "_lastBlinkerState");
        Bind();
        leftBeam = FindBeam("RangeRoverSport_LeftHeadlightBeam");
        rightBeam = FindBeam("RangeRoverSport_RightHeadlightBeam");
        initialized = true;
        ApplyState();
    }

    private void Bind()
    {
        foreach (var renderer in GetComponentsInChildren<MeshRenderer>(true))
            if (renderer.name.StartsWith(Prefix, StringComparison.Ordinal))
                lamps.Add(renderer.name.Substring(Prefix.Length), renderer);
        if (lamps.Count != 17)
            throw new InvalidOperationException($"RangeRoverSport requires 17 Blender-authored lamp surfaces, found {lamps.Count}.");
        RangeRoverSportDiagnostics.LightingInfo(context,
            $"bound {lamps.Count} labeled lamp surfaces for instance={GetInstanceID()}, npc={npc}.");
    }

    private Light? FindBeam(string name)
    {
        foreach (var light in GetComponentsInChildren<Light>(true))
            if (string.Equals(light.name, name, StringComparison.Ordinal))
                return light;
        throw new InvalidOperationException("RangeRoverSport headlamp beam missing: " + name);
    }

    private void Update()
    {
        if (!initialized || failed) return;
        try { ApplyState(); }
        catch (Exception exception)
        {
            failed = true;
            DisableLights();
            context?.Logger.Warn($"RangeRoverSport lighting instance={GetInstanceID()} disabled: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private void ApplyState()
    {
        var powered = npc || (vehicle != null && vehicle.controlledByPlayer);
        var running = powered && lightsOn();
        var rearRunning = powered;
        var stop = powered && braking();
        var l = powered && left();
        var r = powered && right();
        var reverse = powered && (npc ? trafficReverse() : gear() < 0);
        var blinking = l || r;
        if (blinking && !wasBlinking) phaseStart = Time.unscaledTime;
        wasBlinking = blinking;
        var flash = blinking && (npc
            ? trafficPhase() != 0
            : Mathf.Repeat(Time.unscaledTime - phaseStart, BlinkerHalfPeriod * 2f) < BlinkerHalfPeriod);

        Set("DRL_FL", powered); Set("DRL_FR", powered);
        Set("Headlights_FL", running); Set("Headlights_FR", running);
        Set("Rear_Driving_Light_RL", rearRunning); Set("Rear_Driving_Light_RR", rearRunning);
        Set("Brake_RL", stop); Set("Brake_RR", stop); Set("High_Mounted_Brake_Light", stop);
        Set("Reverse_RL", reverse); Set("Reverse_RR", reverse);
        Set("Indicator_FL", l && flash); Set("Indicator_FR", r && flash);
        Set("Indicator_Mirror_Left", l && flash); Set("Indicator_Mirror_Right", r && flash);
        Set("Indicator_RL", l && flash); Set("Indicator_RR", r && flash);
        if (leftBeam != null && leftBeam.enabled != running) leftBeam.enabled = running;
        if (rightBeam != null && rightBeam.enabled != running) rightBeam.enabled = running;

        var state = (powered ? 1 : 0) | (running ? 2 : 0) | (stop ? 4 : 0) |
                    (l ? 8 : 0) | (r ? 16 : 0) | (reverse ? 32 : 0);
        if (state == lastState) return;
        lastState = state;
        RangeRoverSportDiagnostics.LightingInfo(context,
            $"instance={GetInstanceID()}, powered={powered}, running={running}, rearRunning={rearRunning}, " +
            $"brake={stop}, reverse={reverse}, left={l}, right={r}.");
    }

    private void Set(string name, bool enabled)
    {
        var renderer = lamps[name];
        if (renderer != null && renderer.enabled != enabled) renderer.enabled = enabled;
    }

    private static Func<T> Read<T>(object? target, string name)
    {
        if (target == null) throw new InvalidOperationException("RangeRoverSport light state source missing: " + name);
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            var instance = Expression.Constant(target, type);
            Expression? body = null;
            var field = type.GetField(name, Members | BindingFlags.DeclaredOnly);
            var property = type.GetProperty(name, Members | BindingFlags.DeclaredOnly);
            var method = type.GetMethod(name, Members | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (field != null) body = Expression.Field(instance, field);
            else if (property != null) body = Expression.Property(instance, property);
            else if (method != null) body = Expression.Call(instance, method);
            if (body != null) return Expression.Lambda<Func<T>>(Expression.Convert(body, typeof(T))).Compile();
        }
        throw new InvalidOperationException("RangeRoverSport light state member missing: " + name);
    }

    private void DisableLights()
    {
        foreach (var lamp in lamps.Values)
            if (lamp != null) lamp.enabled = false;
        if (leftBeam != null) leftBeam.enabled = false;
        if (rightBeam != null) rightBeam.enabled = false;
    }

    private void OnDisable() => DisableLights();
}
