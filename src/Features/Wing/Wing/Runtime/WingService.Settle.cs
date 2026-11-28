using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public int LandHere(out string refusal, Func<WingMember, bool> who = null) => LandHere(false, out refusal, who);

        public int DeliverCargo(out string refusal, Func<WingMember, bool> who = null) => LandHere(true, out refusal, who);

        public bool CanSettle(Func<WingMember, bool> who, bool cargo, out string reason)
        {
            reason = null;
            foreach (WingMember m in Members)
            {
                if (who != null && !who(m)) continue;
                if (m.Profile.Class == AirframeClass.FixedWing || !m.Alive || m.Released) continue;
                if (cargo && CargoStation(m.Aircraft) == null) continue;
                return true;
            }
            reason = cargo ? "no helicopter carries cargo" : "no helicopters to land";
            return false;
        }

        private int LandHere(bool cargoOnly, out string refusal, Func<WingMember, bool> who)
        {
            refusal = null;
            if (Wing == null || Wing.Frame == null)
            {
                refusal = "no formation to land from";
                return 0;
            }
            int rotary = 0, free = 0, n = 0;
            foreach (WingMember m in Members)
            {
                if (who != null && !who(m)) continue;
                if (m.Profile.Class == AirframeClass.FixedWing || (cargoOnly && CargoStation(m.Aircraft) == null)) continue;
                rotary++;
                if (!m.Sendable || m.Engaged) continue;
                WingFrame f = FrameOf(m);
                if (f == null || m.Brain.Slot < 0 || m.Brain.Slot >= f.Count) continue;
                free++;
                Vec3 slot = f.Slots[m.Brain.Slot].Ref.Pos;

                if (!TerrainProbe.Landing(slot, out float groundY, out float normalY) || !SettlePilot.Landable(true, normalY)) continue;
                EndDefence(m);
                m.Settle = new SettlePilot(new Vec3(slot.X, groundY, slot.Z), Vec3.HeadingDeg(m.Last.Fwd), missionTime);
                m.Job = cargoOnly ? new SettleJob(SettleTask.Cargo) : null;
                n++;
            }
            if (rotary == 0) refusal = cargoOnly ? "no helicopter carries cargo" : "no helicopters in the wing";
            else if (free == 0) refusal = "no helicopter free to land";
            else if (n == 0) refusal = "no dry, level ground here";
            WingLog.Logger.LogInfo($"[Wing] {(cargoOnly ? "deliver cargo" : "land here")}: {n} of {rotary} helicopters{(refusal != null ? " (" + refusal + ")" : "")}");
            return n;
        }

        public static float RescueStandoff = 60f, RescueMinFuel = 0.25f, SettleSeparation = 40f, RescueApproachMargin = 90f;

        public int CargoDeployed { get; private set; }
        private readonly List<Unit> downed = new List<Unit>();

        public WingMember Rescue(out string result, Unit only = null)
        {
            if (!Pick(only, out Unit survivor, out WingMember heli, out result)) return null;
            Vec3 at = survivor.GlobalPosition().ToVec3();

            Vec3 toward = (heli.Last.Pos - at).Horizontal;
            toward = toward.SqrLength > 1f ? toward.Normalized : Vec3.Forward;
            for (int side = 0; side < 4; side++)
            {
                Vec3 dir = side == 0 ? toward : side == 1 ? new Vec3(toward.Z, 0f, -toward.X) : side == 2 ? -toward : new Vec3(-toward.Z, 0f, toward.X);
                Vec3 point = at + dir * RescueStandoff;
                if (!TerrainProbe.Landing(point, out float groundY, out float normalY) || !SettlePilot.Landable(true, normalY)) continue;
                if (NearAnotherSettle(heli, point)) continue;
                EndDefence(heli);
                heli.Settle = new SettlePilot(new Vec3(point.X, groundY, point.Z), Vec3.HeadingDeg(at - point), missionTime)
                {
                    ApproachLimit = System.Math.Max(SettlePilot.ApproachSeconds,
                        (heli.Last.Pos - point).Horizontal.Length / System.Math.Max(heli.Profile.CruiseSpeed, 20f) * 1.5f + RescueApproachMargin),
                };
                heli.Job = new SettleJob(SettleTask.Rescue);
                heli.RescueTarget = survivor;
                WingPilot pilot = WingSearchAndRescue.PilotOf(survivor as PilotDismounted);
                result = $"#{heli.Number} going for {(pilot != null ? pilot.Callsign : "the downed pilot")}";
                WingLog.Logger.LogInfo($"[Wing] rescue: {result}");
                WingPilotRoster.Touch();
                return heli;
            }
            result = "no dry, level ground near them";
            return null;
        }

        public bool CanRescue(Unit only, out string why) => Pick(only, out _, out _, out why);

        public int RescuerNumber(WingPilot pilot)
        {
            Unit survivor = WingSearchAndRescue.SurvivorOf(pilot);
            WingMember m = survivor != null ? RescuerOf(survivor) : null;
            return m != null ? m.Number : 0;
        }

        private bool Pick(Unit only, out Unit survivor, out WingMember heli, out string why)
        {
            downed.Clear();
            WingSearchAndRescue.CollectDowned(downed);
            Vec3 from = Player != null ? Player.GlobalPosition().ToVec3() : Vec3.Zero;
            survivor = null;
            heli = null;
            why = null;
            WingMember already = null;
            string unreachable = null;
            float best = float.MaxValue;
            foreach (Unit u in downed)
            {
                if (only != null && !ReferenceEquals(u, only)) continue;
                if (!(u is PilotDismounted p) || p.disabled) continue;
                string block = PickUpBlock(p);
                if (block != null)
                {
                    unreachable = block;
                    continue;
                }

                WingMember going = RescuerOf(u);
                if (going != null)
                {
                    already = going;
                    continue;
                }
                float d = (u.GlobalPosition().ToVec3() - from).SqrLength;
                if (d >= best) continue;
                best = d;
                survivor = u;
            }
            if (survivor == null)
            {
                why = already != null ? $"#{already.Number} is already on the way" : unreachable ?? "no downed wing pilot on land";
                return false;
            }
            Vec3 at = survivor.GlobalPosition().ToVec3();
            best = float.MaxValue;
            foreach (WingMember m in Members)
            {
                if (m.Profile.Class == AirframeClass.FixedWing || !m.Sendable || m.Engaged || m.Aircraft.definition == null || m.Aircraft.definition.captureCapacity <= 0 ||
                    m.Aircraft.GetFuelLevel() <= RescueMinFuel) continue;
                float d = (m.Last.Pos - at).SqrLength;
                if (d >= best) continue;
                best = d;
                heli = m;
            }
            if (heli != null) return true;
            why = "no helicopter able to rescue";
            return false;
        }

        private static string PickUpBlock(PilotDismounted p) =>
            p.IsSlung() ? "on another helicopter's sling"
            : p.transform.position.GlobalY() < 0.5f ? "down at sea"
            : p.radarAlt > 3f ? "still under the canopy" : null;

        private WingMember RescuerOf(Unit survivor)
        {
            foreach (WingMember m in Members)
                if (m.Settle != null && m.Settle.Phase != SettlePhase.Done && m.Job != null && m.Job.Task == SettleTask.Rescue &&
                    ReferenceEquals(m.RescueTarget, survivor)) return m;
            return null;
        }

        private bool NearAnotherSettle(WingMember self, Vec3 point)
        {
            foreach (WingMember m in Members)
                if (!ReferenceEquals(m, self) && m.Settle != null && m.Settle.Phase != SettlePhase.Done &&
                    (m.Settle.Point - point).Horizontal.Length < SettleSeparation) return true;
            return false;
        }

        private static WeaponStation CargoStation(Aircraft a)
        {
            if (a == null || a.weaponStations == null) return null;
            foreach (WeaponStation w in a.weaponStations)
                if (w != null && w.WeaponInfo != null && w.WeaponInfo.cargo && w.Ammo > 0) return w;
            return null;
        }

        private void StepJob(WingMember m, SettlePilot s, float dt)
        {
            SettleJob job = m.Job;
            if (job == null) return;
            Unit t = m.RescueTarget;

            bool rescued = job.Task == SettleTask.Rescue && (t == null || t.disabled || t.IsSlung());
            SettleAction act = job.Step(s.Phase, dt, rescued);
            if ((act & SettleAction.FireCargo) != 0)
            {
                WeaponStation cargo = CargoStation(m.Aircraft);
                if (cargo != null && m.Pilot != null)
                {
                    WeaponManager wm = m.Aircraft.weaponManager;
                    wm.currentWeaponStation = cargo;
                    wm.ClearTargetList();
                    int before = cargo.Ammo;
                    m.Pilot.Fire();

                    if (cargo.Ammo < before)
                    {
                        CargoDeployed++;
                        WingLog.Logger.LogInfo($"[Wing] #{m.Number} cargo deployed");
                    }
                    else WingLog.Logger.LogInfo($"[Wing] #{m.Number} cargo did not deploy");
                }
            }
            if ((act & SettleAction.TakeOff) != 0)
            {
                if (job.Task == SettleTask.Rescue)
                {
                    WingLog.Logger.LogInfo($"[Wing] #{m.Number} lifting off from the rescue ({(rescued ? "aboard" : "no pickup")})");
                    WingPilotRoster.Touch();
                }
                s.TakeOff();
            }
        }

        public int TakeOff(Func<WingMember, bool> who = null)
        {
            int n = 0;
            foreach (WingMember m in Members)
                if (m.Settle != null && m.Settle.Phase != SettlePhase.Done && (who == null || who(m)))
                {
                    m.Settle.TakeOff();
                    n++;
                }
            return n;
        }

        public int FillSnapshot(SnapshotMember[] into)
        {
            int n = 0;
            foreach (WingMember m in Members)
            {
                if (n >= into.Length || m.Released || !m.Alive) continue;
                into[n++] = SnapshotOf(m);
            }
            PruneStation();
            return n;
        }

        internal SnapshotMember SnapshotOf(WingMember m)
        {
            MemberDuty duty = m.Engaged ? MemberDuty.Engaged
                : m.Recovery != null ? MemberDuty.Recovering
                : m.Brain.Mind.Current == BehaviourId.Defend ? MemberDuty.Defending
                : m.Settle != null ? MemberDuty.Settled
                : m.OnGround ? MemberDuty.Grounded
                : MemberDuty.Formation;
            float ammo = AmmoFraction(m);
            Station(m, duty == MemberDuty.Formation, out byte err10, out sbyte closure, out byte phase);
            return SnapshotBuilder.Member(m.Aircraft.persistentID.Id, m.Seat, (byte)m.Brain.Mind.Current, duty,
                m.Aircraft.GetFuelLevel(), ammo, m.Brain.LastRejoin.FallingBehind, m.Bingo.Bingo, m.Bingo.Joker, ammo <= 0f, ElementOf(m),
                m.Damage.Damaged, err10, closure, phase);
        }

        private bool StepSettle(WingMember m, WingFrame frame, float dt)
        {
            SettlePilot s = m.Settle;
            if (s == null) return false;
            if (s.Phase == SettlePhase.Done)
            {
                if (m.Job != null && m.Job.Task == SettleTask.Rescue) WingPilotRoster.Touch();
                m.Settle = null;
                m.Job = null;
                m.NoFbwSeconds = 0f;
                m.Brain.FormUp(missionTime, Events);
                return false;
            }

            int slot = m.Brain.Slot;
            bool near = frame.HasNearFloor[slot];
            var approach = new LimitContext
            {
                FloorY = near ? frame.NearFloorY[slot] : frame.FloorY, NearFloorY = frame.NearFloorY[slot], HasNearFloor = near,
                Clearance = m.Brain.Clearance, Aggression = 0.3f, CollisionBias = frame.Bias[slot],
            };
            ControlWriter.Fly(m.Aircraft, s.Step(m.Last, m.Profile, m.Brain.Pipeline, missionTime, dt, Events, m.Seat, approach), m.Profile.Class);
            StepJob(m, s, dt);
            return true;
        }
    }
}
