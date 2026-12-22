using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Where to start from: the theatre with a dot for every airfield, and a row with a close-up of each one the player can
// use. Dots and rows do the same thing.
internal sealed class HangarAirfieldPage : HangarPage
{
    private struct Airfield
    {
        public Airbase Base;
        public string Name;
        public Vector2 At;
        public bool Own, Here, Has;
        public int Types;
        public float Distance;
    }

    private const float RefreshSeconds = 2f;
    private readonly List<Airfield> airfields = new();
    private readonly List<Row> rows = new();
    private readonly List<HangarCard> usable = new();
    private HangarCards grid;
    private AvSection title;
    private Theatre theatre;
    private Airbase pointed;
    private float next;

    // ---- the theatre ----

    private sealed class Theatre : AvPart
    {
        private const float MapHeight = 340f, Hit = 26f, LabelHeight = 16f;
        private readonly HangarAirfieldPage page;
        private readonly RectTransform frame;
        private readonly RawImage picture;
        private readonly AvVector ink;
        private readonly TMP_Text name, facts;
        private readonly List<Image> areas = new();
        private readonly List<TMP_Text> labels = new();
        private readonly List<(float X, float Y, float W, float H)> taken = new();
        private Vector2 size = new(1f, 1f);
        private float width, across;

        public Theatre(RectTransform parent, HangarAirfieldPage page)
        {
            this.page = page;
            Rect = AvLay.Child(parent, "Theatre");
            frame = AvLay.Child(Rect, "Map");
            picture = MapPicture(frame, true);
            ink = AvVector.Create(frame, "Airfields", 900);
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
            for (int i = 0; i < areas.Count; i++)
            {
                AvLay.Show(areas[i], i < all.Count);
                if (i >= all.Count) continue;
                Vector2 at = OnFrame(all[i].At);
                AvLay.Place(areas[i].rectTransform, at.x - Hit * .5f, MapHeight - at.y - Hit * .5f, Hit, Hit);
            }
            Name(all);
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

        // The player's own fields carry their name where there is room for it.
        private void Name(List<Airfield> all)
        {
            taken.Clear();
            foreach (Airfield field in all)
            {
                Vector2 at = OnFrame(field.At);
                taken.Add((at.x - 9f, MapHeight - at.y - 9f, 18f, 18f));
            }
            int used = 0;
            foreach (Airfield field in all)
            {
                if (!field.Own) continue;
                if (used == labels.Count)
                {
                    TMP_Text made = AvText.Make(frame, "Label", AvTextRole.ProseSmall);
                    AvText.Fit(made, false);
                    labels.Add(made);
                }
                TMP_Text label = labels[used];
                AvText.Set(label, field.Name);
                float w = Mathf.Min(AvText.Width(label) + 2f, 170f);
                Vector2 at = OnFrame(field.At);
                if (!HangarMap.Label(at.x, MapHeight - at.y, w, LabelHeight, width, MapHeight, taken, out float x, out float y)) continue;
                AvLay.Place(label, x, y, w, LabelHeight);
                label.color = field.Here ? AvInk.Ink : AvInk.Dim;
                AvLay.Show(label, true);
                used++;
            }
            for (int i = used; i < labels.Count; i++) AvLay.Show(labels[i], false);
        }

        public void Draw()
        {
            AvQuadBuffer q = ink.Buffer;
            q.Clear();
            int named = -1;
            List<Airfield> all = page.airfields;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Vector2 at = OnFrame(all[i].At);
                Mark(q, all[i], at.x, at.y, 0f);
                if (all[i].Base == page.pointed || page.pointed == null && all[i].Here) named = i;
            }
            if (named >= 0)
            {
                Vector2 at = OnFrame(all[named].At);
                AvStrokes.Bracket(q, at.x - 12f, at.y - 12f, 24f, 24f, 6f, 1.5f, AvInk.Ink.ToRgba());
            }
            ink.Commit();
            AvText.Set(name, named < 0 ? "" : all[named].Name);
            AvText.Set(facts, named < 0 ? "" : Facts(all[named], true));
            name.color = AvInk.Ink;
            facts.color = AvInk.Dim;
        }

        public override void Restyle()
        {
            if (page.airfields.Count > 0) Lay();
        }
    }

    // ---- one airfield ----

    private sealed class Row : HangarCard
    {
        private const float Frame = 68f;
        private readonly RawImage picture;
        private readonly AvVector ink;
        private readonly TMP_Text name, status, facts;
        private bool has;
        public Airfield Field;

        public Row(RectTransform parent) : base(parent, "Airfield")
        {
            RectTransform frame = AvLay.Child(Rect, "Close-up");
            AvLay.Place(frame, 8f, 4f, Frame, Frame);
            picture = MapPicture(frame, false);
            AvLay.Fill(picture.rectTransform);
            ink = AvVector.Create(frame, "Runways", 200);
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            status = AvText.Make(Rect, "Status", AvTextRole.ProseSmall);
            facts = AvText.Make(Rect, "Facts", AvTextRole.ProseSmall);
            foreach (TMP_Text text in new[] { name, status, facts }) AvText.Fit(text, false);
            Restyle();
        }

        public void Bind(in Airfield field, AircraftDefinition type, Vector2 metres)
        {
            Field = field;
            has = field.Has;
            AvText.Set(name, field.Name);
            AvText.Set(status, field.Types == 0 ? "No aircraft here" : field.Has ? type.code + " available" : "No " + type.code + " here");
            AvText.Set(facts, Facts(field, false));
            Selected = field.Here;
            Available = field.Types > 0;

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
            AvLay.Place(name, x, 6f, width, 22f);
            AvLay.Place(status, x, 29f, width, 18f);
            AvLay.Place(facts, x, 48f, width, 18f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            status.color = !Available ? dim : AvInk.State(has ? AvState.Ready : AvState.Caution);
            facts.color = dim;
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        theatre = new Theatre(Console.Root, this);
        Console.HeaderBand(theatre);
        title = Flow.Section(AvIcon.Runway, "Your airfields");
        grid = Flow.Add(new HangarCards(Flow.Content, 1, 76f));
        Console.Ticker.Add(0, AvTickRate.Slow, () => { if (Time.unscaledTime >= next) Refresh(); });
        Console.Footer.Set("Click a dot or a row to move there with the same aircraft.");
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
            int types = own ? HangarConsole.TypesAt(airbase, type, out has) : 0;
            GlobalPosition at = airbase.center.position.ToGlobalPosition();
            airfields.Add(new Airfield
            {
                Base = airbase, Name = airbase.SavedAirbase.DisplayName, Own = own, Here = airbase == Menu.airbase,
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
        if (field.Own && field.Types > 0) Model.Act(() => Model.GoTo(field.Base));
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

    // Filled when the aircraft can fly from there, hollow when not. Runways only show in the close-ups.
    private static void Mark(AvQuadBuffer q, in Airfield field, float x, float y, float perMetre)
    {
        Rgba ink = (field.Own ? AvInk.Friendly : field.Base.CurrentHQ != null ? AvInk.Hostile : AvInk.Muted).ToRgba();
        if (!field.Own) { AvStrokes.Diamond(q, x, y, 4f, 1.5f, ink); return; }
        bool strips = false;
        if (perMetre > 0f && !field.Base.AttachedAirbase && field.Base.runways != null)
            foreach (Airbase.Runway runway in field.Base.runways)
            {
                if (runway == null || runway.Start == null || runway.End == null) continue;
                Vector3 a = runway.Start.position - field.Base.center.position, b = runway.End.position - field.Base.center.position;
                AvStrokes.Line(q, x + a.x * perMetre, y + a.z * perMetre, x + b.x * perMetre, y + b.z * perMetre, 2.5f, ink);
                strips = true;
            }
        if (strips) return;
        AvStrokes.Ring(q, x, y, 5f, 16, 1.5f, ink);
        if (field.Has) AvStrokes.Ring(q, x, y, 1.75f, 12, 3.5f, ink);
        if (field.Here) AvStrokes.Ring(q, x, y, 9f, 20, 1.5f, AvInk.Ink.ToRgba());
    }

    private static string Facts(in Airfield field, bool full)
    {
        if (!field.Own) return field.Base.CurrentHQ != null ? "Enemy airfield" : "Neutral airfield";
        float runway = 0f;
        if (field.Base.runways != null)
            foreach (Airbase.Runway strip in field.Base.runways) if (strip != null) runway = Mathf.Max(runway, strip.Length);
        string text = (field.Here ? "You are here" : UnitConverter.DistanceReading(field.Distance) + " away") + ", " +
            (field.Base.AttachedAirbase ? "at sea" : runway > 0f ? UnitConverter.DistanceReading(runway) + " runway" : "pads only") + ", " +
            field.Types + (field.Types == 1 ? " type" : " types");
        int warheads = full ? field.Base.GetWarheads() : 0;
        return warheads > 0 ? text + ", " + warheads + " warheads" : text;
    }
}
