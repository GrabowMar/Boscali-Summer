using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Presentation.C2;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal sealed class OpsFrontWindow : MonoBehaviour
    {
        public const float WindowWidth = 1880f, WindowHeight = 1040f;
        private const int SortOrder = 30006;
        private const float TitleH = 30f, StripH = 18f, Pad = 10f, FooterH = AvGridTokens.Footer, Gap = 8f, HeroW = 1240f;

        private IFrontActions actions;
        private AvWindow window;
        private GameObject backdrop;
        private readonly FrontSkin skin = new FrontSkin();
        private readonly IFrontRoom[] rooms = new IFrontRoom[FrontRules.FrontCount];
        private readonly RectTransform[] roomRoots = new RectTransform[FrontRules.FrontCount];

        private readonly RectTransform[] columnRoots = new RectTransform[FrontRules.FrontCount];
        private readonly AvTabBar[] bars = new AvTabBar[FrontRules.FrontCount];
        private readonly int[] tabOf = new int[FrontRules.FrontCount];
        private readonly FrontInfoPanel[] infos = new FrontInfoPanel[FrontRules.FrontCount];
        private int shownFront = -1;
        private readonly AvControl[] tabs = new AvControl[FrontRules.FrontCount];
        private TMP_Text titleText, headRight, stripLeft, stripMid, stripRight;
        private RawImage emblem;
        private Image stripBack;
        private readonly WindowInput input = new WindowInput();
        private bool closing;
        private FrontRoomView lastView;

        public bool IsOpen => window != null && window.Visible;
        public event Action Closed;

        internal static OpsFrontWindow Create(Transform parent, IFrontActions actions) =>
            Application.isBatchMode ? null : Make(parent, actions);

        internal static OpsFrontWindow Make(Transform parent, IFrontActions actions)
        {
            var go = new GameObject("BoscaliOpsFront", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<OpsFrontWindow>();
            view.actions = actions;
            view.Build(go.transform);
            return view;
        }

        internal RectTransform Root => window.Root;
        internal AvWindow Window => window;

        private void Build(Transform uiRoot)
        {
            if (uiRoot.GetComponentInParent<Canvas>() != null) backdrop = Backdrop(uiRoot);
            window = AvWindow.Build(uiRoot, "OpsFront", "OPS · SPACE FRONT", WindowWidth, WindowHeight, SortOrder);
            window.Closed += OnWindowClosed;
            window.CloseControl.Help = "Close the window (Esc). Keyboard and joystick stay live; the mouse drives the window.";
            window.Footer.Set("Keyboard and joystick stay live; the mouse drives this window. It closes with Esc.", AvState.Inert);
            titleText = window.Root.Find("Title").GetComponent<TMP_Text>();
            RectTransform r = window.Root;

            emblem = FrontArt.Fill(r, FrontArt.Emblem(Front.Space), AvGridTokens.Pad, 4f, 22f, 22f, Color.white);
            if (emblem != null) AvLay.Place(titleText.rectTransform, AvGridTokens.Pad + 28f, 0f, WindowWidth - 2f * AvGridTokens.Pad - 64f, TitleH);

            FrontKit.Solid(r, "Body", 0f, TitleH, WindowWidth, WindowHeight - TitleH - FooterH, AvInk.Ground.WithAlpha(0.98f)).transform.SetAsFirstSibling();

            float sy = TitleH + 2f;
            stripBack = FrontKit.Solid(r, "StripBack", Pad, sy, WindowWidth - 2f * Pad, StripH, Color.clear);
            stripLeft = FrontKit.Mono(r, "StripLeft", Pad + 8f, sy, 420f, StripH, 11f, TextAlignmentOptions.MidlineLeft, true, 1.5f);
            stripMid = FrontKit.Mono(r, "StripMid", WindowWidth * 0.5f - 400f, sy, 800f, StripH, 11.5f, TextAlignmentOptions.Midline, true, 4f);
            stripRight = FrontKit.Mono(r, "StripRight", WindowWidth - Pad - 428f, sy, 420f, StripH, 11f, TextAlignmentOptions.MidlineRight, true, 1.5f);

            string[] names = { "SPACE · ORBIT", "CYBER · NETWORK", "SOF · SHADOW" };
            string[] help = { "The SPACE front's room: satellites, ground tracks and the live camera.",
                "The CYBER front's room: your data centers and EW trucks, the enemy node graph and the nodes you hop.", "The SOF front's room: teams, camps and the infiltration map." };
            float tw = 150f, tabX = (WindowWidth - (3f * tw + 12f)) * 0.5f, tabEnd = tabX + 3f * tw + 12f;

            headRight = FrontKit.Mono(r, "HeadRight", tabEnd + 16f, 0f, WindowWidth - 44f - tabEnd - 16f, TitleH, 11f, TextAlignmentOptions.MidlineRight, true, 1f);
            for (int i = 0; i < 3; i++)
            {
                int slot = i;
                AvControl c = AvControl.Make(r, new AvControl.Spec(names[i], () => { actions.Touch(); actions.SelectFront((Front)slot); }, AvButtonStyle.Default));
                AvLay.Place(c.Rect, tabX + i * (tw + 6f), 3f, tw, 24f);
                c.SingleLine();
                c.Help = help[i];
                tabs[i] = c;
            }

            float my = TitleH + 2f + StripH + Gap, mh = WindowHeight - my - FooterH - Gap;
            float cx = Pad + HeroW + Gap, cw = WindowWidth - Pad - cx, ty = my + AvGridTokens.Tab + 6f, ch = mh - (ty - my);
            RectTransform hero = AvLay.Child(r, "Hero");
            AvLay.Place(hero, Pad, my, HeroW, mh);
            rooms[(int)Front.Space] = new OrbitRoom(actions, skin);
            rooms[(int)Front.Cyber] = new NetworkRoom(actions, skin);
            rooms[(int)Front.Sof] = new ShadowRoom(actions, skin);
            for (int i = 0; i < rooms.Length; i++)
            {
                roomRoots[i] = AvLay.Child(hero, "Room " + (Front)i);
                AvLay.Place(roomRoots[i], 0f, 0f, HeroW, mh);
                columnRoots[i] = AvLay.Child(r, "Column " + (Front)i);
                AvLay.Place(columnRoots[i], cx, ty, cw, ch);
                rooms[i].Build(roomRoots[i], HeroW, mh, columnRoots[i], cw, ch);
                IReadOnlyList<ColumnTab> panels = rooms[i].Column;
                infos[i] = new FrontInfoPanel(columnRoots[i], skin, (Front)i, cw, ch, panels.Count > 0 ? panels[0].Label : "THE FIRST TAB");

                string ground = i == (int)Front.Space ? "ops_bg_orbit" : i == (int)Front.Cyber ? "ops_bg_network" : "ops_bg_shadow";
                for (int k = 0; k < panels.Count; k++) FrontArt.Ground(panels[k].ArtTarget, ground, GroundTint);
                FrontArt.Ground(infos[i].Rect, ground, GroundTint);
                var items = new (AvIcon, string)[panels.Count + 1];
                for (int k = 0; k < panels.Count; k++) items[k] = (panels[k].Icon, panels[k].Label);
                items[panels.Count] = (AvIcon.Stack2, "FRONT");
                int room = i;
                bars[i] = new AvTabBar(r, items, k =>
                {
                    actions.Touch();
                    int previous = tabOf[room];
                    ShowTab(room, k);
                    if (room == (int)Front.Space && previous != k)
                    {
                        Orbit?.CloseOperateDownlink();
                        LeaveFirstTab(room);
                    }
                    else if (room != (int)Front.Space && k != 0) LeaveFirstTab(room);
                });
                bars[i].SetAccent(i == (int)Front.Space ? RoomInk.Ice : i == (int)Front.Cyber ? RoomInk.Phosphor : RoomInk.Gold);
                bars[i].Place(new AvSlot(cx, my, cw, AvGridTokens.Tab));
                skin.Add(bars[i].Restyle);
            }
            skin.Add(Restyle);
        }

        private GameObject Backdrop(Transform uiRoot)
        {
            var go = new GameObject("BoscaliOpsFrontBackdrop", typeof(RectTransform));
            go.transform.SetParent(uiRoot.GetComponentInParent<Canvas>().rootCanvas.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            var canvas = go.AddComponent<Canvas>();
            canvas.overrideSorting = true; canvas.sortingOrder = SortOrder - 1;
            go.AddComponent<GraphicRaycaster>();
            Image dim = go.AddComponent<Image>();
            dim.color = AvInk.Ground.WithAlpha(0.7f);
            dim.raycastTarget = true;
            go.SetActive(false);
            return go;
        }

        private static readonly Color GroundTint = Color.white.WithAlpha(0.85f);

        private void Restyle()
        {
            headRight.color = AvInk.Dim;
            Mark(lastView != null ? lastView.Front : Front.Space);
        }

        private void Mark(Front f)
        {
            stripBack.color = f == Front.Space ? RoomInk.Rgb(0xFF8C1A) : f == Front.Cyber ? RoomInk.Rgb(0xFFD21F) : RoomInk.Rgb(0xC8102E);
            if (emblem != null) { emblem.texture = FrontArt.Get(FrontArt.Emblem(f)); emblem.color = stripBack.color; }
            Color ink = f == Front.Sof ? Color.white : RoomInk.Rgb(0x0B0B0B);
            stripLeft.color = ink; stripMid.color = ink; stripRight.color = ink;
        }

        private static string Caveat(Front f) => f == Front.Space ? "TOP SECRET // SI-TK" : f == Front.Cyber ? "TOP SECRET // SCI" : "SECRET // NOFORN";

        public void Paint(FrontRoomView v)
        {
            if (v == null) return;
            lastView = v;
            string name = FrontRules.Name(v.Front);
            AvText.Set(titleText, "OPS · " + name + " FRONT");
            string cls = string.IsNullOrEmpty(v.Classification) ? Caveat(v.Front) + " // " + (v.Faction ?? "").ToUpperInvariant() + " EYES ONLY // " + Command(v.Front) : v.Classification;
            AvText.Set(stripMid, cls);
            Mark(v.Front);
            AvText.Set(stripLeft, C2Kit.FitTo(stripLeft, "OPERATOR " + (v.Callsign ?? "") + " · COMPARTMENT " + Room(v.Front), stripLeft.rectTransform.rect.width));
            AvText.Set(stripRight, C2Kit.FitTo(stripRight, "DTG " + (v.Dtg ?? "") + " · " + Feed(v.FeedAge), stripRight.rectTransform.rect.width));
            AvText.Set(headRight, C2Kit.FitTo(headRight, "NET " + FrontWords.Callsign(v.Front) + " · " + Headline(v), headRight.rectTransform.rect.width));
            for (int i = 0; i < tabs.Length; i++) tabs[i].Latched = i == (int)v.Front;
            int front = (int)v.Front;
            for (int i = 0; i < roomRoots.Length; i++)
            {
                roomRoots[i].gameObject.SetActive(i == front);
                columnRoots[i].gameObject.SetActive(i == front);
                bars[i].Rect.gameObject.SetActive(i == front);
            }
            if (shownFront != front) { Orbit?.CloseOperateDownlink(); shownFront = front; EndPicks(); ShowTab(front, tabOf[front]); }
            infos[front].Paint(v);
            rooms[front]?.Paint(v);
            int want = rooms[front] != null ? rooms[front].TakeTab() : -1;
            if (want >= 0 && want != tabOf[front]) ShowTab(front, want);
        }

        private void ShowTab(int room, int tab)
        {
            IReadOnlyList<ColumnTab> panels = rooms[room].Column;
            tabOf[room] = Mathf.Clamp(tab, 0, panels.Count);
            for (int k = 0; k < panels.Count; k++) panels[k].Panel.gameObject.SetActive(k == tabOf[room]);
            infos[room].Rect.gameObject.SetActive(tabOf[room] == panels.Count);
            bars[room].Select(tabOf[room], false);
            skin.Apply();
        }

        private static string Headline(FrontRoomView v)
        {
            FrontRow r = v.Row;
            if (FrontViews.IsWaiting(r)) return "WAITING FOR HOST";
            return "YOUR SKILL " + Mathf.Clamp(v.Grade, 1, 6) + "/6 · " + FrontSuperiority.Word(r.Superiority) + " " + FrontKit.Signed(r.Superiority);
        }

        private static string Command(Front f) => f == Front.Space ? "ORBITAL COMMAND" : f == Front.Cyber ? "CYBER COMMAND" : "SPECIAL OPERATIONS COMMAND";

        private static string Room(Front f) => f == Front.Space ? "ORBIT" : f == Front.Cyber ? "NETWORK" : "SHADOW";

        private static string Feed(float age) => age < 0f ? "NO HOST FEED YET" : age < 1f ? "HOST UPDATE NOW" : "HOST UPDATE " + FrontKit.Clock(age) + " AGO";

        internal bool Open(FrontRoomView view)
        {
            if (window == null) return false;
            if (IsOpen) return true;
            closing = false;
            try
            {
                ShowFrame();
                input.Take();
                Paint(view);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogError("OPS front window open failed: " + e);
                Abort();
                return false;
            }
        }

        internal void ShowFrame()
        {
            if (backdrop != null) backdrop.SetActive(true);
            window.Show();
            skin.Apply();
        }

        internal void Close()
        {
            if (!IsOpen || closing) return;
            closing = true;
            window.Hide();
        }

        private OrbitRoom Orbit => rooms[(int)Front.Space] as OrbitRoom;

        internal bool OrbitWatchShown => IsOpen && shownFront == (int)Front.Space && tabOf[shownFront] == OrbitRoom.OperateTab;

        internal bool DownlinkShown => OrbitWatchShown && Orbit != null && Orbit.OperateDownlinkShown;

#if !PUBLIC_RELEASE
        internal void ShowOrbitOperateForAutomation()
        {
            if (shownFront != (int)Front.Space || tabOf[shownFront] == OrbitRoom.OperateTab) return;
            ShowTab(shownFront, OrbitRoom.OperateTab);
            LeaveFirstTab(shownFront);
        }
#endif

        private void LeaveFirstTab(int room)
        {
            rooms[room].EndPicks();
            if (lastView != null && (int)lastView.Front == room) rooms[room].Paint(lastView);
        }

        private void EndPicks() { foreach (IFrontRoom room in rooms) room?.EndPicks(); }

        private void OnWindowClosed()
        {
            EndPicks();
            Orbit?.CloseWatch();
            (rooms[(int)Front.Cyber] as NetworkRoom)?.ForgetPick();
            if (backdrop != null) backdrop.SetActive(false);
            ReleaseCursor();
            input.GiveBack();
            closing = false;
            Closed?.Invoke();
        }

        private void Abort()
        {
            try { if (window != null && window.Visible) window.Hide(); }
            catch (Exception) {  }
            input.Force();
        }

        private void OnDisable()
        {
            input.Force();
            ReleaseCursor();
        }

        private void OnDestroy()
        {
            if (window != null && window.Visible) { try { window.Hide(); } catch (Exception) { } }
            if (backdrop != null) Destroy(backdrop);
            input.Force();
        }

        private void Update()
        {
            input.Tick();
            if (!IsOpen) return;
            try
            {
                if (FrontPointer.Escape)
                {
                    IFrontRoom active = lastView != null ? rooms[(int)lastView.Front] : null;
                    if (active != null && active.CancelMode()) { active.Paint(lastView); return; }
                    Close();
                    return;
                }
                Vector2 mouse = FrontPointer.Position;

                input.Keep();
                input.Pointer(window.Root, mouse, FrontPointer.Down(0));
                IFrontRoom room = lastView != null ? rooms[(int)lastView.Front] : null;
                if (room != null && room.Tick(mouse)) room.Paint(lastView);
                ClaimCursor(room, mouse);
                int want = room != null ? room.TakeTab() : -1;
                if (want >= 0 && want != tabOf[shownFront]) ShowTab(shownFront, want);
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogError("OPS front window fault, closing: " + e);
                Abort();
            }
        }

        private void ClaimCursor(IFrontRoom room, Vector2 mouse)
        {
            AvHit hovered = input.Hovered;
            CursorShape shape = hovered != null ? (lastView != null && hovered.transform.IsChildOf(roomRoots[(int)lastView.Front]) ? CursorShape.Select : CursorShape.None)
                : room != null ? room.Cursor(mouse) : CursorShape.None;
            if (ModCursor.Base == CursorShape.None) shape = CursorShape.None;
            ModCursor.Window = shape;
            ModCursor.Set(shape != CursorShape.None ? shape : ModCursor.Base);
        }

        private static void ReleaseCursor()
        {
            if (ModCursor.Window == CursorShape.None) return;
            ModCursor.Window = CursorShape.None;
            ModCursor.Restore();
        }
    }
}
