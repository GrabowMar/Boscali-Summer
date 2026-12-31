using System;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Plays the menu as a hand would: stick, hat, keys and wheel.</summary>
internal static class MenuInputTests
{
    private const int Wing = 4;

    private sealed class Hand
    {
        public readonly MenuController Menu;
        public string Ran;
        private float now = 1f;
        private bool held;

        public Hand()
        {
            MenuModel model = MenuCatalog.Build(new MenuWorld { Wingmen = 2, WingExtendedAvailable = true, Airborne = true, HasAssist = true, Ignition = true, CanEject = true, SkywellRequested = true,
                Shapes = { new WorldShape { Name = "FINGER FOUR", Active = true }, new WorldShape { Name = "LINE ABREAST" } } });
            Menu = new MenuController(model, MenuLayout.Compute(1920, 1080, model.Categories));
        }

        private void Step(Func<MenuInput, MenuInput> with = null, float after = 0.02f)
        {
            now += after;
            MenuInput i = MenuInput.Idle(now);
            i.CanOpen = true; i.FromPad = true; i.CHeld = i.PadAHeld = held; i.PointerX = 960f; i.PointerY = 540f;
            Menu.Step(with != null ? with(i) : i);
            foreach (MenuCommand c in Menu.Commands) if (c.Kind == MenuCommandKind.Execute) Ran = c.Row.Id;
        }

        public Hand Down() { held = true; Step(i => { if (Menu.Open) { i.Press = true; i.PressSource = PressSource.Pad; } return i; }); return this; }
        public Hand Up() { held = false; Step(); return this; }
        public Hand Tap() => Down().Up();
        public Hand Wait(float s) { for (; s > 0f; s -= 0.02f) Step(); return this; }

        /// <summary>Leans the stick at one of the places of the ring, as many as it holds now, and keeps it there.</summary>
        public Hand Lean(int slot, float s = 0.1f)
        {
            float a = slot * 2f * MathF.PI / (Menu.Entered ? MenuLayout.Slots : Menu.Model.Categories.Count);
            for (; s > 0f; s -= 0.02f) Step(i => { i.StickX = MathF.Sin(a); i.StickY = -MathF.Cos(a); return i; });
            return this;
        }

        public Hand Hat(int dx, int dy) { Step(i => { i.Left = dx < 0; i.Right = dx > 0; i.Up = dy < 0; i.Down = dy > 0; return i; }); return this; }
        public Hand Cancel() { Step(i => { i.PadBack = true; return i; }); return this; }
        public Hand Scroll(int d) { Step(i => { i.FromPad = false; i.Wheel = d; return i; }); return this; }
        public Hand Mouse(int slot, bool click = false)
        {
            float a = slot * 2f * MathF.PI / (Menu.Entered ? MenuLayout.Slots : Menu.Model.Categories.Count);
            Step(i => { i.FromPad = false; i.PointerMoved = true; i.PointerX = 960f + 190f * MathF.Sin(a); i.PointerY = 540f - 190f * MathF.Cos(a); i.Lmb = i.LmbHeld = click; return i; }, 0.1f);
            return this;
        }
        public Hand Key(bool down) { held = down; Step(i => { i.FromPad = false; i.PadAHeld = false; if (!down) { i.PointerX = Menu.PtrX; i.PointerY = Menu.PtrY; } return i; }, 0.1f); return this; }
        public Hand Digit(int n) { Step(i => { i.FromPad = false; i.Digit = n; return i; }); return this; }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Menu Input");

        TestRunner.Run("Stick: only the button uses what the stick aims at", () =>
        {
            var h = new Hand();
            h.Down().Lean(Wing, 2f).Up().Wait(1f);
            TestRunner.AssertEqual(Wing, h.Menu.Cat, "the stick picks the area it points at");
            TestRunner.Assert(h.Menu.Open && !h.Menu.Entered, "neither resting on it nor letting go of stick or button opens it");
            h.Lean(Wing).Tap();
            TestRunner.Assert(h.Menu.Entered && h.Menu.Aim < 0, "the button puts its actions on the ring");
            h.Wait(0.2f).Lean(1, 2f).Wait(1f);
            TestRunner.AssertEqual(null, h.Ran, "resting on an action does not run it");
            TestRunner.AssertEqual(1, h.Menu.Aim, "and it stays aimed at");
            h.Tap();
            TestRunner.AssertEqual("wing/six", h.Ran, "the button does");
            TestRunner.Assert(h.Menu.Open, "and the menu stays for the next one");
        });

        TestRunner.Run("Stick: sweeping through the middle to another area opens nothing", () =>
        {
            var h = new Hand();
            h.Down().Lean(Wing).Wait(0.04f).Lean(0);
            TestRunner.AssertEqual(0, h.Menu.Cat, "the second area");
            TestRunner.Assert(!h.Menu.Entered, "not opened on the way");
        });

        TestRunner.Run("Stick: Back and an empty middle never run or close by mistake", () =>
        {
            var h = new Hand();
            h.Tap().Lean(Wing).Tap();
            TestRunner.Assert(h.Menu.Open && h.Menu.Entered, "the button opens the area");
            h.Wait(0.2f).Lean(9).Tap();
            TestRunner.Assert(h.Menu.Open && h.Menu.Cat < 0, "Back returns to the areas");
            TestRunner.AssertEqual(null, h.Ran, "nothing was run");
            h.Wait(0.1f).Tap();
            TestRunner.Assert(!h.Menu.Open, "the button with nothing aimed at closes");
        });

        TestRunner.Run("Hat: a tap opens, sideways steps the areas, down the rows, the button runs", () =>
        {
            var h = new Hand();
            h.Tap();
            TestRunner.Assert(h.Menu.Open, "a tap opens the menu to stay");
            h.Hat(1, 0);
            while (h.Menu.Cat != Wing) h.Hat(1, 0);
            h.Hat(0, 1).Hat(0, 1).Hat(0, 1).Hat(0, -1).Tap();
            TestRunner.AssertEqual("wing/six", h.Ran, "the row in hand runs");
            TestRunner.Assert(h.Menu.Open, "and the menu stays for the next one");
            h.Cancel().Cancel();
            TestRunner.Assert(!h.Menu.Open, "cancel goes back, then out");
        });

        TestRunner.Run("Hat: EJECT needs the button held or pressed twice", () =>
        {
            var h = new Hand();
            h.Tap().Hat(-1, 0);
            TestRunner.AssertEqual("flight", h.Menu.Category.Id, "left of the top is FLIGHT");
            for (int i = 0; i < 12 && h.Menu.FocusedRow?.Id != "flight/eject"; i++) h.Hat(0, 1);
            h.Tap();
            TestRunner.AssertEqual(null, h.Ran, "one tap only arms it");
            h.Tap();
            TestRunner.AssertEqual("flight/eject", h.Ran, "the second one runs it");
        });

        TestRunner.Run("PC: keys 1 to 8 open the areas, the mouse wheel turns the dial", () =>
        {
            var h = new Hand();
            h.Tap().Digit(5);
            TestRunner.AssertEqual(Wing, h.Menu.Cat, "5 is WING");
            h.Digit(2);
            TestRunner.AssertEqual("wing/six", h.Ran, "then the numbers pick rows");
            h = new Hand();
            h.Tap().Scroll(1);
            int first = h.Menu.Cat;
            TestRunner.Assert(first >= 0 && h.Menu.Category.Available, "the wheel opens the first area that has something");
            h.Scroll(1);
            TestRunner.Assert(h.Menu.Cat != first && !h.Menu.Entered, "and then the next one");
        });

        TestRunner.Run("PC: pointing never opens or runs, a click does", () =>
        {
            var h = new Hand();
            h.Key(true).Mouse(Wing);
            TestRunner.AssertEqual(Wing, h.Menu.Cat, "the mouse picks the area it points at");
            for (int i = 0; i < 10; i++) h.Mouse(Wing);
            h.Key(false);
            TestRunner.Assert(h.Menu.Open && !h.Menu.Entered, "neither resting on it nor letting go of the key opens it");
            h.Mouse(Wing, click: true);
            TestRunner.Assert(h.Menu.Entered && h.Menu.Aim < 0, "a click opens it with nothing in hand");
            for (int i = 0; i < 10; i++) h.Mouse(1);
            TestRunner.AssertEqual(null, h.Ran, "resting on an action does not run it");
            h.Mouse(1, click: true);
            TestRunner.AssertEqual("wing/six", h.Ran, "a click runs");
            h.Mouse(9, click: true);
            TestRunner.Assert(h.Menu.Open && !h.Menu.Entered, "Back stands left of the top");

            h = new Hand();
            h.Key(true).Digit(5).Key(false);
            TestRunner.Assert(h.Ran == null && h.Menu.Entered, "an action in hand does not run when the key is let go");
        });

        TestRunner.Run("A long list turns its pages and EJECT keeps its place", () =>
        {
            var model = new MenuModel();
            var area = new MenuCategory("a", "A", 0f, "1", "a");
            for (int i = 0; i < 12; i++) area.Rows.Add(MenuRow.Action("r" + i, "a", "ROW", "", ""));
            area.Rows[11].Pinned = true;
            model.Categories.Add(area);
            var menu = new MenuController(model, MenuLayout.Compute(1920, 1080, model.Categories));
            float now = 1f;
            void Do(Func<MenuInput, MenuInput> with) { MenuInput i = MenuInput.Idle(now += 0.05f); i.CanOpen = true; menu.Step(with(i)); }
            Do(i => { i.CHeld = true; return i; });
            Do(i => i);
            Do(i => { i.Digit = 1; return i; });
            TestRunner.AssertEqual(2, menu.Pages, "eleven rows and the pinned one");
            TestRunner.AssertEqual(11, menu.Slot(7), "pinned on page one");
            TestRunner.AssertEqual(MenuController.SlotMore, menu.Slot(8), "More");
            TestRunner.AssertEqual(MenuController.SlotBack, menu.Slot(9), "Back");
            Do(i => { i.Digit = 9; return i; });
            TestRunner.AssertEqual(7, menu.Slot(0), "the second page goes on");
            TestRunner.AssertEqual(11, menu.Slot(7), "pinned on page two");
            TestRunner.AssertEqual(MenuController.SlotEmpty, menu.Slot(5), "an empty place stays empty");
            menu.AimAtRow(3);
            TestRunner.Assert(menu.Page == 0 && menu.Focus == 3, "aiming at a row turns to its page");
        });
    }
}
