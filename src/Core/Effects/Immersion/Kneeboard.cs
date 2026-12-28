using System;
using System.Collections.Generic;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// The list of kneeboard cards to choose from (MISSION CARD, LANDING CHECKLIST, KILROY and more); stores the player's
/// choice and loads the picture of the one shown.
/// </summary>
internal sealed class KneeboardGallery
{
    private static readonly (string Name, string Slug)[] Cards =
    {
        ("MISSION CARD", null),
        ("LANDING CHECKLIST", "landing-checklist"), ("SORTIE BINGO", "sortie-bingo"), ("KILROY", "kilroy"),
        ("LUCKY DUCK", "lucky-duck"), ("COME HOME SAFE", "come-home-safe"), ("HOW TO LAND", "how-to-land"),
        ("THREAT PLOT", "threat-plot"), ("APPROACH PLATE", "approach-plate"), ("TALLY BOARD", "tally-board"),
        ("CAS 9-LINE", "nine-line"), ("SQUADRON PATCH", "squadron-patch"), ("HISTORY EXAM", "history-exam"),
        ("YO BUDDY", "yo-buddy"), ("THREE STRIKES", "three-strikes"), ("TUNNEL RUN", "tunnel-run"),
        ("MISSILE KNOWS", "missile-knows"), ("ORANGE SKIES", "orange-skies"), ("COLD START", "cold-start"),
        ("DO NOT POST", "do-not-post"), ("MOAR BOOSTERS", "moar-boosters"), ("FOX CALLS", "fox-calls"),
        ("KILL COUNT", "kill-count"), ("FORM N-1", "nuke-form"), ("BUTTER", "butter"), ("SCOREBOARD", "scoreboard"),
        ("FLAT DOG", "flat-dog"), ("BARREL ROLL", "barrel-roll")
    };
    private readonly ImmersionSettings settings;
    private readonly Action changed;
    private Texture2D texture;
    private Sprite sprite;
    private int loaded = -1;

    internal KneeboardGallery(ImmersionSettings settings, Action changed) { this.settings = settings; this.changed = changed; }

    public int Count => Cards.Length;

    public int Selected
    {
        get => KneeboardCard.Wrap(settings.KneeboardCard.Value, Count);
        set
        {
            int next = KneeboardCard.Wrap(value, Count);
            if (next == settings.KneeboardCard.Value) return;
            settings.KneeboardCard.Value = next;
            changed?.Invoke();
        }
    }

    public string Name(int index) => Cards[KneeboardCard.Wrap(index, Count)].Name;
    public Texture2D Card(int index) { Load(index); return texture; }
    public Sprite Preview(int index) { Load(index); return sprite; }

    internal void Release()
    {
        if (sprite != null) Object.Destroy(sprite);
        if (texture != null) Object.Destroy(texture);
        sprite = null; texture = null; loaded = -1;
    }

    private void Load(int index)
    {
        index = KneeboardCard.Wrap(index, Count);
        if (index == loaded) return;
        Release();
        loaded = index;
        string slug = Cards[index].Slug;
        if (slug == null) return;
        byte[] data = AssetStore.Bytes("BoscaliSummer.Immersion.Kneeboard." + slug + ".png", 512 * 1024);
        if (data == null || !AssetStore.TryReadImageDimensions(data, 1024, out int width, out int height)) return;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            { name = "Boscali.Kneeboard." + slug, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        if (!ImageConversion.LoadImage(tex, data, true) || tex.width != width || tex.height != height)
        {
            Object.Destroy(tex);
            return;
        }
        texture = tex;
        sprite = Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(.5f, .5f));
        sprite.name = "Boscali.Kneeboard." + slug + "Sprite";
    }
}

/// <summary>
/// Builds the board strapped to the pilot's thigh and prints the mission card on it (callsign, home base, loadout), redrawn
/// after a rearm, or shows the chosen picture.
/// </summary>
internal sealed class Kneeboard
{
    private const int Size = 512;
    private const float ThighAlong = .62f, ThighLift = .09501f, ThighPitch = 7f;

    private static readonly Color Paper = new Color(.4f, .39f, .34f), Ink = new Color(.02f, .022f, .02f);
    private static readonly Color PaperTint = new Color(.8f, .78f, .7f);
    private readonly List<KeyValuePair<string, int>> loadout = new List<KeyValuePair<string, int>>(12);
    private readonly Action markDirty;
    private readonly KneeboardSchedule schedule = new KneeboardSchedule();
    private GameObject quad;
    private Mesh mesh;
    private Material material, hardware, cardInk;
    private RenderTexture card;
    private Texture2D plain, hardwarePalette;
    private Aircraft aircraft;
    private bool cardValid, warned;

    internal KneeboardGallery Gallery;

    internal Kneeboard() { markDirty = () => schedule.MarkDirty(); }

    internal bool Bound => quad != null;
    internal Renderer Renderer { get; private set; }
    internal float LastRenderMs { get; private set; } = -1f;
    internal float LastLayoutMs { get; private set; } = -1f;
    internal float LastDrawMs { get; private set; } = -1f;
    internal int Renders { get; private set; }
    internal void MarkDirty() => schedule.MarkDirty();
    internal string Side { get; private set; } = "none";
    internal bool RightThigh { get; private set; }

    internal bool TryBeginBind() => schedule.BeginBind();

    internal void Bind(Transform thigh, Transform knee, Vector3 up, bool rightThigh, Aircraft owner, Shader shader)
    {
        Detach();
        schedule.BeginBind();
        if (thigh == null || knee == null || owner == null || shader == null || !shader.isSupported) return;
        Vector3 along = knee.position - thigh.position;
        if (along.sqrMagnitude < .01f) return;
        Vector3 forward = along.normalized;
        Vector3 top = Vector3.ProjectOnPlane(up, forward).normalized;
        if (top.sqrMagnitude < .5f) return;
        if (!ReferenceEquals(owner, aircraft))
        {
            Unsubscribe();
            aircraft = owner;
            cardValid = false;
            owner.OnRearmUnit += markDirty;
            owner.onLoadoutChanged += markDirty;
        }
        schedule.Bound(owner.GetInstanceID());
        Side = rightThigh ? "right" : "left";
        RightThigh = rightThigh;
        quad = new GameObject("Boscali.Kneeboard") { layer = 3 };

        quad.transform.SetPositionAndRotation(thigh.position + along * ThighAlong + top * ThighLift,
            Quaternion.LookRotation(-top, forward) * Quaternion.Euler(ThighPitch, 0, 0));
        quad.transform.SetParent(thigh, true);
        mesh = BoardMesh(rightThigh);
        quad.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = quad.AddComponent<MeshRenderer>();
        Renderer = renderer;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        if (material == null)
        {
            material = BodyMaterial(shader, "Boscali.Kneeboard", PaperTint, .05f);
            hardware = BodyMaterial(shader, "Boscali.KneeboardBoard", Color.white, .22f);
            hardwarePalette = new Texture2D(8, 1, TextureFormat.RGBA32, false)
                { name = "Boscali.KneeboardHardware", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            hardwarePalette.SetPixels(new[] {
                new Color(.075f, .085f, .073f),
                new Color(.035f, .041f, .035f),
                new Color(.27f, .29f, .27f),
                new Color(.46f, .44f, .37f),
                new Color(.28f, .19f, .07f),
                new Color(.10f, .11f, .095f),
                new Color(.018f, .021f, .018f),
                new Color(.36f, .34f, .25f) });
            hardwarePalette.Apply(false, true);
            hardware.SetTexture(ShaderIds.BaseMap, hardwarePalette);
            if (PilotAssets.GetKneeboardTextures(out Texture2D albedo, out Texture2D normalMap, out Texture2D mask))
            {
                hardware.SetTexture(ShaderIds.BaseMap, albedo);
                hardware.SetTexture(ShaderIds.BumpMap, normalMap);
                hardware.SetTexture(ShaderIds.MaskMap, mask);
                hardware.SetFloat(ShaderIds.HasNormalMap, 1f);
                hardware.SetFloat(ShaderIds.OwnedMaps, 1f);
            }
        }
        renderer.sharedMaterials = new[] { material, hardware };
        if (!ApplyPicture() && cardValid) material.SetTexture(ShaderIds.BaseMap, card);
    }

    private bool ApplyPicture()
    {
        Texture2D picture = Gallery != null ? Gallery.Card(Gallery.Selected) : null;
        if (picture == null) return false;
        material.SetTexture(ShaderIds.BaseMap, picture);
        return true;
    }

    internal void Tick()
    {
        if (quad == null || !schedule.TakeRender()) return;
        Render();
    }

    internal void SetVisible(bool visible) { if (quad != null && quad.activeSelf != visible) quad.SetActive(visible); }

    internal void SetLight(float level)
    {
        if (material != null) material.SetFloat(ShaderIds.LightLevel, level);
        if (hardware != null) hardware.SetFloat(ShaderIds.LightLevel, level);
    }

    private static Material BodyMaterial(Shader shader, string name, Color tint, float smoothness)
    {
        var made = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };
        made.SetFloat(ShaderIds.BodyVisible, 1f);
        made.SetFloat(ShaderIds.HeadMaskMode, 0f);
        made.SetFloat(ShaderIds.Smoothness, smoothness);
        made.SetColor(ShaderIds.BaseColor, tint);
        return made;
    }

    private static Mesh BoardMesh(bool rightThigh)
    {
        var vertices = new List<Vector3>(1800);
        var normals = new List<Vector3>(1800);
        var uvs = new List<Vector2>(1800);
        var card = new List<int>(6);
        var board = new List<int>(3000);
        void Face(List<int> into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, int swatch = 0, bool mapped = false)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            normals.Add(n); normals.Add(n); normals.Add(n); normals.Add(n);
            float left = (swatch + .04f) / 8f, right = (swatch + .96f) / 8f;
            uvs.Add(mapped ? new Vector2(0, 0) : new Vector2(left, .04f)); uvs.Add(mapped ? new Vector2(1, 0) : new Vector2(right, .04f));
            uvs.Add(mapped ? new Vector2(1, 1) : new Vector2(right, .96f)); uvs.Add(mapped ? new Vector2(0, 1) : new Vector2(left, .96f));
            bool flip = Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0f;
            if (flip) into.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            else into.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 n, int swatch)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(n); normals.Add(n); normals.Add(n);
            uvs.Add(new Vector2((swatch + .5f) / 8f, .5f));
            uvs.Add(new Vector2((swatch + .04f) / 8f, .04f)); uvs.Add(new Vector2((swatch + .96f) / 8f, .04f));
            board.Add(i);
            bool flip = Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0f;
            board.Add(i + (flip ? 2 : 1)); board.Add(i + (flip ? 1 : 2));
        }
        void Box(Vector3 min, Vector3 max, int swatch)
        {
            Vector3 center = (min + max) * .5f, half = (max - min) * .5f;
            float bevel = Mathf.Min(.0006f, Mathf.Min(half.x, Mathf.Min(half.y, half.z)) * .35f);

            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 Point(float a, float b)
                    {
                        Vector3 p = center; p[axis] += side * half[axis];
                        p[u] += a * (half[u] - bevel); p[v] += b * (half[v] - bevel); return p;
                    }
                    Vector3 n = Vector3.zero; n[axis] = side;
                    Face(board, Point(-1, -1), Point(1, -1), Point(1, 1), Point(-1, 1), n, swatch);
                }
                for (int su = -1; su <= 1; su += 2) for (int sv = -1; sv <= 1; sv += 2)
                {
                    Vector3 Edge(bool faceU, float end)
                    {
                        Vector3 p = center; p[axis] += end * (half[axis] - bevel);
                        p[u] += su * (half[u] - (faceU ? 0 : bevel));
                        p[v] += sv * (half[v] - (faceU ? bevel : 0)); return p;
                    }
                    Vector3 n = Vector3.zero; n[u] = su; n[v] = sv;
                    Face(board, Edge(true, -1), Edge(false, -1), Edge(false, 1), Edge(true, 1), n.normalized, swatch);
                }
            }
            for (int x = -1; x <= 1; x += 2) for (int y = -1; y <= 1; y += 2) for (int z = -1; z <= 1; z += 2)
                Triangle(center + new Vector3(x * half.x, y * (half.y - bevel), z * (half.z - bevel)),
                    center + new Vector3(x * (half.x - bevel), y * half.y, z * (half.z - bevel)),
                    center + new Vector3(x * (half.x - bevel), y * (half.y - bevel), z * half.z), new Vector3(x, y, z).normalized, swatch);
        }

        var rim = new[] { new Vector2(-.068f, -.100f), new Vector2(.068f, -.100f), new Vector2(.076f, -.092f),
            new Vector2(.076f, .092f), new Vector2(.068f, .100f), new Vector2(-.068f, .100f),
            new Vector2(-.076f, .092f), new Vector2(-.076f, -.092f) };
        for (int i = 0; i < rim.Length; i++)
        {
            Vector2 a = rim[i], b = rim[(i + 1) % rim.Length];
            Vector2 insetA = a * .98f, insetB = b * .98f;
            Vector3 pa = new Vector3(a.x, a.y, -.004f), pb = new Vector3(b.x, b.y, -.004f);
            Vector3 qa = new Vector3(insetA.x, insetA.y, -.006f), qb = new Vector3(insetB.x, insetB.y, -.006f);
            Vector3 side = new Vector3(b.y - a.y, a.x - b.x, 0).normalized;
            Triangle(Vector3.back * .006f, qa, qb, Vector3.back, 0);
            Face(board, pa, pb, qb, qa, (side + Vector3.back).normalized);
            Face(board, a, b, pb, pa, side);
            Triangle(Vector3.zero, b, a, Vector3.forward, 0);
        }

        float[] contactX = { -.055f, -.040f, -.020f, 0, .020f, .040f, .055f };
        // Both tables fit the suits of both sides: tools/pilots/kneeboard.py in the kit prints them.
        float[,] skin = rightThigh ? new float[,] {
            { .03571f, .02463f, .01481f, .00995f, .00958f, .01518f, .02334f },
            { .03551f, .02326f, .01268f, .00675f, .00793f, .01500f, .02303f },
            { .03455f, .02169f, .01294f, .00600f, .00715f, .01426f, .02318f },
            { .03349f, .02124f, .01338f, .00560f, .00757f, .01718f, .02513f },
            { .03342f, .02201f, .01315f, .00601f, .00834f, .01654f, .02644f },
            { .03540f, .02225f, .01313f, .00667f, .00957f, .01764f, .02824f },
            { .03866f, .02336f, .01392f, .01009f, .01014f, .01879f, .02916f }
        } : new float[,] {
            { .02338f, .01534f, .00970f, .00901f, .01414f, .02440f, .03583f },
            { .02389f, .01544f, .00817f, .00669f, .01286f, .02213f, .03431f },
            { .02357f, .01461f, .00783f, .00580f, .01337f, .02080f, .03397f },
            { .02546f, .01741f, .00793f, .00563f, .01312f, .02175f, .03470f },
            { .02746f, .01676f, .00860f, .00605f, .01285f, .02142f, .03551f },
            { .02866f, .01861f, .01037f, .00679f, .01318f, .02150f, .03548f },
            { .02968f, .01923f, .01038f, .01015f, .01419f, .02271f, .03583f }
        };
        float Saddle(float x, float y)
        {
            int col = 0;
            while (col < 5 && x > contactX[col + 1]) col++;
            float tx = Mathf.InverseLerp(contactX[col], contactX[col + 1], x);
            float row = Mathf.InverseLerp(-.075f, .075f, y) * 6;
            int r = Mathf.Min(5, (int)row);
            return Mathf.Lerp(Mathf.Lerp(skin[r, col], skin[r, col + 1], tx),
                Mathf.Lerp(skin[r + 1, col], skin[r + 1, col + 1], tx), row - r);
        }

        const int saddleSteps = 12, saddleRows = 6;
        for (int row = 0; row < saddleRows; row++) for (int i = 0; i < saddleSteps; i++)
        {
            float x0 = Mathf.Lerp(-.055f, .055f, i / (float)saddleSteps), x1 = Mathf.Lerp(-.055f, .055f, (i + 1f) / saddleSteps);
            float y0 = Mathf.Lerp(-.075f, .075f, row / (float)saddleRows), y1 = Mathf.Lerp(-.075f, .075f, (row + 1f) / saddleRows);
            Vector3 a = new Vector3(x0, y0, Saddle(x0, y0)), b = new Vector3(x1, y0, Saddle(x1, y0));
            Vector3 c = new Vector3(x1, y1, Saddle(x1, y1)), d = new Vector3(x0, y1, Saddle(x0, y1));
            Face(board, a, b, c, d, Vector3.Cross(b - a, d - a).normalized, 1);
            if (row == 0) Face(board, new Vector3(x0, y0, 0), new Vector3(x1, y0, 0), b, a, Vector3.down, 1);
            if (row == saddleRows - 1) Face(board, new Vector3(x0, y1, 0), d, c, new Vector3(x1, y1, 0), Vector3.up, 1);
            if (i == 0) Face(board, new Vector3(x0, y0, 0), a, d, new Vector3(x0, y1, 0), Vector3.left, 1);
            if (i == saddleSteps - 1) Face(board, new Vector3(x1, y0, 0), new Vector3(x1, y1, 0), c, b, Vector3.right, 1);
        }

        float[] wrap = rightThigh ? new[] {
            .00005f, .00576f, .01848f, .00670f, .03633f, .01177f, .05279f, .02030f,
            .06750f, .03158f, .07978f, .04543f, .08819f, .06191f, .09280f, .07953f,
            .09354f, .09807f, .09407f, .11660f, .09052f, .13482f, .08390f, .15211f,
            .07514f, .16836f, .06139f, .18082f, .04653f, .19167f, .02993f, .19998f,
            .01147f, .20163f, -.00702f, .20313f, -.02495f, .19931f, -.04147f, .19107f,
            -.05482f, .17851f, -.06684f, .16437f, -.07636f, .14886f, -.08152f, .13104f,
            -.08291f, .11255f, -.08261f, .09401f, -.07885f, .07589f, -.07234f, .05852f,
            -.06252f, .04285f, -.04974f, .02945f, -.03442f, .01907f, -.01772f, .01097f,
            -.00001f, .00593f, .01610f, .00784f, .03178f, .01210f, .04568f, .02043f,
            .05764f, .03144f, .06902f, .04304f, .07611f, .05749f, .08237f, .07249f,
            .08566f, .08797f, .08383f, .10410f, .07818f, .11933f, .07210f, .13441f,
            .06399f, .14840f, .05347f, .16078f, .03916f, .16849f, .02479f, .17597f,
            .00854f, .17613f, -.00726f, .17406f, -.02217f, .16758f, -.03707f, .16109f,
            -.05198f, .15461f, -.06287f, .14269f, -.06822f, .12746f, -.07274f, .11186f,
            -.07529f, .09587f, -.07470f, .07963f, -.07166f, .06371f, -.06578f, .04867f,
            -.05651f, .03533f, -.04463f, .02449f, -.03062f, .01635f, -.01553f, .01042f,
        } : new[] {
            .00006f, .00581f, .01764f, .01130f, .03449f, .01902f, .05014f, .02852f,
            .06282f, .04204f, .07217f, .05804f, .07815f, .07547f, .08236f, .09352f,
            .08244f, .11199f, .08002f, .13038f, .07642f, .14849f, .06741f, .16429f,
            .05532f, .17835f, .04004f, .18850f, .02372f, .19728f, .00623f, .20227f,
            -.01228f, .20197f, -.03042f, .19937f, -.04702f, .19117f, -.06300f, .18177f,
            -.07455f, .16730f, -.08313f, .15112f, -.08941f, .13368f, -.09401f, .11580f,
            -.09382f, .09730f, -.09320f, .07877f, -.08937f, .06096f, -.07993f, .04514f,
            -.06750f, .03146f, -.05255f, .02051f, -.03611f, .01201f, -.01831f, .00693f,
            -.00003f, .00681f, .01561f, .01099f, .03095f, .01647f, .04470f, .02498f,
            .05680f, .03587f, .06530f, .04968f, .07219f, .06446f, .07527f, .08038f,
            .07500f, .09667f, .07336f, .11280f, .06881f, .12836f, .06075f, .14253f,
            .05040f, .15491f, .03857f, .16612f, .02397f, .17201f, .00800f, .17523f,
            -.00806f, .17767f, -.02393f, .17534f, -.03912f, .16944f, -.05293f, .16101f,
            -.06348f, .14881f, -.07250f, .13524f, -.07889f, .12050f, -.08291f, .10470f,
            -.08506f, .08863f, -.08240f, .07285f, -.07692f, .05750f, -.06941f, .04320f,
            -.05806f, .03150f, -.04580f, .02093f, -.03172f, .01281f, -.01625f, .00786f,
        };

        for (int band = -1; band <= 1; band += 2)
        {
            float y0 = band * .058f - .013f, y1 = y0 + .026f;
            const int segments = 32;
            Vector2 WrapPoint(int i)
            {
                int k = (band < 0 ? 0 : 64) + ((i + segments) % segments) * 2;
                return new Vector2(wrap[k], wrap[k + 1]);
            }
            Vector3 Ring(int i, float y, float thickness)
            {
                Vector2 p = WrapPoint(i), before = p - WrapPoint(i - 1), after = WrapPoint(i + 1) - p;
                Vector2 normal = (new Vector2(before.y, -before.x).normalized + new Vector2(after.y, -after.x).normalized).normalized;
                p += normal * thickness;
                return new Vector3(p.x, y, p.y);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = i, b = i + 1;
                Vector2 edge = WrapPoint(b) - WrapPoint(a);
                Vector3 n = new Vector3(edge.y, 0, -edge.x).normalized;
                Face(board, Ring(a, y0, .0015f), Ring(b, y0, .0015f), Ring(b, y1, .0015f), Ring(a, y1, .0015f), n, 1);
                Face(board, Ring(a, y0, 0), Ring(a, y1, 0), Ring(b, y1, 0), Ring(b, y0, 0), -n, 1);
                Face(board, Ring(a, y0, 0), Ring(b, y0, 0), Ring(b, y0, .0015f), Ring(a, y0, .0015f), Vector3.down, 5);
                Face(board, Ring(a, y1, 0), Ring(a, y1, .0015f), Ring(b, y1, .0015f), Ring(b, y1, 0), Vector3.up, 5);
            }

            for (int side = -1; side <= 1; side += 2)
            {
                float widest = 0f, joinZ = float.MaxValue;
                for (int i = 0; i < segments; i++) widest = Mathf.Max(widest, side * WrapPoint(i).x);
                float joinX = side * Mathf.Min(.078f, widest - .0005f);     // a slim thigh is narrower than the board
                for (int i = 0; i < segments; i++)
                {
                    Vector2 a = WrapPoint(i), b = WrapPoint(i + 1);
                    if (joinX < Mathf.Min(a.x, b.x) || joinX > Mathf.Max(a.x, b.x) || Mathf.Abs(a.x - b.x) < .000001f) continue;
                    joinZ = Mathf.Min(joinZ, Mathf.Lerp(a.y, b.y, (joinX - a.x) / (b.x - a.x)));
                }
                Face(board, new Vector3(side * .075f, y0, -.004f), new Vector3(side * .075f, y1, -.004f),
                    new Vector3(joinX, y1, joinZ), new Vector3(joinX, y0, joinZ), Vector3.right * side, 1);
                Box(new Vector3(side * .073f - .003f, y0 - .002f, -.006f),
                    new Vector3(side * .073f + .003f, y1 + .002f, -.002f), 2);
            }
        }

        Box(new Vector3(-.0658f, -.086f, -.0085f), new Vector3(.0658f, .080f, -.0062f), 3);
        const float cardX = .065f, cardLow = -.085f, cardHigh = .079f, cardZ = -.009f;
        Face(card, new Vector3(-cardX, cardLow, cardZ), new Vector3(cardX, cardLow, cardZ), new Vector3(cardX, cardHigh, cardZ),
            new Vector3(-cardX, cardHigh, cardZ), Vector3.back, mapped: true);

        Box(new Vector3(-.024f, .0805f, -.0115f), new Vector3(.024f, .092f, -.0055f), 2);
        Box(new Vector3(-.022f, .0755f, -.0115f), new Vector3(.022f, .0805f, -.009f), 3);
        Box(new Vector3(-.024f, .081f, -.015f), new Vector3(-.019f, .091f, -.011f), 6);
        Box(new Vector3(.019f, .081f, -.015f), new Vector3(.024f, .091f, -.011f), 6);
        Box(new Vector3(-.018f, .089f, -.016f), new Vector3(.018f, .094f, -.0115f), 2);

        void Pencil(float low, float high, float radius, int swatch)
        {
            const int sides = 8;
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2 / sides, b = (i + 1) * Mathf.PI * 2 / sides;
                Vector3 p(float angle, float y) => new Vector3(.070f + Mathf.Sin(angle) * radius, y, -.012f + Mathf.Cos(angle) * radius);
                Vector3 n = new Vector3(Mathf.Sin((a + b) * .5f), 0, Mathf.Cos((a + b) * .5f));
                Face(board, p(a, low), p(b, low), p(b, high), p(a, high), n, swatch);
                Triangle(new Vector3(.070f, high, -.012f), p(a, high), p(b, high), Vector3.up, swatch);
            }
        }
        Pencil(-.069f, .050f, .0028f, 4);
        Pencil(.036f, .053f, .0032f, 6);
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * .25f, b = (i + 1) * Mathf.PI * .25f;
            Triangle(new Vector3(.070f + Mathf.Sin(a) * .0028f, -.069f, -.012f + Mathf.Cos(a) * .0028f),
                new Vector3(.070f, -.078f, -.012f),
                new Vector3(.070f + Mathf.Sin(b) * .0028f, -.069f, -.012f + Mathf.Cos(b) * .0028f),
                new Vector3(Mathf.Sin((a + b) * .5f), -.3f, Mathf.Cos((a + b) * .5f)).normalized, 4);
        }
        Pencil(-.079f, -.076f, .00065f, 6);
        // A folded elastic loop touches the pencil and returns into the backing on
        // both sides. Keep the outside edge inside the chamfer around the board.
        void PencilLoop(float y)
        {
            const float inner = .0028f, outer = .0039f, width = .006f;
            Vector3 end = Vector3.up * width;
            for (int side = -1; side <= 1; side += 2)
                Box(new Vector3(.070f + (side < 0 ? -outer : inner), y, -.012f),
                    new Vector3(.070f + (side < 0 ? -inner : outer), y + width, -.0055f), 1);
            Vector3 center = new Vector3(.070f, y, -.012f);
            Vector3 Normal(int i) => new Vector3(Mathf.Cos(i * Mathf.PI / 8), 0, -Mathf.Sin(i * Mathf.PI / 8));
            for (int i = 0; i < 8; i++)
            {
                Vector3 a = Normal(i), b = Normal(i + 1), normal = (a + b).normalized;
                Vector3 p = center + a * outer, q = center + b * outer;
                Vector3 r = center + a * inner, s = center + b * inner;
                Face(board, p, q, q + end, p + end, normal, 1);
                Face(board, r, s, s + end, r + end, -normal, 1);
                Face(board, p, q, s, r, Vector3.down, 5);
                Face(board, p + end, q + end, s + end, r + end, Vector3.up, 5);
            }
        }
        PencilLoop(-.042f);
        PencilLoop(.015f);
        Box(new Vector3(.068f, .030f, -.016f), new Vector3(.070f, .051f, -.014f), 2);
        var built = new Mesh { name = "Boscali.Kneeboard", subMeshCount = 2 };
        built.SetVertices(vertices); built.SetNormals(normals); built.SetUVs(0, uvs);
        built.SetTriangles(card, 0); built.SetTriangles(board, 1);
        built.RecalculateTangents(); built.RecalculateBounds();
        return built;
    }

    internal void Detach()
    {
        if (quad != null) Object.Destroy(quad);
        if (mesh != null) Object.Destroy(mesh);
        quad = null; mesh = null; Renderer = null; Side = "none";
        schedule.Detach();
    }

    internal void Release()
    {
        Detach();
        Unsubscribe();
        if (material != null) Object.Destroy(material);
        if (hardware != null) Object.Destroy(hardware);
        if (cardInk != null) Object.Destroy(cardInk);
        cardInk = null;
        hardware = null;
        if (card != null) { card.Release(); Object.Destroy(card); }
        if (plain != null) Object.Destroy(plain);
        if (hardwarePalette != null) Object.Destroy(hardwarePalette);
        material = null; card = null; plain = null; hardwarePalette = null; aircraft = null; cardValid = false;
        schedule.Reset();
    }

    private void Unsubscribe()
    {
        if ((object)aircraft == null) return;
        aircraft.OnRearmUnit -= markDirty;
        aircraft.onLoadoutChanged -= markDirty;
    }

    private void Render()
    {
        if (ApplyPicture()) return;
        string[] lines = KneeboardCard.Lines(aircraft.unitName, aircraft.definition != null ? aircraft.definition.unitName : null,
            Loadout(), HomeBase(), MissionManager.CurrentMission != null ? MissionManager.CurrentMission.Name : "Free flight", TimeOfDay());
        if (schedule.UseCamera)
        {
            var watch = Stopwatch.StartNew();
            bool rendered = RenderCard(lines);
            LastRenderMs = (float)watch.Elapsed.TotalMilliseconds;
            schedule.Recorded(LastRenderMs);
            Renders++;
            if (rendered) cardValid = true;
            if (!schedule.UseCamera && !warned)
            {
                warned = true;
                Plugin.Logger?.LogWarning($"[Immersion] Kneeboard card took {LastRenderMs:0.0} ms; later cards keep the last one.");
            }
        }

        material.SetTexture(ShaderIds.BaseMap, cardValid ? (Texture)card : PlainCard());
    }

    private bool RenderCard(string[] lines)
    {
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return false;
        if (card == null)
        {
            card = new RenderTexture(Size, Size, 16, RenderTextureFormat.ARGB32)
                { name = "Boscali.KneeboardCard", useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            card.Create();
        }
        GameObject holder = null;
        RenderTexture previous = RenderTexture.active;
        bool pushed = false;
        try
        {
            holder = new GameObject("Boscali.KneeboardText");
            holder.transform.position = new Vector3(0f, -50000f, 0f);
            var text = holder.AddComponent<TextMeshPro>();
            text.font = font;
            text.isOrthographic = true;
            text.fontSize = 28f;
            text.enableAutoSizing = true;
            text.fontSizeMin = 18f;
            text.fontSizeMax = 28f;
            text.fontStyle = FontStyles.Normal;
            text.color = Ink;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.richText = false;
            text.alignment = TextAlignmentOptions.TopLeft;
            const float left = Size * .055f, right = Size * .955f, bottom = Size * .035f, top = Size * .935f;
            text.rectTransform.sizeDelta = new Vector2(right - left, top - bottom);
            text.text = string.Join("\n", lines);
            var phase = Stopwatch.StartNew();
            text.ForceMeshUpdate(true, true);
            Material ink = text.fontSharedMaterial;
            Shader inkShader = PilotAssets.GetKneeboardInk();
            if (inkShader != null && font.atlasTexture != null)
            {
                if (cardInk == null) cardInk = new Material(inkShader) { name = "Boscali.KneeboardInk", hideFlags = HideFlags.HideAndDontSave };
                ink = cardInk;
            }
            LastLayoutMs = (float)phase.Elapsed.TotalMilliseconds;
            phase.Restart();
            RenderTexture.active = card;
            GL.PushMatrix();
            pushed = true;
            GL.LoadPixelMatrix(0f, Size, 0f, Size);
            GL.Clear(true, true, Paper);
            Matrix4x4 place = Matrix4x4.Translate(new Vector3((left + right) * .5f, (bottom + top) * .5f, 0f));
            if (cardInk != null && ink == cardInk)
            {
                PrintForm(text.textInfo, place.m03, place.m13);
                cardInk.SetTexture(ShaderIds.MainTex, font.atlasTexture);
                cardInk.SetColor(ShaderIds.Color, Ink);
            }
            bool drawn = ink != null && text.mesh != null && ink.SetPass(0);
            if (drawn) Graphics.DrawMeshNow(text.mesh, place);
            LastDrawMs = (float)phase.Elapsed.TotalMilliseconds;
            return drawn;
        }
        catch (Exception error)
        {
            if (!warned) { warned = true; Plugin.Logger?.LogWarning("[Immersion] Kneeboard card render failed: " + error.Message); }
            return false;
        }
        finally
        {
            if (pushed) GL.PopMatrix();
            RenderTexture.active = previous;
            if (holder != null) Object.DestroyImmediate(holder);
        }
    }

    // Print the rulings into the cached card with the same ink pass as the type.
    // TMP can change the line height for long names, so follow its actual baselines.
    private void PrintForm(TMP_TextInfo info, float x, float y)
    {
        if (info.lineCount <= KneeboardCard.SectionRow) return;
        static void Rule(float left, float bottom, float right, float top)
        {
            GL.Vertex3(left, bottom, 0); GL.Vertex3(right, bottom, 0);
            GL.Vertex3(right, top, 0); GL.Vertex3(left, top, 0);
        }

        cardInk.SetTexture(ShaderIds.MainTex, Texture2D.whiteTexture);
        float spacing = info.lineInfo[0].baseline - info.lineInfo[1].baseline;
        for (int pass = 0; pass < 2; pass++)
        {
            cardInk.SetVector(ShaderIds.Color, pass == 0
                ? new Vector4(.44f, .485f, .46f, 1f) : new Vector4(.025f, .068f, .07f, 1f));
            if (!cardInk.SetPass(0)) continue;
            GL.Begin(GL.QUADS);
            for (int i = 0; i < info.lineCount; i++)
            {
                TMP_LineInfo line = info.lineInfo[i];
                float mid = y + line.baseline + spacing * .29f;
                bool header = i == 0 || i == KneeboardCard.SectionRow;
                if (pass == 0)
                {
                    if (header) Rule(17, mid - spacing * .47f, Size - 17, mid + spacing * .47f);
                    else Rule(22, mid - spacing * .5f, Size - 22, mid - spacing * .5f + 1.5f);
                }
                else if (header)
                {
                    Rule(12, mid - spacing * .47f, 21, mid + spacing * .47f);
                    Rule(x + line.maxAdvance + 10, mid - 1.5f, Size - 26, mid + 1.5f);
                }
            }
            GL.End();
        }
    }

    private Texture2D PlainCard()
    {
        if (plain != null) return plain;
        plain = new Texture2D(8, 8, TextureFormat.RGBA32, false) { name = "Boscali.KneeboardPlain", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[64];
        for (int i = 0; i < 64; i++) pixels[i] = i >= 56 ? new Color(.22f, .23f, .22f) : Paper;
        plain.SetPixels32(pixels);
        plain.Apply(false, true);
        return plain;
    }

    private List<KeyValuePair<string, int>> Loadout()
    {
        loadout.Clear();
        List<WeaponStation> stations = aircraft.weaponStations;
        if (stations == null) return loadout;
        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStation station = stations[i];
            if (station == null || station.Cargo || station.WeaponInfo == null) continue;
            loadout.Add(new KeyValuePair<string, int>(station.WeaponInfo.weaponName, station.Ammo));
        }
        return loadout;
    }

    private string HomeBase()
    {
        Airbase best = null;
        float bestDistance = float.MaxValue;
        Vector3 at = aircraft.transform.position;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.disabled || airbase.CurrentHQ != aircraft.NetworkHQ) continue;
            float distance = (airbase.transform.position - at).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = airbase; }
        }
        if (best == null) return null;
        return best.SavedAirbase != null && !string.IsNullOrEmpty(best.SavedAirbase.DisplayName) ? best.SavedAirbase.DisplayName : best.name;
    }

    private static float TimeOfDay()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return level != null ? level.timeOfDay : float.NaN;
    }
}
