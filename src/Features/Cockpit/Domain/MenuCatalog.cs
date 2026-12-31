using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Cockpit.Domain;
    internal static class MenuCatalog
    {
        public const int MaxLabel = 22, MaxState = 30;

        public static readonly string[] BoardScopes = { "ON", "OFF" };
        public static readonly string[] Declutters = { "FULL", "COMBAT", "CLEAN" };
        public static readonly string[] CockpitLightModes = { "OFF", "AUTO", "ON" };
        public static readonly string[] Ghosts = { "OFF", "FAINT", "CLEAR" };
        public static readonly float[] GhostSteps = { 0f, 0.35f, 0.8f };
        public static readonly string[] SkylarkDrives = { "AUTO", "EV", "HYBRID" }, SkylarkVectors = { "DRONE", "PLANE" };
        public static readonly string[] Sv78Modes = { "AUTO", "HOVER", "TILT", "JET" };
        public static readonly string[] Sv78EmconModes = { "PASSIVE LO", "DRFM CANCEL", "DRFM GHOST" };
        public static readonly string[] Rh68Modes = { "AUTO", "HOVER", "TILT", "AIRPLANE" };
        public static readonly string[] Rh68Drives = { "AUTO", "EV", "HYBRID", "BOOST" };
        public static readonly string[] Rh68EmconModes = { "PASSIVE", "RADAR ON", "SILENT" };
        public static readonly string[] Cb43EngineModes = { "AUTO", "ECO CRZ", "MAX DRY" };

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

            MenuCategory payload = Weapons(w, b), sensors = Sensors(w, b), systems = Systems(w, b);
            MenuCategory flight = Flight(w, b, payload, sensors, systems);
            // Eight points of the compass, clockwise from the top: always all eight, so each keeps its place and its key.
            model.Categories.Add(payload);
            model.Categories.Add(Targets(w, b));
            model.Categories.Add(sensors);
            model.Categories.Add(systems);
            model.Categories.Add(Wing(w, b));
            model.Categories.Add(View(w, b));
            model.Categories.Add(Comms(w, b));
            model.Categories.Add(flight);

            foreach (MenuCategory c in model.Categories)
            {
                // What cannot be undone stands last.
                List<MenuRow> last = c.Rows.FindAll(r => r.Pinned);
                c.Rows.RemoveAll(r => r.Pinned);
                c.Rows.AddRange(last);
                if (c.Rows.Count == 0)
                {
                    c.Available = false;
                    if (c.Reason.Length == 0) c.Reason = "NONE";
                    if (c.EmptyTitle.Length == 0) c.EmptyTitle = c.Reason;
                    if (c.EmptyBody.Length == 0) c.EmptyBody = "NOT AVAILABLE RIGHT NOW";
                    c.Badge = c.Reason; c.BadgeShow = true; c.BadgeAlert = false;
                }
            }
            return model;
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

        private static MenuCategory Cat(string id, string label, int slot, string context, string icon = null) =>
            new MenuCategory(id, label, slot * 45f, (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), icon ?? id) { Context = context };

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

        private static MenuCategory Weapons(MenuWorld w, Builder b)
        {
            var c = Cat("weapons", "PAYLOAD", 0, "PAYLOAD" + D + "STORES & BAYS");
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
                WeaponSwitches(w, b, c);
                Badge(c, "DRONE", show: true, alert: true);
                return c;
            }

            if (w.Stations.Count > 1) c.Rows.Add(In("SELECT", WeaponSelect(w, b)));

            bool hasCargo = false;
            foreach (WorldStation station in w.Stations) if (station.Cargo != CargoKind.None) hasCargo = true;
            bool showDropZone = hasCargo && w.CargoZoneAvailable && w.CargoZoneCapable;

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
            if (w.CanExfil)
                c.Rows.Add(b.Reg(In("SKYWELL & EXFIL", MenuRow.Action("support/exfil", "exfil", "REQUEST SQUAD EXFIL", "SQUAD: IN ROPE RANGE",
                    "LIFT THE SQUAD OUT ON ROPES", "EXFIL REQUESTED", MenuTone.Caution), "READY")));

            WeaponSwitches(w, b, c);
            if (w.HasJettisonStores)
            {
                MenuRow jett = MenuRow.Danger("weapons/jettison", "bomb", "warning", "JETTISON STORES",
                    w.JettisonStoreCount + " ON PYLONS", "DROP ALL EXTERNAL PYLON STORES", "HOLD OR CLICK AGAIN", "STORES JETTISONED");
                jett.Pinned = true;
                jett.CloseOnRun = true;
                jett.Pill = "DROP";
                if (!w.Airborne) jett.Blocked = "ON GROUND";
                c.Rows.Add(b.Reg(In("EMERGENCY", jett)));
            }

            if (c.Rows.Count == 0)
            {
                c.Reason = "STD LOAD";
                c.EmptyTitle = "STANDARD PAYLOAD";
                c.EmptyBody = "USE WEAPON WHEEL TO SELECT STATIONS";
            }
            if (w.Stations.Count > 0)
            {
                int active = Math.Max(0, Math.Min(w.Stations.Count - 1, w.ActiveStation));
                WorldStation now = w.Stations[active];
                string tail = X + MenuText.Ammo(now.Ammo);
                Badge(c, StationTag(now, MenuModel.BadgeChars - 1 - tail.Length) + " " + tail, show: now.Ammo <= 0, alert: now.Ammo <= 0);
            }
            return c;
        }

        private static MenuRow WeaponSelect(MenuWorld w, Builder b)
        {
            var rows = new List<MenuRow>(w.Stations.Count);
            for (int i = 0; i < w.Stations.Count; i++)
            {
                WorldStation s = w.Stations[i];
                bool active = i == w.ActiveStation;
                string left = "LEFT: " + MenuText.Ammo(s.Ammo);
                MenuRow row = MenuRow.Pick("weapons/select/" + i, "gun", Cut(s.Name, MaxLabel), left, "SELECTED" + D + left, active,
                    "MAKE THIS THE ACTIVE WEAPON", "WEAPON: " + s.Name, s.Ammo <= 0 ? MenuTone.Caution : MenuTone.Normal);
                row.Index = i;
                row.Pill = active ? "ACTIVE" : X + MenuText.Ammo(s.Ammo);
                rows.Add(b.Reg(row));
            }
            string now = w.ActiveStation >= 0 && w.ActiveStation < w.Stations.Count ? w.Stations[w.ActiveStation].Name : "NONE";
            return MenuRow.Submenu("weapons/select", "station-next", "SELECT WEAPON", Cut("ACTIVE: " + now, MaxState),
                "CHOOSE THE ACTIVE WEAPON", "SELECT WEAPON", "WEAPONS", rows);
        }

        private static void WeaponSwitches(MenuWorld w, Builder b, MenuCategory c)
        {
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
                if (w.GrozaBellyGun.Length > 0)
                {
                    string[] railModes = { "AUTO", "DEPLOY", "STOW" };
                    string[] railPills = { "AUTO", "DEP", "STOW" };
                    int rail = Math.Clamp(w.GrozaRailMode, 0, 2);
                    string gun = w.GrozaBellyGun + ": ", statePrefix = w.GrozaRailState.Length > 0 ? w.GrozaRailState + D : gun;
                    MenuRow railRow = MenuRow.Cycle("weapons/groza/railmode", "gun", w.GrozaBellyGun + ":", statePrefix, railModes, rail, gun);
                    railRow.Group = "WEAPONS";
                    railRow.Pill = railPills[rail];
                    c.Rows.Add(b.Reg(railRow));
                }
            }
        }

        private static MenuRow TargetCycleToggle(string id, string group, bool on) =>
            In(group, MenuRow.Toggle(id, "track-next", on,
                F("CYCLE ON FIRE", "AUTO-CYCLE: OFF", "ROTATE SELECTED TARGETS AFTER FIRING", "CYCLE ON FIRE: ON"),
                F("CYCLE ON FIRE", "AUTO-CYCLE: ON", "ROTATES SELECTED TARGETS AFTER EACH SHOT", "CYCLE ON FIRE: OFF", MenuTone.Active)),
                on ? "ON" : "OFF");

        private static MenuCategory Targets(MenuWorld w, Builder b)
        {
            string selected = "SELECTED: " + w.Targets;
            var c = Cat("targets", "TARGETS", 1, "TEMPLATES" + D + selected);
            c.Reason = "NO PRESETS";
            c.EmptyTitle = w.HudReady ? "NO CUSTOM PRESETS" : "HUD OFFLINE";
            c.EmptyBody = w.HudReady ? "SAVE CUSTOM TEMPLATES ON MAP MFD" : "TARGETING UNAVAILABLE WITHOUT HUD";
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

            if (w.Targets > 0)
            {
                MenuRow clear = MenuRow.Action("targets/clear", "target-clear", "CLEAR TARGETS", selected, "DESELECT EVERY TARGET", "TARGETS CLEARED");
                clear.Pinned = true;
                c.Rows.Add(b.Reg(In("SELECTION", clear)));
            }

            if (w.Inbound > 0) Badge(c, w.Inbound + " INB", show: true, alert: true);
            else Badge(c, w.Targets > 0 ? w.Targets + " SEL" : "FILTER", show: w.Targets > 0);
            return c;
        }

        private static MenuCategory Sensors(MenuWorld w, Builder b)
        {
            var c = Cat("sensors", "SENSORS", 2, "RADAR" + D + "LASER & NIGHT VISION", "radar");
            c.Reason = "NONE"; c.EmptyTitle = "NO SENSORS"; c.EmptyBody = "THIS AIRCRAFT HAS NO SENSORS TO SWITCH";

            string senGrp = "SENSORS";
            if (w.HasRadar)
                c.Rows.Add(b.Reg(In(senGrp, MenuRow.Toggle("defence/radar", "radar", w.RadarOn,
                    F("RADAR", "RADAR: SILENT", "EMIT RADAR TO TRACK TARGETS", "RADAR EMITTING"),
                    F("RADAR", "RADAR: EMITTING", "STOP EMITTING FOR STEALTH", "RADAR SILENT"), checkbox: false),
                    w.RadarOn ? "ON" : "SILENT")));
            if (w.HasLaser)
                c.Rows.Add(b.Reg(In(senGrp, MenuRow.Toggle("defence/laser", "threat-lock", w.LaserArmed,
                    F("LASER", "LASER: INHIBITED", "ENABLE LASER TARGET DESIGNATION", "LASER ARMED"),
                    F("LASER", "LASER: ARMED", "CEASE LASER DESIGNATION", "LASER INHIBITED", MenuTone.Active), checkbox: false),
                    w.LaserArmed ? "ARMED" : "SAFE")));
            if (w.HasNvg)
            {
                c.Rows.Add(b.Reg(In(senGrp, MenuRow.Toggle("view/nvg", "night-vision", w.NvgOn,
                    F("NIGHT VISION", "NVG: OFF", "AMPLIFY LOW-LIGHT IMAGERY", "NIGHT VISION ON"),
                    F("NIGHT VISION", "NVG: ON", "RETURN TO NORMAL VISION", "NIGHT VISION OFF")),
                    w.NvgOn ? "ON" : "OFF")));
                string[] gains = { "AUTO", "LOW", "MED", "HIGH" };
                int g = Clamp(w.NvgGain, gains);
                MenuRow gain = MenuRow.Cycle("view/nvg-gain", "nvg-gain", "GAIN", "GAIN: ", gains, g, "NVG GAIN: ");
                gain.Group = senGrp;
                if (!w.NvgOn) gain.Blocked = "NIGHT VISION OFF";
                else if (!w.HasNvgGain) gain.Blocked = "GAME CONTROLS GAIN";
                else gain.Pill = gains[g];
                c.Rows.Add(b.Reg(gain));
            }
            if (w.HasRadar && !w.RadarOn) Badge(c, "SILENT", show: true);
            else Badge(c, "");
            return c;
        }

        private static MenuCategory Wing(MenuWorld w, Builder b)
        {
            var c = Cat("wing", "WING", 4, "WING" + D + MenuText.Plural(w.Wingmen, "SHIP", "SHIPS"));
            c.Reason = "NO WING"; c.EmptyTitle = "NO WINGMEN"; c.EmptyBody = "NO WINGMEN IN FORMATION";

            if (w.Wingmen > 0)
            {
                // The title says who hears an order; a row only says where it differs.
                const string to = "";
                string elemGrp = "ELEMENT";
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/engage", "engage", "ENGAGE TARGETS", w.Targets > 0 ? w.Targets + " TGT" : to, "WING ATTACKS YOUR TARGETS", "ORDER: ENGAGE"))));
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/six", "clear-six", "CLEAR MY SIX", "TO: WINGMAN", "CHASE BOGEYS OFF YOUR TAIL", "ORDER: CLEAR SIX"))));
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/formup", "form-up", "FORM UP ON ME", to, "WINGMEN JOIN FORMATION", "ORDER: FORM UP"))));
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/escort", "escort", "ESCORT ME", to, "WING GUARDS YOU ON STRIKE", "ORDER: ESCORT"))));
                if (w.WingExtendedAvailable)
                    c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/scout", "radar", "SCOUT AHEAD", to, "SEND WINGMAN AHEAD TO RECON", "ORDER: SCOUT"))));
                c.Rows.Add(b.Reg(In(elemGrp, MenuRow.Action("wing/breakoff", "break-off", "BREAK OFF ATTACK", to, "WING DISENGAGES AND REJOINS", "ORDER: BREAK OFF"))));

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
            }

            // Only while a Skywell-carrying wingman is in the element (or one is already booked).
            if (w.SkywellRequested)
                c.Rows.Add(b.Reg(In("SUPPORT", MenuRow.Action("wing/skywell/cancel", "skywell", "CANCEL SKYWELL", "RESUPPLY BOOKED",
                    "RELEASE THE TENDER AND REJOIN", "SKYWELL CANCELLED", MenuTone.Caution))));
            else if (w.Wingmen > 0 && w.SkywellWingman && !w.SkywellCarried)
                c.Rows.Add(b.Reg(In("SUPPORT", MenuRow.Action("wing/skywell", "skywell", "REQUEST SKYWELL", "FUEL AND STORES",
                    "HOLD COURSE WHILE A WINGMAN JOINS", "SKYWELL REQUEST SENT"))));

            if (w.CanRecallToBay)
            {
                string bayState = !string.IsNullOrEmpty(w.FighterBaySlots) ? w.FighterBaySlots : "DOCK IN GROZA";
                MenuRow recall = MenuRow.Action("wing/recall-bay", "fighter-recall", "RECALL TO BAY", bayState,
                    "RECALL COMPATIBLE FIGHTERS TO GROZA BAY", "RECOVERY REQUESTED");
                recall.Blocked = w.RecallToBayBlock;
                c.Rows.Add(b.Reg(In("CARRIER BAY", recall, "DOCK")));
            }

            if (w.Wingmen > 0) Badge(c, w.Shape.Length > 0 ? ShortShape(w.Shape) : "WING " + w.Wingmen);
            else if (w.CanRecallToBay) Badge(c, "BAY", show: true);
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

        private static MenuCategory Comms(MenuWorld w, Builder b)
        {
            var c = Cat("comms", "COMMS & RADIO", 6, "COMMS & RADIO" + D + "PINGS & AUDIO");
            c.Reason = "NO COMMS"; c.EmptyTitle = "NO COMMS"; c.EmptyBody = "TEAM CALLS AND AUDIO DECK ARE UNAVAILABLE";

            if (w.PingsAvailable) c.Rows.Add(In("PINGS", BuildPingsSubmenu(w, b)));
            if (w.CallsAvailable && w.CallLabels.Count > 0) AddCalls(w, b, c);
            if (w.DeckAvailable || w.ReceiverAvailable || w.MilitaryChatterAvailable) c.Rows.Add(In("RADIO", Audio(w, b)));
            if (w.CallsAvailable) Badge(c, w.CanCall ? "NET OPEN" : "NET OFF");
            else if (w.ReceiverOn || w.DeckPlaying) Badge(c, w.Station.Length > 0 ? MenuText.FirstWord(w.Station, MenuModel.BadgeChars) : "RADIO");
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
            var audio = new List<MenuRow>(3);
            string station = Cut(w.Station, 20);
            bool playing = w.ReceiverOn || w.DeckPlaying;
            if (w.ReceiverAvailable || w.DeckAvailable)
            {
                audio.Add(b.Reg(In("RADIO", MenuRow.Toggle("cockpit/radio", "music", playing,
                    F("PLAY RADIO", station.Length > 0 ? "STATION: " + station : "RADIO: STOPPED", "PLAY BROADCAST RADIO", "RADIO PLAYING"),
                    F("STOP RADIO", station.Length > 0 ? "PLAYING: " + station : "RADIO: PLAYING", "STOP RADIO PLAYBACK", "RADIO STOPPED", MenuTone.Active), checkbox: false),
                    playing ? "STOP" : "PLAY")));
            }
            if (w.ReceiverAvailable)
            {
                audio.Add(b.Reg(In("RADIO", MenuRow.Action("cockpit/seek", "seek", "NEXT STATION",
                    station.Length > 0 ? "TUNED: " + station : "BROADCAST STATIONS", "TUNE NEXT BROADCAST STATION", "STATION CHANGED"))));
            }
            if (w.MilitaryChatterAvailable)
            {
                audio.Add(b.Reg(In("RADIO", MenuRow.Toggle("cockpit/chatter", "receiver", w.MilitaryChatterOn,
                    F("CHATTER ON", "CHATTER: OFF", "ENABLE RADIO CHATTER", "CHATTER ON"),
                    F("CHATTER OFF", "CHATTER: ON", "MUTE RADIO CHATTER", "CHATTER OFF", MenuTone.Active)),
                    w.MilitaryChatterOn ? "ON" : "OFF")));
            }
            string state = playing ? (station.Length > 0 ? "PLAYING: " + station : "RADIO PLAYING") : "RADIO STOPPED";
            return MenuRow.Submenu("comms/audio", "music", "RADIO & AUDIO", state, "RADIO PLAYBACK AND CHATTER", "RADIO", "RADIO", audio);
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
                    known && spec.Ping != null ? spec.PingName + " PING" : "",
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

        private static MenuRow DroneCommand(MenuWorld w, Builder b)
        {
            var orders = new List<MenuRow>
            {
                DroneOrder(b, "targeted-assault", "threat-lock", "TARGETED ASSAULT", "ONE DRONE",
                    "DISPATCH ONE DRONE TO ENGAGE TARGET", w.TargetedAssaultBlock),
                DroneOrder(b, "dispersed-assault", "drone-strike", "DISPERSED ASSAULT", "ALL DRONES",
                    "REMORAS AIR, MANTAS GROUND, SAKERS BOTH", w.DispersedAssaultBlock),
                DroneOrder(b, "follow", "form-up", "FOLLOW", "RECALL & ESCORT",
                    "CALL DRONES BACK TO FOLLOW YOU", w.FollowBlock),
                DroneOrder(b, "ramming", "warning", "RAMMING", "REMORA RAM",
                    "ORDER REMORAS TO RAM HOSTILE TARGETS", w.RammingBlock),
            };
            return MenuRow.Submenu("weapons/drones", "drone-pilot", "DRONES", "DRONE ORDERS",
                "ISSUE ORDERS TO YOUR DRONES", "DRONES", "ORDERS", orders);
        }

        private static MenuRow DroneOrder(Builder b, string id, string icon, string label, string state, string description, string block)
        {
            MenuRow row = MenuRow.Action("weapons/drones/" + id, icon, label, state, description, label + " ORDERED");
            row.Blocked = block == null ? null : Cut(block, MaxState);
            row.CloseOnRun = true;
            return b.Reg(row);
        }

        private static MenuCategory Flight(MenuWorld w, Builder b, MenuCategory payload, MenuCategory sensors, MenuCategory systems)
        {
            var c = Cat("flight", "FLIGHT", 7, "OWN AIRCRAFT");
            bool moving = w.Gear == GearPhase.Extending || w.Gear == GearPhase.Retracting;
            if ((w.Airborne || w.GearAllowedOnGround) && w.Gear != GearPhase.None)
            {
                bool down = w.Gear == GearPhase.Down || w.Gear == GearPhase.Extending;
                MenuRow gear = MenuRow.Toggle("flight/gear", "gear", down,
                    F("GEAR", "GEAR: UP", "DEPLOY LANDING GEAR", "GEAR EXTENDING"),
                    F("GEAR", "GEAR: DOWN", "RETRACT LANDING GEAR", "GEAR RETRACTING"), checkbox: false);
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

                systems.Rows.Add(b.Reg(In("AIRFRAME", MenuRow.Toggle("flight/sk/mast", "skylark-mast", w.SkylarkMast,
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
                sensors.Rows.Add(b.Reg(drfm));

                MenuRow qRotor = MenuRow.Toggle("flight/sv78/quiet", "auto-hover", w.Sv78QuietRotor,
                    F("Q-ROTOR QUIET", "Q-ROTOR: STANDARD", "ACTIVE ACOUSTIC FLAP QUIET HOVER", "Q-ROTOR QUIET ON"),
                    F("Q-ROTOR STD", "Q-ROTOR: QUIET INSERT", "RESTORE FULL 100% HOVER RPM", "Q-ROTOR STANDARD", MenuTone.Active), checkbox: false);
                c.Rows.Add(b.Reg(In("AIRCRAFT", qRotor, w.Sv78QuietRotor ? "QUIET" : "STD")));

                MenuRow tfr = MenuRow.Toggle("flight/sv78/tfr", "flight-assist", w.Sv78TfrNoe,
                    F("DVEPS TFR 35M", "TFR NOE: OFF", "ENGAGE 35M NAP-OF-EARTH TERRAIN HOLD", "DVEPS TFR 35M ON"),
                    F("TFR NOE OFF", "TFR NOE: 35M HOLD", "RETURN TO MANUAL PITCH IN JET CRUISE", "DVEPS TFR OFF", MenuTone.Active), checkbox: false);
                c.Rows.Add(b.Reg(In("AIRCRAFT", tfr, w.Sv78TfrNoe ? "35M" : "OFF")));

                MenuRow doors = MenuRow.Toggle("flight/sv78/doors", "bay-doors", w.Sv78DoorsOpen,
                    F("PLUG DOORS", "DOORS: SEALED", "SLIDE BOTH CABIN PLUG DOORS OPEN", "PLUG DOORS OPEN"),
                    F("SEAL DOORS", "DOORS: OPEN", "CLOSE AND PRESSURIZE CABIN PLUG DOORS", "PLUG DOORS SEALED", MenuTone.Active), checkbox: false);
                doors.Blocked = w.Sv78DoorsBlock;
                systems.Rows.Add(b.Reg(In("AIRFRAME", doors, w.Sv78DoorsOpen ? "OPEN" : "SEALED")));

                MenuRow hoist = MenuRow.Toggle("flight/sv78/hoist", "exfil", w.Sv78HoistDeployed,
                    F("RESCUE HOIST", "HOIST: STOWED", "EXTEND DUAL HOISTS & FAST-ROPE BARS", "RESCUE HOIST OUT"),
                    F("STOW HOIST", "HOIST: DEPLOYED", "RETRACT HOIST BOOMS AND CABLES", "RESCUE HOIST STOWED", MenuTone.Active), checkbox: false);
                hoist.Blocked = w.Sv78HoistBlock;
                systems.Rows.Add(b.Reg(In("AIRFRAME", hoist, w.Sv78HoistDeployed ? "OUT" : "IN")));
            }

            if (w.Rh68Active)
            {
                int rEmcon = Clamp(w.Rh68EmconMode, Rh68EmconModes);
                MenuRow rhEmcon = MenuRow.Cycle("flight/rh68/emcon", "skylark-mast", "RADAR AND LIGHTS", "NOW: ", Rh68EmconModes, rEmcon, "RADAR AND LIGHTS: ");
                rhEmcon.Group = "STEALTH";
                rhEmcon.Pill = rEmcon == 0 ? "PASSIVE" : rEmcon == 1 ? "RADAR" : "SILENT";
                sensors.Rows.Add(b.Reg(rhEmcon));

                MenuRow rTfr = MenuRow.Toggle("flight/rh68/tfr", "flight-assist", w.Rh68TfrNoe,
                    F("FOLLOW TERRAIN", "TERRAIN: YOU FLY", "HOLD 30 M ABOVE THE GROUND AHEAD, WHEELS UP", "TERRAIN FOLLOWING ON"),
                    F("STOP FOLLOWING", "TERRAIN: 30 M HELD", "TAKE THE COLLECTIVE BACK", "TERRAIN FOLLOWING OFF", MenuTone.Active), checkbox: false);
                c.Rows.Add(b.Reg(In("AIRCRAFT", rTfr, w.Rh68TfrNoe ? "30M" : "OFF")));

                MenuRow cca = MenuRow.Toggle("flight/rh68/cca", "drone-pilot", w.Rh68CcaLink,
                    F("DRONE LINK", "DRONES: NO LINK", "SHOW DRONES IN REACH ON THE DISPLAYS", "DRONE LINK ON"),
                    F("DROP DRONE LINK", "DRONES: LINKED", "CLOSE THE LINK TO THE DRONES", "DRONE LINK OFF", MenuTone.Active), checkbox: false);
                sensors.Rows.Add(b.Reg(In("STEALTH", cca, w.Rh68CcaLink ? "SYNC" : "STBY")));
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
                systems.Rows.Add(b.Reg(In("AIRFRAME", fold, w.Kr37WingFolded ? "FOLDED" : "SPREAD")));
            }
            if (w.Cb43Active)
            {
                int engMode = Clamp(w.Cb43EngineMode, Cb43EngineModes);
                string engLead = string.IsNullOrEmpty(w.Cb43Regime) ? "3-STRM: " : w.Cb43Regime + D + "MODE: ";
                MenuRow engRow = MenuRow.Cycle("flight/cb43/engine", "skylark-drive", "3-STRM ENGINE", engLead, Cb43EngineModes, engMode, "3-STRM MODE: ");
                engRow.Group = "AIRCRAFT";
                engRow.Pill = Cb43EngineModes[engMode];
                c.Rows.Add(b.Reg(engRow));

                string rcsSuffix = string.IsNullOrEmpty(w.Cb43RcsText) ? "" : D + "RCS " + w.Cb43RcsText;
                MenuRow bays = MenuRow.Toggle("flight/cb43/bays", "bay-doors", w.Cb43PreOpenBays,
                    F("PRE-OPEN BAYS", "BAYS: AUTO LO" + rcsSuffix, "HOLD ALL 3 WEAPON BAYS OPEN FOR ZERO-DELAY SALVO", "WEAPON BAYS PRE-OPENED"),
                    F("SEAL BAYS LO", "BAYS: HELD OPEN" + rcsSuffix, "CLOSE ALL BAY DOORS TO CUT THE RADAR ECHO", "WEAPON BAYS SEALED", MenuTone.Caution), checkbox: false);
                payload.Rows.Add(b.Reg(In("WEAPONS", bays, w.Cb43PreOpenBays ? "OPEN" : "LO")));

                MenuRow ramp = MenuRow.Toggle("flight/cb43/ramp", "bay-doors", w.Cb43RampHeld,
                    F("LOWER HOLD RAMP", "RAMP: AUTO", "LOWER THE LOADING RAMP FOR SKYWELL OR CARGO", "HOLD RAMP LOWERED"),
                    F("RAISE HOLD RAMP", "RAMP: LOWERED", "RETURN THE LOADING RAMP TO AUTO", "HOLD RAMP AUTO", MenuTone.Active), checkbox: false);
                systems.Rows.Add(b.Reg(In("AIRFRAME", ramp, w.Cb43RampHeld ? "DOWN" : "AUTO")));

                string dircmSt = string.IsNullOrEmpty(w.Cb43DircmStatus) ? (w.Cb43DircmOn ? "DIRCM RDY" : "DIRCM STBY") : w.Cb43DircmStatus;
                MenuRow dircm = MenuRow.Toggle("flight/cb43/dircm", "skylark-mast", w.Cb43DircmOn,
                    F("AAQ-45 DIRCM", dircmSt, "ENGAGE INFRARED SEEKER LASER COUNTERMEASURE", "DIRCM ACTIVE"),
                    F("DIRCM STANDBY", dircmSt, "SET AN/AAQ-45 INFRARED LASER TO STANDBY", "DIRCM STANDBY", MenuTone.Active), checkbox: false);
                sensors.Rows.Add(b.Reg(In("STEALTH", dircm, w.Cb43DircmOn ? "ON" : "STBY")));
            }
            if (w.HasVanillaVtol && !w.SkylarkActive && !w.Sv78Active && !w.Rh68Active && !w.Kr37Active)
                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/vtol-axis", "auto-hover", w.VanillaVtolUp,
                    F("NOZZLE / TILT", "VECTOR: CRUISE", "SET THRUST VECTOR OR SWEEP TO VTOL", "VTOL VECTOR SET"),
                    F("NOZZLE / TILT", "VECTOR: VTOL", "RETURN NOZZLES OR WINGS TO CRUISE", "CRUISE VECTOR SET", MenuTone.Active), checkbox: false),
                    w.VanillaVtolUp ? "VTOL" : "FWD")));
            if (w.HasHover && !w.SkylarkActive && !w.Sv78Active)
                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/hover", "auto-hover", w.Hover,
                    F("AUTO-HOVER", "AUTO-HOVER: OFF", "HOLD POSITION AND ALTITUDE", "AUTO-HOVER ON"),
                    F("AUTO-HOVER", "AUTO-HOVER: ON", "RETURN VTOL CONTROL TO STICK", "AUTO-HOVER OFF")),
                    w.Hover ? "ON" : "OFF")));
            if (w.HasAssist)
                c.Rows.Add(b.Reg(In("AIRCRAFT", MenuRow.Toggle("flight/assist", "flight-assist", w.Assist,
                    F("FLIGHT ASSIST", "FLIGHT ASSIST: OFF", "LIMIT PITCH TO PREVENT STALLS", "FLIGHT ASSIST ON"),
                    F("FLIGHT ASSIST", "FLIGHT ASSIST: ON", "REMOVE PITCH LIMITER", "FLIGHT ASSIST OFF")),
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
            c.Rows.Add(b.Reg(In("ENGINE", engine, w.Ignition ? "RUNNING" : "OFF")));

            if (w.CanEject)
            {
                MenuRow eject = MenuRow.Danger("flight/eject", "eject", "warning", "EJECT", "HOLD OR CLICK TWICE",
                    "BAIL OUT OF AIRCRAFT IMMEDIATELY", "HOLD OR CLICK AGAIN", "EJECTING");
                eject.Pinned = true;
                eject.CloseOnRun = true;
                eject.Pill = "BAIL";
                c.Rows.Add(b.Reg(In("EMERGENCY", eject)));
            }

            if (!w.Ignition) Badge(c, "ENG OFF", show: true, alert: true);
            else if (!w.Airborne) Badge(c, "GROUND", show: true);
            else if (w.HasAoaLimiter && (w.AoaOverrideEngaged || w.AoaOverrideLatched)) Badge(c, "AOA OVRD", show: true, alert: true);
            else if (w.AutolandEngaged) Badge(c, "AUTOLAND", show: true);
            else if (w.SkylarkActive) Badge(c, SkylarkVectors[Clamp(w.SkylarkVector, SkylarkVectors)]);
            else if (w.Sv78Active) Badge(c, string.IsNullOrEmpty(w.Sv78Phase) ? Sv78Modes[Clamp(w.Sv78Mode, Sv78Modes)] : w.Sv78Phase);
            else if (w.HasHover && w.Hover) Badge(c, "HOVER ON", show: true);
            else if (w.HasAssist) Badge(c, w.Assist ? "ASSIST" : "FA OFF", show: !w.Assist, alert: !w.Assist);
            else Badge(c, w.HasHover ? "HOVER OFF" : "");
            return c;
        }

        private static MenuCategory Systems(MenuWorld w, Builder b)
        {
            var c = Cat("defence", "SYSTEMS", 3, "LIGHTS" + D + "AIRFRAME");
            bool hasLights = w.HasNav || w.HasLandingLight || w.HasCockpitLights;
            if (hasLights)
            {
                bool lightsOn = (w.HasNav && w.NavOn) || (w.HasLandingLight && w.LandingLight != 0) || (w.HasCockpitLights && w.CockpitLightMode != 0);
                c.Rows.Add(b.Reg(In("LIGHTS", MenuRow.Toggle("defence/lights", "landing-light", lightsOn,
                    F("LIGHTS", "LIGHTS: OFF", "TURN ALL AIRCRAFT LIGHTS ON", "LIGHTS ON"),
                    F("LIGHTS", "LIGHTS: ON", "TURN ALL AIRCRAFT LIGHTS OFF", "LIGHTS OFF", MenuTone.Active), checkbox: false),
                    lightsOn ? "ON" : "OFF")));
            }
            if (w.ExternalActions.Count > 0 || w.ExternalMenuSwapped) c.Rows.Add(In("MODS", Mods(w, b)));
            if (w.HasCountermeasures)
                c.Rows.Add(b.Reg(In("DEFENCE", MenuRow.Action("defence/cm", "countermeasure-cycle", "NEXT COUNTERMEASURE",
                    "ACTIVE: " + Cut(w.Countermeasure, MaxState - 8), "SWITCH TO THE NEXT COUNTERMEASURE", "COUNTERMEASURE SWITCHED"))));
            return c;
        }

        private static MenuCategory View(MenuWorld w, Builder b)
        {
            var c = Cat("view", "VIEW", 5, "CAMERAS" + D + "DISPLAY");
            string up = "";
            if (w.MissileViewActive) MissileView(w, b, c);
            else if (w.CameraFollowing)
            {
                MenuRow next = MenuRow.Action("view/switch", "external-view", "SWITCH VIEW", "VIEW: " + w.CameraName, "COCKPIT, OUTSIDE AND FLY-BY IN TURN", "VIEW SWITCHED");
                next.CloseOnRun = true;
                c.Rows.Add(b.Reg(In("GAME", next)));
            }
            if (w.MapAvailable)
            {
                MenuRow map = MenuRow.Action("view/map", "map", "OPEN MAP", "MAP: CLOSED", "FULL-SCREEN TACTICAL MAP", "MAP OPEN");
                map.CloseOnRun = true;
                c.Rows.Add(b.Reg(In("GAME", map)));
            }
            if (w.CameraViewsReady) up = Cameras(w, b, c);
            if (!w.MissileViewActive && up.Length > 0) Badge(c, MenuText.FirstWord(up, MenuModel.BadgeChars), show: true);
            if (w.TerrainAvailable)
            {
                int ghost = Clamp(w.TerrainGhost, Ghosts);
                MenuRow grid = MenuRow.Cycle("hud/grid", "terrain-grid", "SET GRID TO", "TERRAIN GRID: ", Ghosts, ghost, "TERRAIN GRID: ");
                grid.Group = "DISPLAY";
                grid.Pill = Ghosts[ghost];
                c.Rows.Add(b.Reg(grid));
            }

            if (w.KeyHintsAvailable)
                c.Rows.Add(b.Reg(In("DISPLAY", MenuRow.Toggle("hud/keys", "terrain-grid", w.KeyHintsOn,
                    F("SHOW KEY HINTS", "KEY HINTS: OFF", "LIST THE MOD'S KEYS ON THE HUD", "KEY HINTS ON"),
                    F("HIDE KEY HINTS", "KEY HINTS: ON", "REMOVE THE KEY LIST FROM THE HUD", "KEY HINTS OFF")),
                    w.KeyHintsOn ? "ON" : "OFF")));
            return c;
        }

        private static void MissileView(MenuWorld w, Builder b, MenuCategory c)
        {
            string cam = Cut(w.MissileCurrent.Length > 0 ? w.MissileCurrent : "MISSILE POV", MaxState);
            MenuRow exit = MenuRow.Action("view/mslexit", "missile-exit", "BACK TO PLANE",
                "CAMERA: " + Cut(w.MissileCurrent.Length > 0 ? w.MissileCurrent : "MISSILE POV", MaxState - 8),
                "RETURN CAMERA TO AIRCRAFT", "BACK TO PLANE");
            exit.CloseOnRun = true;
            c.Rows.Add(b.Reg(In("MISSILE", exit)));
            if (w.Missiles > 1)
            {
                c.Rows.Add(b.Reg(In("MISSILE", MenuRow.Action("view/mslnext", "missile-next", "NEXT MISSILE", cam, "FOLLOW NEXT MISSILE", "NEXT MISSILE"))));
                c.Rows.Add(b.Reg(In("MISSILE", MenuRow.Action("view/mslprev", "missile-prev", "PREV MISSILE", cam, "FOLLOW PREVIOUS MISSILE", "PREVIOUS MISSILE"))));
            }
            string[] words = w.MissileCurrent.Split(' ');
            Badge(c, words.Length >= 2 ? words[0] + " " + words[1] : "MISSILE", show: true);
        }

        private static string Cameras(MenuWorld w, Builder b, MenuCategory c)
        {
            string up = "";
            void Add(CameraViewKind kind, string name, string icon, string label, string hint, string desc, string block = null)
            {
                bool on = w.CameraView == kind;
                MenuRow row = MenuRow.Toggle("view/cam/" + name, icon, on,
                    F(label, hint, desc, label),
                    F(label, "ON: PRESS FOR NORMAL", "BACK TO THE NORMAL VIEW", "NORMAL VIEW", MenuTone.Active), checkbox: false);
                if (block != null && !on) row.Blocked = block;
                row.CloseOnRun = true;
                if (on) up = label;
                c.Rows.Add(b.Reg(In("CAMERAS", row)));
            }
            Add(CameraViewKind.Pilot, "pilot", "cockpit-view", "PILOT VIEW", "FACING THE HELMET", "CAMERA AHEAD OF THE CANOPY");
            Add(CameraViewKind.Tail, "tail", "external-view", "TAIL VIEW", "FROM THE TAIL", "LOOK FORWARD OVER THE AIRCRAFT");
            Add(CameraViewKind.Wingtip, "wingtip", "external-view", "WINGTIP VIEW", "LOOKING INWARD", "CAMERA PAST THE RIGHT WINGTIP");
            Add(CameraViewKind.Belly, "belly", "bay-doors", "BELLY VIEW", "BAYS AND GEAR", "LOOK UP FROM BELOW");
            Add(CameraViewKind.Ground, "ground", "camera-mark", "GROUND VIEW", "CAMERA ON THE GROUND", "WATCH YOUR PASS WITH A ZOOM LENS");
            Add(CameraViewKind.Enemy, "enemy", "target-keep", "ENEMY VIEW", "FROM YOUR TARGET", "SEE YOURSELF FROM YOUR TARGET", w.EnemyViewBlock);
            Add(CameraViewKind.Weapon, "weapon", "missile-view", "WEAPON VIEW", "LAST RELEASE", "FOLLOW THE LAST WEAPON YOU RELEASED",
                w.WeaponInFlight ? null : "NOTHING IN FLIGHT");
            return up;
        }

        // The radial actions of other mods; their wheels swap their contents, so the list is taken over whole each time.
        private static MenuRow Mods(MenuWorld w, Builder b)
        {
            var rows = new List<MenuRow>();
            for (int i = 0; i < w.ExternalActions.Count; i++)
            {
                WorldExternalAction ext = w.ExternalActions[i];
                string label = Cut(ext.Label.Length > 0 ? ext.Label : "ACTION " + (i + 1), MaxLabel);
                string state = ext.State.Length > 0 ? Cut(ext.State, MaxState) : "MOD RADIAL ACTION";
                MenuRow row = MenuRow.Action("mods/ext/" + ext.Index + "/" + MenuText.Slug(label), "mod-action", label, state,
                    "RUN EXTERNAL MOD RADIAL ACTION", label, ext.Caution ? MenuTone.Caution : MenuTone.Normal);
                row.Index = ext.Index;
                row.NativeIcon = ext.NativeIcon;
                rows.Add(b.Reg(row));
            }
            if (w.ExternalMenuSwapped)
            {
                MenuRow reset = MenuRow.Action("mods/reset", "back", "MAIN MOD MENU", "SUB-WHEEL ACTIVE",
                    "RETURN TO MAIN MOD RADIAL LIST", "MAIN MOD MENU");
                reset.Pill = "RESET";
                rows.Add(b.Reg(reset));
            }
            string count = MenuText.Plural(w.ExternalActions.Count, "ACTION", "ACTIONS");
            MenuRow menu = MenuRow.Submenu("mods", "mod-action", "OTHER MODS", count, "RADIAL ACTIONS OF OTHER MODS", count, "MODS", rows);
            menu.DynamicChildren = true;
            return menu;
        }
    }
