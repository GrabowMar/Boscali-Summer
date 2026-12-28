using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class AresCheats
{
    private const float OneHitScale = 50f;

    public static bool God, Fuel, Ammo, Flares, NoBlackout, OneHit, Boost, LowGravity, Reveal, TimeStop, BulletTime, OpsWithoutFob;

    public static bool Active => AresHost.Active != null && AresHost.Active.CanUse;

    public static bool Protects(Unit unit) =>
        God && Active && unit != null && GameManager.IsLocalAircraft(unit);

    public static bool LocalDealer(PersistentID dealer) =>
        GameManager.GetLocalAircraft(out Aircraft me) && me != null && me.persistentID.Equals(dealer);

    public static void ApplyOneHit(PersistentID dealerId, ref float pierce, ref float blast, ref float fire, ref float impact)
    {
        if (!OneHit || !Active || !LocalDealer(dealerId)) return;
        pierce *= OneHitScale;
        blast *= OneHitScale;
        fire *= OneHitScale;
        impact *= OneHitScale;
    }

    public static void ResetAll()
    {
        God = Fuel = Ammo = Flares = NoBlackout = OneHit = Boost = LowGravity = Reveal = TimeStop = BulletTime = OpsWithoutFob = false;
    }
}

/// <summary>
/// The part of ARES that switches cheats and applies the running ones: god mode, infinite ammo, engine boost, low gravity,
/// bullet time, time stop, reveal all, teleport me, credit.
/// </summary>
internal sealed partial class AresHost
{
    private const float LowGravityScale = 0.3f, BulletTimeScale = 0.35f;
    private Vector3 previousGravity;

    private float nextCheatTick, nextRevealTick;

    public string SetGodMode(bool on)
    {
        if (!Host(out string refusal)) return Say(refusal);
        AresCheats.God = on;
        if (on && LocalAircraft(out Aircraft me))
        {
            RepairUnit(me);
            return Say("GOD MODE ON. Aircraft repaired.");
        }
        return Say(on ? "GOD MODE ON." : "GOD MODE OFF.");
    }

    public string SetLowGravity(bool on)
    {
        if (!Host(out string refusal)) return Say(refusal);
        // Gravity is per process: clients fly their own aircraft at full gravity while host-run units float.
        if (on && GameManager.gameState != GameState.SinglePlayer) return Say("LOW GRAVITY is single player only.");
        if (on != AresCheats.LowGravity)
        {
            if (on) previousGravity = Physics.gravity;
            Physics.gravity = on ? previousGravity * LowGravityScale : previousGravity;
        }
        AresCheats.LowGravity = on;
        return Say(on ? "Host gravity set to 30%." : "Gravity restored.");
    }

    public string SetBulletTime(bool on)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (on && GameManager.gameState != GameState.SinglePlayer) return Say("BULLET TIME is single player only.");
        AresCheats.BulletTime = on;
        TimeScaleManager.Scale = on ? BulletTimeScale : Speeds[SpeedIndex];
        return Say(on ? "BULLET TIME." : "Time runs at speed again.");
    }

    public string SetOpsWithoutFob(bool on)
    {
        if (!Host(out string refusal)) return Say(refusal);
        AresCheats.OpsWithoutFob = on;
        SupportFrontState.SetOpsWithoutFobFromHost(on);
        return Say(on ? "OPS WITHOUT FOB ON. All OPS branches bypass FOB gates." : "OPS WITHOUT FOB OFF.");
    }

    private readonly List<Unit> cheatUnitBuffer = new List<Unit>(128);

    public string SetTimeStop(bool on)
    {
        if (!Host(out string refusal)) return Say(refusal);
        AresCheats.TimeStop = on;
        int n = 0;
        if (on)
        {
            cheatUnitBuffer.Clear();
            cheatUnitBuffer.AddRange(UnitRegistry.allUnits);
            for (int i = 0; i < cheatUnitBuffer.Count; i++)
            {
                Unit unit = cheatUnitBuffer[i];
                if (unit != null && !GameManager.IsLocalAircraft(unit) && Freeze(unit)) n++;
            }
            cheatUnitBuffer.Clear();
            return Say("TIME STOP: " + n + (n == 1 ? " unit" : " units") + " frozen.");
        }
        n = ThawAll();
        return Say("TIME RUNS: " + n + (n == 1 ? " unit" : " units") + " thawed.");
    }

    private int ThawAll()
    {
        int restored = 0;
        cheatUnitBuffer.Clear();
        cheatUnitBuffer.AddRange(frozen.Keys);
        foreach (Unit unit in cheatUnitBuffer)
            if (Thaw(unit)) restored++;
        cheatUnitBuffer.Clear();
        frozen.Clear();
        return restored;
    }

    public string FixMe()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!LocalAircraft(out Aircraft me)) return Say("You are not flying.");
        RepairUnit(me);
        RearmUnit(me);
        return Say("Aircraft repaired, rearmed and refuelled.");
    }

    public string PlayAsGigachad()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!GigaflyBoss.Registered()) return Say("GIGAFLY AIRFRAME OFF.");
        AircraftDefinition definition = GigaflyBoss.Airframe();
        if (!LocalAircraft(out Aircraft me) || me.disabled) return Say("You are not flying.");
        if (me.definition == definition) return Say("You are already GIGACHAD.");
        if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player)) return Say("No local player.");
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return Say("No spawner in this scene.");
        FactionHQ hq = me.NetworkHQ;
        if (hq == null) return Say("Could not switch aircraft without a faction.");
        Rigidbody body = me.CockpitRB();
        Vector3 position = me.transform.position, velocity = body != null ? body.linearVelocity : me.transform.forward * 150f;
        Quaternion rotation = me.transform.rotation;

        // The game parents the camera rig to the cockpit or orbit target. Release it before despawning the airframe.
        CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
        if (camera != null && camera.followingUnit == me) camera.SetFollowingUnit(null);
        player.RemoveAircraft(me);
        Remove(me);
        if (MiscWindow.Active != null) MiscWindow.Active.Close();
        StartCoroutine(Seat(spawner, definition, position, rotation, velocity, hq, player, null, -1f));
        return Say("BZZZ. BECOMING GIGACHAD...");
    }

    public string ArmTeleportMe() =>
        Arm("TELEPORT ME", "TELEPORT ME. Right-click where you want to be. You keep your height above the ground.", false,
            (at, heading) => TeleportMe(at));

    public string TeleportMe(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!LocalAircraft(out Aircraft me)) return Say("You are not flying.");
        return Say(Teleport(me, at.ToLocalPosition()) ? "TELEPORTED." : "Could not move your aircraft.");
    }

    public string AddCredit()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player)) return Say("No local player.");
        player.AddAllocation(1000f);
        return Say("+1000 CREDIT.");
    }

    private void ResetCheats()
    {
        if (AresCheats.LowGravity) Physics.gravity = previousGravity;
        if (AresCheats.BulletTime || SpeedIndex != 2) TimeScaleManager.Scale = 1f;
        AresCheats.ResetAll();
        SupportFrontState.SetOpsWithoutFobFromHost(false);
        SpeedIndex = 2;
        nextCheatTick = nextRevealTick = 0f;
        if (frozen.Count > 0 && GameAccess.IsServer()) ThawAll();
        else frozen.Clear();
    }

    private void TickCheats()
    {
        float now = Time.unscaledTime;
        if (now < nextCheatTick) return;
        nextCheatTick = now + 0.5f;
        // Closing the pause menu or a dialogue box puts the game back to x1.
        float wanted = AresCheats.BulletTime ? BulletTimeScale : Speeds[SpeedIndex];
        if (wanted != 1f && TimeScaleManager.Scale == 1f && GameManager.gameState == GameState.SinglePlayer &&
            !NuclearOption.UI.LeaderboardMenu.IsOpen()) TimeScaleManager.Scale = wanted;
        if ((AresCheats.Ammo || AresCheats.Flares) && LocalAircraft(out Aircraft me) && !me.disabled)
        {
            if (AresCheats.Ammo) RearmUnit(me, false);
            else if (me.countermeasureManager != null) me.countermeasureManager.Rearm(new RearmEventArgs { Rearmer = me });
        }
        if (now >= nextRevealTick)
        {
            nextRevealTick = now + 2f;
            if (AresCheats.Reveal) RevealAll();
            else TrackSpawned();
        }
    }

    private static void RevealAll()
    {
        if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) || player.HQ == null) return;
        FactionHQ hq = player.HQ;
        int added = 0;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (unit == null || unit.disabled || unit.NetworkHQ == hq) continue;
            if (hq.GetTrackingData(unit.persistentID) == null && added++ >= 200) continue;
            MissionUnitOps.FeedTracking(hq, unit);
        }
    }

    private void FixedCheats()
    {
        if (!AresCheats.Boost || !LocalAircraft(out Aircraft me) || me.disabled) return;

        Rigidbody body = me.CockpitRB();
        if (body == null) return;
        float thrust = 0f, rpm = 0f;
        int engines = 0;
        foreach (IEngine engine in me.engineStates)
            if (engine != null && engine.transform != null)
            {
                thrust += engine.GetThrust();
                rpm += engine.GetRPMRatio();
                engines++;
            }

        if (thrust <= 0f && engines > 0) thrust = me.rb != null ? me.rb.mass * 9.81f * 0.35f * (rpm / engines) : 0f;
        if (thrust > 0f) body.AddForce(me.transform.forward * thrust, ForceMode.Force);
    }
}
