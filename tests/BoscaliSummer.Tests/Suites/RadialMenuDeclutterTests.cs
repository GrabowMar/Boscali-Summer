using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Domain.Menu;

namespace BoscaliSummer.Tests.Suites;

internal static class RadialMenuDeclutterTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Radial Menu Declutter");

        TestRunner.Run("Default ring has 6 symmetric categories without OPS, GENERAL, or VIEW", () =>
        {
            var w = new MenuWorld();
            MenuModel model = MenuCatalog.Build(w);
            TestRunner.AssertEqual(6, model.Categories.Count, "6 base ring slots");
            string[] expectedIds = { "weapons", "targets", "defence", "wing", "comms", "flight" };
            string[] expectedKeys = { "1", "2", "3", "4", "5", "6" };
            for (int i = 0; i < expectedIds.Length; i++)
            {
                TestRunner.AssertEqual(expectedIds[i], model.Categories[i].Id, $"slot {i} id");
                TestRunner.AssertEqual(expectedKeys[i], model.Categories[i].Key, $"slot {i} key");
                TestRunner.AssertEqual(30f + i * 60f, model.Categories[i].Angle, $"slot {i} angle");
            }
            TestRunner.Assert(model.Category("support") == null, "OPS removed");
            TestRunner.Assert(model.Category("general") == null, "GENERAL removed");
            TestRunner.Assert(model.Category("view") == null, "VIEW removed in normal flight");
        });

        TestRunner.Run("VIEW slot appears only during active missile view", () =>
        {
            var w = new MenuWorld { MissileViewActive = true, Missiles = 2, MissileCurrent = "AGM-48" };
            MenuModel model = MenuCatalog.Build(w);
            TestRunner.AssertEqual(7, model.Categories.Count, "6 base + missile view");
            MenuCategory view = model.Category("view");
            TestRunner.Assert(view != null && view.Available, "VIEW present in missile POV");
            TestRunner.AssertEqual("7", view.Key, "VIEW key");
            TestRunner.AssertEqual(3, view.Rows.Count, "Back + Next + Prev missile");
            TestRunner.AssertEqual("view/mslexit", view.Rows[0].Id, "exit row");
        });

        TestRunner.Run("FLIGHT carries one VIEWS row of camera presets, greyed with their reasons", () =>
        {
            var w = new MenuWorld { CameraViewsReady = true, CameraView = CameraViewKind.Tail };
            MenuRow views = MenuCatalog.Build(w).Category("flight").Rows.Find(r => r.Id == "flight/views");
            TestRunner.AssertEqual(7, views.Children.Count, "seven presets");
            TestRunner.AssertEqual("TAIL VIEW", views.Face.State, "the row names the view that is up");
            TestRunner.AssertEqual("NO TARGET", views.Children.Find(r => r.Id == "view/cam/enemy").Blocked, "enemy needs a target");
            TestRunner.AssertEqual("NOTHING IN FLIGHT", views.Children.Find(r => r.Id == "view/cam/weapon").Blocked, "weapon needs a release");
            TestRunner.Assert(!views.Children.Find(r => r.Id == "view/cam/tail").IsBlocked, "the view that is up can be left");
        });

        TestRunner.Run("PAYLOAD declutter: unified DRONES menu, Launch-only Fighter Bay, no Pit rows", () =>
        {
            var w = new MenuWorld
            {
                HasDrones = true,
                DroneNames = new List<string> { "REMORA 1" },
                DroneStates = new List<string> { "AUTO" },
                OwnDrones = true,
                OwnRemora = true,
                HasTacticalDrones = true,
                HasFighterBay = true,
                FighterBaySlots = "FWD READY / AFT READY",
                SkywellCarried = true,
                PitAvailable = true,
                PitStations = new List<WorldPitStation> { new WorldPitStation { Index = 0, Label = "AAM" } },
                CanExfil = true,
            };
            MenuModel model = MenuCatalog.Build(w);
            MenuCategory payload = model.Category("weapons");
            TestRunner.Assert(payload != null, "payload exists");

            MenuRow drones = MenuRow.Find(payload.Rows, "weapons/drones");
            TestRunner.Assert(drones != null && drones.Kind == MenuKind.Submenu, "single DRONES submenu");
            TestRunner.AssertEqual("DRONES", drones.Label, "renamed to DRONES");
            TestRunner.AssertEqual(4, drones.Children.Count, "4 drone commands");
            TestRunner.AssertEqual("weapons/drones/targeted-assault", drones.Children[0].Id, "targeted assault");
            TestRunner.AssertEqual("weapons/drones/dispersed-assault", drones.Children[1].Id, "dispersed assault");
            TestRunner.AssertEqual("weapons/drones/follow", drones.Children[2].Id, "follow");
            TestRunner.AssertEqual("weapons/drones/ramming", drones.Children[3].Id, "ramming");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "view/drone-command") == null, "no duplicate drone submenu");

            TestRunner.Assert(MenuRow.Find(payload.Rows, "weapons/fighters/launch") != null, "launch fighter kept");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "weapons/fighters/launchboth") != null, "scramble both kept");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "weapons/fighters/task") == null, "task removed");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "weapons/fighters/recall") == null, "recall moved to wing");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "weapons/fighters/waveoff") == null, "waveoff removed");

            TestRunner.Assert(MenuRow.Find(payload.Rows, "support/skywell") != null, "skywell kept");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "support/exfil") != null, "exfil kept");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "support/pit/cycle") == null, "pit service removed");
            TestRunner.Assert(MenuRow.Find(payload.Rows, "support/pit/priority") == null, "rearm priority removed");
        });

        TestRunner.Run("SYSTEMS declutter: unified LIGHTS toggle, TERRAIN GRID moved here, no countermeasures", () =>
        {
            var w = new MenuWorld
            {
                HasRadar = true,
                RadarOn = true,
                HasLaser = true,
                HasNvg = true,
                TerrainAvailable = true,
                TerrainGhost = 1,
                HasNav = true,
                NavOn = false,
                HasLandingLight = true,
                LandingLight = 1,
                HasCockpitLights = true,
                CockpitLightMode = 0,
                HasCountermeasures = true,
                HasFlares = true,
                Flares = 32,
                FlaresMax = 64,
                HasChaff = true,
                Chaff = 32,
                ChaffMax = 64,
                Countermeasure = "FLARES",
                NextCountermeasure = "CHAFF",
                HasBayDoors = true,
            };
            MenuModel model = MenuCatalog.Build(w);
            MenuCategory sys = model.Category("defence");
            TestRunner.Assert(sys != null, "systems exists");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "hud/grid") != null, "terrain grid moved to SYSTEMS");

            MenuRow lights = MenuRow.Find(sys.Rows, "defence/lights");
            TestRunner.Assert(lights != null && lights.IsOn, "unified lights toggle is ON when landing light is on");
            TestRunner.AssertEqual("LIGHTS OFF", lights.Label, "shows LIGHTS OFF when lit");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/nav") == null, "nav removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/light") == null, "landing light removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/cockpit-light") == null, "cabin light removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/dark") == null, "go dark removed");

            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/jammer") == null, "dead jammer removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/flares") == null, "flares removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/chaff") == null, "chaff removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/cm") == null, "cm cycle removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "weapons/bay") != null, "bay doors kept");
        });

        TestRunner.Run("WING declutter: no dispatch/rtb/dope/orbit/buddy/spacing, adds RECALL TO BAY", () =>
        {
            var empty = new MenuWorld { Wingmen = 0, WingExtendedAvailable = true };
            MenuCategory wingEmpty = MenuCatalog.Build(empty).Category("wing");
            TestRunner.Assert(!wingEmpty.Available, "0 wingmen with no carrier bay has no dispatch rows");

            var active = new MenuWorld
            {
                Wingmen = 2,
                WingExtendedAvailable = true,
                CanRecallToBay = true,
                FighterBaySlots = "FWD AWAY / AFT READY",
                Shapes = new List<WorldShape>
                {
                    new WorldShape { Name = "ECHELON", Active = true },
                    new WorldShape { Name = "TRAIL", Active = false },
                },
            };
            MenuCategory wing = MenuCatalog.Build(active).Category("wing");
            TestRunner.AssertEqual(8, wing.Rows.Count, "6 element + 1 formation + 1 recall to bay");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/engage") != null, "engage kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/six") != null, "clear six kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/formup") != null, "form up kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/escort") != null, "escort kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/scout") != null, "scout kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/breakoff") != null, "break off kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/shape/next") != null, "formation shape kept");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/recall-bay") != null, "recall to bay added");

            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/buddy") == null, "buddy removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/orbit") == null, "orbit removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/dope") == null, "bogey dope removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/spacing") == null, "spacing removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/rtb") == null, "rtb removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/call") == null, "call wingman removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/rescue") == null, "sar rescue removed");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/skywell") == null, "skywell hidden without a Skywell wingman");
        });

        TestRunner.Run("WING: one contextual SKYWELL row, request or cancel", () =>
        {
            var tender = new MenuWorld { Wingmen = 2, SkywellWingman = true };
            MenuCategory wing = MenuCatalog.Build(tender).Category("wing");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/skywell") != null, "request shown with a Skywell wingman");
            TestRunner.Assert(MenuRow.Find(wing.Rows, "wing/skywell/cancel") == null, "no cancel before a booking");

            var carried = new MenuWorld { Wingmen = 2, SkywellWingman = true, SkywellCarried = true };
            TestRunner.Assert(MenuRow.Find(MenuCatalog.Build(carried).Category("wing").Rows, "wing/skywell") == null,
                "no request while flying a Skywell carrier");

            var booked = new MenuWorld { Wingmen = 2, SkywellWingman = true, SkywellRequested = true };
            MenuCategory bookedWing = MenuCatalog.Build(booked).Category("wing");
            TestRunner.Assert(MenuRow.Find(bookedWing.Rows, "wing/skywell/cancel") != null, "cancel shown while booked");
            TestRunner.Assert(MenuRow.Find(bookedWing.Rows, "wing/skywell") == null, "request replaced by cancel");
        });

        TestRunner.Run("COMMS & RADIO audio submenu streamlined to Play/Stop, Next Station, Chatter On/Off", () =>
        {
            var w = new MenuWorld
            {
                DeckAvailable = true,
                DeckPlaying = false,
                ReceiverAvailable = true,
                ReceiverOn = false,
                Station = "AGRAPOL FM",
                MilitaryChatterAvailable = true,
                MilitaryChatterOn = true,
            };
            MenuCategory comms = MenuCatalog.Build(w).Category("comms");
            MenuRow audio = MenuRow.Find(comms.Rows, "comms/audio");
            TestRunner.Assert(audio != null && audio.Kind == MenuKind.Submenu, "radio submenu exists");
            TestRunner.AssertEqual(3, audio.Children.Count, "exactly 3 radio rows");
            TestRunner.AssertEqual("cockpit/radio", audio.Children[0].Id, "play/stop row");
            TestRunner.AssertEqual("PLAY RADIO", audio.Children[0].Label, "shows PLAY RADIO when stopped");
            TestRunner.AssertEqual("cockpit/seek", audio.Children[1].Id, "next station row");
            TestRunner.AssertEqual("NEXT STATION", audio.Children[1].Label, "labeled NEXT STATION");
            TestRunner.Assert(!audio.Children[1].IsBlocked, "next station works even when stopped");
            TestRunner.AssertEqual("cockpit/chatter", audio.Children[2].Id, "chatter row");
            TestRunner.AssertEqual("CHATTER OFF", audio.Children[2].Label, "chatter toggle shows CHATTER OFF when on");

            w.ReceiverOn = true;
            MenuRow audioPlaying = MenuRow.Find(MenuCatalog.Build(w).Category("comms").Rows, "comms/audio");
            TestRunner.AssertEqual("STOP RADIO", audioPlaying.Children[0].Label, "switches to STOP RADIO when playing");
        });

        TestRunner.Run("FLIGHT removes AUTOPILOT submenu while keeping aircraft controls and emergency rows", () =>
        {
            var w = new MenuWorld
            {
                Airborne = true,
                AutopilotAvailable = true,
                AutopilotEngaged = true,
                Gear = GearPhase.Up,
                HasAutoland = true,
                HasAssist = true,
                Ignition = true,
                CanEject = true,
            };
            MenuCategory flight = MenuCatalog.Build(w).Category("flight");
            TestRunner.Assert(MenuRow.Find(flight.Rows, "flight/ap") == null, "autopilot submenu removed");
            TestRunner.Assert(MenuRow.Find(flight.Rows, "flight/gear") != null, "gear kept");
            TestRunner.Assert(MenuRow.Find(flight.Rows, "flight/autoland") != null, "autoland kept");
            TestRunner.Assert(MenuRow.Find(flight.Rows, "flight/assist") != null, "flight assist kept");
            TestRunner.Assert(MenuRow.Find(flight.Rows, "flight/engine") != null, "engine kept");
            TestRunner.Assert(MenuRow.Find(flight.Rows, "flight/eject") != null, "eject kept");
        });
    }
}
