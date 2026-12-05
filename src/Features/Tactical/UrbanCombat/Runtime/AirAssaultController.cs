using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.UrbanCombat.Configuration;
using BoscaliSummer.Features.UrbanCombat.Visuals;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    internal sealed class AirAssaultController : MonoBehaviour, ISceneService, IAirAssaultObservation
    {
        public static AirAssaultController Instance { get; private set; }
        public bool Available => true;
        public event Action<int, float, float, int> Landed;
        public bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ)
        {
            shellId = 0; roofX = roofZ = 0f;
            return Available && ZoneGarrisonManager.Instance != null &&
                ZoneGarrisonManager.Instance.TryMissionRooftop(x, z, out shellId, out roofX, out roofZ);
        }
        public bool IsRooftopAvailable(int shellId) => ZoneGarrisonManager.Instance != null &&
            ZoneGarrisonManager.Instance.IsMissionRooftopAvailable(shellId);

        private readonly Dictionary<int, float> nextDropTimes = new Dictionary<int, float>();
        private int pendingDrops;
        private int rappelWaves;
        private float localRopeEndAt;
        private bool localRopeExfil;
        private const int MaximumTrackedAircraft = 64;
        private const int MaximumPendingDrops = 16;
        private const int MaximumRappelWaves = 4;
        private const float MinFireInterval = 0.8f;
        private const float CargoDoorHoldSeconds = 10f;

        private const float ExfilRadius = 70f;
        private const float ExfilMaxSpeed = 8f;
        private const float MaxTetherHorizontalSq = 45f * 45f;
        private const float MaxTetherHeight = 135f;

        internal const string HaloMountKey = "AB_Paratroopers_x16";

        private const float HaloRampSeconds = 2.5f;

        private UrbanCombatSettings urban;

        internal void Configure(UrbanCombatSettings settings) => urban = settings;

        private void Awake() => Instance = this;

        private void OnDestroy() { if (Instance == this) Instance = null; }

        public void ResetForScene()
        {
            StopAllCoroutines();
            pendingDrops = 0;
            rappelWaves = 0;
            localRopeEndAt = 0f;
            localRopeExfil = false;
            nextDropTimes.Clear();
            AirAssaultVisuals.ResetForScene();
        }

        internal bool IsLocalRopeActive(out float remainingSeconds, out bool isExfil)
        {
            float now = Time.time;
            if (localRopeEndAt > now)
            {
                remainingSeconds = localRopeEndAt - now;
                isExfil = localRopeExfil;
                return true;
            }
            remainingSeconds = 0f;
            isExfil = false;
            return false;
        }

        public void DeployFromWeaponStation(Aircraft aircraft, MountedTroops mountedTroops, WeaponStation station, Unit target, GlobalPosition aimpoint)
        {
            if (aircraft == null) return;

            if (nextDropTimes.TryGetValue(aircraft.GetInstanceID(), out float readyAt) && Time.time < readyAt)
                return;

            AircraftDefinition def = aircraft.definition as AircraftDefinition;
            string name = def != null ? (def.unitName ?? def.jsonKey ?? "") : aircraft.name ?? "";

            if (mountedTroops == null)
                mountedTroops = aircraft.GetComponentInChildren<MountedTroops>();

            bool halo = IsHalo(mountedTroops);
            if (!halo && !IsIbis(name, def)) return;

            int needed = halo ? 1 : TroopDeploymentMath.DefaultSquadSize;
            if (station != null)
                foreach (Weapon weapon in station.Weapons)
                    if (weapon is MountedTroops troops && troops.IsAttached() && troops.ammo >= needed && IsHalo(troops) == halo)
                    {
                        mountedTroops = troops;
                        break;
                    }
            int aboard = mountedTroops != null ? Mathf.Max(0, mountedTroops.ammo) : 0;
            if (aboard < needed)
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "AIR ASSAULT UNAVAILABLE", "OUT OF INFANTRY — REARM AT AIRBASE");
                Plugin.Logger.LogInfo($"[Air Assault] Cannot deploy: {aboard} infantry remaining aboard {name}! Rearm at an airbase.");
                return;
            }

            if (halo)
                DeployHalo(aircraft, mountedTroops, station, aboard, target, aimpoint);
            else
                DeployFastRope(aircraft, mountedTroops, station);
        }

        private static bool IsHalo(MountedTroops troops) =>
            CargoStationRead.Mount(troops) is WeaponMount mount && mount.jsonKey == HaloMountKey;

        private void DeployHalo(Aircraft aircraft, MountedTroops troops, WeaponStation station, int aboard, Unit target, GlobalPosition aimpoint)
        {
            int dropCount = TroopDeploymentMath.ComputeDropSize(aboard, Mathf.Clamp(urban.TroopsPerDeploy.Value, 2, HaloGlidePlan.MaxJumpers));
            Vector3 velocity = aircraft.rb != null ? aircraft.rb.velocity : aircraft.transform.forward * 60f;

            Vector3 exit = ComputeCargoDropExitPosition(aircraft, dropCount) + velocity * HaloRampSeconds;

            bool onZone = LandingZones.TryGet(aircraft, out GlobalPosition zone);
            Vector3? aim = onZone ? zone.AsVector3() : HaloAim(aircraft, target, aimpoint);
            HaloGlidePlan plan = HaloGlidePlan.Build(exit.ToGlobalPosition().AsVector3(), velocity, aim, HaloGroundAt, dropCount);
            ConsumeTroops(aircraft, troops, station, dropCount);
            Throttle(aircraft, MinFireInterval);
            Vector3 landing = plan.StickLanding;
            Plugin.Logger.LogInfo($"[AIRBORNE] HALO stick of {dropCount} away from {aircraft.name}: " +
                (onZone ? "gliding onto the landing zone" : aim.HasValue ? "gliding onto the designated target" : "no designation, gliding down the heading") +
                $" ({(plan.LowDrop ? "low drop, canopies off the ramp" : "wingsuit glide")}), on the ground in {plan.TotalSeconds:0} s. {troops.ammo} aboard.");

            if (GameAccess.IsServer())
            {
                FactionHQ owner = aircraft.NetworkHQ;
                Airbase airbase = FindNearestAirbase(aircraft.transform.position, owner);
                var ground = new GlobalPosition(landing.x, landing.y, landing.z);

                Schedule(HaloRampSeconds + plan.FirstLandingSeconds, () => ResolveParadrop(ground, owner, airbase, dropCount, aircraft));
            }

            if (GameManager.IsHeadless) return;
            BeginCargoAccess(aircraft, ResolveCargoDoors(aircraft, troops));
            AirAssaultVisuals.SpawnHaloDrop(plan, HaloRampSeconds, aircraft);
        }

        private static Vector3? HaloAim(Aircraft aircraft, Unit target, GlobalPosition aimpoint)
        {
            if (target != null && !target.disabled)
                return target.GlobalPosition().AsVector3();

            Vector3 point = aimpoint.AsVector3();
            Vector3 self = aircraft.GlobalPosition().AsVector3();
            if (point.sqrMagnitude > 1f && new Vector2(point.x - self.x, point.z - self.z).sqrMagnitude > 200f * 200f)
                return point;
            return null;
        }

        internal static float HaloGroundAt(Vector3 global)
        {
            Vector3 local = new GlobalPosition(global.x, global.y, global.z).ToLocalPosition();
            float sea = new Vector3(local.x, Datum.LocalSeaY, local.z).ToGlobalPosition().AsVector3().y;
            var from = new Vector3(local.x, Datum.LocalSeaY + 9000f, local.z);
            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, 12000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                return Mathf.Max(sea, hit.point.ToGlobalPosition().AsVector3().y);
            return sea;
        }

        private void ResolveParadrop(GlobalPosition landing, FactionHQ owner, Airbase airbase, int troopCount, Aircraft launcher)
        {
            ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;
            if (owner == null || garrisons == null) return;

            Vector3 point = landing.ToLocalPosition();
            int minTier = troopCount >= 16 ? 4 : troopCount >= 8 ? 2 : 1;
            if (!Physics.Raycast(point + Vector3.up * 300f, Vector3.down, out RaycastHit hit, 6300f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                hit.point.y <= Datum.LocalSeaY + 0.5f)
            {
                if (garrisons.TryDeployEncampment(point, owner, airbase, troopCount, minTier))
                {
                    Landed?.Invoke(owner.GetInstanceID(), landing.x, landing.z, 0);
                    NotifyDropOutcome(launcher, HudTone.Info, "PARATROOPERS DOWN", "BEACHHEAD ESTABLISHED");
                    return;
                }
                Plugin.Logger.LogInfo($"[Paratroopers] Stick of {troopCount} came down at sea near ({point.x:0}, {point.z:0}); no position established.");
                NotifyDropOutcome(launcher, HudTone.Warning, "PARATROOPERS LOST", "WATER LANDING");
                return;
            }

            GameObject building = ResolveCivilianBuilding(hit.collider);
            int shellId = building != null ? building.GetInstanceID() : 0;
            Landed?.Invoke(owner.GetInstanceID(), landing.x, landing.z, shellId);

            if (garrisons.TryFindEnemyStrongpointNear(hit.point, 90f, owner, out GameObject enemyShell) &&
                garrisons.TryStartBreach(enemyShell, owner, airbase, troopCount))
            {
                NotifyDropOutcome(launcher, HudTone.Info, "PARATROOPERS DOWN", "ASSAULTING ENEMY STRONGPOINT");
                return;
            }

            if (building != null && garrisons.TryOccupyBuilding(building, owner))
            {
                bool second = troopCount >= 12 && garrisons.TryOccupyNearbyBuilding(hit.point, 80f, owner);
                Plugin.Logger.LogInfo($"[AIR ASSAULT] Paratrooper squad ({troopCount} troops) secured and fortified building: {building.name}!");
                NotifyDropOutcome(launcher, HudTone.Info, "PARATROOPERS DOWN", second ? "TWO ROOFTOPS FORTIFIED" : "ROOFTOP FORTIFIED");
                return;
            }

            if (garrisons.TryDeployEncampment(hit.point, owner, airbase, troopCount, minTier))
            {
                Plugin.Logger.LogInfo($"[AIR ASSAULT] Paratroopers ({troopCount} troops) established combat encampment at ({hit.point.x:0}, {hit.point.z:0})!");
                NotifyDropOutcome(launcher, HudTone.Info, "PARATROOPERS DOWN", "OUTPOST ESTABLISHED");
            }
            else
            {
                Plugin.Logger.LogInfo($"[AIR ASSAULT] Paratroopers ({troopCount} troops) landed at ({hit.point.x:0}, {hit.point.z:0}) but found no position to hold.");
                NotifyDropOutcome(launcher, HudTone.Caution, "PARATROOPERS DOWN", "NO POSITION AVAILABLE");
            }
        }

        private static void NotifyDropOutcome(Aircraft launcher, HudTone tone, string title, string detail)
        {
            if (Application.isBatchMode || launcher == null) return;
            if (!GameManager.GetLocalAircraft(out Aircraft me) || me != launcher || me.Player == null) return;
            if (ModuleServices.TryGet(out IHudBoard board)) board.Notice("urban.airborne", tone, title, detail);
            else if (SceneSingleton<AircraftActionsReport>.i != null) SceneSingleton<AircraftActionsReport>.i.ReportText(title + " — " + detail, 5f);
        }

        private void DeployFastRope(Aircraft aircraft, MountedTroops troops, WeaponStation station)
        {
            Vector3 origin = aircraft.transform.position;
            if (DeckBelow(aircraft, out Ship ship, out _))
            {
                TryShipBoarding(aircraft, ship);
                return;
            }
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, FastRopePlan.RappelMaxHeight + 400f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            {
                NotifyDropOutcome(aircraft, HudTone.Caution, "FAST-ROPE ABORTED", "NO SURFACE BELOW HELICOPTER");
                Plugin.Logger.LogInfo("[Air Assault] Aborted: No surface detected below helicopter.");
                return;
            }
            if (hit.point.y <= Datum.LocalSeaY + 1f)
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "FAST-ROPE ABORTED", "CANNOT ROPE OVER WATER");
                Plugin.Logger.LogInfo("[Air Assault] Aborted: Cannot rope down over open water.");
                return;
            }

            float height = origin.y - hit.point.y;
            RopeMode? mode = FastRopePlan.ModeFor(height);
            if (mode == null)
            {
                NotifyDropOutcome(aircraft, HudTone.Caution, "OUT OF ROPE RANGE",
                    $"ALT {height:0}M — NEED {FastRopePlan.MinHeight:0}-{FastRopePlan.RappelMaxHeight:0}M");
                Plugin.Logger.LogInfo($"[Air Assault] {height:0} m is out of rope range: fast-rope below {FastRopePlan.FastRopeMaxHeight:0} m, rappel below {FastRopePlan.RappelMaxHeight:0} m.");
                return;
            }

            GameObject shell = ResolveCivilianBuilding(hit.collider);
            int dropCount = TroopDeploymentMath.DefaultSquadSize;
            ConsumeTroops(aircraft, troops, station, dropCount);
            float descent = FastRopePlan.InsertionSeconds(mode.Value, height, dropCount);

            if (GameManager.GetLocalAircraft(out Aircraft me) && me == aircraft)
            {
                localRopeEndAt = Time.time + descent;
                localRopeExfil = false;
            }

            Throttle(aircraft, descent + 1f);
            HoverHold.Engage(aircraft, descent + 1f);
            string how = mode == RopeMode.FastRope ? "Fast-roping" : "Rappelling";
            Plugin.Logger.LogInfo($"[IBIS] {how} {dropCount} infantry {height:0} m down to ({hit.point.x:0}, {hit.point.z:0})" +
                (shell != null ? $" on {shell.name}" : "") + $"; off the ropes in {descent:0} s. {troops.ammo} infantry remaining aboard.");

            GlobalPosition landing = hit.point.ToGlobalPosition();
            if (GameAccess.IsServer())
            {
                FactionHQ owner = aircraft.NetworkHQ;
                Airbase airbase = FindNearestAirbase(origin, owner);
                int landingShellId = shell != null ? shell.GetInstanceID() : 0;
                Schedule(descent, () => ResolveFastRope(aircraft, owner, airbase, landing, shell, landingShellId));
            }

            if (GameManager.IsHeadless) return;
            BeginCargoAccess(aircraft, ResolveCargoDoors(aircraft, troops));
            AirAssaultVisuals.SpawnRopeInsertion(aircraft, mode.Value, height, hit.point, shell, dropCount);
        }

        private static bool DeckBelow(Aircraft aircraft, out Ship ship, out Vector3 deck)
        {
            ship = null;
            deck = default;
            RaycastHit[] hits = Physics.RaycastAll(aircraft.transform.position, Vector3.down, FastRopePlan.RappelMaxHeight + 10f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider.GetComponentInParent<Aircraft>() == aircraft) continue;
                ship = hit.collider.GetComponentInParent<Ship>();
                deck = hit.point;
                return ship != null;
            }
            return false;
        }

        private static bool TryShipBoarding(Aircraft aircraft, Ship ship)
        {
            NotifyDropOutcome(aircraft, HudTone.Caution, "SHIP BOARDING UNAVAILABLE", ship != null ? ship.name.ToUpperInvariant() : "");
            Plugin.Logger.LogInfo($"[Air Assault] Ship boarding ({ship.name}) is not available yet; the squad stays aboard {aircraft.name}.");
            return false;
        }

        private static MountedTroops Bench(Aircraft aircraft)
        {
            foreach (MountedTroops troops in aircraft.GetComponentsInChildren<MountedTroops>())
                if (troops.IsAttached() && !IsHalo(troops) && troops.ammo < TroopDeploymentMath.DefaultSquadSize) return troops;
            return null;
        }

        internal static bool IsIbisAircraft(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            AircraftDefinition def = aircraft.definition as AircraftDefinition;
            string name = def != null ? (def.unitName ?? def.jsonKey ?? "") : aircraft.name ?? "";
            return IsIbis(name, def);
        }

        public bool CanExfil(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled || aircraft.rb == null) return false;
            if (!IsIbisAircraft(aircraft) || aircraft.rb.velocity.magnitude >= ExfilMaxSpeed || Bench(aircraft) == null)
                return false;
            Vector3 origin = aircraft.transform.position;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, FastRopePlan.RappelMaxHeight + 10f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                return false;
            return FastRopePlan.ModeFor(origin.y - hit.point.y) != null;
        }

        public bool TryExfil(Aircraft aircraft, out Vector3 site, out int count, out float height)
        {
            site = default;
            count = 0;
            height = 0f;
            if (!GameAccess.IsServer() || !CanExfil(aircraft)) return false;
            Vector3 origin = aircraft.transform.position;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, FastRopePlan.RappelMaxHeight + 10f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                return false;
            FactionHQ owner = aircraft.NetworkHQ;
            MountedTroops bench = Bench(aircraft);
            int missing = bench != null ? TroopDeploymentMath.DefaultSquadSize - bench.ammo : 0;
            if (missing <= 0) return false;

            bool found = InfantryEncampmentBuilder.PeekExfilSite(hit.point, ExfilRadius, owner, missing, out Vector3 centre, out int troops);
            if (!found)
            {
                troops = TroopDeploymentMath.DefaultSquadSize;
                found = ZoneGarrisonManager.Instance != null && ZoneGarrisonManager.Instance.PeekAssaultSite(hit.point, ExfilRadius, owner, out centre);
            }
            if (!found)
            {
                NotifyDropOutcome(aircraft, HudTone.Caution, "NO EXFIL SQUAD BELOW", $"NONE WITHIN {ExfilRadius:0}M");
                Plugin.Logger.LogInfo($"[Air Assault] Exfil: no friendly squad position within {ExfilRadius:0} m below {aircraft.name}.");
                return false;
            }
            height = origin.y - hit.point.y;
            count = Mathf.Min(missing, Mathf.Max(1, troops));
            site = centre.ToGlobalPosition().AsVector3();
            Plugin.Logger.LogInfo($"[IBIS] Exfil: {count} infantry clipping onto the ropes of {aircraft.name}.");
            return true;
        }

        public void PlayExfil(Aircraft aircraft, Vector3 site, int count, float height)
        {
            MountedTroops bench = aircraft != null ? Bench(aircraft) : null;
            if (bench == null || count <= 0) return;
            float seconds = height / FastRopePlan.ReelSpeed + 25f;
            if (GameManager.GetLocalAircraft(out Aircraft me) && me == aircraft)
            {
                localRopeEndAt = Time.time + seconds;
                localRopeExfil = true;
            }
            Throttle(aircraft, seconds);
            HoverHold.Engage(aircraft, seconds);
            Vector3 localSite = new GlobalPosition(site.x, site.y, site.z).ToLocalPosition();
            if (GameAccess.IsServer())
            {
                FactionHQ owner = aircraft.NetworkHQ;
                Schedule(Mathf.Max(2f, seconds - 2f), () => CompleteExfil(aircraft, bench, owner, new GlobalPosition(site.x, site.y, site.z), count));
            }
            if (GameManager.IsHeadless) return;
            BeginCargoAccess(aircraft, ResolveCargoDoors(aircraft, bench));
            AirAssaultVisuals.SpawnRopeExtraction(aircraft, localSite, count, height);
        }

        private void CompleteExfil(Aircraft aircraft, MountedTroops bench, FactionHQ owner, GlobalPosition siteGlobal, int count)
        {
            if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ != owner || bench == null)
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "EXFIL ABORTED", "AIRCRAFT LOST OR SWITCHED SIDES");
                return;
            }
            Vector3 siteLocal = siteGlobal.ToLocalPosition();
            if (!WithinTether(aircraft, siteLocal, ExfilRadius + 25f))
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "EXFIL ABORTED", "LEFT HOVER ZONE");
                return;
            }
            int missing = TroopDeploymentMath.DefaultSquadSize - bench.ammo;
            if (missing <= 0) return;
            bool released = InfantryEncampmentBuilder.TryRelease(siteLocal, ExfilRadius, owner, out _, out _, missing);
            if (!released && ZoneGarrisonManager.Instance != null)
                released = ZoneGarrisonManager.Instance.TryReleaseOccupation(siteLocal, ExfilRadius, owner, out _);
            if (!released)
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "EXFIL ABORTED", "SQUAD LOST ON GROUND");
                return;
            }
            int add = Mathf.Min(missing, count);
            if (add > 0) RefillTroops(aircraft, bench, add);
            NotifyDropOutcome(aircraft, HudTone.Info, "EXFIL COMPLETE", $"+{add} INFANTRY ABOARD");
        }

        private static bool WithinTether(Aircraft aircraft, Vector3 anchorLocal, float maxHorizontal)
        {
            if (aircraft == null || aircraft.disabled) return false;
            Vector3 delta = aircraft.transform.position - anchorLocal;
            float horizSq = delta.x * delta.x + delta.z * delta.z;
            return horizSq <= maxHorizontal * maxHorizontal && delta.y >= -5f && delta.y <= MaxTetherHeight;
        }

        private void ResolveFastRope(Aircraft aircraft, FactionHQ owner, Airbase airbase, GlobalPosition landing, GameObject shell, int landingShellId)
        {
            if (owner == null) return;
            if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ != owner)
            {
                Plugin.Logger.LogInfo("[AIR ASSAULT] Fast-rope insertion lost: the helicopter was lost before the squad reached the ground.");
                return;
            }
            Vector3 landingLocal = landing.ToLocalPosition();
            if (!WithinTether(aircraft, landingLocal, 45f))
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "FAST-ROPE ABORTED", "HELICOPTER LEFT HOVER ZONE");
                Plugin.Logger.LogInfo("[AIR ASSAULT] Fast-rope insertion aborted: helicopter departed hover zone.");
                return;
            }
            if (landingShellId != 0 && (shell == null || !shell.activeInHierarchy ||
                shell.GetComponentInParent<Building>() is Building building && building.disabled))
            {
                NotifyDropOutcome(aircraft, HudTone.Warning, "FAST-ROPE LOST", "TARGET BUILDING COLLAPSED");
                Plugin.Logger.LogInfo("[AIR ASSAULT] Fast-rope insertion lost: the target building fell during the descent.");
                return;
            }

            Vector3 global = landing.AsVector3();
            Landed?.Invoke(owner.GetInstanceID(), global.x, global.z, landingShellId);

            ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;
            if (garrisons != null && garrisons.TryFindEnemyStrongpointNear(landingLocal, 90f, owner, out GameObject enemyShell) &&
                garrisons.TryStartBreach(enemyShell, owner, airbase, TroopDeploymentMath.DefaultSquadSize))
            {
                NotifyDropOutcome(aircraft, HudTone.Info, "IBIS ASSAULT", "BREACHING ENEMY STRONGPOINT");
                return;
            }

            if (shell != null && garrisons != null && garrisons.TryOccupyBuilding(shell, owner))
            {
                NotifyDropOutcome(aircraft, HudTone.Info, "IBIS INSERTION", "ROOFTOP STRONGPOINT FORTIFIED");
                Plugin.Logger.LogInfo($"[AIR ASSAULT] Roped squad secured and fortified building: {shell.name}!");
                return;
            }
            if (rappelWaves >= MaximumRappelWaves)
            {
                bool deployed = InfantryEncampmentBuilder.DeployRappelEncampment(landingLocal, owner, airbase);
                NotifyDropOutcome(aircraft, deployed ? HudTone.Info : HudTone.Caution, "IBIS INSERTION",
                    deployed ? "FIREBASE ESTABLISHED" : "NO POSITION AVAILABLE");
                Plugin.Logger.LogInfo(deployed
                    ? "[AIR ASSAULT] Eight troops established MG / AT / AA / MG encampment."
                    : "[AIR ASSAULT] Encampment placement unavailable after insertion.");
                return;
            }
            rappelWaves++;
            StartCoroutine(ResolveRappelCamps(aircraft, landingLocal, owner, airbase));
        }

        private IEnumerator ResolveRappelCamps(Aircraft aircraft, Vector3 position, FactionHQ owner, Airbase airbase)
        {
            InfantryEncampmentBuilder.PruneFallenSites();
            bool placed = false;
            if (InfantryEncampmentBuilder.ActiveSiteCount < InfantryEncampmentBuilder.MaximumSites)
            {
                placed = InfantryEncampmentBuilder.TryCreateRappelCamp(position, owner, airbase);
                yield return null;
            }
            rappelWaves--;
            NotifyDropOutcome(aircraft, placed ? HudTone.Info : HudTone.Caution, "IBIS INSERTION",
                placed ? "FIREBASE ESTABLISHED" : "NO POSITION AVAILABLE");
            Plugin.Logger.LogInfo(placed
                ? "[AIR ASSAULT] Eight troops established MG / AT / AA / MG encampment."
                : "[AIR ASSAULT] Encampment placement unavailable after insertion.");
        }

        private void Throttle(Aircraft aircraft, float seconds)
        {
            if (nextDropTimes.Count >= MaximumTrackedAircraft)
                nextDropTimes.Clear();
            nextDropTimes[aircraft.GetInstanceID()] = Time.time + seconds;
        }

        private void Schedule(float delay, Action outcome)
        {
            if (pendingDrops >= MaximumPendingDrops)
            {
                outcome();
                return;
            }
            pendingDrops++;
            StartCoroutine(ResolveLater(delay, outcome));
        }

        private IEnumerator ResolveLater(float delay, Action outcome)
        {
            yield return new WaitForSeconds(delay);
            pendingDrops--;
            outcome();
        }

        private static void ConsumeTroops(Aircraft aircraft, MountedTroops troops, WeaponStation station, int count)
        {
            troops.ammo = Mathf.Max(0, troops.ammo - count);
            float removedMass = count * (troops.info != null ? troops.info.massPerRound : 0f);
            troops.mass -= removedMass;
            Hardpoint hardpoint = troops.hardpoint;
            if (hardpoint != null) hardpoint.ModifyMass(-removedMass);
            if (GameAccess.IsServer())
            {
                troops.captureStrength = troops.ammo;
                if (troops.captureActive) aircraft.ModifyCaptureStrength(-count);
            }

            if (troops.ammo == 0)
                foreach (Renderer renderer in troops.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
            station?.AccountAmmo();
        }

        private static void RefillTroops(Aircraft aircraft, MountedTroops troops, int count)
        {
            troops.ammo += count;
            float addedMass = count * (troops.info != null ? troops.info.massPerRound : 0f);
            troops.mass += addedMass;
            Hardpoint hardpoint = troops.hardpoint;
            if (hardpoint != null) hardpoint.ModifyMass(addedMass);
            if (GameAccess.IsServer())
            {
                troops.captureStrength = troops.ammo;
                if (troops.captureActive) aircraft.ModifyCaptureStrength(count);
            }
            foreach (Renderer renderer in troops.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = true;
            troops.weaponStation?.AccountAmmo();
        }

        private static Vector3 ComputeCargoDropExitPosition(Aircraft aircraft, int dropCount)
        {
            if (aircraft == null) return Vector3.zero;

            Transform anchor = null;
            float rearOffset = Mathf.Lerp(0f, 2f, Mathf.InverseLerp(1, 16, dropCount));

            CargoRamp ramp = aircraft.GetComponentInChildren<CargoRamp>(true);
            if (ramp != null && ramp.transform != null)
            {
                anchor = ramp.transform;
            }
            else
            {
                BayDoor[] bayDoors = aircraft.GetComponentsInChildren<BayDoor>(true);
                if (bayDoors != null && bayDoors.Length > 0)
                {
                    float best = float.MaxValue;
                    Vector3 aircraftPos = aircraft.transform.position;
                    Vector3 forward = aircraft.transform.forward;
                    for (int i = 0; i < bayDoors.Length; i++)
                    {
                        if (bayDoors[i] == null) continue;
                        Transform candidate = bayDoors[i].transform;
                        if (candidate == null) continue;

                        float score = Vector3.Dot(candidate.position - aircraftPos, forward);
                        if (score < best)
                        {
                            best = score;
                            anchor = candidate;
                        }
                    }
                }
            }

            if (anchor != null)
            {
                Vector3 backward = -aircraft.transform.forward * (2.2f + rearOffset * 0.4f);
                Vector3 dropOffset = backward - aircraft.transform.up * 0.55f;
                return anchor.position + dropOffset;
            }

            return aircraft.transform.position - aircraft.transform.forward * (9.5f + rearOffset * 0.5f) - aircraft.transform.up * 0.9f;
        }

        private static bool IsIbis(string name, AircraftDefinition def)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.Contains("tarantula", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("tarantulla", StringComparison.OrdinalIgnoreCase))
                return false;

            return name.Contains("ibis", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("utilityhelo", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("uh-90", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("uh-80", StringComparison.OrdinalIgnoreCase) ||
                   (def != null && def.CanSlingLoad);
        }

        internal static GameObject ResolveCivilianBuilding(Collider col)
        {
            if (col == null) return null;
            MapBuilding mb = col.GetComponentInParent<MapBuilding>();
            if (mb != null) return mb.gameObject;

            Building b = col.GetComponentInParent<Building>();
            if (b != null && b.definition is BuildingDefinition bDef && bDef.buildingType == BuildingType.CIV)
                return b.gameObject;

            return null;
        }

        private static Airbase FindNearestAirbase(Vector3 pos, FactionHQ owner)
        {
            Airbase best = null;
            float bestDistSq = float.MaxValue;
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || !ab.gameObject.scene.IsValid() || ab.AttachedAirbase || ab.CurrentHQ != owner) continue;
                Vector3 center = ab.center != null ? ab.center.position : ab.transform.position;
                float dSq = (center - pos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = ab;
                }
            }
            return best;
        }

        private static BayDoor[] ResolveCargoDoors(Aircraft aircraft, MountedTroops troops)
        {
            if (troops != null)
            {
                Hardpoint hardpoint = troops.hardpoint;
                if (hardpoint != null && hardpoint.bayDoors != null && hardpoint.bayDoors.Length > 0)
                    return hardpoint.bayDoors;
            }

            return aircraft != null ? aircraft.GetComponentsInChildren<BayDoor>(true) : null;
        }

        private static bool BeginCargoAccess(Aircraft aircraft, BayDoor[] doors)
        {
            if (aircraft == null) return false;

            bool opened = false;
            CargoRamp ramp = aircraft.GetComponentInChildren<CargoRamp>(true);
            if (ramp != null && InvokeDoorOpen(ramp)) opened = true;

            if (doors != null)
            {
                for (int i = 0; i < doors.Length; i++)
                {
                    BayDoor door = doors[i];
                    if (door == null || ReferenceEquals(door, ramp)) continue;
                    if (InvokeDoorOpen(door)) opened = true;
                }
            }

            return opened;
        }

        private static bool InvokeDoorOpen(BayDoor door)
        {
            try
            {
                door.OpenDoor(CargoDoorHoldSeconds);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
