using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

// The info cards beside the map and the two small parts they are made of.
internal sealed partial class QuickMapScreen
{
    private AvCard spawn, aircraft, pilot, wingCard, war, target, orders, events;
    private AvNote spawnNote, aircraftName, condition, targetName, warNote;
    private AvButtons choose, clear;
    private AvStatRow aircraftStats, pilotStats;
    private Lines loadout, nav, wingLines, targetFacts, orderLines, eventLines;
    private WarTable warTable;

    private void BuildCards(QuickMapActions actions)
    {
        spawn = Card(left, "Not flying");
        spawnNote = Note(spawn, AvTextRole.Prose);
        choose = Buttons(spawn, "Choose aircraft", actions.ChooseAircraft, AvButtonStyle.Primary);

        aircraft = Card(left, "Your aircraft");
        aircraftName = Note(aircraft, AvTextRole.Head);
        aircraftStats = Stats(aircraft, "Fuel", "Airframe");
        condition = Note(aircraft, AvTextRole.Label);
        loadout = Add(aircraft, new Lines(aircraft.Flow.Content));
        nav = Add(aircraft, new Lines(aircraft.Flow.Content));

        pilot = Card(left, "You");
        pilotStats = Stats(pilot, "Rank", "Funds", "Score");

        wingCard = Card(left, "Your wing");
        wingLines = Add(wingCard, new Lines(wingCard.Flow.Content));

        war = Card(right, "The war");
        warTable = Add(war, new WarTable(war.Flow.Content));
        warNote = Note(war, AvTextRole.ProseSmall);

        target = Card(right, "Selected");
        targetName = Note(target, AvTextRole.Head);
        targetFacts = Add(target, new Lines(target.Flow.Content));
        clear = Buttons(target, "Clear selection", actions.ClearSelection, AvButtonStyle.Quiet);

        orders = Card(right, "Orders");
        orderLines = Add(orders, new Lines(orders.Flow.Content));

        events = Card(right, "Latest");
        eventLines = Add(events, new Lines(events.Flow.Content));
    }

    /// <summary>Fills the header and the cards; a card with nothing to say is not drawn.</summary>
    internal void Present(QuickMapReport r)
    {
        AvText.Set(facts, r.Facts);
        north.Latched = r.NorthUp;

        bool spawning = r.SpawnNote != null, flying = r.AircraftName != null;
        if (spawning)
        {
            spawnNote.Set(r.SpawnNote);
            choose.SetShown(r.CanChoose);
        }
        if (flying)
        {
            aircraftName.Set(r.AircraftName);
            aircraftStats.Set(0, QuickMapText.Percent(r.Fuel), null, QuickMapText.FuelState(r.Fuel), r.Fuel);
            aircraftStats.Set(1, QuickMapText.Percent(r.Airframe), null, QuickMapText.HealthState(r.Airframe), r.Airframe);
            condition.SetShown(!string.IsNullOrEmpty(r.Condition));
            condition.Set(r.Condition, AvState.Danger);
            Fill(loadout, r.Loadout);
            Fill(nav, r.Nav);
        }
        if (r.Rank != null)
        {
            pilotStats.Set(0, r.Rank);
            pilotStats.Set(1, r.Funds);
            pilotStats.Set(2, r.Score);
        }
        Fill(wingLines, r.Wing);

        float y = 4f;
        y = Stack(spawn, spawning, y);
        y = Stack(aircraft, flying, y);
        y = Stack(pilot, r.Rank != null, y);
        y = Stack(wingCard, r.Wing.Count > 0, y);
        Seal(leftBack, y);

        if (r.WarCount > 0) warTable.Set(r);
        warNote.SetShown(!string.IsNullOrEmpty(r.WarNote));
        warNote.Set(r.WarNote);
        if (r.Target != null)
        {
            targetName.Set(r.Target);
            Fill(targetFacts, r.TargetFacts);
            clear.SetShown(r.CanClear);
        }
        Fill(orderLines, r.Orders);
        Fill(eventLines, r.Events);

        y = 4f;
        y = Stack(war, r.WarCount > 0, y);
        y = Stack(target, r.Target != null, y);
        y = Stack(orders, r.Orders.Count > 0, y);
        y = Stack(events, r.Events.Count > 0, y);
        Seal(rightBack, y);
    }

    private static void Fill(Lines lines, QuickRows rows)
    {
        lines.Set(rows);
        lines.SetShown(rows.Count > 0);
    }

    // The most important cards come first; one that no longer fits the column is left out.
    private float Stack(AvCard card, bool show, float y)
    {
        card.SetShown(show);
        if (!show) return y;
        float w = columnW - 8f, h = card.Measure(w);
        if (y + h > columnMax - 4f)
        {
            card.SetShown(false);
            return y;
        }
        card.Place(new AvSlot(4f, y, w, h));
        return y + h + CardGap;
    }

    private void Seal(AvFrame back, float y)
    {
        bool any = y > 4f;
        AvBind.Active(back, any);
        if (any) AvLay.Place(back.rectTransform, 0f, 0f, columnW, y - CardGap + 4f);
    }

    private static AvCard Card(RectTransform column, string title) =>
        new AvCard(column, null, MaxColumn - 8f, title, false);

    private static T Add<T>(AvCard card, T part) where T : AvPart => card.Flow.Add(part);

    private static AvNote Note(AvCard card, AvTextRole role) =>
        Add(card, new AvNote(card.Flow.Content, role, true));

    private static AvStatRow Stats(AvCard card, params string[] keys) =>
        Add(card, new AvStatRow(card.Flow.Content, keys));

    private static AvButtons Buttons(AvCard card, string label, System.Action act, AvButtonStyle style) =>
        Add(card, new AvButtons(card.Flow.Content, new[] { new AvControl.Spec(label, act, style) }));

    private static TMP_Text Line(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align)
    {
        TMP_Text t = AvText.Make(parent, name, role, "", align);
        t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    /// <summary>Name on the left, value on the right; a line without a value runs the full width.</summary>
    private sealed class Lines : AvPart
    {
        private const float RowH = 21f;
        private readonly TMP_Text[] names = new TMP_Text[QuickRows.Max], values = new TMP_Text[QuickRows.Max];
        private int count;
        private float width = -1f;

        public Lines(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Lines");
            for (int i = 0; i < QuickRows.Max; i++)
            {
                names[i] = Line(Rect, "Name", AvTextRole.Prose, TextAlignmentOptions.MidlineLeft);
                values[i] = Line(Rect, "Value", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight);
            }
        }

        public void Set(QuickRows rows)
        {
            bool moved = count != rows.Count;
            for (int i = 0; i < QuickRows.Max; i++)
            {
                bool on = i < rows.Count;
                AvBind.Active(names[i], on);
                AvBind.Active(values[i], on);
                if (!on) continue;
                QuickRow row = rows.Items[i];
                moved |= AvText.Set(names[i], row.Name) | AvText.Set(values[i], row.Value);
                Color tone = row.State == AvState.Inert ? AvInk.Ink : AvInk.State(row.State);
                names[i].color = row.Value.Length > 0 && row.State == AvState.Inert ? AvInk.Dim : tone;
                values[i].color = tone;
            }
            if (count != rows.Count) { count = rows.Count; Changed(); }
            if (moved && width > 0f) PlaceLines();
        }

        public override float Measure(float available) => count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            width = s.W;
            PlaceLines();
        }

        private void PlaceLines()
        {
            for (int i = 0; i < count; i++)
            {
                float value = values[i].text.Length == 0 ? 0f : Mathf.Min(width * .65f, AvText.Width(values[i]) + 2f);
                AvLay.Place(names[i].rectTransform, 0f, i * RowH, width - value - (value > 0f ? 8f : 0f), RowH);
                AvLay.Place(values[i].rectTransform, width - value, i * RowH, value, RowH);
            }
        }
    }

    /// <summary>Both sides of the war next to each other.</summary>
    private sealed class WarTable : AvPart
    {
        private const float RowH = 21f, HeadH = 22f;
        private const int Max = 5;
        private readonly TMP_Text ourName, theirName;
        private readonly TMP_Text[] labels = new TMP_Text[Max], ours = new TMP_Text[Max], theirs = new TMP_Text[Max];
        private int count;
        private bool two;
        private float width = -1f;

        public WarTable(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "War");
            ourName = Line(Rect, "Side", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight);
            theirName = Line(Rect, "Enemy", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight);
            for (int i = 0; i < Max; i++)
            {
                labels[i] = Line(Rect, "Label", AvTextRole.Prose, TextAlignmentOptions.MidlineLeft);
                ours[i] = Line(Rect, "Ours", AvTextRole.Head, TextAlignmentOptions.MidlineRight);
                theirs[i] = Line(Rect, "Theirs", AvTextRole.Head, TextAlignmentOptions.MidlineRight);
            }
        }

        public void Set(QuickMapReport r)
        {
            bool enemy = r.Enemy != null;
            AvText.Set(ourName, r.Side);
            AvText.Set(theirName, r.Enemy);
            AvBind.Active(theirName, enemy);
            ourName.color = AvInk.Friendly;
            theirName.color = AvInk.Hostile;
            for (int i = 0; i < Max; i++)
            {
                bool on = i < r.WarCount;
                AvBind.Active(labels[i], on);
                AvBind.Active(ours[i], on);
                AvBind.Active(theirs[i], on && enemy);
                if (!on) continue;
                AvText.Set(labels[i], r.WarLabels[i]);
                AvText.Set(ours[i], r.WarOurs[i]);
                AvText.Set(theirs[i], r.WarTheirs[i]);
                labels[i].color = AvInk.Dim;
                ours[i].color = theirs[i].color = AvInk.Ink;
            }
            bool moved = count != r.WarCount || two != enemy;
            if (!moved) return;
            count = r.WarCount;
            two = enemy;
            Changed();
            if (width > 0f) PlaceCells();
        }

        public override float Measure(float available) => count == 0 ? 0f : HeadH + count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            width = s.W;
            PlaceCells();
        }

        private void PlaceCells()
        {
            float cell = width * (two ? .29f : .4f);
            float second = width - cell, first = two ? second - cell : second;
            AvLay.Place(ourName.rectTransform, first, 0f, cell, HeadH);
            AvLay.Place(theirName.rectTransform, second, 0f, cell, HeadH);
            for (int i = 0; i < count; i++)
            {
                float y = HeadH + i * RowH;
                AvLay.Place(labels[i].rectTransform, 0f, y, first - 6f, RowH);
                AvLay.Place(ours[i].rectTransform, first, y, cell, RowH);
                AvLay.Place(theirs[i].rectTransform, second, y, cell, RowH);
            }
        }
    }
}
