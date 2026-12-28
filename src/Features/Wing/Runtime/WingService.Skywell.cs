using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;
using Skywell = BoscaliSummer.Core.State.AircraftCapabilityState.Skywell;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// The part of the wing brain for the Skywell rearm order: picks an equipped wingman, flies it ahead of the player for
/// mid-air rearming, then clears it to the side.
/// </summary>
internal sealed partial class WingService
{
    private WingMember skywell;
    private Aircraft skywellReceiver;
    private Vec3 serviceOffset;
    private float passLane, serviceSpeed;

    public bool SkywellActive => skywell != null;

    public bool SkywellAvailable
    {
        get
        {
            foreach (WingMember m in Members)
                if (!m.Released && m.Alive && Skywell.Equipped(m.Aircraft)) return true;
            return false;
        }
    }

    internal bool SkywellInScope(Func<WingMember, bool> who) => skywell != null && (who == null || who(skywell));

    private static bool CanSupply(WingMember m) =>
        m.Sendable && m.CanControl && !m.Engaged && !m.HasPendingRecovery && !m.ReserveNow && !m.Bingo.Bingo &&
        m.Job == null && m.Brain.Mind.Current != BehaviourId.Defend && m.Brain.Mind.Current != BehaviourId.React &&
        ReferenceEquals(m.Pilot.currentState, m.State);

    internal OrderResult OrderSkywell(Func<WingMember, bool> who, bool cancel)
    {
        if (!GameAccess.IsServer()) return OrderResult.Refused("Only the wing leader can order Skywell");
        if (cancel)
        {
            if (!SkywellInScope(who)) return OrderResult.Refused("No Skywell order in this group");
            StopSkywell();
            return OrderResult.Acked("Skywell rearm cancelled");
        }
        if (SkywellActive) return OrderResult.Refused($"Skywell already assigned to #{skywell.Number}");
        if (!Flying(Player) || Player.rb == null || !GameManager.GetLocalAircraft(out Aircraft local) || Player != local)
            return OrderResult.Refused("Take control of an aircraft first");

        // Check the whole selection before booking. A nearer kit can be busy or out of stock.
        var candidates = new List<WingMember>();
        string refusal = "No Skywell wingman selected";
        foreach (WingMember m in Members)
        {
            if (m.Released || !m.Alive || (who != null && !who(m)) || !Skywell.Equipped(m.Aircraft)) continue;
            refusal = "Skywell wingmen must be airborne and free to join";
            if (!CanSupply(m) || m.Aircraft.NetworkHQ != Player.NetworkHQ) continue;
            float distance = (m.Aircraft.transform.position - Player.transform.position).sqrMagnitude;
            int i = candidates.Count;
            while (i > 0 && (candidates[i - 1].Aircraft.transform.position - Player.transform.position).sqrMagnitude > distance) i--;
            candidates.Insert(i, m);
        }
        foreach (WingMember m in candidates)
        {
            Aircraft tanker = m.Aircraft;
            refusal = Skywell.RequestRearm(tanker, Player);
            if (refusal != null) continue;
            skywell = m;
            m.SkywellClearUntil = 0f;
            skywellReceiver = Player;
            serviceOffset = Skywell.ServiceOffset(tanker).ToVec3();
            serviceSpeed = Skywell.ServiceSpeed(tanker);
            float clearance = Math.Max(55f, 0.5f * m.Profile.SpanM + Player.maxRadius + 25f);
            passLane = Player.transform.InverseTransformPoint(tanker.transform.position).x < 0f ? -clearance : clearance;
            return OrderResult.Acked($"#{m.Number} Skywell joining ahead. Fly level below {UnitConverter.SpeedReading(serviceSpeed)}");
        }
        return OrderResult.Refused(refusal);
    }

    internal void StopSkywell()
    {
        if (skywell == null) return;
        WingMember m = skywell;
        skywell = null;
        Aircraft receiver = skywellReceiver;
        skywellReceiver = null;
        if (m.Aircraft != null && receiver != null) Skywell.CancelRearm(m.Aircraft, receiver);
        m.Brain.Rejoin.Reset();
    }

    private void CheckSkywell()
    {
        if (skywell == null) return;
        if (!CanSupply(skywell) || Player != skywellReceiver || !Flying(Player) || Player.rb == null)
            StopSkywell();
        else if (!Skywell.Rearming(skywell.Aircraft, Player))
        {
            // A heavy carrier needs room to turn off the centreline before slowing to rejoin.
            skywell.SkywellLane = passLane;
            skywell.SkywellClearUntil = missionTime + 40f;
            StopSkywell();
        }
    }

    private bool FlySkywell(WingMember m, WingFrame frame, float dt)
    {
        if (m != skywell)
        {
            if (m.SkywellClearUntil <= missionTime) return false;
            if (CanSupply(m) && !m.Brain.Threat.Present && Flying(Player) && Player.rb != null && !frame.LeaderLost &&
                !PlannerOf(ElementOf(m)).Active && !Escorting)
            {
                Vec3 course = Player.rb.linearVelocity.ToVec3().Horizontal.Normalized;
                Vec3 lead = Player.GlobalPosition().ToVec3();
                Vec3 targetSlot = SkywellRendezvous.Depart(m.Last.Pos, lead, course, frame.Slots[m.Brain.Slot].Ref.Pos, m.SkywellLane);
                if (Skywell.FlyTender(m.Aircraft, targetSlot.ToLocal(), Player.rb.linearVelocity))
                {
                    Trigger(m.Aircraft, false);
                    return true;
                }
            }
            m.SkywellClearUntil = 0f;
            return false;
        }
        if (!CanSupply(m) || m.Brain.Threat.Present)
        {
            StopSkywell();
            return false;
        }

        Vec3 velocity = Player.rb.linearVelocity.ToVec3();
        Vec3 track = velocity.Horizontal.Normalized;
        if (track.SqrLength < 0.5f) track = Player.transform.forward.ToVec3().Horizontal.Normalized;
        Vec3 target = SkywellRendezvous.Station(m.Last.Pos, Player.GlobalPosition().ToVec3(), track, serviceOffset, passLane);
        if (!Skywell.FlyTender(m.Aircraft, target.ToLocal(), velocity.ToUnity()))
        {
            var intent = new FlightIntent
            {
                Ref = new RefState(target, velocity, Vec3.Zero),
                Limits = new SpeedLimits(m.Profile.MinimumSpeed(1f), serviceSpeed, false, true),
                Precision = m.Brain.Precision, Aggression = m.Brain.Aggression,
                TerrainClearance = m.Brain.Clearance, Spacing = -serviceOffset.Z,
                HasHeading = true, HeadingDeg = Vec3.HeadingDeg(track),
            };
            ControlWriter.Fly(m.Aircraft, m.Brain.FlyIntent(intent, frame, m.Last, m.Profile, dt), m.Profile.Class);
            Skywell.HoldStation(m.Aircraft, target.ToLocal(), velocity.ToUnity());
        }
        Trigger(m.Aircraft, false);
        return true;
    }
}
