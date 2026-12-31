using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The close look at the aircraft: the switch between its skin, its insides and its armour, the list of what is shown, the
// card for the part pointed at, and the walk round the aircraft. On the walk the rest of the screen steps aside.
internal sealed class HangarInspect
{
    private const float Pad = 8f, SwitchHeight = 36f, WalkWidth = 142f, TabWidth = 92f, ListWidth = 220f, RowHeight = 30f, CardWidth = 300f, LookEvery = .05f;
    private static readonly HangarView[] Views = { HangarView.Skin, HangarView.Xray, HangarView.Armour };

    // A line of the list: a system with how many of it there are, or a colour of the armour view with what it means.
    private sealed class Row : HangarCard
    {
        private readonly Image swatch;
        private readonly TMP_Text name, count;

        public Row(RectTransform parent, int index) : base(parent, "Shown" + index)
        {
            swatch = AvLay.Solid(Rect, "Colour", Color.clear);
            swatch.raycastTarget = false;
            name = AvText.Make(Rect, "Name", AvTextRole.ProseSmall);
            name.raycastTarget = false;
            AvText.Fit(name, false);
            count = AvText.Make(Rect, "Count", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            count.raycastTarget = false;
            Restyle();
        }

        public void Bind(Color colour, string text, string number)
        {
            swatch.color = colour;
            AvText.Set(name, text);
            AvText.Set(count, number);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(swatch.rectTransform, 10f, slot.H * .5f - 6f, 12f, 12f);
            AvLay.Place(name, 32f, 0f, slot.W - 84f, slot.H);
            AvLay.Place(count, slot.W - 48f, 0f, 38f, slot.H);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            count.color = dim;
        }
    }

    private readonly HangarScreen screen;
    private readonly HangarConsole model;
    private readonly AircraftSelectionMenu menu;
    private readonly HangarStage stage;
    private readonly HangarXray xray = new();
    private readonly HangarWalk walk = new();
    private readonly RectTransform root, bar, list, card, help;
    private readonly AvFrame barPlate, listPlate, cardPlate, helpPlate;
    private readonly AvControl start;
    private readonly AvControl[] tabs = new AvControl[Views.Length];
    private readonly Row[] rows = new Row[Enum.GetValues(typeof(HangarSystem)).Length];
    private readonly TMP_Text roundName, title, fact, verdict, beyond, keys;
    private readonly Image dot;
    private readonly List<CanvasGroup> aside = new();
    private readonly AvFocusScope walkScope;
    private float left = -1f, top, nextLook;
    private bool broken, leaving;

    internal HangarXray Xray => xray;
    internal HangarWalk Walk => walk;

    public HangarInspect(HangarScreen screen, HangarConsole model, AircraftSelectionMenu menu, HangarStage stage, AvTicker ticker)
    {
        this.screen = screen;
        this.model = model;
        this.menu = menu;
        this.stage = stage;
        root = AvLay.Child(screen.Root, "Inspect");
        AvLay.Fill(root);

        bar = AvLay.Child(root, "Switch");
        barPlate = Plate(bar);
        start = screen.Control(bar, new AvControl.Spec(MfdStrings.Hangar.WalkAround, () => WalkRound(!walk.On), AvButtonStyle.Quiet, AvIcon.Pilot));
        AvTip.Set(start.Rect, MfdStrings.Hangar.WalkAroundTip);
        for (int i = 0; i < Views.Length; i++)
        {
            HangarView view = Views[i];
            tabs[i] = screen.Control(bar, new AvControl.Spec(MfdStrings.Hangar.ViewName(i), () => Show(view), AvButtonStyle.Tab));
            AvTip.Set(tabs[i].Rect, MfdStrings.Hangar.ViewTip(i));
        }

        list = AvLay.Child(root, "Shown");
        listPlate = Plate(list);
        for (int i = 0; i < rows.Length; i++)
        {
            int system = i;
            rows[i] = new Row(list, i) { Clicked = () => Solo(system) };
            ticker.Register(rows[i]);
        }
        AvControl weaker = screen.Control(list, new AvControl.Spec("", () => StepRound(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        AvControl stronger = screen.Control(list, new AvControl.Spec("", () => StepRound(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
        AvTip.Set(weaker.Rect, MfdStrings.Hangar.RoundWeakerTip);
        AvTip.Set(stronger.Rect, MfdStrings.Hangar.RoundStrongerTip);
        roundName = AvText.Make(list, "Round", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center);
        AvText.Fit(roundName, false);
        // Below the six systems; the armour view has one line less and leaves it empty.
        float foot = rows.Length * RowHeight + Pad;
        for (int i = 0; i < rows.Length; i++) rows[i].Place(new AvSlot(0f, i * RowHeight, ListWidth, RowHeight));
        AvLay.Place(weaker.Rect, 2f, foot, 32f, 32f);
        AvLay.Place(roundName, 36f, foot, ListWidth - 72f, 32f);
        AvLay.Place(stronger.Rect, ListWidth - 34f, foot, 32f, 32f);

        card = AvLay.Child(root, "Part");
        cardPlate = Plate(card);
        cardPlate.raycastTarget = false;
        title = Line("Title", AvTextRole.Head);
        fact = Line("Fact", AvTextRole.ProseSmall);
        verdict = Line("Verdict", AvTextRole.Prose);
        beyond = Line("Beyond", AvTextRole.ProseSmall);

        dot = AvLay.Solid(root, "Dot", Color.clear);
        dot.raycastTarget = false;
        help = AvLay.Child(root, "Keys");
        helpPlate = Plate(help);
        helpPlate.raycastTarget = false;
        keys = AvText.Make(help, "Text", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center);
        AvText.Fit(keys, false);
        walkScope = new AvFocusScope { Root = root, Modal = true, Context = "hangar-walk", OnCancel = () => WalkRound(false) };
        ticker.Register(new AvRestyleHook(Restyle));
        Restyle();
        Relist();
    }

    private static AvFrame Plate(RectTransform parent)
    {
        AvFrame plate = HangarScreen.Pane(parent, "Plate");
        AvLay.Fill(plate.rectTransform);
        return plate;
    }

    private TMP_Text Line(string name, AvTextRole role)
    {
        TMP_Text line = AvText.Make(card, name, role, "", TextAlignmentOptions.TopLeft, true);
        line.raycastTarget = false;
        return line;
    }

    private void Restyle()
    {
        foreach (AvFrame plate in new[] { barPlate, listPlate, cardPlate, helpPlate }) HangarScreen.PaintPane(plate);
        dot.color = AvInk.Ink;
        title.color = verdict.color = roundName.color = AvInk.Ink;
        fact.color = beyond.color = keys.color = AvInk.Dim;
    }

    // ---- what is shown ----

    internal void Show(HangarView view)
    {
        if (broken) return;
        xray.Show(view, model.Preview);
        nextLook = 0f;
        Relist();
    }

    internal void Solo(int system)
    {
        if (xray.View != HangarView.Xray || xray.Count((HangarSystem)system) == 0) return;
        xray.Solo(system);
        nextLook = 0f;
        Relist();
    }

    internal void StepRound(int step)
    {
        HangarXray.StepRound(step);
        nextLook = 0f;
        Relist();
    }

    private void Relist()
    {
        HangarView view = xray.View;
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Latched = Views[i] == view;
            tabs[i].Interactable = !broken && (i == 0 || HangarXray.Works);
        }
        start.Latched = walk.On;
        AvLay.Show(list, view != HangarView.Skin);
        for (int i = 0; view != HangarView.Skin && i < rows.Length; i++)
        {
            bool insides = view == HangarView.Xray;
            rows[i].SetShown(insides || i < HangarXray.Steps.Length);
            int count = insides ? xray.Count((HangarSystem)i) : 0;
            rows[i].Available = !insides || count > 0;
            rows[i].Selected = insides && xray.Only == i;
            if (insides) rows[i].Bind(HangarXray.Systems[i], MfdStrings.Hangar.SystemName(i), count > 0 ? count.ToString() : "");
            else if (i < HangarXray.Steps.Length) rows[i].Bind(HangarXray.Steps[i], MfdStrings.Hangar.HitsStep(i), "");
        }
        if (view != HangarView.Skin) AvText.Set(roundName, HangarXray.Round != null ? HangarXray.Round.weaponName : "");
        AvText.Set(keys, view == HangarView.Skin ? MfdStrings.Hangar.WalkKeys : view == HangarView.Xray ? MfdStrings.Hangar.WalkKeysXray : MfdStrings.Hangar.WalkKeysArmour);
        AvLay.Show(help, walk.On);
        AvLay.Show(dot, walk.On);
        left = -1f;
    }

    // The setup changed on the same aircraft: other stores, another livery.
    internal void Refresh() => xray.Changed();

    // The chosen view stays from one aircraft to the next.
    internal void NewAircraft()
    {
        WalkRound(false);
        xray.Show(xray.View, model.Preview);
        Relist();
    }

    // The screen goes away. The aircraft gets its skin back, and the menu its camera.
    internal void Close()
    {
        WalkRound(false);
        xray.Drop();
        Relist();
    }

    // ---- the walk ----

    internal void WalkRound(bool on)
    {
        if (on == walk.On || on && broken) return;
        if (on)
        {
            HangarStage.BeforeCamera(SceneSingleton<CameraStateManager>.i);
            if (model.Preview == null || !walk.Begin(menu, model.Preview.transform, stage.Middle, stage.Size))
            {
                model.Message(MfdStrings.Hangar.WalkNoRoom, true);
                return;
            }
            AvTip.Dismiss();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            AvFocusNav.PushScope(walkScope);
        }
        else
        {
            walk.End();
            AvFocusNav.PopScope(walkScope);
        }
        StepAside(on);
        nextLook = 0f;
        Relist();
    }

    private void StepAside(bool on)
    {
        if (on)
        {
            foreach (Transform part in screen.Root)
            {
                if (part == root) continue;
                if (!part.TryGetComponent(out CanvasGroup group)) group = part.gameObject.AddComponent<CanvasGroup>();
                aside.Add(group);
            }
        }
        foreach (CanvasGroup group in aside)
        {
            if (group == null) continue;
            group.alpha = on ? 0f : 1f;
            group.blocksRaycasts = !on;
        }
        if (!on) aside.Clear();
    }

    // The key that leaves the menu ends the walk first. Until it is let go it does nothing more.
    internal bool KeepsMenu()
    {
        if (!LeaveKey) return false;
        if (walk.On)
        {
            leaving = true;
            WalkRound(false);
        }
        return leaving;
    }

    private static bool LeaveKey => Input.GetKey(KeyCode.Escape) || GameManager.playerInput != null && GameManager.playerInput.GetButton("Pause");

    // ---- once a frame ----

    // True while the keys belong to the walk and not to the rest of the screen.
    internal bool Tick()
    {
        if (broken) return false;
        try
        {
            if (leaving && !LeaveKey) leaving = false;
            int shown = Shown();
            xray.Tick();
            if (Shown() != shown) Relist();
            if (walk.On && walk.Walker.InputFree) Keys();
            Place();
            if (Time.unscaledTime >= nextLook)
            {
                nextLook = Time.unscaledTime + LookEvery;
                PointAt();
            }
        }
        catch (Exception e)
        {
            // The close look goes, the aircraft screen stays.
            broken = true;
            ModLog.WarnOnce("Hangar.Inspect", e);
            Close();
            AvLay.Show(card, false);
        }
        return walk.On || leaving;
    }

    private int Shown()
    {
        int sum = 0;
        for (int i = 0; i < rows.Length; i++) sum = sum * 31 + xray.Count((HangarSystem)i);
        return sum;
    }

    private void Keys()
    {
        if (Input.GetKeyDown(KeyCode.X)) Show(Views[((int)xray.View + 1) % Views.Length]);
        for (int i = 0; i < rows.Length; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i)) Solo(i);
        float wheel = Input.mouseScrollDelta.y;
        if (xray.View != HangarView.Skin && wheel != 0f) StepRound(wheel > 0f ? 1 : -1);
    }

    private void Place()
    {
        float x = walk.On ? 24f : screen.FreeLeft + Pad, y = walk.On ? 24f : HangarScreen.Top + Pad;
        if (x == left && y == top) return;
        left = x;
        top = y;
        AvLay.Place(bar, x, y, WalkWidth + TabWidth * tabs.Length, SwitchHeight);
        AvLay.Place(start.Rect, 0f, 0f, WalkWidth, SwitchHeight);
        for (int i = 0; i < tabs.Length; i++) AvLay.Place(tabs[i].Rect, WalkWidth + i * TabWidth, 0f, TabWidth, SwitchHeight);
        AvLay.Place(list, x, y + SwitchHeight + Pad, ListWidth, rows.Length * RowHeight + Pad + 36f);
        AvLay.Place(dot.rectTransform, screen.Width * .5f - 2f, HangarScreen.Height * .5f - 2f, 4f, 4f);
        float wide = Mathf.Min(AvText.Width(keys) + 32f, screen.Width - 48f);
        AvLay.Place(help, (screen.Width - wide) * .5f, HangarScreen.Height - 64f, wide, 36f);
        AvLay.Place(keys, 12f, 0f, wide - 24f, 36f);
    }

    private void PointAt()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool found = false;
        HangarFinding finding = default;
        Vector2 at = new(screen.Width * .5f, HangarScreen.Height * .5f);
        if (xray.View != HangarView.Skin && cam != null && cam.mainCamera != null && (walk.On || stage.Pointed))
        {
            Camera eye = cam.mainCamera;
            Vector3 pointer = Input.mousePosition;
            if (!walk.On) at = new Vector2(pointer.x / Screen.width * screen.Width, (1f - pointer.y / Screen.height) * HangarScreen.Height);
            found = xray.Look(walk.On ? new Ray(eye.transform.position, eye.transform.forward) : eye.ScreenPointToRay(pointer), out finding);
        }
        else xray.LookAway();
        AvLay.Show(card, found);
        if (!found) return;
        float y = 10f;
        y = Put(title, finding.Title, y, 2f);
        y = Put(fact, finding.Fact, y, 6f);
        y = Put(verdict, finding.Verdict, y, 6f);
        y = Put(beyond, finding.Beyond, y, 2f) + 6f;
        // Beside the pointer, on the side where there is room.
        float x = at.x + 28f + CardWidth > (walk.On ? screen.Width : screen.StageRight) ? at.x - 28f - CardWidth : at.x + 28f;
        AvLay.Place(card, x, Mathf.Min(at.y + 20f, HangarScreen.Height - y - 80f), CardWidth, y);
    }

    private static float Put(TMP_Text line, string text, float y, float gap)
    {
        bool any = !string.IsNullOrEmpty(text);
        AvLay.Show(line, any);
        if (!any) return y;
        AvText.Set(line, text);
        float tall = AvText.Height(line, CardWidth - 24f);
        AvLay.Place(line, 12f, y, CardWidth - 24f, tall);
        return y + tall + gap;
    }
}
