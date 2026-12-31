using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class RadialMenuDeclutterTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Radial Menu Declutter");

        TestRunner.Run("The dial always has the same eight areas, one for each point of the compass", () =>
        {
            string[] ids = { "weapons", "targets", "sensors", "defence", "wing", "view", "comms", "flight" };
            var busy = new MenuWorld { MissileViewActive = true, Missiles = 2, MissileCurrent = "AGM-48", ExternalMenuSwapped = true };
            foreach (MenuWorld w in new[] { new MenuWorld(), busy })
            {
                MenuModel model = MenuCatalog.Build(w);
                TestRunner.AssertEqual(8, model.Categories.Count, "eight areas");
                for (int i = 0; i < ids.Length; i++)
                {
                    TestRunner.AssertEqual(ids[i], model.Categories[i].Id, $"area {i} id");
                    TestRunner.AssertEqual((i + 1).ToString(), model.Categories[i].Key, $"area {i} key");
                    TestRunner.AssertEqual(45f * i, model.Categories[i].Angle, $"area {i} angle");
                }
            }
            TestRunner.Assert(MenuRow.Find(MenuCatalog.Build(busy).Category("defence").Rows, "mods") != null, "the actions of other mods are kept in SYSTEMS");
        });

        TestRunner.Run("The list of other mods takes new actions while it is open", () =>
        {
            var w = new MenuWorld { ExternalMenuSwapped = true };
            MenuModel open = MenuCatalog.Build(w);
            w.ExternalActions.Add(new WorldExternalAction { Index = 3, Label = "Smoke", State = "" });
            open.Reconcile(MenuCatalog.Build(w));
            TestRunner.AssertEqual(2, MenuRow.Find(open.Category("defence").Rows, "mods").Children.Count, "new action and the way back");
        });

        TestRunner.Run("VIEW holds the missile camera first, the camera presets and the display switches", () =>
        {
            var w = new MenuWorld { CameraViewsReady = true, CameraView = CameraViewKind.Tail, TerrainAvailable = true, KeyHintsAvailable = true };
            MenuCategory view = MenuCatalog.Build(w).Category("view");
            TestRunner.AssertEqual(9, view.Rows.Count, "seven presets, grid and key hints");
            TestRunner.AssertEqual("TAIL", view.Badge, "the wedge names the view that is up");
            TestRunner.AssertEqual("NO TARGET", MenuRow.Find(view.Rows, "view/cam/enemy").Blocked, "enemy needs a target");
            TestRunner.AssertEqual("NOTHING IN FLIGHT", MenuRow.Find(view.Rows, "view/cam/weapon").Blocked, "weapon needs a release");
            TestRunner.Assert(!MenuRow.Find(view.Rows, "view/cam/tail").IsBlocked, "the view that is up can be left");
            w.MissileViewActive = true; w.Missiles = 2; w.MissileCurrent = "AGM-48";
            view = MenuCatalog.Build(w).Category("view");
            TestRunner.AssertEqual("view/mslexit", view.Rows[0].Id, "the way out of the missile camera is first");
            TestRunner.AssertEqual(12, view.Rows.Count, "back, next and previous missile on top");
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

        TestRunner.Run("SENSORS and SYSTEMS: one LIGHTS toggle, countermeasure switch, bay doors with the payload", () =>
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
            MenuCategory sensors = model.Category("sensors");
            foreach (string id in new[] { "defence/radar", "defence/laser", "view/nvg", "view/nvg-gain" })
                TestRunner.Assert(MenuRow.Find(sensors.Rows, id) != null, id + " is a sensor");
            TestRunner.Assert(MenuRow.Find(model.Category("view").Rows, "hud/grid") != null, "terrain grid is a view");

            MenuRow lights = MenuRow.Find(sys.Rows, "defence/lights");
            TestRunner.Assert(lights != null && lights.IsOn, "unified lights toggle is ON when landing light is on");
            TestRunner.Assert(lights.Label == "LIGHTS" && lights.State == "LIGHTS: ON", "names the switch and says that it is on");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/nav") == null, "nav removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/light") == null, "landing light removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/cockpit-light") == null, "cabin light removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/dark") == null, "go dark removed");

            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/jammer") == null, "dead jammer removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/flares") == null, "flares removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/chaff") == null, "chaff removed");
            TestRunner.Assert(MenuRow.Find(sys.Rows, "defence/cm")?.State == "ACTIVE: FLARES", "countermeasure switch names the active one");
            TestRunner.Assert(MenuRow.Find(model.Category("weapons").Rows, "weapons/bay") != null, "bay doors kept");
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

        TestRunner.Run("FLIGHT keeps the flying controls, the engine and EJECT", () =>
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
            TestRunner.AssertEqual("flight/engine", flight.Rows[^2].Id, "engine next to last");
            TestRunner.Assert(flight.Rows[^2].NeedsHold, "no engine stop in the air by one slip");
            TestRunner.AssertEqual("flight/eject", flight.Rows[^1].Id, "eject last");
            w.Ignition = false;
            TestRunner.AssertEqual("ENG OFF", MenuCatalog.Build(w).Category("flight").Badge, "the wedge warns of a stopped engine");
        });

        TestRunner.Run("What the game has on its own keys and weapon wheel: weapon, targets, view and map", () =>
        {
            var w = new MenuWorld { Targets = 2, CameraFollowing = true, CameraName = "OUTSIDE", MapAvailable = true, ActiveStation = 1 };
            w.Stations.Add(new WorldStation { Name = "GUN", Ammo = 500 });
            MenuModel model = MenuCatalog.Build(w);
            TestRunner.Assert(MenuRow.Find(model.Category("weapons").Rows, "weapons/select") == null, "one weapon needs no choice");
            w.Stations.Add(new WorldStation { Name = "AAM", Ammo = 0 });
            model = MenuCatalog.Build(w);
            MenuRow select = MenuRow.Find(model.Category("weapons").Rows, "weapons/select");
            TestRunner.AssertEqual(2, select.Children.Count, "every station");
            TestRunner.Assert(select.Children[1].Selected && !select.Children[0].Selected, "the active one is marked");
            TestRunner.AssertEqual(1, select.Children[1].Index, "a row carries its station");
            TestRunner.AssertEqual("targets/clear", model.Category("targets").Rows[^1].Id, "clear targets");
            MenuCategory view = model.Category("view");
            TestRunner.AssertEqual("view/switch", view.Rows[0].Id, "switch view first");
            TestRunner.AssertEqual("VIEW: OUTSIDE", view.Rows[0].State, "names the view that is up");
            TestRunner.AssertEqual("view/map", view.Rows[1].Id, "map second");
            w.MissileViewActive = true;
            TestRunner.Assert(MenuRow.Find(MenuCatalog.Build(w).Category("view").Rows, "view/switch") == null, "the missile camera has its own way back");
        });

        TestRunner.Run("Even the aircraft with most switches fills no area past what its list shows at once", () =>
        {
            foreach (MenuWorld w in new[]
            {
                new MenuWorld { Airborne = true, Gear = GearPhase.Up, HasAutoland = true, HasAssist = true, HasAoaLimiter = true, Ignition = true, CanEject = true, Rh68Active = true },
                new MenuWorld { Airborne = true, Gear = GearPhase.Up, HasAutoland = true, HasAssist = true, HasAoaLimiter = true, Ignition = true, CanEject = true, Sv78Active = true },
                new MenuWorld { Airborne = true, Gear = GearPhase.Up, HasAutoland = true, HasAssist = true, HasAoaLimiter = true, Ignition = true, CanEject = true, Cb43Active = true },
            })
            {
                MenuModel model = MenuCatalog.Build(w);
                var seen = new HashSet<string>();
                foreach (MenuCategory c in model.Categories)
                {
                    TestRunner.Assert(c.Rows.Count <= MenuLayout.Slots - 1, c.Id + " holds " + c.Rows.Count + " rows");
                    string group = null;
                    var groups = new HashSet<string>();
                    foreach (MenuRow r in c.Rows)
                    {
                        TestRunner.Assert(seen.Add(r.Id), r.Id + " stands twice");
                        if (r.Group != group) TestRunner.Assert(groups.Add(group = r.Group), c.Id + ": the heading " + group + " stands twice");
                    }
                }
            }
        });
    }
}
