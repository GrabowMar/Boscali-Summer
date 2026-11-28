using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Progression.Configuration;
using BoscaliSummer.Features.Progression.Networking;
using BoscaliSummer.Features.Progression.Presentation;
using BoscaliSummer.Features.Progression.Runtime;

namespace BoscaliSummer.Features.Progression.Visuals
{
    internal sealed class TailPaint : MonoBehaviour, ISceneService
    {
        private const float PollSeconds = 1f;
        private const int MaximumCoats = 8;
        private const int MaximumWorn = 16;
        private const int MaximumArt = 8;
        private const int MaximumWaits = 30;
        private const int ArtIdlePolls = 30;
        private const float Opacity = 0.94f, HalfDepth = 0.6f, Margin = 0.9f;

        private static readonly int LiveryId = Shader.PropertyToID("_Livery");
        private static readonly int RightId = Shader.PropertyToID("_EmblemRight");
        private static readonly int UpId = Shader.PropertyToID("_EmblemUp");
        private static readonly int NormalId = Shader.PropertyToID("_EmblemNormal");
        private static readonly int ParamsId = Shader.PropertyToID("_EmblemParams");
        private static readonly FieldInfo DamageField = AccessTools.Field(typeof(UnitPart), "damageMaterial");

        internal static string Status { get; private set; } = string.Empty;

        internal static TailPaint Live { get; private set; }

        private readonly struct Spot
        {
            public readonly Vector3 Centre, Normal, Up;
            public readonly float Half;

            public readonly bool Shared;

            public Spot(float cx, float cy, float cz, float nx, float ny, float nz, float ux, float uy, float uz, float half, bool shared)
            {
                Centre = new Vector3(cx, cy, cz); Normal = new Vector3(nx, ny, nz); Up = new Vector3(ux, uy, uz);
                Half = half; Shared = shared;
            }
        }

        private static readonly Dictionary<string, Spot> Spots = new Dictionary<string, Spot>(StringComparer.Ordinal)
        {
            { "fighter1_vstab1", new Spot(-0.089f, -0.063f, 0.805f, -0.998f, 0.066f, 0.016f, 0.066f, 0.998f, -0.001f, 0.30f, false) },

            { "smallFighter1_vstab_L", new Spot(0.261f, -0.335f, 0.293f, -0.773f, -0.632f, -0.048f, -0.631f, 0.774f, -0.039f, 0.38f, true) },
            { "smallFighter1_vstab_R", new Spot(-0.262f, -0.335f, 0.293f, 0.773f, -0.632f, -0.048f, 0.631f, 0.774f, -0.039f, 0.38f, true) },

            { "multirole1_elevator_L", new Spot(-0.977f, 0.938f, -0.820f, -0.679f, -0.735f, 0.001f, -0.735f, 0.679f, 0.001f, 0.80f, true) },
            { "multirole1_elevator_R", new Spot(0.977f, 0.938f, -0.820f, 0.679f, -0.735f, 0.001f, 0.735f, 0.679f, 0.001f, 0.80f, true) },
            { "attackhelo1_tailfin", new Spot(0.001f, -0.132f, -0.242f, -1.000f, 0.013f, 0.001f, 0.013f, 1.000f, -0.000f, 0.42f, true) },
            { "utilityHelo1_vstab_L", new Spot(-0.042f, -0.038f, -0.164f, -1.000f, 0.000f, 0.003f, 0.000f, 1.000f, -0.000f, 0.66f, false) },
            { "utilityHelo1_vstab_R", new Spot(0.042f, -0.018f, -0.170f, 1.000f, 0.000f, 0.003f, -0.000f, 1.000f, -0.000f, 0.66f, false) },
            { "quadVTOL1_vstab1_L", new Spot(0.063f, -0.230f, -0.101f, -0.960f, -0.280f, 0.001f, -0.280f, 0.960f, 0.000f, 0.65f, true) },
            { "quadVTOL1_vstab1_R", new Spot(-0.063f, -0.230f, -0.098f, 0.960f, -0.280f, 0.001f, 0.280f, 0.960f, 0.000f, 0.65f, true) },
            { "sfb_vstab1_L", new Spot(0.291f, 0.602f, 0.739f, -0.537f, 0.843f, -0.043f, 0.840f, 0.539f, 0.067f, 0.80f, true) },
            { "sfb_vstab1_R", new Spot(-0.298f, 0.613f, 0.856f, 0.537f, 0.843f, -0.043f, -0.840f, 0.539f, 0.067f, 0.80f, true) },
            { "fastBomber1_rudder_L", new Spot(0.066f, -0.005f, -0.039f, -0.926f, -0.377f, 0.030f, -0.376f, 0.926f, 0.012f, 0.56f, true) },
            { "fastBomber1_rudder_R", new Spot(-0.067f, -0.005f, -0.036f, 0.926f, -0.377f, 0.030f, 0.376f, 0.926f, 0.012f, 0.56f, true) },
            { "CAS1_vstab_L", new Spot(0.323f, 0.593f, 0.343f, -0.930f, 0.368f, 0.012f, 0.368f, 0.930f, -0.005f, 0.28f, true) },
            { "CAS1_vstab_R", new Spot(-0.323f, 0.593f, 0.343f, 0.930f, 0.368f, 0.012f, -0.368f, 0.930f, -0.005f, 0.28f, true) },
            { "trainer_vstab2_L", new Spot(0.198f, -0.462f, 0.090f, -0.946f, -0.323f, -0.021f, -0.323f, 0.946f, -0.007f, 0.28f, true) },
            { "trainer_vstab2_R", new Spot(-0.198f, -0.462f, 0.086f, 0.946f, -0.323f, -0.020f, 0.323f, 0.946f, -0.007f, 0.28f, true) },
            { "VTOLTrainer1_vstab2", new Spot(0.000f, 0.224f, -0.290f, -1.000f, 0.000f, 0.000f, 0.000f, 1.000f, 0.000f, 0.25f, true) },
            { "COIN_vstab1_L_LOD0", new Spot(-0.196f, -0.409f, 0.050f, -0.943f, 0.333f, -0.001f, 0.333f, 0.943f, 0.000f, 0.19f, false) },
            { "COIN_vstab1_R_LOD0", new Spot(0.196f, -0.409f, 0.052f, 0.943f, 0.333f, -0.001f, -0.333f, 0.943f, -0.007f, 0.19f, false) },
            { "EW1_vstab_L", new Spot(0.044f, 0.089f, 0.100f, -0.898f, 0.440f, 0.008f, 0.440f, 0.898f, -0.004f, 0.80f, true) },
            { "EW1_vstab_R", new Spot(-0.044f, 0.089f, 0.100f, 0.898f, 0.440f, 0.008f, -0.440f, 0.898f, -0.004f, 0.80f, true) },
        };

        private readonly struct Marking : IEquatable<Marking>
        {
            public readonly EmblemDesign Design;
            public readonly EmblemFinish Finish;
            public readonly string File;

            public Marking(EmblemDesign design, EmblemFinish finish, string file)
            { Design = design; Finish = finish; File = file ?? string.Empty; }

            public Marking WithoutNumber() => new Marking(Design.With(EmblemLayer.Number, -Design.Number), Finish, File);

            public bool Equals(Marking other) =>
                Design == other.Design && Finish == other.Finish && string.Equals(File ?? string.Empty, other.File ?? string.Empty, StringComparison.Ordinal);
        }

        private sealed class Art
        {
            public Marking Marking;
            public Texture2D Texture;
            public Task<byte[]> Drawing;
            public int Idle;
        }

        private sealed class Coat
        {
            public Texture Source;
            public Marking Marking;
            public RenderTexture Painted;
            public Texture2D Packed;
            public Task<byte[]> Packing;
            public bool Reading, Alpha, Srgb;
            public Texture Current => Packed != null ? (Texture)Packed : Painted;
            public bool Busy => Reading || Packing != null;
        }

        private struct Worn
        {
            public Aircraft Aircraft;
            public Marking Wanted;
            public Coat Coat;
            public Material Probe;
        }

        private ProgressionSettings settings;
        private ManualLogSource log;
        private CrestBoard crests;
        private ProgressionNet net;
        private string gatherText;
        private EmblemDesign gatherDesign = EmblemDesign.Default;
        private string ownText;
        private EmblemDesign ownDesign = EmblemDesign.Default;
        private Material bake;
        private bool bakeTried;
        private IAceWingRoster aces;
        private bool acesTried;
        private float nextPoll;
        private double lastBakeMs;
        private int bakes, packs;

        private EmblemPaint? forcedMode;
        private string forcedEmblem;
        private Transform shotFin;
        private Spot shotSpot;
        private bool finsShared;

        private readonly List<Coat> coats = new List<Coat>(MaximumCoats);
        private readonly List<Worn> worn = new List<Worn>(MaximumWorn);
        private readonly List<Art> arts = new List<Art>(MaximumArt);
        private readonly HashSet<int> unfit = new HashSet<int>();
        private readonly Dictionary<int, int> waits = new Dictionary<int, int>();
        private readonly List<Aircraft> flight = new List<Aircraft>(8);
        private readonly List<KeyValuePair<string, Aircraft>> hostile = new List<KeyValuePair<string, Aircraft>>(16);
        private readonly List<KeyValuePair<Aircraft, Marking>> wanted = new List<KeyValuePair<Aircraft, Marking>>(MaximumWorn);
        private readonly List<Material> skins = new List<Material>(96);
        private readonly List<KeyValuePair<Mesh, Spot>> fins = new List<KeyValuePair<Mesh, Spot>>(4);

        public void Configure(ProgressionSettings progressionSettings, ManualLogSource logger, CrestBoard board, ProgressionNet network)
        {
            settings = progressionSettings;
            log = logger;
            crests = board;
            net = network;
            Live = this;
        }

        public void ResetForScene()
        {
            StripAll();
            unfit.Clear();
            waits.Clear();
            aces = null;
            acesTried = false;
            nextPoll = 0f;
            Status = string.Empty;
        }

        private void OnDestroy()
        {
            StripAll();
            for (int i = 0; i < arts.Count; i++)
                if (arts[i].Texture != null) Destroy(arts[i].Texture);
            arts.Clear();
            if (bake != null) Destroy(bake);
            if (Live == this) Live = null;
        }

        private void Update()
        {
            if (settings == null || Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + PollSeconds;
            Poll();
        }

        private void Poll()
        {
            if (net != null)
            {
                string text = settings.Emblem.Value;
                if (!string.Equals(text, ownText, StringComparison.Ordinal))
                {
                    ownText = text;
                    ownDesign = EmblemDesign.Parse(text, EmblemDesign.Default);
                }
                net.PublishCrest(ownDesign, settings.EmblemPaint.Value);
            }
            EmblemPaint mode = forcedMode ?? settings.EmblemPaint.Value;
            if (mode == EmblemPaint.Off)
            {
                if (worn.Count > 0 || coats.Count > 0) StripAll();
                Status = string.Empty;
                return;
            }
            if (!BakeReady())
            {
                Status = "TAIL PAINT UNAVAILABLE: BAKE SHADER MISSING";
                return;
            }

            EmblemFinish finish = mode == EmblemPaint.LowVis ? EmblemFinish.LowVis : EmblemFinish.Colour;
            Gather(finish);

            for (int i = worn.Count - 1; i >= 0; i--)
            {
                Worn w = worn[i];
                if (w.Aircraft != null && Wants(w.Aircraft, out Marking still) && still.Equals(w.Wanted)) continue;
                if (w.Aircraft != null) Repaint(w.Aircraft, w.Coat.Current, w.Coat.Source);
                worn.RemoveAt(i);
            }
            for (int i = 0; i < wanted.Count; i++) Dress(wanted[i].Key, wanted[i].Value);
            for (int i = coats.Count - 1; i >= 0; i--)
            {
                bool used = false;
                for (int k = 0; k < worn.Count && !used; k++) used = worn[k].Coat == coats[i];
                if (used) continue;
                Release(coats[i]);
                coats.RemoveAt(i);
            }
            AdvancePacking();
            for (int i = arts.Count - 1; i >= 0; i--)
            {
                if (++arts[i].Idle <= ArtIdlePolls) continue;
                if (arts[i].Texture != null) Destroy(arts[i].Texture);
                arts.RemoveAt(i);
            }

            Status = worn.Count > 0 ? "TAIL PAINT ON " + worn.Count + " AIRCRAFT"
                : wanted.Count == 0 ? "TAIL PAINT WAITS FOR AN AIRCRAFT"
                : "TAIL PAINT: MIXING, OR NO FIN DATA FOR THIS AIRFRAME";
        }

        private void Gather(EmblemFinish finish)
        {
            wanted.Clear();
            string emblemText = forcedEmblem ?? settings.Emblem.Value;
            if (!string.Equals(emblemText, gatherText, StringComparison.Ordinal))
            {
                gatherText = emblemText;
                gatherDesign = EmblemDesign.Parse(emblemText, EmblemDesign.Default);
            }
            var own = new Marking(gatherDesign, finish,
                forcedEmblem != null ? string.Empty : settings.EmblemFile.Value);

            flight.Clear();
            if (WingLink.WingCount > 0) WingLink.ResolveWingAircraft(flight);
            if (GameManager.GetLocalAircraft(out Aircraft mine) && mine != null && !flight.Contains(mine)) flight.Add(mine);
            for (int i = 0; i < flight.Count && wanted.Count < MaximumWorn; i++)
                if (flight[i] != null) wanted.Add(new KeyValuePair<Aircraft, Marking>(flight[i], own));

            if (crests != null && crests.Count > 0 && UnitRegistry.playerLookup != null)
            {
                ulong self = GameManager.GetLocalPlayer<Player>(out Player local) ? PlayerIdentity.Of(local) : PlayerIdentity.None;
                foreach (Player player in UnitRegistry.playerLookup.Values)
                {
                    if (wanted.Count >= MaximumWorn) break;
                    Aircraft aircraft = player != null ? player.Aircraft : null;
                    if (aircraft == null || Wants(aircraft, out _)) continue;
                    ulong id = PlayerIdentity.Of(player);
                    if (id == PlayerIdentity.None || id == self || !crests.TryGet(id, out CrestBoard.Entry entry) ||
                        entry.Paint == EmblemPaint.Off) continue;
                    wanted.Add(new KeyValuePair<Aircraft, Marking>(aircraft, new Marking(entry.Design,
                        entry.Paint == EmblemPaint.LowVis ? EmblemFinish.LowVis : EmblemFinish.Colour, string.Empty)));
                }
            }

            if (!acesTried) { acesTried = true; ModuleServices.TryGet(out aces); }
            if (aces == null) return;
            hostile.Clear();
            aces.CopyAceAircraft(hostile);
            for (int i = 0; i < hostile.Count && wanted.Count < MaximumWorn; i++)
                if (hostile[i].Value != null && !Wants(hostile[i].Value, out _))
                    wanted.Add(new KeyValuePair<Aircraft, Marking>(hostile[i].Value,
                        new Marking(EmblemDesign.Hostile(hostile[i].Key), finish, string.Empty)));
        }

        private bool Wants(Aircraft aircraft, out Marking marking)
        {
            for (int i = 0; i < wanted.Count; i++)
                if (wanted[i].Key == aircraft) { marking = wanted[i].Value; return true; }
            marking = default;
            return false;
        }

        private void Dress(Aircraft aircraft, Marking asked)
        {
            int id = aircraft.GetInstanceID();
            if (unfit.Contains(id)) return;
            for (int i = 0; i < worn.Count; i++)
            {
                if (worn[i].Aircraft != aircraft) continue;

                if (worn[i].Probe != null && worn[i].Probe.GetTexture(LiveryId) == worn[i].Coat.Current) return;
                worn.RemoveAt(i);
                break;
            }
            if (worn.Count >= MaximumWorn || DamageField == null) return;
            if (!aircraft.TryGetLiveryBehaviour(out LiveryBehaviour livery) || livery == null || livery.IsLoading) return;

            Texture source = Survey(aircraft);
            if (skins.Count == 0)
            {
                waits.TryGetValue(id, out int waited);
                if (waited >= MaximumWaits) unfit.Add(id); else waits[id] = waited + 1;
                return;
            }
            if (fins.Count == 0 || source == null) { unfit.Add(id); return; }

            Marking marking = finsShared && asked.Design.Number > 0 && asked.File.Length == 0 ? asked.WithoutNumber() : asked;
            Coat coat = null;
            for (int i = 0; i < coats.Count; i++)
                if (coats[i].Source == source && coats[i].Marking.Equals(marking)) { coat = coats[i]; break; }
            if (coat == null)
            {
                if (coats.Count >= MaximumCoats || AnyBusy()) return;

                if (source is Texture2D atlas && atlas.streamingMipmaps && atlas.loadedMipmapLevel > 0)
                {
                    atlas.requestedMipmapLevel = 0;
                    return;
                }
                Texture art = ArtFor(marking);
                if (art == null) return;
                coat = Bake(source, art, marking);
                if (coat == null) { unfit.Add(id); return; }
                coats.Add(coat);
                StartReadback(coat);
            }
            for (int i = 0; i < skins.Count; i++) skins[i].SetTexture(LiveryId, coat.Current);
            worn.Add(new Worn { Aircraft = aircraft, Wanted = asked, Coat = coat, Probe = skins[0] });
        }

        private bool AnyBusy()
        {
            for (int i = 0; i < coats.Count; i++) if (coats[i].Busy) return true;
            return false;
        }

        private Texture Survey(Aircraft aircraft)
        {
            skins.Clear();
            fins.Clear();
            finsShared = false;
            Texture source = null;
            List<UnitPart> parts = aircraft.partLookup;
            if (parts == null) return null;
            for (int p = 0; p < parts.Count; p++)
            {
                UnitPart part = parts[p];
                if (part == null) continue;
                List<Renderer> renderers = (DamageField.GetValue(part) as DamageMaterial)?.renderers;
                if (renderers == null) continue;
                for (int r = 0; r < renderers.Count; r++)
                {
                    Renderer renderer = renderers[r];
                    Material material = renderer != null ? renderer.sharedMaterial : null;
                    if (!Wears(material) ||
                        !material.name.EndsWith("(Instance)", StringComparison.Ordinal)) continue;
                    Texture carried = material.GetTexture(LiveryId);
                    if (carried == null) continue;
                    if (source == null) source = carried;
                    if (carried != source) continue;
                    skins.Add(material);
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    Mesh mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh != null && fins.Count < fins.Capacity && Spots.TryGetValue(mesh.name, out Spot spot))
                    {
                        if (fins.Count == 0) { shotFin = renderer.transform; shotSpot = spot; }
                        finsShared |= spot.Shared;
                        fins.Add(new KeyValuePair<Mesh, Spot>(mesh, spot));
                    }
                }
            }

            for (int i = 0; i < coats.Count; i++)
                if (source != null && coats[i].Current == source) return coats[i].Source;
            return source;
        }

        private void Repaint(Aircraft aircraft, Texture from, Texture to)
        {
            List<UnitPart> parts = aircraft.partLookup;
            if (parts == null || DamageField == null || from == null) return;
            for (int p = 0; p < parts.Count; p++)
            {
                if (parts[p] == null) continue;
                List<Renderer> renderers = (DamageField.GetValue(parts[p]) as DamageMaterial)?.renderers;
                if (renderers == null) continue;
                for (int r = 0; r < renderers.Count; r++)
                {
                    Material material = renderers[r] != null ? renderers[r].sharedMaterial : null;
                    if (Wears(material) && material.GetTexture(LiveryId) == from)
                        material.SetTexture(LiveryId, to);
                }
            }
        }

        private static bool Wears(Material material) =>
            material != null && material.shader != null && material.shader.FindPropertyIndex("_Livery") >= 0;

        private Texture ArtFor(Marking marking)
        {
            if (marking.File.Length > 0)
            {
                Sprite file = EmblemRenderer.File(marking.File);
                if (file != null) return file.texture;
            }
            Art art = null;
            for (int i = 0; i < arts.Count; i++)
                if (arts[i].Marking.Design == marking.Design && arts[i].Marking.Finish == marking.Finish) { art = arts[i]; break; }
            if (art == null)
            {
                if (arts.Count >= MaximumArt) return null;
                EmblemDesign design = marking.Design;
                EmblemFinish finish = marking.Finish;
                arts.Add(new Art { Marking = marking, Drawing = Task.Run(() => EmblemRenderer.PaintPixels(design, finish)) });
                return null;
            }
            art.Idle = 0;
            if (art.Texture != null) return art.Texture;

            if (art.Drawing == null || !art.Drawing.IsCompleted || art.Drawing.Status != TaskStatus.RanToCompletion) return null;
            art.Texture = EmblemRenderer.PaintTexture(art.Drawing.Result);
            art.Drawing = null;
            return art.Texture;
        }

        private bool BakeReady()
        {
            if (bake != null) return true;
            if (bakeTried) return false;
            bakeTried = true;
            try
            {
                byte[] data = EmbeddedResources.ReadAll(typeof(TailPaint).Assembly, "BoscaliSummer.Progression.emblem.bundle", 256 * 1024);
                AssetBundle bundle = data != null ? AssetBundle.LoadFromMemory(data) : null;
                if (bundle == null) return false;
                Shader[] shaders = bundle.LoadAllAssets<Shader>();
                bundle.Unload(false);
                for (int i = 0; i < shaders.Length; i++)
                    if (shaders[i] != null && shaders[i].isSupported && shaders[i].name == "Hidden/BoscaliSummer/EmblemBake")
                        bake = new Material(shaders[i]) { name = "Boscali tail paint bake", hideFlags = HideFlags.HideAndDontSave };
            }
            catch (Exception error) { log?.LogWarning("[TailPaint] bake shader failed to load: " + error.Message); }
            return bake != null;
        }

        private Coat Bake(Texture source, Texture art, Marking marking)
        {
            var watch = Stopwatch.StartNew();
            RenderTexture previous = RenderTexture.active;
            RenderTexture work = null, painted = null;
            try
            {
                bool srgb = GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
                RenderTextureReadWrite space = srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear;

                work = RenderTexture.GetTemporary(source.width, source.height, 24, RenderTextureFormat.ARGB32, space);
                Graphics.Blit(source, work);
                RenderTexture.active = work;
                GL.Clear(true, false, Color.clear);

                bake.mainTexture = art;
                for (int pass = 0; pass < 2; pass++)
                    for (int f = 0; f < fins.Count; f++)
                        Stamp(fins[f].Key, fins[f].Value, pass);

                painted = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGB32, space)
                {
                    name = "BoscaliTailPaint_" + source.name,
                    useMipMap = true,
                    autoGenerateMips = false,
                    wrapMode = source.wrapMode,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = Mathf.Max(source.anisoLevel, 2),
                    hideFlags = HideFlags.HideAndDontSave,
                };
                Graphics.Blit(work, painted);
                painted.GenerateMips();
                if (source is Texture2D atlas && atlas.streamingMipmaps) atlas.ClearRequestedMipmapLevel();

                lastBakeMs = watch.Elapsed.TotalMilliseconds;
                bakes++;
                log?.LogInfo("[TailPaint] baked " + fins.Count + " fin(s) into " + source.name + " " + source.width + "x" +
                    source.height + " in " + lastBakeMs.ToString("0.0") + " ms (CPU submit; one-off).");

                bool opaque = source is Texture2D flat && (flat.format == TextureFormat.DXT1 || flat.format == TextureFormat.DXT1Crunched);
                return new Coat { Source = source, Marking = marking, Painted = painted, Alpha = !opaque, Srgb = srgb };
            }
            catch (Exception error)
            {
                log?.LogWarning("[TailPaint] bake failed for " + source.name + ": " + error.Message);
                if (painted != null) { painted.Release(); Destroy(painted); }
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                if (work != null) RenderTexture.ReleaseTemporary(work);
            }
        }

        private void Stamp(Mesh mesh, Spot spot, int pass)
        {
            float half = spot.Half * Margin, side = pass == 0 ? 1f : -1f;
            Vector3 normal = spot.Normal.normalized * side, up = spot.Up.normalized;
            Vector3 right = Vector3.Cross(normal, up);
            bake.SetVector(RightId, Axis(right / half, spot.Centre));
            bake.SetVector(UpId, Axis(up / half, spot.Centre));
            bake.SetVector(NormalId, Axis(normal, spot.Centre));

            for (int du = -1; du <= 1; du++)
                for (int dv = -1; dv <= 1; dv++)
                {
                    bake.SetVector(ParamsId, new Vector4(Opacity, HalfDepth, du, dv));
                    bake.SetPass(pass);
                    Graphics.DrawMeshNow(mesh, Matrix4x4.identity, 0);
                }
        }

        private static Vector4 Axis(Vector3 direction, Vector3 origin) =>
            new Vector4(direction.x, direction.y, direction.z, -Vector3.Dot(direction, origin));

        private void StartReadback(Coat coat)
        {
            coat.Reading = true;
            AsyncGPUReadback.Request(coat.Painted, 0, TextureFormat.RGBA32, request => OnRead(coat, request));
        }

        private void OnRead(Coat coat, AsyncGPUReadbackRequest request)
        {
            coat.Reading = false;

            if (this == null || request.hasError || coat.Painted == null || !coats.Contains(coat)) return;
            byte[] pixels = request.GetData<byte>().ToArray();
            int width = coat.Painted.width, height = coat.Painted.height;
            bool alpha = coat.Alpha;
            coat.Packing = Task.Run(() => LiveryCodec.Encode(pixels, width, height, alpha));
        }

        private void AdvancePacking()
        {
            for (int i = 0; i < coats.Count; i++)
            {
                Coat coat = coats[i];
                if (coat.Packing == null || !coat.Packing.IsCompleted) continue;
                Task<byte[]> done = coat.Packing;
                coat.Packing = null;
                if (done.Status != TaskStatus.RanToCompletion || coat.Painted == null) continue;
                try
                {
                    RenderTexture working = coat.Painted;
                    var packed = new Texture2D(working.width, working.height, coat.Alpha ? TextureFormat.DXT5 : TextureFormat.DXT1, true, !coat.Srgb)
                    {
                        name = working.name,
                        wrapMode = working.wrapMode,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = working.anisoLevel,
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                    packed.LoadRawTextureData(done.Result);
                    packed.Apply(false, true);
                    for (int k = 0; k < worn.Count; k++)
                        if (worn[k].Coat == coat && worn[k].Aircraft != null) Repaint(worn[k].Aircraft, working, packed);
                    coat.Packed = packed;
                    coat.Painted = null;
                    working.Release();
                    Destroy(working);
                    packs++;
                }
                catch (Exception error) { log?.LogWarning("[TailPaint] packing failed; keeping the unpacked copy: " + error.Message); }
            }
        }

        private void StripAll()
        {
            for (int i = 0; i < worn.Count; i++)
                if (worn[i].Aircraft != null) Repaint(worn[i].Aircraft, worn[i].Coat.Current, worn[i].Coat.Source);
            worn.Clear();

            for (int i = 0; i < coats.Count; i++) Release(coats[i]);
            coats.Clear();
        }

        private static void Release(Coat coat)
        {
            if (coat.Painted != null) { coat.Painted.Release(); Destroy(coat.Painted); coat.Painted = null; }
            if (coat.Packed != null) { Destroy(coat.Packed); coat.Packed = null; }
            coat.Packing = null;
        }

        internal Dictionary<string, object> Readout()
        {
            long bytes = 0;
            int packedCoats = 0;
            for (int i = 0; i < coats.Count; i++)
            {
                Texture current = coats[i].Current;
                if (current == null) continue;
                if (coats[i].Packed != null) { packedCoats++; bytes += LiveryCodec.Size(current.width, current.height, coats[i].Alpha); }
                else bytes += (long)current.width * current.height * 4L * 4L / 3L;
            }
            return new Dictionary<string, object>
            {
                ["ok"] = true,
                ["mode"] = (forcedMode ?? settings.EmblemPaint.Value).ToString(),
                ["emblem"] = forcedEmblem ?? settings.Emblem.Value,
                ["status"] = Status,
                ["shader"] = bake != null ? 1 : 0,
                ["aircraftPainted"] = worn.Count,
                ["coats"] = coats.Count,
                ["coatsPacked"] = packedCoats,
                ["coatBytes"] = bytes,
                ["bakes"] = bakes,
                ["packs"] = packs,
                ["lastBakeMs"] = lastBakeMs,
                ["unfit"] = unfit.Count,
                ["numberLeftOff"] = finsShared ? 1 : 0,
            };
        }

        internal Dictionary<string, object> Shoot(string name, float side, float distance)
        {
            if (shotFin == null) return new Dictionary<string, object> { ["ok"] = false, ["error"] = "no fin surveyed yet" };
            var rig = new GameObject("BoscaliTailPaintShot");
            RenderTexture target = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Vector3 centre = shotFin.TransformPoint(shotSpot.Centre);
                Vector3 normal = shotFin.TransformDirection(shotSpot.Normal).normalized * (side < 0f ? -1f : 1f);
                Vector3 up = shotFin.TransformDirection(shotSpot.Up).normalized;
                rig.transform.position = centre + normal * distance + up * (distance * 0.12f);
                rig.transform.rotation = Quaternion.LookRotation(centre - rig.transform.position, up);
                Camera camera = rig.AddComponent<Camera>();
                camera.fieldOfView = 30f; camera.nearClipPlane = 0.3f; camera.farClipPlane = 30000f;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var read = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                read.Apply();
                string folder = System.IO.Path.Combine(BepInEx.Paths.CachePath, "BoscaliSummer");
                System.IO.Directory.CreateDirectory(folder);
                string file = System.IO.Path.Combine(folder, "tailpaint-" + System.IO.Path.GetFileNameWithoutExtension(name ?? "shot") + ".png");
                System.IO.File.WriteAllBytes(file, read.EncodeToPNG());
                Destroy(read);
                Dictionary<string, object> result = Readout();
                result["file"] = file;
                result["fin"] = shotFin.name;
                return result;
            }
            catch (Exception error) { return new Dictionary<string, object> { ["ok"] = false, ["error"] = error.Message }; }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Destroy(rig);
            }
        }

        internal Dictionary<string, object> Apply(Dictionary<string, object> args)
        {
            if (args != null)
            {
                if (args.TryGetValue("mode", out object mode) && mode is string modeText &&
                    Enum.TryParse(modeText, true, out EmblemPaint parsed)) forcedMode = parsed;
                if (args.TryGetValue("emblem", out object emblem) && emblem is string emblemText &&
                    EmblemDesign.TryParse(emblemText, out _)) forcedEmblem = emblemText;
            }
            nextPoll = 0f;
            return Readout();
        }
    }

#if !PUBLIC_RELEASE

    public static class TailPaintAutomation
    {
        public static Dictionary<string, object> Configure(Dictionary<string, object> args)
        {
            TailPaint paint = TailPaint.Live;
            if (paint == null) return new Dictionary<string, object> { ["ok"] = false, ["error"] = "no tail paint service in this scene" };
            return paint.Apply(args);
        }

        public static Dictionary<string, object> Readout(Dictionary<string, object> args)
        {
            TailPaint paint = TailPaint.Live;
            return paint != null ? paint.Readout()
                : new Dictionary<string, object> { ["ok"] = false, ["error"] = "no tail paint service in this scene" };
        }

        public static Dictionary<string, object> Capture(Dictionary<string, object> args)
        {
            TailPaint paint = TailPaint.Live;
            if (paint == null) return new Dictionary<string, object> { ["ok"] = false, ["error"] = "no tail paint service in this scene" };
            float Number(string key, float fallback) =>
                args != null && args.TryGetValue(key, out object value) && value != null
                    ? Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture) : fallback;
            return paint.Shoot(args != null && args.TryGetValue("name", out object name) ? name as string : null,
                Number("side", 1f), Mathf.Clamp(Number("distance", 7f), 2f, 60f));
        }
    }
#endif
}
