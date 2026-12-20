using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.UnitControl;

namespace BoscaliSummer.Features.Wing.Runtime.UnitControl;

/// <summary>
/// Server-authoritative <see cref="Ship"/> helm controller writing directly into vanilla <c>Ship.GetInputs()</c>
/// with Nuclear Option 0.35's verified inverted stern-thrust sign (<c>steering &lt; 0</c> = starboard/right),
/// <c>AllowedSteerRate</c> compliance during carrier landings, sticky nautical telegraph detents, W+S auto-stop,
/// PD heading-hold, and manual assault-carrier cargo launch via <see cref="UnitStorage"/>.
/// </summary>
internal sealed class ShipDriver
{
    internal sealed class Session
    {
        public Ship Ship;
        public ShipHelmConfig Config;
        public ShipHelmState HelmState;
        public ShipHelmOutput LastOutput;
        public SurfaceControlInput Input;
        public bool BothThrottleKeysHeld;
        public UnitStorage CargoStorage;
        public Airbase CarrierAirbase;
        public float MaxSpeedEstimateMps;
    }

    private readonly Dictionary<uint, Session> sessions = new Dictionary<uint, Session>(8);
    private readonly List<uint> scratchDead = new List<uint>(4);

    public int ActiveCount => sessions.Count;

    public void CopyControlledUnitIds(List<uint> into)
    {
        if (into == null) return;
        foreach (uint id in sessions.Keys) into.Add(id);
    }

    public bool IsControlled(Ship ship) =>
        ship != null && ship.persistentID.IsValid && sessions.ContainsKey(ship.persistentID.Id);

    public bool IsControlledId(uint unitId) => unitId != 0u && sessions.ContainsKey(unitId);

    public bool TryGetSession(uint unitId, out Session session) => sessions.TryGetValue(unitId, out session);

    public bool Begin(Ship ship, bool stickyTelegraph, bool headingHold)
    {
        if (ship == null || ship.disabled || !ship.persistentID.IsValid)
            return false;

        uint unitId = ship.persistentID.Id;
        if (sessions.TryGetValue(unitId, out Session existing))
        {
            existing.Config.StickyTelegraph = stickyTelegraph;
            existing.Config.HeadingHoldEnabled = headingHold;
            return true;
        }

        ShipHelmConfig cfg = ShipHelmConfig.Default();
        cfg.StickyTelegraph = stickyTelegraph;
        cfg.HeadingHoldEnabled = headingHold;

        Vector3 fwd = ship.transform.forward;
        float headingDeg = Vec3.HeadingDeg(new Vec3(fwd.x, 0f, fwd.z));
        ShipInputs currentInputs = ship.GetInputs();
        TelegraphOrder initialOrder = currentInputs != null
            ? ShipHelmMath.NearestTelegraph(currentInputs.throttle)
            : TelegraphOrder.AllStop;

        var state = default(ShipHelmState);
        state.Reset(headingDeg, initialOrder);

        UnitStorage storage = ship.GetComponentInChildren<UnitStorage>(true);
        Airbase airbase = ship.GetAirbase();
        float maxSpeed = EstimateMaxSpeedMps(ship);

        sessions[unitId] = new Session
        {
            Ship = ship,
            Config = cfg,
            HelmState = state,
            CargoStorage = storage,
            CarrierAirbase = airbase,
            MaxSpeedEstimateMps = maxSpeed,
        };

        return true;
    }

    public void UpdateInput(uint unitId, in SurfaceControlInput input, bool bothThrottleKeysHeld, bool stickyTelegraph, bool headingHold)
    {
        if (!sessions.TryGetValue(unitId, out Session s))
            return;

        s.Input = input;
        s.BothThrottleKeysHeld = bothThrottleKeysHeld;
        s.Config.StickyTelegraph = stickyTelegraph;
        s.Config.HeadingHoldEnabled = headingHold;
    }

    public bool TryDeployCargo(uint unitId, out string statusMessage)
    {
        statusMessage = string.Empty;
        if (!sessions.TryGetValue(unitId, out Session s) || s.Ship == null || s.Ship.disabled)
            return false;

        if (s.CargoStorage == null)
        {
            statusMessage = "NO CARGO BAY";
            return false;
        }

        if (!s.CargoStorage.HasFinishedDeploying())
        {
            statusMessage = "CARGO DEPLOYING";
            return false;
        }

        if (!s.CargoStorage.HasUnits())
        {
            statusMessage = "CARGO BAY EMPTY";
            return false;
        }

        if (s.Ship.LocalSim)
            s.CargoStorage.DeployUnits();

        statusMessage = "DEPLOYING CARGO";
        return true;
    }

    public void TickServerFixed(float dt)
    {
        if (sessions.Count == 0) return;

        scratchDead.Clear();
        foreach (KeyValuePair<uint, Session> kv in sessions)
        {
            Session s = kv.Value;
            Ship ship = s.Ship;
            if (ship == null || ship.disabled)
            {
                scratchDead.Add(kv.Key);
                continue;
            }

            if (!ship.LocalSim)
                continue;

            ShipInputs inputs = ship.GetInputs();
            if (inputs == null)
                continue;

            Vector3 fwd = ship.transform.forward;
            float headingDeg = Vec3.HeadingDeg(new Vec3(fwd.x, 0f, fwd.z));
            float fwdSpeed = ship.rb != null ? Vector3.Dot(ship.rb.linearVelocity, fwd) : ship.speed;
            float yawRateDeg = ship.rb != null ? ship.rb.angularVelocity.y * Mathf.Rad2Deg : 0f;

            ShipHelmOutput output = ShipHelmMath.Step(
                ref s.HelmState,
                in s.Config,
                s.Input.Throttle,
                s.BothThrottleKeysHeld,
                s.Input.Steer,
                fwdSpeed,
                headingDeg,
                yawRateDeg,
                ship.AllowedSteerRate,
                dt);

            s.LastOutput = output;
            inputs.throttle = output.ShipInputsThrottle;
            inputs.steering = output.ShipInputsSteering; // exact 0.35 inverted stern-thrust sign
        }

        for (int i = 0; i < scratchDead.Count; i++)
            End(scratchDead[i]);
    }

    public void End(uint unitId)
    {
        if (!sessions.TryGetValue(unitId, out Session s))
            return;

        sessions.Remove(unitId);
        if (s.Ship != null && !s.Ship.disabled && s.Ship.LocalSim)
        {
            ShipInputs inputs = s.Ship.GetInputs();
            if (inputs != null)
                inputs.steering = 0f;
        }
    }

    public void FillTelemetry(uint unitId, UnitHudSnapshot snap)
    {
        if (!sessions.TryGetValue(unitId, out Session s) || s.Ship == null)
            return;

        Ship ship = s.Ship;
        Vector3 fwd = ship.transform.forward;
        float fwdSpeed = ship.rb != null ? Vector3.Dot(ship.rb.linearVelocity, fwd) : ship.speed;
        float yawRateDeg = ship.rb != null ? ship.rb.angularVelocity.y * Mathf.Rad2Deg : 0f;

        snap.SpeedMps = fwdSpeed;
        snap.MaxSpeedMps = s.MaxSpeedEstimateMps;
        snap.RateOfTurnDegPerSec = yawRateDeg;
        snap.AllowedSteerRate = ship.AllowedSteerRate;
        snap.Telegraph = s.LastOutput.Telegraph;
        snap.NormalizedThrottle = s.LastOutput.ShipInputsThrottle;
        snap.RudderNormalized = s.LastOutput.VisualRudderNormalized;
        snap.HeadingHoldActive = s.LastOutput.HeadingHoldActive;
        snap.HeadingHoldTargetDeg = s.LastOutput.HeadingHoldTargetDeg;
        snap.AutoStopActive = s.LastOutput.AutoStopActive;

        if (s.LastOutput.RudderLimitedByFlightOps && string.IsNullOrEmpty(snap.StatusBanner))
            snap.StatusBanner = "FLIGHT OPS — RUDDER LIMITED";

        if (s.CargoStorage != null)
        {
            bool hasCargo = s.CargoStorage.HasUnits();
            snap.CanDeployCargo = hasCargo;
            snap.CargoCount = hasCargo ? 1 : 0;
            snap.CargoDeploying = !s.CargoStorage.HasFinishedDeploying();
        }
    }

    public void Clear()
    {
        scratchDead.Clear();
        foreach (uint id in sessions.Keys) scratchDead.Add(id);
        for (int i = 0; i < scratchDead.Count; i++) End(scratchDead[i]);
        sessions.Clear();
        scratchDead.Clear();
    }

    private static float EstimateMaxSpeedMps(Ship ship)
    {
        if (ship != null && ship.definition is ShipDefinition def && def.shipInfo != null && def.shipInfo.topSpeed > 1f)
            return def.shipInfo.topSpeed;
        return 18f;
    }
}
