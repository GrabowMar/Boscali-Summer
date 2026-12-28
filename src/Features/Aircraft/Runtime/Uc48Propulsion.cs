using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>The UC-48's two turboprops: the Cricket's engine, gearbox and propeller, once a side.</summary>
internal static class Uc48Propulsion
{
    private const float BladeLength = 1.36f, StockDiscRadius = 1.262f, PowerW = 1500000f, WashN = 20000f;
    private const int BladeCount = 4;

    /// <summary>Returns the two propellers, left first.</summary>
    internal static ConstantSpeedProp[] Fit(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        TurbineEngine stock = aircraft.GetComponent<TurbineEngine>();
        Transmission stockGearbox = aircraft.GetComponent<Transmission>();
        AudioSource stockSound = aircraft.GetComponent<AudioSource>(); // the one the engine takes on its object
        string engineSettings = JsonUtility.ToJson(stock), gearboxSettings = JsonUtility.ToJson(stockGearbox);
        ParticleSystem[] haze = stock.heatHazeParticles;

        var props = new ConstantSpeedProp[2];
        var nacelles = new GameObject[2];
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            AeroPart nacelle = parts["Nacelle" + side], propPart = parts["Prop" + side];
            GameObject host = nacelles[i] = nacelle.gameObject;
            AudioSource sound = MegaplaneStores.CopySound(stockSound, host, 1f);
            sound.clip = stockSound.clip;
            sound.dopplerLevel = stockSound.dopplerLevel;

            TurbineEngine engine = host.AddComponent<TurbineEngine>();
            JsonUtility.FromJsonOverwrite(engineSettings, engine);
            engine.powerAltitudeCurve = new AnimationCurve(stock.powerAltitudeCurve.keys);
            engine.aircraft = aircraft;
            engine.maxPower = PowerW;
            engine.IRMin = 1.5f;
            engine.IRMax = 2f;
            engine.IRSourceTransform = nodes["Exhaust" + side + "1"];
            engine.criticalParts = new UnitPart[] { nacelle, propPart };
            engine.failureMessage = side == "_L" ? "Left engine failure" : "Right engine failure";
            engine.heatHazeParticles = i < haze.Length && haze[i] != null ? new[] { haze[i] } : Array.Empty<ParticleSystem>();
            foreach (ParticleSystem blur in engine.heatHazeParticles)
            {
                Quaternion aim = blur.transform.rotation;
                blur.transform.SetParent(host.transform, false);
                blur.transform.SetPositionAndRotation((nodes["Exhaust" + side + "1"].position + nodes["Exhaust" + side + "2"].position) * .5f, aim);
                if (blur.TryGetComponent(out ParticleSystemRenderer shown)) shown.enabled = true;
            }

            Transmission gearbox = host.AddComponent<Transmission>();
            JsonUtility.FromJsonOverwrite(gearboxSettings, gearbox);
            gearbox.powerSources = new[] { host };
            props[i] = FitPropeller(aircraft, propPart, gearbox, nodes, i == 0 ? "L" : "R");
        }

        aircraft.GetComponent<PowerSupply>().powerSources = nacelles;
        aircraft.dopplerSounds = new List<AudioSource>
        {
            nacelles[0].GetComponent<AudioSource>(), nacelles[1].GetComponent<AudioSource>(), props[0].propAudio, props[1].propAudio,
        };
        aircraft.GetComponentInChildren<Downwash>(true).downwashSources = Array.ConvertAll(props, p => new Downwash.DownwashSource
        {
            thrustSourceObject = p.gameObject, castTransform = p.transform, maxThrust = WashN,
        });
        Object.DestroyImmediate(stock);
        Object.DestroyImmediate(stockGearbox);
        Object.DestroyImmediate(aircraft.transform.Find("propHub").gameObject);
        return props;
    }

    private static ConstantSpeedProp FitPropeller(Aircraft aircraft, AeroPart part, Transmission gearbox, Dictionary<string, Transform> nodes, string side)
    {
        Transform root = aircraft.transform;
        ConstantSpeedProp prop = part.GetComponent<ConstantSpeedProp>();
        int turn = side == "R" ? 1 : -1;
        prop.unitPart = part;
        prop.transmission = gearbox;
        prop.oppositeCorner = null;
        prop.turnDirection = turn > 0 ? ConstantSpeedProp.TurnDirection.clockwise : ConstantSpeedProp.TurnDirection.antiClockwise;
        prop.bladeLength = BladeLength;
        prop.bladeEfficiency = .17f;
        prop.targetAOA = 20f;
        prop.rpmLimit = 1600f;
        prop.bladeDrag = .0008f;
        prop.nominalPower = PowerW;
        prop.pitchRate = 12f;
        prop.propTorqueLimit = 9500f;
        prop.momentOfInertia = 60f;

        // The hub that turns: the model's, on a level shaft.
        Transform hub = prop.hubVisible.transform;
        hub.localRotation = Quaternion.identity;
        Object.DestroyImmediate(hub.GetComponent<MeshRenderer>());
        Object.DestroyImmediate(hub.GetComponent<MeshFilter>());
        Transform far = part.transform.Find("prophub_LOD1");
        if (far != null) Object.DestroyImmediate(far.gameObject);
        nodes["PropHub_" + side].SetParent(hub, true);

        foreach (ConstantSpeedProp.PropBlade old in prop.blades) Object.DestroyImmediate(old.transform.gameObject);
        prop.blades.Clear();
        for (int i = 1; i <= BladeCount; i++)
        {
            // Every blade of the model runs out along its own forward axis: UC48Author checks it against the rig table.
            Transform art = nodes["PropBlade_" + side + "_" + i];
            Vector3 along = art.forward;
            Transform pivot = Fs76Template.Pivot("BladePivot_" + i, hub, art.position, Quaternion.LookRotation(along, Vector3.Cross(along, -root.forward)));
            Transform tip = Fs76Template.Pivot("LiftTransform_" + i, pivot, pivot.position + along * BladeLength,
                Quaternion.LookRotation(Vector3.Cross(-root.forward, along) * turn, root.forward));
            tip.localPosition = new Vector3(0f, 0f, BladeLength); // the game reads the length off this
            art.SetParent(pivot, true);
            prop.blades.Add(new ConstantSpeedProp.PropBlade
            {
                transform = pivot, liftTransform = tip, renderer = art.GetComponent<Renderer>(), bladeMeshFilter = art.GetComponent<MeshFilter>(),
            });
        }
        // The model has no broken blades, so every damage step shows the whole one; Uc48Flight shortens it.
        prop.bladeDamageMeshes = new[] { prop.blades[0].bladeMeshFilter.sharedMesh };

        // The game writes over the scale of the disc and of its trigger, so the size sits on a parent of each.
        foreach (Transform sized in new[] { prop.propDisc.transform, prop.propDiscCollider.transform })
        {
            Transform frame = Fs76Template.Pivot(sized.name + "_Size", sized.parent, sized.parent.position, root.rotation);
            frame.localScale = new Vector3(BladeLength / StockDiscRadius, BladeLength / StockDiscRadius, 1f);
            sized.SetParent(frame, false);
        }
        prop.propDisc.GetComponent<Renderer>().enabled = true;
        prop.propDiscCollider.enabled = true;
        prop.propDiscCollider.isTrigger = true;
        return prop;
    }
}
