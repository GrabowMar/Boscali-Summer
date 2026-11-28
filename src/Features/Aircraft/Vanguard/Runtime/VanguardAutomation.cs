#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    public static partial class VanguardAutomation
    {
        private static readonly Dictionary<string, Missile> Launched = new Dictionary<string, Missile>();
        private static readonly Dictionary<string, float> TopSpeed = new Dictionary<string, float>();
        private static readonly Dictionary<string, float> Deaths = new Dictionary<string, float>();
        private static Missile threat;
        private static Unit groundTarget;
        private static Unit testShip;
        private static FactionHQ enemyHq;
        private static FactionHQ friendHq;
        private static int launchCount;
        private static Aircraft trackedLead;
        private static int threatsGone;

        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) ||
                GameManager.gameState != GameState.SinglePlayer || !GameAccess.IsServer())
                return Failure("VanguardAutomation", "Step", "requires a hosted single-player nomodkit scenario");

            Aircraft lead = Has(args, "seated") && GameManager.GetLocalAircraft(out Aircraft seat) && seat != null ? seat : FindAircraft(Text(args, "faction") ?? "Boscali");
            Aircraft bandit = FindAircraft(Text(args, "enemy") ?? "Primeva");
            if (bandit != null && bandit.NetworkHQ != null) enemyHq = bandit.NetworkHQ;
            if (lead != null && lead.NetworkHQ != null) friendHq = lead.NetworkHQ;
            if (lead != null && lead != trackedLead)
            {
                trackedLead = lead;
                lead.onDisableUnit += _ =>
                {
                    Deaths["lead_deathTime"] = Time.timeSinceLevelLoad;
                    Deaths["lead_deathAltitude"] = (float)lead.GlobalPosition().y;
                };
            }
            switch (Text(args, "action"))
            {
                case "catalog": return Catalog();
                case "economy": return Economy(Text(args, "key") ?? VanguardKeys.MaldX, bandit);
                case "aegisfit": return AegisFit(lead, (int)Number(args, "darts", 0f));
                case "snap": return Snap(lead, Text(args, "target") == "none" ? null : (Unit)bandit, Number(args, "press", 1f) > 0f);
                case "launch":
                    string at = Text(args, "at");
                    if (at == "point") return LaunchAtPoint(Text(args, "key"), lead, Number(args, "x", 0f), Number(args, "z", 0f));
                    Dictionary<string, object> launched = Launch(Text(args, "key"), lead, at == "threat" ? threat : at == "ground" ? groundTarget : at == "ship" ? testShip : (Unit)bandit);
                    if (lead != null && LandingZones.TryGet(lead, out GlobalPosition lzAtLaunch)) { probeLaunch = lzAtLaunch; probeLaunchSet = true; }
                    return launched;
                case "lure":
                    BoscaliSummer.Features.Vanguard.Domain.SeductionRule.TowedRearChance = Number(args, "chance", 0.35f);
                    BoscaliSummer.Features.Vanguard.Domain.SeductionRule.TowedFrontChance = Number(args, "chance", 0.12f);
                    return Status(lead);
                case "pk": return Failure("VanguardAutomation","pk","AEGIS now requires physical contact; kill rolls are retired");
                case "cut": return AlexCut(lead);
                case "alexfit": return AlexFit(lead);
                case "alexpress": return AlexPress(lead, (int)Number(args, "calls", 1f));
                case "snapg":
                    BoscaliSummer.Features.Vanguard.Domain.TowedTrail.SnapG = Number(args, "g", 7f);
                    return Status(lead);
                case "ground": return Ground(lead, Number(args, "range", 12000f), Text(args, "type") ?? "UGV1_grenade");
                case "ship": return SpawnTestShip(lead, Number(args, "range", 14000f), Text(args, "type") ?? "Frigate1", (int)Number(args, "from", 0f));
                case "threat": return Threat(bandit, lead, Number(args, "range", 5000f), Text(args, "seeker") ?? "ARH", Number(args, "climb", 200f));
                case "strike":
                    if (lead != null && lead.radar != null) lead.radar.activated = true;
                    BoscaliSummer.Features.Vanguard.Runtime.DroneOrders.Order(lead, Text(args, "at") == "ground" ? groundTarget : Text(args, "at") == "ship" ? testShip : (Unit)bandit);
                    return Status(lead);
                case "rammode":
                    BoscaliSummer.Features.Vanguard.Runtime.DroneOrders.SetRamMode(lead, Number(args, "on", 1f) > 0f);
                    return Status(lead);
                case "equip": return Equip(Text(args, "tanker") ?? "Tarantula", Has(args, "norx"), Text(args, "rxType") ?? "FS-20");
                case "skybind": return SkywellBind(args);
                case "skyview": return SkyView(Text(args, "angle") ?? "side");
                case "drain": return Drain(Rx(args), Number(args, "fuel", 0.3f), (int)Number(args, "stations", 2f), (int)Number(args, "rounds", 1f));
                case "netprefab": return NetPrefab(Text(args, "type"));
                case "pitarm": return SkywellArm(args);
                case "pit": return SkywellPit(args);
                case "threatwhen": return SkywellThreatWhen(bandit, args);
                case "seatfly": return SkywellFly(args);
                case "rxstatus": return SkywellRxStatus(args);
                case "lz": return LandingZoneStep(args, lead);
                case "status": return Status(lead);
                case "orca": return Orca(args, lead);
                case "kestrel": return Kestrel(args, lead);
                case "hamilcar": return Hamilcar(args, lead);
                case "link": return LinkStep(args, lead);
                case "mantafit": return MantaFit(lead);
                case "stores": return StoresStep(args, lead, bandit);
                case "showcase": return Showcase(lead);
                case "view": return View(Text(args, "angle") ?? "front");
                default: return Failure("VanguardAutomation", "Step", "unknown action");
            }
        }

        private static readonly string[] ShowcaseMounts = { "VG_Remora_ARM1_single", "VG_Aegis_Pod", "VG_Lance_Pod" };
        private const float Spacing = 7f;
        private static GameObject showcase;
        private static GlobalPosition showcaseAnchor;

        private static Dictionary<string, object> Showcase(Aircraft lead)
        {
            if (lead == null) return Failure("VanguardAutomation", "showcase", "no friendly aircraft");
            if (showcase != null) UnityEngine.Object.Destroy(showcase);
            showcase = new GameObject("VanguardShowcase");
            showcaseAnchor = lead.GlobalPosition() + Vector3.up * 400f;
            showcase.transform.position = showcaseAnchor.ToLocalPosition();
            var prefabs = new List<GameObject>();
            foreach (MissileDefinition m in Encyclopedia.i.missiles)
                if (m != null && m.unitPrefab != null && VanguardKeys.RoleOf(m.jsonKey) != VanguardRole.None) prefabs.Add(m.unitPrefab);
            foreach (WeaponMount w in Encyclopedia.i.weaponMounts)
                if (w != null && w.prefab != null && Array.IndexOf(ShowcaseMounts, w.jsonKey) >= 0) prefabs.Add(w.prefab);
            for (int i = 0; i < prefabs.Count; i++)
            {
                GameObject copy = Inert(prefabs[i], showcase.transform);
                int row = i / 4, col = i % 4;
                copy.transform.localPosition = new Vector3((col - 1.5f) * Spacing, -row * 4f, row * 2f);
                copy.transform.localRotation = Quaternion.identity;
            }
            return new Dictionary<string, object> { ["ok"] = true, ["shown"] = prefabs.Count };
        }

        private static GameObject Inert(GameObject prefab, Transform parent)
        {
            var holder = new GameObject("hold");
            holder.SetActive(false);
            GameObject g = UnityEngine.Object.Instantiate(prefab, holder.transform);
            for (int pass = 0; pass < 4; pass++)
                foreach (Component c in g.GetComponentsInChildren<Component>(true))
                {
                    if (c is Transform || c is MeshFilter || c is Renderer) continue;
                    try { UnityEngine.Object.DestroyImmediate(c); }
                    catch (Exception) {  }
                }
            g.transform.SetParent(parent, false);
            UnityEngine.Object.Destroy(holder);
            return g;
        }

        private static Dictionary<string, object> View(string angle)
        {
            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            if (camera == null || showcase == null) return Failure("VanguardAutomation", "view", "showcase first");
            Vector3 offset;
            Quaternion rotation;
            switch (angle)
            {
                case "rear": offset = new Vector3(8f, 4f, -16f); break;
                case "close": offset = new Vector3(-6f, 2f, 9f); break;
                default: offset = new Vector3(10f, 5f, 20f); break;
            }
            GlobalPosition at = showcaseAnchor + offset + (angle == "close" ? new Vector3(-1.5f * Spacing, 0f, 0f) : Vector3.zero);
            Vector3 look = (showcaseAnchor + (angle == "close" ? new Vector3(-1.5f * Spacing, -1f, 0f) : new Vector3(0f, -2f, 1f))) - at;
            rotation = Quaternion.LookRotation(look);
            camera.SetCameraPosition(at, rotation);
            camera.cameraVelocity = Vector3.zero;
            camera.allowInputs = false;
            camera.SetDesiredFoV(angle == "close" ? 40f : 60f, angle == "close" ? 40f : 60f);
            return new Dictionary<string, object> { ["ok"] = true };
        }

        private static Aircraft tanker, receiver;

        private static readonly Dictionary<Aircraft, int> Drained = new Dictionary<Aircraft, int>();
        private static readonly System.Reflection.FieldInfo LeakRate =
            typeof(FuelTank).GetField("leakRate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        private static Dictionary<string, object> Equip(string tankerType, bool noReceiver, string receiverType)
        {
            tanker = receiver = null;
            foreach (Aircraft a in UnityEngine.Object.FindObjectsOfType<Aircraft>())
            {
                if (a.disabled || a.definition == null) continue;
                if (a.definition.unitName.IndexOf(tankerType, StringComparison.OrdinalIgnoreCase) >= 0) tanker = a;
                else if (!noReceiver && a.definition.unitName.IndexOf(receiverType, StringComparison.OrdinalIgnoreCase) >= 0) receiver = a;
            }
            WeaponMount kit = MountOf(VanguardKeys.SkywellMount);
            if (tanker == null || kit == null) return Failure("VanguardAutomation", "equip", "need the tanker type and the kit");

            HardpointSet[] sets = tanker.weaponManager.hardpointSets;
            int bay = Array.FindIndex(sets, h => h.name.IndexOf("Rear", StringComparison.OrdinalIgnoreCase) >= 0);
            if (bay < 0) bay = Array.FindIndex(sets, h => h.name.IndexOf("Cargo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                         h.name.IndexOf("Mission Bay", StringComparison.OrdinalIgnoreCase) >= 0);
            if (bay < 0) bay = 0;
            CarryAlone(tanker, bay, kit);
            NuclearOption.SavedMission.Loadout armed = receiver != null ? ArmedLoadout(receiver) : null;
            if (armed != null) receiver.Networkloadout = armed;
            return new Dictionary<string, object> { ["ok"] = true, ["tankerType"] = tanker.definition.unitName, ["bay"] = sets[bay].name,
                ["kit"] = BoscaliSummer.Features.Vanguard.Runtime.SkywellBoard.KitStation(tanker) != null ? 1 : 0,
                ["armed"] = armed != null ? 1 : 0 };
        }

        private static Dictionary<string, object> SkyView(string angle)
        {
            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            if (tanker == null || camera == null) return Failure("VanguardAutomation", "skyview", "equip first");

            SkyChase.Offset = angle == "off" ? (Vector3?)null
                : angle == "rear" ? new Vector3(7f, -2f, -34f)
                : angle == "close" ? new Vector3(11f, 0.5f, 8f)
                : angle == "below" ? new Vector3(-10f, -13f, -15f) : new Vector3(27f, 1f, 2f);
            SkyChase.Target = tanker;
            if (SkyChase.Offset == null) camera.SetFollowingUnit(tanker);
            else
            {
                SkyChase.Free(camera);
                camera.SetDesiredFoV(50f, 50f);
                if (UnityEngine.Object.FindObjectOfType<SkyChase>() == null) new GameObject("SkywellChase").AddComponent<SkyChase>();
            }
            return new Dictionary<string, object> { ["ok"] = true,
                ["mountFromTanker"] = tanker.transform.InverseTransformPoint(BoscaliSummer.Features.Vanguard.Runtime.SkywellBoard.Mount(tanker).position).ToString("F1"),
                ["rig"] = BoscaliSummer.Features.Vanguard.Presentation.SkywellVisuals.Probe };
        }

        [DefaultExecutionOrder(2000)]
        private sealed class SkyChase : MonoBehaviour
        {
            public static Aircraft Target;
            public static Vector3? Offset;
            private const float LookUp = 1.5f;

            public static void Free(CameraStateManager camera)
            {
                camera.GetCameraPosition(out GlobalPosition at, out Quaternion rotation);
                camera.SetCameraPosition(at, rotation);
                camera.cameraVelocity = Vector3.zero;
                camera.allowInputs = false;
            }

            private void LateUpdate()
            {
                CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
                if (camera == null || Target == null || Offset == null) return;
                if (camera.currentState != camera.freeState) Free(camera);
                Transform t = Target.transform;
                if (!BoscaliSummer.Features.Vanguard.Presentation.SkywellVisuals.TenderWorld(Target.persistentID.Id, out Vector3 tender))
                    tender = BoscaliSummer.Features.Vanguard.Runtime.SkywellBoard.Mount(Target).position + t.rotation * SkywellZone.Tow;
                Vector3 eye = tender + t.rotation * Offset.Value;
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(tender + t.up * LookUp - eye, t.up));
                camera.cameraVelocity = Vector3.zero;
            }
        }

        private static Dictionary<string, object> Drain(Aircraft lead, float fuel, int stations, int rounds)
        {
            if (lead == null) return Failure("VanguardAutomation", "drain", "no friendly aircraft");
            foreach (FuelTank t in lead.GetFuelTanks()) t.Refuel(fuel);
            int fired = 0, shots = 0, mask = 0;
            for (int i = 0; i < lead.weaponStations.Count; i++)
            {
                WeaponStation s = lead.weaponStations[i];
                if (s?.WeaponInfo != null && !s.WeaponInfo.cargo && !s.WeaponInfo.gun && s.Ammo > 0 && fired < stations)
                {
                    int before = shots;
                    for (int k = 0; k < rounds && s.Ammo > 0; k++, shots++)
                        s.LaunchMount(lead, null, lead.GlobalPosition() + lead.transform.forward * 3000f);
                    fired++;
                    if (shots > before && i < 31) mask |= 1 << i;
                }
            }
            Drained[lead] = mask;
            return new Dictionary<string, object> { ["ok"] = true, ["fired"] = fired, ["shots"] = shots, ["fuel"] = lead.GetFuelLevel(),
                ["missing"] = BoscaliSummer.Features.Vanguard.Runtime.SkywellService.MissingRounds(lead) };
        }

        private static Aircraft FindAircraft(string faction)
        {
            foreach (Aircraft a in UnityEngine.Object.FindObjectsOfType<Aircraft>())
                if (!a.disabled && a.NetworkHQ != null && a.NetworkHQ.faction != null &&
                    a.NetworkHQ.faction.factionName.IndexOf(faction, StringComparison.OrdinalIgnoreCase) >= 0) return a;
            return null;
        }

        private static float hawProbeMin = -1f;
        private static GlobalPosition lastZone;
        private static bool lastZoneSet;
        private static GlobalPosition probeLaunch;
        private static bool probeLaunchSet;

        private static float FlatDist(GlobalPosition a, GlobalPosition b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static float GroundY(GlobalPosition point)
        {
            Vector3 local = point.ToLocalPosition();
            return Physics.Raycast(new Vector3(local.x, Datum.LocalSeaY + 9000f, local.z), Vector3.down, out RaycastHit hit, 12000f,
                (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
                ? hit.point.ToGlobalPosition().AsVector3().y : 0f;
        }

        private static Dictionary<string, object> LandingZoneStep(Dictionary<string, object> args, Aircraft lead)
        {
            string op0 = Text(args, "do") ?? "set";
            if (lead == null && op0 != "status" && op0 != "kill")
                return Failure("VanguardAutomation", "lz", "no friendly aircraft");

            switch (Text(args, "do") ?? "set")
            {
                case "clear":
                    LandingZones.Order(lead, null);
                    break;
                case "status":
                    break;
                case "kill":

                    if (lead != null) LandingZones.Order(lead, new GlobalPosition(Number(args, "x", 0f), 0f, Number(args, "z", 0f)));
                    foreach (Aircraft a in UnitRegistry.allAircraft)
                        if (!a.disabled && LandingZones.TryGet(a, out _)) { a.DisableUnit(); break; }
                    break;
                case "neartarget":
                    if (groundTarget == null) return Failure("VanguardAutomation", "lz", "no ground target yet");
                    GlobalPosition tp = groundTarget.GlobalPosition();
                    var np = new GlobalPosition(tp.x + Number(args, "dx", 400f), 0f, tp.z + Number(args, "dz", 0f));
                    LandingZones.Order(lead, new GlobalPosition(np.x, GroundY(np), np.z));
                    lastZone = np;
                    lastZoneSet = true;
                    break;
                default:
                    GlobalPosition point;
                    if (Has(args, "rel"))
                    {
                        GlobalPosition at = lead.GlobalPosition();
                        point = new GlobalPosition(at.x + Number(args, "dx", 0f), 0f, at.z + Number(args, "dz", 0f));
                    }
                    else point = new GlobalPosition(Number(args, "x", 0f), 0f, Number(args, "z", 0f));
                    LandingZones.Order(lead, new GlobalPosition(point.x, GroundY(point), point.z));
                    lastZone = point;
                    lastZoneSet = true;
                    break;
            }
            var state = new Dictionary<string, object> { ["ok"] = true };
            Aircraft banditNow = FindAircraft("Primeva");
            state["enemyHq"] = enemyHq != null ? 1 : 0;
            state["bandit"] = banditNow != null ? 1 : 0;
            state["banditHq"] = banditNow != null && banditNow.NetworkHQ != null ? 1 : 0;
            bool has = LandingZones.TryGet(lead, out GlobalPosition zone);
            state["has"] = has ? 1 : 0;
            if (has) { state["x"] = zone.x; state["z"] = zone.z; }
            bool probe = Has(args, "px") || probeLaunchSet || lastZoneSet;
            var probePoint = Has(args, "px") ? new GlobalPosition(Number(args, "px", 0f), 0f, Number(args, "pz", 0f)) : probeLaunchSet ? probeLaunch : lastZone;
            var hamFlight = BoscaliSummer.Features.Vanguard.Runtime.VanguardFlight.HamilcarLast;
            if (hamFlight != null)
            {
                var aimField = HarmonyLib.AccessTools.Field(typeof(BoscaliSummer.Features.Vanguard.Runtime.VanguardFlight), "hamilcarAim");
                var spotField = HarmonyLib.AccessTools.Field(typeof(BoscaliSummer.Features.Vanguard.Runtime.VanguardFlight), "hamilcarSpot");
                if (aimField?.GetValue(hamFlight) is GlobalPosition aimNow)
                {
                    state["aimX"] = aimNow.x; state["aimZ"] = aimNow.z;
                    if (has) state["aimToZone"] = FlatDist(aimNow, zone);
                }
                if (spotField?.GetValue(hamFlight) is GlobalPosition spotNow) { state["spotX"] = spotNow.x; state["spotZ"] = spotNow.z; }
                var lzField = HarmonyLib.AccessTools.Field(typeof(BoscaliSummer.Features.Vanguard.Runtime.VanguardFlight), "landingZone");
                state["lzCaptured"] = lzField?.GetValue(hamFlight) is GlobalPosition ? 1 : 0;
            }
            Missile ham = BoscaliSummer.Features.Vanguard.Runtime.VanguardFlight.HamilcarLast?.Missile;
            if (ham != null && !ham.disabled)
            {
                if (has) state["hamToZone"] = FlatDist(ham.GlobalPosition(), zone);
                if (groundTarget != null) state["hamToTarget"] = FlatDist(ham.GlobalPosition(), groundTarget.GlobalPosition());
                if (probe) state["hamToProbe"] = FlatDist(ham.GlobalPosition(), probePoint);
                if (has && groundTarget != null) state["hamCloser"] = FlatDist(ham.GlobalPosition(), zone) < FlatDist(ham.GlobalPosition(), groundTarget.GlobalPosition()) ? 1 : 0;
            }
            foreach (BoscaliSummer.Features.Vanguard.Runtime.KestrelDrone drone in UnityEngine.Object.FindObjectsOfType<BoscaliSummer.Features.Vanguard.Runtime.KestrelDrone>())
                if (!drone.GetComponent<Missile>().disabled)
                {
                    if (has) state["kestrelCentreToZone"] = FlatDist(drone.Centre, zone);
                    if (probe) state["kestrelCentreToProbe"] = FlatDist(drone.Centre, probePoint);
                    break;
                }
            if (Launched.TryGetValue(VanguardKeys.HawcX, out Missile haw) && haw != null && !haw.disabled)
            {
                if (has) state["hawToZone"] = FlatDist(haw.GlobalPosition(), zone);
                if (groundTarget != null) state["hawToTarget"] = FlatDist(haw.GlobalPosition(), groundTarget.GlobalPosition());
                if (probe)
                {
                    float d = FlatDist(haw.GlobalPosition(), probePoint);
                    state["hawToProbe"] = d;
                    hawProbeMin = hawProbeMin < 0f ? d : Math.Min(hawProbeMin, d);
                }
            }
            if (has && groundTarget != null && Launched.TryGetValue(VanguardKeys.HawcX, out Missile haw2) && haw2 != null && !haw2.disabled)
                state["hawCloser"] = FlatDist(haw2.GlobalPosition(), zone) < FlatDist(haw2.GlobalPosition(), groundTarget.GlobalPosition()) ? 1 : 0;
            state["hawProbeMin"] = hawProbeMin;
            state["smoke"] = GameObject.Find("BoscaliSummer.LandingSmoke") != null ? 1 : 0;
            return state;
        }

        private static Dictionary<string, object> Catalog()
        {
            Encyclopedia e = Encyclopedia.i;
            if (e == null) return Failure("VanguardAutomation", "catalog", "no encyclopedia");
            int missiles = 0, mounts = 0;
            foreach (MissileDefinition m in e.missiles)
                if (m != null && VanguardKeys.RoleOf(m.jsonKey) != VanguardRole.None) missiles++;
            foreach (WeaponMount m in e.weaponMounts)
                if (m != null && m.jsonKey != null && m.jsonKey.StartsWith("VG_", StringComparison.Ordinal)) mounts++;
            return new Dictionary<string, object> { ["ok"] = true, ["missiles"] = missiles, ["mounts"] = mounts };
        }

        private static Dictionary<string, object> Economy(string key, Aircraft bandit)
        {
            var result = new Dictionary<string, object> { ["ok"] = true };
            foreach (MissileDefinition m in Encyclopedia.i.missiles)
            {
                if (m == null || VanguardKeys.RoleOf(m.jsonKey) == VanguardRole.None) continue;
                result[m.jsonKey + "_value"] = m.value;
                WeaponInfo info = m.unitPrefab != null && m.unitPrefab.TryGetComponent(out Missile prefab) ? prefab.GetWeaponInfo() : null;
                result[m.jsonKey + "_price"] = info != null ? info.costPerRound : -1f;
            }
            if (!GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player) || player == null || player.HQ == null)
                return Failure("VanguardAutomation", "economy", "no local player");
            float Pay(Unit target)
            {
                float before = player.Allocation;
                player.HQ.ReportKillAction(player, target, 1f);
                return player.Allocation - before;
            }
            result["killReward"] = player.HQ.killReward;
            if (Launched.TryGetValue(key, out Missile drone) && drone != null) result["payout_" + key] = Pay(drone);
            if (bandit != null) result["payout_fighter"] = Pay(bandit);
            return result;
        }

        private static WeaponMount MountOf(string jsonKey)
        {
            WeaponMount found = null;
            foreach (WeaponMount w in Encyclopedia.i.weaponMounts)
                if (w != null && w.jsonKey == jsonKey) found = w;
            return found;
        }

        private static void CarryAlone(Aircraft lead, int set, WeaponMount mount)
        {
            var weapons = new List<WeaponMount>(new WeaponMount[lead.weaponManager.hardpointSets.Length]);
            weapons[set] = mount;
            lead.Networkloadout = new NuclearOption.SavedMission.Loadout { weapons = weapons };
        }

        private static MissileDefinition Find(Func<MissileDefinition, bool> match)
        {
            foreach (MissileDefinition m in Encyclopedia.i.missiles)
                if (m != null && m.unitPrefab != null && match(m)) return m;
            return null;
        }

        private static Dictionary<string, object> Launch(string key, Aircraft lead, Unit target)
        {
            if (lead == null) return Failure("VanguardAutomation", "launch", "no friendly aircraft");
            MissileDefinition def = Find(m => m.jsonKey == key);
            if (def == null) return Failure("VanguardAutomation", "launch", "unknown missile " + key);
            Transform t = lead.transform;

            Vector3 slot = t.right * (((launchCount++ % 3) - 1) * 20f);

            Vector3 clear = key == VanguardKeys.Manta ? -t.up * 10f - t.forward * 30f : -t.up * 3f + t.forward * 10f;
            Missile missile = NetworkSceneSingleton<Spawner>.i.SpawnMissile(def, t.position + clear + slot,
                t.rotation, lead.rb.velocity, target, lead);
            Launched[key] = missile;
            Unit aimed = target;
            missile.onDisableUnit += _ =>
            {
                Deaths[key + "_deathAge"] = missile.timeSinceSpawn;
                Deaths[key + "_deathAltitude"] = (float)missile.GlobalPosition().y;
                Deaths[key + "_deathAgl"] = missile.radarAlt;
                Deaths[key + "_deathSpeed"] = missile.speed;
                if (aimed != null) Deaths[key + "_deathRange"] = FastMath.Distance(missile.GlobalPosition(), aimed.GlobalPosition());
            };
            TopSpeed[key] = 0f;
            return Status(lead);
        }

        private static Dictionary<string, object> Ground(Aircraft lead, float range, string type)
        {
            if (lead == null || enemyHq == null) return Failure("VanguardAutomation", "ground", "need lead and an enemy HQ");
            if (!Encyclopedia.Lookup.TryGetValue(type, out UnitDefinition def))
                return Failure("VanguardAutomation", "ground", type + " not in Encyclopedia.Lookup");
            Vector3 fwd = lead.transform.forward;
            fwd.y = 0f;
            fwd.Normalize();
            for (float d = range; d <= range + 6000f; d += 1000f)
                for (int b = -60; b <= 60; b += 15)
                {
                    Vector3 dir = Quaternion.Euler(0f, b, 0f) * fwd;
                    Vector3 desired = lead.transform.position + dir * d;
                    desired.y = Datum.LocalSeaY + 1400f;
                    if (!GroundPlacement.TryPlace(def, desired, Quaternion.LookRotation(-dir), out Vector3 point)) continue;
                    groundTarget = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(def.unitPrefab, point.ToGlobalPosition(),
                        Quaternion.LookRotation(-dir), Vector3.zero, enemyHq, "VG_TestTarget", 1f, true, null);
                    return new Dictionary<string, object> { ["ok"] = groundTarget != null, ["range"] = d, ["bearing"] = b };
                }
            return Failure("VanguardAutomation", "ground", "no dry flat ground ahead");
        }

        private static Dictionary<string, object> SpawnTestShip(Aircraft lead, float range, string type, int from)
        {
            if (lead == null || enemyHq == null) return Failure("VanguardAutomation", "ship", "need lead and an enemy HQ");
            if (!Encyclopedia.Lookup.TryGetValue(type, out UnitDefinition def))
                return Failure("VanguardAutomation", "ship", type + " not in Encyclopedia.Lookup");
            for (float d = range; d <= range + 8000f; d += 2000f)
                for (int b = from; b < from + 360; b += 22)
                {
                    Vector3 p = lead.transform.position + Quaternion.Euler(0f, b, 0f) * lead.transform.forward * d;
                    p.y = Datum.LocalSeaY + 3000f;
                    bool land = Physics.Raycast(p, Vector3.down, out RaycastHit hit, 3500f, (int)PhysicsLayers.StaticsMask) &&
                        hit.point.y > Datum.LocalSeaY - 15f;
                    if (land) continue;
                    p.y = Datum.LocalSeaY;
                    testShip = NetworkSceneSingleton<Spawner>.i.SpawnShip(def.unitPrefab, p.ToGlobalPosition(),
                        Quaternion.Euler(0f, b + 90f, 0f), enemyHq, "VG_TestShip", 1f, false);
                    return new Dictionary<string, object> { ["ok"] = testShip != null, ["range"] = d, ["bearing"] = b };
                }
            return Failure("VanguardAutomation", "ship", "no deep water near the lead");
        }

        private static Dictionary<string, object> Threat(Aircraft bandit, Aircraft lead, float range, string seeker, float climb)
        {
            if (lead == null || bandit == null) return Failure("VanguardAutomation", "threat", "need lead and bandit");
            bool ir = seeker == "IR";
            MissileDefinition def = Find(m => m.jsonKey.StartsWith("AAM", StringComparison.Ordinal) &&
                (ir ? m.unitPrefab.GetComponent<IRSeeker>() != null : m.unitPrefab.GetComponent<ARHSeeker>() != null));
            if (def == null) return Failure("VanguardAutomation", "threat", "no " + seeker + " air-to-air missile");
            Transform t = lead.transform;
            Vector3 from = t.position - t.forward * range + Vector3.up * climb;
            threat = NetworkSceneSingleton<Spawner>.i.SpawnMissile(def, from, Quaternion.LookRotation(t.position - from),
                (t.position - from).normalized * 600f, lead, bandit);
            Missile shot = threat;
            Aircraft victim = lead;
            threat.onDisableUnit += _ =>
            {
                threatsGone++;
                if (victim != null) Deaths["threat_toLead"] = FastMath.Distance(shot.GlobalPosition(), victim.GlobalPosition());
                if (Launched.TryGetValue(VanguardKeys.AleX, out Missile decoy) && decoy != null)
                    Deaths["threat_toDecoy"] = FastMath.Distance(shot.GlobalPosition(), decoy.GlobalPosition());
                Deaths["threat_time"] = Time.timeSinceLevelLoad;
            };
            return Status(lead);
        }

        private static Dictionary<string, object> MantaFit(Aircraft lead)
        {
            WeaponMount manta = BoscaliSummer.Features.Vanguard.Runtime.RuntimeStores.Mount(VanguardKeys.MantaMount);
            if (lead == null || manta == null || lead.weaponManager == null) return Failure("VanguardAutomation", "mantafit", "no lead or no MANTA mount yet");
            BoscaliSummer.Features.Vanguard.Runtime.MantaPartners.Resolve();
            string key = lead.definition.jsonKey;
            HardpointSet[] prefab = lead.definition.unitPrefab.GetComponentInChildren<WeaponManager>(true).hardpointSets;
            HardpointSet[] live = lead.weaponManager.hardpointSets;
            var state = new Dictionary<string, object> { ["ok"] = true, ["aircraft"] = key, ["sets"] = prefab.Length };
            int options = 0, leadSet = -1;
            for (int i = 0; i < prefab.Length; i++)
                if (prefab[i].weaponOptions.Contains(manta)) { options++; if (leadSet < 0 && BoscaliSummer.Features.Vanguard.Runtime.MantaPartners.PartnerOf(key, i) >= 0) leadSet = i; }
            state["mantaSets"] = options;
            state["mantaLead"] = leadSet;
            if (leadSet < 0) return state;
            int partner = BoscaliSummer.Features.Vanguard.Runtime.MantaPartners.PartnerOf(key, leadSet);
            state["mantaPartner"] = partner;
            var loadout = new NuclearOption.SavedMission.Loadout { weapons = new List<WeaponMount>(new WeaponMount[prefab.Length]) };
            loadout.weapons[leadSet] = manta;
            int othersBlocked = 0, liveBlocked = 0;
            for (int i = 0; i < prefab.Length; i++)
            {
                bool blocked = prefab[i].BlockedByOtherHardpoint(loadout);
                if (i == partner) state["mantaPartnerBlocked"] = blocked ? 1 : 0;
                else if (blocked) othersBlocked++;
                if (i < live.Length && i == partner && live[i].BlockedByOtherHardpoint(loadout)) liveBlocked++;
            }
            state["mantaOthersBlocked"] = othersBlocked;
            state["mantaLiveBlocked"] = liveBlocked;
            state["mantaPartnerOptionLeft"] = prefab[partner].weaponOptions.Contains(manta) ? 1 : 0;
            return state;
        }

        private static Dictionary<string, object> Status(Aircraft lead)
        {
            var state = new Dictionary<string, object> { ["ok"] = true, ["threatsGone"] = threatsGone, ["time"] = Time.timeSinceLevelLoad };
            state["waterEntries"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.WaterEntries;
            state["shipHits"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.ShipHits;
            state["seductions"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.Seductions;
            state["ugvsSpawned"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.UgvsSpawned;
            state["turretsDeployed"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.TurretsDeployed;
            state["turretShots"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.TurretShots;
            state["ugvsAlive"] = 0;
            state["refuels"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.Refuels;
            state["rearms"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.Rearms;
            foreach (var counter in BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.Counters) state[counter.Key] = counter.Value;

            foreach (var counter in BoscaliSummer.Features.Vanguard.Runtime.VanguardStats.Counters) state[counter.Key.Replace('.', '_')] = counter.Value;
            BoscaliSummer.Features.Vanguard.Runtime.SentinelDrone.Report(state, Launched);
            AlexStatus(state, lead);
            if (tanker != null)
            {
                state["skywellFuelKg"] = BoscaliSummer.Features.Vanguard.Runtime.SkywellService.FuelKg(tanker);
                state["skywellRounds"] = BoscaliSummer.Features.Vanguard.Runtime.SkywellService.Rounds(tanker);
                state["tankerAlive"] = tanker.disabled ? 0 : 1;
                int tLeaks = 0, tDetached = 0;
                foreach (FuelTank tank in tanker.GetFuelTanks())
                    if (LeakRate?.GetValue(tank) is float rate && rate > 0f) tLeaks++;
                var detachedNames = new List<string>();
                foreach (UnitPart part in tanker.partLookup)
                    if (part != null && part.IsDetached())
                    {
                        tDetached++;
                        if (detachedNames.Count < 6) detachedNames.Add(part.name);
                    }
                state["tankerDetachedNames"] = string.Join(",", detachedNames);
                state["tankerLeaks"] = tLeaks;
                state["tankerDetached"] = tDetached;
                state["tankerUp"] = Vector3.Dot(tanker.transform.up, Vector3.up);
                state["tankerAlt"] = (float)tanker.GlobalPosition().y;
                if (BoscaliSummer.Features.Vanguard.Runtime.SkywellBoard.Views.TryGetValue(tanker.persistentID.Id, out var view))
                {
                    state["skywellActive"] = view.Active ? 1 : 0;
                    state["skywellState"] = view.State.ToString();
                }
                if (receiver != null)
                {
                    BoscaliSummer.Features.Vanguard.Runtime.SkywellBoard.Rel(tanker, receiver, out Vector3 rel, out float relSpeed, out _, out float roll);
                    state["receiverZoneRel"] = rel.ToString("F1");
                    state["receiverZoneInside"] = SkywellZone.Contains(rel, relSpeed, roll) ? 1 : 0;
                    state["receiverZoneDist"] = (rel - SkywellZone.Tow).magnitude;
                    state["receiverRelSpeed"] = relSpeed;
                }
            }
            if (receiver != null)
            {
                state["receiverAlive"] = receiver.disabled ? 0 : 1;
                state["receiverFuel"] = receiver.GetFuelLevel();
                int leaking = 0;
                foreach (FuelTank tank in receiver.GetFuelTanks())
                    if (LeakRate?.GetValue(tank) is float rate && rate > 0f) leaking++;
                state["receiverLeaks"] = leaking;
                int rDetached = 0;
                foreach (UnitPart part in receiver.partLookup)
                    if (part != null && part.IsDetached()) rDetached++;
                state["receiverDetached"] = rDetached;
                Bounds rb = BoscaliSummer.Features.Vanguard.Runtime.SkywellBoard.LocalBounds(receiver);
                state["receiverBounds"] = rb.center.ToString("F1") + "/" + rb.size.ToString("F1");
                state["tender"] = BoscaliSummer.Features.Vanguard.Presentation.SkywellVisuals.TenderProbe;
                state["receiverMissing"] = BoscaliSummer.Features.Vanguard.Runtime.SkywellService.MissingRounds(receiver);
            }
            foreach (KeyValuePair<string, float> death in Deaths) state[death.Key] = death.Value;
            SkywellStatus(state);
            if (threat != null && !threat.disabled)
                state["threatOnLead"] = lead != null && threat.targetID.Id == lead.persistentID.Id ? 1 : 0;
            foreach (KeyValuePair<string, Missile> pair in Launched)
            {
                Missile m = pair.Value;
                string k = pair.Key;
                bool alive = m != null && !m.disabled;
                state[k + "_alive"] = alive ? 1 : 0;
                if (!alive) continue;
                TopSpeed[k] = Mathf.Max(TopSpeed[k], m.speed);
                state[k + "_speed"] = m.speed;
                state[k + "_topSpeed"] = TopSpeed[k];
                state[k + "_altitude"] = m.GlobalPosition().y;
                state[k + "_guided"] = BoscaliSummer.Features.Vanguard.Runtime.VanguardRegistry.TryGet(m, out _) ? 1 : 0;
                var gunDrone=m.GetComponent<BoscaliSummer.Features.Vanguard.Runtime.GlaiveDrone>();
                if (gunDrone != null) state[k + "_phase"]=gunDrone.Phase.ToString();
                if (lead != null) state[k + "_fromLead"] = FastMath.Distance(m.GlobalPosition(), lead.GlobalPosition());
            }
            return state;
        }
    }
}
#endif
