using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Where to start from: the theatre with a circle for every airfield, and a row with a close-up of each one of the
// player's side. Circles and rows do the same thing.
internal sealed class HangarAirfieldPage : HangarPage
{
    private struct Airfield
    {
        public Airbase Base;
        public string Name;
        public Vector2 At;
        public bool Own, Here, Has;
        public AirfieldUse Use;
        public int Types;
        public float Distance;
    }

    private const float RefreshSeconds = 2f;
    private readonly List<Airfield> airfields = new();
    private readonly List<Row> rows = new();
    private readonly List<HangarCard> usable = new();
    private HangarCards grid;
    private AvSection title;
    private AvNote empty;
    private Theatre theatre;
    private Airbase pointed;
    private float next;

    // ---- the theatre ----

    private sealed class Theatre : AvPart
    {
        private const float MapHeight = 340f, Hit = AirfieldLook.Reach * 2f;
        private readonly HangarAirfieldPage page;
        private readonly RectTransform frame;
        private readonly AvFrame bezel;
        private readonly RawImage picture;
        private readonly AvVector ink;
        private readonly AirfieldMarks marks;
        private readonly TMP_Text name, facts;
        private readonly List<Image> areas = new();
        private Vector2 size = new(1f, 1f);
        private float width, across;

        public Theatre(RectTransform parent, HangarAirfieldPage page)
        {
            this.page = page;
            Rect = AvLay.Child(parent, "Theatre");
            frame = AvLay.Child(Rect, "Map");
            picture = MapPicture(frame, true);
            ink = AvVector.Create(frame, "Airfields", AirfieldMarks.Room);
            marks = new AirfieldMarks(ink.rectTransform);
            bezel = AvFrame.Add(frame, "Bezel", default);
            bezel.Fill = false;
            bezel.Radius = 0f;
            bezel.Stroke = 1f;
            bezel.raycastTarget = false;
            AvLay.Fill(bezel.rectTransform);
            name = AvText.Make(Rect, "Name", AvTextRole.Title);
            AvText.Fit(name, false);
            facts = AvText.Make(Rect, "Facts", AvTextRole.Prose);
            AvText.Fit(facts, false);
        }

        public override float Measure(float width) => MapHeight + 48f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            AvLay.Place(name, 2f, MapHeight + 4f, slot.W - 4f, 24f);
            AvLay.Place(facts, 2f, MapHeight + 27f, slot.W - 4f, 20f);
            Lay();
        }

        public void Bind(Vector2 metres)
        {
            size = metres;
            Lay();
        }

        // Cut the picture to the part of the theatre that has airfields in it.
        private void Lay()
        {
            List<Airfield> all = page.airfields;
            if (width <= 0f || all.Count == 0) return;
            Vector2 min = Vector2.one, max = Vector2.zero;
            foreach (Airfield field in all) { min = Vector2.Min(min, field.At); max = Vector2.Max(max, field.At); }
            float aspect = size.x / size.y;
            HangarMap.Fit(min.x, min.y, max.x, max.y, aspect, width / MapHeight, out float x, out float y, out float w, out float h);
            picture.uvRect = new Rect(x, y, w, h);
            across = Mathf.Min(width, MapHeight * w * aspect / h);
            AvLay.Place(frame, 0f, 0f, width, MapHeight);
            AvLay.Place(picture.rectTransform, (width - across) * .5f, 0f, across, MapHeight);

            while (areas.Count < all.Count) areas.Add(MakeArea(areas.Count));
            // The list starts with the player's best fields: theirs lie on top where circles crowd.
            for (int i = areas.Count - 1; i >= 0; i--)
            {
                AvLay.Show(areas[i], i < all.Count);
                areas[i].transform.SetAsLastSibling();
            }
            Draw();
        }

        private Vector2 OnFrame(Vector2 at)
        {
            Rect cut = picture.uvRect;
            return new Vector2((width - across) * .5f + (at.x - cut.x) / cut.width * across, (at.y - cut.y) / cut.height * MapHeight);
        }

        private Image MakeArea(int index)
        {
            Image area = AvLay.Solid(frame, "Airfield", Color.clear);
            AvHit hit = AvHit.On(area);
            hit.Hover = on => { if (index < page.airfields.Count) page.Point(page.airfields[index].Base, on); };
            hit.Click = _ => { if (index < page.airfields.Count) page.Choose(page.airfields[index]); };
            return area;
        }

        // Own fields carry their name, the others only under the pointer. The gold ring is the field you are at.
        public void Draw()
        {
            List<Airfield> all = page.airfields;
            marks.Clear();
            int named = -1;
            for (int i = 0; i < all.Count; i++)
            {
                Airfield field = all[i];
                bool pointed = field.Base == page.pointed;
                marks.Add(OnFrame(field.At), field.Name, field.Use, Side(field), pointed, field.Here, field.Own);
                if (pointed || page.pointed == null && field.Here) named = i;
            }
            marks.Layout(new Rect(8f, 8f, width - 16f, MapHeight - 16f), 1f);
            for (int i = 0; i < marks.Count && i < areas.Count; i++) PlaceArea(areas[i].rectTransform, marks.At(i), marks.NameBox(i));
            ink.Buffer.Clear();
            marks.Paint(ink.Buffer);
            ink.Commit();
            AvText.Set(name, named < 0 ? "" : all[named].Name);
            AvText.Set(facts, named < 0 ? "" : Facts(all[named], true));
            name.color = AvInk.Ink;
            facts.color = AvInk.Dim;
        }

        // The circle and its name are one click area. The marks count y upwards, the layout downwards.
        private static void PlaceArea(RectTransform area, Vector2 at, AirfieldBox text)
        {
            float left = at.x - Hit * .5f, right = at.x + Hit * .5f, low = at.y - Hit * .5f, high = at.y + Hit * .5f;
            if (text.W > 0f)
            {
                left = Mathf.Min(left, text.X); right = Mathf.Max(right, text.X + text.W);
                low = Mathf.Min(low, text.Y); high = Mathf.Max(high, text.Y + text.H);
            }
            AvLay.Place(area, left, MapHeight - high, right - left, high - low);
        }

        public override void Restyle()
        {
            bezel.Paint(Color.clear, AvInk.Hairline.WithAlpha(.75f));
            bezel.SetBracket(10f, AvInk.Select.WithAlpha(.70f));
            if (page.airfields.Count > 0) Lay();
        }
    }

    // ---- one airfield ----

    private sealed class Row : HangarCard
    {
        private const float Frame = 68f;
        private readonly RawImage picture;
        private readonly AvVector ink;
        private readonly AvFrame hereBadge;
        private readonly TMP_Text name, status, facts, hereText;
        private bool has, here;
        public Airfield Field;

        public Row(RectTransform parent) : base(parent, "Airfield")
        {
            RectTransform frame = AvLay.Child(Rect, "Close-up");
            AvLay.Place(frame, 8f, 4f, Frame, Frame);
            picture = MapPicture(frame, false);
            AvLay.Fill(picture.rectTransform);
            ink = AvVector.Create(frame, "Runways", AirfieldLook.Quads + 64);
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            status = AvText.Make(Rect, "Status", AvTextRole.ProseSmall);
            facts = AvText.Make(Rect, "Facts", AvTextRole.ProseSmall);
            foreach (TMP_Text text in new[] { name, status, facts })
            {
                AvText.Fit(text, false);
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
            hereBadge = AvFrame.Add(Rect, "HereBadge", default);
            hereBadge.Radius = 2f;
            hereBadge.Stroke = 1f;
            hereBadge.Bracket = 0f;
            hereText = AvText.Make(hereBadge.rectTransform, "Label", AvTextRole.Micro, MfdStrings.Hangar.AirfieldHereBadge, TextAlignmentOptions.Center);
            AvText.Fit(hereText, false);
            AvLay.Fill(hereText.rectTransform);
            Restyle();
        }

        public void Bind(in Airfield field, AircraftDefinition type, Vector2 metres)
        {
            Field = field;
            has = field.Has;
            here = field.Here;
            bool canUse = AirfieldLook.Usable(field.Use);
            string statusText = !canUse ? MfdStrings.Hangar.AirfieldWhyUnavailable((int)field.Use, AirfieldLook.Why(field.Use))
                : field.Has ? MfdStrings.Hangar.AirfieldAvailable(type.code) : MfdStrings.Hangar.AirfieldMissingType(type.code);
            AvText.Set(name, field.Name);
            AvText.Set(status, statusText);
            AvText.Set(facts, Facts(field, false));
            AvTip.Set(Rect, canUse ? "" : statusText);
            AvLay.Show(hereBadge.rectTransform, here);
            Selected = field.Here;
            Available = canUse;

            float span = Span(field.Base);
            HangarMap.Window(field.At.x, span / metres.x, out float x, out float markX);
            HangarMap.Window(field.At.y, span / metres.y, out float y, out float markY);
            picture.uvRect = new Rect(x, y, Mathf.Min(1f, span / metres.x), Mathf.Min(1f, span / metres.y));
            AvQuadBuffer q = ink.Buffer;
            q.Clear();
            Mark(q, field, markX * Frame, markY * Frame, Frame / span);
            ink.Commit();
            Restyle();
        }

        // Wide enough for all runways with some ground round them. A ship gets a view far enough to show the nearest coast.
        private static float Span(Airbase airbase)
        {
            if (airbase.AttachedAirbase) return 24000f;
            float reach = 0f;
            Vector3 middle = airbase.center.position;
            if (airbase.runways != null)
                foreach (Airbase.Runway runway in airbase.runways)
                {
                    if (runway == null || runway.Start == null || runway.End == null) continue;
                    foreach (Vector3 end in new[] { runway.Start.position - middle, runway.End.position - middle })
                        reach = Mathf.Max(reach, Mathf.Abs(end.x), Mathf.Abs(end.z));
                }
            return Mathf.Max(2500f, reach * 2.6f);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float x = Frame + 22f, width = slot.W - x - 10f;
            float badgeW = Mathf.Clamp(AvText.Width(hereText) + 12f, 48f, 68f);
            AvLay.Place(name, x, 6f, here ? Mathf.Max(40f, width - badgeW - 10f) : width, 22f);
            AvLay.Place(hereBadge.rectTransform, slot.W - 12f - badgeW, 6f, badgeW, 18f);
            AvLay.Place(status, x, 29f, width, 18f);
            AvLay.Place(facts, x, 48f, width, 18f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            status.color = !Available ? dim : AvInk.State(has ? AvState.Ready : AvState.Caution);
            facts.color = dim;
            hereBadge.Paint(AvInk.Select.WithAlpha(.16f), AvInk.Select.WithAlpha(.72f));
            hereText.color = AvInk.Select;
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        theatre = new Theatre(Console.Root, this);
        Console.HeaderBand(theatre);
        title = Flow.Section(AvIcon.Runway, MfdStrings.Hangar.YourAirfields);
        empty = Flow.Add(new AvNote(Flow.Content, AvTextRole.Prose));
        empty.Set(MfdStrings.Hangar.NoFriendlyAirfields);
        grid = Flow.Add(new HangarCards(Flow.Content, 1, 76f));
        Console.Ticker.Add(0, AvTickRate.Slow, () => { if (Time.unscaledTime >= next) Refresh(); });
    }

    public override void Refresh()
    {
        next = Time.unscaledTime + RefreshSeconds;
        FactionHQ hq = Menu.airbase.CurrentHQ;
        AircraftDefinition type = Model.Wanted;
        Vector2 size = TheaterFrame.Resolve();
        Vector3 origin = Menu.airbase.center.position;
        airfields.Clear();
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.disabled || airbase.center == null || airbase.SavedAirbase == null) continue;
            bool own = airbase.CurrentHQ == hq, has = false;
            int types = own ? AirfieldState.Types(airbase, type, out has) : 0;
            GlobalPosition at = airbase.center.position.ToGlobalPosition();
            airfields.Add(new Airfield
            {
                Base = airbase, Name = MfdAirbaseFormatter.Format(airbase), Own = own, Here = airbase == Menu.airbase,
                Use = AirfieldState.Use(airbase, hq),
                At = new Vector2(.5f + (float)at.x / size.x, .5f + (float)at.z / size.y),
                Has = has, Types = types,
                Distance = Vector3.Distance(airbase.center.position, origin),
            });
        }
        // Fields with the aircraft first, nearest first. Fields of others only mark the map.
        airfields.Sort((a, b) => a.Own != b.Own ? (a.Own ? -1 : 1) : a.Has != b.Has ? (a.Has ? -1 : 1) : a.Distance.CompareTo(b.Distance));

        usable.Clear();
        foreach (Airfield field in airfields)
        {
            if (!field.Own) break;
            if (usable.Count == rows.Count) rows.Add(Make());
            Row row = rows[usable.Count];
            row.Bind(field, type, size);
            usable.Add(row);
        }
        for (int i = usable.Count; i < rows.Count; i++) rows[i].SetShown(false);
        grid.Set(usable);
        title.SetCaption(usable.Count.ToString());
        empty.SetShown(usable.Count == 0);
        theatre.Bind(size);
    }

    private Row Make()
    {
        var row = new Row(grid.Rect);
        row.Clicked = () => Choose(row.Field);
        row.Pointed = on => Point(row.Field.Base, on);
        Console.Ticker.Register(row);
        return row;
    }

    private void Point(Airbase airbase, bool on)
    {
        if (on) pointed = airbase;
        else if (pointed == airbase) pointed = null;
        theatre.Draw();
    }

    private void Choose(Airfield field)
    {
        if (AirfieldLook.Usable(field.Use)) Model.Act(() => Model.GoTo(field.Base));
    }

    // ---- shared by the theatre and the rows ----

    // The game's map is line art on black, added on top by a material of its own. That one lets a dark plate show
    // through, but a scrolling list cannot clip it. In a list the picture keeps its black.
    private static RawImage MapPicture(RectTransform parent, bool clear)
    {
        AvLay.Fill(AvLay.Solid(parent, "Plate", Color.black.WithAlpha(.62f)).rectTransform);
        var holder = new GameObject("Map", typeof(RectTransform), typeof(CanvasRenderer));
        holder.transform.SetParent(parent, false);
        var picture = holder.AddComponent<RawImage>();
        picture.raycastTarget = false;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        picture.enabled = map != null && map.MapImage != null;
        if (!picture.enabled) return picture;
        picture.texture = map.MapImage.texture;
        picture.color = NuclearOption.UIStyleSystem.ThemeManager.Active.ColorTheme.MapBackground;
        DynamicMap game = SceneSingleton<DynamicMap>.i;
        if (clear && game != null && game.mapImage != null && game.mapImage.TryGetComponent(out Image native)) picture.material = native.material;
        return picture;
    }

    private static Color Side(in Airfield field) =>
        field.Own ? AvInk.Friendly : field.Base.CurrentHQ != null ? AvInk.Hostile : AvInk.Muted;

    // A close-up shows the runways; a ship or a pad-only site gets the same circle as on the map.
    private static void Mark(AvQuadBuffer q, in Airfield field, float x, float y, float perMetre)
    {
        Rgba ink = Side(field).ToRgba();
        bool strips = false;
        if (perMetre > 0f && !field.Base.AttachedAirbase && field.Base.runways != null)
            foreach (Airbase.Runway runway in field.Base.runways)
            {
                if (runway == null || runway.Start == null || runway.End == null) continue;
                Vector3 a = runway.Start.position - field.Base.center.position, b = runway.End.position - field.Base.center.position;
                AvStrokes.Line(q, x + a.x * perMetre, y + a.z * perMetre, x + b.x * perMetre, y + b.z * perMetre, 2.5f, ink);
                strips = true;
            }
        if (!strips) AirfieldLook.Paint(q, x, y, 1f, AirfieldLook.Usable(field.Use), false, field.Here, AirfieldMarks.Inks(Side(field)));
    }

    private static string Facts(in Airfield field, bool full)
    {
        if (!field.Own) return field.Base.CurrentHQ != null ? MfdStrings.Hangar.EnemyAirfield : MfdStrings.Hangar.NeutralAirfield;
        float runway = 0f;
        if (field.Base.runways != null)
            foreach (Airbase.Runway strip in field.Base.runways) if (strip != null) runway = Mathf.Max(runway, strip.Length);
        string distance = field.Here ? "" : UnitConverter.DistanceReading(field.Distance);
        string runwayText = !field.Base.AttachedAirbase && runway > 0f ? UnitConverter.DistanceReading(runway) : "";
        int warheads = full ? field.Base.GetWarheads() : 0;
        return MfdStrings.Hangar.AirfieldFacts(field.Here, distance, field.Base.AttachedAirbase, runwayText, field.Types, warheads);
    }
}
