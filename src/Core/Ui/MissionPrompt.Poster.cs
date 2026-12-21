using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Core.Ui
{
    internal enum PosterKind : byte { Picture, Beam, Band, Disc }
    internal enum PosterMotion : byte { Still, Drift, Fly }

    // One cutout of a faction's living propaganda poster: what it shows, where its pivot sits (scene pixels from the top-left,
    // y down), how deep it is for parallax (0 the sky .. 1 nearest) and how it moves. A scene draws its pieces in list order.
    internal sealed class PosterPiece
    {
        public PosterKind Kind;
        public string Asset = "";
        public float Depth, X, Y, Width, Length;          // Length: a beam's reach or a band's height; pictures keep their aspect
        public Vector2 Pivot = new Vector2(.5f, .5f);     // within the piece, from its bottom-left
        public Color Tint = Color.white, Bottom = Color.white;
        public PosterMotion Motion;
        public Vector2 Travel;                            // drift: px per second; fly: the whole path
        public float Period = 1f, Hold, Angle;
        public float WrapMin = -500f, WrapMax = 2200f;    // a drift wraps between these x
        public int Copies = 1;
        public Vector2 Spacing;                           // between copies: a formation, a column, a fan
        public float Turn;                                // degrees between copies

        public static PosterPiece Picture(string asset, float depth, float x, float y, float width) =>
            new PosterPiece { Kind = PosterKind.Picture, Asset = asset, Depth = depth, X = x, Y = y, Width = width };

        // A soft wedge of light from (x, y) pointing straight up at angle 0, length px long and tipWidth px wide at its end.
        public static PosterPiece Beam(float depth, float x, float y, float length, float tipWidth, Color tint) =>
            new PosterPiece { Kind = PosterKind.Beam, Depth = depth, X = x, Y = y, Width = tipWidth, Length = length, Tint = tint, Pivot = new Vector2(.5f, 0f) };

        // A vertical gradient across the whole scene (sea, haze, a parade ground), its top edge at y.
        public static PosterPiece Band(float depth, float y, float height, Color top, Color bottom) =>
            new PosterPiece { Kind = PosterKind.Band, Depth = depth, X = -80f, Y = y, Width = 1860f, Length = height, Tint = top, Bottom = bottom, Pivot = new Vector2(0f, 1f) };

        // A flat ink disc (a sun, a halo) centred on (x, y).
        public static PosterPiece Disc(float depth, float x, float y, float radius, Color tint) =>
            new PosterPiece { Kind = PosterKind.Disc, Depth = depth, X = x, Y = y, Width = radius * 2f, Length = radius * 2f, Tint = tint };

        public PosterPiece Pin(float x, float y) { Pivot = new Vector2(x, y); return this; }
        public PosterPiece Tinted(Color tint) { Tint = tint; return this; }
        public PosterPiece Tilt(float degrees) { Angle = degrees; return this; }
        public PosterPiece Formation(int copies, float dx, float dy, float turn = 0f) { Copies = copies; Spacing = new Vector2(dx, dy); Turn = turn; return this; }

        public PosterPiece Drifting(float pixelsPerSecond, float wrapMin = -500f, float wrapMax = 2200f)
        {
            Motion = PosterMotion.Drift; Travel = new Vector2(pixelsPerSecond, 0f); WrapMin = wrapMin; WrapMax = wrapMax;
            return this;
        }

        // Crosses along (dx, dy) in seconds, then stays away for hold seconds.
        public PosterPiece Flying(float dx, float dy, float seconds, float hold)
        {
            Motion = PosterMotion.Fly; Travel = new Vector2(dx, dy); Period = seconds; Hold = hold;
            return this;
        }
    }

    // The two stock sides as living posters: a few flat, symbolic cutouts from core-ui (BoscaliSummer.Poster.*) over skies, suns
    // and rays drawn here. Scene space is 1700 x 866 with each side composed in its own half, centred on x 455 (the BDF's
    // home, left) or 1245 (PALA's, right); a card shows about y 290..770 of it. Only the clouds drift and one flight crosses.
    internal static class PosterScenes
    {
        public static PosterPiece[] For(string factionName) => factionName switch
        {
            "Boscali" => Boscali(),
            "Primeva" => Primeva(),
            _ => Array.Empty<PosterPiece>()
        };

        // The side a scene is composed for; shown on the other side, it plays mirrored.
        public static bool HomeRight(string factionName) => factionName == "Primeva";

        // Night, navy and gilt: the Lady of the Grove in her wreath and halo over the capital and the patron's carrier, the jets
        // climbing past behind her, the wall and its searchlight in front.
        private static PosterPiece[] Boscali()
        {
            Color gilt = new Color(.79f, .64f, .29f);
            return new[]
            {
                PosterPiece.Band(0f, -40f, 946f, new Color(.03f, .055f, .12f), new Color(.13f, .22f, .4f)),
                PosterPiece.Beam(.05f, 452f, 420f, 820f, 260f, gilt.WithAlpha(.07f)).Formation(16, 0f, 0f, 22.5f),
                PosterPiece.Disc(.06f, 452f, 420f, 155f, gilt.WithAlpha(.9f)),
                PosterPiece.Picture("bdf-wreath", .06f, 452f, 432f, 400f),
                PosterPiece.Picture("fx-cloud", .1f, 300f, 520f, 1000f).Tinted(new Color(.25f, .34f, .52f, .9f)).Drifting(3f, -700f, 1500f),
                PosterPiece.Picture("bdf-skyline", .16f, 452f, 580f, 940f).Pin(.5f, 0f),
                PosterPiece.Band(.2f, 570f, 330f, new Color(.06f, .11f, .22f), new Color(.02f, .04f, .09f)),
                PosterPiece.Picture("bdf-carrier", .24f, 200f, 582f, 360f).Pin(.5f, .05f),
                PosterPiece.Picture("bdf-jets", .32f, -250f, 640f, 360f).Tilt(-13f).Flying(1250f, -340f, 9f, 12f),
                PosterPiece.Picture("bdf-lady", .4f, 470f, 800f, 263f).Pin(.5f, 0f),
                // The wall's watchtower stands at the border, its searchlight held on the capital's sky.
                PosterPiece.Beam(.6f, 760f, 586f, 520f, 80f, new Color(1f, .96f, .85f, .07f)).Tilt(20f),
                PosterPiece.Picture("bdf-wall", .6f, 760f, 820f, 787f).Pin(.5f, 0f).Formation(2, -787f, 0f),
            };
        }

        // Dawn, terracotta and bone: Our Lady of the Salt before the rising sun over the coast and its palace, the patron's
        // cranes, the drone swarm crossing behind her, and the column marching past her feet.
        private static PosterPiece[] Primeva()
        {
            Color terracotta = new Color(.77f, .33f, .18f);
            return new[]
            {
                PosterPiece.Band(0f, -40f, 946f, new Color(.14f, .08f, .07f), new Color(.92f, .7f, .48f)),
                PosterPiece.Beam(.05f, 1250f, 510f, 980f, 300f, new Color(1f, .9f, .74f, .07f)).Formation(16, 0f, 0f, 22.5f),
                PosterPiece.Disc(.06f, 1250f, 510f, 230f, terracotta),
                PosterPiece.Picture("fx-cloud", .1f, 1360f, 450f, 1000f).Tinted(new Color(.96f, .84f, .72f, .75f)).Drifting(-3f, 200f, 2400f),
                PosterPiece.Picture("pala-coast", .18f, 1460f, 610f, 620f).Pin(.5f, 0f),
                PosterPiece.Picture("pala-cranes", .2f, 975f, 610f, 290f).Pin(.5f, 0f),
                PosterPiece.Band(.2f, 600f, 300f, new Color(.14f, .35f, .48f), new Color(.05f, .13f, .2f)),
                PosterPiece.Picture("pala-drones", .32f, 1920f, 300f, 240f).Flying(-1320f, -60f, 18f, 8f),
                PosterPiece.Picture("pala-lady", .4f, 1250f, 770f, 336f).Pin(.5f, 0f),
                PosterPiece.Picture("pala-column", .62f, 1250f, 850f, 1000f).Pin(.5f, 0f),
            };
        }
    }

    // One faction's poster in its card: the cutouts in scene space, scaled down around the focal point of the side's half so they
    // fill the card's (clipping) art window, and posed every frame. FocusX keeps the window inside the scene (half of ViewW
    // plus a margin), or the strip past the scene's edge escapes the dim.
    internal sealed class PosterSide : MonoBehaviour
    {
        private const float SceneW = 1700f, SceneH = 866f, FocusX = 520f, FocusY = 530f, ViewW = 1000f;
        private const float DriftX = 28f, DriftY = 14f, Rise = 60f, Push = .035f;
        private sealed class Actor
        {
            public PosterPiece Piece;
            public RectTransform[] Parts;
            public Graphic[] Graphics;
            public float[] Alphas;
        }

        private readonly List<Actor> actors = new List<Actor>();
        private Image dim;
        private Color accent;
        private bool right, mirror;
        private string scene;

        public AvFrame Frame;   // the card's outline, lit in the side's colour while the side is chosen

        public string Scene => scene;

        public int Pieces { get; private set; }   // cutouts with art loaded, for the sim probe

        public static PosterSide Make(RectTransform art, bool right, Color accent, float width, float height)
        {
            RectTransform root = AvLay.Child(art, right ? "PosterRight" : "PosterLeft");
            float scale = width / ViewW, focusX = right ? SceneW - FocusX : FocusX;
            AvLay.Place(root, width * .5f - focusX * scale, height * .5f - FocusY * scale, SceneW, SceneH);
            root.localScale = new Vector3(scale, scale, 1f);
            PosterSide side = root.gameObject.AddComponent<PosterSide>();
            side.right = right; side.accent = accent;
            side.dim = AvLay.Solid(root, "Dim", new Color(.03f, .035f, .05f, 0f));
            AvLay.Place(side.dim.rectTransform, 0f, 0f, SceneW, SceneH);
            side.dim.raycastTarget = false;
            return side;
        }

        public void Show(string factionName)
        {
            string wanted = factionName ?? "";
            if (wanted == scene) return;
            scene = wanted;
            mirror = PosterScenes.HomeRight(wanted) != right;
            foreach (Actor actor in actors) foreach (RectTransform part in actor.Parts) if (part != null) Destroy(part.gameObject);
            actors.Clear();
            Pieces = 0;
            RectTransform root = (RectTransform)transform;
            foreach (PosterPiece piece in PosterScenes.For(wanted))
            {
                Texture2D art = piece.Kind == PosterKind.Picture ? Cutout(piece.Asset) : null;
                if (piece.Kind == PosterKind.Picture && art == null) continue;
                var actor = new Actor { Piece = piece, Parts = new RectTransform[piece.Copies], Graphics = new Graphic[piece.Copies], Alphas = new float[piece.Copies] };
                for (int c = 0; c < piece.Copies; c++)
                {
                    RectTransform part = AvLay.Child(root, piece.Kind == PosterKind.Picture ? piece.Asset : piece.Kind.ToString());
                    part.pivot = piece.Pivot;
                    Graphic graphic;
                    if (piece.Kind == PosterKind.Picture)
                    {
                        RawImage image = part.gameObject.AddComponent<RawImage>();
                        image.texture = art;
                        part.sizeDelta = new Vector2(piece.Width, piece.Width * art.height / art.width);
                        graphic = image;
                    }
                    else if (piece.Kind == PosterKind.Beam || piece.Kind == PosterKind.Disc)
                    {
                        graphic = piece.Kind == PosterKind.Beam ? part.gameObject.AddComponent<PosterBeam>() : part.gameObject.AddComponent<PosterDisc>();
                        part.sizeDelta = new Vector2(piece.Width, piece.Length);
                    }
                    else
                    {
                        Image band = part.gameObject.AddComponent<Image>();
                        AvSurfaceGradient.Apply(band, piece.Tint, piece.Bottom);
                        part.sizeDelta = new Vector2(piece.Width, piece.Length);
                        graphic = band;
                    }
                    graphic.raycastTarget = false;
                    graphic.color = piece.Kind == PosterKind.Band ? Color.clear : piece.Tint.WithAlpha(0f);
                    actor.Parts[c] = part; actor.Graphics[c] = graphic; actor.Alphas[c] = 0f;
                }
                if (piece.Kind == PosterKind.Picture) Pieces++;
                actors.Add(actor);
            }
            dim.rectTransform.SetAsLastSibling();
        }

        // time: seconds since the page opened; pointer: -1..1 across the deck, y down; focus: 0..1 how much this side is chosen.
        public void Pose(float time, Vector2 pointer, float focus, float dimming)
        {
            var focal = new Vector2(right ? SceneW - FocusX : FocusX, FocusY);
            float push = Push * focus;
            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                PosterPiece p = actor.Piece;
                float k = Mathf.Clamp01((time - .08f - p.Depth * .55f) / .75f);
                float reveal = k * k * (3f - 2f * k);
                float rise = p.Kind == PosterKind.Picture && p.Depth > .05f ? (1f - reveal) * Rise : 0f;
                for (int c = 0; c < actor.Parts.Length; c++)
                {
                    Vector2 at = new Vector2(p.X, p.Y) + p.Spacing * c;
                    float angle = p.Angle + p.Turn * c, alpha = 1f;
                    Move(p, time, ref at, ref alpha);
                    if (mirror) { at.x = SceneW - at.x; angle = -angle; }
                    at.x -= pointer.x * DriftX * p.Depth;
                    at.y -= pointer.y * DriftY * p.Depth + rise;
                    at = focal + (at - focal) * (1f + push * p.Depth);
                    float scale = 1f + push * p.Depth;
                    RectTransform part = actor.Parts[c];
                    part.anchoredPosition = new Vector2(at.x, -at.y);
                    part.localEulerAngles = new Vector3(0f, 0f, angle);
                    part.localScale = new Vector3(mirror ? -scale : scale, scale, 1f);
                    alpha *= reveal;
                    if (Mathf.Abs(alpha - actor.Alphas[c]) < .004f) continue;
                    actor.Alphas[c] = alpha;
                    Graphic graphic = actor.Graphics[c];
                    graphic.enabled = alpha > .004f;
                    graphic.color = p.Kind == PosterKind.Band ? Color.white.WithAlpha(alpha) : p.Tint.WithAlpha(p.Tint.a * alpha);
                }
            }
            // The other side sinks into a cold grey while this one is chosen, and the chosen card's frame lights in its colour.
            float shade = dimming * .45f;
            if (!Mathf.Approximately(dim.color.a, shade)) dim.color = dim.color.WithAlpha(shade);
            if (Frame != null) Frame.Paint(Color.clear, accent.WithAlpha(Mathf.Lerp(.3f, .9f, focus)));
        }

        private static void Move(PosterPiece p, float time, ref Vector2 at, ref float alpha)
        {
            if (p.Motion == PosterMotion.Drift)
                at.x = p.WrapMin + Mathf.Repeat(at.x - p.WrapMin + p.Travel.x * time, p.WrapMax - p.WrapMin);
            else if (p.Motion == PosterMotion.Fly)
            {
                float u = Mathf.Repeat(time, p.Period + p.Hold) / p.Period;
                if (u >= 1f) { alpha = 0f; return; }
                at += p.Travel * u;
                alpha = Mathf.SmoothStep(0f, 1f, u / .06f) * (1f - Mathf.SmoothStep(0f, 1f, (u - .9f) / .1f));
            }
        }

        // Cutouts load once, compressed: the posters hold about thirty pictures.
        private static Texture2D Cutout(string asset)
        {
            string png = "BoscaliSummer.Poster." + asset + ".png", jpg = "BoscaliSummer.Poster." + asset + ".jpg";
            string name = AssetStore.Has(png) ? png : AssetStore.Has(jpg) ? jpg : null;
            return name != null ? AssetStore.Texture(name, mipChain: true, compress: true) : null;
        }
    }

    // Runs both posters: parallax from the mouse (or a slow idle drift), and the card under the pointer or keyboard focus is
    // chosen: its poster leans in a little and its frame lights while the other dims.
    internal sealed class PosterDirector : MonoBehaviour
    {
        internal static Vector2? PointerOverride;   // sim captures pose the posters without a mouse: deck -1..1, y down
        internal static float? ClockOverride;       // and freeze their clock at a chosen second

        public PosterSide Left, Right;
        public RectTransform LeftJoin, RightJoin;
        public Rect LeftCard, RightCard;            // each side's card in deck pixels, y down
        public float Width, Height;

        private Vector2 pointer, pointerVelocity, lastMouse;
        private float opened, lastMove, focus, focusVelocity;
        private Canvas root;

        public float Hovered { get; private set; }   // -1 the left card is pointed at or its join button selected, 1 the right, 0 neither

        private void OnEnable() => Restart();

        // Plays the reveal again from its first frame, as when the page opens.
        internal void Restart()
        {
            opened = Time.unscaledTime;
            lastMove = -10f;
        }

        private void Update()
        {
            if (Left == null || Right == null) return;
            float now = Time.unscaledTime, time = ClockOverride ?? now - opened, dt = ClockOverride.HasValue ? 1f : Time.unscaledDeltaTime;
            Vector2 target = Idle(time);
            float chosen = 0f;
            if (PointerOverride.HasValue)
            {
                target = PointerOverride.Value;
                chosen = Side(new Vector2((target.x + 1f) * .5f * Width, (target.y + 1f) * .5f * Height));
            }
            else if (TryDeckPoint(out Vector2 deck))
            {
                Vector2 mouse = Input.mousePosition;
                if ((mouse - lastMouse).sqrMagnitude > 4f) { lastMouse = mouse; lastMove = now; }
                if (now - lastMove < 3f) target = new Vector2(deck.x / Width * 2f - 1f, deck.y / Height * 2f - 1f);
                chosen = Side(deck);
            }
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected != null && LeftJoin != null && selected.transform.IsChildOf(LeftJoin)) chosen = -1f;
            else if (selected != null && RightJoin != null && selected.transform.IsChildOf(RightJoin)) chosen = 1f;

            Hovered = chosen;
            pointer = ClockOverride.HasValue ? target : Vector2.SmoothDamp(pointer, target, ref pointerVelocity, .5f, Mathf.Infinity, dt);
            focus = ClockOverride.HasValue ? chosen : Mathf.SmoothDamp(focus, chosen, ref focusVelocity, .25f, Mathf.Infinity, dt);
            Left.Pose(time, pointer, Mathf.Max(0f, -focus), Mathf.Max(0f, focus));
            Right.Pose(time, pointer, Mathf.Max(0f, focus), Mathf.Max(0f, -focus));
        }

        private static Vector2 Idle(float time) => new Vector2(Mathf.Sin(time * .17f) * .35f, Mathf.Sin(time * .23f + 1.3f) * .2f);

        private float Side(Vector2 deck) => LeftCard.Contains(deck) ? -1f : RightCard.Contains(deck) ? 1f : 0f;

        private bool TryDeckPoint(out Vector2 deck)
        {
            deck = default;
            if (root == null) { Canvas canvas = GetComponentInParent<Canvas>(); root = canvas != null ? canvas.rootCanvas : null; }
            if (root == null) return false;
            var rect = (RectTransform)transform;
            Camera eye = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, Input.mousePosition, eye, out Vector2 local)) return false;
            Rect r = rect.rect;
            deck = new Vector2(local.x - r.xMin, r.yMax - local.y);
            return deck.x >= 0f && deck.y >= 0f && deck.x <= r.width && deck.y <= r.height;
        }
    }

    // A soft wedge of light: bright at its base (the pivot), fading toward its tip, with feathered sides.
    internal sealed class PosterBeam : MaskableGraphic
    {
        private static readonly float[] Across = { -1f, -.45f, 0f, .45f, 1f }, Glow = { 0f, .5f, 1f, .5f, 0f };

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            Color baseColour = color, tip = color;
            tip.a *= .22f;
            float cx = r.center.x, half = r.width * .5f;
            vh.AddVert(new Vector3(cx, r.yMin), baseColour, Vector4.zero);
            for (int i = 0; i < Across.Length; i++)
            {
                Color edge = tip;
                edge.a *= Glow[i];
                vh.AddVert(new Vector3(cx + Across[i] * half, r.yMax), edge, Vector4.zero);
            }
            for (int i = 1; i < Across.Length; i++) vh.AddTriangle(0, i, i + 1);
        }
    }

    // A flat ink disc, its rim softened by a faint ring.
    internal sealed class PosterDisc : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            float radius = Mathf.Min(r.width, r.height) * .5f;
            AvMesh.Disc(vh, r.center, radius - .5f, color, 96);
            AvMesh.Ring(vh, r.center, radius, .8f, color.WithAlpha(color.a * .45f), 96);
        }
    }

    // The film grain laid over the posters, drawn here.
    internal static class PosterTextures
    {
        private static Texture2D grain;

        public static Texture2D Grain()
        {
            if (grain != null) return grain;
            grain = new Texture2D(128, 128, TextureFormat.RGBA32, false)
            {
                name = "BoscaliSummer.PosterGrain", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[128 * 128];
            var random = new System.Random(7);
            for (int i = 0; i < pixels.Length; i++)
            {
                byte v = (byte)random.Next(0, 256);
                pixels[i] = new Color32(v, v, v, (byte)random.Next(60, 256));
            }
            grain.SetPixels32(pixels);
            grain.Apply(false, true);
            return grain;
        }
    }
}
