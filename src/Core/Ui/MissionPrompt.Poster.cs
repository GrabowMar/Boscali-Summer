using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Core.Ui
{
    internal enum PosterKind : byte { Picture, Beam, Band, Disc }
    internal enum PosterMotion : byte { Still, Drift, Fly, Burst, Sweep, Spin }

    // One cutout of a faction's living propaganda poster: what it shows, where its pivot sits (deck pixels from the top-left,
    // y down), how deep it is for parallax (0 the sky .. 1 nearest) and how it moves. A scene draws its pieces in list order.
    internal sealed class PosterPiece
    {
        public PosterKind Kind;
        public string Asset = "";
        public float Depth, X, Y, Width, Length;          // Length: a beam's reach or a band's height; pictures keep their aspect
        public Vector2 Pivot = new Vector2(.5f, .5f);     // within the piece, from its bottom-left
        public Color Tint = Color.white, Bottom = Color.white;
        public bool Flip;
        public PosterMotion Motion;
        public Vector2 Travel;                            // drift: px per second; fly: the whole path
        public float Period = 1f, Phase, Hold, Bob, BobPeriod = 4f, Rock, Angle, Swing, Grow, Flicker;
        public float WrapMin = -500f, WrapMax = 2200f;    // a drift wraps between these x
        public Rect Area;                                 // where bursts appear, deck pixels
        public int Copies = 1;
        public Vector2 Spacing;                           // between copies: a formation, a column, a fan
        public float Turn;                                // degrees between copies

        public static PosterPiece Picture(string asset, float depth, float x, float y, float width) =>
            new PosterPiece { Kind = PosterKind.Picture, Asset = asset, Depth = depth, X = x, Y = y, Width = width };

        // A soft wedge of light from (x, y) pointing straight up at angle 0, length px long and tipWidth px wide at its end.
        public static PosterPiece Beam(float depth, float x, float y, float length, float tipWidth, Color tint) =>
            new PosterPiece { Kind = PosterKind.Beam, Depth = depth, X = x, Y = y, Width = tipWidth, Length = length, Tint = tint, Pivot = new Vector2(.5f, 0f) };

        // A vertical gradient across the whole deck (sea, haze, a parade ground), its top edge at y.
        public static PosterPiece Band(float depth, float y, float height, Color top, Color bottom) =>
            new PosterPiece { Kind = PosterKind.Band, Depth = depth, X = -80f, Y = y, Width = 1860f, Length = height, Tint = top, Bottom = bottom, Pivot = new Vector2(0f, 1f) };

        // A flat ink disc (a sun, a halo) centred on (x, y).
        public static PosterPiece Disc(float depth, float x, float y, float radius, Color tint) =>
            new PosterPiece { Kind = PosterKind.Disc, Depth = depth, X = x, Y = y, Width = radius * 2f, Length = radius * 2f, Tint = tint };

        public PosterPiece Pin(float x, float y) { Pivot = new Vector2(x, y); return this; }
        public PosterPiece Tinted(Color tint) { Tint = tint; return this; }
        public PosterPiece Mirror() { Flip = true; return this; }
        public PosterPiece Tilt(float degrees) { Angle = degrees; return this; }
        public PosterPiece Flickering(float amount) { Flicker = amount; return this; }
        public PosterPiece Bobbing(float pixels, float seconds, float rockDegrees = 0f) { Bob = pixels; BobPeriod = seconds; Rock = rockDegrees; return this; }
        public PosterPiece Formation(int copies, float dx, float dy, float turn = 0f) { Copies = copies; Spacing = new Vector2(dx, dy); Turn = turn; return this; }

        public PosterPiece Drifting(float pixelsPerSecond, float wrapMin = -500f, float wrapMax = 2200f)
        {
            Motion = PosterMotion.Drift; Travel = new Vector2(pixelsPerSecond, 0f); WrapMin = wrapMin; WrapMax = wrapMax;
            return this;
        }

        public PosterPiece Flying(float dx, float dy, float seconds, float hold, float phase = 0f, float grow = 0f)
        {
            Motion = PosterMotion.Fly; Travel = new Vector2(dx, dy); Period = seconds; Hold = hold; Phase = phase; Grow = grow;
            return this;
        }

        public PosterPiece Bursting(float x, float y, float w, float h, float seconds, float hold, float phase = 0f, float grow = .6f)
        {
            Motion = PosterMotion.Burst; Area = new Rect(x, y, w, h); Period = seconds; Hold = hold; Phase = phase; Grow = grow;
            return this;
        }

        public PosterPiece Sweeping(float angle, float swing, float seconds, float phase = 0f)
        {
            Motion = PosterMotion.Sweep; Angle = angle; Swing = swing; Period = seconds; Phase = phase;
            return this;
        }

        public PosterPiece Spinning(float degreesPerSecond) { Motion = PosterMotion.Spin; Swing = degreesPerSecond; return this; }
    }

    // The two stock sides as living posters: a few flat, symbolic cutouts from core-ui (BoscaliSummer.Poster.*) over skies, suns
    // and rays drawn here. Deck space: 1700 x 866, the seam runs from x 920 at the top to 780 at the bottom, the header text
    // covers y < 240 and the faction blocks y > 600; skies stay dark at the top so the header reads over them.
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

        // Night, navy and gilt: the Lady of the Grove in her wreath and halo over the capital and the patron's carrier, the wall
        // and its searchlight in front of her, the jets climbing past.
        private static PosterPiece[] Boscali()
        {
            Color gilt = new Color(.79f, .64f, .29f);
            return new[]
            {
                PosterPiece.Band(0f, -40f, 946f, new Color(.03f, .055f, .12f), new Color(.13f, .22f, .4f)),
                PosterPiece.Beam(.05f, 452f, 420f, 820f, 260f, gilt.WithAlpha(.09f)).Formation(16, 0f, 0f, 22.5f).Spinning(1.1f),
                PosterPiece.Disc(.06f, 452f, 420f, 155f, gilt.WithAlpha(.9f)),
                PosterPiece.Picture("bdf-wreath", .06f, 452f, 432f, 400f),
                PosterPiece.Picture("fx-cloud", .1f, 300f, 520f, 1000f).Tinted(new Color(.25f, .34f, .52f, .9f)).Drifting(4f, -700f, 1500f),
                PosterPiece.Picture("bdf-skyline", .16f, 452f, 580f, 940f).Pin(.5f, 0f),
                PosterPiece.Band(.2f, 570f, 330f, new Color(.06f, .11f, .22f), new Color(.02f, .04f, .09f)),
                PosterPiece.Picture("bdf-carrier", .24f, 200f, 582f, 360f).Pin(.5f, .05f).Drifting(3f, -400f, 1300f).Bobbing(.8f, 7f, .25f),
                PosterPiece.Picture("bdf-lady", .4f, 470f, 800f, 263f).Pin(.5f, 0f).Bobbing(2f, 6.5f),
                // The wall's watchtower stands at the border, its searchlight sweeping the capital's sky.
                PosterPiece.Beam(.6f, 760f, 586f, 720f, 90f, new Color(1f, .96f, .85f, .15f)).Sweeping(20f, 14f, 9f),
                PosterPiece.Picture("bdf-wall", .6f, 760f, 820f, 787f).Pin(.5f, 0f).Formation(2, -787f, 0f),
                PosterPiece.Picture("fx-flak", .5f, 0f, 0f, 110f).Bursting(600f, 290f, 250f, 110f, 1.4f, 2.6f).Formation(2, 0f, 0f),
                PosterPiece.Picture("bdf-jets", .9f, -250f, 640f, 360f).Tilt(-13f).Flying(1250f, -340f, 6f, 5f),
            };
        }

        // Dawn, terracotta and bone: Our Lady of the Salt before the rising sun over the coast and its palace, the patron's
        // cranes, a rocket climbing from behind the cliffs, the drone swarm, and the column marching past her feet.
        private static PosterPiece[] Primeva()
        {
            Color terracotta = new Color(.77f, .33f, .18f);
            return new[]
            {
                PosterPiece.Band(0f, -40f, 946f, new Color(.14f, .08f, .07f), new Color(.92f, .7f, .48f)),
                PosterPiece.Beam(.05f, 1250f, 510f, 980f, 300f, new Color(1f, .9f, .74f, .1f)).Formation(16, 0f, 0f, 22.5f).Spinning(-1.1f),
                PosterPiece.Disc(.06f, 1250f, 510f, 230f, terracotta),
                PosterPiece.Picture("fx-cloud", .1f, 1360f, 450f, 1000f).Tinted(new Color(.96f, .84f, .72f, .75f)).Drifting(-4f, 200f, 2400f),
                // It rises out of the cliffs and fades under the SITREP rather than climbing through it.
                PosterPiece.Picture("pala-rocket", .14f, 1590f, 640f, 90f).Pin(.5f, .1f).Flying(0f, -340f, 5f, 7f, .25f),
                PosterPiece.Picture("pala-coast", .18f, 1460f, 610f, 620f).Pin(.5f, 0f),
                PosterPiece.Picture("pala-cranes", .2f, 975f, 610f, 290f).Pin(.5f, 0f),
                PosterPiece.Band(.2f, 600f, 300f, new Color(.14f, .35f, .48f), new Color(.05f, .13f, .2f)),
                PosterPiece.Picture("fx-burst", .26f, 0f, 0f, 80f).Bursting(940f, 560f, 280f, 40f, .9f, 6f, .4f, .5f),
                PosterPiece.Picture("pala-lady", .4f, 1250f, 770f, 336f).Pin(.5f, 0f).Bobbing(2f, 6.5f),
                PosterPiece.Picture("pala-drones", .5f, 1920f, 300f, 240f).Flying(-1320f, -60f, 14f, 8f).Bobbing(4f, 2.4f, 1.5f),
                PosterPiece.Picture("pala-column", .62f, 1250f, 850f, 1000f).Pin(.5f, 0f).Bobbing(1.4f, .9f),
            };
        }
    }

    // One faction's half of the deploy page: its cutouts, stencil-clipped to its side of the slanted seam, posed every frame.
    internal sealed class PosterSide : MonoBehaviour
    {
        private const float DriftX = 34f, DriftY = 18f, Rise = 150f, Push = .07f;
        private sealed class Actor
        {
            public PosterPiece Piece;
            public RectTransform[] Parts;
            public Graphic[] Graphics;
            public float[] Alphas;
        }

        private readonly List<Actor> actors = new List<Actor>();
        private PosterMask mask;
        private RawImage sheen;
        private Image dim, glow;
        private Color accent;
        private bool right, mirror;
        private string scene;
        private float width, height, chosen, pulseAt = -10f;

        public string Scene => scene;

        public int Pieces { get; private set; }   // cutouts with art loaded, for the sim probe

        public static PosterSide Make(RectTransform parent, bool right, Color accent, float seamTop, float seamBottom, float width, float height)
        {
            RectTransform root = AvLay.Child(parent, right ? "PosterRight" : "PosterLeft");
            AvLay.Place(root, 0f, 0f, width, height);
            PosterSide side = root.gameObject.AddComponent<PosterSide>();
            side.right = right; side.accent = accent; side.width = width; side.height = height;
            side.mask = root.gameObject.AddComponent<PosterMask>();
            side.mask.RightSide = right; side.mask.SeamTop = seamTop; side.mask.SeamBottom = seamBottom; side.mask.raycastTarget = false;
            root.gameObject.AddComponent<UnityEngine.UI.Mask>().showMaskGraphic = false;
            side.sheen = AvLay.Child(root, "Sheen").gameObject.AddComponent<RawImage>();
            side.sheen.texture = PosterTextures.Sheen(); side.sheen.raycastTarget = false; side.sheen.enabled = false;
            RectTransform shine = side.sheen.rectTransform;
            shine.anchorMin = shine.anchorMax = new Vector2(0f, 1f); shine.pivot = new Vector2(.5f, .5f);
            shine.sizeDelta = new Vector2(260f, height * 1.9f);
            side.glow = AvLay.Solid(root, "Glow", accent.WithAlpha(0f));
            AvLay.Place(side.glow.rectTransform, 0f, 0f, width, height);
            side.glow.raycastTarget = false;
            side.dim = AvLay.Solid(root, "Dim", new Color(.03f, .035f, .05f, 0f));
            AvLay.Place(side.dim.rectTransform, 0f, 0f, width, height);
            return side;
        }

        public void SetSeam(float top, float bottom)
        {
            if (Mathf.Approximately(mask.SeamTop, top) && Mathf.Approximately(mask.SeamBottom, bottom)) return;
            mask.SeamTop = top; mask.SeamBottom = bottom; mask.SetVerticesDirty();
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
            sheen.rectTransform.SetAsLastSibling();
            glow.rectTransform.SetAsLastSibling();
            dim.rectTransform.SetAsLastSibling();
        }

        // time: seconds since the page opened; pointer: -1..1 across the deck, y down; focus: 0..1 how much this side is chosen.
        public void Pose(float time, Vector2 pointer, float focus, float dimming)
        {
            var focal = new Vector2(right ? width * .75f : width * .25f, height * .48f);
            float push = Push * focus;
            for (int i = 0; i < actors.Count; i++)
            {
                Actor actor = actors[i];
                PosterPiece p = actor.Piece;
                float k = Mathf.Clamp01((time - .08f - p.Depth * .55f) / .75f);
                float reveal = k * k * (3f - 2f * k);
                float rise = p.Kind == PosterKind.Picture && p.Depth > .05f ? (1f - EaseOutBack(k)) * Rise : 0f;
                for (int c = 0; c < actor.Parts.Length; c++)
                {
                    Vector2 at = new Vector2(p.X, p.Y) + p.Spacing * c;
                    float angle = p.Angle + p.Turn * c, scale = 1f, alpha = 1f;
                    Move(p, c, time, ref at, ref angle, ref scale, ref alpha);
                    if (mirror) { at.x = width - at.x; angle = -angle; }
                    at.x -= pointer.x * DriftX * p.Depth;
                    at.y -= pointer.y * DriftY * p.Depth + rise;
                    at = focal + (at - focal) * (1f + push * p.Depth);
                    scale *= 1f + push * p.Depth;
                    RectTransform part = actor.Parts[c];
                    part.anchoredPosition = new Vector2(at.x, -at.y);
                    part.localEulerAngles = new Vector3(0f, 0f, angle);
                    part.localScale = new Vector3(p.Flip != mirror ? -scale : scale, scale, 1f);
                    alpha *= reveal;
                    if (Mathf.Abs(alpha - actor.Alphas[c]) < .004f) continue;
                    actor.Alphas[c] = alpha;
                    Graphic graphic = actor.Graphics[c];
                    graphic.enabled = alpha > .004f;
                    graphic.color = p.Kind == PosterKind.Band ? Color.white.WithAlpha(alpha) : p.Tint.WithAlpha(p.Tint.a * alpha);
                }
            }
            // Choosing a side flashes it once in its colour (on the real clock, so a frozen sim pose shows no flash) and quickens
            // its sheen; the other side sinks into a cold grey, which is what makes the chosen one read as the vivid one.
            float now = Time.unscaledTime;
            if (focus > .5f && chosen <= .5f) pulseAt = now;
            chosen = focus;
            float pulse = Mathf.Exp(-(now - pulseAt) * 6f);
            PoseSheen(time, focus);
            float wash = pulse * .16f;
            Color glowing = Color.Lerp(accent, new Color(1f, .97f, .9f), .5f).WithAlpha(wash);
            if (glow.color != glowing) { glow.color = glowing; glow.enabled = wash > .004f; }
            float shade = dimming * .62f;
            if (!Mathf.Approximately(dim.color.a, shade)) dim.color = dim.color.WithAlpha(shade);
        }

        private static void Move(PosterPiece p, int copy, float time, ref Vector2 at, ref float angle, ref float scale, ref float alpha)
        {
            switch (p.Motion)
            {
                case PosterMotion.Drift:
                    at.x = p.WrapMin + Mathf.Repeat(at.x - p.WrapMin + p.Travel.x * time, p.WrapMax - p.WrapMin);
                    break;
                case PosterMotion.Fly:
                {
                    float cycle = p.Period + p.Hold, u = Mathf.Repeat(time + p.Phase * cycle, cycle) / p.Period;
                    if (u >= 1f) { alpha = 0f; break; }
                    at += p.Travel * u;
                    scale += p.Grow * u;
                    alpha = Mathf.SmoothStep(0f, 1f, u / .06f) * (1f - Mathf.SmoothStep(0f, 1f, (u - .9f) / .1f));
                    break;
                }
                case PosterMotion.Burst:
                {
                    float cycle = p.Period + p.Hold, clock = time + (p.Phase + copy / (float)p.Copies) * cycle;
                    int round = Mathf.FloorToInt(clock / cycle);
                    float u = (clock - round * cycle) / p.Period;
                    if (u >= 1f) { alpha = 0f; break; }
                    at = new Vector2(p.Area.x + p.Area.width * Hash(round, copy * 7 + 1), p.Area.y + p.Area.height * Hash(round, copy * 7 + 2));
                    scale = .55f + p.Grow * (1f - (1f - u) * (1f - u));
                    alpha = Mathf.SmoothStep(0f, 1f, u / .08f) * Mathf.Pow(1f - u, 1.5f);
                    break;
                }
                case PosterMotion.Sweep:
                    angle += p.Swing * Mathf.Sin((time / p.Period + p.Phase) * Mathf.PI * 2f);
                    break;
                case PosterMotion.Spin:
                    angle += p.Swing * time;
                    break;
            }
            if (p.Bob != 0f) at.y += p.Bob * Mathf.Sin((time / p.BobPeriod + copy * .37f) * Mathf.PI * 2f);
            if (p.Rock != 0f) angle += p.Rock * Mathf.Sin((time / p.BobPeriod * .5f + copy * .21f) * Mathf.PI * 2f);
            if (p.Flicker > 0f) alpha *= 1f - p.Flicker * Hash(Mathf.FloorToInt(time * 14f), copy + 11);
        }

        // A soft band of light crosses the poster every few seconds, the left side first.
        private void PoseSheen(float time, float focus)
        {
            const float Lasts = 1.5f;
            float every = Mathf.Lerp(9f, 3.2f, focus);
            float u = (Mathf.Repeat(time - (right ? 6.5f : 2f), every)) / Lasts;
            bool on = u < 1f && time > 1.2f;
            if (sheen.enabled != on) sheen.enabled = on;
            if (!on) return;
            float x0 = right ? width * .42f : -260f, x1 = right ? width + 260f : width * .58f;
            sheen.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(x0, x1, u), -height * .5f);
            sheen.rectTransform.localEulerAngles = new Vector3(0f, 0f, right ? -18f : 18f);
            sheen.color = new Color(1f, .97f, .9f, (.13f + .17f * focus) * Mathf.Sin(u * Mathf.PI));
        }

        private static float EaseOutBack(float k)
        {
            const float C = 1.4f;
            float x = k - 1f;
            return 1f + (C + 1f) * x * x * x + C * x * x;
        }

        private static float Hash(int n, int salt)
        {
            float s = Mathf.Sin(n * 12.9898f + salt * 78.233f) * 43758.5453f;
            return s - Mathf.Floor(s);
        }

        // Cutouts load once, compressed: the posters hold about thirty pictures.
        private static Texture2D Cutout(string asset)
        {
            string png = "BoscaliSummer.Poster." + asset + ".png", jpg = "BoscaliSummer.Poster." + asset + ".jpg";
            string name = AssetStore.Has(png) ? png : AssetStore.Has(jpg) ? jpg : null;
            return name != null ? AssetStore.Texture(name, mipChain: true, compress: true) : null;
        }
    }

    // Runs both posters: parallax from the mouse (or a slow idle drift), the side under the pointer or keyboard focus pushes
    // in and widens while the other dims, and the seam with its VS mark follows.
    internal sealed class PosterDirector : MonoBehaviour
    {
        internal static Vector2? PointerOverride;   // sim captures pose the posters without a mouse: deck -1..1, y down
        internal static float? ClockOverride;       // and freeze their clock at a chosen second

        public PosterSide Left, Right;
        public VersusMarks Marks;
        public RectTransform Versus, LeftJoin, RightJoin;
        public RawImage Grain;
        public float SeamTop, SeamBottom, Width, Height, Spread = 56f;

        private Vector2 pointer, pointerVelocity, lastMouse;
        private float opened, lastMove, focus, focusVelocity, nextGrain;
        private Canvas root;

        public float Hovered { get; private set; }   // -1 the left poster is pointed at or its join button selected, 1 the right, 0 neither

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
                var deck = new Vector2((target.x + 1f) * .5f * Width, (target.y + 1f) * .5f * Height);
                if (deck.y > 150f) chosen = Side(deck);
            }
            else if (TryDeckPoint(out Vector2 deck))
            {
                Vector2 mouse = Input.mousePosition;
                if ((mouse - lastMouse).sqrMagnitude > 4f) { lastMouse = mouse; lastMove = now; }
                if (now - lastMove < 3f) target = new Vector2(deck.x / Width * 2f - 1f, deck.y / Height * 2f - 1f);
                if (deck.y > 150f) chosen = Side(deck);
            }
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected != null && LeftJoin != null && selected.transform.IsChildOf(LeftJoin)) chosen = -1f;
            else if (selected != null && RightJoin != null && selected.transform.IsChildOf(RightJoin)) chosen = 1f;

            Hovered = chosen;
            pointer = ClockOverride.HasValue ? target : Vector2.SmoothDamp(pointer, target, ref pointerVelocity, .4f, Mathf.Infinity, dt);
            focus = ClockOverride.HasValue ? chosen : Mathf.SmoothDamp(focus, chosen, ref focusVelocity, .28f, Mathf.Infinity, dt);
            float shift = -focus * Spread;
            Left.SetSeam(SeamTop + shift, SeamBottom + shift);
            Right.SetSeam(SeamTop + shift, SeamBottom + shift);
            Left.Pose(time, pointer, Mathf.Max(0f, -focus), Mathf.Max(0f, focus));
            Right.Pose(time, pointer, Mathf.Max(0f, focus), Mathf.Max(0f, -focus));
            if (Marks != null && !Mathf.Approximately(Marks.SeamTop, SeamTop + shift))
            {
                Marks.SeamTop = SeamTop + shift; Marks.SeamBottom = SeamBottom + shift;
                Marks.SetVerticesDirty();
            }
            if (Versus != null) Versus.anchoredPosition = new Vector2(shift, 0f);
            if (Grain != null && now >= nextGrain)
            {
                nextGrain = now + 1f / 24f;
                Rect uv = Grain.uvRect;
                Grain.uvRect = new Rect(UnityEngine.Random.value, UnityEngine.Random.value, uv.width, uv.height);
            }
        }

        private static Vector2 Idle(float time) => new Vector2(Mathf.Sin(time * .23f) * .45f, Mathf.Sin(time * .31f + 1.3f) * .28f);

        private float Side(Vector2 deck)
        {
            float seam = Mathf.Lerp(SeamTop, SeamBottom, deck.y / Height) - focus * Spread;
            return deck.x < seam ? -1f : 1f;
        }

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

    // The stencil shape of one poster half: everything left (or right) of the slanted seam, in deck pixels.
    internal sealed class PosterMask : MaskableGraphic
    {
        public bool RightSide;
        public float SeamTop, SeamBottom;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            float outer = RightSide ? r.width : 0f;   // the deck's own edge: nothing may spill past the window
            Color32 c = color;
            vh.AddVert(new Vector3(r.xMin + outer, r.yMax), c, Vector4.zero);
            vh.AddVert(new Vector3(r.xMin + SeamTop, r.yMax), c, Vector4.zero);
            vh.AddVert(new Vector3(r.xMin + SeamBottom, r.yMin), c, Vector4.zero);
            vh.AddVert(new Vector3(r.xMin + outer, r.yMin), c, Vector4.zero);
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(0, 2, 3);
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

    // A swallowtail ribbon in flat ink, with a stitched line along each long edge.
    internal sealed class PosterRibbon : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            float n = r.height * .45f, mid = r.center.y;
            Color ink = color, stitch = new Color(color.r * .7f, color.g * .7f, color.b * .7f, color.a);
            AvMesh.Quad(vh, r.xMin + n, r.yMin, r.xMax - n, r.yMax, ink);
            Fork(vh, r.xMin, r.xMin + n, r.yMin, mid, r.yMax, ink);
            Fork(vh, r.xMax, r.xMax - n, r.yMin, mid, r.yMax, ink);
            AvMesh.Quad(vh, r.xMin + n, r.yMax - 5f, r.xMax - n, r.yMax - 4f, stitch);
            AvMesh.Quad(vh, r.xMin + n, r.yMin + 4f, r.xMax - n, r.yMin + 5f, stitch);
        }

        // One forked end: the band from its tip x to where the body starts, with a notch cut to the middle.
        private static void Fork(VertexHelper vh, float tip, float body, float bottom, float mid, float top, Color ink)
        {
            AvMesh.Quad(vh, new Vector2(tip, top), new Vector2(body, top), new Vector2(body, mid), new Vector2(body, mid), ink);
            AvMesh.Quad(vh, new Vector2(body, mid), new Vector2(body, bottom), new Vector2(tip, bottom), new Vector2(tip, bottom), ink);
        }
    }

    // A printed seal: a hard offset shadow, a rim, a face split along the seam's lean (one colour per side, or the same
    // colour twice for a plain seal) and an optional thin ring inside the face.
    internal sealed class PosterSeal : MaskableGraphic
    {
        public Color Rim = Color.black, LeftFace = Color.white, RightFace = Color.white, Ring = Color.clear;
        public float RimWidth = 5f, Lean;   // Lean: the split's tilt from vertical in degrees, its top toward +x

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            Vector2 c = r.center;
            float radius = Mathf.Min(r.width, r.height) * .5f - 5f, face = radius - RimWidth, up = 90f - Lean;
            AvMesh.Disc(vh, c + new Vector2(5f, -5f), radius, new Color(0f, 0f, 0f, .45f), 64);
            AvMesh.Disc(vh, c, radius, Rim, 64);
            Half(vh, c, face, up, LeftFace);
            Half(vh, c, face, up + 180f, RightFace);
            if (LeftFace != RightFace)
            {
                Vector2 split = new Vector2(Mathf.Cos(up * Mathf.Deg2Rad), Mathf.Sin(up * Mathf.Deg2Rad)) * face;
                AvMesh.Segment(vh, c - split, c + split, 1.5f, Rim, 0f);
            }
            if (Ring.a > 0f) AvMesh.Ring(vh, c, face - 6f, .9f, Ring, 64);
        }

        // Half the face: a fan through 180 degrees counterclockwise from the given angle.
        private static void Half(VertexHelper vh, Vector2 c, float radius, float from, Color ink)
        {
            int start = vh.currentVertCount;
            vh.AddVert(c, ink, Vector4.zero);
            for (int i = 0; i <= 32; i++)
            {
                float a = (from + i * 180f / 32f) * Mathf.Deg2Rad;
                vh.AddVert(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, ink, Vector4.zero);
                if (i > 0) vh.AddTriangle(start, start + i, start + i + 1);
            }
        }
    }

    // Small textures the posters draw procedurally: the sheen band, film grain and an edge fade.
    internal static class PosterTextures
    {
        private static Texture2D sheen, grain, fade;

        public static Texture2D Sheen()
        {
            if (sheen != null) return sheen;
            sheen = Make("BoscaliSummer.PosterSheen", 64, 1, TextureWrapMode.Clamp);
            var pixels = new Color32[64];
            for (int i = 0; i < 64; i++) pixels[i] = new Color32(255, 255, 255, (byte)(255f * Mathf.Pow(Mathf.Sin(i / 63f * Mathf.PI), 2f)));
            sheen.SetPixels32(pixels);
            sheen.Apply(false, true);
            return sheen;
        }

        public static Texture2D Grain()
        {
            if (grain != null) return grain;
            grain = Make("BoscaliSummer.PosterGrain", 128, 128, TextureWrapMode.Repeat);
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

        // Opaque at u = 0, clear at u = 1.
        public static Texture2D Fade()
        {
            if (fade != null) return fade;
            fade = Make("BoscaliSummer.PosterFade", 32, 1, TextureWrapMode.Clamp);
            var pixels = new Color32[32];
            for (int i = 0; i < 32; i++) pixels[i] = new Color32(0, 0, 0, (byte)(255f * Mathf.Pow(1f - i / 31f, 1.6f)));
            fade.SetPixels32(pixels);
            fade.Apply(false, true);
            return fade;
        }

        private static Texture2D Make(string name, int w, int h, TextureWrapMode wrap) =>
            new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = name, wrapMode = wrap, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
            };
    }
}
