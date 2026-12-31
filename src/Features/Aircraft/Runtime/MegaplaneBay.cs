using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using Cysharp.Threading.Tasks;
using Mirage;
using NuclearOption.MissionEditorScripts;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the parked parasite fighters into the KY-44 Groza prefab: finds the fighter types the trapezes accept and copies
/// their visible meshes into each belly and stern berth.
/// </summary>
internal static class MegaplaneBayTemplate
    {
        internal static readonly string[] Slots = { "F", "A" }, SternSlots = { "S1", "S2" };
        private static readonly Regex Hidden = new Regex("gear|wheel|strut|lg_|tyre|tire|damage|destroy|broken|debris|pilot|ladder|chock", RegexOptions.IgnoreCase),
            HiddenOnDeck = new Regex("damage|destroy|broken|debris|pilot|ladder|chock", RegexOptions.IgnoreCase);

        // Parasite fighters the trapezes are fitted for (FS-12 Revoker, FS-20 Vortex); the loadout picks one per sortie.
        private static readonly string[] FighterKeys = { "Fighter1", "SmallFighter1" };
        internal static List<AircraftDefinition> Fighters { get; } = new List<AircraftDefinition>();

        internal static void Build(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            Fighters.Clear();
            bool Is(AircraftDefinition d, string s) => d.unitPrefab != null && (d.unitPrefab.name == s || d.jsonKey == s || d.unitName == s);
            foreach (string want in FighterKeys)
            {
                AircraftDefinition fighter = null;
                for (int i = 0; i < encyclopedia.aircraft.Count; i++)
                {
                    AircraftDefinition d = encyclopedia.aircraft[i];
                    if (d != null && Is(d, want)) { fighter = d; break; }
                }
                if (fighter == null || Fighters.Contains(fighter)) continue;
                Fighters.Add(fighter);
                foreach (string key in Slots)
                    if (nodes.TryGetValue("FighterSlot_" + key, out Transform slot)) Visual(fighter.unitPrefab, slot, fighter.jsonKey + "_" + key);
                for (int i = 0; i < SternSlots.Length; i++)
                {
                    if (!nodes.TryGetValue("AirDeck_Line_" + (i + 1), out Transform crane)) continue;
                    string name = "FighterSlot_" + SternSlots[i];
                    if (!nodes.TryGetValue(name, out Transform berth))
                    {
                        berth = nodes[name] = new GameObject(name).transform;
                        berth.SetParent(crane.parent, false);
                        berth.localPosition = crane.localPosition;
                    }
                    Visual(fighter.unitPrefab, berth, fighter.jsonKey + "_" + SternSlots[i]);
                }
            }
            if (Fighters.Count == 0) Debug.LogWarning("[Megaplane] no bay fighter found");
            aircraft.gameObject.AddComponent<MegaplaneAirDeck>();
            aircraft.gameObject.AddComponent<MegaplaneBay>();
        }

        private static bool Shown(Transform t, Transform root, Regex hidden)
        {
            for (; t != null; t = t == root ? null : t.parent)
                if (!t.gameObject.activeSelf || hidden.IsMatch(t.name)) return false;
            return true;
        }

        // Hangs the copy by its top with the gear hidden, or with `onWheels` stands it on its gear.
        internal static Transform Visual(GameObject prefab, Transform slot, string key, bool onWheels = false)
        {
            Regex hidden = onWheels ? HiddenOnDeck : Hidden;
            LODGroup[] rawGroups = prefab.GetComponentsInChildren<LODGroup>(true);
            var groups = new List<(LODGroup Source, LOD[] Levels)>(rawGroups.Length);
            var top = new HashSet<Renderer>();
            var lower = new HashSet<Renderer>();
            for (int i = 0; i < rawGroups.Length; i++)
            {
                LOD[] levels = rawGroups[i].GetLODs();
                if (levels.Length == 0) continue;
                groups.Add((rawGroups[i], levels));
                Renderer[] r0 = levels[0].renderers;
                if (r0 != null) for (int k = 0; k < r0.Length; k++) if (r0[k] != null) top.Add(r0[k]);
                for (int l = 1; l < levels.Length; l++)
                {
                    Renderer[] rl = levels[l].renderers;
                    if (rl != null) for (int k = 0; k < rl.Length; k++) if (rl[k] != null) lower.Add(rl[k]);
                }
            }
            var excluded = new HashSet<Renderer>();

            foreach (JetNozzle nozzle in prefab.GetComponentsInChildren<JetNozzle>(true))
            {
                if (nozzle.afterburners == null) continue;
                foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
                {
                    if (stage == null) continue;
                    if (stage.flameRenderer != null) excluded.Add(stage.flameRenderer);
                    if (stage.nozzleGlowRenderer != null) excluded.Add(stage.nozzleGlowRenderer);
                }
            }
            var root = new GameObject("BayFighter_" + key).transform;
            root.SetParent(slot, false);
            root.gameObject.SetActive(false);
            bool draw = !GameManager.IsHeadless;
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            var bounds = new Bounds();
            bool any = false;
            var meshes = new Dictionary<Renderer, Mesh>();
            var copies = new Dictionary<Renderer, MeshRenderer>();
            foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (excluded.Contains(r) || !r.enabled || mf == null || mf.sharedMesh == null || !Shown(r.transform, prefab.transform, hidden)) continue;
                if (draw) meshes.Add(r, mf.sharedMesh);
                if (lower.Contains(r) && !top.Contains(r)) continue;
                Matrix4x4 m = toRoot * r.transform.localToWorldMatrix;
                if (draw) copies.Add(r, CopyRenderer(r, mf.sharedMesh, root, m));
                Bounds b = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) * 2 - 1, (c & 2) - 1, (c & 4) / 2 - 1)));
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; } else bounds.Encapsulate(p);
                }
            }
            root.localPosition = -new Vector3(bounds.center.x, onWheels ? bounds.min.y : bounds.max.y, bounds.center.z);
            // Dedicated servers need the same hook offset for launch and recovery.
            if (draw) CopyLods(prefab.transform, root, toRoot, groups, meshes, copies, excluded, hidden);
            return root;
        }

        private static MeshRenderer CopyRenderer(Renderer source, Mesh mesh, Transform parent, Matrix4x4 pose)
        {
            var go = new GameObject(source.name);
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pose.GetColumn(3), pose.rotation);
            go.transform.localScale = pose.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = source.sharedMaterials;
            return renderer;
        }

        private static void CopyLods(Transform prefab, Transform visual, Matrix4x4 toRoot,
            List<(LODGroup Source, LOD[] Levels)> groups, Dictionary<Renderer, Mesh> meshes,
            Dictionary<Renderer, MeshRenderer> copies, HashSet<Renderer> excluded, Regex hidden)
        {
            var seenInAnyGroup = new HashSet<Renderer>();
            var shared = new HashSet<Renderer>();
            var seenInLevel = new HashSet<Renderer>();
            for (int g = 0; g < groups.Count; g++)
            {
                LOD[] levels = groups[g].Levels;
                var seenInGroup = new HashSet<Renderer>();
                for (int l = 0; l < levels.Length; l++)
                {
                    Renderer[] lr = levels[l].renderers;
                    if (lr == null) continue;
                    for (int rIdx = 0; rIdx < lr.Length; rIdx++)
                    {
                        Renderer r = lr[rIdx];
                        if (r != null && seenInGroup.Add(r) && !seenInAnyGroup.Add(r)) shared.Add(r);
                    }
                }
            }
            var keptLevel = new List<Renderer>();
            foreach (var (source, levels) in groups)
            {
                if (!source.enabled || levels.Length < 2 || !Shown(source.transform, prefab, hidden)) continue;
                var keep = new Renderer[levels.Length][];
                bool valid = true;
                for (int l = 0; l < levels.Length; l++)
                {
                    keptLevel.Clear();
                    seenInLevel.Clear();
                    Renderer[] lr = levels[l].renderers;
                    if (lr != null)
                    {
                        for (int rIdx = 0; rIdx < lr.Length; rIdx++)
                        {
                            Renderer r = lr[rIdx];
                            if (r is MeshRenderer && r != null && r.enabled && !excluded.Contains(r) &&
                                Shown(r.transform, prefab, hidden) && seenInLevel.Add(r))
                                keptLevel.Add(r);
                        }
                    }
                    if (keptLevel.Count == 0) { valid = false; break; }
                    for (int k = 0; k < keptLevel.Count; k++)
                    {
                        Renderer r = keptLevel[k];
                        if (!meshes.ContainsKey(r) || shared.Contains(r)) { valid = false; break; }
                    }
                    if (!valid) break;
                    keep[l] = keptLevel.ToArray();
                }
                if (!valid) continue;

                Matrix4x4 frame = toRoot * source.transform.localToWorldMatrix;
                float size = source.size * Mathf.Max(frame.GetColumn(0).magnitude,
                    Mathf.Max(frame.GetColumn(1).magnitude, frame.GetColumn(2).magnitude));
                if (!(size > 0f) || float.IsInfinity(size)) continue;

                var holder = new GameObject("BayFighterLOD_" + source.name).transform;
                holder.SetParent(visual, false);
                var lods = new LOD[levels.Length];
                for (int i = 0; i < levels.Length; i++)
                {
                    var renderers = new Renderer[keep[i].Length];
                    for (int j = 0; j < renderers.Length; j++)
                    {
                        Renderer r = keep[i][j];
                        if (copies.TryGetValue(r, out MeshRenderer copy)) copy.transform.SetParent(holder, false);
                        else copies.Add(r, copy = CopyRenderer(r, meshes[r], holder, toRoot * r.transform.localToWorldMatrix));
                        renderers[j] = copy;
                    }
                    lods[i] = new LOD(levels[i].screenRelativeTransitionHeight, renderers) { fadeTransitionWidth = levels[i].fadeTransitionWidth };
                }
                var group = holder.gameObject.AddComponent<LODGroup>();
                group.fadeMode = source.fadeMode;
                group.animateCrossFading = source.animateCrossFading;
                group.SetLODs(lods);
                group.localReferencePoint = frame.MultiplyPoint3x4(source.localReferencePoint);
                group.size = size;
            }
        }
    }

    /// <summary>
    /// The Groza's parasite fighter bay in flight: state of each berth, doors and trapeze arms, and on the host launching,
    /// docking and rearming the fighters and picking their loadout.
    /// </summary>
    internal sealed class MegaplaneBay : MonoBehaviour, ICarrierBay
    {
        // Berths 0 and 1 are the belly cells with their trapezes, 2 and 3 hang in the stern bay and go by the air deck.
        internal const int Cells = 2, Count = 4;
        [SerializeField] internal string FighterKey, SternKey;
        /// <summary>A joined carrier pilot's fighter fit; null uses the host's own choice.</summary>
        internal MegaplaneFighterKit? AskedKit;
        private const float DoorOpen = 100f;
        private const float DoorRate = 35f, ArmRate = 22f;
        private const float DeckHoldTime = 1.25f, LaunchWait = 20f, SternLaunchWait = 45f;
        private const float FighterVisualRange = 240f;
        private MeshFilter liner, sternLiner;
        private MegaplaneAirDeck airDeck;
        private Aircraft carrier;
        private int arrivingSlot = -1;
        private float deckSteadyTime, launchDeadline;
        private Quaternion lastDeckRotation;
        private Vector3 remoteTurnRate;
        private bool sampledDeck;
        private bool predictedDeckReady;
        private GlobalPosition predictedDeckPosition;
        private Quaternion predictedDeckRotation;
        private Vector3 predictedDeckVelocity, positionCorrection, predictedTurnRate;
        private readonly List<(Transform t, Quaternion rest, float sign)> doors = new List<(Transform, Quaternion, float)>();
        private readonly Transform[] arms = new Transform[Cells], yokes = new Transform[Cells], visuals = new Transform[Count];
        private readonly float[] armL = new float[Cells];
        internal readonly float[] Arm = new float[Cells];
        internal readonly int[] State = new int[Count];
        internal readonly float[] ReadyAt = new float[Count];
        internal readonly string[] SlotFighterKey = new string[Count];
        internal const float RearmSeconds = 90f;
        private bool launchBothPending;
        internal Aircraft Carrier => carrier;
        internal float Door { get; private set; }
        internal Aircraft[] Released { get; } = new Aircraft[Count];
        internal string DeckHoldReason => UnsafeDeckReason ?? (deckSteadyTime < DeckHoldTime ? "HOLD COURSE AND SPEED" : null);
        internal bool DeckReady => DeckHoldReason == null;
        internal bool CanDrop => DeckReady && BayClearForLaunch && NextReady() >= 0;

        private string UnsafeDeckReason
        {
            get
            {
                if (carrier == null || carrier.disabled || carrier.rb == null || carrier.NetworkHQ == null)
                    return "BAY UNAVAILABLE";
                if (carrier.gearState != LandingGear.GearState.LockedRetracted) return "RAISE LANDING GEAR";
                // Fixed strings per unit system: this runs every physics step, so no formatting here.
                bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
                if (carrier.radarAlt < 200f) return metric ? "CLIMB ABOVE 200 M AGL" : "CLIMB ABOVE 660 FT AGL";
                Vector3 velocity = carrier.rb.linearVelocity;
                float forward = Vector3.Dot(velocity, transform.forward);
                if (!(forward >= 85f && forward <= 185f)) return metric ? "HOLD 306 TO 666 KM/H" : "HOLD 166 TO 359 KT";
                bool steady = Mathf.Abs(velocity.y) < 9f &&
                    Vector3.Angle(transform.up, Vector3.up) < 16f &&
                    DeckTurnRate.sqrMagnitude < .09f * .09f;
                return steady ? null : "HOLD COURSE AND SPEED";
            }
        }

        private Vector3 DeckTurnRate => carrier.LocalSim ? carrier.rb.angularVelocity : remoteTurnRate;
        private bool UsePredictedDeck => !carrier.LocalSim && predictedDeckReady;
        internal Quaternion DeckRotation => UsePredictedDeck ? predictedDeckRotation : carrier.rb.rotation;
        private Vector3 DeckPosition => UsePredictedDeck ? predictedDeckPosition.ToLocalPosition() : carrier.rb.position;

        internal Vector3 DeckLocal(Vector3 point) => Quaternion.Inverse(DeckRotation) * (point - DeckPosition);

        internal Vector3 DeckVelocity(Vector3 point)
        {
            Rigidbody deck = carrier.rb;

            Vector3 center = UsePredictedDeck ? DeckPosition + DeckRotation * deck.centerOfMass : deck.worldCenterOfMass;
            Vector3 offset = Vector3.ClampMagnitude(point - center, 400f);
            Vector3 velocity = UsePredictedDeck ? predictedDeckVelocity + positionCorrection : deck.linearVelocity;
            return velocity + Vector3.Cross(UsePredictedDeck ? predictedTurnRate : DeckTurnRate, offset);
        }

        private void FixedUpdate()
        {
            if (carrier == null || carrier.LocalSim || carrier.rb == null)
            {
                predictedDeckReady = false;
                return;
            }

            Rigidbody deck = carrier.rb;
            var reportedPosition = deck.position.ToGlobalPosition();
            if (!predictedDeckReady || (reportedPosition - predictedDeckPosition).sqrMagnitude > 200f * 200f)
            {
                predictedDeckPosition = reportedPosition;
                predictedDeckRotation = deck.rotation;
                predictedDeckVelocity = deck.linearVelocity;
                positionCorrection = predictedTurnRate = Vector3.zero;
                predictedDeckReady = true;
                return;
            }

            float dt = Time.fixedDeltaTime;
            predictedDeckVelocity = Vector3.Lerp(predictedDeckVelocity, deck.linearVelocity, 1f - Mathf.Exp(-8f * dt));
            GlobalPosition next = predictedDeckPosition + predictedDeckVelocity * dt;
            Vector3 correction = Vector3.ClampMagnitude((reportedPosition - next) * 1.6f, 11f);
            positionCorrection = Vector3.Lerp(positionCorrection, correction, 1f - Mathf.Exp(-4f * dt));
            predictedDeckPosition = next + positionCorrection * dt;

            Quaternion previous = predictedDeckRotation;
            predictedDeckRotation = Quaternion.Slerp(previous, deck.rotation, 1f - Mathf.Exp(-8f * dt));
            predictedTurnRate = AngularChange(previous, predictedDeckRotation, dt);
        }

        private void SampleDeckRotation(float dt)
        {
            Quaternion rotation = transform.rotation;
            if (!carrier.LocalSim && sampledDeck && dt > 0f)
            {
                Vector3 sample = AngularChange(lastDeckRotation, rotation, dt);
                remoteTurnRate = Vector3.Lerp(remoteTurnRate, sample, 1f - Mathf.Exp(-8f * dt));
            }
            sampledDeck = true;
            lastDeckRotation = rotation;
        }

        private static Vector3 AngularChange(Quaternion before, Quaternion after, float dt)
        {
            (after * Quaternion.Inverse(before)).ToAngleAxis(out float angle, out Vector3 axis);
            float delta = Mathf.DeltaAngle(0f, angle);
            return Mathf.Abs(delta) > .001f ? axis * (delta * Mathf.Deg2Rad / dt) : Vector3.zero;
        }

        private bool BayClearForLaunch
        {
            get
            {
                foreach (int state in State) if (state == 1 || state >= 3) return false;
                return true;
            }
        }

        private bool Launching
        {
            get
            {
                foreach (int state in State) if (state == 1) return true;
                return false;
            }
        }

        private int NextReady()
        {
            for (int i = 0; i < Count; i++) if (LaunchReady(i)) return i;
            return -1;
        }

        internal bool Fitted(int slot) => slot < Cells ? FighterKey != null && arms[slot] != null && yokes[slot] != null : SternKey != null && airDeck != null;
        private bool LaunchReady(int slot) => State[slot] == 0 && Time.time >= ReadyAt[slot] && HasMount(slot);
        internal bool HasMount(int slot) => Fitted(slot) && visuals[slot] != null &&
            visuals[slot].IsChildOf(transform);

        internal bool CanRecall(int slot)
        {
            if (carrier == null || !carrier.IsServer || carrier.disabled || carrier.rb == null ||
                Launching || State[slot] != 2 || !HasMount(slot)) return false;
            Aircraft fighter = Released[slot];

            return MegaplaneCapture.CanGuide(fighter) && fighter.NetworkHQ == carrier.NetworkHQ &&
                !fighter.TryGetComponent(out MegaplaneCapture _) && !MegaplaneCapture.OutOfReach(this, fighter);
        }

        // Every fitted fighter type per slot (BayFighter_<unit key>_<slot>); the loadout's BELLY BAY and CARGO HOLD rows pick one each.
        private readonly Dictionary<string, Transform>[] fleet =
        {
            new Dictionary<string, Transform>(), new Dictionary<string, Transform>(), new Dictionary<string, Transform>(), new Dictionary<string, Transform>(),
        };
        private bool cached, configured;

        private void Cache()
        {
            if (cached) return;
            cached = true;
            carrier = GetComponent<Aircraft>();
            var all = new Dictionary<string, Transform>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (!all.ContainsKey(t.name)) all.Add(t.name, t);
                if (t.name.StartsWith("FighterDoor_"))
                    doors.Add((t, t.localRotation, t.name.EndsWith("_L") ? -1f : 1f));
            }
            airDeck = GetComponent<MegaplaneAirDeck>();
            if (all.TryGetValue("FighterBay_Liner", out Transform hangar)) liner = hangar.GetComponent<MeshFilter>();
            if (all.TryGetValue("Hold_Liner", out Transform stern)) sternLiner = stern.GetComponent<MeshFilter>();
            for (int i = 0; i < Count; i++)
            {
                string k = i < Cells ? MegaplaneBayTemplate.Slots[i] : MegaplaneBayTemplate.SternSlots[i - Cells];
                string suffix = "_" + k;
                foreach (KeyValuePair<string, Transform> kv in all)
                    if (kv.Key.StartsWith("BayFighter_") && kv.Key.EndsWith(suffix))
                        fleet[i][kv.Key.Substring("BayFighter_".Length, kv.Key.Length - "BayFighter_".Length - suffix.Length)] = kv.Value;
                if (i >= Cells) continue;
                all.TryGetValue("TrapezeArm_" + k, out arms[i]);
                all.TryGetValue("TrapezeYoke_" + k, out yokes[i]);
                armL[i] = arms[i] != null && yokes[i] != null ? Vector3.Distance(yokes[i].localPosition, arms[i].localPosition) : 9f;
            }
        }

        private void Awake()
        {
            Cache();
            if (!configured)
            {
                Configure(null);
                ConfigureStern(null);
            }
            MegaplaneNet.Register(this);
        }

        // Fits the trapezes, or the stern berths, with a pair of this fighter type, or empties them (null): an empty bay switches itself off.
        internal void Configure(string fighterKey) => Fit(ref FighterKey, 0, Cells, fighterKey);

        internal void ConfigureStern(string fighterKey) => Fit(ref SternKey, Cells, Count, fighterKey);

        private void Fit(ref string fitted, int from, int to, string fighterKey)
        {
            Cache();
            configured = true;
            if (fitted != null)
            {
                arrivingSlot = -1;
                if (from == 0)
                {
                    Door = 0f;
                    foreach ((Transform leaf, Quaternion rest, float _) in doors)
                        if (leaf != null) leaf.localRotation = rest;
                }
                for (int i = from; i < to; i++)
                {
                    // This native refit supersedes any approach. Its loadout update carries the new bay state.
                    State[i] = 2;
                    if (Released[i] != null && Released[i].TryGetComponent(out MegaplaneCapture approach)) approach.Cancel();
                    Released[i] = null;
                    if (i >= Cells) continue;
                    Arm[i] = 0f;
                    if (arms[i] == null || yokes[i] == null) continue;
                    arms[i].localRotation = Quaternion.identity;
                    yokes[i].localPosition = arms[i].localPosition + Vector3.back * armL[i];
                }
            }
            fitted = fighterKey != null && fleet[from].ContainsKey(fighterKey) ? fighterKey : null;
            for (int i = from; i < to; i++)
            {
                foreach (Transform v in fleet[i].Values) if (v != null) v.gameObject.SetActive(false);
                SlotFighterKey[i] = fitted;
                visuals[i] = fitted != null && fleet[i].TryGetValue(fitted, out Transform fit) ? fit : null;
                State[i] = visuals[i] != null ? 0 : 2;
                ReadyAt[i] = 0f;
            }
            if (from == Cells && airDeck != null) { airDeck.Stow(); airDeck.Halt(); }
            enabled = FighterKey != null || SternKey != null;
            if (enabled) RefreshVisuals();
        }

        private void OnDestroy()
        {
            foreach (Aircraft fighter in Released)
                if (fighter != null && fighter.TryGetComponent(out MegaplaneCapture capture)) capture.Cancel();
            MegaplaneNet.Unregister(this);
        }

        private void SetSlot(int slot, int value)
        {
            State[slot] = value;
            RefreshVisuals();
            if (carrier != null && carrier.IsServer)
                MegaplaneNet.Broadcast(carrier.persistentID.Id, MegaplaneWire.StateIndex(slot), (byte)value);
        }

        internal void RemoteState(int slot, byte value)
        {
            if (carrier != null && carrier.IsServer || slot < 0 || slot >= Count || value > 4) return;
            if (State[slot] == value) return;
            State[slot] = value;
            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            if (GameManager.IsHeadless) return;
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameras != null && cameras.mainCamera != null ? cameras.mainCamera : Camera.main;
            Vector3 eye = camera != null ? camera.transform.position : Vector3.zero;
            bool canSeeBay = camera != null && (Door > .05f || Within(liner, eye));
            bool canSeeStern = camera != null && (airDeck != null && airDeck.Open || Within(sternLiner, eye));
            for (int i = 0; i < visuals.Length; i++)
            {
                Transform visual = visuals[i];
                if (visual == null) continue;
                bool visible = (i < Cells ? canSeeBay : canSeeStern) && State[i] != 2 && State[i] != 3 &&
                    (visual.position - eye).sqrMagnitude <= FighterVisualRange * FighterVisualRange;
                if (visual.gameObject.activeSelf != visible) visual.gameObject.SetActive(visible);
            }
        }

        private static bool Within(MeshFilter room, Vector3 eye) => room != null && room.sharedMesh != null &&
            room.sharedMesh.bounds.Contains(room.transform.InverseTransformPoint(eye));

        internal bool Drop(int slot = -1)
        {
            if (carrier == null || !carrier.IsServer || !CanDrop) return false;
            if (slot < 0) slot = NextReady();
            if (slot < 0 || slot >= Count || !LaunchReady(slot)) return false;
            launchDeadline = Time.time + (slot < Cells ? LaunchWait : SternLaunchWait);
            SetSlot(slot, 1);
            return true;
        }

        internal bool DropBoth()
        {
            if (carrier == null || !carrier.IsServer || !CanDrop) return false;
            if (!Drop()) return false;
            launchBothPending = NextReady() >= 0;
            return true;
        }

        internal int TaskToTargets()
        {
            if (carrier == null || !carrier.IsServer || carrier.disabled || carrier.weaponManager == null) return 0;
            List<Unit> source = carrier.weaponManager.GetTargetList();
            if (source == null || source.Count == 0) return 0;

            int tasked = 0;
            for (int i = 0; i < Released.Length; i++)
            {
                Aircraft fighter = Released[i];
                if (fighter == null || fighter.disabled || fighter.NetworkHQ != carrier.NetworkHQ || fighter.weaponManager == null) continue;
                if (AssignHostileTargets(fighter, source, carrier.NetworkHQ) > 0) tasked++;
            }
            return tasked;
        }

        internal static int AssignHostileTargets(Aircraft fighter, List<Unit> source, FactionHQ hq)
        {
            if (fighter == null || fighter.weaponManager == null || source == null || source.Count == 0) return 0;
            List<Unit> dest = fighter.weaponManager.GetTargetList();
            if (dest == null) return 0;
            int added = 0;
            for (int i = 0; i < source.Count; i++)
            {
                Unit t = source[i];
                if (t == null || t.disabled || t == fighter || (hq != null && t.NetworkHQ == hq)) continue;
                if (!dest.Contains(t))
                {
                    dest.Add(t);
                    added++;
                }
            }
            return added;
        }

        internal int OpenDockSlots()
        {
            if (carrier == null || !carrier.IsServer || carrier.disabled || carrier.rb == null || !enabled || Launching) return 0;
            int open = 0;
            for (int i = 0; i < Count; i++)
                if (State[i] == 2 && Fitted(i)) open++;
            return open;
        }

        internal int FindDockSlot(Aircraft fighter)
        {
            if (carrier == null || !carrier.IsServer || carrier.disabled || carrier.rb == null || !enabled || Launching) return -1;
            if (!MegaplaneCapture.CanGuide(fighter) || fighter.NetworkHQ != carrier.NetworkHQ ||
                fighter.TryGetComponent(out MegaplaneCapture _)) return -1;
            string key = fighter.definition != null ? fighter.definition.jsonKey : null;
            if (string.IsNullOrEmpty(key)) return -1;

            for (int i = 0; i < Count; i++)
                if (State[i] == 2 && Released[i] == fighter && Fitted(i) && fleet[i].ContainsKey(key))
                    return i;
            for (int i = 0; i < Count; i++)
                if (State[i] == 2 && (Released[i] == null || Released[i].disabled) && Fitted(i) && fleet[i].ContainsKey(key))
                    return i;
            for (int i = 0; i < Count; i++)
                if (State[i] == 2 && Fitted(i) && fleet[i].ContainsKey(key))
                    return i;
            return -1;
        }

        internal bool CanDockAircraft(Aircraft fighter) => FindDockSlot(fighter) >= 0;

        bool ICarrierBay.TryReadBay(out CarrierBayStatus status)
        {
            status = default;
            if (!TryGetComponent(out MegaplaneBayOperations operations)) return false;
            status = MegaplaneBayControls.Read(this, operations);
            return true;
        }

        void ICarrierBay.RequestBay(CarrierBayAction action) => MegaplaneBayControls.Request(carrier, action);
        int ICarrierBay.OpenDockSlots() => OpenDockSlots();
        bool ICarrierBay.CanDockAircraft(Aircraft fighter) => CanDockAircraft(fighter);
        bool ICarrierBay.DockAircraft(Aircraft fighter) => DockFighter(fighter, returnToWing: true);

        internal bool DockFighter(Aircraft fighter, bool returnToWing = true)
        {
            int slot = FindDockSlot(fighter);
            if (slot < 0) return false;
            string key = fighter.definition.jsonKey;
            if (!fleet[slot].TryGetValue(key, out Transform fit) || fit == null) return false;
            launchBothPending = false;
            if (visuals[slot] != null && visuals[slot] != fit) visuals[slot].gameObject.SetActive(false);
            visuals[slot] = fit;
            SlotFighterKey[slot] = key;
            Released[slot] = fighter;
            if (!fighter.gameObject.AddComponent<MegaplaneCapture>().Begin(this, slot, false, returnToWing))
                return false;
            SetSlot(slot, 3);
            return true;
        }

        internal int Recall()
        {
            launchBothPending = false;
            int n = 0;
            for (int i = 0; i < Count; i++)
            {
                if (!CanRecall(i) || !Released[i].gameObject.AddComponent<MegaplaneCapture>().Begin(this, i, false, returnToWingOnAbort: false)) continue;
                SetSlot(i, 3);
                n++;
            }
            return n;
        }

        internal int WaveOff()
        {
            launchBothPending = false;
            if (carrier == null || !carrier.IsServer || carrier.disabled) return 0;
            int n = 0;
            for (int i = 0; i < State.Length; i++)
                if (State[i] == 3 && Released[i] != null && Released[i].TryGetComponent(out MegaplaneCapture capture) &&
                    capture.WaveOff()) n++;
            return n;
        }

        private bool LaunchLaneClear(int slot)
        {
            for (int i = 0; i < Count; i++)
            {
                Aircraft fighter = Released[i];
                if (i != slot && fighter != null && !fighter.disabled && fighter.TryGetComponent(out MegaplaneCapture departure) &&
                    departure.Departing && !departure.BelowLaunchLane) return false;
            }
            return true;
        }

        internal Vector3 HookPoint(int slot) => visuals[slot].position;

        internal bool CanEnter(int slot)
        {
            if (!DeckReady || !(slot < Cells ? Door >= DoorOpen - .5f && Arm[slot] >= 89.5f : airDeck.Waiting(slot))) return false;
            if (arrivingSlot < 0) arrivingSlot = slot;
            return arrivingSlot == slot;
        }

        internal void ClearApproach(int slot)
        {
            if (arrivingSlot == slot) arrivingSlot = -1;
        }

        internal void CancelCapture(int slot)
        {
            if (carrier == null || !carrier.IsServer || State[slot] != 3) return;
            ClearApproach(slot);
            SetSlot(slot, 2);
        }

        internal bool Latch(int slot, Aircraft fighter)
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (carrier == null || !carrier.IsServer || fighter == null || Released[slot] != fighter ||
                State[slot] != 3 || !CanEnter(slot) || spawner == null || !spawner.IsServer) return false;
            SetSlot(slot, 4);
            Released[slot] = null;
            spawner.ServerObjectManager.Destroy(fighter.gameObject);
            return true;
        }

        private void Update()
        {
            if (carrier == null) return;
            float dt = Time.deltaTime;
            SampleDeckRotation(dt);
            deckSteadyTime = UnsafeDeckReason == null ? Mathf.Min(DeckHoldTime, deckSteadyTime + dt) : 0f;
            KeyboardShortcut key = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.DropFighterKey.Value : KeyboardShortcut.Empty;
            bool mine = !InputFieldChecker.InsideInputField && GameManager.GetLocalAircraft(out Aircraft me) && me == carrier;
            if (mine && key.MainKey != KeyCode.None && key.IsDown())
                MegaplaneBayControls.Request(carrier, CarrierBayAction.Launch);
            KeyboardShortcut recall = MegaplaneSettings.Current != null ? MegaplaneSettings.Current.RecallFighterKey.Value : KeyboardShortcut.Empty;
            if (mine && recall.MainKey != KeyCode.None && recall.IsDown())
                MegaplaneBayControls.Request(carrier, CarrierBayAction.Recall);
            if (carrier.IsServer)
            {
                if (carrier.disabled)
                {
                    launchBothPending = false;
                    for (int i = 0; i < Released.Length; i++)
                        if (Released[i] != null && Released[i].TryGetComponent(out MegaplaneCapture approach))
                            approach.Cancel();
                }
                for (int i = 0; i < State.Length; i++)
                {
                    if (State[i] == 3 && (Released[i] == null || Released[i].disabled || !HasMount(i))) CancelCapture(i);
                    if (State[i] == 1 && (carrier.disabled || !HasMount(i) || Time.time > launchDeadline))
                    {
                        launchBothPending = false;
                        SetSlot(i, 0);
                    }
                }
                if (launchBothPending && CanDrop)
                {
                    int next = NextReady();
                    if (LaunchLaneClear(next))
                    {
                        Drop(next);
                        launchBothPending = NextReady() >= 0;
                    }
                }
                // Nobody presses the launch key on an AI carrier, so it scrambles once it has a hostile target.
                if (carrier.Player == null && CanDrop && MegaplaneBayControls.HasHostileTarget(carrier)) DropBoth();
            }
            bool busy = launchBothPending && (LaunchReady(0) || LaunchReady(1)) || State[0] == 1 || State[1] == 1 || State[0] >= 3 || State[1] >= 3 || Arm[0] > 0.5f || Arm[1] > 0.5f;
            Door = Mathf.MoveTowards(Door, busy ? DoorOpen : 0f, DoorRate * dt);
            foreach ((Transform t, Quaternion rest, float sign) in doors) t.localRotation = rest * Quaternion.AngleAxis(sign * Door, Vector3.forward);
            for (int i = 0; i < Cells; i++)
            {
                if (!Fitted(i)) continue;
                float target = (State[i] == 1 || State[i] == 3) && Door >= DoorOpen - 0.5f ? 90f : 0f;
                Arm[i] = Mathf.MoveTowards(Arm[i], target, ArmRate * dt);
                Quaternion swing = Quaternion.AngleAxis(-Arm[i], Vector3.right);
                arms[i].localRotation = swing;
                yokes[i].localPosition = arms[i].localPosition + swing * (Vector3.back * armL[i]);
                if (State[i] == 1 && Arm[i] >= 90f && carrier.IsServer && DeckReady && LaunchLaneClear(i)) Release(i);
                if (State[i] == 4 && Arm[i] <= 0f && carrier.IsServer) Rearm(i);
            }
            if (airDeck != null && carrier.disabled) airDeck.Halt();
            else if (SternKey != null && airDeck != null)
            {
                airDeck.Step(dt);
                for (int i = Cells; i < Count && carrier.IsServer; i++)
                {
                    if (State[i] == 1 && airDeck.Hanging(i) && DeckReady && LaunchLaneClear(i)) Release(i);
                    else if (State[i] == 4 && airDeck.Stowed(i)) Rearm(i);
                }
            }
            RefreshVisuals();
        }

        private void Rearm(int slot)
        {
            ReadyAt[slot] = Time.time + RearmSeconds;
            ClearApproach(slot);
            SetSlot(slot, 0);
        }

        private void Release(int i)
        {
            Transform v = visuals[i];
            Vector3 position = v.position;
            Quaternion rotation = v.rotation;
            Vector3 up = carrier.transform.up;
            if (UsePredictedDeck)
            {
                position = DeckPosition + DeckRotation * transform.InverseTransformPoint(position);
                rotation = DeckRotation * Quaternion.Inverse(transform.rotation) * rotation;
                up = DeckRotation * Vector3.up;
            }
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            string spawnKey = !string.IsNullOrEmpty(SlotFighterKey[i]) ? SlotFighterKey[i] : FighterKey;
            if (spawner == null || !spawner.IsServer || string.IsNullOrEmpty(spawnKey) ||
                !(Encyclopedia.Lookup.TryGetValue(spawnKey, out UnitDefinition unit) && unit is AircraftDefinition def))
            {
                SetSlot(i, 0);
                return;
            }
            Loadout loadout = SelectFighterLoadout(def, carrier.NetworkHQ, AskedKit ?? MegaplanePresets.CurrentFighterKit, out float fuel);
            LiveryKey livery = SelectFighterLivery(def, carrier.NetworkHQ);
            Aircraft fighter = spawner.SpawnAircraft(null, def.unitPrefab, loadout, fuel, livery, position.ToGlobalPosition(), rotation,
                DeckVelocity(position) - up * 7f, null, carrier.NetworkHQ, null, 0.85f, 0.85f);
            if (fighter == null)
            {
                SetSlot(i, 0);
                return;
            }
            try
            {
                fighter.SetGear(LandingGear.GearState.LockedRetracted);
                if (!fighter.Ignition) fighter.CmdToggleIgnition();
            }
            catch (Exception ex) { ModLog.WarnOnce("MegaplaneBay.FighterLaunchSetup", ex); }
            Released[i] = fighter;
            SetSlot(i, 2);
            fighter.gameObject.AddComponent<MegaplaneCapture>().Begin(this, i, true);
        }

        // Courier-inspired parasite fighter loadout selection: honours the Carrier Groza's selected Fighter Fit
        // (Standard / CAP / Strike) and falls back cleanly to hardpoint defaults when a fighter lacks StandardLoadouts.
        internal static Loadout SelectFighterLoadout(AircraftDefinition def, FactionHQ hq, MegaplaneFighterKit kit, out float fuel)
        {
            fuel = 1f;
            StandardLoadout[] options = def.aircraftParameters != null ? def.aircraftParameters.StandardLoadouts : null;
            if (options != null && options.Length > 0)
            {
                StandardLoadout best = null;
                float bestScore = float.NegativeInfinity;
                for (int i = 0; i < options.Length; i++)
                {
                    StandardLoadout opt = options[i];
                    if (opt == null || opt.disabled || opt.loadout == null) continue;
                    if (kit == MegaplaneFighterKit.Standard)
                    {
                        fuel = opt.FuelRatio > 0f ? opt.FuelRatio : 1f;
                        return opt.loadout;
                    }
                    float score = ScoreLoadoutForKit(opt.loadout, kit, hq);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = opt;
                    }
                }
                if (best != null)
                {
                    fuel = best.FuelRatio > 0f ? best.FuelRatio : 1f;
                    return best.loadout;
                }
            }
            return BuildFallbackFighterLoadout(def, kit, hq);
        }

        private static float ScoreLoadoutForKit(Loadout loadout, MegaplaneFighterKit kit, FactionHQ hq)
        {
            if (loadout == null || loadout.mounts == null) return -1000f;
            float score = 0f;
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                WeaponMount m = loadout.mounts[i].WeaponMount;
                if (m == null || m.info == null) continue;
                if (hq != null && !WeaponChecker.MountAllowedHQ(m, hq)) return -1000f;
                if (m.info.nuclear) score -= 50f;
                if (kit == MegaplaneFighterKit.Cap)
                    score += m.info.effectiveness.antiAir * 3f - m.info.effectiveness.antiSurface * .5f;
                else if (kit == MegaplaneFighterKit.Strike)
                    score += m.info.effectiveness.antiSurface * 3f + (m.info.bomb ? 2f : 0f);
            }
            return score;
        }

        private static Loadout BuildFallbackFighterLoadout(AircraftDefinition def, MegaplaneFighterKit kit, FactionHQ hq)
        {
            if (def.unitPrefab == null) return null;
            Aircraft template = def.unitPrefab.GetComponent<Aircraft>();
            if (template == null || template.weaponManager == null || template.weaponManager.hardpointSets == null) return null;
            HardpointSet[] sets = template.weaponManager.hardpointSets;
            var result = new Loadout(new List<Loadout.Mount>(sets.Length));
            for (int i = 0; i < sets.Length; i++)
            {
                WeaponMount pick = null;
                List<WeaponMount> opts = sets[i] != null ? sets[i].weaponOptions : null;
                if (opts != null)
                {
                    int nonNullCount = 0;
                    WeaponMount sole = null;
                    float bestScore = float.NegativeInfinity;
                    for (int j = 0; j < opts.Count; j++)
                    {
                        WeaponMount m = opts[j];
                        if (m == null || m.info == null || m.info.nuclear) continue;
                        if (hq != null && !WeaponChecker.MountAllowedHQ(m, hq)) continue;
                        nonNullCount++;
                        sole = m;
                        float s = 0f;
                        if (m.info.gun) s = 10f;
                        else if (kit == MegaplaneFighterKit.Cap) s = m.info.effectiveness.antiAir * 4f - m.info.effectiveness.antiSurface;
                        else if (kit == MegaplaneFighterKit.Strike) s = m.info.effectiveness.antiSurface * 4f + (m.info.bomb ? 2f : 0f);
                        else s = m.info.effectiveness.antiAir * 2f + m.info.effectiveness.antiSurface;
                        if (s > bestScore) { bestScore = s; pick = m; }
                    }
                    if (nonNullCount == 1) pick = sole;
                }
                result.mounts.Add(Loadout.Mount.FromWeaponMountSafe(pick));
            }
            return result;
        }

        internal static LiveryKey SelectFighterLivery(AircraftDefinition def, FactionHQ hq)
        {
            if (def == null || def.aircraftParameters == null || hq == null || hq.faction == null) return default;
            try
            {
                var list = new List<(LiveryKey key, string name)>();
                LoadoutSelector.GetLiveryOptions(list, def, hq.faction.factionName, true);
                if (list.Count > 0) return list[0].key;
            }
            catch (Exception ex) { ModLog.WarnOnce("MegaplaneBay.SelectFighterLivery", ex); }
            return default;
        }
    }
    /// <summary>
    /// Datalink autopilot on one AI fighter, run by the host: flies it clear of the Groza after launch, or home through marshal
    /// and line-up into its belly or stern berth, with wave-off.
    /// </summary>
[DefaultExecutionOrder(200)]

    internal sealed class MegaplaneCapture : MonoBehaviour
    {
        private const int Marshal = 0, Lineup = 1, Rise = 2, Settle = 3, Clear = 4;
        private const float GateBack = 340f, GateBelow = 82f, Under = 29f;
        // The stern car catches from behind: a level run in between the booms, over the cushions, then down on them.
        private static readonly Vector3 SternRun = new Vector3(0f, 2.2f, -34f), SternOver = new Vector3(0f, .9f, 0f);
        private const float MaxRecoveryTime = 400f, DeckGraceTime = .85f, Reach = 25000f;
        private MegaplaneBay bay;
        private int slot, simplifiedFrame;
        private Aircraft self;
        private Pilot pilot;
        private DatalinkPilot datalink;
        private PilotBaseState previous;
        private bool guiding, wasComplex, launch, departed, wavedOff, latched, finished, hasDriveSample, corridorActive, returnToWing;
        private Vector3 launchPoint, relativeVelocity, lastDriveVelocity, velocityDisturbance;
        private float started, phaseStarted, settled, deckUnsteadyTime;
        private readonly List<(Collider Fighter, Collider Carrier)> ignoredColliders = new List<(Collider, Collider)>();
        internal int Phase { get; private set; }
        private bool Stern => slot >= MegaplaneBay.Cells;
        internal bool Departing => launch && !finished;
        internal bool BelowLaunchLane => departed;

        private void Awake() => self = GetComponent<Aircraft>();
        private void OnDisable() => RestorePilot();

        internal static bool FlyingCapture(Aircraft fighter) =>
            fighter.TryGetComponent(out MegaplaneCapture capture) && capture.guiding;

        internal static bool CanGuide(Aircraft fighter) => fighter != null && fighter.rb != null && !fighter.rb.isKinematic &&
            fighter.IsServer && fighter.LocalSim && !fighter.disabled && fighter.Player == null;

        // Too far off or too low to be flown home by datalink.
        internal static bool OutOfReach(MegaplaneBay bay, Aircraft fighter) =>
            fighter.radarAlt < 95f || bay.DeckLocal(fighter.rb.position).sqrMagnitude > Reach * Reach;

        internal bool Begin(MegaplaneBay owner, int index, bool departing, bool returnToWingOnAbort = false)
        {
            if (!CanGuide(self))
            {
                Destroy(this);
                return false;
            }
            bay = owner;
            slot = index;
            launch = departing;
            returnToWing = returnToWingOnAbort;
            started = phaseStarted = Time.time;
            launchPoint = bay.transform.InverseTransformPoint(bay.HookPoint(slot));
            if (launch) SetBayCollisionIgnored(true);
            return true;
        }

        internal bool WaveOff()
        {
            if (launch || finished || wavedOff || latched || bay == null || bay.Carrier == null ||
                bay.Carrier.rb == null || !CanGuide(self)) return false;
            wavedOff = true;
            Vector3 local = bay.DeckLocal(self.rb.position);
            if (Phase == Marshal && (local.sqrMagnitude > 280f * 280f || local.y < -70f)) Cancel();
            else ChangePhase(Clear);
            return true;
        }

        internal void Cancel()
        {
            if (finished) return;
            finished = true;
            RestorePilot();
            Aircraft fighter = self;
            Aircraft carrierAc = bay != null ? bay.Carrier : null;
            bool shouldRejoinWing = !launch && !latched && returnToWing;
            if (!launch && !latched && bay != null) bay.CancelCapture(slot);
            Destroy(this);
            if (shouldRejoinWing && fighter != null && !fighter.disabled && carrierAc != null && !carrierAc.disabled &&
                GameManager.GetLocalAircraft(out Aircraft localAc) && localAc == carrierAc)
                WingRosterState.AutoAdoptFighter?.Invoke(fighter);
        }

        private void FixedUpdate()
        {
            if (finished || latched) return;
            if (bay == null || bay.Carrier == null || bay.Carrier.disabled || bay.Carrier.rb == null || !CanGuide(self) ||
                !bay.HasMount(slot) || bay.Released[slot] != self ||
                self.NetworkHQ != bay.Carrier.NetworkHQ || (!launch && bay.State[slot] != 3) ||
                (guiding && (pilot == null || pilot.dead || pilot.currentState != datalink)))
            {
                Cancel();
                return;
            }

            Rigidbody body = self.rb;
            Transform deck = bay.transform;
            if (!guiding && !TakePilot(body))
            {
                if (Time.time - started > 1f) Cancel();
                return;
            }

            Quaternion deckRotation = bay.DeckRotation;
            Vector3 actual = bay.DeckLocal(body.position);
            float relativeSpeedSquared = (body.linearVelocity - bay.DeckVelocity(body.position)).sqrMagnitude;
            Vector3 hook = deck.InverseTransformPoint(bay.HookPoint(slot));
            if (launch)
            {
                Depart(body, actual);
                return;
            }

            float elapsed = Time.time - started;
            if (self.radarAlt < 95f || (Phase == Marshal && (elapsed > MaxRecoveryTime || OutOfReach(bay, self))))
            {
                Cancel();
                return;
            }
            if (Phase >= Lineup && Phase <= Settle)
            {
                deckUnsteadyTime = bay.DeckReady ? 0f : deckUnsteadyTime + Time.fixedDeltaTime;
                if (deckUnsteadyTime > DeckGraceTime || Time.time - phaseStarted > 45f ||
                    (Phase >= (Stern ? Settle : Rise) && new Vector2(actual.x - hook.x, actual.z - hook.z).sqrMagnitude > 7f * 7f))
                    ChangePhase(Clear);
            }
            else deckUnsteadyTime = 0f;

            // Keep bay/keel collisions suppressed during final rise, capture, and immediate wave-off exit.
            bool needCorridor = Phase == Rise || Phase == Settle || (Phase == Clear && (Stern ? actual.z > hook.z - 40f : actual.y > hook.y - 25f));
            SetBayCollisionIgnored(needCorridor);

            Vector3 gate = Stern ? new Vector3(0f, hook.y + SternRun.y, hook.z - GateBack) : new Vector3(slot == 0 ? -84f : 84f, hook.y - GateBelow, -GateBack);
            switch (Phase)
            {
                case Marshal:
                    Vector3 aim = gate;

                    if (actual.z > -156f && actual.z < 164f && Mathf.Abs(actual.x) < 180f && actual.y > -60f)
                        aim = new Vector3(Mathf.Sign(gate.x) * 190f, actual.y > 22f ? Mathf.Max(actual.y, 55f) : -76f, actual.z);
                    Guide(body, aim - actual, .12f, Mathf.Clamp((aim - actual).magnitude * .04f, 105f, 220f), 15f, false);
                    if ((gate - actual).sqrMagnitude < 15f * 15f && relativeSpeedSquared < 12f * 12f &&
                        Quaternion.Angle(body.rotation, deckRotation) < 14f && bay.CanEnter(slot))
                        ChangePhase(Lineup);
                    break;
                case Lineup:
                    Vector3 under = hook + (Stern ? SternRun : Vector3.down * Under) - actual;
                    Guide(body, under, .32f, 23f, 8f, true);
                    if (under.sqrMagnitude < 2.5f * 2.5f && relativeSpeedSquared < 4f * 4f &&
                        Quaternion.Angle(body.rotation, deckRotation) < 7f)
                        ChangePhase(Rise);
                    break;
                case Rise:
                    Vector3 rise = hook + (Stern ? SternOver : Vector3.down * 1.3f) - actual;
                    Guide(body, rise, .65f, 3.8f, 3.2f, true);
                    if (rise.sqrMagnitude < 1.4f * 1.4f && relativeSpeedSquared < 2.6f * 2.6f)
                        ChangePhase(Settle);
                    break;
                case Settle:
                    Vector3 contact = hook - actual;
                    Guide(body, contact, 1.1f, 1.9f, 2.8f, true);
                    bool aligned = contact.sqrMagnitude <= 1.15f * 1.15f &&
                        relativeSpeedSquared < 1.5f * 1.5f && Quaternion.Angle(body.rotation, deckRotation) < 4f;
                    settled = aligned ? settled + Time.fixedDeltaTime : 0f;
                    if (settled >= .45f)
                    {
                        latched = true;
                        if (!bay.Latch(slot, self))
                        {
                            latched = false;
                            ChangePhase(Clear);
                        }
                    }
                    break;
                case Clear:
                    Vector3 clear = Stern ? (actual.z > hook.z - 60f ? new Vector3(0f, hook.y + SternRun.y, hook.z - 90f) : gate) : actual.y > hook.y - 27f
                        ? new Vector3(actual.x, hook.y - 38f, Mathf.Min(actual.z, hook.z - 10f))
                        : gate;
                    Guide(body, clear - actual, .32f, 29f, 8f, false);
                    if (Stern ? actual.z < hook.z - 115f : actual.y < hook.y - 34f && actual.z < -216f)
                    {
                        bay.ClearApproach(slot);
                        if (wavedOff || elapsed > MaxRecoveryTime) Cancel();
                        else ChangePhase(Marshal);
                    }
                    break;
            }
        }

        private void Depart(Rigidbody body, Vector3 actual)
        {
            departed |= actual.y <= launchPoint.y - 22f;
            SetBayCollisionIgnored(!departed);
            float outboard = slot % 2 == 0 ? -60f : 60f;
            Vector3 aim = launchPoint + (departed ? new Vector3(outboard, -42f, 226f) : new Vector3(0f, -30f, 12f));
            Guide(body, aim - actual, .45f, departed ? 39f : 12f, 9f, false);
            if (departed && (actual.z > launchPoint.z + 181f || Time.time - started > 17f))
            {
                Aircraft launched = self;
                Aircraft carrierAc = bay != null ? bay.Carrier : null;
                if (carrierAc != null && carrierAc.weaponManager != null)
                    MegaplaneBay.AssignHostileTargets(launched, carrierAc.weaponManager.GetTargetList(), carrierAc.NetworkHQ);
                Cancel();
                if (launched != null && !launched.disabled && carrierAc != null && !carrierAc.disabled &&
                    GameManager.GetLocalAircraft(out Aircraft localAc) && localAc == carrierAc)
                    WingRosterState.AutoAdoptFighter?.Invoke(launched);
            }
        }

        private void SetBayCollisionIgnored(bool ignore)
        {
            if (ignore == corridorActive) return;
            if (ignore)
            {
                if (self == null || bay == null || bay.Carrier == null) return;
                corridorActive = true;
                List<Collider> fighterColliders = AircraftParts.Find<Collider>(self);
                List<Collider> carrierColliders = AircraftParts.Find<Collider>(bay.Carrier);
                Transform carrierRoot = bay.Carrier.transform;
                for (int c = 0; c < carrierColliders.Count; c++)
                {
                    Collider cc = carrierColliders[c];
                    if (cc == null || !cc.enabled || cc.isTrigger) continue;
                    Vector3 local = carrierRoot.InverseTransformPoint(cc.bounds.center);
                    if (Mathf.Abs(local.x) > 42f || local.z > 106f || (Stern ? local.y > 26f || local.z < -142f : local.y > 10f || local.z < -86f)) continue;
                    for (int f = 0; f < fighterColliders.Count; f++)
                    {
                        Collider fc = fighterColliders[f];
                        if (fc == null || !fc.enabled || fc.isTrigger) continue;
                        Physics.IgnoreCollision(fc, cc, true);
                        ignoredColliders.Add((fc, cc));
                    }
                }
            }
            else
            {
                corridorActive = false;
                for (int i = 0; i < ignoredColliders.Count; i++)
                {
                    (Collider fc, Collider cc) = ignoredColliders[i];
                    if (fc != null && cc != null) Physics.IgnoreCollision(fc, cc, false);
                }
                ignoredColliders.Clear();
            }
        }

        private void Guide(Rigidbody body, Vector3 error,
            float gain, float speed, float acceleration, bool alignWithDeck)
        {
            float dt = Time.fixedDeltaTime;
            Vector3 desired = Vector3.ClampMagnitude(error * gain, speed);
            if (!alignWithDeck)
            {
                desired.z = Mathf.Max(desired.z, -66f);
                desired.y = Mathf.Clamp(desired.y, -27f, 25f);
            }
            Vector3 command = Vector3.MoveTowards(relativeVelocity, desired, acceleration * dt);
            Quaternion heading = bay.DeckRotation;
            Vector3 worldVelocity = bay.DeckVelocity(body.position) + heading * command;

            if (hasDriveSample)
                velocityDisturbance = Vector3.Lerp(velocityDisturbance,
                    Vector3.ClampMagnitude(body.linearVelocity - lastDriveVelocity, 4f), Mathf.Clamp01(dt * 12f));
            hasDriveSample = true;
            lastDriveVelocity = body.linearVelocity = worldVelocity - velocityDisturbance;
            body.angularVelocity = Vector3.zero;
            if (!alignWithDeck && worldVelocity.sqrMagnitude > 1f)
            {
                float bank = Mathf.Clamp(-(command.x - relativeVelocity.x) * 1.7f / dt, -22f, 22f);
                heading = Quaternion.LookRotation(worldVelocity, Vector3.up) * Quaternion.Euler(0f, 0f, bank);
            }
            body.MoveRotation(Quaternion.RotateTowards(body.rotation, heading, (alignWithDeck ? 13f : 26f) * dt));
            relativeVelocity = command;
        }

        private void ChangePhase(int next)
        {
            Phase = next;
            phaseStarted = Time.time;
            settled = 0f;
            deckUnsteadyTime = 0f;
        }

        private bool TakePilot(Rigidbody body)
        {
            pilot = null;
            if (self.pilots != null)
            {
                for (int i = 0; i < self.pilots.Length; i++)
                {
                    Pilot p = self.pilots[i];
                    if (p != null && !p.dead && p.currentState != null) { pilot = p; break; }
                }
            }
            if (pilot == null) return false;
            previous = pilot.currentState;
            datalink = new DatalinkPilot(launch ? "Groza departure" : "Groza recovery");
            pilot.SwitchState(datalink);
            if (pilot.currentState != datalink) return false;
            guiding = true;
            wasComplex = !self.simplePhysics;
            if (wasComplex) self.SetSimplePhysics();
            simplifiedFrame = Time.frameCount;
            relativeVelocity = Quaternion.Inverse(bay.DeckRotation) * (body.linearVelocity - bay.DeckVelocity(body.position));
            return true;
        }

        private void RestorePilot()
        {
            SetBayCollisionIgnored(false);
            if (!guiding) return;
            guiding = false;
            if (latched || !CanGuide(self)) return;
            if (wasComplex && self.simplePhysics)
            {
                // The game removes a part's body at the end of the frame and cannot add a new one before that.
                if (Time.frameCount > simplifiedFrame) self.SetComplexPhysics();
                else ComplexNextFrame(self).Forget();
            }
            if (pilot != null && !pilot.dead && pilot.currentState == datalink) pilot.SwitchState(previous);
        }

        internal static async UniTask ComplexNextFrame(Aircraft fighter)
        {
            await UniTask.NextFrame();
            if (CanGuide(fighter) && fighter.simplePhysics) fighter.SetComplexPhysics();
        }

        internal sealed class DatalinkPilot : PilotBaseState
        {
            public DatalinkPilot(string name) => stateDisplayName = name;

            public override void EnterState(Pilot owner)
            {
                Initialize(owner);
                if (aircraft.gearState != LandingGear.GearState.LockedRetracted) aircraft.SetGear(false);
            }

            public override void UpdateState(Pilot owner) { }
            public override void LeaveState() { }

            public override void FixedUpdateState(Pilot owner)
            {
                controlInputs.pitch = controlInputs.roll = controlInputs.yaw = controlInputs.brake = 0f;
                controlInputs.throttle = .55f;
                aircraft.FilterInputs();
            }
        }
    }

/// <summary>
/// Tells which phase each Groza fighter berth is in (ready, servicing, marshal, final, stowing): worked out on the host,
/// sent to clients and to late joiners.
/// </summary>
internal sealed class MegaplaneBayOperations : MonoBehaviour
{
    private readonly byte[] phases = { byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue };

    internal FighterBayPhase Phase(MegaplaneBay bay, int slot)
    {
        if (bay.Carrier.IsServer) return ReadHost(bay, slot);
        if (phases[slot] != byte.MaxValue) return (FighterBayPhase)phases[slot];
        return bay.State[slot] switch
        {
            0 => FighterBayPhase.Ready,
            1 => FighterBayPhase.Launching,
            3 => FighterBayPhase.Marshal,
            4 => FighterBayPhase.Stowing,
            _ => FighterBayPhase.Empty,
        };
    }

    private static FighterBayPhase ReadHost(MegaplaneBay bay, int slot)
    {
        Aircraft fighter = bay.Released[slot];
        switch (bay.State[slot])
        {
            case 0: return !bay.HasMount(slot) ? FighterBayPhase.Empty :
                Time.time < bay.ReadyAt[slot] ? FighterBayPhase.Servicing : FighterBayPhase.Ready;
            case 1: return FighterBayPhase.Launching;
            case 2:
                if (fighter != null && fighter.TryGetComponent(out MegaplaneCapture departure) && departure.Departing)
                    return FighterBayPhase.Launching;
                return MegaplaneCapture.CanGuide(fighter) && fighter.NetworkHQ == bay.Carrier.NetworkHQ && bay.HasMount(slot)
                    ? FighterBayPhase.Airborne : FighterBayPhase.Empty;
            case 3:
                if (fighter == null || !fighter.TryGetComponent(out MegaplaneCapture capture)) return FighterBayPhase.Marshal;
                return capture.Phase switch
                {
                    1 => FighterBayPhase.LineUp,
                    2 => FighterBayPhase.Final,
                    3 => FighterBayPhase.SoftCapture,
                    4 => FighterBayPhase.Clearing,
                    _ => FighterBayPhase.Marshal,
                };
            case 4: return FighterBayPhase.Stowing;
            default: return FighterBayPhase.Empty;
        }
    }

    internal void Remote(int slot, byte value) => phases[slot] = value;

    internal void Publish(MegaplaneBay bay, bool refresh)
    {
        if (!bay.Carrier.persistentID.IsValid) return;
        for (int slot = 0; slot < phases.Length; slot++)
        {
            byte value = (byte)ReadHost(bay, slot);
            if (!refresh && phases[slot] == value) continue;
            phases[slot] = value;
            MegaplaneNet.Broadcast(bay.Carrier.persistentID.Id, MegaplaneWire.PhaseIndex(slot), value);
        }
    }

    internal void SendTo(INetworkPlayer player, MegaplaneBay bay)
    {
        if (player == null || bay == null || bay.Carrier == null || !bay.Carrier.persistentID.IsValid) return;
        for (int slot = 0; slot < phases.Length; slot++)
        {
            byte value = (byte)ReadHost(bay, slot);
            phases[slot] = value;
            MegaplaneNet.SendTo(player, bay.Carrier.persistentID.Id, MegaplaneWire.PhaseIndex(slot), value);
        }
    }
}

/// <summary>
/// The pilot's fighter commands on the Groza (launch, launch both, recall, wave off, send at targets): checks what blocks
/// them, runs or asks the host, and words the bay status line.
/// </summary>
internal static class MegaplaneBayControls
{
    internal static bool TryRead(out CarrierBayStatus status)
    {
        status = default;
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !TryBay(carrier, out var bay, out var operations)) return false;
        status = Read(bay, operations);
        return true;
    }

    internal static void Request(CarrierBayAction action)
    {
        if (GameManager.GetLocalAircraft(out Aircraft carrier)) Request(carrier, action);
    }

    internal static int OpenDockSlots()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !TryBay(carrier, out var bay, out _)) return 0;
        return bay.OpenDockSlots();
    }

    internal static bool CanDockAircraft(Aircraft fighter)
    {
        if (fighter == null || !GameManager.GetLocalAircraft(out Aircraft carrier) || !TryBay(carrier, out var bay, out _)) return false;
        return bay.CanDockAircraft(fighter);
    }

    internal static bool DockAircraft(Aircraft fighter)
    {
        if (fighter == null || !GameManager.GetLocalAircraft(out Aircraft carrier) || !TryBay(carrier, out var bay, out _)) return false;
        return bay.DockFighter(fighter, returnToWing: true);
    }

    internal static bool Request(Aircraft carrier, CarrierBayAction action)
    {
        if (!TryBay(carrier, out var bay, out var operations)) return false;
        CarrierBayStatus status = Read(bay, operations);
        string blocked = action switch
        {
            CarrierBayAction.Launch => status.LaunchBlocked,
            CarrierBayAction.LaunchBoth => status.LaunchBothBlocked,
            CarrierBayAction.Recall => status.RecallBlocked,
            CarrierBayAction.TaskTargets => status.TaskBlocked,
            _ => status.WaveOffBlocked,
        };
        if (blocked != null)
        {
            Notice(HudTone.Caution, blocked);
            return false;
        }

        bool sent = carrier.IsServer ? Execute(bay, action) : MegaplaneNet.Ask(carrier, action switch
        {
            CarrierBayAction.Launch => MegaplaneWire.DropVerb,
            CarrierBayAction.LaunchBoth => MegaplaneWire.LaunchBothVerb,
            CarrierBayAction.Recall => MegaplaneWire.RecallVerb,
            CarrierBayAction.TaskTargets => MegaplaneWire.TaskFightersVerb,
            _ => MegaplaneWire.WaveOffVerb,
        });
        if (!sent) Notice(HudTone.Caution, "BAY COMMAND UNAVAILABLE");
        else if (action == CarrierBayAction.LaunchBoth) Notice(HudTone.Ready, "SCRAMBLING ALL FIGHTERS");
        else if (action == CarrierBayAction.TaskTargets) Notice(HudTone.Info, "FIGHTERS TASKED TO TARGETS");
        else if (action == CarrierBayAction.WaveOff) Notice(HudTone.Info, "WAVE OFF REQUESTED");
        return sent;
    }

    internal static bool Execute(MegaplaneBay bay, CarrierBayAction action) => action switch
    {
        CarrierBayAction.Launch => bay.Drop(),
        CarrierBayAction.LaunchBoth => bay.DropBoth(),
        CarrierBayAction.Recall => bay.Recall() > 0,
        CarrierBayAction.WaveOff => bay.WaveOff() > 0,
        CarrierBayAction.TaskTargets => bay.TaskToTargets() > 0,
        _ => false,
    };

    internal static bool TryBay(Aircraft carrier, out MegaplaneBay bay, out MegaplaneBayOperations operations)
    {
        bay = null;
        operations = null;
        return carrier != null && !carrier.disabled && carrier.TryGetComponent(out bay) && bay.enabled && carrier.TryGetComponent(out operations);
    }

    internal static CarrierBayStatus Read(MegaplaneBay bay, MegaplaneBayOperations operations)
    {
        int ready = 0;
        bool approaching = false, launching = false, stowing = false, anyAirborne = false, recallable = false;
        var slots = new System.Text.StringBuilder();
        for (int i = 0; i < MegaplaneBay.Count; i++)
        {
            if (!bay.Fitted(i)) continue;
            FighterBayPhase phase = operations.Phase(bay, i);
            approaching |= Approaching(phase);
            launching |= phase == FighterBayPhase.Launching;
            stowing |= phase == FighterBayPhase.Stowing;
            anyAirborne |= phase == FighterBayPhase.Airborne;
            recallable |= bay.CanRecall(i);
            if (phase == FighterBayPhase.Ready) ready++;
            if (slots.Length > 0) slots.Append(" / ");
            slots.Append(SlotName(i)).Append(' ').Append(SlotLabel(bay, i, phase));
        }
        bool cycle = launching || stowing;
        string launchBlocked = cycle || approaching ? "BAY CYCLE IN PROGRESS" : bay.DeckHoldReason;
        bool hasHostileTarget = HasHostileTarget(bay.Carrier);
        return new CarrierBayStatus
        {
            Slots = slots.ToString(),
            LaunchBlocked = ready > 0 ? launchBlocked : "NO SERVICED FIGHTER",
            LaunchBothBlocked = ready > 1 ? launchBlocked : ready > 0 ? "ONLY ONE FIGHTER READY" : "NO SERVICED FIGHTER",
            RecallBlocked = launching ? "FIGHTER CLEARING BAY" :
                !anyAirborne ? "NO FIGHTERS TO RECALL" :
                bay.Carrier.IsServer && !recallable ? "FIGHTERS OUT OF REACH" : null,
            WaveOffBlocked = approaching ? null : "NO ACTIVE APPROACH",
            TaskBlocked = !anyAirborne ? "NO AIRBORNE FIGHTER" : !hasHostileTarget ? "NO HOSTILE TARGET" : null,
        };
    }

    // One line for a small cockpit page: F, A and the two stern berths, whichever are fitted.
    internal static string Short(MegaplaneBay bay, MegaplaneBayOperations operations)
    {
        string text = "";
        for (int i = 0; i < MegaplaneBay.Count; i++)
            if (bay.Fitted(i)) text += (text.Length > 0 ? " " : "") + (i == 0 ? "F:" : i == 1 ? "A:" : i == 2 ? "S1:" : "S2:") + Label(operations.Phase(bay, i));
        return text;
    }

    internal static string SlotName(int slot) => slot switch { 0 => "FWD", 1 => "AFT", 2 => "STERN 1", _ => "STERN 2" };

    internal static bool HasHostileTarget(Aircraft carrier)
    {
        if (carrier == null || carrier.weaponManager == null) return false;
        List<Unit> list = carrier.weaponManager.GetTargetList();
        if (list == null || list.Count == 0) return false;
        for (int i = 0; i < list.Count; i++)
        {
            Unit t = list[i];
            if (t != null && !t.disabled && t != carrier && (carrier.NetworkHQ == null || t.NetworkHQ != carrier.NetworkHQ))
                return true;
        }
        return false;
    }

    private static string SlotLabel(MegaplaneBay bay, int slot, FighterBayPhase phase)
    {
        if (phase == FighterBayPhase.Airborne && bay.Carrier != null && bay.Released[slot] != null && !bay.Released[slot].disabled)
        {
            float km = Vector3.Distance(bay.Carrier.transform.position, bay.Released[slot].transform.position) * .001f;
            return "AWAY " + km.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "K";
        }
        return Label(phase);
    }

    internal static bool Approaching(FighterBayPhase phase) => phase >= FighterBayPhase.Marshal && phase <= FighterBayPhase.Clearing;

    internal static string Label(FighterBayPhase phase) => phase switch
    {
        FighterBayPhase.Ready => "READY",
        FighterBayPhase.Servicing => "SERVICE",
        FighterBayPhase.Launching => "LAUNCH",
        FighterBayPhase.Airborne => "AWAY",
        FighterBayPhase.Marshal => "MARSHAL",
        FighterBayPhase.LineUp => "LINE UP",
        FighterBayPhase.Final => "FINAL",
        FighterBayPhase.SoftCapture => "CAPTURE",
        FighterBayPhase.Clearing => "CLEARING",
        FighterBayPhase.Stowing => "STOWING",
        _ => "EMPTY",
    };

    private static void Notice(HudTone tone, string text) => HudBus.Notice("sys", tone, text);
}
