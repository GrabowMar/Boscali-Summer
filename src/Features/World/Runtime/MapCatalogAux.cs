using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BepInEx.Bootstrap;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

using Mission = NuclearOption.SavedMission.Mission;
using BoscaliSummer.Core.Effects;

internal static class MapKitCatalog
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly KitManifest none = new KitManifest();
    private static AssetBundle bundle;
    private static AssetBundle instanceBundle;
    private static Shader instanceShader;
    private static ComputeShader instanceCullShader;
    private static GameObject root;
    private static KitManifest manifest;
    private static bool tried, dressed;
    private static bool triedInstanceShader;

    private static void LoadInstanceBundle()
    {
        if (triedInstanceShader) return;
        triedInstanceShader = true;
        instanceBundle = AssetStore.OpenBundle(MapCatalog.Prefix + "scenery-instancing.bundle", MaxBytes);
        if (instanceBundle == null) return;
        Shader shader = instanceBundle.LoadAsset<Shader>("Assets/Map/SceneryInstancing/MapSceneryInstanced.shader");
        instanceShader = shader != null && shader.isSupported ? shader : null;
        ComputeShader cull = instanceBundle.LoadAsset<ComputeShader>("Assets/Map/SceneryInstancing/SceneryCull.compute");
        if (cull != null && SystemInfo.supportsComputeShaders
            && cull.HasKernel("CSCullSingle") && cull.HasKernel("CSCullSplit") && cull.HasKernel("CSCullLod3"))
            instanceCullShader = cull;
    }

    public static Shader InstanceShader
    {
        get
        {
            LoadInstanceBundle();
            return instanceShader;
        }
    }

    public static ComputeShader InstanceCullShader
    {
        get
        {
            LoadInstanceBundle();
            return instanceCullShader;
        }
    }

    public static KitManifest Manifest
    {
        get
        {
            Open();
            return manifest ?? none;
        }
    }

    public static GameObject Prototype(string kind, int variant)
    {
        Open();
        Transform found = root != null ? root.transform.Find("kit_" + kind + "_" + variant) : null;
        return found != null ? found.gameObject : null;
    }

    private static Material FindKitMaterial(GameObject target)
    {
        if (target == null) return null;
        foreach (MeshRenderer r in target.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material m = r != null ? r.sharedMaterial : null;
            if (m != null && m.name == "KitModel") return m;
        }
        return null;
    }

    public static void Dress()
    {
        if (dressed) return;
        Open();
        Material material = FindKitMaterial(root);
        if (material == null) return;
        Plugin.Logger?.LogInfo("[Maps] Scenery kit surfaces: detail " +
            (material.GetTexture("_DetailTex") != null ? "on" : "off") +
            ", normal " + (material.GetTexture("_DetailNormal") != null ? "on" : "off") +
            ", decals " + (material.GetTexture("_DecalTex") != null ? "on" : "off") +
            ", textured " + (material.IsKeywordEnabled("_TEXTURED") ? "on" : "off") +
            ", detailKw " + (material.IsKeywordEnabled("_DETAIL") ? "on" : "off") + ".");
        string[] wanted = { "concrete_paving_b", "hangar_b", "gabion_b", "rocky_b" };
        string[] slots = { "_TexA", "_TexB", "_TexC", "_TexD" };
        float[] gain = { 2.45f, 2.1f, 2.3f, 2.2f };
        string[] wantedNormals = { "concrete_paving_n", "hangar_n", "gabion_n", "rocky_n" };
        string[] normalSlots = { "_TexAN", "_TexBN", "_TexCN", "_TexDN" };
        var found = new Texture2D[4];
        var foundNormals = new Texture2D[4];
        foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            int at = Array.IndexOf(wanted, texture.name);
            if (at >= 0 && found[at] == null) found[at] = texture;
            int nat = Array.IndexOf(wantedNormals, texture.name);
            if (nat >= 0 && foundNormals[nat] == null) foundNormals[nat] = texture;
        }
        if (found[0] == null && found[1] == null && found[2] == null && found[3] == null)
        {
            Plugin.Logger?.LogInfo("[Maps] Scenery kit keeps its plain colours for now: the game has not loaded base textures yet.");
            return;
        }
        Vector4 gains = Vector4.one;
        for (int i = 0; i < 4; i++)
        {
            Texture2D tex = found[i];
            if (i == 3 && tex == null) tex = found[0];
            if (tex != null && material.HasProperty(slots[i]))
            {
                material.SetTexture(slots[i], tex);
                gains[i] = gain[i];
            }
            else gains[i] = 1f;
            Texture2D nrm = foundNormals[i];
            if (nrm != null && material.HasProperty(normalSlots[i])) material.SetTexture(normalSlots[i], nrm);
        }
        material.SetVector("_TexGain", gains);
        dressed = found[0] != null && found[1] != null && found[2] != null;
        var foundAlbedoNames = new List<string>(4);
        var foundNormalNames = new List<string>(4);
        for (int i = 0; i < 4; i++)
        {
            if (found[i] != null) foundAlbedoNames.Add(wanted[i]);
            if (foundNormals[i] != null) foundNormalNames.Add(wantedNormals[i]);
        }
        Plugin.Logger?.LogInfo("[Maps] Scenery kit dressed: albedo [" +
            string.Join(", ", foundAlbedoNames) + "], normals [" +
            string.Join(", ", foundNormalNames) + "].");
    }

    public static void Close()
    {
        if (bundle != null) bundle.Unload(false);
        if (instanceBundle != null) instanceBundle.Unload(false);
        bundle = null;
        instanceBundle = null;
        instanceShader = null;
        instanceCullShader = null;
        triedInstanceShader = false;
        root = null;
        manifest = null;
        tried = dressed = false;
    }

    private static int AtlasFlag(string kind, bool instanced)
    {
        Transform found = root.transform.Find("kit_" + kind + "_0");
        MeshRenderer renderer = found != null ? found.GetComponentInChildren<MeshRenderer>(true) : null;
        Material material = renderer != null ? renderer.sharedMaterial : null;
        if (material == null || !material.HasProperty("_Atlas") || material.GetFloat("_Atlas") < .5f) return 0;
        return !instanced || (InstanceShader != null && InstanceShader.FindPropertyIndex("_Atlas") >= 0) ? 1 : 0;
    }

    private static void Open()
    {
        if (tried) return;
        tried = true;
        try
        {
            bool shipped = AssetStore.Has(MapCatalog.Prefix + "mapkit.bskit");
            bundle = AssetStore.OpenBundle(MapCatalog.Prefix + "mapkit.bskit", MaxBytes);
            root = bundle != null ? bundle.LoadAsset<GameObject>("MapKit") : null;
            var text = bundle != null ? bundle.LoadAsset<TextAsset>("kit") : null;
            manifest = text != null ? KitManifest.Parse(text.text) : null;
            if (root == null || manifest == null || manifest.kinds == null)
            {
                Plugin.Logger?.LogWarning("[Maps] No scenery kit: " + (!shipped ? "mapkit.bskit is not in this build (run nomod map kit)."
                    : bundle == null ? "Unity could not open mapkit.bskit."
                    : "mapkit.bskit has no MapKit prefab or kit list."));
                Close();
                tried = true;
                return;
            }
            var validKinds = new List<KitManifest.Kind>(manifest.kinds.Length);
            int totalVariants = 0;
            for (int i = 0; i < manifest.kinds.Length; i++)
            {
                KitManifest.Kind k = manifest.kinds[i];
                if (k == null || string.IsNullOrEmpty(k.name)) continue;
                validKinds.Add(k);
                totalVariants += k.variants;
            }
            manifest.kinds = validKinds.ToArray();
            Plugin.Logger?.LogInfo("[Maps] Scenery kit opened: " + manifest.kinds.Length + " kinds, " + totalVariants + " shapes." +
                " Atlas: mirror_field (instanced) _Atlas = " + AtlasFlag("mirror_field", true) + ", cargo_ship (solid) _Atlas = " + AtlasFlag("cargo_ship", false) + ".");
        }
        catch (Exception error)
        {
            Plugin.Logger?.LogError("[Maps] The scenery kit could not be opened: " + error.Message);
            Close();
            tried = true;
        }
    }
}

internal sealed class MapMissions
{
    private readonly Group group;
    private readonly MissionGroup[] groups;

    internal MapMissions()
    {
        group = new Group();
        groups = new MissionGroup[] { group };
    }

    internal IReadOnlyList<MissionGroup> Groups() => MapCatalog.All.Count > 0 ? groups : Array.Empty<MissionGroup>();

    internal Mission Launch(string name)
    {
        if (!Find(name, out _, out _)) return null;
        MissionGroup.Init();
        if (MissionSaveLoad.TryLoad(new MissionKey(name, group), out Mission mission, out string error)) return mission;
        Plugin.Logger?.LogWarning("[Maps] Could not load the " + name + " mission: " + error);
        return null;
    }

    internal string Label(MissionKey key) =>
        ReferenceEquals(key.Group, group) && Find(key.Key, out MapEntry entry, out MapMode mode)
            ? (mode != null ? mode.name.ToUpperInvariant() : "FREE FLIGHT") + " / " + entry.Manifest.displayName : null;

    private static string Title(MapEntry entry, MapMode mode) => entry.Manifest.displayName + " - " + mode.name;

    private static bool Find(string name, out MapEntry entry, out MapMode mode)
    {
        entry = null;
        mode = null;
        foreach (MapEntry e in MapCatalog.All)
        {
            MapMode m = null;
            for (int i = 0; i < e.Modes.Length; i++)
            {
                if (string.Equals(Title(e, e.Modes[i]), name, StringComparison.OrdinalIgnoreCase))
                {
                    m = e.Modes[i];
                    break;
                }
            }
            if (m == null && !string.Equals(e.Manifest.displayName, name, StringComparison.OrdinalIgnoreCase)) continue;
            entry = e;
            mode = m;
            return true;
        }
        return false;
    }

    private sealed class Group : MissionGroup
    {
        internal Group() : base("Boscali Summer Maps") { }

        public override IEnumerable<MissionKey> GetMissions()
        {
            var keys = new List<MissionKey>();
            foreach (MapEntry e in MapCatalog.All)
            {
                keys.Add(new MissionKey(e.Manifest.displayName, this));
                for (int i = 0; i < e.Modes.Length; i++)
                    keys.Add(new MissionKey(Title(e, e.Modes[i]), this));
            }
            return keys;
        }

        public override bool TryGetJson(MissionKey key, out string json)
        {
            json = null;
            if (!ReferenceEquals(key.Group, this) || !Find(key.Key, out MapEntry entry, out MapMode mode)) return false;
            try
            {
                JObject root;
                using (var reader = new JsonTextReader(new StringReader(MissionGroup.Default.ReadFirst() ?? "")) { DateParseHandling = DateParseHandling.None })
                    root = JObject.Load(reader);
                if (!(root["MapKey"] is JObject map)) root["MapKey"] = map = new JObject();
                map["Type"] = 1;
                map["Path"] = entry.Manifest.prefabName;
                if (root["missionSettings"] is JObject settings)
                    settings["description"] = string.IsNullOrEmpty(entry.Manifest.description)
                        ? entry.Manifest.displayName + ". An empty mission; build your own in the mission editor." : entry.Manifest.description;

                MapManifest.MissionWeather weather = entry.Manifest.mission;
                if (weather != null)
                {
                    if (!(root["environment"] is JObject environment)) root["environment"] = environment = new JObject();
                    environment["weatherIntensity"] = Mathf.Clamp01(weather.conditions);
                    environment["cloudAltitude"] = weather.cloudBaseM;
                    environment["windSpeed"] = ((float?)environment["windSpeed"] ?? 0f) * weather.windScale;
                }

                if (entry.Manifest.stats != null && entry.Manifest.stats.landPercent >= 99.9f) root["ships"] = new JArray();
                if (mode != null)
                {
                    if (mode.mission != null) root.Merge(mode.mission, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
                    if (mode.bote != null && Chainloader.PluginInfos.ContainsKey("com.minec.bote"))
                        root.Merge(mode.bote, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Concat });
                }
                Own(root, entry.Manifest, mode);
                Stand(root, entry.Manifest, mode?.sides);
                if (mode != null && root["airbases"] is JArray bases)
                {
                    var airbaseLog = new List<string>(bases.Count);
                    for (int i = 0; i < bases.Count; i++)
                        if (bases[i] is JObject a)
                            airbaseLog.Add((string)a["UniqueName"] + "=" + ((bool?)a["Disabled"] == true ? "off" : (string)a["faction"]));
                    Plugin.Logger?.LogInfo("[Maps] " + key.Key + " airbases: " + string.Join(", ", airbaseLog));
                }
                json = root.ToString(Formatting.None);
                return true;
            }
            catch (Exception error) when (error is JsonException || error is InvalidOperationException)
            {
                Plugin.Logger?.LogWarning("[Maps] Could not make the " + key.Key + " mission: " + error.Message);
                return false;
            }
        }

        private static void Own(JObject root, MapManifest manifest, MapMode mode)
        {
            if (!(root["airbases"] is JArray airbases)) root["airbases"] = airbases = new JArray();
            for (int n = 0; n < manifest.strips.Length; n++)
            {
                MapManifest.Strip strip = manifest.strips[n];
                string name = manifest.displayName + " Strip " + (n + 1);
                JObject airbase = null;
                for (int i = 0; i < airbases.Count; i++)
                    if (airbases[i] is JObject cand && (string)cand["UniqueName"] == name) { airbase = cand; break; }
                if (airbase == null)
                {
                    string side = strip?.side == "red" ? "Primeva" : strip?.side == "blue" ? "Boscali" : "Neutral";
                    airbases.Add(airbase = mode != null
                        ? new JObject { ["UniqueName"] = name, ["faction"] = "None", ["Disabled"] = true, ["Capturable"] = false }
                        : new JObject { ["UniqueName"] = name, ["faction"] = side, ["Capturable"] = true });
                }
                if (strip == null) continue;
                airbase["DisplayName"] = string.IsNullOrEmpty(strip.name) ? name : strip.name;
                airbase["Center"] = new JObject { ["x"] = strip.x, ["y"] = strip.y, ["z"] = strip.z };
                airbase["SelectionPosition"] = new JObject { ["x"] = strip.x, ["y"] = strip.y, ["z"] = strip.z };
                if (strip.HasAirfieldPlan) airbase["Tower"] = MapAirfields.TowerName(manifest, n) ?? "";
            }
        }

        private static void Stand(JObject root, MapManifest manifest, Dictionary<string, string> sides)
        {
            if (manifest.structures == null || manifest.structures.Length == 0) return;
            if (!(root["buildings"] is JArray buildings)) root["buildings"] = buildings = new JArray();
            if (!(root["scenery"] is JArray scenery)) root["scenery"] = scenery = new JArray();
            for (int n = 0; n < manifest.structures.Length; n++)
            {
                MapManifest.Structure s = manifest.structures[n];
                if (s == null || string.IsNullOrEmpty(s.type)) continue;
                if (s.airbase >= 0 && (!s.scenery || s.airbase >= manifest.strips.Length ||
                    manifest.strips[s.airbase]?.HasAirfieldPlan != true)) continue;
                Quaternion turn = Quaternion.Euler(0f, s.yaw, 0f);
                var position = new Vector3(s.x, s.y, s.z);

                string owner = sides != null && sides.TryGetValue("loose", out string free) ? free :
                    sides != null && sides.TryGetValue(s.side ?? "", out string named) ? named : s.side == "red" ? "Primeva" : s.side == "blue" ? "Boscali" : "";
                var unit = new JObject
                {
                    ["type"] = s.type,
                    ["faction"] = !string.IsNullOrEmpty(owner) ? owner : s.scenery ? "" : "Neutral",
                    ["UniqueName"] = "bs_" + s.type + "_" + n,
                    ["globalPosition"] = new JObject { ["x"] = position.x, ["y"] = position.y, ["z"] = position.z },
                    ["rotation"] = new JObject { ["x"] = turn.x, ["y"] = turn.y, ["z"] = turn.z, ["w"] = turn.w },
                    ["CaptureStrength"] = new JObject { ["IsOverride"] = false, ["Value"] = 0f },
                    ["CaptureDefense"] = new JObject { ["IsOverride"] = false, ["Value"] = 25f },
                };
                if (s.scenery)
                {
                    unit["indestructible"] = false;
                    scenery.Add(unit);
                    continue;
                }
                unit["capturable"] = false;
                unit["Airbase"] = "";
                unit["factoryOptions"] = new JObject { ["productionType"] = "", ["productionTime"] = 900f };
                buildings.Add(unit);
            }
        }

        public override UniTask<Sprite> GetPreview(string key, CancellationToken token = default) =>
            UniTask.FromResult(Find(key, out MapEntry entry, out _) ? entry.Details.MapImage : null);
    }
}

internal static class MapHorizon
{
    private static readonly int Far = Shader.PropertyToID("_HorizonFar");

    internal static void Attach(Transform root)
    {
        Transform horizon = root != null ? root.Find("Horizon") : null;
        if (horizon == null) return;
        horizon.gameObject.layer = 0;
        foreach (Collider solid in horizon.GetComponentsInChildren<Collider>(true)) solid.enabled = false;
        foreach (Renderer drawn in horizon.GetComponentsInChildren<Renderer>(true))
        {
            drawn.shadowCastingMode = ShadowCastingMode.Off;
            drawn.receiveShadows = false;
            drawn.lightProbeUsage = LightProbeUsage.Off;
        }
        Camera main = Camera.main;
        float far = main != null ? main.farClipPlane : 0f;
        Shader.SetGlobalFloat(Far, far);
        MapCatalog.Log?.LogInfo("[Maps] horizon attached: far plane " + far.ToString("F0") + " m");
    }
}

internal static class MapVault
{
    [Serializable] private class VaultFile { public VaultInfo[] vaults = new VaultInfo[0]; }
    [Serializable] private class VaultInfo { public string name = ""; public float width = 60f, height = 45f; public float[] line = new float[0]; }

    public static void Attach(Transform root)
    {
        Transform vault = root != null ? root.Find("Vault") : null;
        if (vault == null) return;
        foreach (Transform part in vault.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
        foreach (MeshCollider wall in vault.GetComponentsInChildren<MeshCollider>(true)) wall.sharedMaterial = null;
        foreach (Renderer drawn in vault.GetComponentsInChildren<Renderer>(true)) drawn.shadowCastingMode = ShadowCastingMode.Off;
        MapCatalog.Log?.LogInfo("[Maps] vault attached: " + vault.childCount + " parts");
    }

    public static string Probe()
    {
        MapEntry entry = MapCatalog.Loaded();
        TextAsset text = entry != null && entry.Bundle != null ? entry.Bundle.LoadAsset<TextAsset>("vault") : null;
        VaultFile file = text != null ? JsonUtility.FromJson<VaultFile>(text.text) : null;
        if (file == null || file.vaults == null || file.vaults.Length == 0) return "vault probe: no vault on this map";
        int points = 0, under = 0, blocked = 0, mask = PhysicsLayers.StaticsMask;
        foreach (VaultInfo v in file.vaults)
            for (int k = 0; k + 2 < v.line.Length; k += 3)
            {
                int before = Mathf.Max(k - 3, 0), after = Mathf.Min(k + 3, v.line.Length - 3);
                Vector3 right = new Vector3(v.line[after + 2] - v.line[before + 2], 0f, v.line[before] - v.line[after]).normalized;
                Vector3 at = new GlobalPosition(v.line[k], v.line[k + 1] + v.height * .5f, v.line[k + 2]).ToLocalPosition();
                points++;
                if (!Physics.Linecast(at, new GlobalPosition(v.line[k], -51f, v.line[k + 2]).ToLocalPosition(), mask)) under++;
                float side = v.width * .5f - 9f, rise = v.height * .5f - 9f;
                if (Physics.CheckSphere(at, 5f, mask, QueryTriggerInteraction.Ignore) ||
                    Physics.SphereCast(at, 5f, right, out _, side, mask, QueryTriggerInteraction.Ignore) ||
                    Physics.SphereCast(at, 5f, -right, out _, side, mask, QueryTriggerInteraction.Ignore) ||
                    Physics.SphereCast(at, 5f, Vector3.up, out _, rise, mask, QueryTriggerInteraction.Ignore) ||
                    Physics.SphereCast(at, 5f, Vector3.down, out _, rise, mask, QueryTriggerInteraction.Ignore)) blocked++;
            }
        return "vault probe: " + points + " points, " + under + " under terrain, " + blocked + " blocked";
    }
}
