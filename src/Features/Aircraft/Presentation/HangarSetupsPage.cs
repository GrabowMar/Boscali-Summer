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
    private AvEmpty empty;
    // The setup used last. Two with the same content must not both look fitted.
    private HangarPreset last;
    private Row asking;
    private bool askingDelete;

    private sealed class SaveRow : AvPart
    {
        private readonly AvField field;
        private readonly AvControl button;

        public SaveRow(RectTransform parent, AvField field, AvControl button)
        {
            Rect = AvLay.Child(parent, "SaveRow");
            this.field = field;
            this.button = button;
            field.Rect.SetParent(Rect, false);
            button.Rect.SetParent(Rect, false);
        }

        public override float Measure(float width) => 34f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            const float gap = 8f;
            float buttonW = Mathf.Clamp(button.PreferredWidth + 24f, 112f, Mathf.Max(112f, slot.W * 0.34f));
            float fieldW = Mathf.Max(80f, slot.W - buttonW - gap);
            field.Place(new AvSlot(0f, 0f, fieldW, slot.H));
            AvLay.Place(button.Rect, fieldW + gap, 0f, buttonW, slot.H);
        }

        public override void Restyle()
        {
            field.Restyle();
            button.Restyle();
        }
    }

    private sealed class Row : HangarCard
    {
        private readonly TMP_Text title, detail, activeText;
        private readonly AvFrame activeBadge;
        public readonly AvControl Replace, Delete;
        private bool problem, isCurrent;

        public Row(RectTransform parent, System.Action replace, System.Action delete) : base(parent, "Setup")
        {
            title = AvText.Make(Rect, "Name", AvTextRole.Head);
            title.richText = false;
            AvText.Fit(title, false);
            title.overflowMode = TextOverflowModes.Ellipsis;
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall);
            AvText.Fit(detail, false);
            detail.overflowMode = TextOverflowModes.Ellipsis;
            activeBadge = Badge(Rect, "ActiveBadge");
            activeText = AvText.Make(activeBadge.rectTransform, "Label", AvTextRole.Micro, MfdStrings.Hangar.SetupCurrentBadge, TextAlignmentOptions.Center);
            AvText.Fit(activeText, false);
            AvLay.Fill(activeText.rectTransform);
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
            isCurrent = current;
            AvText.Set(title, name);
            AvText.Set(detail, reason ?? text);
            AvLay.Show(activeBadge.rectTransform, current);
            Available = !problem;
            Selected = current;
            Restyle();
        }

        public void Ask(bool replacing, bool deleting)
        {
            if (Replace == null) return;
            Replace.Armed = replacing;
            Delete.Armed = deleting;
            Delete.SetStyle(deleting ? AvButtonStyle.Danger : AvButtonStyle.Quiet);
            AvTip.Set(Replace.Rect, replacing ? MfdStrings.Hangar.ConfirmReplaceTip : MfdStrings.Hangar.ReplaceSetupTip);
            AvTip.Set(Delete.Rect, deleting ? MfdStrings.Hangar.ConfirmDeleteTip : MfdStrings.Hangar.DeleteSetupTip);
            if (replacing) AvText.Set(detail, MfdStrings.Hangar.ConfirmReplaceDetail);
            else if (deleting) AvText.Set(detail, MfdStrings.Hangar.ConfirmDeleteDetail);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float buttons = Replace != null ? 92f : 0f;
            float badgeW = isCurrent ? Mathf.Clamp(AvText.Width(activeText) + 12f, 52f, 72f) : 0f;
            float badgeRight = Replace != null ? slot.W - buttons - 8f : slot.W - 12f;
            float titleW = Mathf.Max(40f, slot.W - 24f - buttons - (isCurrent ? badgeW + 10f : 0f));
            AvLay.Place(title, 10f, 6f, titleW, 22f);
            AvLay.Place(detail, 10f, 29f, slot.W - 24f - buttons, 18f);
            if (isCurrent) AvLay.Place(activeBadge.rectTransform, badgeRight - badgeW, 8f, badgeW, 18f);
            if (Replace == null) return;
            AvLay.Place(Replace.Rect, slot.W - 90f, 11f, 36f, 32f);
            AvLay.Place(Delete.Rect, slot.W - 42f, 11f, 36f, 32f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            title.color = ink;
            detail.color = problem ? AvInk.State(AvState.Caution) : dim;
            PaintBadge(activeBadge, activeText, ink);
            if (Replace == null) return;
            Replace.Restyle();
            Delete.Restyle();
        }
    }

    protected override void Create()
    {
        Flow.Section(AvIcon.Plus, MfdStrings.Hangar.KeepCurrentSetup);
        name = new AvField(Flow.Content, "", HangarPresets.NameLimit, _ => SaveNew());
        HangarAircraftPage.SetupTextField(name);
        save = new AvButtons(Flow.Content, new[] { new AvControl.Spec(MfdStrings.Hangar.Save, SaveNew, AvButtonStyle.Default, AvIcon.DeviceFloppy) });
        Flow.Add(new SaveRow(Flow.Content, name, save.Controls[0]));
        AvLay.Show(save.Rect, false);
        savedTitle = Flow.Section(AvIcon.Bookmark, MfdStrings.Hangar.SavedForAircraft);
        // The ready-made setups follow below, so the drawing stays small.
        empty = Flow.Add(new AvEmpty(Flow.Content, AvIcon.Bookmark, MfdPlate.Board, MfdStrings.Hangar.SetupsEmpty, artSide: 150f) { Grow = 0f });
        savedGrid = Flow.Add(new HangarCards(Flow.Content, 1, 54f));
        readyTitle = Flow.Section(AvIcon.Clipboard, MfdStrings.Hangar.ReadyMade, MfdStrings.Hangar.ReadyMadeCaption);
        readyGrid = Flow.Add(new HangarCards(Flow.Content, 1, 54f));
    }

    public override void Refresh()
    {
        HangarPreset fitted = Fitted();
        savedShown.Clear();
        for (int i = 0; i < HangarPresets.Slots; i++)
        {
            HangarPreset setup = Model.Saved(i);
            if (setup == null) { saved[i]?.SetShown(false); continue; }
            Row row = saved[i] ??= Make(i);
            row.Bind(setup.Name, Model.Describe(setup), Model.Problem(setup), setup == fitted);
            row.Ask(asking == row && !askingDelete, asking == row && askingDelete);
            savedShown.Add(row);
        }
        savedGrid.Set(savedShown);
        savedTitle.SetCaption(MfdStrings.Hangar.SlotCountOf(savedShown.Count, HangarPresets.Slots));
        empty.SetShown(savedShown.Count == 0);

        readyShown.Clear();
        for (int i = 0; i < Model.ReadyMadeCount || i < ready.Count; i++)
        {
            if (i == ready.Count) ready.Add(MakeReady(i));
            if (i >= Model.ReadyMadeCount) { ready[i].SetShown(false); continue; }
            HangarPreset setup = Model.ReadyMade(i);
            ready[i].Bind(setup.Name, MfdStrings.Hangar.SetupSummary(Model.FormatStores(setup), HangarConsole.Percent(setup.Fuel), 0), Model.Problem(setup), setup == fitted);
            readyShown.Add(ready[i]);
        }
        readyGrid.Set(readyShown);
        readyTitle.SetShown(readyShown.Count > 0);

        bool room = Model.FreeSlot() >= 0;
        save.Controls[0].Interactable = room;
        AvTip.Set(save.Controls[0].Rect, room ? "" : MfdStrings.Hangar.AllSlotsTaken);
        name.Rect.GetComponent<TMP_InputField>().placeholder.GetComponent<TMP_Text>().text = Model.FreeName();
    }

    private HangarPreset Fitted()
    {
        HangarPreset fitted = null;
        for (int i = 0; i < HangarPresets.Slots + Model.ReadyMadeCount; i++)
        {
            HangarPreset setup = i < HangarPresets.Slots ? Model.Saved(i) : Model.ReadyMade(i - HangarPresets.Slots);
            if (setup != null && Model.IsCurrent(setup) && (fitted == null || setup == last)) fitted = setup;
        }
        return fitted;
    }

    public override void Close() => asking = null;

    public override bool HandleEscape()
    {
        if (asking == null) return false;
        asking = null;
        Refresh();
        return true;
    }

    private Row Make(int slot)
    {
        Row row = null;
        row = new Row(savedGrid.Rect, () => Ask(row, slot, false), () => Ask(row, slot, true));
        row.Clicked = () => { asking = null; last = Model.Saved(slot); Model.Act(() => Model.Restore(last)); };
        Console.Ticker.Register(row);
        return row;
    }

    private Row MakeReady(int index)
    {
        var row = new Row(readyGrid.Rect, null, null) { Clicked = () => { last = Model.ReadyMade(index); Model.Act(() => Model.Restore(last)); } };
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
        Model.Act(() => { if (delete) Model.Forget(slot); else Keep(slot, null); });
    }

    private void SaveNew()
    {
        int slot = Model.FreeSlot();
        if (slot < 0) return;
        string typed = name.Text;
        name.Text = "";
        asking = null;
        Model.Act(() => Keep(slot, typed));
    }

    private void Keep(int slot, string typed)
    {
        Model.Save(slot, typed);
        last = Model.Saved(slot);
        Refresh();
    }
}
