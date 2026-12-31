using System;
using System.Collections.Generic;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects.Fx;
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
    private const float ThighAlong = .62f, ThighLift = .10193f, ThighPitch = 5f;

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
            if (PilotAssets.GetKneeboardTextures(out Texture2D albedo, out Texture2D normalMap, out Texture2D mask))
            {
                hardware.SetTexture(ShaderIds.BaseMap, albedo);
                hardware.SetTexture(ShaderIds.BumpMap, normalMap);
                hardware.SetTexture(ShaderIds.MaskMap, mask);
                hardware.SetFloat(ShaderIds.HasNormalMap, 1f);
                hardware.SetFloat(ShaderIds.OwnedMaps, 1f);
            }
            else
            {
                hardwarePalette = new Texture2D(8, 1, TextureFormat.RGBA32, false)
                    { name = "Boscali.KneeboardHardware", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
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
            if (flip) { into.Add(i); into.Add(i + 2); into.Add(i + 1); into.Add(i); into.Add(i + 3); into.Add(i + 2); }
            else { into.Add(i); into.Add(i + 1); into.Add(i + 2); into.Add(i); into.Add(i + 2); into.Add(i + 3); }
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
        // Both tables fit all three suits: tools/pilots/kneeboard.py in the kit prints them.
        float[,] skin = rightThigh ? new float[,] {
            { .03196f, .02216f, .01461f, .00996f, .00904f, .01182f, .01840f },
            { .03236f, .02236f, .01271f, .00803f, .00791f, .01222f, .01831f },
            { .03298f, .02199f, .01287f, .00598f, .00758f, .01417f, .02181f },
            { .03325f, .02223f, .01331f, .00631f, .00766f, .01462f, .02293f },
            { .03334f, .02198f, .01460f, .00686f, .00920f, .01585f, .02373f },
            { .03443f, .02375f, .01575f, .00780f, .01027f, .01661f, .02622f },
            { .03635f, .02554f, .01715f, .00910f, .01208f, .01877f, .02770f }
        } : new float[,] {
            { .01869f, .01224f, .00885f, .00877f, .01302f, .02277f, .03141f },
            { .01890f, .01244f, .00733f, .00609f, .01205f, .02195f, .03256f },
            { .02212f, .01408f, .00782f, .00554f, .01321f, .02004f, .03277f },
            { .02346f, .01497f, .00772f, .00581f, .01411f, .02041f, .03322f },
            { .02432f, .01596f, .00872f, .00690f, .01487f, .02195f, .03388f },
            { .02681f, .01706f, .01002f, .00785f, .01603f, .02300f, .03410f },
            { .02788f, .01895f, .01212f, .00946f, .01677f, .02565f, .03579f }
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
            .00007f, .00540f, .01937f, .00727f, .03835f, .01093f, .05627f, .01819f,
            .07156f, .03005f, .08545f, .04346f, .09352f, .06086f, .09982f, .07921f,
            .10105f, .09838f, .09789f, .11750f, .09326f, .13632f, .08791f, .15497f,
            .07887f, .17183f, .06483f, .18522f, .04962f, .19697f, .03166f, .20432f,
            .01295f, .20941f, -.00624f, .20852f, -.02484f, .20384f, -.04256f, .19594f,
            -.05865f, .18568f, -.07038f, .17024f, -.07986f, .15347f, -.08589f, .13503f,
            -.08745f, .11578f, -.08640f, .09642f, -.08350f, .07723f, -.07616f, .05931f,
            -.06604f, .04282f, -.05222f, .02937f, -.03594f, .01880f, -.01841f, .01083f,
            .00001f, .00864f, .01723f, .01022f, .03420f, .01393f, .04999f, .02091f,
            .06361f, .03156f, .07497f, .04459f, .08382f, .05949f, .09006f, .07566f,
            .09119f, .09282f, .08996f, .11009f, .08463f, .12659f, .07755f, .14246f,
            .06965f, .15783f, .05524f, .16754f, .04021f, .17623f, .02480f, .18411f,
            .00765f, .18689f, -.00943f, .18871f, -.02600f, .18345f, -.04256f, .17820f,
            -.05475f, .16591f, -.06677f, .15336f, -.07409f, .13781f, -.07909f, .12116f,
            -.08164f, .10413f, -.08125f, .08677f, -.07748f, .06987f, -.07074f, .05399f,
            -.06041f, .04002f, -.04780f, .02830f, -.03284f, .01964f, -.01652f, .01369f,
        } : new[] {
            -.00008f, .00518f, .01829f, .01055f, .03606f, .01840f, .05245f, .02828f,
            .06543f, .04274f, .07636f, .05873f, .08320f, .07691f, .08699f, .09584f,
            .08675f, .11527f, .08491f, .13458f, .07983f, .15307f, .07002f, .16983f,
            .05829f, .18524f, .04336f, .19753f, .02556f, .20477f, .00682f, .20950f,
            -.01244f, .20752f, -.03161f, .20428f, -.04934f, .19695f, -.06584f, .18670f,
            -.07906f, .17263f, -.08759f, .15528f, -.09345f, .13675f, -.09836f, .11802f,
            -.10076f, .09873f, -.10003f, .07941f, -.09330f, .06118f, -.08552f, .04354f,
            -.07167f, .03007f, -.05633f, .01818f, -.03826f, .01114f, -.01947f, .00639f,
            -.00002f, .00867f, .01681f, .01286f, .03317f, .01904f, .04800f, .02798f,
            .06102f, .03960f, .07086f, .05388f, .07831f, .06968f, .08103f, .08690f,
            .08177f, .10437f, .07892f, .12160f, .07280f, .13790f, .06561f, .15385f,
            .05536f, .16797f, .04207f, .17910f, .02603f, .18543f, .00908f, .18975f,
            -.00816f, .18868f, -.02547f, .18622f, -.04103f, .17942f, -.05517f, .16914f,
            -.06847f, .15785f, -.07856f, .14382f, -.08466f, .12743f, -.09077f, .11105f,
            -.09170f, .09367f, -.08998f, .07629f, -.08422f, .05984f, -.07601f, .04456f,
            -.06409f, .03179f, -.04963f, .02196f, -.03429f, .01391f, -.01736f, .00953f,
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
        built.UploadMeshData(true);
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
        if (card != null) { FxRtPool.Disown(card); card.Release(); Object.Destroy(card); }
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
            var candidate = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32)
                { name = "Boscali.KneeboardCard", hideFlags = HideFlags.HideAndDontSave, useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            if (!FxRtPool.Own(candidate)) { Object.Destroy(candidate); return false; }
            if (!candidate.Create()) { FxRtPool.Disown(candidate); Object.Destroy(candidate); return false; }
            card = candidate;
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
