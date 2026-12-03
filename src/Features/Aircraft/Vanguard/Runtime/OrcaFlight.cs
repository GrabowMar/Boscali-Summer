using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private bool orcaArmed;
        private bool sleeper;
        private bool asleep;
        private GlobalPosition orcaAim;
        private float restDepth = OrcaSleeper.SleepDepth;
        private float runDepth = WaterRun.Depth;
        private float sleptAge = -1f;
        private float nextScan;

        private float OrcaLifetime() => sleptAge < 0f ? 400f : sleptAge + OrcaSleeper.SleepSeconds + 120f;

        private void PlanTorpedo(GlobalPosition pos)
        {
            if (!orcaArmed) ArmOrca();
            if (underwater)
            {
                if (asleep) PlanSleep(pos);
                else PlanSwim(pos);
                return;
            }
            if (!sleeper && !HostileHull(target)) Retask(orcaAim);
            Vector3 tVel = Vector3.zero;
            GlobalPosition aim = sleeper ? orcaAim : TargetPosition(out tVel);
            if (!sleeper) orcaAim = aim;
            Vector3 to = aim - pos;
            float flat = new Vector2(to.x, to.z).magnitude;
            GlobalPosition point;
            if (sleeper)
            {
                point = aim;
                point.y = flat > OrcaSleeper.DiveRange ? Mathf.Clamp(flat * 0.05f, 30f, 2000f) : -20f;
            }
            else if (flat > WaterRun.EntryRange)
            {
                point = aim + tVel * (flat / 250f);
                point.y = Mathf.Clamp(flat * 0.05f, 30f, 2000f);
            }
            else
            {
                Vector3 dir = flat > 1f ? new Vector3(to.x, 0f, to.z) / flat : missile.transform.forward;
                point = pos + dir * 300f;
                point.y = -20f;
            }
            missile.SetAimpoint(point, tVel);
        }

        private void ArmOrca()
        {
            orcaArmed = true;
            if (HostileHull(target)) return;
            if (LandingZones.TryGet(launcher, out GlobalPosition mark) && mark.y <= 0.5f)
            {
                Vector3 offset = mark - launchPos;
                offset.y = 0f;
                if (offset.sqrMagnitude <= 12000f * 12000f)
                {
                    sleeper = true;
                    orcaAim = mark;
                    target = null;
                    missile.SetTarget(null);
                    return;
                }
            }
            GlobalPosition aim = target != null && !target.disabled
                ? TargetPosition(out _)
                : launchPos + bearing * OrcaSleeper.DropRange(launchPos.y);
            Retask(aim);
        }

        private void Retask(GlobalPosition aim)
        {
            Ship hull = NearestHostileShip(aim, OrcaSleeper.AttackRadius);
            sleeper = hull == null;
            orcaAim = aim;
            target = hull;
            missile.SetTarget(hull);
        }

        private Ship NearestHostileShip(GlobalPosition at, float radius, Vector3 heading = default)
        {
            FactionHQ own = missile.NetworkHQ;
            if (own == null) return null;
            Ship best = null;
            float bestSq = radius * radius;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == own) continue;
                foreach (PersistentID id in hq.factionUnits)
                {
                    if (!UnitRegistry.TryGetUnit(id, out Unit unit) || !(unit is Ship ship) || !HostileHull(ship)) continue;
                    Vector3 off = ship.GlobalPosition() - at;
                    off.y = 0f;
                    float sq = off.sqrMagnitude;
                    if (sq > bestSq || OutsideCloseTurn(heading, off)) continue;
                    bestSq = sq;
                    best = ship;
                }
            }
            return best;
        }

        private bool HostileHull(Unit unit) => unit is Ship ship && ship != null && !ship.disabled && missile.NetworkHQ != null &&
            ship.NetworkHQ != null && ship.NetworkHQ != missile.NetworkHQ;

        private static bool OutsideCloseTurn(Vector3 heading, Vector3 to) =>
            heading != Vector3.zero && to.sqrMagnitude < 600f * 600f && Vector3.Angle(heading, to) > 75f;

        private void Sleep()
        {
            bool first = sleptAge < 0f;
            if (first) sleptAge = missile.timeSinceSpawn;
            asleep = true;
            target = null;
            missile.SetTarget(null);
            missile.SetThrottle(0f);
            lostFor = 0f;
            searchFor = -1f;
            nextScan = 0f;
            Vector3 here = missile.transform.position;
            restDepth = Physics.Raycast(here + Vector3.up * 5f, Vector3.down, out RaycastHit floor, 200f, (int)PhysicsLayers.StaticsMask)
                ? OrcaSleeper.RestDepth(floor.point.GlobalY())
                : OrcaSleeper.SleepDepth;
            float km = launcher != null && !launcher.disabled ? FastMath.Distance(launcher.GlobalPosition(), missile.GlobalPosition()) / 1000f : 0f;
            OrcaNet.Report(launcher, OrcaCall.Set, null, km);
        }

        private void PlanSleep(GlobalPosition pos)
        {
            float age = missile.timeSinceSpawn;
            if (age < nextScan) return;
            nextScan = age + OrcaSleeper.ScanInterval;
            if (OrcaSleeper.Expired(age - sleptAge))
            {
                ScuttleOrca();
                return;
            }
            Ship hull = NearestHostileShip(pos, OrcaSleeper.WakeRange);
            if (hull == null) return;
            asleep = false;
            target = hull;
            missile.SetTarget(hull);
            missile.SetThrottle(1f);
            Vector3 to = hull.GlobalPosition() - pos;
            to.y = 0f;
            if (to.sqrMagnitude > 1f) swimHeading = to.normalized;
            OrcaNet.Report(launcher, OrcaCall.Awake, hull, 0f);
        }

        private void PlanSwim(GlobalPosition pos)
        {
            Vector3 here = missile.transform.position;
            runDepth = Physics.Raycast(here + Vector3.up * 5f, Vector3.down, out RaycastHit floor, 60f, (int)PhysicsLayers.StaticsMask)
                ? WaterRun.RunDepth(floor.point.GlobalY())
                : WaterRun.Depth;
            bool tracking = HostileHull(target);
            Vector3 to = tracking ? target.GlobalPosition() - pos : Vector3.zero;
            Vector3 flatTo = new Vector3(to.x, 0f, to.z);
            if (tracking && OutsideCloseTurn(swimHeading, flatTo)) tracking = false;
            if (tracking)
            {
                lostFor = 0f;
                searchFor = -1f;
                Vector3 lead = flatTo.magnitude > WaterRun.StopLeadRange && target.rb != null
                    ? flatTo + new Vector3(target.rb.velocity.x, 0f, target.rb.velocity.z) * (flatTo.magnitude / WaterRun.Speed)
                    : flatTo;
                swimHeading = lead.normalized;
                return;
            }
            lostFor += PlanInterval;
            if (lostFor < WaterRun.LostLimit) return;
            float age = missile.timeSinceSpawn;
            if (age >= nextScan)
            {
                nextScan = age + OrcaSleeper.ScanInterval;
                Ship replacement = NearestHostileShip(pos, OrcaSleeper.WakeRange, swimHeading);
                if (replacement != null && replacement != target)
                {
                    target = replacement;
                    missile.SetTarget(replacement);
                    return;
                }
            }
            searchFor = searchFor < 0f ? 0f : searchFor + PlanInterval;
            if (searchFor > WaterRun.SearchTime)
            {
                if (sleptAge < 0f || !OrcaSleeper.Expired(age - sleptAge)) Sleep();
                else ScuttleOrca();
                return;
            }
            swimHeading = Quaternion.Euler(0f, WaterRun.SnakeYaw(searchFor, seed) * PlanInterval, 0f) * swimHeading;
        }

        public bool SwimTick()
        {
            if (missile.disabled) return false;
            float y = missile.GlobalPosition().y;
            Rigidbody rb = missile.rb;
            float dt = Time.fixedDeltaTime;
            if (!underwater)
            {
                if (y > 0f) return false;
                underwater = true;
                Vector3 v0 = new Vector3(rb.velocity.x, 0f, rb.velocity.z);
                swimHeading = v0.sqrMagnitude > 1f ? v0.normalized : missile.transform.forward;
                if (sleeper || !WaterRun.Accepts(HostileHull(target))) Sleep();
                else OrcaNet.Report(launcher, OrcaCall.Running, target, 0f);
            }
            if (asleep)
            {
                Vector3 hold = OrcaSleeper.Settle(new Vector3(rb.velocity.x, 0f, rb.velocity.z), dt);
                hold.y = rb.velocity.y + (WaterRun.VerticalAccel(y, rb.velocity.y, restDepth) - Physics.gravity.y) * dt;
                rb.velocity = hold;
                rb.angularVelocity = Vector3.zero;
                rb.MoveRotation(Quaternion.LookRotation(swimHeading));
                return true;
            }
            Vector3 here = missile.transform.position;
            if (HostileHull(target) && target is Ship keel)
            {
                Vector3 off = target.GlobalPosition() - missile.GlobalPosition();
                if (WaterRun.UnderKeel(new Vector2(off.x, off.z).magnitude, keel.maxRadius))
                {
                    Hit(keel);
                    missile.Detonate(Vector3.up, true, false);
                    return true;
                }
            }
            if (Physics.Linecast(here, here + 1.1f * dt * rb.velocity, out RaycastHit hit,
                (int)PhysicsLayers.ShipsMask | (int)PhysicsLayers.StaticsMask))
            {
                bool hull = ((1 << hit.collider.gameObject.layer) & (int)PhysicsLayers.ShipsMask) != 0;
                if (hull) Hit(hit.collider.GetComponentInParent<Ship>());
                missile.Detonate(hit.normal, hull, !hull);
                return true;
            }
            Vector3 v = swimHeading * WaterRun.RunSpeed(new Vector2(rb.velocity.x, rb.velocity.z).magnitude, dt);

            v.y = rb.velocity.y + (WaterRun.VerticalAccel(y, rb.velocity.y, runDepth) - Physics.gravity.y) * dt;
            rb.velocity = v;
            rb.angularVelocity = Vector3.zero;
            rb.MoveRotation(Quaternion.LookRotation(new Vector3(v.x, v.y * 0.2f, v.z)));
            return true;
        }

        private void Hit(Ship ship)
        {
            OrcaNet.Report(launcher, OrcaCall.Hit, ship != null ? ship : target, 0f);
        }

        private void ScuttleOrca()
        {
            OrcaNet.Report(launcher, OrcaCall.Expired, null, 0f);
            RemoveQuietly(missile);
        }
    }
}
