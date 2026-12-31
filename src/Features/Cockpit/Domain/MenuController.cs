using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Cockpit.Domain;
    internal struct MenuToast
    {
        public string Text, Icon, Context;
        public float Until;
    }

    internal sealed class MenuHold
    {
        public MenuRow Row;
        public PressSource Source;
        public int Digit;
        public float StartedAt;

        public float Progress;
    }

    internal sealed class MenuRecall
    {
        private readonly Dictionary<string, string> rowByCat = new Dictionary<string, string>();

        public string LastCat { get; private set; }

        public void Note(string cat, string rowId) { rowByCat[cat] = rowId; LastCat = cat; }

        public string RowIn(string cat) => rowByCat.TryGetValue(cat, out string id) ? id : null;
    }

    /// <summary>
    /// One ring for everything. It holds the areas; opening one puts its actions on the same ring, ten fixed places clockwise from the top.
    /// Mouse, stick, hat, arrows and wheel aim at a place; a click or a press uses it. Resting on a place or letting go never does. A number key does both.
    /// </summary>
    internal sealed class MenuController
    {
        public const float DangerSec = 0.8f, ArmDangerSec = 3.0f, FlashSec = 0.15f, ToastSec = 1.2f, DenySec = 0.18f;
        /// <summary>A hand resting on the mouse does not take over from the keys, nor aim at once on a ring that has just changed.</summary>
        public const float NearPx = 14f;
        public const float StickDeadzone = 0.25f, StickPick = 0.5f, StickQuietSec = 0.12f;

        /// <summary>What a place holds when it is not a row.</summary>
        public const int SlotEmpty = -1, SlotBack = -2, SlotMore = -3;
        private const int BackAt = MenuLayout.Slots - 1, MoreAt = MenuLayout.Slots - 2;

        private readonly MenuModel model;
        private readonly MenuRecall recall;
        private readonly Stack<MenuRow> subStack = new Stack<MenuRow>(4);
        private readonly List<string> subPathScratch = new List<string>(4);
        private MenuLayout layout;

        private bool prevC, still, stickWait;
        private float flashUntil, stillX, stillY, refusalUntil, armedDangerUntil, holdLostAt, stickQuietUntil;
        private int page;
        private string refusal;

        public MenuController(MenuModel model, MenuLayout layout, MenuRecall recall = null)
        {
            this.model = model; this.layout = layout; this.recall = recall ?? new MenuRecall();
            Commands = new List<MenuCommand>(4);
        }

        public List<MenuCommand> Commands { get; }
        public bool Open { get; private set; }

        /// <summary>The area aimed at, or open.</summary>
        public int Cat { get; private set; } = -1;
        /// <summary>The ring holds the actions of the area.</summary>
        public bool Entered { get; private set; }
        public MenuRow Sub => subStack.Count > 0 ? subStack.Peek() : null;

        /// <summary>The place aimed at among the actions, or -1.</summary>
        public int Aim { get; private set; } = -1;
        public int AimedAt => Entered && Aim >= 0 ? Slot(Aim) : SlotEmpty;
        /// <summary>The row aimed at, -2 for the way back, else -1.</summary>
        public int Focus => AimedAt is var at && at == SlotMore ? -1 : at;

        public float PtrX { get; private set; }
        public float PtrY { get; private set; }
        public MenuDevice Device { get; private set; }
        /// <summary>Aimed step by step, with a hat, the arrows or the wheel, so there is always something in hand.</summary>
        public bool Steps { get; private set; }
        public MenuHold Hold { get; private set; }
        public string ArmedDangerId { get; private set; }
        public bool IsDangerArmed(MenuRow row) => row != null && ArmedDangerId == row.Id && Now < armedDangerUntil;
        public string FlashId { get; private set; }
        public MenuToast Toast;
        public float DenyUntil { get; private set; }

        public string OpenKeyName { get; set; } = "C";

        /// <summary>What the player's own stick or gamepad calls the menu button and the cancel button.</summary>
        public string PadRunName { get; set; } = "BUTTON";
        public string PadBackName { get; set; } = "CANCEL";

        public MenuModel Model => model;
        public float Now { get; private set; }

        public bool Showing => Toast.Text != null && Now < Toast.Until;
        public bool Denying => Now < DenyUntil;

        public string Refusal => Now < refusalUntil ? refusal : null;
        public MenuCategory Category => Cat >= 0 ? model.Categories[Cat] : null;

        public List<MenuRow> Items => Sub != null ? Sub.Children : Category != null ? Category.Rows : Empty;

        private static readonly List<MenuRow> Empty = new List<MenuRow>(0);

        public MenuRow FocusedRow => !Open ? null : Focus is var f && f == SlotBack ? MenuRow.BackRow : f >= 0 ? Items[f] : null;

        /// <summary>The row used last in this area, if it can be used now.</summary>
        public int Predicted
        {
            get
            {
                string last = Sub == null && Category != null ? recall.RowIn(Category.Id) : null;
                return last == null ? -1 : Category.Rows.FindIndex(r => r.Id == last && !r.IsBlocked);
            }
        }

        public MenuCategory Recalled
        {
            get
            {
                MenuCategory c = recall.LastCat != null ? model.Category(recall.LastCat) : null;
                return c != null && c.Available ? c : null;
            }
        }

        // ---- places ----

        // Nine rows fit beside "Back". Of a longer list each page holds eight, and what is pinned (EJECT) keeps its place on every one.
        private bool Paged => Items.Count > MoreAt + 1;
        private int Pinned => Math.Min(MenuLayout.PinnedTail(Items), MoreAt - 1);
        private int PerPage => MoreAt - Pinned;
        public int Pages => Paged ? (Items.Count - Pinned + PerPage - 1) / PerPage : 1;
        public int Page => page;

        public int Slot(int slot)
        {
            if (slot == BackAt) return SlotBack;
            int n = Items.Count;
            if (!Paged) return slot >= 0 && slot < n ? slot : SlotEmpty;
            if (slot == MoreAt) return SlotMore;
            int per = PerPage, pinned = Pinned;
            if (slot >= per) return n - pinned + slot - per;
            int i = page * per + slot;
            return i < n - pinned ? i : SlotEmpty;
        }

        private void AimAt(int slot) => Aim = slot >= 0 && Slot(slot) == SlotEmpty ? -1 : slot;

        /// <summary>Aims at a row, on whatever page it stands.</summary>
        public void AimAtRow(int row)
        {
            int n = Items.Count;
            row = Math.Max(0, Math.Min(row, n - 1));
            if (n == 0) { AimAt(-1); return; }
            bool pinned = Paged && row >= n - Pinned;
            if (Paged && !pinned) page = row / PerPage;
            AimAt(!Paged ? row : pinned ? PerPage + row - (n - Pinned) : row % PerPage);
        }

        // ---- refresh ----

        public void SetLayout(MenuLayout l) { layout = l; Resync(); }

        public void Resync()
        {
            if (!Open || Cat < 0) return;
            ReconcileSubStack();
            page = Math.Min(page, Math.Max(0, Pages - 1));
            if (Entered && !Category.Available) { Entered = false; Aim = -1; }
            if (Aim >= 0 && Slot(Aim) == SlotEmpty) Aim = -1;
        }

        private void ReconcileSubStack()
        {
            if (subStack.Count == 0 || Category == null) return;
            subPathScratch.Clear();
            foreach (MenuRow s in subStack)
                if (s != null) subPathScratch.Add(s.Id);
            subStack.Clear();
            List<MenuRow> list = Category.Rows;
            for (int i = subPathScratch.Count - 1; i >= 0; i--)
            {
                MenuRow match = MenuRow.Find(list, subPathScratch[i]);
                if (match == null || match.Children == null) break;
                subStack.Push(match);
                list = match.Children;
            }
            subPathScratch.Clear();
        }

        public void Cancel() { if (Open) CloseMenu(); }

        // ---- input ----

        public void Step(in MenuInput inp)
        {
            Now = inp.Time;
            PtrX = inp.PointerX; PtrY = inp.PointerY;
            Commands.Clear();
            if (Open && inp.Esc) CloseMenu();

            bool down = inp.CHeld && !prevC;
            prevC = inp.CHeld;
            if (down) { SetDevice(inp); KeyDown(inp); }

            if (Open)
            {
                if (inp.Digit >= 0) { SetDevice(inp); PressNumber(inp.Digit); }
                if (inp.Left || inp.Right || inp.Up || inp.Down) { SetDevice(inp); StepBy(inp.Right ? 1 : inp.Left ? -1 : 0, inp.Down ? 1 : inp.Up ? -1 : 0); }
                if (inp.Press) { SetDevice(inp); Press(inp.PressSource, inp.Digit); }
                if (inp.Back || inp.PadBack) { Device = inp.PadBack || inp.FromPad ? MenuDevice.Pad : MenuDevice.Key; Back(); }
                if (inp.Wheel != 0) { Device = MenuDevice.Mouse; StepBy(Math.Sign(inp.Wheel), 0); }
                if (inp.Rmb) { Device = MenuDevice.Mouse; Steps = false; Back(); }
                if (Open && (inp.DeltaX != 0f || inp.DeltaY != 0f || inp.PointerMoved)) PointerMove();
                if (Open && inp.Lmb) Click();
                if (inp.StickX * inp.StickX + inp.StickY * inp.StickY > StickDeadzone * StickDeadzone) Stick(inp); else stickWait = false;
                CheckHoldSource(inp);
            }
            Update(inp.Time);
        }

        private void SetDevice(in MenuInput inp) => Device = inp.FromPad ? MenuDevice.Pad : MenuDevice.Key;

        // With the keys there is always something in hand; a pointer or a stick aims for itself.
        private bool InHand => Steps || Device == MenuDevice.Key;

        // The pointer counts again once it has clearly moved from here.
        private void Hush() { still = true; stillX = PtrX; stillY = PtrY; }

        private bool Resting()
        {
            float dx = PtrX - stillX, dy = PtrY - stillY;
            return still && dx * dx + dy * dy < NearPx * NearPx;
        }

        private void OpenMenu()
        {
            Reset();
            Open = true; Steps = false; DenyUntil = 0f; stickWait = false; stickQuietUntil = 0f;
            Toast = default;
            Hush();
        }

        private void CloseMenu()
        {
            bool was = Open;
            Reset();
            Open = false;
            if (was) Commands.Add(new MenuCommand(MenuCommandKind.Close));
        }

        private void Reset()
        {
            Cat = -1; Entered = false; subStack.Clear(); Aim = -1; page = 0;
            Disarm();
        }

        private void Disarm() { Hold = null; ArmedDangerId = null; armedDangerUntil = 0f; }

        private void Arm(MenuRow row)
        {
            ArmedDangerId = row.Id; armedDangerUntil = Now + ArmDangerSec;
            Commands.Add(new MenuCommand(MenuCommandKind.Pulse));
        }

        private void KeyDown(in MenuInput inp)
        {
            if (!Open)
            {
                if (inp.CanOpen) OpenMenu();
                return;
            }
            // The button of a stick chooses while something is aimed at; otherwise it closes, as the key does.
            if (!inp.FromPad || (Entered ? Aim < 0 : Cat < 0)) CloseMenu();
        }

        // ---- ways ----

        private void SetCat(int i)
        {
            if (i == Cat) return;
            Cat = i; Entered = false; subStack.Clear(); Aim = -1; page = 0; refusalUntil = 0f;
            Disarm();
        }

        /// <summary>Puts the actions of the area aimed at on the ring.</summary>
        private void Enter()
        {
            if (Cat < 0) return;
            if (!Category.Available || Category.Rows.Count == 0) { Deny(); return; }
            Entered = true; page = 0;
            Changed(Math.Max(0, Predicted));
        }

        // The ring holds something else now: nothing is aimed at by the direction that led here.
        private void Changed(int row)
        {
            Hold = null; stickWait = true; stickQuietUntil = Now + StickQuietSec;
            Hush();
            if (InHand && Entered) AimAtRow(row); else AimAt(-1);
        }

        private void Back()
        {
            Disarm();
            if (subStack.Count > 0)
            {
                MenuRow parent = subStack.Pop();
                page = 0;
                Changed(Items.IndexOf(parent));
            }
            else if (Entered)
            {
                Entered = false;
                if (!InHand) Cat = -1;
                Changed(0);
            }
            else { CloseMenu(); return; }
            Commands.Add(new MenuCommand(MenuCommandKind.Back));
        }

        private void Turn()
        {
            page = (page + 1) % Pages;
            int slot = Device == MenuDevice.Mouse && !Steps ? Aim : -1;
            Changed(page * PerPage);
            if (slot >= 0) AimAt(slot);
        }

        private void Use(PressSource source, int digit)
        {
            if (!Entered) { Enter(); return; }
            int at = AimedAt;
            if (at == SlotBack) Back();
            else if (at == SlotMore) Turn();
            else if (at >= 0) StartSelect(Items[at], source, digit);
        }

        private void StartSelect(MenuRow row, PressSource source, int digit)
        {
            if (row.IsBlocked) { Deny(); return; }
            if (!row.NeedsHold) { Exec(row); return; }
            if (IsDangerArmed(row)) { Disarm(); Exec(row); return; }
            Hold = new MenuHold { Row = row, Source = source, Digit = digit, StartedAt = Now };
        }

        private void Exec(MenuRow row)
        {
            if (row == MenuRow.BackRow) { Back(); return; }
            if (row.IsBlocked) { Deny(); return; }
            if (row.Kind == MenuKind.Submenu)
            {
                if (row.Children == null) return;
                subStack.Push(row); page = 0;
                Changed(Math.Max(0, row.Children.FindIndex(c => c.Selected)));
                return;
            }
            Commands.Add(new MenuCommand(MenuCommandKind.Execute, row));
            if (!row.NeedsHold && Category != null)
            {
                MenuRow top = row;
                foreach (MenuRow s in subStack) top = s;
                recall.Note(Category.Id, top.Id);
            }
            Disarm();
            FlashId = row.Id; flashUntil = Now + FlashSec;
            Toast = new MenuToast { Text = row.ToastText(), Icon = row.IconNow ?? row.Icon, Context = Category != null ? Category.Label : "", Until = Now + ToastSec };
            if (row.CloseOnRun) CloseMenu();
        }

        private void Deny(string why = null)
        {
            DenyUntil = Now + DenySec; refusal = why; refusalUntil = Now + ToastSec;
            Commands.Add(new MenuCommand(MenuCommandKind.Pulse));
        }

        // ---- keys, hat and wheel ----

        // Sideways steps the areas, down opens one. Round its actions every direction steps, for they stand on a ring.
        private void StepBy(int dx, int dy)
        {
            Steps = true; Hold = null;
            Hush();
            if (!Entered)
            {
                if (dx != 0) Rotate(dx);
                else if (Cat < 0) AimLast();
                else if (dy > 0) Enter();
                return;
            }
            int dir = dx + dy, slot = Aim < 0 && dir < 0 ? 0 : Aim;
            do slot = (slot + dir + MenuLayout.Slots) % MenuLayout.Slots; while (Slot(slot) == SlotEmpty);
            AimAt(slot);
        }

        private void Rotate(int dir)
        {
            int n = model.Categories.Count, i = Cat < 0 ? (dir > 0 ? -1 : 0) : Cat;
            for (int k = 0; k < n; k++)
            {
                i = (i + dir + n) % n;
                if (model.Categories[i].Available) break;
            }
            SetCat(i);
        }

        private void AimLast()
        {
            if (Recalled != null) SetCat(model.Categories.IndexOf(Recalled)); else Rotate(1);
        }

        private void Press(PressSource source, int digit)
        {
            if (Cat < 0)
            {
                if (Recalled == null) return;
                AimLast();
            }
            Hush();
            Use(source, digit);
        }

        private void PressNumber(int n)
        {
            Hush(); Hold = null; Steps = false;
            if (Entered)
            {
                if (n == 0) { Back(); return; }
                if (Slot(n - 1) == SlotEmpty) { Deny("NOTHING ON " + n); return; }
                AimAt(n - 1);
                Use(PressSource.Digit, n);
            }
            else if (n > 0 && n <= model.Categories.Count) { SetCat(n - 1); Enter(); }
            else Deny("NO AREA " + n);
        }

        // ---- pointer and stick ----

        private void Direct(float angle)
        {
            if (!Entered) { SetCat(layout.SectorPick(angle, Cat)); return; }
            AimAt(MenuLayout.SlotPick(angle, Aim));
        }

        private bool InHub(out float angle)
        {
            float dx = PtrX - layout.Cx, dy = PtrY - layout.Cy, dead = MenuLayout.DeadPx * layout.Rho;
            angle = MenuLayout.AngleOf(dx, dy);
            return dx * dx + dy * dy < dead * dead;
        }

        private void PointerMove()
        {
            if (Resting()) return;
            still = false; Steps = false; Device = MenuDevice.Mouse;
            if (!InHub(out float angle)) Direct(angle);
            else if (Entered) AimAt(-1);
            else SetCat(-1);
        }

        private void Click()
        {
            // Without a clear move the click means what is in hand, such as after the wheel.
            if (!Resting()) PointerMove();
            Device = MenuDevice.Mouse; Steps = false;
            if (Entered ? Aim >= 0 : Cat >= 0) Use(PressSource.Lmb, -1);
            else if (InHub(out _)) Back();
        }

        private void Stick(in MenuInput inp)
        {
            Device = MenuDevice.Pad; Steps = false;
            float mag = (float)Math.Sqrt(inp.StickX * inp.StickX + inp.StickY * inp.StickY);
            if (stickWait || mag < StickPick || Now < stickQuietUntil) return;
            Hush();
            Direct(MenuLayout.AngleOf(inp.StickX, inp.StickY));
        }

        // ---- time ----

        private void CheckHoldSource(in MenuInput inp)
        {
            if (Hold == null) return;
            bool held = Hold.Source switch
            {
                PressSource.Lmb => inp.LmbHeld,
                PressSource.Enter => inp.EnterHeld,
                PressSource.Space => inp.SpaceHeld,
                PressSource.Pad => inp.PadAHeld,
                PressSource.Digit => inp.DigitHeld == Hold.Digit,
                _ => true,
            };
            if (held || Now <= Hold.StartedAt) return;
            MenuRow row = Hold.Row;
            Hold = null;
            Arm(row);
        }

        private void Update(float t)
        {
            if (Open)
            {
                if (ArmedDangerId != null && t >= armedDangerUntil) ArmedDangerId = null;
                if (Hold == null || FocusedRow == Hold.Row) holdLostAt = 0f;
                else if (holdLostAt <= 0f) holdLostAt = t;
                else if (t - holdLostAt >= 0.12f) { Hold = null; holdLostAt = 0f; }

                if (Hold != null)
                {
                    Hold.Progress = Math.Clamp((t - Hold.StartedAt) / DangerSec, 0f, 1f);
                    if (Hold.Progress >= 1f) { MenuRow row = Hold.Row; Disarm(); Exec(row); }
                }
            }
            if (FlashId != null && t >= flashUntil) FlashId = null;
            if (Toast.Text != null && t >= Toast.Until) Toast = default;
        }
    }
