using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private KestrelDrone scout;

        private void InitScout(Unit requested)
        {
            scout = KestrelDrone.Attach(missile);
            scout?.Configure(requested, launchPos, bearing);
        }

        private void TickScout() => scout?.TickHost();
    }

    internal sealed class KestrelDrone : MonoBehaviour
    {
        private const float PlanSeconds = .2f;
        private const float HudSeconds = .2f;
        private readonly HashSet<uint> known = new HashSet<uint>();
        private readonly List<Unit> candidates = new List<Unit>();
        private readonly List<float> ranges = new List<float>();
        private Missile missile;
        private Unit objectiveUnit, lastOrder, hudLased;
        private FactionHQ markedBy;
        private GlobalPosition objective, centre;
        private float enteredOrbit, departedAt, nextPlan, nextSense, nextSnapshot, nextHud;
        private int cursor, hudSpotted;
        private bool configured, held;
        private bool zoneLocked;
        private string hudKey, hudDetail;

        public KestrelPhase Phase { get; private set; }

        public float StationLeft { get; private set; } = KestrelProfile.StationSeconds;

        public int Spotted { get; private set; }

        public Unit Lased { get; private set; }

        internal GlobalPosition Centre => centre;

        public GlobalPosition LookPoint
        {
            get
            {
                if (Lased != null) return Lased.GlobalPosition();
                if (configured) return centre;
                Transform body = missile.transform;
                Vector3 flat = Vector3.ProjectOnPlane(Phase == KestrelPhase.Station ? -body.right : body.forward, Vector3.up).normalized;
                return missile.GlobalPosition() + flat * KestrelProfile.OrbitRadius - Vector3.up * KestrelProfile.OrbitHeight;
            }
        }

        public static KestrelDrone Attach(Missile missile)
        {
            if (missile == null || missile.definition == null || VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Scout) return null;
            var old = missile.GetComponent<KestrelDrone>();
            if (old != null) return old;
            var drone = missile.gameObject.AddComponent<KestrelDrone>();
            drone.missile = missile;
            KestrelVisuals.Attach(missile, drone);
            return drone;
        }

        public void Configure(Unit requested, GlobalPosition launch, Vector3 bearing)
        {
            if (!missile.IsServer || configured) return;
            configured = true;
            lastOrder = DroneOrders.StrikeTarget(missile.owner);
            objectiveUnit = GroundHostile(lastOrder) ? lastOrder : GroundHostile(requested) ? requested : null;

            if (LandingZones.TryGet(missile.owner, out GlobalPosition zone))
            {
                objectiveUnit = null;
                objective = zone;
                zoneLocked = true;
            }
            else if (objectiveUnit != null) objective = objectiveUnit.GlobalPosition();
            else
            {
                missile.UpdateRadarAlt();
                objective = launch + SentinelProfile.ParkOffset(Vector3.zero, false, bearing);
                objective.y = launch.y - missile.radarAlt;
            }
            centre = objective;

            missile.SetTarget(null);
            missile.onDisableUnit += Unmark;
            VanguardStats.Bump("kestrel.launch");
        }

        public void TickHost()
        {
            if (!configured || !missile.IsServer || missile.disabled) return;
            if (Time.time >= nextPlan) { nextPlan = Time.time + PlanSeconds; Plan(missile.timeSinceSpawn); if (missile.disabled) return; }
            if (Phase == KestrelPhase.Station && Time.time >= nextSense) { nextSense = Time.time + KestrelProfile.SpotInterval; Sense(); }
            if (Time.time >= nextSnapshot) { nextSnapshot = Time.time + PlanSeconds; Publish(); }
        }

        public void TickPiloted()
        {
            if (missile.timeSinceSpawn >= KestrelProfile.HardCap) Remove();
        }

        private void Plan(float age)
        {
            GlobalPosition here = missile.GlobalPosition();
            missile.UpdateRadarAlt();
            if (GlaiveProfile.Crashing(missile.radarAlt, age)) { VanguardStats.Bump("kestrel.lost"); Remove(); return; }
            Designate();
            if (GroundHostile(objectiveUnit) && missile.NetworkHQ.TryGetKnownPosition(objectiveUnit, out GlobalPosition seen)) objective = seen;
            Vector3 toObjective = objective - here; toObjective.y = 0f;
            float flat = toObjective.magnitude;
            float onStation = Phase == KestrelPhase.Station ? Time.time - enteredOrbit : 0f;
            KestrelPhase next = KestrelProfile.Next(Phase, KestrelProfile.Capture(flat, missile.radarAlt, age, missile.speed), onStation, age);
            if (next != Phase) Enter(next);
            StationLeft = KestrelProfile.StationLeft(Phase, onStation, age);
            if (Phase == KestrelPhase.Depart && Time.time - departedAt > KestrelProfile.DepartSeconds) { Remove(); return; }
            if (Phase == KestrelPhase.Station) centre += GlaiveProfile.SlideStep(objective - centre, PlanSeconds);
            else if (Phase == KestrelPhase.Transit) centre = objective;

            Vector3 nose = missile.transform.forward; nose.y = 0f;
            nose = nose.sqrMagnitude > .01f ? nose.normalized : Vector3.forward;

            bool coast = Phase == KestrelPhase.Depart || age < KestrelProfile.ClearSeconds;
            Vector3 step = coast ? nose * GlaiveProfile.Lookahead
                : Phase == KestrelPhase.Station ? KestrelProfile.OrbitOffset(here - centre, nose)
                : flat > 1f ? toObjective * (GlaiveProfile.Lookahead / flat) : nose * GlaiveProfile.Lookahead;
            GlobalPosition waypoint = here + step;
            waypoint.y = coast ? here.y : KestrelProfile.AimHeight(centre.y, here.y - missile.radarAlt, here.y);
            missile.SetThrottle(age < KestrelProfile.ClearSeconds ? 0f : KestrelProfile.Throttle(missile.speed));
            missile.SetAimpoint(waypoint, Vector3.zero);
        }

        private void Enter(KestrelPhase next)
        {
            Phase = next;
            nextSnapshot = 0f;
            if (next == KestrelPhase.Station) { enteredOrbit = Time.time; VanguardStats.Bump("kestrel.orbit"); return; }
            departedAt = Time.time; Spotted = 0;
            Release();
            VanguardStats.Bump("kestrel.depart");
        }

        private void Designate()
        {
            if (zoneLocked) return;
            Unit order = DroneOrders.StrikeTarget(missile.owner);
            if (order == lastOrder) return;
            lastOrder = order;
            if (order == objectiveUnit || !GroundHostile(order)) return;
            objectiveUnit = order;
            objective = order.GlobalPosition();
            Release();
        }

        private bool Hostile(Unit unit) => unit != null && unit.definition != null && !unit.disabled &&
            missile.NetworkHQ != null && unit.NetworkHQ != null && unit.NetworkHQ != missile.NetworkHQ;
        private bool GroundHostile(Unit unit) => Hostile(unit) && !(unit is Aircraft) && !(unit is Missile);

        private void Sense()
        {
            FactionHQ hq = missile.NetworkHQ;
            if (hq == null) return;
            Vector3 eye = missile.transform.position;
            List<Unit> all = UnitRegistry.allUnits;
            candidates.Clear(); ranges.Clear();
            int sent = 0, scanned = 0;
            for (; scanned < all.Count && sent < KestrelProfile.SpotCap; scanned++)
            {
                Unit unit = all[(cursor + scanned) % all.Count];
                if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
                Vector3 offset = unit.GlobalPosition() - centre;
                float range = new Vector2(offset.x, offset.z).magnitude;
                if (!KestrelProfile.MaySpot(range, unit is GroundVehicle, unit is Ship) || !unit.LineOfSight(eye, 1000f)) continue;
                hq.RpcUpdateTrackingInfo(unit.persistentID);
                sent++;
                if (known.Add(unit.persistentID.Id)) VanguardStats.Bump("kestrel.spot");
                if (unit is GroundVehicle) { candidates.Add(unit); ranges.Add(range); }
            }
            cursor = all.Count > 0 ? (cursor + scanned) % all.Count : 0;
            Spotted = sent;

            Unit pick;
            if (GroundHostile(objectiveUnit)) pick = objectiveUnit.LineOfSight(eye, 1000f) ? objectiveUnit : null;
            else
            {
                int nearest = KestrelProfile.LasePick(candidates.IndexOf(Lased), ranges);
                pick = nearest < 0 ? null : candidates[nearest];
            }
            if (held && ReferenceEquals(pick, Lased)) return;
            Release();
            if (pick == null) return;

            markedBy = hq;
            hq.UpdateLasedState(pick, true);
            Lased = pick; held = true;
            pick.onDisableUnit += Unmark;
            VanguardStats.Bump("kestrel.lase");
        }

        private void Unmark(Unit _) => Release();

        private void Release()
        {
            if (!held) return;
            held = false;
            Unit unit = Lased; Lased = null;
            unit.onDisableUnit -= Unmark;
            if (markedBy != null) markedBy.UpdateLasedState(unit, false);
            VanguardStats.Bump("kestrel.release");
        }

        private void Remove()
        {
            Release();
            VanguardFlight.RemoveQuietly(missile);
        }

        private void Publish() => NetFeed.Broadcast(new KestrelState
        {
            Protocol = KestrelNet.ProtocolVersion, MissileId = missile.persistentID.Id, Phase = (byte)Phase,
            StationLeft = (uint)Mathf.CeilToInt(StationLeft), Spotted = (byte)Spotted,
            LasedId = Lased != null ? Lased.persistentID.Id : 0u,
        });

        public void Receive(KestrelState state)
        {
            if (missile.IsServer || state.Phase > (byte)KestrelPhase.Depart) return;
            Phase = (KestrelPhase)state.Phase;
            StationLeft = Mathf.Min(state.StationLeft, KestrelProfile.StationSeconds);
            Spotted = Mathf.Min(state.Spotted, KestrelProfile.SpotCap);
            Lased = state.LasedId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = state.LasedId }, out Unit unit) ? unit : null;
        }

        private void Update()
        {
            if (missile == null || missile.disabled || Time.unscaledTime < nextHud) return;
            nextHud = Time.unscaledTime + HudSeconds;
            if (missile.persistentID.Id == 0 || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || missile.owner != me) return;
            if (hudDetail == null || hudSpotted != Spotted || !ReferenceEquals(hudLased, Lased))
            {
                hudSpotted = Spotted; hudLased = Lased;
                hudDetail = KestrelProfile.HudDetail(Spotted, Lased != null && Lased.definition != null ? Lased.definition.unitName : null);
            }
            KestrelHud.Show(hudKey ??= missile.persistentID.Id.ToString(), Phase, StationLeft, hudDetail);
        }

        private void OnDestroy() => Release();
    }
}
