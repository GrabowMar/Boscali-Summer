using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Draws the external-view HUD: speed, altitude and heading boxes, fuel and throttle bars, bank arc and slip ball, plus the
/// target cam and missile cam cards, which the cockpit also shows.
/// </summary>
internal sealed class ThirdPersonHudCluster
{
    internal struct Flight
    {
        public float SpeedMps, AltitudeM, RadarAltM, ClimbMps, HeadingDeg, Mach, G, GLimit, Fuel, Throttle, BankDeg, SlipDeg;

        public float AoaDeg;

        public bool FuelBingo, FuelJoker, GearDown;
    }

    private readonly char[] buf = new char[48];
    private string fuelLegend, fuelLegendSpaced;

    private RectTransform canvasRoot;
    private RectTransform root;
    private TMP_FontAsset font;
    private Material fontMaterial;

    private Box spd, alt;
    private Box hdg;
    private TargetCardWidgets card, missile;

    private Texture missileFeed;
    private string missileName;
    private float missileRangeM;
    private bool missileLost;
    private float missileClosureMps = float.NaN, missileTtiS = float.NaN;

    public float CardAspectDeg = float.NaN;

    private bool builtActive, flightShown, hiddenClean;
    private AvVector symbols;
    private int lastSymbols, look = -1;
    private float lastScale = 1f;

    private struct Box
    {
        public RectTransform Root;
        public Image Shade;
        public TextMeshProUGUI Caption;

        public TextMeshProUGUI CaptionRight;
        public TextMeshProUGUI Value;
        public TextMeshProUGUI SubLine;
        public RectTransform Track;
        public Image Bar;
        public TextMeshProUGUI BarLabel;
        public float LastValue;
        public float LastSub;
        public float LastCaption;
        public float LastRight;
        public float LastBar;
        public AvUnits LastValueUnits, LastSubUnits;
        public string LastBarPrefix;
        public bool Initialized;
    }

    private struct TargetCardWidgets
    {
        public RectTransform Root;
        public Image Plate;
        public TextMeshProUGUI Name;
        public TextMeshProUGUI State;
        public TextMeshProUGUI Count;
        public TextMeshProUGUI Note;
        public TextMeshProUGUI[] Cells;
        public RawImage Feed;
        public bool Active;
        public string LastState, LastNote, LastCode, StateText;
        public float StripPt, LastPicW, LastPicH, LastTexAspect;
        public int LastCount;
        public int[] CellKey;

        public bool Locked;
    }

    public bool FlightShown => builtActive && flightShown;
    public bool FlightVisible => FlightShown && root != null && root.gameObject.activeInHierarchy &&
        (HudLayer.Over == null || HudLayer.Over.Group == null || HudLayer.Over.Group.alpha > 0.01f);

    private float symW, symH;
    private Color symInk;
    private RectF symTarget, symMissile, heading;

    /// <summary>Default: repaints the bank pointer and slip ball between reads, on the layout the last Present placed.</summary>
    public void Steer(float bankDeg, float slipDeg)
    {
        if (root == null || !FlightShown || symW <= 0f) return;
        PaintSymbols(symW, symH, symInk, symTarget, bankDeg, slipDeg, true, symMissile);
    }

    public bool TargetCardShown => builtActive && card.Active;

    public void SetMissileFeed(Texture feed, string name, float rangeM, bool lost, float closureMps = float.NaN, float ttiS = float.NaN)
    {
        missileFeed = feed;
        missileName = name;
        missileRangeM = rangeM;
        missileLost = lost;
        missileClosureMps = closureMps;
        missileTtiS = ttiS;
    }

    public RectF Board;

    /// <summary>Top of the bottom cam-feed row plus one gap, in canvas units (centre origin, y up); NaN when no feed shows. The corner airframe stands on it.</summary>
    public float FeedTop { get; private set; } = float.NaN;

    private RectF avoid;

    public bool Ensure()
    {
        if (root != null && canvasRoot != null) return true;
        root = null;
        canvasRoot = null;

        if (!NativeRefs.HudCanvas(out CombatHUD hud, out Canvas hudCanvas)) return false;

        Build(hud, hudCanvas);
        return root != null;
    }

    private void Build(CombatHUD hud, Canvas hudCanvas)
    {
        canvasRoot = hudCanvas.transform as RectTransform;
        if (canvasRoot == null) canvasRoot = hudCanvas.GetComponent<RectTransform>();

        WeaponStatus weaponStatus = hud.weaponStatus;
        TextMeshProUGUI nameLabel = weaponStatus != null ? weaponStatus.nameText : null;
        font = nameLabel != null ? nameLabel.font : null;
        fontMaterial = VanillaHudStyle.Glow(nameLabel != null ? nameLabel.fontSharedMaterial : null);

        var rootObject = new GameObject("BoscaliWingviewCluster", typeof(RectTransform));
        root = (RectTransform)rootObject.transform;
        root.SetParent(HudLayer.Ensure() ? HudLayer.Data : canvasRoot, false);
        root.anchorMin = new Vector2(0.5f, 0.5f);
        root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.anchoredPosition = Vector2.zero;
        root.sizeDelta = Vector2.zero;
        lastScale = 1f;

        spd = BuildBox("SPD", "SPD");
        alt = BuildBox("ALT", "ALT");
        hdg = BuildBox("HDG", null, withBar: false);
        card = BuildTargetCard("TargetCard", "Target cam");
        missile = BuildTargetCard("MissileCard", "Missile cam");

        symbols = AvVector.CreateHud(root, "Symbols", 900);
        lastSymbols = 0;
        look = -1;

        rootObject.SetActive(false);
        builtActive = false;
        hiddenClean = false;
        flightShown = true;
    }

    private TextMeshProUGUI Label(RectTransform parent, string name, TextAlignmentOptions alignment, float size,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        TextMeshProUGUI label = HudText.Make(parent, name, font, fontMaterial, alignment, size);
        label.rectTransform.anchorMin = anchorMin;
        label.rectTransform.anchorMax = anchorMax;
        label.rectTransform.offsetMin = offsetMin;
        label.rectTransform.offsetMax = offsetMax;
        return label;
    }

    private Box BuildBox(string name, string caption, bool withBar = true)
    {
        var boxObject = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)boxObject.transform;
        rect.SetParent(root, false);
        rect.pivot = new Vector2(0.5f, 0.5f);

        bool hasSub = caption != null;
        // The plate is the box itself: a feather-sized slab would run under the side bar and its label.
        Image shade = HudSprites.Child(rect, "Shade", null, sliced: false);
        shade.color = HudPlate.NavyColor;
        TextMeshProUGUI captionText = null, captionRight = null;
        if (hasSub)
        {
            captionText = Label(rect, "Caption", TextAlignmentOptions.TopLeft, NativeType.Label,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(7f, -19f), new Vector2(-7f, -4f));
            captionText.characterSpacing = HudType.Tracking(HudStep.Body);
            captionText.text = caption;
            captionRight = Label(rect, "CaptionRight", TextAlignmentOptions.TopRight, NativeType.Label,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(7f, -19f), new Vector2(-7f, -4f));
        }

        // 3 px lower than the 22 px value sat, so the 26 px digits clear the caption rule.
        TextMeshProUGUI value = Label(rect, "Value", hasSub ? TextAlignmentOptions.Left : TextAlignmentOptions.Center, NativeType.Emphasis,
            new Vector2(0f, hasSub ? 0.3f : 0f), new Vector2(1f, 1f), new Vector2(hasSub ? 7f : 0f, hasSub ? -3f : 0f), new Vector2(0f, hasSub ? -20f : 0f));

        // 3 px under its old seat: the 26 px digits above sat on it.
        TextMeshProUGUI sub = Label(rect, "SubLine", TextAlignmentOptions.Left, HudType.Body,
            Vector2.zero, new Vector2(1f, 0.34f), new Vector2(7f, 0f), new Vector2(0f, -3f));
        sub.gameObject.SetActive(hasSub);

        RectTransform track = null;
        Image bar = null;
        TextMeshProUGUI barLabel = null;
        if (withBar)
        {
            var trackObject = new GameObject(name + "Track", typeof(RectTransform), typeof(Image));
            track = (RectTransform)trackObject.transform;
            track.SetParent(root, false);
            track.pivot = new Vector2(0.5f, 0.5f);
            Image rail = trackObject.GetComponent<Image>();
            rail.raycastTarget = false;
            rail.sprite = AvSprites.White;
            rail.color = new Color(HudInk.TextEdge.R, HudInk.TextEdge.G, HudInk.TextEdge.B, 0.55f);

            bar = HudSprites.Child(track, "Bar", AvSprites.White, sliced: false);
            ((RectTransform)bar.transform).offsetMin = new Vector2(1.5f, 0f);
            ((RectTransform)bar.transform).offsetMax = new Vector2(-1.5f, 0f);

            bar.type = Image.Type.Filled;
            bar.fillMethod = Image.FillMethod.Vertical;
            bar.fillOrigin = 0;
            bar.fillAmount = 0f;

            barLabel = Label(track, "BarLabel", TextAlignmentOptions.Top, HudType.Value,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(-ThirdPersonHudLayout.BarLabelHalfWidth, -ThirdPersonHudLayout.BarLabelDrop), new Vector2(ThirdPersonHudLayout.BarLabelHalfWidth, -2f));
            barLabel.fontStyle = FontStyles.Bold;
            barLabel.characterSpacing = HudType.Tracking(HudStep.Value);
        }

        return new Box
        {
            Root = rect, Shade = shade, Caption = captionText, CaptionRight = captionRight, Value = value, SubLine = sub,
            Track = track, Bar = bar, BarLabel = barLabel,
            LastValue = float.NaN, LastSub = float.NaN, LastCaption = float.NaN, LastRight = float.NaN, LastBar = float.NaN
        };
    }

    private TargetCardWidgets BuildTargetCard(string name, string shelfName)
    {
        const float header = ThirdPersonHudLayout.TargetCardHeaderHeight, strip = FeedCorner.Strip;
        var cardObject = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)cardObject.transform;
        rect.SetParent(root, false);
        rect.pivot = new Vector2(0.5f, 0.5f);

        var feedObject = new GameObject("Feed", typeof(RectTransform), typeof(RawImage));
        RectTransform feedRect = (RectTransform)feedObject.transform;
        feedRect.SetParent(rect, false);
        feedRect.anchorMin = new Vector2(0f, 0f);
        feedRect.anchorMax = new Vector2(1f, 1f);
        feedRect.offsetMin = new Vector2(0f, strip);
        feedRect.offsetMax = new Vector2(0f, -header);
        RawImage feed = feedObject.GetComponent<RawImage>();
        feed.raycastTarget = false;

        TextMeshProUGUI count = Label(feedRect, "Count", TextAlignmentOptions.BottomLeft, NativeType.Emphasis,
            new Vector2(0f, 0f), new Vector2(0.6f, 0f), new Vector2(8f, 5f), new Vector2(0f, 32f));
        count.fontStyle = FontStyles.Bold;
        TextMeshProUGUI note = Label(feedRect, "Note", TextAlignmentOptions.BottomRight, NativeType.Label,
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 5f), new Vector2(-8f, 21f));

        Image plate = HudSprites.Child(rect, "HeaderPlate", null, sliced: false);
        plate.color = HudPlate.NavyColor;
        plate.rectTransform.anchorMin = new Vector2(0f, 1f);
        plate.rectTransform.offsetMin = new Vector2(0f, -header);

        TextMeshProUGUI title = HudText.Make(rect, "Name", font, fontMaterial, TextAlignmentOptions.MidlineLeft, NativeType.Label);
        title.rectTransform.anchorMin = title.rectTransform.anchorMax = title.rectTransform.pivot = new Vector2(0f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(FeedCorner.ShelfText, 0f);
        title.rectTransform.sizeDelta = new Vector2(150f, header - 3f);
        title.text = shelfName;
        title.fontStyle = FontStyles.Bold;

        TextMeshProUGUI state = HudText.Make(rect, "State", font, fontMaterial, TextAlignmentOptions.MidlineRight, NativeType.Label);
        state.rectTransform.anchorMin = state.rectTransform.anchorMax = state.rectTransform.pivot = new Vector2(1f, 1f);
        state.rectTransform.anchoredPosition = new Vector2(-FeedCorner.StateInset, 0f);
        state.rectTransform.sizeDelta = new Vector2(170f, header - 3f);
        state.fontStyle = FontStyles.Bold;

        var cells = new TextMeshProUGUI[3];
        var keys = new int[3];
        for (int i = 0; i < 3; i++)
        {
            cells[i] = Label(rect, "Cell" + i, i == 0 ? TextAlignmentOptions.MidlineLeft : i == 1 ? TextAlignmentOptions.Midline : TextAlignmentOptions.MidlineRight, NativeType.Label,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(3f, 0f), new Vector2(-3f, strip));
            keys[i] = int.MinValue + 1;
        }

        cardObject.SetActive(false);
        return new TargetCardWidgets
        {
            Root = rect, Plate = plate, Name = title, State = state, Count = count, Note = note, Cells = cells, CellKey = keys,
            Feed = feed, Active = false, StripPt = NativeType.Label, LastCount = -2, LastPicW = -1f, LastPicH = -1f
        };
    }

    public void Present(bool active, AvUnits units, in Flight f,
        Texture cameraTexture, string cameraCode, float rangeM, float closureMps, float scale)
    {
        FeedTop = float.NaN;
        if (root == null) return;

        bool shown = active || missileFeed != null || cameraTexture != null;
        if (shown != builtActive)
        {
            root.gameObject.SetActive(shown);
            builtActive = shown;
        }
        if (!shown) { MissileFeedCamera.CardOnScreen = true; return; }
        hiddenClean = false;
        if (look != HudLooks.Version) Restyle();
        if (active != flightShown)
        {
            flightShown = active;
            spd.Root.gameObject.SetActive(active);
            alt.Root.gameObject.SetActive(active);
            hdg.Root.gameObject.SetActive(active);
            spd.Track.gameObject.SetActive(active);
            alt.Track.gameObject.SetActive(active);
        }

        scale = float.IsFinite(scale) && scale > 0.1f ? scale : 1f;
        if (scale != lastScale)
        {
            root.localScale = new Vector3(scale, scale, 1f);
            lastScale = scale;
        }
        float inset = HudFraming.Inset(canvasRoot.rect.width, canvasRoot.rect.height, TacBoardState.Span);
        float screenW = (canvasRoot.rect.width - 2f * inset) / scale;
        float screenH = canvasRoot.rect.height / scale;
        if (screenW <= 0f || screenH <= 0f) return;
        avoid = new RectF(Board.CenterX / scale, Board.CenterY / scale, Board.Width / scale, Board.Height / scale);

        Color ink = VanillaHudStyle.Ink;
        Color caution = VanillaHudStyle.Caution;

        Color? spdLit, altLit;
        Color fuelColor;
        if (active)
        {
            RectF spdRect = ThirdPersonHudLayout.SpeedBox(screenW, screenH, avoid);
            RectF altRect = ThirdPersonHudLayout.AltitudeBox(screenW, screenH, avoid);
            PositionRect(spd.Root, spdRect);
            PositionRect(alt.Root, altRect);
            heading = HeadingRect(screenW, screenH);
            PositionRect(hdg.Root, heading);
            PositionRect(spd.Track, ThirdPersonHudLayout.SideBar(spdRect, outwardIsLeft: true));
            PositionRect(alt.Track, ThirdPersonHudLayout.SideBar(altRect, outwardIsLeft: false));

            bool overG = float.IsFinite(f.G) && Mathf.Abs(f.G) >= FlightLoad.CautionAt(f.GLimit);
            TerrainCue terrain = HudCues.Terrain(f.RadarAltM, f.ClimbMps);
            // Parked or landing on the gear is not a pull-up: the same rule as the cockpit alert.
            if (terrain == TerrainCue.PullUp && !AlertBoard.PullUp(terrain, f.ClimbMps, f.GearDown))
                terrain = -f.ClimbMps > HudCues.LowSinkMps ? TerrainCue.Low : TerrainCue.None;
            HudTone fuelTone = FuelEndurance.Tone(f.Fuel, f.FuelBingo, f.FuelJoker);
            fuelColor = fuelTone == HudTone.Info ? ink : caution;
            spdLit = overG ? caution : (Color?)null;
            altLit = terrain == TerrainCue.PullUp || terrain == TerrainCue.Low ? caution : (Color?)null;
            Style(spd, ink, spdLit);
            Style(alt, ink, altLit);
            Style(hdg, ink, null);
            // Keep the same left/right convention when the player leaves the cockpit.
            Fill(ref alt, Mathf.Clamp01(f.Throttle), ink, "THR ");
            string legend = FuelText.Legend(f.FuelBingo, f.FuelJoker, fuelTone);
            if (!ReferenceEquals(legend, fuelLegend)) { fuelLegend = legend; fuelLegendSpaced = legend + " "; }
            Fill(ref spd, Mathf.Clamp01(f.Fuel), fuelColor, fuelLegendSpaced);

            WriteSpeedCaption(overG);
            WriteSpeed(f.SpeedMps, units);
            WriteAltitude(f.AltitudeM, units);
            WriteAltCaption(f.RadarAltM, terrain, units);
            WriteHeading(f.HeadingDeg);
            WriteMachG(f.Mach, f.G);
            WriteAoa(overG ? float.NaN : f.AoaDeg);
            WriteClimb(f.ClimbMps, units);
        }

        // Feeds form the bottom row: target in the corner, missile beside it (passing the target as both column cards makes it step left onto the floor); the airframe stands on the row (FeedTop).
        RectF keepOff = active ? ThirdPersonHudLayout.AltitudeBlock(screenW, screenH, avoid) : default;
        // V3: the cards stand clear of the game's damage schematic and its lit failure flags (canvas px, centre origin).
        RectF native = NativeSchematic.Box(canvasRoot);
        RectF schematic = new RectF(native.CenterX / scale, native.CenterY / scale, native.Width / scale, native.Height / scale);
        RectF targetRect = ThirdPersonHudLayout.TargetCard(screenW, screenH, cameraTexture != null, schematic, avoid, keepOff);
        RectF missileRect = cameraTexture != null
            ? ThirdPersonHudLayout.MissileCard(screenW, screenH, targetRect, avoid, keepOff, targetRect)
            : ThirdPersonHudLayout.MissileCard(screenW, screenH, schematic, avoid, keepOff);
        float rowTop = cameraTexture != null ? targetRect.Top : missileFeed != null ? missileRect.Top : float.NaN;
        FeedTop = (rowTop + ThirdPersonHudLayout.CardGap) * scale;

        PresentTargetCard(cameraTexture, cameraCode, rangeM, closureMps, targetRect, ink, units);
        PresentMissileCard(missileRect, ink, units);

        MissileFeedCamera.CardOnScreen = !(missile.Active && !(root.gameObject.activeInHierarchy && (HudLayer.Over == null || HudLayer.Over.Group == null || HudLayer.Over.Group.alpha > 0.01f)));
        symW = screenW; symH = screenH; symInk = ink;
        symTarget = cameraTexture != null ? targetRect : default;
        symMissile = missileFeed != null ? missileRect : default;
        PaintSymbols(screenW, screenH, ink, symTarget, f.BankDeg, f.SlipDeg, active, symMissile);
    }

    // A style switch: every plate takes the new navy; Default gets its bold digits and capital card titles back.
    private void Restyle()
    {
        look = HudLooks.Version;
        bool visor = HudLooks.Default;
        Color navy = HudPlate.NavyColor;
        FontStyles weight = visor ? FontStyles.Bold : FontStyles.Normal;
        Restyle(spd, navy, weight);
        Restyle(alt, navy, weight);
        Restyle(hdg, navy, weight);
        card.Plate.color = navy;
        missile.Plate.color = navy;
        card.Name.text = visor ? "TARGET CAM" : "Target cam";
        missile.Name.text = visor ? "MISSILE CAM" : "Missile cam";
    }

    private static void Restyle(Box box, Color navy, FontStyles weight)
    {
        box.Shade.color = navy;
        box.Value.fontStyle = weight;
        if (box.Caption != null) box.Caption.fontStyle = weight;
        // The keyline eats regular strokes at 14 px, so the small readings vanished over cloud.
        if (box.CaptionRight != null) box.CaptionRight.fontStyle = weight;
        box.SubLine.fontStyle = weight;
    }

    // Default's bank arc and slip ball hang this far under the heading box (see BankAndSlip).
    private const float BankDepth = 50f;

    // The game's weapon hint ("OUT OF RANGE") rides about 160 px over the aim point: step the heading box, and Default's arc under it, clear.
    private RectF HeadingRect(float screenW, float screenH)
    {
        RectF box = ThirdPersonHudLayout.HeadingBox(screenW, screenH, avoid);
        if (!HintRect(out RectF hint)) return box;
        float below = HudLooks.Default ? BankDepth : 0f;
        RectF block = ThirdPersonHudLayout.KeepClearOf(new RectF(box.CenterX, box.CenterY - below * 0.5f, box.Width, box.Height + below), hint, ThirdPersonHudLayout.GuardMargin);
        return box.WithCenter(block.CenterX, block.CenterY + below * 0.5f);
    }

    private bool HintRect(out RectF rect)
    {
        rect = default;
        TextMeshProUGUI hint = ThirdPersonWeaponProjection.Hint(SceneSingleton<CombatHUD>.i);
        if (hint == null || !hint.isActiveAndEnabled || string.IsNullOrEmpty(hint.text)) return false;
        Bounds ink = hint.textBounds;
        if (!(ink.size.x > 0f) || !(ink.size.y > 0f)) return false;
        Vector3 low = root.InverseTransformPoint(hint.rectTransform.TransformPoint(ink.min));
        Vector3 high = root.InverseTransformPoint(hint.rectTransform.TransformPoint(ink.max));
        rect = new RectF((low.x + high.x) * 0.5f, (low.y + high.y) * 0.5f, Mathf.Abs(high.x - low.x), Mathf.Abs(high.y - low.y));
        return true;
    }

    private static void Style(Box box, Color ink, Color? lit)
    {
        HudTokens t = VanillaHudStyle.Tokens;
        bool visor = HudLooks.Default;
        AvBind.Color(box.Value, visor ? VanillaHudStyle.InkHi : t.Hi);
        if (box.Caption != null) AvBind.Color(box.Caption, lit ?? (visor ? ink : t.Dim));
        if (box.CaptionRight != null) AvBind.Color(box.CaptionRight, ink);
        AvBind.Color(box.SubLine, ink);
    }

    private void Fill(ref Box box, float amount, Color color, string prefix)
    {
        AvBind.Color(box.Bar, color);
        AvBind.Color(box.BarLabel, color == VanillaHudStyle.Ink ? VanillaHudStyle.InkHi : color);

        float key = Mathf.Round(amount * 100f);
        if (box.LastBar == key && ReferenceEquals(box.LastBarPrefix, prefix)) return;
        // A 56 px bar needs no more precision than its percentage. Keep their updates together.
        box.Bar.fillAmount = key * 0.01f;
        int len = AvNumFormat.Append(buf, 0, prefix);
        len = AvNumFormat.Write(buf, len, key, 0);
        buf[len++] = '%';
        box.BarLabel.SetText(buf, 0, len);
        box.LastBar = key;
        box.LastBarPrefix = prefix;
    }

    private void PaintSymbols(float screenW, float screenH, Color ink, RectF targetCard, float bankDeg, float slipDeg, bool flight, RectF missileCard)
    {
        bool visor = HudLooks.Default;
        int key = (int)screenW * 7919 + (int)screenH * 31 + (int)(lastScale * 100f) * 977 + Code(ink) * 17 +
            Mathf.RoundToInt(targetCard.CenterX * 5f + targetCard.CenterY + targetCard.Height) * 11 + (flight ? 19 : 0) +
            Mathf.RoundToInt(missileCard.CenterX * 3f + missileCard.CenterY + missileCard.Height) * 23 +
            Mathf.RoundToInt(avoid.CenterX) * 15485863 + Mathf.RoundToInt(avoid.CenterY) * 32452843 + Mathf.RoundToInt(avoid.Width) * 49979687 + Mathf.RoundToInt(avoid.Height) * 67867967;
        key += (card.Locked ? 7 : 0) * 104723 + HudLooks.Version * 1000003 + Mathf.RoundToInt(heading.CenterX) * 131 + Mathf.RoundToInt(heading.CenterY) * 137 +
            (visor ? Mathf.RoundToInt(bankDeg / 2f) * 104729 + Mathf.RoundToInt(slipDeg) * 7 : 0);
        if (key == lastSymbols) return;
        lastSymbols = key;

        AvQuadBuffer b = symbols.Buffer;
        b.Clear();
        if (flight)
        {
            RectF spdRect = ThirdPersonHudLayout.SpeedBox(screenW, screenH, avoid);
            RectF altRect = ThirdPersonHudLayout.AltitudeBox(screenW, screenH, avoid);
            CaptionRule(b, spdRect, ink.ToRgba());
            CaptionRule(b, altRect, ink.ToRgba());
            Scale(b, ThirdPersonHudLayout.SideBar(spdRect, outwardIsLeft: true), ink.ToRgba());
            Scale(b, ThirdPersonHudLayout.SideBar(altRect, outwardIsLeft: false), ink.ToRgba());
            if (visor)
            {
                BankAndSlip(b, heading, bankDeg, slipDeg, HudInk.TextEdge.WithAlpha(0.52f), 1f);
                BankAndSlip(b, heading, bankDeg, slipDeg, ink.ToRgba(), 0f);
            }
        }
        if (targetCard.Height > 0f)
        {
            FeedCorner.Frame(b, targetCard.Left, targetCard.Bottom, targetCard.Right, targetCard.Top, ink.ToRgba());
            TargetArt(b, targetCard, card.Locked, ink.ToRgba(), VanillaHudStyle.InkHi.ToRgba());
        }
        if (missileCard.Height > 0f)
        {
            FeedCorner.Frame(b, missileCard.Left, missileCard.Bottom, missileCard.Right, missileCard.Top, ink.ToRgba());
            SeekerArt(b, missileCard, ink.ToRgba());
        }
        BufferGuard.Check(b, "third-person cluster");
        symbols.Commit();
    }

    private static void TargetArt(AvQuadBuffer b, RectF r, bool locked, Rgba ink, Rgba hi)
    {
        float pb = FeedCorner.PictureBottom(r.Bottom), pt = r.Top - ThirdPersonHudLayout.TargetCardHeaderHeight, h = pt - pb, cx = r.CenterX, cy = (pb + pt) * 0.5f;
        Rgba tick = ink.WithAlpha(HudInk.LineMid);
        AvStrokes.Line(b, cx, pt - 6f, cx, pt - 16f, HudStroke.Hairline, tick);
        AvStrokes.Line(b, cx, pb + 6f, cx, pb + 16f, HudStroke.Hairline, tick);
        float side = r.Width * 0.2f;
        AvStrokes.Line(b, r.Left + side, cy, r.Left + side + 10f, cy, HudStroke.Hairline, tick);
        AvStrokes.Line(b, r.Right - side, cy, r.Right - side - 10f, cy, HudStroke.Hairline, tick);
        if (!locked) return;
        float bw = h * 0.8f, bh = h * 0.6f;
        AvStrokes.Bracket(b, cx - bw * 0.5f, cy - bh * 0.5f, bw, bh, 10f, HudStroke.Standard, hi);
    }

    private static void SeekerArt(AvQuadBuffer b, RectF r, Rgba ink)
    {
        float pb = FeedCorner.PictureBottom(r.Bottom), pt = r.Top - ThirdPersonHudLayout.TargetCardHeaderHeight, rad = (pt - pb) * 0.34f, cx = r.CenterX, cy = (pb + pt) * 0.5f;
        AvStrokes.DashedRing(b, cx, cy, rad, 28, 0.55f, 2f, ink);
        Rgba tick = ink;
        AvStrokes.Line(b, cx, cy + rad - 10f, cx, cy + rad + 6f, HudStroke.Hairline, tick);
        AvStrokes.Line(b, cx, cy - rad + 10f, cx, cy - rad - 6f, HudStroke.Hairline, tick);
        AvStrokes.Line(b, cx - rad + 10f, cy, cx - rad - 6f, cy, HudStroke.Hairline, tick);
        AvStrokes.Line(b, cx + rad - 10f, cy, cx + rad + 6f, cy, HudStroke.Hairline, tick);
        AvStrokes.Fill(b, cx - 1.5f, cy - 1.5f, 3f, 3f, ink);
    }

    private static readonly float[] BankTicks = { -45f, -30f, -20f, -10f, 0f, 10f, 20f, 30f, 45f };

    private static void BankAndSlip(AvQuadBuffer b, RectF hdg, float bankDeg, float slipDeg, Rgba ink, float extra)
    {
        const float R = 64f, MaxBank = 45f, BallTravel = 22f, SlipFull = 10f;
        float cx = hdg.CenterX, top = hdg.Bottom - 12f, cy = top - R;
        Rgba dim = ink.WithAlpha(ink.A * 0.8f);
        float width = HudStroke.Standard + extra;
        AvStrokes.Arc(b, cx, cy, R, 90f - MaxBank, 90f + MaxBank, 24, width, dim);
        foreach (float tick in BankTicks)
        {
            float a = (90f - tick) * Mathf.Deg2Rad, len = tick == 0f || Mathf.Abs(tick) == 45f ? 10f : 6f;
            AvStrokes.Line(b, cx + Mathf.Cos(a) * R, cy + Mathf.Sin(a) * R, cx + Mathf.Cos(a) * (R + len), cy + Mathf.Sin(a) * (R + len), width, dim);
        }
        float p = (90f - Mathf.Clamp(bankDeg, -50f, 50f)) * Mathf.Deg2Rad;
        float px = cx + Mathf.Cos(p) * (R - 2f), py = cy + Mathf.Sin(p) * (R - 2f);
        AvStrokes.Chevron(b, px, py, 9f, p * Mathf.Rad2Deg, HudStroke.Heavy + extra, ink);

        float tubeY = top - R * (1f - Mathf.Cos(MaxBank * Mathf.Deg2Rad)) - 12f, ballX = cx - Mathf.Clamp(slipDeg / SlipFull, -1f, 1f) * BallTravel;
        AvStrokes.Line(b, cx - BallTravel - 6f, tubeY, cx + BallTravel + 6f, tubeY, width, dim);
        AvStrokes.Line(b, cx - 7f, tubeY - 6f, cx - 7f, tubeY + 6f, width, dim);
        AvStrokes.Line(b, cx + 7f, tubeY - 6f, cx + 7f, tubeY + 6f, width, dim);
        AvStrokes.Ring(b, ballX, tubeY, 2.2f + extra * 0.25f, 10, 4.4f + extra * 0.5f, ink);
    }

    private static int Code(Color c)
    {
        Color32 p = c;
        return (p.r << 24) | (p.g << 16) | (p.b << 8) | p.a;
    }

    private static void CaptionRule(AvQuadBuffer b, RectF r, Rgba c) =>
        AvStrokes.Line(b, r.Left + 7f, r.Top - 19.5f, r.Right - 7f, r.Top - 19.5f, HudStroke.Hairline, c.WithAlpha(HudInk.LineMid));

    private static void Scale(AvQuadBuffer b, RectF r, Rgba c)
    {
        Rgba dim = c.WithAlpha(HudInk.LineMid);
        for (int i = 0; i <= 4; i++)
        {
            float y = r.Bottom + r.Height * i / 4f;
            float arm = i == 0 || i == 4 ? 6f : 4f;
            AvStrokes.Line(b, r.CenterX - arm, y, r.CenterX - 1.5f, y, 1.5f, dim);
            AvStrokes.Line(b, r.CenterX + 1.5f, y, r.CenterX + arm, y, 1.5f, dim);
        }
    }

    private static void PositionRect(RectTransform rt, RectF rect)
    {
        Vector2 pos = new Vector2(rect.CenterX, rect.CenterY);
        if (rt.anchoredPosition != pos) rt.anchoredPosition = pos;
        Vector2 size = new Vector2(rect.Width, rect.Height);
        if (rt.sizeDelta != size) rt.sizeDelta = size;
    }

    private void WriteSpeed(float speedMps, AvUnits units)
    {
        if (!float.IsFinite(speedMps)) return;
        float rounded = Mathf.Round(AvUnitTable.Speed(speedMps, units));
        if (spd.Initialized && spd.LastValue == rounded && spd.LastValueUnits == units) return;
        int len = AvUnitTable.SpeedReading(buf, 0, speedMps, units);
        spd.Value.SetText(buf, 0, len);
        spd.LastValue = rounded;
        spd.LastValueUnits = units;
        spd.Initialized = true;
    }

    private void WriteAltitude(float altitudeM, AvUnits units)
    {
        if (!float.IsFinite(altitudeM)) return;
        float rounded = Mathf.Round(AvUnitTable.Altitude(altitudeM, units));
        if (alt.Initialized && alt.LastValue == rounded && alt.LastValueUnits == units) return;
        int len = AvUnitTable.AltitudeReading(buf, 0, altitudeM, units);
        alt.Value.SetText(buf, 0, len);
        alt.LastValue = rounded;
        alt.LastValueUnits = units;
        alt.Initialized = true;
    }

    private void WriteSpeedCaption(bool overG)
    {
        float key = overG ? -2f : -1f;
        if (spd.LastCaption == key) return;
        AvBind.Text(spd.Caption, overG ? "OVER-G" : "SPD");
        spd.LastCaption = key;
    }

    private void WriteAltCaption(float radarAltM, TerrainCue terrain, AvUnits units)
    {
        bool showRadar = float.IsFinite(radarAltM) && radarAltM < HudCues.ShowRadarBelowM, low = terrain == TerrainCue.Low;
        float key = HudLooks.Default && terrain == TerrainCue.PullUp ? -2f
            : showRadar ? Mathf.Round(AvUnitTable.Altitude(radarAltM, units) / 10f) * 2f + (units == AvUnits.Imperial ? 1f : 0f) + (low ? 1e6f : 0f)
            : -1f;
        if (alt.LastCaption == key) return;
        int len;
        if (key == -2f) len = AvNumFormat.Append(buf, 0, "PULL UP");
        else if (key == -1f) len = AvNumFormat.Append(buf, 0, "ALT");
        else
        {
            len = AvNumFormat.Append(buf, 0, low ? "LOW R " : "R ");
            len = AvUnitTable.AltitudeReading(buf, len, radarAltM, units);
        }
        alt.Caption.SetText(buf, 0, len);
        alt.LastCaption = key;
    }

    private void WriteHeading(float headingDeg)
    {
        float normalized = ((headingDeg % 360f) + 360f) % 360f;
        int rounded = Mathf.RoundToInt(normalized) % 360;
        if (hdg.Initialized && hdg.LastValue == rounded) return;
        buf[0] = (char)('0' + rounded / 100);
        buf[1] = (char)('0' + rounded / 10 % 10);
        buf[2] = (char)('0' + rounded % 10);
        buf[3] = '°';
        int len = AvNumFormat.Append(buf, 4, " <size=70%>");
        len = AvNumFormat.Append(buf, len, HudCues.Cardinal(rounded));
        hdg.Value.SetText(buf, 0, len);
        hdg.LastValue = rounded;
        hdg.Initialized = true;
    }

    private void WriteMachG(float mach, float gForce)
    {
        if (!float.IsFinite(mach) || !float.IsFinite(gForce)) return;

        float key = Mathf.Round(mach * 100f) + Mathf.Round(gForce * 10f) * 10000f;
        if (spd.Initialized && spd.LastSub == key) return;

        int len = AvNumFormat.Append(buf, 0, "M ");
        len = AvNumFormat.Write(buf, len, mach, 2);
        len = AvNumFormat.Append(buf, len, "  G ");
        len = AvNumFormat.Write(buf, len, gForce, 1);
        spd.SubLine.SetText(buf, 0, len);
        spd.LastSub = key;
    }

    private void WriteAoa(float aoaDeg)
    {
        if (spd.CaptionRight == null) return;
        float key = float.IsFinite(aoaDeg) ? Mathf.Round(aoaDeg * 10f) : float.NaN;
        if (spd.LastRight == key || (float.IsNaN(spd.LastRight) && float.IsNaN(key))) return;
        if (float.IsNaN(key)) AvBind.Text(spd.CaptionRight, "");
        else
        {
            int len = AvNumFormat.Append(buf, 0, "AOA ");
            len = AvNumFormat.Write(buf, len, aoaDeg, 1);
            buf[len++] = '°';
            spd.CaptionRight.SetText(buf, 0, len);
        }
        spd.LastRight = key;
    }

    private void WriteClimb(float climbMps, AvUnits units)
    {
        if (!float.IsFinite(climbMps)) return;
        float key = Mathf.Round(AvUnitTable.Climb(climbMps, units));
        if (alt.Initialized && alt.LastSub == key && alt.LastSubUnits == units) return;

        int len = AvUnitTable.ClimbRateReading(buf, 0, climbMps, units);
        alt.SubLine.SetText(buf, 0, len);
        alt.LastSub = key;
        alt.LastSubUnits = units;
    }

    private void PresentTargetCard(Texture cameraTexture, string code, float rangeM, float closureMps,
        RectF rect, Color ink, AvUnits units)
    {
        bool locked = float.IsFinite(rangeM);
        if (card.StateText == null || !ReferenceEquals(card.LastCode, code) || card.Locked != locked)
        {
            card.StateText = code == null ? "--" : locked ? code + " · LOCK" : code;
            card.LastCode = code;
            card.Locked = locked;
        }
        if (!PresentCard(ref card, rect, cameraTexture, card.StateText, ink, locked ? VanillaHudStyle.InkHi : CardDim)) return;

        int uBit = units == AvUnits.Imperial ? 1 : 0;
        if (Changed(ref card, 0, locked ? Mathf.RoundToInt(rangeM / 100f) * 2 + uBit : int.MinValue))
            Cell(ref card, 0, locked ? AvUnitTable.DistanceReading(buf, CellStart("RNG"), rangeM, units) : 0);
        WriteClosureCell(ref card, 1, closureMps, units);
        bool aspect = locked && float.IsFinite(CardAspectDeg);
        if (Changed(ref card, 2, aspect ? Mathf.RoundToInt(CardAspectDeg) : int.MinValue))
        {
            int len = 0;
            if (aspect)
            {
                int a = Mathf.RoundToInt(CardAspectDeg), mag = Mathf.Abs(a);
                len = CellStart("ASP");
                len = AvNumFormat.Write(buf, len, mag, 0);
                if (mag != 0 && mag != 180) buf[len++] = a > 0 ? 'R' : 'L';
            }
            Cell(ref card, 2, len);
        }
    }

    private void PresentMissileCard(RectF rect, Color ink, AvUnits units)
    {
        if (!PresentCard(ref missile, rect, missileFeed, missileName, ink, ink)) return;
        bool visor = HudLooks.Default;
        string note = !missileLost ? "" : visor ? "SIGNAL LOST" : "Signal lost";
        if (missile.LastNote != note)
        {
            missile.Note.text = note;
            missile.LastNote = note;
        }
        missile.Note.color = visor ? VanillaHudStyle.WarningRed : VanillaHudStyle.Tokens.Caution;

        bool tti = !missileLost && float.IsFinite(missileTtiS);
        int seconds = tti ? Mathf.Clamp(Mathf.CeilToInt(missileTtiS), 0, 999) : -1;
        if (missile.LastCount != seconds)
        {
            int len = 0;
            if (tti)
            {
                len = AvNumFormat.Append(buf, 0, "T-");
                if (seconds < 10) buf[len++] = '0';
                len = AvNumFormat.Write(buf, len, seconds, 0);
                buf[len++] = 'S';
            }
            if (len > 0) missile.Count.SetText(buf, 0, len);
            else AvBind.Text(missile.Count, "");
            missile.LastCount = seconds;
        }
        AvBind.Color(missile.Count, ink);

        bool ranged = float.IsFinite(missileRangeM);
        int uBit = units == AvUnits.Imperial ? 1 : 0;
        if (Changed(ref missile, 0, ranged ? Mathf.RoundToInt(missileRangeM / 100f) * 2 + uBit : int.MinValue))
            Cell(ref missile, 0, ranged ? AvUnitTable.DistanceReading(buf, CellStart("RNG"), missileRangeM, units) : 0);
        WriteClosureCell(ref missile, 2, missileClosureMps, units);
    }

    private void WriteClosureCell(ref TargetCardWidgets card, int cellIndex, float closureMps, AvUnits units)
    {
        bool closing = float.IsFinite(closureMps);
        int uBit = units == AvUnits.Imperial ? 1 : 0;
        if (!Changed(ref card, cellIndex, closing ? Mathf.RoundToInt(AvUnitTable.Speed(closureMps, units) / 5f) * 2 + uBit : int.MinValue)) return;
        int len = 0;
        if (closing)
        {
            len = CellStart("CLS");
            buf[len++] = closureMps >= 0f ? '+' : '-';
            len = AvUnitTable.SpeedReading(buf, len, Mathf.Abs(closureMps), units);
        }
        Cell(ref card, cellIndex, len);
    }

    private static bool Changed(ref TargetCardWidgets c, int i, int key)
    {
        if (c.CellKey[i] == key) return false;
        c.CellKey[i] = key;
        return true;
    }

    private int CellStart(string label)
    {
        int len = AvNumFormat.Append(buf, 0, FeedCorner.CellHead);
        len = AvNumFormat.Append(buf, len, label);
        return AvNumFormat.Append(buf, len, FeedCorner.CellTail);
    }

    private void Cell(ref TargetCardWidgets c, int i, int len)
    {
        if (len > 0) c.Cells[i].SetText(buf, 0, len);
        else AvBind.Text(c.Cells[i], "");
    }

    private bool PresentCard(ref TargetCardWidgets c, RectF rect, Texture feed, string state, Color ink, Color tone)
    {
        bool show = feed != null;
        if (c.Active != show)
        {
            c.Root.gameObject.SetActive(show);
            c.Active = show;
        }
        if (!show) return false;

        PositionRect(c.Root, rect);
        if (!ReferenceEquals(c.Feed.texture, feed)) c.Feed.texture = feed;
        FitPicture(ref c, rect, feed);

        c.Name.color = CardDim;
        state ??= "--";
        if (c.LastState != state)
        {
            c.State.text = state;
            c.LastState = state;
        }
        c.State.color = tone;

        float pt = FeedCorner.StripPt(rect.Width);
        if (pt != c.StripPt || c.Cells[0].fontSize != pt)
        {
            c.StripPt = pt;
            for (int i = 0; i < c.Cells.Length; i++) c.Cells[i].fontSize = pt;
        }
        for (int i = 0; i < c.Cells.Length; i++) c.Cells[i].color = ink;
        return true;
    }

    private static Color CardDim => HudLooks.Default ? VanillaHudStyle.InkDim : VanillaHudStyle.Tokens.Dim;

    private static void FitPicture(ref TargetCardWidgets c, RectF rect, Texture feed)
    {
        float w = rect.Width, h = rect.Height - ThirdPersonHudLayout.TargetCardHeaderHeight - FeedCorner.Strip;
        float ta = feed.height > 0 ? (float)feed.width / feed.height : 16f / 9f;
        if (w == c.LastPicW && h == c.LastPicH && ta == c.LastTexAspect) return;
        c.LastPicW = w;
        c.LastPicH = h;
        c.LastTexAspect = ta;
        float pa = h > 1f ? w / h : ta;
        c.Feed.uvRect = pa > ta ? new Rect(0f, (1f - ta / pa) * 0.5f, 1f, ta / pa) : new Rect((1f - pa / ta) * 0.5f, 0f, pa / ta, 1f);
    }

    public void Hide()
    {
        FeedTop = float.NaN;
        MissileFeedCamera.CardOnScreen = true;
        // The cockpit calls Hide on every frame without a feed. Release retained
        // textures once, even if Present already disabled the root.
        if (hiddenClean) return;
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
        if (card.Root != null && card.Root.gameObject.activeSelf) card.Root.gameObject.SetActive(false);
        if (missile.Root != null && missile.Root.gameObject.activeSelf) missile.Root.gameObject.SetActive(false);
        builtActive = false;
        card.Active = false;
        missile.Active = false;
        if (card.Feed != null) card.Feed.texture = null;
        if (missile.Feed != null) missile.Feed.texture = null;
        hiddenClean = true;
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
        canvasRoot = null;
        spd = default;
        alt = default;
        hdg = default;
        card = default;
        missile = default;
        symbols = null;
        lastSymbols = 0;
        builtActive = false;
    }
}
