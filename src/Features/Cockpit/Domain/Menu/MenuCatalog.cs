using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Cockpit.Domain.Menu;
    internal static class MenuCatalog
    {
        public const int MaxLabel = 22, MaxState = 30;

        public static readonly string[] BoardScopes = { "ON", "OFF" };
        public static readonly string[] Declutters = { "FULL", "COMBAT", "CLEAN" };
        public static readonly string[] Styles = { "DEFAULT", "VANILLA+" };
        public static readonly string[] CockpitLightModes = { "OFF", "AUTO", "ON" };
        public static readonly string[] Ghosts = { "OFF", "FAINT", "CLEAR" };
        public static readonly float[] GhostSteps = { 0f, 0.35f, 0.8f };
        public static readonly string[] SkylarkDrives = { "AUTO", "EV", "HYBRID" }, SkylarkVectors = { "DRONE", "PLANE" };
        public static readonly string[] Sv78Modes = { "AUTO", "HOVER", "TILT", "JET" };
        public static readonly string[] Sv78EmconModes = { "PASSIVE LO", "DRFM CANCEL", "DRFM GHOST" };

        public static int ScopeIndex(BoardScopeMode mode) => mode == BoardScopeMode.Off ? 1 : 0;

        public static BoardScopeMode ScopeAt(int index) => index == 1 ? BoardScopeMode.Off : BoardScopeMode.Auto;

        public static int Nearest(float[] steps, float value)
        {
            int best = 0;
            for (int i = 1; i < steps.Length; i++) if (Math.Abs(steps[i] - value) < Math.Abs(steps[best] - value)) best = i;
            return best;
        }

        private const string D = MenuText.Dot;
        private const string X = MenuText.Times;

        public static MenuModel Build(MenuWorld w, Func<MenuRow, Action> bind = null)
        {
            var b = new Builder(bind);
            var model = new MenuModel { AircraftName = MenuText.Upper(w.Aircraft, MaxLabel) };

            bool hasWar = w.WarAvailable;
            bool hasMods = w.ExternalActions.Count > 0 || w.ExternalMenuSwapped;
            int total = 8 + (hasWar ? 1 : 0) + (hasMods ? 1 : 0);
            int slot = 0;

            model.Categories.Add(Weapons(w, b, AngleAt(slot++, total)));
            model.Categories.Add(Targets(w, b, AngleAt(slot++, total)));
            model.Categories.Add(Defence(w, b, AngleAt(slot++, total)));
            model.Categories.Add(Wing(w, b, AngleAt(slot++, total)));
            model.Categories.Add(OpsRadialPage.Build(w, bind, AngleAt(slot++, total), "5"));
            model.Categories.Add(Comms(w, b, AngleAt(slot++, total)));
            model.Categories.Add(View(w, b, AngleAt(slot++, total)));
            model.Categories.Add(Flight(w, b, AngleAt(slot++, total)));
            if (hasWar) model.Categories.Add(GeneralRadialPage.Build(w, bind, AngleAt(slot++, total), "9"));
            if (hasMods) model.Categories.Add(Mods(w, b, AngleAt(slot++, total), hasWar ? "0" : "9"));

            foreach (MenuCategory c in model.Categories)
                if (c.Rows.Count == 0)
                {
                    c.Available = false;
                    if (c.Reason.Length == 0) c.Reason = "NONE";
                    if (c.EmptyTitle.Length == 0) c.EmptyTitle = c.Reason;
                    if (c.EmptyBody.Length == 0) c.EmptyBody = "NOT AVAILABLE RIGHT NOW";
                    c.Badge = c.Reason; c.BadgeShow = true; c.BadgeAlert = false;
                }
            return model;
        }

        private static float AngleAt(int index, int total)
        {
            if (total == 8) return 22.5f + index * 45f;
            return 22f + index * (360f / total);
        }

        private sealed class Builder
        {
            private readonly Func<MenuRow, Action> bind;
            public Builder(Func<MenuRow, Action> bind) { this.bind = bind; }

            public MenuRow Reg(MenuRow row)
            {
                if (bind != null) row.Run = bind(row);
                return row;
            }
        }

        private static MenuFace F(string label, string state, string desc, string toast = null, MenuTone tone = MenuTone.Normal) =>
            new MenuFace(Cut(label, MaxLabel), Cut(state, MaxState), desc, toast, tone);

        private static string Cut(string text, int max) => MenuText.Upper(text, max);

        private static MenuCategory Cat(string id, string label, float angle, string key, string context) =>
            new MenuCategory(id, label, angle, key, id) { Context = context };

        private static void Badge(MenuCategory c, string text, bool show = false, bool alert = false)
        {
            c.Badge = MenuText.Upper(text, MenuModel.BadgeChars);
            c.BadgeShow = show;
            c.BadgeAlert = alert;
        }

        private static MenuRow In(string group, MenuRow row, string pill = null)
        {
            row.Group = group;
            if (pill != null) row.Pill = pill;
            return row;
        }

        private static int Clamp(int index, string[] values) => Math.Max(0, Math.Min(values.Length - 1, index));

        private static string StationTag(WorldStation s, int room)
        {
            string word = MenuText.FirstWord(s.Name, 64);
            if (word.Length <= room) return word;
            switch (s.Class)
            {
                case StationClass.Gun: return "GUN";
                case StationClass.Bomb: return "BOMB";
                case StationClass.Turret: return "TUR";
                case StationClass.Missile: return "MSL";
                case StationClass.Agm: return "AGM";
                default: return "STA";
            }
        }

        private static MenuCategory Weapons(MenuWorld w, Builder b, float angle)
        {
            var c = Cat("weapons", "PAYLOAD", angle, "1", "PAYLOAD" + D + "STORES & BAYS");
            if (w.DronePiloting)
            {
                MenuRow ret = MenuRow.Action("weapons/drones/return", "drone-pilot", "RETURN TO AIRCRAFT", "REMOTE PILOT",
                    "HAND DRONE BACK TO AUTONOMOUS FLIGHT", "AIRCRAFT CONTROL", MenuTone.Caution);
                ret.CloseOnRun = true;
                ret.Pill = "EXIT";
                c.Rows.Add(b.Reg(In("REMOTE PILOT", ret)));
                if (w.DroneWeapon.Length > 0)
                {
                    MenuRow wpn = MenuRow.Action("weapons/drones/weapon", "station-next", "SWITCH DRONE WEAPON", "ARMED: " + w.DroneWeapon,
                        "SWAP DRONE CANNON AND MISSILES", "DRONE WEAPON SWITCHED");
                    if (!w.DroneCanSwitchWeapon) wpn.Blocked = "ONLY ONE WEAPON FITTED";
                    c.Rows.Add(b.Reg(In("REMOTE PILOT", wpn)));
                }
                if (w.DroneCanTarget)
                    c.Rows.Add(b.Reg(In("REMOTE PILOT", MenuRow.Action("weapons/drones/target", "threat-lock", "NEXT DRONE TARGET",
                        w.DroneTarget.Length > 0 ? "TGT: " + w.DroneTarget : "TGT: AUTO",
                        "STEP TARGETS OFF NOSE THEN AUTO", "DRONE TARGET STEPPED"))));
                c.Rows.Add(b.Reg(In("REMOTE PILOT", MenuRow.Toggle("weapons/drones/view", "external-view", w.DroneChase,
                    F("DRONE CHASE VIEW", "VIEW: NOSE CAMERA", "FLY FROM BEHIND THE DRONE", "CHASE VIEW"),
                    F("DRONE NOSE VIEW", "VIEW: CHASE", "BACK TO THE NOSE CAMERA", "NOSE VIEW"), checkbox: false))));
                Badge(c, "DRONE", show: true, alert: true);
                return c;
            }

            bool hasCargo = false;
            foreach (WorldStation station in w.Stations) if (station.Cargo != CargoKind.None) hasCargo = true;
            bool showDropZone = hasCargo && w.CargoZoneAvailable && w.CargoZoneCapable;

            if (w.HasDrones && w.DroneNames.Count > 0)
                c.Rows.Add(In("DRONES", BuildDronesSubmenu(w, b)));
            if (w.HasTacticalDrones)
                c.Rows.Add(In("DRONES", DroneCommand(w, b)));

            if (w.HasFighterBay)
            {
                MenuRow launch = MenuRow.Action("weapons/fighters/launch", "fighter-launch", "LAUNCH FIGHTER", w.FighterBaySlots,
                    "LOWER NEXT SERVICED FIGHTER", "LAUNCH REQUESTED");
                launch.Blocked = w.LaunchFighterBlocked;
                c.Rows.Add(b.Reg(In("FIGHTER BAY", launch)));

                MenuRow launchBoth = MenuRow.Action("weapons/fighters/launchboth", "fighter-launch", "SCRAMBLE BOTH", w.FighterBaySlots,
                    "LAUNCH BOTH FIGHTERS IN SEQUENCE", "SCRAMBLE REQUESTED");
                launchBoth.Blocked = w.LaunchBothBlocked;
                c.Rows.Add(b.Reg(In("FIGHTER BAY", launchBoth, "X2")));

                MenuRow task = MenuRow.Action("weapons/fighters/task", "engage", "TASK TO TARGETS", w.FighterBaySlots,
                    "SEND HOSTILE TARGETS TO AIRBORNE FIGHTERS", "FIGHTERS TASKED");
                task.Blocked = w.TaskFightersBlocked;
                c.Rows.Add(b.Reg(In("FIGHTER BAY", task)));

                MenuRow recall = MenuRow.Action("weapons/fighters/recall", "fighter-recall", "RECALL FIGHTERS", w.FighterBaySlots,
                    "CALL FIGHTERS TO APPROACH GATE", "RECOVERY REQUESTED");
                recall.Blocked = w.RecallFightersBlocked;
                c.Rows.Add(b.Reg(In("FIGHTER BAY", recall)));

                MenuRow waveOff = MenuRow.Action("weapons/fighters/waveoff", "mark-clear", "WAVE OFF APPROACH", w.FighterBaySlots,
                    "CLEAR APPROACHING FIGHTERS FROM BAY", "WAVE OFF REQUESTED");
                waveOff.Blocked = w.WaveOffBlocked;
                c.Rows.Add(b.Reg(In("FIGHTER BAY", waveOff)));
            }

            if (w.HasGrozaControl && (w.GrozaHasCargo || w.GrozaRampHeld || w.GrozaCargoQueued > 0))
            {
                c.Rows.Add(b.Reg(In("CARGO HOLD", MenuRow.Toggle("weapons/groza/ramphold", "bay-doors", w.GrozaRampHeld,
                    F("HOLD CARGO RAMP", "RAMP: AUTO", "OPEN AND HOLD AFT RAMP FOR FAST DROPS", "CARGO RAMP OPEN"),
                    F("CLOSE CARGO RAMP", "RAMP: HELD OPEN", "RETURN AFT RAMP TO AUTO OPERATION", "CARGO RAMP AUTO", MenuTone.Active), checkbox: false),
                    w.GrozaRampHeld ? "OPEN" : "AUTO")));

                MenuRow dropAll = MenuRow.Toggle("weapons/groza/dropall", "drop-zone", w.GrozaCargoQueued > 0,
                    F("DROP ALL CARGO", "LOADS READY: " + w.GrozaCargoRemaining, "SEQUENTIALLY RELEASE EVERY CARGO LOAD", "CARGO DROP QUEUED"),
                    F("CANCEL DROP QUEUE", "QUEUED: " + w.GrozaCargoQueued, "STOP SEQUENTIAL CARGO RELEASE", "DROP QUEUE CANCELLED", MenuTone.Caution), checkbox: false);
                if (w.GrozaCargoRemaining <= 0 && w.GrozaCargoQueued <= 0) dropAll.Blocked = "CARGO HOLD EMPTY";
                c.Rows.Add(b.Reg(In("CARGO HOLD", dropAll, w.GrozaCargoQueued > 0 ? "Q" + w.GrozaCargoQueued : X + w.GrozaCargoRemaining)));
            }

            if (showDropZone)
            {
                MenuRow set = MenuRow.Action("weapons/cargo/setzone", "drop-zone", "SET DZ AT TARGET",
                    w.CargoFixAvailable ? "FIX: " + Cut(w.CargoFixName, 25) : "FIX: NO GROUND TARGET",
                    "AIM FUTURE DROPS AT GROUND FIX", "DROP ZONE SET");
                if (!w.CargoFixAvailable) set.Blocked = "DESIGNATE A GROUND TARGET";
                c.Rows.Add(b.Reg(In("DROP ZONE", set)));

                if (w.CargoZoneSet)
                    c.Rows.Add(b.Reg(In("DROP ZONE", MenuRow.Action("weapons/cargo/clearzone", "mark-clear", "CLEAR DROP ZONE",
                        "DZ: " + Cut(w.CargoZoneLeg, 26), "FUTURE DROPS FOLLOW DESIGNATION", "DROP ZONE CLEARED"))));

                if (w.MapAvailable)
                {
                    MenuRow dzMap = MenuRow.Action("weapons/cargo/map", "map", "DROP ZONE MAP",
                        w.CargoZoneSet ? "DZ: " + Cut(w.CargoZoneLeg, 26) : "MAP TOOLS" + D + "LANDING ZONE",
                        "OPEN MAP TOOLS TO PLACE DZ", "MAP OPEN");
                    dzMap.CloseOnRun = true;
                    c.Rows.Add(b.Reg(In("DROP ZONE", dzMap)));
                }
            }

            if (w.HasSlingload)
                c.Rows.Add(b.Reg(In("SLINGLOAD", MenuRow.Toggle("weapons/slingload", "exfil", w.SlingloadDeployed,
                    F("DEPLOY WINCH", "WINCH: RETRACTED", "LOWER SLINGLOAD HOOK", "WINCH DEPLOYED"),
                    F("CYCLE WINCH", "WINCH: " + Cut(w.SlingloadState, 20), "RELEASE OR RETRACT HOOK", "WINCH CYCLED", MenuTone.Active), checkbox: false),
                    w.SlingloadDeployed ? "OUT" : "IN")));

            if (w.SkywellCarried)
                c.Rows.Add(b.Reg(In("SKYWELL & EXFIL", MenuRow.Toggle("support/skywell", "skywell", w.SkywellDeployed,
                    F("DEPLOY SKYWELL", Cut(w.SkywellStock, MaxState), "OPEN REFUEL AND REARM KIT", "SKYWELL DEPLOYED"),
                    F("STOW SKYWELL", Cut(w.SkywellStock, MaxState), "CLOSE REFUEL AND REARM KIT", "SKYWELL STOWED", MenuTone.Active), checkbox: false),
                    w.SkywellDeployed ? "OPEN" : "STOWED")));
            if (w.PitAvailable && !w.SkywellRequested)
            {
                string[] modes = { "BOTH", "FUEL", "MUNITIONS" };
                int mode = w.PitMode <= 2 ? w.PitMode : 0;
                MenuRow pit = MenuRow.Cycle("support/pit/cycle", "skywell", "PIT SERVICE:", "ORDER: ", modes, mode, "PIT ORDER: ");
                pit.Group = "SKYWELL & EXFIL";
                pit.Pill = modes[mode];
                c.Rows.Add(b.Reg(pit));
            }
            if (w.PitAvailable && (w.SkywellRequested || w.PitMode != 1) && w.PitStations.Count > 0)
            {
                var options = new List<MenuRow>();
                string first = "AUTO";
                options.Add(b.Reg(MenuRow.Action("support/pit/auto", "skywell", "AUTO PRIORITY", "LOWEST STOCK FIRST",
                    "LET SKYWELL CHOOSE THE ORDER", "AUTO PRIORITY")));
                foreach (WorldPitStation station in w.PitStations)
                {
                    string label = Cut("STA " + (station.Index + 1) + D + station.Label, MaxLabel);
                    if (station.First) first = label;
                    MenuRow pick = MenuRow.Action("support/pit/first/" + station.Index, "skywell", label, station.State,
                        "PRIORITISE THE NEXT HANDOFF", "FIRST " + label);
                    pick.Index = station.Index;
                    options.Add(b.Reg(pick));
                }
                c.Rows.Add(In("SKYWELL & EXFIL", MenuRow.Submenu("support/pit/priority", "skywell", "REARM PRIORITY",
                    first, "PICK THE FIRST STATION TO REFILL", "SKYWELL", "PRIORITY", options)));
            }
            if (w.CanExfil)
                c.Rows.Add(b.Reg(In("SKYWELL & EXFIL", MenuRow.Action("support/exfil", "exfil", "REQUEST SQUAD EXFIL", "SQUAD: IN ROPE RANGE",
                    "LIFT THE SQUAD OUT ON ROPES", "EXFIL REQUESTED", MenuTone.Caution), "READY")));

            if (w.HasJettisonStores)
            {
                MenuRow jett = MenuRow.Danger("weapons/jettison", "bomb", "warning", "JETTISON STORES",
                    w.JettisonStoreCount + " EXT PYLONS", "DROP ALL EXTERNAL PYLON STORES", "HOLD OR CLICK AGAIN", "STORES JETTISONED");
                jett.Pinned = true;
                jett.CloseOnRun = true;
                jett.Pill = "DROP";
                if (!w.JettisonHostAllowed) jett.Blocked = "HOST ONLY";
                else if (!w.Airborne) jett.Blocked = "ON GROUND";
                c.Rows.Add(b.Reg(In("EMERGENCY", jett)));
            }

            if (c.Rows.Count == 0)
            {
                c.Reason = "STD LOAD";
                c.EmptyTitle = "STANDARD PAYLOAD";
                c.EmptyBody = "USE WEAPON WHEEL TO SELECT STATIONS";
            }
            else if (w.Stations.Count > 0)
            {
                int active = Math.Max(0, Math.Min(w.Stations.Count - 1, w.ActiveStation));
                WorldStation now = w.Stations[active];
                string tail = X + MenuText.Ammo(now.Ammo);
                Badge(c, StationTag(now, MenuModel.BadgeChars - 1 - tail.Length) + " " + tail, show: now.Ammo <= 0, alert: now.Ammo <= 0);
            }
            return c;
        }

        private static MenuRow TargetCycleToggle(string id, string group, bool on) =>
            In(group, MenuRow.Toggle(id, "track-next", on,
                F("CYCLE ON FIRE", "AUTO-CYCLE: OFF", "ROTATE SELECTED TARGETS AFTER FIRING", "CYCLE ON FIRE: ON"),
                F("CYCLE ON FIRE", "AUTO-CYCLE: ON", "ROTATES SELECTED TARGETS AFTER EACH SHOT", "CYCLE ON FIRE: OFF", MenuTone.Active)),
                on ? "ON" : "OFF");

        private static MenuCategory Targets(MenuWorld w, Builder b, float angle)
        {
            string selected = "SELECTED: " + w.Targets;
            var c = Cat("targets", "TARGETS", angle, "2", "TEMPLATES" + D + selected);
            c.Reason = "NO PRESETS";
            c.EmptyTitle = w.HudReady ? "NO TARGET TEMPLATES" : "HUD OFFLINE";
            c.EmptyBody = w.HudReady ? "NO FILTER TEMPLATES REGISTERED" : "TARGETING UNAVAILABLE WITHOUT HUD";
            if (!w.HudReady) return c;

            for (int i = 0; i < w.Filters.Count; i++)
            {
                WorldFilter f = w.Filters[i];
                string name = MenuText.Upper(f.Name, 16);
                string slot = "TEMPLATE " + (f.Slot > 0 ? f.Slot : i + 1);
                MenuRow pick = MenuRow.Pick("targets/filters/" + MenuText.Slug(f.Name), "target-filter", name, slot, "ACTIVE" + D + slot, f.Active,
                    "APPLY THIS TARGET FILTER TEMPLATE", "FILTER: " + name);
                pick.Index = i;
                pick.Group = "TEMPLATES";
                pick.Pill = f.Active ? "ACTIVE" : "T" + (f.Slot > 0 ? f.Slot : i + 1);
                if (!f.Allowed) pick.Blocked = "NOT READY";
                c.Rows.Add(b.Reg(pick));
            }

            if (w.Inbound > 0) Badge(c, w.Inbound + " INB", show: true, alert: true);
            else Badge(c, w.Targets > 0 ? w.Targets + " SEL" : "FILTER", show: w.Targets > 0);
            return c;
        }

        private static MenuCategory Defence(MenuWorld w, Builder b, float angle)
        {
            var c = Cat("defence", "SYSTEMS", angle, "3", "SENSORS" + D + "LIGHTS & CM");
            c.Reason = "NO SYSTEMS"; c.EmptyTitle = "NO SYSTEMS"; c.EmptyBody = "NO SENSORS LIGHTS OR COUNTERMEASURES";

            string senGrp = "SENSORS";
            if (w.HasRadar)
                c.Rows.Add(b.Reg(In(senGrp, MenuRow.Toggle("defence/radar", "radar", w.RadarOn,
                    F("RADIATE RADAR", "RADAR: SILENT", "EMIT RADAR TO TRACK TARGETS", "RADAR EMITTING"),
                    F("RADAR SILENT", "RADAR: EMITTING", "STOP EMITTING FOR STEALTH", "RADAR SILENT"), checkbox: false),
                    w.RadarOn ? "ON" : "SILENT")));
            if (w.HasLaser)
                c.Rows.Add(b.Reg(In(senGrp, MenuRow.Toggle("defence/laser", "threat-lock", w.LaserArmed,
                    F("ARM LASER", "LASER: INHIBITED", "ENABLE LASER TARGET DESIGNATION", "LASER ARMED"),
                    F("INHIBIT LASER", "LASER: ARMED", "CEASE LASER DESIGNATION", "LASER INHIBITED", MenuTone.Active), checkbox: false),
                    w.LaserArmed ? "ARMED" : "SAFE")));
            if (w.HasNvg)
            {
                c.Rows.Add(b.Reg(In(senGrp, MenuRow.Toggle("view/nvg", "night-vision", w.NvgOn,
                    F("NIGHT VISION", "NVG: OFF", "AMPLIFY LOW-LIGHT IMAGERY", "NIGHT VISION ON"),
                    F("NIGHT VISION OFF", "NVG: ON", "RETURN TO NORMAL VISION", "NIGHT VISION OFF")),
                    w.NvgOn ? "ON" : "OFF")));
                string[] gains = { "AUTO", "LOW", "MED", "HIGH" };
                int g = Clamp(w.NvgGain, gains);
                MenuRow gain = MenuRow.Cycle("view/nvg-gain", "nvg-gain", "NVG GAIN", "GAIN: ", gains, g, "NVG GAIN: ");
                gain.Group = senGrp;
                if (!w.NvgOn) gain.Blocked = "NIGHT VISION OFF";
                else if (!w.HasNvgGain) gain.Blocked = "GAME CONTROLS GAIN";
                else gain.Pill = gains[g];
                c.Rows.Add(b.Reg(gain));
            }

            string lightGrp = "LIGHTS & EMCON";
            bool hasLights = w.HasNav || w.HasLandingLight || w.HasCockpitLights;
            if (w.HasNav)
                c.Rows.Add(b.Reg(In(lightGrp, MenuRow.Toggle("defence/nav", "nav-lights", w.NavOn,
                    F("NAV LIGHTS ON", "NAV LIGHTS: OFF", "TURN POSITION LIGHTS ON", "NAV LIGHTS ON"),
                    F("NAV LIGHTS OFF", "NAV LIGHTS: ON", "EXTINGUISH POSITION LIGHTS", "NAV LIGHTS OFF")),
                    w.NavOn ? "ON" : "OFF")));
            if (w.HasLandingLight)
            {
                string[] modes = { "OFF", "ON", "AUTO" };
                int mode = Math.Clamp(w.LandingLight, 0, 2);
                MenuRow light = MenuRow.Cycle("defence/light", "landing-light", "LANDING LIGHT", "LANDING LIGHT: ", modes, mode, "LANDING LIGHT: ");
                light.Group = lightGrp;
                light.Pill = modes[mode];
                c.Rows.Add(b.Reg(light));
            }
            if (w.HasCockpitLights)
            {
                int cl = Clamp(w.CockpitLightMode, CockpitLightModes);
                MenuRow cabin = MenuRow.Cycle("defence/cockpit-light", "landing-light", "CABIN LIGHT", "CABIN: ", CockpitLightModes, cl, "CABIN LIGHT: ");
                cabin.Group = lightGrp;
                cabin.Pill = CockpitLightModes[cl];
                c.Rows.Add(b.Reg(cabin));
            }
            if (w.HasRadar || hasLights || w.HasLaser)
            {
                var lit = new List<string>(4);
                if (w.HasRadar && w.RadarOn) lit.Add("RADAR");
                if (w.HasLaser && w.LaserArmed) lit.Add("LASER");
                if (w.HasNav && w.NavOn) lit.Add("NAV");
                if (w.HasLandingLight && w.LandingLight != 0) lit.Add("LDG");
                if (w.HasCockpitLights && w.CockpitLightMode != 0) lit.Add("CABIN");
                MenuRow dark = MenuRow.Action("defence/dark", "dark", "GO DARK",
                    lit.Count > 0 ? "LIT: " + string.Join(" + ", lit) : "ALL EMITTERS OFF",
                    "CUT RADAR LASER AND LIGHTS AT ONCE", "GONE DARK");
                if (lit.Count == 0) dark.Blocked = "ALREADY DARK";
                c.Rows.Add(b.Reg(In(lightGrp, dark)));
            }

            string cmGrp = "DEFENCE";
            if (w.HasJammer)
                c.Rows.Add(b.Reg(In(cmGrp, MenuRow.Toggle("defence/jammer", "radar", w.JammerActive,
                    F("JAMMER ON", "ECM POD: STANDBY", "ENERGIZE CONTINUOUS RADAR JAMMING", "JAMMER ACTIVE"),
                    F("JAMMER OFF", "ECM POD: JAMMING", "STOP CONTINUOUS JAMMING", "JAMMER STANDBY", MenuTone.Active), checkbox: false),
                    w.JammerActive ? "ON" : "STBY")));
            if (w.HasCountermeasures && w.HasFlares)
            {
                string state = w.FlaresMax > 0 ? "FLARES: " + w.Flares + " / " + w.FlaresMax : "FLARES: " + w.Flares;
                MenuRow flares = MenuRow.Action("defence/flares", "flare", "POP FLARES", state, "DROP FLARES TO BREAK IR LOCKS", "FLARES AWAY");
                if (!w.Airborne) flares.Blocked = "ON GROUND";
                else if (w.Flares <= 0) flares.Blocked = "FLARES: EMPTY";
                c.Rows.Add(b.Reg(In(cmGrp, flares, X + w.Flares)));
            }
            if (w.HasChaff)
            {
                MenuRow chaff = MenuRow.Action("defence/chaff", "chaff", "POP CHAFF", "CHAFF: " + w.Chaff + " / " + w.ChaffMax,
                    "DROP CHAFF TO BREAK RADAR LOCKS", "CHAFF AWAY");
                if (!w.Airborne) chaff.Blocked = "ON GROUND";
                else if (w.Chaff <= 0) chaff.Blocked = "CHAFF: EMPTY";
                c.Rows.Add(b.Reg(In(cmGrp, chaff, X + w.Chaff)));
            }
            if (w.HasCountermeasures && w.Countermeasure.Length > 0 && w.NextCountermeasure.Length > 0)
            {
                MenuRow cycleCm = MenuRow.Cycle("defence/cm", "countermeasure-cycle", "SWITCH TO", "ACTIVE: ",
                    new[] { Cut(w.Countermeasure, 12), Cut(w.NextCountermeasure, 12) }, 0, "COUNTERMEASURE: ");
                cycleCm.Group = cmGrp;
                c.Rows.Add(b.Reg(cycleCm));
            }

            if (w.HasBayDoors)
                c.Rows.Add(b.Reg(In("WEAPONS", MenuRow.Toggle("weapons/bay", "bay-doors", w.BayDoorsOpen,
                    F("OPEN BAY DOORS", "BAY DOORS: AUTO", "HOLD WEAPON BAY DOORS OPEN", "BAY DOORS OPEN"),
                    F("CLOSE BAY DOORS", "BAY DOORS: HELD OPEN", "LET BAY WORK AUTOMATICALLY", "BAY DOORS CLOSING", MenuTone.Active), checkbox: false),
                    w.BayDoorsOpen ? "OPEN" : "AUTO")));
            if (w.HasMultipleGuns)
                c.Rows.Add(b.Reg(In("WEAPONS", MenuRow.Toggle("weapons/link", "link-guns", w.GunsLinked,
                    F("LINK GUNS", "GUNS: SEPARATE", "FIRE ALL GUNS TOGETHER", "GUNS LINKED"),
                    F("UNLINK GUNS", "GUNS: LINKED", "FIRE ACTIVE GUN ONLY", "GUNS UNLINKED")), w.GunsLinked ? "LINKED" : "SOLO")));
            if (w.HasTurrets)
                c.Rows.Add(b.Reg(In("WEAPONS", MenuRow.Toggle("weapons/turret", "turret-auto", w.TurretAuto,
                    F("TURRET AUTO", "TURRET: MANUAL", "AIM TURRETS AT SELECTED TARGETS", "TURRET AUTO ON"),
                    F("TURRET MANUAL", "TURRET: AUTO", "AIM THE TURRET YOURSELF", "TURRET AUTO OFF")), w.TurretAuto ? "AUTO" : "MAN")));
            if (w.HasGrozaControl)
            {
                string[] roeModes = { "ALL THREATS", "SELECTED ONLY", "HOLD FIRE" };
                string[] roePills = { "ALL", "SEL", "HOLD" };
                int roe = Math.Clamp(w.GrozaFireMode, 0, 2);
                MenuRow roeRow = MenuRow.Cycle("weapons/groza/firemode", "turret-auto", "AUTO-AIM", "ROE: ", roeModes, roe, "AUTO-AIM ROE: ");
                roeRow.Group = "WEAPONS";
                roeRow.Pill = roePills[roe];
                c.Rows.Add(b.Reg(roeRow));
                if (w.HasTargetCycle)
                    c.Rows.Add(b.Reg(TargetCycleToggle("weapons/groza/cyclefire", "WEAPONS", w.TargetCycleOn)));
                if (w.GrozaHasTrident)
                {
                    string[] railModes = { "AUTO", "DEPLOY", "STOW" };
                    string[] railPills = { "AUTO", "DEP", "STOW" };
                    int rail = Math.Clamp(w.GrozaRailMode, 0, 2);
                    string statePrefix = w.GrozaRailState.Length > 0 ? w.GrozaRailState + D : "TRIDENT: ";
                    MenuRow railRow = MenuRow.Cycle("weapons/groza/railmode", "gun", "TRIDENT:", statePrefix, railModes, rail, "TRIDENT: ");
                    railRow.Group = "WEAPONS";
                    railRow.Pill = railPills[rail];
                    c.Rows.Add(b.Reg(railRow));
                }
            }

            if (w.HasFlares && w.Airborne && w.Flares <= 0) Badge(c, "FLR 0", show: true, alert: true);
            else if (w.HasChaff && w.Airborne && w.Chaff <= 0) Badge(c, "CHF 0", show: true, alert: true);
            else if (w.CountermeasureIndex > 0 && w.Countermeasure.Length > 0) Badge(c, w.Countermeasure.Substring(w.Countermeasure.LastIndexOf(' ') + 1), show: true);
            else if (w.HasRadar && !w.RadarOn) Badge(c, "SILENT", show: true);
            else if (w.HasFlares && w.FlaresMax > 0) Badge(c, "FLR " + w.Flares);
            else Badge(c, w.HasCountermeasures ? "READY" : "");
            return c;
        }

        private static MenuCategory Wing(MenuWorld w, Builder b, float angle)
        {
            var c = Cat("wing", "WING", angle, "4", "WING" + D + MenuText.Plural(w.Wingmen, "SHIP", "SHIPS"));
            c.Reason = "NO WING"; c.EmptyTitle = "NO WINGMEN"; c.EmptyBody = "WING DISPATCH IS UNAVAILABLE RIGHT NOW";
            if (w.Wingmen <= 0 && !w.WingExtendedAvailable) return c;

            if (w.Wingmen <= 0)
            {
                string from = w.WingLaunchField.Length > 0 ? "BASE: " + Cut(w.WingLaunchField, 24) : "NEAREST AIRBASE";
                MenuRow call = MenuRow.Action("wing/call", "fighter-launch", "CALL WINGMAN", from, "LAUNCH AI WINGMAN TO JOIN YOU", "WINGMAN CALLED");
                if (!w.CanCallWingman) call.Blocked = "UNAVAILABLE";
                c.Rows.Add(b.Reg(In("DISPATCH", call)));

                MenuRow parked = MenuRow.Action("wing/parked", "fighter-launch", "LAUNCH PARKED", w.HasParkedWing ? "SCRAMBLE PARKED WING" : "NO PARKED WING",
                    "ORDER PARKED WINGMEN TO TAKE OFF", "LAUNCHING PARKED");
                if (!w.HasParkedWing) parked.Blocked = "NO PARKED WING";
                c.Rows.Add(b.Reg(In("DISPATCH", parked)));

                c.Rows.Add(b.Reg(In("DISPATCH", MenuRow.Action("wing/field", "map", "NEXT LAUNCH BASE", from, "CYCLE WINGMAN LAUNCH AIRBASE", "BASE CYCLED"))));
                Badge(c, "0 SHIP", show: true);
                return c;
            }

            string to = "TO: WING" + D + MenuText.Plural(w.Wingmen, "SHIP", "SHIPS");
            string elemGrp = "ELEMENT";
            c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/engage", "engage", "ENGAGE TARGETS", w.Targets > 0 ? to + D + w.Targets + " TGT" : to, "WING ATTACKS YOUR TARGETS", "ORDER: ENGAGE"))));
            if (w.WingExtendedAvailable && w.HasSecondElement)
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/buddy", "engage", "BUDDY ATTACK", "SECOND ELEMENT", "TASK SECOND ELEMENT TO ENGAGE", "ORDER: BUDDY ATTACK"))));
            c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/six", "clear-six", "CLEAR MY SIX", "TO: WINGMAN", "CHASE BOGEYS OFF YOUR TAIL", "ORDER: CLEAR SIX"))));
            c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/formup", "form-up", "FORM UP ON ME", to, "WINGMEN JOIN FORMATION", "ORDER: FORM UP"))));
            c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/escort", "escort", "ESCORT ME", to, "WING GUARDS YOU ON STRIKE", "ORDER: ESCORT"))));
            if (w.WingExtendedAvailable)
            {
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/scout", "radar", "SCOUT AHEAD", to, "SEND WINGMAN AHEAD TO RECON", "ORDER: SCOUT"))));
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/orbit", "scope", "ORBIT HERE", to, "HOLD WING ON STATION HERE", "ORDER: ORBIT"))));
            }
            c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/breakoff", "break-off", "BREAK OFF ATTACK", to, "WING DISENGAGES AND REJOINS", "ORDER: BREAK OFF"))));
            c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/dope", "bogey-dope", "ASK BOGEY DOPE", "ANSWERS: WINGMAN", "CALL BRA TO NEAREST AIR THREAT", "ASKED: BOGEY DOPE"))));

            if (w.Shapes.Count > 1)
            {
                var names = new string[w.Shapes.Count];
                int active = 0;
                for (int i = 0; i < w.Shapes.Count; i++)
                {
                    WorldShape s = w.Shapes[i];
                    int paren = s.Name.EndsWith(')') ? s.Name.IndexOf(" (", StringComparison.Ordinal) : -1;
                    string clean = paren > 0 ? s.Name.Substring(0, paren) : s.Name;
                    names[i] = Cut(clean, 14);
                    if (s.Active) active = i;
                }
                MenuRow shape = MenuRow.Cycle("wing/shape/next", "shape", "FORMATION:", "ACTIVE: ", names, active, "FORMATION: ");
                shape.Group = "FORMATION";
                shape.Pill = ShortShape(names[active]);
                c.Rows.Add(b.Reg(shape));
            }
            if (w.WingExtendedAvailable && w.WingSpacing.Length > 0)
                c.Rows.Add(b.Reg(In("FORMATION", MenuRow.Action("wing/spacing", "shape", "CYCLE SPACING",
                    "SPACING: " + Cut(w.WingSpacing, 18), "CHANGE WINGMAN SPREAD DISTANCE", "SPACING CYCLED"))));

            if (w.SkywellRequested)
                c.Rows.Add(b.Reg(In("LOGISTICS", MenuRow.Action("wing/skywell/cancel", "skywell", "CANCEL SKYWELL", "REARM REQUEST ACTIVE",
                    "RELEASE THE TENDER AND REJOIN", "SKYWELL CANCELLED", MenuTone.Caution))));
            else if (w.SkywellWingman && !w.SkywellCarried)
                c.Rows.Add(b.Reg(In("LOGISTICS", MenuRow.Action("wing/skywell", "skywell", "REQUEST SKYWELL", "AMMO AND WEAPONS",
                    "HOLD COURSE WHILE A WINGMAN JOINS", "SKYWELL REQUEST SENT"))));
            if (w.WingExtendedAvailable)
            {
                MenuRow call = MenuRow.Action("wing/call", "fighter-launch", "CALL WINGMAN",
                    w.WingLaunchField.Length > 0 ? Cut(w.WingLaunchField, 24) : "REINFORCE ELEMENT", "CALL ANOTHER AI WINGMAN", "WINGMAN CALLED");
                if (!w.CanCallWingman) call.Blocked = "UNAVAILABLE";
                c.Rows.Add(b.Reg(In("LOGISTICS", call)));
                if (w.WingRescueAvailable)
                    c.Rows.Add(b.Reg(In("LOGISTICS", MenuRow.Action("wing/rescue", "exfil", "SAR RESCUE", "DOWNED PILOT IN AREA",
                        "TASK RESCUE PICKUP FOR DOWNED CREW", "RESCUE ORDERED"))));
            }
            c.Rows.Add(b.Reg(In("LOGISTICS", MenuRow.Action("wing/rtb", "rtb", "ORDER WING RTB", to, "WING RETURNS TO BASE", "ORDER: RTB"))));

            Badge(c, w.Shape.Length > 0 ? ShortShape(w.Shape) : "WING " + w.Wingmen);
            return c;
        }

        internal static string ShortShape(string name)
        {
            string text = MenuText.Upper(name, 64);
            int paren = text.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0) text = text.Substring(0, paren);
            string[] words = text.Replace(" FOUR", " 4").Split(' ');
            while (string.Join(" ", words).Length > MenuModel.BadgeChars)
            {
                int longest = 0;
                for (int i = 0; i < words.Length; i++) if (words[i].Length >= words[longest].Length) longest = i;
                int over = string.Join(" ", words).Length - MenuModel.BadgeChars;
                if (words[longest].Length <= 3) break;
                words[longest] = words[longest].Substring(0, Math.Max(3, words[longest].Length - over));
            }
            return string.Join(" ", words);
        }

        private static MenuRow BuildDronesSubmenu(MenuWorld w, Builder b)
        {
            int n = w.DroneNames.Count;
            int linked = w.DroneLinked >= 0 && w.DroneLinked < n ? w.DroneLinked : 0;
            string name = w.DroneNames[linked];
            var rows = new List<MenuRow>(6);

            MenuRow pilot = MenuRow.Action("weapons/drones/pilot", "drone-pilot", "PILOT " + Cut(name, 16),
                linked < w.DroneStates.Count ? Cut(w.DroneStates[linked], MaxState) : "LINKED",
                "FLY LINKED DRONE DIRECTLY", "PILOTING " + Cut(name, 13));
            pilot.CloseOnRun = true;
            if (!w.DroneCanPilot) pilot.Blocked = w.DronePilotBlock.Length > 0 ? w.DronePilotBlock : "LINK UNAVAILABLE";
            rows.Add(b.Reg(pilot));

            if (n > 1)
            {
                var droneLabels = new string[n];
                for (int i = 0; i < n; i++) droneLabels[i] = Cut(w.DroneNames[i], 14);
                MenuRow link = MenuRow.Cycle("weapons/drones/link/next", "drone-pilot", "LINK DRONE:", "LINKED: ",
                    droneLabels, linked, "LINK: ");
                rows.Add(b.Reg(link));
            }

            if (w.OwnDrones || w.DronesStriking)
            {
                MenuRow attack = MenuRow.Toggle("weapons/drones/attack", "drone-strike", w.DronesStriking,
                    F("DRONES ATTACK", "DRONES ESCORTING", "SEND DRONES TO SELECTED TARGET", "DRONES ATTACKING"),
                    F("CALL OFF ATTACK", "DRONES ATTACKING", "RETURN DRONES TO ESCORT", "DRONES ESCORTING", MenuTone.Caution), checkbox: false);
                attack.IconOn = "drone-screen";
                attack.Pill = w.DronesStriking ? "STRIKE" : "ESCORT";
                if (!w.DronesStriking && !w.DronesCanStrike) attack.Blocked = "NO TARGET SELECTED";
                rows.Add(b.Reg(attack));
            }

            MenuRow feed = MenuRow.Toggle("weapons/drones/feed", "external-view", w.DroneFeed,
                F("SHOW DRONE FEED", "HUD FEED: OFF", "SHOW LINKED DRONE CAMERA ON HUD", "DRONE FEED ON"),
                F("HIDE DRONE FEED", "HUD FEED: ON", "HIDE DRONE CAMERA CARD", "DRONE FEED OFF"));
            feed.Pill = w.DroneFeed ? "ON" : "OFF";
            rows.Add(b.Reg(feed));

            if (w.DroneRamMode || w.OwnRemora)
            {
                MenuRow ram = MenuRow.Toggle("weapons/drones/ram", "drone-strike", w.DroneRamMode,
                    F("REMORA RAM MODE", "REMORAS: MISSILES", "RAM TARGETS TO SAVE MISSILES", "REMORAS RAMMING"),
                    F("REMORA MSL MODE", "REMORAS: RAMMING", "FIRE AAMS FIRST", "REMORAS ON MISSILES", MenuTone.Caution), checkbox: false);
                ram.Pill = w.DroneRamMode ? "RAM" : "MSL";
                rows.Add(b.Reg(ram));
            }

            MenuRow panel = MenuRow.Action("weapons/drones/map", "map", "DRONES PANEL", MenuText.Plural(n, "DRONE", "DRONES"),
                "OPEN DRONES MANAGEMENT ON MAP", "DRONES");
            panel.CloseOnRun = true;
            rows.Add(b.Reg(panel));

            MenuRow sub = MenuRow.Submenu("weapons/drones", "drone-pilot", "DRONES", MenuText.Plural(n, "DRONE", "DRONES"),
                "PILOT, LINK OR TASK WING DRONES", "DRONES", "DRONES", rows);
            sub.Pill = n.ToString();
            return sub;
        }

        private struct CallSpec
        {
            public string Label, Group, Icon, Ping, PingName, Desc;
            public int Order;
        }

        private static readonly CallSpec[] Calls =
        {
            Call("NEED SUPPORT", "TACTICAL", 0, "call-tactical", "ping-help", "HELP", "REQUEST HELP AT MY POSITION"),
            Call("ENGAGING", "TACTICAL", 1, "call-tactical", "ping-attack", "ATTACK", "ENGAGING TARGETS NEARBY"),
            Call("ON MY WAY", "REPLY", 2, "call-chatter", "ping-rally", "RALLY", "MOVING TO SUPPORT"),
            Call("COPY", "REPLY", 3, "call-chatter", null, null, "UNDERSTOOD"),
            Call("NEGATIVE", "REPLY", 4, "call-chatter", null, null, "UNABLE / NEGATIVE"),
            Call("SPIKE", "TACTICAL", 5, "call-tactical", "ping-spike", "SPIKE", "ENEMY RADAR TRACKING ME"),
            Call("SPLASH ONE", "TACTICAL", 6, "call-tactical", null, null, "TARGET DESTROYED"),
            Call("BINGO FUEL", "STATUS", 7, "call-logistics", null, null, "FUEL LOW HEADING HOME"),
            Call("WINCHESTER", "STATUS", 8, "call-logistics", null, null, "OUT OF WEAPONS"),
            Call("RTB", "STATUS", 9, "call-logistics", null, null, "RETURNING TO BASE"),
            Call("THANKS", "SOCIAL", 10, "call-chatter", null, null, "THANKS FOR THE HELP"),
            Call("GG", "SOCIAL", 11, "call-logistics", null, null, "GOOD GAME"),
        };

        private static CallSpec Call(string label, string group, int order, string icon, string ping, string pingName, string desc) =>
            new CallSpec { Label = label, Group = group, Order = order, Icon = icon, Ping = ping, PingName = pingName, Desc = desc };

        private static MenuCategory Comms(MenuWorld w, Builder b, float angle)
        {
            var c = Cat("comms", "COMMS & RADIO", angle, "6", "COMMS & RADIO" + D + "PINGS & AUDIO");
            c.Reason = "NO COMMS"; c.EmptyTitle = "NO COMMS"; c.EmptyBody = "TEAM CALLS AND AUDIO DECK ARE UNAVAILABLE";

            if (w.PingsAvailable) c.Rows.Add(In("PINGS", BuildPingsSubmenu(w, b)));
            if (w.CallsAvailable && w.CallLabels.Count > 0) AddCalls(w, b, c);
            if (w.DeckAvailable || w.ReceiverAvailable || w.MilitaryChatterAvailable) c.Rows.Add(In("RADIO", Audio(w, b)));
            if (w.CallsAvailable) Badge(c, w.CanCall ? "NET OPEN" : "NET OFF");
            else if (w.DeckPlaying) Badge(c, "MUSIC");
            else if (w.ReceiverAvailable && w.ReceiverOn) Badge(c, MenuText.FirstWord(w.Station, MenuModel.BadgeChars));
            return c;
        }

        private static MenuRow BuildPingsSubmenu(MenuWorld w, Builder b)
        {
            string at = w.PingTargetLabel.Length > 0 ? "AT: " + Cut(w.PingTargetLabel, 24) : "AT BORESIGHT";
            var rows = new List<MenuRow>(4)
            {
                PingRow(b, "attack", "ping-attack", "PING ATTACK", at, "MARK TARGET TO ATTACK ON 3D MAP"),
                PingRow(b, "defend", "ping-rally", "PING DEFEND", at, "MARK AREA TO DEFEND ON 3D MAP"),
                PingRow(b, "watch", "ping-help", "PING WATCH", at, "MARK CONTACT OR POSITION FOR TEAM"),
                PingRow(b, "sead", "ping-spike", "PING NEED SEAD", at, "REQUEST RADAR SUPPRESSION ON MARK"),
            };
            if (!w.CanPing) foreach (MenuRow r in rows) r.Blocked = "COMMS OFF";
            return MenuRow.Submenu("comms/pings", "ping-attack", "3D PINGS", at,
                "PLACE TACTICAL WORLD MARKERS FOR TEAM", at, "PING", rows);
        }

        private static MenuRow PingRow(Builder b, string code, string icon, string label, string state, string desc)
        {
            MenuRow r = MenuRow.Action("comms/ping/" + code, icon, label, state, desc, label + " SENT");
            r.Ping = icon;
            return b.Reg(r);
        }

        private static MenuRow Audio(MenuWorld w, Builder b)
        {
            var audio = new List<MenuRow>(6);
            string title = Cut(w.DeckTitle, 20), station = Cut(w.Station, 20);
            if (w.DeckAvailable)
            {
                audio.Add(b.Reg(In("MUSIC", MenuRow.Toggle("cockpit/music", "music", w.DeckPlaying,
                    F("PLAY MUSIC", title.Length > 0 ? "PAUSED: " + title : "MUSIC: PAUSED", "RESUME MUSIC DECK", "MUSIC PLAYING"),
                    F("PAUSE MUSIC", title.Length > 0 ? "PLAYING: " + title : "MUSIC: PLAYING", "PAUSE MUSIC DECK", "MUSIC PAUSED", MenuTone.Active), checkbox: false),
                    w.DeckPlaying ? "PLAY" : "PAUSE")));
                audio.Add(b.Reg(In("MUSIC", MenuRow.Action("cockpit/trknext", "track-next", "NEXT TRACK",
                    title.Length > 0 ? "CURRENT: " + title : "MUSIC DECK", "SKIP TO NEXT TRACK", "NEXT TRACK"))));
                audio.Add(b.Reg(In("MUSIC", MenuRow.Action("cockpit/trkprev", "track-next", "PREV TRACK",
                    title.Length > 0 ? "CURRENT: " + title : "MUSIC DECK", "RETURN TO PREVIOUS TRACK", "PREVIOUS TRACK"))));
            }
            if (w.ReceiverAvailable)
            {
                audio.Add(b.Reg(In("RADIO", MenuRow.Toggle("cockpit/receiver", "receiver", w.ReceiverOn,
                    F("RECEIVER ON", "RECEIVER: OFF", "LISTEN TO BROADCAST RADIO", "RECEIVER ON"),
                    F("RECEIVER OFF", w.ReceiverOn && station.Length > 0 ? "TUNED: " + station : "RECEIVER: ON", "MUTE BROADCAST RADIO", "RECEIVER OFF", MenuTone.Active)),
                    w.ReceiverOn ? "ON" : "OFF")));
                MenuRow seek = MenuRow.Action("cockpit/seek", "seek", "SEEK STATION",
                    station.Length > 0 ? "TUNED: " + station : "SCANNING", "TUNE NEXT BROADCAST STATION", "STATION CHANGED");
                if (!w.ReceiverOn) seek.Blocked = "RECEIVER OFF";
                audio.Add(b.Reg(In("RADIO", seek)));
            }
            if (w.MilitaryChatterAvailable)
                audio.Add(b.Reg(In("RADIO", MenuRow.Toggle("cockpit/chatter", "call-chatter", w.MilitaryChatterOn,
                    F("MILITARY CHATTER", "CHATTER: MUTED", "HEAR AI FLIGHT RADIO CHATTER", "CHATTER ON"),
                    F("MUTE CHATTER", "CHATTER: ACTIVE", "SILENCE AI FLIGHT RADIO CHATTER", "CHATTER MUTED", MenuTone.Active)),
                    w.MilitaryChatterOn ? "ON" : "OFF")));
            string state = w.DeckPlaying ? (title.Length > 0 ? "PLAYING: " + title : "MUSIC PLAYING")
                : w.ReceiverOn ? (station.Length > 0 ? "RADIO: " + station : "RECEIVER ON") : "PLAYBACK OFF";
            return MenuRow.Submenu("comms/audio", "music", "RADIO & AUDIO", state, "MUSIC AND RADIO CHANNELS", "AUDIO", "AUDIO", audio);
        }

        private static void AddCalls(MenuWorld w, Builder b, MenuCategory c)
        {
            // Five quick calls plus More Calls and Audio fit in the seven usable slots of the smallest pad wheel.
            const int quickCalls = 5;
            var rows = new List<KeyValuePair<int, MenuRow>>(w.CallLabels.Count);
            for (int i = 0; i < w.CallLabels.Count; i++)
            {
                string label = MenuText.Upper(w.CallLabels[i], MaxLabel);
                CallSpec spec = Array.Find(Calls, s => s.Label == label);
                bool known = spec.Label != null;
                MenuRow row = MenuRow.Action("comms/c" + MenuText.Slug(label), known ? spec.Icon : "call-chatter", label,
                    "TEAM" + D + (known && spec.Ping != null ? spec.PingName + " PING" : "RADIO CALL"),
                    known ? spec.Desc : "SEND BREVITY CALL", "SENT: " + label);
                row.Verb = "SEND";
                row.Group = known ? spec.Group : "CALLS";
                row.Ping = known ? spec.Ping : null;
                row.Index = i;
                if (!w.CanCall) row.Blocked = "COMMS OFF";
                rows.Add(new KeyValuePair<int, MenuRow>(known ? spec.Order : 100 + i, row));
            }
            rows.Sort((x, y) => x.Key.CompareTo(y.Key));
            var more = new List<MenuRow>(7);
            foreach (var pair in rows)
                (pair.Key < quickCalls ? c.Rows : more).Add(b.Reg(pair.Value));
            if (more.Count > 0)
                c.Rows.Add(MenuRow.Submenu("comms/more", "call-chatter", "MORE CALLS",
                    MenuText.Plural(more.Count, "CALL", "CALLS"), "TEAM STATUS AND SOCIAL CALLS", "MORE CALLS", "CALLS", more));
        }

        private static MenuCategory View(MenuWorld w, Builder b, float angle)
        {
            var c = Cat("view", "VIEW", angle, "7", "CAMERA" + D + "HUD & MARKS");
            if (w.MissileViewActive)
            {
                string cam = Cut(w.MissileCurrent.Length > 0 ? w.MissileCurrent : "MISSILE POV", MaxState);
                MenuRow exit = MenuRow.Action("view/mslexit", "missile-exit", "BACK TO PLANE",
                    "CAMERA: " + Cut(w.MissileCurrent.Length > 0 ? w.MissileCurrent : "MISSILE POV", MaxState - 8),
                    "RETURN CAMERA TO AIRCRAFT", "BACK TO PLANE");
                exit.CloseOnRun = true;
                c.Rows.Add(b.Reg(exit));
                if (w.Missiles > 1)
                {
                    c.Rows.Add(b.Reg(MenuRow.Action("view/mslnext", "missile-next", "NEXT MISSILE", cam, "FOLLOW NEXT MISSILE", "NEXT MISSILE")));
                    c.Rows.Add(b.Reg(MenuRow.Action("view/mslprev", "missile-prev", "PREV MISSILE", cam, "FOLLOW PREVIOUS MISSILE", "PREVIOUS MISSILE")));
                }
                string[] words = w.MissileCurrent.Split(' ');
                Badge(c, words.Length >= 2 ? words[0] + " " + words[1] : "MISSILE", show: true);
                return c;
            }

            string camGrp = "CAMERA";
            string optGrp = "HUD & VISOR";

            if (w.MapAvailable)
            {
                MenuRow map = MenuRow.Action("view/map", "map", "OPEN MAP", "MAP: CLOSED", "FULL-SCREEN TACTICAL MAP", "MAP OPEN");
                map.CloseOnRun = true;
                c.Rows.Add(b.Reg(In(camGrp, map)));
            }
            if (w.CameraFollowing)
            {
                MenuRow cam = MenuRow.Toggle("view/cam", "external-view", w.Camera == ViewKind.Orbit,
                    F("EXTERNAL VIEW", "VIEW: " + (w.Camera == ViewKind.Cockpit ? "COCKPIT" : "OTHER"), "ORBIT CAMERA AROUND AIRCRAFT", "EXTERNAL VIEW"),
                    F("COCKPIT VIEW", "VIEW: EXTERNAL", "RETURN TO PILOT SEAT", "COCKPIT VIEW"), checkbox: false);
                cam.IconOn = "cockpit-view";
                if (w.Camera == ViewKind.Orbit && !w.HasCockpitPoint) cam.Blocked = "NO COCKPIT VIEW";
                c.Rows.Add(b.Reg(In(camGrp, cam, w.Camera == ViewKind.Orbit ? "EXT" : "PIT")));
            }
            if (w.MarkpointAvailable)
            {
                c.Rows.Add(b.Reg(In("MARKPOINT", MenuRow.Action("view/mark/drop", "target-filter", "DROP MARKPOINT",
                    w.MarkpointActive ? "ACTIVE: " + Cut(w.MarkpointLabel, 20) : "BORESIGHT / TGP",
                    "DROP HMD STEERPOINT AT SIGHT", "MARKPOINT SET"))));
                if (w.MarkpointActive)
                    c.Rows.Add(b.Reg(In("MARKPOINT", MenuRow.Action("view/mark/clear", "mark-clear", "CLEAR MARKPOINT",
                        "MARK: " + Cut(w.MarkpointLabel, 22), "REMOVE HMD MARKPOINT", "MARKPOINT CLEARED"))));
            }
            if (w.BoardAvailable)
            {
                int dec = Clamp(w.BoardDeclutter, Declutters);
                MenuRow declutter = MenuRow.Cycle("hud/declutter", "hud", "DECLUTTER", "HUD MODE: ", Declutters, dec, "DECLUTTER: ");
                declutter.Group = optGrp;
                declutter.Pill = Declutters[dec];
                if (!w.BoardOn) declutter.Blocked = "TAC BOARD OFF";
                c.Rows.Add(b.Reg(declutter));

                int look = Clamp(w.BoardStyle, Styles);
                MenuRow style = MenuRow.Cycle("hud/style", "hud", "HUD STYLE", "HUD STYLE: ", Styles, look, "HUD STYLE: ");
                style.Group = optGrp;
                style.Pill = Styles[look];
                c.Rows.Add(b.Reg(style));

                c.Rows.Add(b.Reg(In(optGrp, MenuRow.Toggle("hud/board", "hud", w.BoardOn,
                    F("SHOW TAC BOARD", "TAC BOARD: OFF", "RESTORE AR VISOR BOARD", "TAC BOARD ON"),
                    F("HIDE TAC BOARD", "TAC BOARD: ON", "SWITCH TO STOCK PANELS", "TAC BOARD OFF"), checkbox: false),
                    w.BoardOn ? "ON" : "OFF")));
            }
            if (w.TerrainAvailable)
            {
                MenuRow grid = MenuRow.Cycle("hud/grid", "terrain-grid", "SET GRID TO", "TERRAIN GRID: ", Ghosts, Clamp(w.TerrainGhost, Ghosts), "TERRAIN GRID: ");
                grid.Group = optGrp;
                grid.Pill = Ghosts[Clamp(w.TerrainGhost, Ghosts)];
                c.Rows.Add(b.Reg(grid));
            }
            if (w.BoardAvailable || w.CameraFollowing || w.KneeboardAvailable)
                c.Rows.Add(In(optGrp, Display(w, b)));

            if (w.BoardAvailable && !w.BoardOn) Badge(c, "HUD OFF", show: true, alert: true);
            else if (w.MarkpointActive) Badge(c, Cut(w.MarkpointLabel, MenuModel.BadgeChars), show: true);
            else if (w.Camera == ViewKind.Orbit) Badge(c, "EXTERNAL", show: true);
            else Badge(c, w.CameraFollowing ? "COCKPIT" : "");
            return c;
        }

        private static MenuRow Display(MenuWorld w, Builder b)
        {
            // Reconciliation keeps the pointer on its original row. Reserve dependent controls while their parent is off.
            var display = new List<MenuRow>(4);
            if (w.BoardAvailable)
            {
                int i = Clamp(w.BoardScope, BoardScopes);
                MenuRow scope = MenuRow.Cycle("hud/scope", "scope", "TURN SCOPE", "VISOR SCOPE: ", BoardScopes, i, "SCOPE: ");
                if (!w.BoardOn) scope.Blocked = "TAC BOARD OFF";
                else scope.Pill = BoardScopes[i];
                display.Add(b.Reg(scope));

                MenuRow mslCam = MenuRow.Toggle("hud/mslcam", "external-view", w.MissileCamOn,
                    F("SEEKER CAM PIP", "SEEKER CAM: OFF", "SHOW LIVE MISSILE SEEKER CARD", "SEEKER CAM ON"),
                    F("HIDE SEEKER CAM", "SEEKER CAM: ON", "HIDE MISSILE SEEKER CARD", "SEEKER CAM OFF"));
                mslCam.Pill = w.MissileCamOn ? "ON" : "OFF";
                if (!w.BoardOn) mslCam.Blocked = "TAC BOARD OFF";
                display.Add(b.Reg(mslCam));
            }
            if (w.CameraFollowing)
                display.Add(b.Reg(In(null, MenuRow.Toggle("view/cinematic", "external-view", w.CinematicCamera,
                    F("CINEMATIC CAM", "CINEMATIC: OFF", "INCLUDE CINEMATIC CAMERA IN CYCLE", "CINEMATIC CAM ON"),
                    F("SKIP CINEMATIC", "CINEMATIC: ON", "CYCLE COCKPIT AND EXTERNAL ONLY", "CINEMATIC CAM OFF")),
                    w.CinematicCamera ? "ON" : "OFF")));
            if (w.KneeboardAvailable)
                display.Add(b.Reg(MenuRow.Action("cockpit/kneeboard", "kneeboard", "NEXT KNEEBOARD",
                    "CARD: " + Cut(w.KneeboardCard, MaxState - 6), "FLIP TO NEXT KNEEBOARD CARD", "KNEEBOARD CARD CHANGED")));
            string count = MenuText.Plural(display.Count, "SETTING", "SETTINGS");
            return MenuRow.Submenu("view/display", "hud", "DISPLAY", count,
                "ADJUST DISPLAY OPTIONS", count, "DISPLAY", display);
        }

        private static MenuRow DroneCommand(MenuWorld w, Builder b)
        {
            var orders = new List<MenuRow>
            {
                DroneOrder(b, "targeted-assault", "threat-lock", "TARGETED ASSAULT", "ONE DRONE",
                    "DISPATCH ONE DRONE TO INTERCEPT AN ENEMY AIRCRAFT", w.TargetedAssaultBlock),
                DroneOrder(b, "dispersed-assault", "drone-strike", "DISPERSED ASSAULT", "AIR SEARCH",
                    "SPREAD AIR-CAPABLE DRONES TO ENGAGE ENEMY AIRCRAFT", w.DispersedAssaultBlock),
                DroneOrder(b, "ground-strike", "drone-strike", "GROUND STRIKE", "ACTIVE GROUND THREAT",
                    "ENGAGE A GROUND UNIT TARGETING YOUR AIRCRAFT", w.GroundStrikeBlock),
                DroneOrder(b, "cover", "drone-screen", "COVER", "MISSILE DEFENCE",
                    "SCREEN YOUR AIRCRAFT WITH AVAILABLE COUNTERMEASURES", w.CoverBlock),
                DroneOrder(b, "radar-decoy", "radar", "RADAR DECOY", "SIGNATURE DECOYS",
                    "SPREAD DRONES TO DRAW ENEMY RADAR LOCKS", w.RadarDecoyBlock),
            };
            return MenuRow.Submenu("view/drone-command", "drone-pilot", "DRONE COMMAND", "",
                "ISSUE ORDERS TO YOUR DRONES", "", "ORDERS", orders);
        }

        private static MenuRow DroneOrder(Builder b, string id, string icon, string label, string state, string description, string block)
        {
            MenuRow row = MenuRow.Action("view/drone-command/" + id, icon, label, state, description, label + " ORDERED");
            row.Blocked = block == null ? null : Cut(block, MaxState);
            row.CloseOnRun = true;
            return b.Reg(row);
        }

        private static MenuCategory Flight(MenuWorld w, Builder b, float angle)
        {
            var c = Cat("flight", "FLIGHT", angle, "8", "OWN AIRCRAFT");
            if (w.AutopilotAvailable && w.Airborne)
            {
                string apState = w.AutopilotEngaged ? Cut(w.AutopilotStatus.Length > 0 ? w.AutopilotStatus : "ENGAGED", MaxState) : "STANDBY";
                MenuRow off = MenuRow.Action("flight/ap/off", "break-off", "DISENGAGE AP", apState, "RETURN FULL STICK AND THROTTLE CONTROL", "AUTOPILOT OFF", MenuTone.Caution);
                if (!w.AutopilotEngaged) off.Blocked = "AUTOPILOT OFF";
                var holds = new List<MenuRow>(6)
                {
                    b.Reg(MenuRow.Action("flight/ap/level", "flight-assist", "LEVEL WINGS", apState, "ROLL WINGS LEVEL AND HOLD BANK", "LEVEL HOLD")),
                    b.Reg(MenuRow.Action("flight/ap/alt", "flight-assist", "ALTITUDE HOLD", apState, "CAPTURE AND HOLD CURRENT ALTITUDE", "ALT HOLD")),
                    b.Reg(MenuRow.Action("flight/ap/hdg", "scope", "HEADING HOLD", apState, "HOLD CURRENT MAGNETIC HEADING", "HDG HOLD")),
                    b.Reg(MenuRow.Action("flight/ap/vs", "autoland", "VERT SPEED HOLD", apState, "HOLD CURRENT VERTICAL CLIMB RATE", "VS HOLD")),
                    b.Reg(MenuRow.Action("flight/ap/spd", "skylark-drive", "AIRSPEED HOLD", apState, "HOLD CURRENT AIRSPEED VIA THROTTLE", "SPD HOLD")),
                    b.Reg(off),
                };
                c.Rows.Add(In("AUTOPILOT", MenuRow.Submenu("flight/ap", "flight-assist", "AUTOPILOT", apState,
                    "TOGGLE FLIGHT DIRECTOR HOLD MODES", apState, "HOLDS", holds)));
            }
            bool moving = w.Gear == GearPhase.Extending || w.Gear == GearPhase.Retracting;
            if ((w.Airborne || w.GearAllowedOnGround) && w.Gear != GearPhase.None)
            {
                bool down = w.Gear == GearPhase.Down || w.Gear == GearPhase.Extending;
                MenuRow gear = MenuRow.Toggle("flight/gear", "gear", down,
                    F("LOWER GEAR", "GEAR: UP", "DEPLOY LANDING GEAR", "GEAR EXTENDING"),
                    F("RAISE GEAR", "GEAR: DOWN", "RETRACT LANDING GEAR", "GEAR RETRACTING"), checkbox: false);
                if (moving) gear.Blocked = w.Gear == GearPhase.Extending ? "GEAR: EXTENDING" : "GEAR: RETRACTING";
                c.Rows.Add(b.Reg(In("AIRCRAFT", gear, moving ? "MOVE" : down ? "DOWN" : "UP")));
            }
            if (w.HasAutoland && (w.Airborne || w.AutolandEngaged))
            {
                MenuRow land = MenuRow.Toggle("flight/autoland", "autoland", w.AutolandEngaged,
                    F("AUTOLAND", "AUTOLAND: READY", "FLY APPROACH TO NEAREST STRIP", "AUTOLAND ENGAGED"),
                    F("CANCEL AUTOLAND", "AUTOLAND: ENGAGED", "ABORT APPROACH AND TAKE STICK", "AUTOLAND CANCELLED", MenuTone.Active), checkbox: false);
                land.IconOn = "autoland-cancel";
                if (!w.AutolandEngaged) land.Blocked = w.SkylarkActive ? "VS-4: DESCEND IN DRONE HOVER" : w.AutolandBlock;
                c.Rows.Add(b.Reg(In("AIRCRAFT", land, w.AutolandEngaged ? "ACTIVE" : "READY")));
            }
            if (w.SkylarkActive)
            {
                int vec = Clamp(w.SkylarkVector, SkylarkVectors);
                MenuRow mode = MenuRow.Cycle("flight/sk/vector", "skylark-mode", "FLIGHT MODE", "MODE: ", SkylarkVectors, vec, "MODE: ");
                mode.Group = "AIRCRAFT";
                mode.Pill = SkylarkVectors[vec];
                c.Rows.Add(b.Reg(mode));

                string battery = string.IsNullOrEmpty(w.SkylarkBattery) ? "DRIVE: " : w.SkylarkBattery + D + "DRIVE: ";
                int drv = Clamp(w.SkylarkDrive, SkylarkDrives);
                MenuRow drive = MenuRow.Cycle("flight/sk/drive", "skylark-drive", "SET DRIVE", battery, SkylarkDrives, drv, "DRIVE: ");
                drive.Group = "AIRCRAFT";
                drive.Pill = SkylarkDrives[drv];
                c.Rows.Add(b.Reg(drive));

                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/sk/mast", "skylark-mast", w.SkylarkMast,
                    F("DEPLOY C2 MAST", "C2: OFFLINE", "REACH X1.5 AND CHEAPER CALLS", "C2 MAST OUT"),
                    F("STOW C2 MAST", "C2: ONLINE" + D + "REACH X1.5", "STOW MAST FOR LOWER RCS", "C2 MAST STOWED", MenuTone.Active), checkbox: false),
                    w.SkylarkMast ? "OUT" : "IN")));
            }
            if (w.Sv78Active)
            {
                int sMode = Clamp(w.Sv78Mode, Sv78Modes);
                string phaseLead = string.IsNullOrEmpty(w.Sv78Phase) ? "MODE: " : w.Sv78Phase + D + "MODE: ";
                MenuRow sv78Mode = MenuRow.Cycle("flight/sv78/mode", "skylark-mode", "SV-78 MODE", phaseLead, Sv78Modes, sMode, "SV-78 MODE: ");
                sv78Mode.Group = "AIRCRAFT";
                sv78Mode.Pill = Sv78Modes[sMode];
                c.Rows.Add(b.Reg(sv78Mode));

                int emconIdx = Clamp(w.Sv78EmconMode, Sv78EmconModes);
                string emconLead = string.IsNullOrEmpty(w.Sv78EmconStatus) ? "EMCON: " : w.Sv78EmconStatus + D + "SET: ";
                MenuRow drfm = MenuRow.Cycle("flight/sv78/emcon", "skylark-mast", "DRFM-ACS", emconLead, Sv78EmconModes, emconIdx, "DRFM-ACS: ");
                drfm.Group = "STEALTH";
                drfm.Pill = emconIdx == 0 ? "LO" : (emconIdx == 1 ? "CANCEL" : "GHOST");
                c.Rows.Add(b.Reg(drfm));

                MenuRow qRotor = MenuRow.Toggle("flight/sv78/quiet", "auto-hover", w.Sv78QuietRotor,
                    F("Q-ROTOR QUIET", "Q-ROTOR: STANDARD", "ACTIVE ACOUSTIC FLAP QUIET HOVER", "Q-ROTOR QUIET ON"),
                    F("Q-ROTOR STD", "Q-ROTOR: QUIET INSERT", "RESTORE FULL 100% HOVER RPM", "Q-ROTOR STANDARD", MenuTone.Active), checkbox: false);
                c.Rows.Add(b.Reg(In("STEALTH", qRotor, w.Sv78QuietRotor ? "QUIET" : "STD")));

                MenuRow tfr = MenuRow.Toggle("flight/sv78/tfr", "flight-assist", w.Sv78TfrNoe,
                    F("DVEPS TFR 35M", "TFR NOE: OFF", "ENGAGE 35M NAP-OF-EARTH TERRAIN HOLD", "DVEPS TFR 35M ON"),
                    F("TFR NOE OFF", "TFR NOE: 35M HOLD", "RETURN TO MANUAL PITCH IN JET CRUISE", "DVEPS TFR OFF", MenuTone.Active), checkbox: false);
                c.Rows.Add(b.Reg(In("STEALTH", tfr, w.Sv78TfrNoe ? "35M" : "OFF")));

                MenuRow doors = MenuRow.Toggle("flight/sv78/doors", "bay-doors", w.Sv78DoorsOpen,
                    F("PLUG DOORS", "DOORS: SEALED", "SLIDE BOTH CABIN PLUG DOORS OPEN", "PLUG DOORS OPEN"),
                    F("SEAL DOORS", "DOORS: OPEN", "CLOSE AND PRESSURIZE CABIN PLUG DOORS", "PLUG DOORS SEALED", MenuTone.Active), checkbox: false);
                doors.Blocked = w.Sv78DoorsBlock;
                c.Rows.Add(b.Reg(In("AIRCRAFT", doors, w.Sv78DoorsOpen ? "OPEN" : "SEALED")));

                MenuRow hoist = MenuRow.Toggle("flight/sv78/hoist", "exfil", w.Sv78HoistDeployed,
                    F("RESCUE HOIST", "HOIST: STOWED", "EXTEND DUAL HOISTS & FAST-ROPE BARS", "RESCUE HOIST OUT"),
                    F("STOW HOIST", "HOIST: DEPLOYED", "RETRACT HOIST BOOMS AND CABLES", "RESCUE HOIST STOWED", MenuTone.Active), checkbox: false);
                hoist.Blocked = w.Sv78HoistBlock;
                c.Rows.Add(b.Reg(In("AIRCRAFT", hoist, w.Sv78HoistDeployed ? "OUT" : "IN")));
            }

            if (w.Kr37Active)
            {
                MenuRow vector = MenuRow.Toggle("flight/kr37/vector", "auto-hover", w.Kr37VerticalSelected,
                    F("VERTICAL LIFT", "FORWARD", "USE VAL PRESET FOR VERTICAL TAKEOFF", "VERTICAL LIFT SELECTED"),
                    F("FORWARD FLIGHT", "VERTICAL", "RETURN NOZZLES TO CRUISE", "FORWARD FLIGHT SELECTED", MenuTone.Active), checkbox: false);
                if (w.Kr37VectoringBlocked) vector.Blocked = "HIGH AIRSPEED";
                c.Rows.Add(b.Reg(In("AIRCRAFT", vector, w.Kr37VerticalSelected ? "VERTICAL" : "FORWARD")));
                MenuRow fold = MenuRow.Toggle("flight/kr37/wingfold", "skylark-mast", w.Kr37WingFolded,
                    F("FOLD WINGS", "WINGS: SPREAD", "FOLD OUTER WINGS 95 DEG FOR DECK", "FOLDING WINGS"),
                    F("SPREAD WINGS", "WINGS: FOLDED", "SPREAD OUTER WINGS FOR FLIGHT", "SPREADING WINGS", MenuTone.Active), checkbox: false);
                if (!w.Kr37WingFolded && !string.IsNullOrEmpty(w.Kr37WingFoldBlock)) fold.Blocked = Cut(w.Kr37WingFoldBlock, MaxState);
                c.Rows.Add(b.Reg(In("AIRCRAFT", fold, w.Kr37WingFolded ? "FOLDED" : "SPREAD")));
            }
            if (w.HasVanillaVtol && !w.SkylarkActive && !w.Sv78Active && !w.Kr37Active)
                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/vtol-axis", "auto-hover", w.VanillaVtolUp,
                    F("NOZZLE / TILT UP", "VECTOR: CRUISE", "SET THRUST VECTOR OR SWEEP TO VTOL", "VTOL VECTOR SET"),
                    F("NOZZLE / TILT FWD", "VECTOR: VTOL", "RETURN NOZZLES OR WINGS TO CRUISE", "CRUISE VECTOR SET", MenuTone.Active), checkbox: false),
                    w.VanillaVtolUp ? "VTOL" : "FWD")));
            if (w.HasHover && !w.SkylarkActive)
                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/hover", "auto-hover", w.Hover,
                    F("AUTO-HOVER ON", "AUTO-HOVER: OFF", "HOLD POSITION AND ALTITUDE", "AUTO-HOVER ON"),
                    F("AUTO-HOVER OFF", "AUTO-HOVER: ON", "RETURN VTOL CONTROL TO STICK", "AUTO-HOVER OFF")),
                    w.Hover ? "ON" : "OFF")));
            if (w.HasAssist)
                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/assist", "flight-assist", w.Assist,
                    F("FLIGHT ASSIST ON", "FLIGHT ASSIST: OFF", "LIMIT PITCH TO PREVENT STALLS", "FLIGHT ASSIST ON"),
                    F("FLIGHT ASSIST OFF", "FLIGHT ASSIST: ON", "REMOVE PITCH LIMITER", "FLIGHT ASSIST OFF")),
                    w.Assist ? "ON" : "OFF")));
            if (w.HasAoaLimiter)
            {
                bool ovrd = w.AoaOverrideEngaged || w.AoaOverrideLatched;
                string limPart = w.AoaLimiterDeg > 1f
                    ? ((int)Math.Round(w.AoaLimiterDeg)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " DEG"
                    : "CAREFREE";
                string keyHint = !string.IsNullOrEmpty(w.AoaKeyLabel) ? " (" + Cut(w.AoaKeyLabel, 8) + ")" : "";
                MenuRow aoa = MenuRow.Toggle("flight/aoa-override", "flight-assist", ovrd,
                    F("AOA OVERRIDE", "PROTECTED" + D + limPart, "DISENGAGE AOA LIMITER FOR POST-STALL" + keyHint, "AOA OVERRIDE ENGAGED"),
                    F("AOA OVERRIDE", "ENGAGED" + D + "POST-STALL", "RE-ENGAGE CAREFREE AOA LIMITER" + keyHint, "AOA LIMITER PROTECTED", MenuTone.Caution),
                    checkbox: false);
                aoa.IconOn = "warning";
                if (!w.Airborne && !ovrd) aoa.Blocked = "ON GROUND";
                c.Rows.Add(b.Reg(In("AIRCRAFT", aoa, ovrd ? "OVRD" : "LIM")));
            }

            MenuRow engine = MenuRow.Toggle("flight/engine", "engine", w.Ignition,
                F("START ENGINE", "ENGINE: SHUT DOWN", "RELIGHT AIRCRAFT ENGINES", "ENGINE STARTING", MenuTone.Caution),
                F("STOP ENGINE", "ENGINE: RUNNING", "CUT FUEL TO ENGINES", "ENGINE STOPPED"), checkbox: false);
            engine.Pinned = true;
            if (w.Ignition && w.Airborne) engine.HoldLabel = "HOLD OR CLICK AGAIN";
            c.Rows.Add(b.Reg(In("EMERGENCY", engine, w.Ignition ? "RUN" : "OFF")));

            if (w.CanEject)
            {
                MenuRow eject = MenuRow.Danger("flight/eject", "eject", "warning", "EJECT", "HOLD OR CLICK TWICE",
                    "BAIL OUT OF AIRCRAFT IMMEDIATELY", "HOLD OR CLICK AGAIN", "EJECTING");
                eject.Pinned = true;
                eject.CloseOnRun = true;
                eject.Pill = "BAIL";
                c.Rows.Add(b.Reg(In("EMERGENCY", eject)));
            }

            if (!w.Airborne) Badge(c, "GROUND", show: true);
            else if (w.HasAoaLimiter && (w.AoaOverrideEngaged || w.AoaOverrideLatched)) Badge(c, "AOA OVRD", show: true, alert: true);
            else if (w.AutolandEngaged) Badge(c, "AUTOLAND", show: true);
            else if (w.SkylarkActive) Badge(c, SkylarkVectors[Clamp(w.SkylarkVector, SkylarkVectors)]);
            else if (w.Sv78Active) Badge(c, string.IsNullOrEmpty(w.Sv78Phase) ? Sv78Modes[Clamp(w.Sv78Mode, Sv78Modes)] : w.Sv78Phase);
            else if (w.HasHover && w.Hover) Badge(c, "HOVER ON", show: true);
            else if (w.HasAssist) Badge(c, w.Assist ? "ASSIST" : "FA OFF", show: !w.Assist, alert: !w.Assist);
            else Badge(c, w.HasHover ? "HOVER OFF" : "");
            return c;
        }

        private static MenuCategory Mods(MenuWorld w, Builder b, float angle, string key)
        {
            var c = Cat("mods", "MODS", angle, key, "EXTERNAL" + D + MenuText.Plural(w.ExternalActions.Count, "ACTION", "ACTIONS"));
            c.DynamicRows = true;
            for (int i = 0; i < w.ExternalActions.Count; i++)
            {
                WorldExternalAction ext = w.ExternalActions[i];
                string label = Cut(ext.Label.Length > 0 ? ext.Label : "ACTION " + (i + 1), MaxLabel);
                string state = ext.State.Length > 0 ? Cut(ext.State, MaxState) : "MOD RADIAL ACTION";
                MenuRow row = MenuRow.Action("mods/ext/" + ext.Index + "/" + MenuText.Slug(label), "mod-action", label, state,
                    "RUN EXTERNAL MOD RADIAL ACTION", label, ext.Caution ? MenuTone.Caution : MenuTone.Normal);
                row.Index = ext.Index;
                row.NativeIcon = ext.NativeIcon;
                c.Rows.Add(b.Reg(row));
            }
            if (w.ExternalMenuSwapped)
            {
                MenuRow reset = MenuRow.Action("mods/reset", "back", "MAIN MOD MENU", "SUB-WHEEL ACTIVE",
                    "RETURN TO MAIN MOD RADIAL LIST", "MAIN MOD MENU");
                reset.Pill = "RESET";
                c.Rows.Add(b.Reg(reset));
            }
            Badge(c, w.ExternalActions.Count + " MOD", show: true);
            return c;
        }
    }
