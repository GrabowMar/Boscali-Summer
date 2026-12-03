using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class AegisCountermeasure : Countermeasure, ICountermeasureCapacity
    {
        private readonly List<MountedMissile> cells = new List<MountedMissile>();
        private Hardpoint mount;
        private bool rearmPending;

        public int MaxAmmo { get; private set; }
        public int PodIndex { get; internal set; }

        internal static bool HasNativeRail => AccessTools.Field(typeof(MountedMissile), "fired")?.FieldType == typeof(bool) &&
            AccessTools.Field(typeof(MountedMissile), "railDirection")?.FieldType == typeof(MountedMissile.RailDirection) &&
            AccessTools.Field(typeof(MountedMissile), "railVector")?.FieldType == typeof(Vector3) &&
            AccessTools.Method(typeof(MountedMissile), "RemoveFromHardpoint") != null &&
            AccessTools.Method(typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) })?.ReturnType == typeof(UniTask);

        internal void AddCell(MountedMissile cell, Aircraft carrier, Hardpoint hardpoint)
        {
            if (cell == null) return;
            if (!cells.Contains(cell)) cells.Add(cell);
            if (aircraft != null || carrier == null) return;

            mount = hardpoint;
            if (mount.part != null) mount.part.onPartDetached += OnHardpointDetached;
            displayName = AegisIntercept.DisplayName;
            displayImage = cell.info != null ? cell.info.weaponIcon : null;
            ammo = MaxAmmo = GetComponentsInChildren<MountedMissile>(true).Length;
            AegisDoors.AttachPod(transform);
            AegisDoors.ShowAmmo(transform, ammo);
            AegisTrigger.RegisterPod(carrier, this);
            AttachToUnit(carrier);
        }

        public override void Fire() => AegisTrigger.Fire(aircraft);

        public override void UpdateHUD()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && aircraft != null && hud.aircraft == aircraft &&
                AircraftReadout.ActiveCountermeasure(aircraft) is AegisCountermeasure)
                hud.DisplayCountermeasures(displayName, displayImage, AegisTrigger.TotalAmmo(aircraft));
        }

        public override void Rearm(Aircraft carrier, Unit rearmer)
        {
            rearmPending = false;
            bool rearmed = false;
            foreach (MountedMissile cell in cells)
            {
                if (cell == null || cell.ammo > 0 || !cell.IsAttached()) continue;

                if (cell.gameObject.activeSelf)
                {
                    rearmPending = true;
                    continue;
                }
                cell.Rearm(1, null);
                rearmed = true;
            }
            RecountAmmo();
            if (rearmed && rearmer != null && GameManager.IsLocalAircraft(carrier) && SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("AEGIS rearmed by " + rearmer.unitName, 5f);
        }

        private void RecountAmmo()
        {
            ammo = 0;
            foreach (MountedMissile cell in cells)
                if (cell != null) ammo += cell.ammo;
            AegisDoors.ShowAmmo(transform, ammo);
        }

        internal int ReadyCell()
        {
            for (int i = 0; i < cells.Count; i++)
            {
                MountedMissile cell = cells[i];
                if (cell != null && cell.ammo > 0 && cell.IsAttached()) return i;
            }
            return -1;
        }

        internal bool LaunchCell(int cellIndex, Missile threat)
        {
            if (cellIndex < 0 || cellIndex >= cells.Count) return false;
            MountedMissile cell = cells[cellIndex];
            if (cell == null || cell.ammo <= 0 || !cell.IsAttached()) return false;

            cell.railVector = cell.railDirection switch
            {
                MountedMissile.RailDirection.Forward => Vector3.forward,
                MountedMissile.RailDirection.Backward => Vector3.back,
                MountedMissile.RailDirection.Up => Vector3.up,
                MountedMissile.RailDirection.Left => Vector3.left,
                MountedMissile.RailDirection.Right => Vector3.right,
                _ => Vector3.down,
            };
            Spend(cell);
            if (mount.bayDoors != null) mount.SpringOpenBayDoors();
            AegisDoors.Open(cell);
            Release(cell, threat).Forget();
            return true;
        }

        private void Spend(MountedMissile cell)
        {
            cell.RemoveFromHardpoint();
            cell.fired = true;
            cell.ammo = 0;
            RecountAmmo();
        }

        private async UniTask Release(MountedMissile cell, Missile threat)
        {
            await cell.RailLaunch(aircraft, threat);
            if (this != null && aircraft != null && rearmPending)
            {
                Rearm(aircraft, null);
                RefreshSelectedHud();
            }
        }

        internal void RefreshSelectedHud()
        {
            if (aircraft != null && GameManager.IsLocalAircraft(aircraft) &&
                AircraftReadout.ActiveCountermeasure(aircraft) is AegisCountermeasure)
                aircraft.countermeasureManager.UpdateHUD();
        }

        private void OnHardpointDetached(UnitPart part) => Destroy(this);

        public override void OnDestroy()
        {
            if (mount?.part != null) mount.part.onPartDetached -= OnHardpointDetached;
            if (aircraft != null) AegisTrigger.UnregisterPod(aircraft, this);
            base.OnDestroy();
        }
    }

    internal static class AegisTrigger
    {
        private sealed class DeployState
        {
            public readonly List<AegisCountermeasure> Pods = new List<AegisCountermeasure>();
            public int LastFrame = -1;
            public float LastSeen = -1f;
            public AegisCountermeasure LastPod;
            public float NextFire, NextScan;
            public float NextNotice;
        }

        private static readonly Dictionary<Aircraft, DeployState> States = new Dictionary<Aircraft, DeployState>();
        private static readonly List<Aircraft> DeadAircraft = new List<Aircraft>();
        private static readonly List<Missile> CandidateMissiles = new List<Missile>();
        private static AegisThreat[] candidateBuf = new AegisThreat[32];

        public static bool IsAegis(WeaponInfo info) =>
            info != null && info.name.StartsWith(VanguardKeys.AegisInfo, StringComparison.Ordinal);

        public static void Clear()
        {
            States.Clear();
            CandidateMissiles.Clear();
        }

        internal static void RegisterPod(Aircraft aircraft, AegisCountermeasure pod)
        {
            if (aircraft == null || pod == null) return;
            PruneDead();
            if (!States.TryGetValue(aircraft, out DeployState state))
                States[aircraft] = state = new DeployState();
            pod.PodIndex = state.Pods.Count;
            state.Pods.Add(pod);
        }

        internal static void UnregisterPod(Aircraft aircraft, AegisCountermeasure pod)
        {
            if (aircraft == null || !States.TryGetValue(aircraft, out DeployState state)) return;
            state.Pods.Remove(pod);
            for (int i = 0; i < state.Pods.Count; i++)
                if (state.Pods[i] != null) state.Pods[i].PodIndex = i;
            if (state.Pods.Count == 0) States.Remove(aircraft);
        }

        internal static bool HasPods(Aircraft aircraft) =>
            aircraft != null && States.ContainsKey(aircraft);

        internal static int TotalAmmo(Aircraft aircraft)
        {
            if (aircraft == null || !States.TryGetValue(aircraft, out DeployState state)) return 0;
            int sum = 0;
            foreach (AegisCountermeasure pod in state.Pods)
                if (pod != null) sum += pod.ammo;
            return sum;
        }

        internal static void MirrorLaunch(Aircraft aircraft, byte podIndex, byte cellIndex, byte reportedAmmo)
        {
            if (aircraft == null || aircraft.IsServer || !States.TryGetValue(aircraft, out DeployState state) ||
                podIndex >= state.Pods.Count) return;
            AegisCountermeasure pod = state.Pods[podIndex];
            if (pod == null || !pod.LaunchCell(cellIndex, null)) return;
            pod.ammo = Mathf.Clamp(reportedAmmo, 0, pod.MaxAmmo);
            AegisDoors.ShowAmmo(pod.transform, pod.ammo);
            pod.RefreshSelectedHud();
        }

        internal static void Fire(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled || !aircraft.IsServer ||
                !States.TryGetValue(aircraft, out DeployState state) || Time.frameCount == state.LastFrame) return;
            float now = Time.timeSinceLevelLoad;
            bool held = AegisIntercept.IsHeld(now, state.LastSeen);
            state.LastFrame = Time.frameCount;
            state.LastSeen = now;
            if (now < state.NextFire || (held && now < state.NextScan)) return;

            AegisCountermeasure pod = null;
            int cellIndex = -1;
            int after = state.Pods.IndexOf(state.LastPod) + 1;
            for (int i = 0; i < state.Pods.Count; i++)
            {
                AegisCountermeasure candidate = state.Pods[(after + i) % state.Pods.Count];
                if (candidate != null && (cellIndex = candidate.ReadyCell()) >= 0)
                {
                    pod = candidate;
                    break;
                }
            }
            if (pod == null)
            {
                Notice(aircraft, state, AegisCue.Empty, now, held);
                return;
            }

            Missile threat = FindClosestThreat(aircraft, allowEngagedFallback: !held);
            if (threat == null)
            {
                state.NextScan = now + 0.1f;
                Notice(aircraft, state, AegisCue.NoThreat, now, held);
                return;
            }

            if (!pod.LaunchCell(cellIndex, threat)) return;
            state.LastPod = pod;
            state.NextFire = now + AegisIntercept.FireCooldown;
            pod.RefreshSelectedHud();
            float range = FastMath.Distance(threat.GlobalPosition(), aircraft.GlobalPosition());
            AegisNet.RaiseLaunch(aircraft, (byte)pod.PodIndex, (byte)cellIndex, (byte)Mathf.Clamp(pod.ammo, 0, byte.MaxValue), range);
        }

        private static void Notice(Aircraft aircraft, DeployState state, AegisCue cue, float now, bool held)
        {
            if (held || now < state.NextNotice) return;
            state.NextNotice = now + AegisIntercept.NoticeCooldown;
            AegisNet.Raise(aircraft, cue);
        }

        private static Missile FindClosestThreat(Aircraft aircraft, bool allowEngagedFallback)
        {
            CandidateMissiles.Clear();
            GlobalPosition hostPos = aircraft.GlobalPosition();
            Vector3 hostVel = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
            List<Unit> units = UnitRegistry.allUnits;
            int count = 0;

            for (int i = 0; i < units.Count; i++)
            {
                if (!(units[i] is Missile m) || m == null || m.disabled || m.owner == aircraft) continue;
                if (m.definition != null && VanguardKeys.RoleOf(m.definition.jsonKey) == VanguardRole.Interceptor) continue;

                if (count >= candidateBuf.Length) Array.Resize(ref candidateBuf, candidateBuf.Length * 2);
                Vector3 mVel = m.rb != null ? m.rb.velocity : Vector3.zero;
                candidateBuf[count] = new AegisThreat
                {
                    RelativePosition = m.GlobalPosition() - hostPos,
                    RelativeVelocity = mVel - hostVel,
                    MissileVelocity = mVel,
                    TrackingHost = m.targetID == aircraft.persistentID,
                    EnemyFaction = m.NetworkHQ != aircraft.NetworkHQ,
                    AlreadyEngaged = VanguardRegistry.IsAegisTargeting(aircraft, m),
                };
                CandidateMissiles.Add(m);
                count++;
            }

            int pick = AegisIntercept.PickClosest(candidateBuf, count, allowEngagedFallback);
            return pick >= 0 ? CandidateMissiles[pick] : null;
        }

        private static void PruneDead()
        {
            foreach (Aircraft a in States.Keys)
                if (a == null) DeadAircraft.Add(a);
            foreach (Aircraft a in DeadAircraft) States.Remove(a);
            DeadAircraft.Clear();
        }
    }

    internal sealed partial class VanguardFlight
    {
        private bool snap;

        private void InitAegis()
        {
            snap = target is Aircraft;
            if (!missile.IsServer) return;
            if (snap && !SnapInEnvelope())
            {
                snap = false;
            }
            if (snap)
            {
                return;
            }
            Vector3 up = launcher != null ? launcher.transform.up : Vector3.up;
            Vector3 reference = launcher != null ? launcher.transform.forward : Vector3.forward;
            missile.rb.rotation = Quaternion.LookRotation(up, reference);
            missile.rb.angularVelocity = Vector3.zero;
        }

        private float AegisLifetime() => snap ? AegisSnap.Lifetime : AegisIntercept.DefenceLifetime;

        private bool SnapInEnvelope()
        {
            if (launcher == null || target == null) return false;
            Vector3 to = target.GlobalPosition() - launcher.GlobalPosition();
            return AegisSnap.ServerAccepts(to.magnitude, Vector3.Angle(launcher.transform.forward, to));
        }

        private void PlanIntercept(GlobalPosition pos)
        {
            if (target == null || target.disabled)
            {
                Detonate();
                return;
            }
            GlobalPosition tPos = target.GlobalPosition();
            Vector3 tVel = target.rb != null ? target.rb.velocity : Vector3.zero;
            Vector3 rel = tPos - pos;
            float closing = Mathf.Max(100f, -Vector3.Dot(tVel - missile.rb.velocity, rel.normalized));
            float tgo = Mathf.Clamp(rel.magnitude / closing, 0f, 4f);
            missile.SetAimpoint(tPos + tVel * tgo, tVel);
        }

        private void SlewDuringDrop()
        {
            if (target == null || target.disabled) return;
            Rigidbody rb = missile.rb;
            Vector3 tVel = target.rb != null ? target.rb.velocity : Vector3.zero;
            Vector3 to = target.GlobalPosition() + tVel * 0.5f - missile.GlobalPosition();
            if (to.sqrMagnitude < 1f) return;
            Quaternion want = Quaternion.LookRotation(to.normalized, Vector3.up);
            rb.angularVelocity = Vector3.zero;
            rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, want, DropSlewDegPerSec * Time.fixedDeltaTime));
        }

        private void CheckIntercept()
        {
            if (target == null || target.disabled) return;
            Vector3 relative = target.GlobalPosition() - missile.GlobalPosition();
            if (missile.IsServer && missile.timeSinceSpawn >= AegisEnvelope.ArmSeconds && hasInterceptSample)
            {
                Vector3 closing = (target.rb != null ? target.rb.velocity : Vector3.zero) - missile.rb.velocity;
                if (target is Missile threat && AegisEnvelope.Contact(previousInterceptRelative, relative, AegisEnvelope.ProximityRadius))
                {
                    float damage = Mathf.Max(AegisSnap.Damage(missile.pierceDamage, closing.magnitude, 1f), AegisIntercept.MinKillDamage);
                    threat.TakeDamage(damage, 0f, 1f, 0f, 0f, Dealer());
                    AegisNet.Raise(launcher, AegisCue.Destroyed);
                    Detonate();
                    return;
                }
                if (snap && AegisSnap.Contact(previousInterceptRelative, relative, closing, Time.fixedDeltaTime,
                        AegisSnap.ContactRadius(target.maxRadius)))
                {
                    SnapHit(closing.magnitude);
                    return;
                }
            }
            previousInterceptRelative = relative;
            hasInterceptSample = true;
        }

        private void SnapHit(float closing)
        {
            UnitPart struck = null;
            float best = float.MaxValue;
            Vector3 at = missile.transform.position;
            foreach (UnitPart part in target.partLookup)
            {
                if (part == null || part.IsDetached()) continue;
                float d = (part.transform.position - at).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    struck = part;
                }
            }
            if (struck != null) struck.TakeDamage(AegisSnap.Damage(missile.pierceDamage, closing, AegisSnap.DamageScale), 0f, 1f, 0f, 0f, Dealer());
            AegisNet.Raise(launcher, AegisCue.SnapHit);
            Detonate();
        }

        private PersistentID Dealer() => launcher != null ? launcher.persistentID : missile.persistentID;
    }
}
