using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Saved setups for the aircraft on the apron: stores, fuel, livery and tuning in one click.
internal sealed class HangarSetupsPage : HangarPage
{
    // One row per place, made when something is saved there.
    private readonly Row[] saved = new Row[HangarPresets.Slots];
    private readonly List<Row> ready = new();
    private readonly List<HangarCard> savedShown = new(), readyShown = new();
    private HangarCards savedGrid, readyGrid;
    private AvSection savedTitle, readyTitle;
    private AvField name;
    private AvButtons save;
    private AvNote empty;
    private Row asking;
    private bool askingDelete;

    private sealed class Row : HangarCard
    {
        private readonly TMP_Text title, detail;
        public readonly AvControl Replace, Delete;
        private bool problem;

        public Row(RectTransform parent, System.Action replace, System.Action delete) : base(parent, "Setup")
        {
            title = AvText.Make(Rect, "Name", AvTextRole.Head);
            title.richText = false;
            AvText.Fit(title, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall);
            AvText.Fit(detail, false);
            if (replace != null)
            {
                Replace = AvControl.Make(Rect, new AvControl.Spec("", replace, AvButtonStyle.Quiet, AvIcon.DeviceFloppy));
                Delete = AvControl.Make(Rect, new AvControl.Spec("", delete, AvButtonStyle.Quiet, AvIcon.Trash));
            }
            Restyle();
        }

        public void Bind(string name, string text, string reason, bool current)
        {
            problem = reason != null;
            AvText.Set(title, name);
            AvText.Set(detail, reason ?? text);
            Available = !problem;
            Selected = current;
            Restyle();
        }

        public void Ask(bool replacing, bool deleting)
        {
            if (Replace == null) return;
            Replace.Armed = replacing;
            Delete.Armed = deleting;
            AvTip.Set(Replace.Rect, replacing ? "Click again to replace it" : "Replace it with the current setup");
            AvTip.Set(Delete.Rect, deleting ? "Click again to delete it" : "Delete it");
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float buttons = Replace != null ? 80f : 0f;
            AvLay.Place(title, 14f, 5f, slot.W - 24f - buttons, 22f);
            AvLay.Place(detail, 14f, 27f, slot.W - 24f - buttons, 18f);
            if (Replace == null) return;
            AvLay.Place(Replace.Rect, slot.W - 80f, 9f, 36f, 32f);
            AvLay.Place(Delete.Rect, slot.W - 42f, 9f, 36f, 32f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            title.color = ink;
            detail.color = problem ? AvInk.State(AvState.Caution) : dim;
            if (Replace == null) return;
            Replace.Restyle();
            Delete.Restyle();
        }
    }

    protected override void Create()
    {
        Flow.Section(AvIcon.Plus, "Keep the current setup");
        name = new AvField(Flow.Content, "", HangarPresets.NameLimit, _ => SaveNew());
        HangarAircraftPage.SetupTextField(name);
        save = new AvButtons(Flow.Content, new[] { new AvControl.Spec("Save", SaveNew, AvButtonStyle.Default, AvIcon.DeviceFloppy) });
        Flow.Row(name, save);
        savedTitle = Flow.Section(AvIcon.Bookmark, "Saved for this aircraft");
        empty = Flow.Add(new AvNote(Flow.Content, AvTextRole.Prose));
        empty.Set("Nothing saved yet. A setup holds the stores, the fuel, the livery and the tuning.");
        savedGrid = Flow.Add(new HangarCards(Flow.Content, 1, 50f));
        readyTitle = Flow.Section(AvIcon.Clipboard, "Ready-made", "keeps your livery and tuning");
        readyGrid = Flow.Add(new HangarCards(Flow.Content, 1, 50f));
        Console.Footer.Set("Click a setup to load it. Undo takes it back.");
    }

    public override void Refresh()
    {
        savedShown.Clear();
        for (int i = 0; i < HangarPresets.Slots; i++)
        {
            HangarPreset setup = Model.Saved(i);
            if (setup == null) { saved[i]?.SetShown(false); continue; }
            Row row = saved[i] ??= Make(i);
            row.Bind(setup.Name, Model.Describe(setup), Model.Problem(setup), Model.IsCurrent(setup));
            row.Ask(asking == row && !askingDelete, asking == row && askingDelete);
            savedShown.Add(row);
        }
        savedGrid.Set(savedShown);
        savedTitle.SetCaption(savedShown.Count + " of " + HangarPresets.Slots);
        empty.SetShown(savedShown.Count == 0);

        readyShown.Clear();
        for (int i = 0; i < Model.ReadyMadeCount || i < ready.Count; i++)
        {
            if (i == ready.Count) ready.Add(MakeReady(i));
            if (i >= Model.ReadyMadeCount) { ready[i].SetShown(false); continue; }
            HangarPreset setup = Model.ReadyMade(i);
            ready[i].Bind(setup.Name, Model.StoresOf(setup).Text + ", " + HangarConsole.Percent(setup.Fuel) + " fuel", Model.Problem(setup), Model.IsCurrent(setup));
            readyShown.Add(ready[i]);
        }
        readyGrid.Set(readyShown);
        readyTitle.SetShown(readyShown.Count > 0);

        bool room = Model.FreeSlot() >= 0;
        save.Controls[0].Interactable = room;
        AvTip.Set(save.Controls[0].Rect, room ? "" : "All places are taken. Replace or delete one below.");
        name.Rect.GetComponent<TMP_InputField>().placeholder.GetComponent<TMP_Text>().text = Model.FreeName();
    }

    public override void Close() => asking = null;

    private Row Make(int slot)
    {
        Row row = null;
        row = new Row(savedGrid.Rect, () => Ask(row, slot, false), () => Ask(row, slot, true));
        row.Clicked = () => { asking = null; Model.Act(() => Model.Restore(Model.Saved(slot))); };
        Console.Ticker.Register(row);
        return row;
    }

    private Row MakeReady(int index)
    {
        var row = new Row(readyGrid.Rect, null, null) { Clicked = () => Model.Act(() => Model.Restore(Model.ReadyMade(index))) };
        Console.Ticker.Register(row);
        return row;
    }

    // Both can lose a setup for good, so both want a second click.
    private void Ask(Row row, int slot, bool delete)
    {
        if (asking != row || askingDelete != delete)
        {
            asking = row;
            askingDelete = delete;
            Refresh();
            return;
        }
        asking = null;
        Model.Act(() => { if (delete) Model.Forget(slot); else Model.Save(slot, null); });
    }

    private void SaveNew()
    {
        int slot = Model.FreeSlot();
        if (slot < 0) return;
        string typed = name.Text;
        name.Text = "";
        asking = null;
        Model.Act(() => Model.Save(slot, typed));
    }
}
