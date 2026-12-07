using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    internal sealed partial class MissionPrompt : MonoBehaviour
    {
        private const float Width = 1700f, Height = 960f, SideWidth = 420f;
        private const int Columns = 5;

        private static readonly (string id, string title, string sub, string info, AvIcon icon)[] Labels =
        {
            ("command", "AVIONICS", "MFD panels and tactical map", "The MFD pages and the tactical map: relief map, threat scope, systems and the rail of screens behind the map.", AvIcon.Map2),
            ("autopilot", "AUTOPILOT", "Autopilot holds, autoland", "Hold autopilot (LVL, HDG, ALT, VS, SPD, NAV) and AUTOLAND for your own aircraft. The interaction menu stays on either way.", AvIcon.FlightPath),
            ("immersion", "IMMERSION", "G cues, visor, pilot body", "The pilot's body and senses: G-LOC and grey-out, visor, heartbeat, cockpit voices and night lighting.", AvIcon.Pilot),
            ("qol", "QUALITY OF LIFE", "Small cockpit conveniences", "Small cockpit conveniences that save a few clicks.", AvIcon.Coffee),
            ("radio", "RADIO", "Cockpit radio stations", "Music and talk stations you tune from the cockpit.", AvIcon.Radio),
            ("chatter", "CHATTER", "Voices on the radio nets", "Voice packs on the radio nets: tower, flight, AWACS and ground calls that react to the fight.", AvIcon.Headset),
            ("comms", "COMMS", "Map pings, polls, team comms", "Map pings, polls and quick team messages; brevity calls follow the caller.", AvIcon.Message2),
            ("wing", "WING", "Wingmen on your orders", "Your own AI wingmen: they taxi, take off, hold formation and fly the orders you give from the map or the interaction menu.", AvIcon.Formation),
            ("strategic-command", "STR", "Theater command, war map", "Theater command: a strategic map with striped front lines, offensive arrows and plans you draw yourself.", AvIcon.Territory),
            ("support", "OPS", "Support calls and fronts", "Support calls and the SPACE, CYBER and SOF fronts: strikes, satellites and special operations paid for with power.", AvIcon.CallDown),
            ("high-command", "HIGH COMMAND", "Chain of command, VIP staff", "A chain of command above you: staff officers and VIPs who hand down orders and can be lost.", AvIcon.Crest),
            ("theater-ops", "LIVING FRONT", "AI staff steer ground forces", "AI staff steer the ground war: they push fronts and pick objectives on their own.", AvIcon.ChartArrows),
            ("progression", "PROGRESSION", "Perk board", "A perk board you climb by flying and winning.", AvIcon.ChartLine),
            ("squad", "SQUAD", "Squadron and ace hunts", "Your squadron roster and hunts for named enemy aces.", AvIcon.UsersGroup),
            ("dynamic-operations", "CONTRACTS", "Extra objectives in flight", "Extra objectives offered during the mission, paid when you complete them.", AvIcon.Clipboard),
            ("urban-combat", "URBAN COMBAT", "Garrisons, airborne troops", "Garrisons hold towns as strongpoints; airborne troops drop in to take them.", AvIcon.Building),
            ("trenches", "TRENCHES", "Front-line trench lines", "Trench lines dug along the front for ground forces to fight from.", AvIcon.Shield),
            ("fire-and-destruction", "FIRE + DESTRUCTION", "Fire spread, lasting wrecks", "Fires spread through forests and towns, and wrecks stay where they fall.", AvIcon.Flame),
            ("combat", "COMBAT", "Fog, missile failures, smoke", "Less arcade, same rules for both sides: fewer contacts on the shared picture, old contacts drift and fade, some missiles fail, armour pops smoke, ships fire decoys, SAM radars go dark.", AvIcon.Crosshair),
            ("sea", "SEA STRUCTURES", "Oil platforms, sea forts", "Armed oil platforms and sea fortresses stand off the coast; their decks, guns and legs tear apart point by point under fire and leave burning wrecks.", AvIcon.Anchor),
            ("air-survival", "AIR STATIONS", "AI air survival, stations", "AI aircraft survive smarter and hold combat air stations over the front.", AvIcon.Runway),
            ("player-spawn-priority", "SPAWN PRIORITY", "Players get hangars first", "Human players get hangar slots ahead of the AI.", AvIcon.Plane),
            ("vanguard", "VANGUARD", "Extra weapons and gliders", "Extra weapons, drones and gliders: decoys, lasers, recon pods and drone wingmen.", AvIcon.Rocket),
            ("weather", "WEATHER", "Dynamic weather and clouds", "Living weather: fronts drift across the map with rain, storms, cloud layers and fog.", AvIcon.CloudRain),
            ("events", "EVENTS", "World events, modifiers", "World events that shake up the mission with temporary modifiers, such as a supply crisis.", AvIcon.Bolt),
            ("spooktober", "SPOOKTOBER", "Seasonal hauntings", "The seasonal event: a menu of haunted bosses on MISC, the mountain-sized kaiju among them.", AvIcon.Skull),
            ("ares", "ARES", "Game master tools", "Host-only cheats on MISC: spawn units, call strikes, set weather and time. These actions alter the mission.", AvIcon.Crown),
            ("strategic", "STRATEGIC", "Territory, morale, census, nation", "The theater's shared state: territory control and front lines, faction morale, the theater census and the nation layer that the map, STR, contracts and trenches read.", AvIcon.World),
            ("hud", "HUD", "TAC BOARD, helmet display", "The TAC BOARD and helmet display every other screen draws on.", AvIcon.Crosshair),
            ("session", "SESSION", "Multiplayer handshake", "The multiplayer handshake that keeps host and clients on the same settings.", AvIcon.Link),
            ("scenario", "SCENARIO", "Mission scripts, campaigns", "Mission scripts, dialogue and the Boscali Summer campaign.", AvIcon.Flag),
            ("pmc", "PMC", "Extra sides for scripts", "Extra sides (PMC, Pirates) and peace for scripted missions.", AvIcon.Coins),
            ("performance", "PERFORMANCE", "Adaptive cosmetic budget", "Watches frame time and trims cosmetic effects when the game struggles.", AvIcon.Activity)
        };

        private static readonly (string title, AvIcon icon, string[] ids)[] Categories =
        {
            ("FLIGHT DECK", AvIcon.Gauge, new[] { "command", "autopilot", "immersion", "qol" }),
            ("RADIO AND WING", AvIcon.Broadcast, new[] { "radio", "chatter", "comms", "wing" }),
            ("WAR ROOM", AvIcon.Radar2, new[] { "strategic-command", "support", "high-command", "theater-ops" }),
            ("PILOT CAREER", AvIcon.Star, new[] { "progression", "squad", "dynamic-operations", "player-spawn-priority" }),
            ("BATTLESPACE", AvIcon.Swords, new[] { "urban-combat", "trenches", "fire-and-destruction", "combat", "sea", "air-survival", "vanguard" }),
            ("SKY AND WORLD", AvIcon.Cloud, new[] { "weather", "events" }),
            ("SPECIALS", AvIcon.Burst, new[] { "spooktober", "ares" }),
            ("CORE", AvIcon.ShieldLock, new[] { "strategic", "hud", "session", "scenario", "pmc", "performance" })
        };

        private static readonly (string title, string body)[] Notes =
        {
            ("WORLD EFFECTS", "Contrails at altitude, dust wakes on low passes, a crack on near misses, canopy-muffled sound."),
            ("NIGHT", "Darker moonlit nights, cockpit night lighting, goggles that flip down and warm up."),
            ("VANGUARD", "TORCH, SUNSPEAR, STORMCELL, WATCHTOWER and MANTA stores; send drones where you look."),
            ("STR MAP", "Two-tone front lines, offensive arrows, and offensives you draw yourself."),
            ("COCKPIT SOUND", "Softer RWR tones and missile alarm, gentler switch clicks."),
            ("PERFORMANCE", "Lighter building damage and smoother distant clouds.")
        };

        private readonly HashSet<string> off = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> initialOff = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<AvCell> cells = new List<AvCell>();
        private readonly AvSection[] sections = new AvSection[Categories.Length];
        private AvWindow window, parkedWindow;
        private string mission, parkedMission;
        private AvChip modeChip;
        private AvReadout tally;
        private AvHazardBar cockpitLoad, battlefieldLoad;
        private InfoHead infoHead;
        private AvNote infoBody, infoEffect;
        private bool applyingProfile, pendingRebuild, profileDirty;

        internal ModuleMetadata[] Offered = Array.Empty<ModuleMetadata>();

        internal ClientSettingsBoard Board;

        private void Update()
        {
            if (pendingRebuild)
            {
                pendingRebuild = false;
                bool wasSystems = systemsPage;
                if (window != null) Close(destroy: true);
                UpdateDashboard();
                if (wasSystems && window != null) SelectPage(true);
                return;
            }
            UpdateDashboard();
        }

        private void OnDisable() => Close(destroy: false);

        private void OnDestroy() => Close(destroy: true);

        private void OnProfileChanged()
        {
            profileDirty = true;
            if (!applyingProfile && window != null) pendingRebuild = true;
        }

        private void Open(string name)
        {
            bool canReuse = parkedWindow != null && parkedWindow.Root != null && !profileDirty &&
                parkedMission == name && parkedMenu == nativeMenu;
            if (canReuse)
            {
                window = parkedWindow;
                parkedWindow = null;
                mission = name;
                pendingRebuild = false;
                off.Clear();
                foreach (ModuleMetadata module in Offered)
                    if (!MissionProfile.AllowsModule(module.Id)) off.Add(module.Id);
                initialOff.Clear();
                initialOff.UnionWith(off);
                deck = parkedDeck;
                systems = parkedSystems;
                parkedDeck = null;
                parkedSystems = null;
                RefreshCells();
                deck?.Refresh();
                window.Show();
                MissionProfile.Changed -= OnProfileChanged;
                MissionProfile.Changed += OnProfileChanged;
                Active = this;
                return;
            }

            if (parkedWindow != null)
            {
                if (parkedWindow.Root != null) Destroy(parkedWindow.Root.gameObject);
                parkedWindow = null;
                parkedDeck = null;
                parkedSystems = null;
            }

            profileDirty = false;
            mission = name;
            pendingRebuild = false;
            off.Clear();
            cells.Clear();
            foreach (ModuleMetadata module in Offered)
                if (!MissionProfile.AllowsModule(module.Id)) off.Add(module.Id);
            initialOff.Clear();
            initialOff.UnionWith(off);

            string title = string.IsNullOrEmpty(name) ? "UNTITLED" : name.ToUpperInvariant();
            window = AvWindow.Build(transform, "mission-dashboard", "BOSCALI SUMMER   /   MISSION CONTROL", Width, Height, 30010);

            window.SetSurface(new Color(.055f, .085f, .115f, .90f), new Color(.56f, .69f, .78f, .38f));
            window.CloseControl.Rect.gameObject.SetActive(false);
            BuildDashboard();
            systems = window.Body.Add(new Split(window.Body.Content, window.Ticker,
                Width - 2f * AvGridTokens.Pad - AvGridTokens.Gutter, SideWidth));
            BuildSystems(systems.Left);
            BuildSide(systems.Right, title);
            systems.SetShown(false);
            window.Footer.Set("MISSION CONTROL  /  Select a faction to deploy. Configure your systems before joining the fight.");
            RefreshCells();
            window.Show();
            MissionProfile.Changed -= OnProfileChanged;
            MissionProfile.Changed += OnProfileChanged;
            Active = this;
        }

        private void BuildSystems(AvFlow body)
        {
            body.Add(new AvNote(body.Content,
                "Choose what Boscali Summer runs in this mission. Cockpit systems leave it as its author made it; battlefield systems change it."));
            body.Buttons(new AvControl.Spec("APPLY SYSTEMS / RETURN TO DEPLOYMENT", () => Done(false, false), AvButtonStyle.Primary, AvIcon.CircleCheck)).MinHeight = 40;
            body.Buttons(
                new AvControl.Spec("ENABLE AVAILABLE SYSTEMS", () => Preset(false), icon: AvIcon.CircleCheck),
                new AvControl.Spec("BATTLEFIELD OFF / IMMERSION ONLY", () => Preset(true), icon: AvIcon.Pilot));
            for (int c = 0; c < Categories.Length; c++)
            {
                sections[c] = body.Section(Categories[c].icon, Categories[c].title);
                AvCellGrid grid = body.Grid(Columns);
                foreach (string id in Categories[c].ids)
                {
                    int l = Array.FindIndex(Labels, label => label.id == id);
                    AddCell(grid, id, Labels[l].title, Labels[l].sub, Labels[l].info, Labels[l].icon);
                }

                if (Categories[c].title == "SPECIALS")
                    foreach (ModuleMetadata module in Offered)
                        if (Array.FindIndex(Labels, label => label.id == module.Id) < 0)
                            AddCell(grid, module.Id, module.Id.Replace('-', ' ').ToUpperInvariant(), module.DisplayName, module.DisplayName, AvIcon.Stack2);
            }
            body.Space(6f);
            body.Buttons(
                new AvControl.Spec("APPLY SYSTEMS", () => Done(false, false), AvButtonStyle.Primary, AvIcon.CircleCheck),
                new AvControl.Spec("APPLY / REMEMBER MISSION", () => Done(true, false), icon: AvIcon.Bookmark),
                new AvControl.Spec("APPLY / USE AS DEFAULT", () => Done(false, true), icon: AvIcon.Lock));
        }

        private void BuildSide(AvFlow side, string title)
        {
            modeChip = new AvChip(side.Content);
            var version = new AvChip(side.Content);
            version.Set("BOSCALI SUMMER " + Plugin.PluginVersion, AvState.Info);
            side.Row(modeChip, version);
            tally = side.Add(new AvReadout(side.Content));
            cockpitLoad = side.Add(new AvHazardBar(side.Content, "COCKPIT SIDE"));
            cockpitLoad.Help = "Cockpit systems running. They leave the mission as its author made it.";
            battlefieldLoad = side.Add(new AvHazardBar(side.Content, "BATTLEFIELD SIDE"));
            battlefieldLoad.Help = "Battlefield systems running. Each one changes the mission.";

            var info = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, "SYSTEM CARD"));
            infoHead = info.Flow.Add(new InfoHead(info.Flow.Content));
            infoBody = info.Flow.Add(new AvNote(info.Flow.Content));
            infoEffect = info.Flow.Add(new AvNote(info.Flow.Content, AvTextRole.DataSmall));
            infoHead.Set(AvIcon.InfoCircle, title, "HOVER A SYSTEM", false);
            infoBody.Set("Hover any system on the left to read what it does and whether it changes the mission.");
            infoEffect.Set("");

            bool promptKeys = false;
            if (Board != null) foreach (ClientKeySetting key in Board.Keys) promptKeys |= key.OnPrompt;
            if (promptKeys)
            {
                var controls = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, "CONTROLS"));
                foreach (ClientKeySetting key in Board.Keys) if (key.OnPrompt) KeyBindControl.Add(controls.Flow, key);
            }

            var notes = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, "WHAT'S NEW"));
            foreach (var note in Notes)
            {
                notes.Flow.Add(new AvNote(notes.Flow.Content, AvTextRole.Label, true)).Set(note.title);
                notes.Flow.Add(new AvNote(notes.Flow.Content)).Set(note.body);
            }
        }

        private void AddCell(AvCellGrid grid, string id, string title, string sub, string info, AvIcon icon)
        {
            AvCell cell;
            if (MissionProfile.IsCore(id))
            {
                cell = grid.Toggle(title, sub, () => true, _ => ShowInfo(id, title, info, icon), icon, "CORE");
                cell.Help = "Always on: other systems lean on it.";
            }
            else if (MissionProfile.RequiredOff(id))
            {
                cell = grid.Toggle(title, "Disabled by mission rules", () => false, null, icon, offWord: "LOCK");
                cell.Interactable = false;
                cell.Help = "This mission's rules disable this system.";
                return;
            }
            else if (Array.FindIndex(Offered, module => module.Id == id) < 0)
            {
                cell = grid.Toggle(title, sub, () => false, null, icon, offWord: "F1 OFF");
                cell.Interactable = false;
                cell.Help = "Switched off in config (enable F1 Expert mode to change); switch it on there to offer it here.";
                return;
            }
            else if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(id))
            {
                cell = grid.Toggle(title, "Controlled by host", () => !off.Contains(id), null, icon, offWord: "HOST OFF");
                cell.Interactable = false;
                cell.Help = "Controlled by the multiplayer host for this session; your local preference is preserved.";
            }
            else cells.Add(cell = grid.Toggle(title, sub, () => !off.Contains(id), on => { Set(id, on); RefreshCells(); ShowInfo(id, title, info, icon); }, icon));
            cell.Hovered = h => { if (h) ShowInfo(id, title, info, icon); };
        }

        private void ShowInfo(string id, string title, string info, AvIcon icon)
        {
            bool core = MissionProfile.IsCore(id), on = core || !off.Contains(id);
            infoHead.Set(icon, title, core ? "CORE / ALWAYS ON" : on ? "ON IN THIS MISSION" : "OFF IN THIS MISSION", on);
            bool battlefield = MissionProfile.IsBattlefield(id);
            infoBody.Set(info + (core ? " Other systems lean on it, so it cannot be switched off."
                : battlefield ? " Switched on mid-mission, it joins the fight under way." : "") + Links(id));
            infoEffect.Set(core ? "ALWAYS ON" : battlefield ? "CHANGES THE MISSION" : "LEAVES THE MISSION ALONE",
                core ? AvState.Info : battlefield ? AvState.Caution : AvState.Ready);
        }

        private string Links(string id)
        {
            ModuleMetadata self = Array.Find(Offered, module => module.Id == id);
            var needs = new List<string>();
            if (self != null)
                foreach (string dependency in self.Dependencies)
                    if (!MissionProfile.IsCore(dependency)) needs.Add(NameOf(dependency));
            var neededBy = new List<string>();
            foreach (ModuleMetadata module in Offered)
                if (Array.IndexOf(module.Dependencies, id) >= 0) neededBy.Add(module.DisplayName);
            return (needs.Count > 0 ? " Needs " + string.Join(", ", needs) + "." : "") +
                (neededBy.Count > 0 ? " Switching it off also turns off " + string.Join(", ", neededBy) + "." : "");
        }

        private string NameOf(string id)
        {
            ModuleMetadata module = Array.Find(Offered, m => m.Id == id);
            return module != null ? module.DisplayName : id;
        }

        private void Set(string id, bool on)
        {
            if (on && MissionProfile.RequiredOff(id)) return;
            if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(id)) return;
            if (on ? !off.Remove(id) : !off.Add(id)) return;
            foreach (ModuleMetadata module in Offered)
            {
                if (on && module.Id == id)
                    foreach (string dependency in module.Dependencies) Set(dependency, true);
                if (!on && Array.IndexOf(module.Dependencies, id) >= 0) Set(module.Id, false);
            }
        }

        private void Preset(bool immersionOnly)
        {
            off.Clear();
            if (immersionOnly)
                foreach (ModuleMetadata module in Offered)
                    if (MissionProfile.IsBattlefield(module.Id)) off.Add(module.Id);
            foreach (ModuleMetadata module in Offered)
            {
                if (MissionProfile.RequiredOff(module.Id)) off.Add(module.Id);
                if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(module.Id))
                {
                    if (!MissionProfile.AllowsModule(module.Id)) off.Add(module.Id);
                    else off.Remove(module.Id);
                }
            }
            RefreshCells();
        }

        private bool Offers(string id) => Array.FindIndex(Offered, module => module.Id == id) >= 0;

        private void RefreshCells()
        {
            foreach (AvCell cell in cells) cell.Refresh();
            int allOn = 0, allTotal = 0, battlefieldOff = 0, battlefieldTotal = 0;
            for (int c = 0; c < Categories.Length; c++)
            {
                string[] ids = Categories[c].ids;
                if (MissionProfile.IsCore(ids[0]))
                {
                    sections[c]?.SetCaption(ids.Length + " ALWAYS ON / EVERYTHING ELSE LEANS ON THEM");
                    continue;
                }
                int total = 0, running = 0;
                foreach (string id in ids)
                {
                    if (!Offers(id)) continue;
                    total++;
                    if (!off.Contains(id)) running++;
                }
                sections[c]?.SetCaption(running + " OF " + total + " ON / " +
                    (MissionProfile.IsBattlefield(ids[0]) ? "CHANGES THE MISSION" : "LEAVES THE MISSION ALONE"));
            }
            foreach (ModuleMetadata module in Offered)
            {
                allTotal++;
                if (!off.Contains(module.Id)) allOn++;
                if (!MissionProfile.IsBattlefield(module.Id)) continue;
                battlefieldTotal++;
                if (off.Contains(module.Id)) battlefieldOff++;
            }
            bool full = off.Count == 0, immersion = !full && battlefieldOff == battlefieldTotal && off.Count == battlefieldOff;
            modeChip?.Set(full ? "FULL EXPERIENCE" : immersion ? "IMMERSION ONLY" : "CUSTOM MIX",
                full ? AvState.Ready : immersion ? AvState.Info : AvState.Caution);
            tally?.Set(allOn + " / " + allTotal, "SYSTEMS ON",
                off.Count == 0 ? "NOTHING SWITCHED OFF" : off.Count + " SWITCHED OFF FOR THIS MISSION");
            int cockpitOn = allOn - (battlefieldTotal - battlefieldOff), cockpitTotal = allTotal - battlefieldTotal;
            cockpitLoad?.Set(cockpitOn / (float)Mathf.Max(1, cockpitTotal), cockpitOn + " / " + cockpitTotal,
                cockpitOn == cockpitTotal ? AvState.Ready : AvState.Caution);
            int battlefieldOn = battlefieldTotal - battlefieldOff;
            battlefieldLoad?.Set(battlefieldOn / (float)Mathf.Max(1, battlefieldTotal), battlefieldOn + " / " + battlefieldTotal,
                battlefieldOn == battlefieldTotal ? AvState.Ready : battlefieldOn == 0 ? AvState.Info : AvState.Caution);
        }

        private void Done(bool keepForMission, bool neverAsk)
        {
            if (window == null) return;
            applyingProfile = true;
            try { BoscaliMission.Confirm(mission, off, keepForMission, neverAsk); }
            finally { applyingProfile = false; }
            initialOff.Clear();
            initialOff.UnionWith(off);
            if (nativeMenu != null) SelectPage(false);
            else Close();
        }

        private void Close(bool destroy = false)
        {
            MissionProfile.Changed -= OnProfileChanged;
            pendingRebuild = false;
            RestoreNative();
            if (Active == this) Active = null;
            if (window == null && parkedWindow == null) return;
            AvWindow closing = window ?? parkedWindow;
            window = null;
            if (closing != null) closing.Hide();

            if (destroy || profileDirty)
            {
                parkedWindow = null;
                parkedDeck = null;
                parkedSystems = null;
                parkedMenu = null;
                parkedMission = null;
                if (closing != null && closing.Root != null) Destroy(closing.Root.gameObject);
            }
            else
            {
                parkedWindow = closing;
                parkedMission = mission;
                parkedMenu = nativeMenu;
                parkedDeck = deck;
                parkedSystems = systems;
            }
            deck = null;
            systems = null;
            nativeMenu = null;
        }

        private sealed class Split : AvPart
        {
            private readonly Column left, right;
            private readonly float rightWidth;

            public Split(RectTransform parent, AvTicker ticker, float width, float rightWidth)
            {
                Rect = AvLay.Child(parent, "Split");
                this.rightWidth = rightWidth;
                left = new Column(Rect, ticker, width - rightWidth - AvGridTokens.Gap) { Parent = this };
                right = new Column(Rect, ticker, rightWidth) { Parent = this };
            }

            public AvFlow Left => left.Flow;
            public AvFlow Right => right.Flow;

            public override float Measure(float width) =>
                Mathf.Max(left.Measure(width - rightWidth - AvGridTokens.Gap), right.Measure(rightWidth));

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float leftWidth = s.W - rightWidth - AvGridTokens.Gap;
                left.Place(new AvSlot(0f, 0f, leftWidth, s.H));
                right.Place(new AvSlot(leftWidth + AvGridTokens.Gap, 0f, rightWidth, s.H));
            }
        }

        private sealed class Column : AvPart
        {
            public Column(RectTransform parent, AvTicker ticker, float width)
            {
                Rect = AvLay.Child(parent, "Column");
                Flow = new AvFlow(Rect, ticker, width, 0f) { Host = this };
            }

            public AvFlow Flow { get; }

            public override float Measure(float width)
            {
                Flow.EnsureLayout(width);
                return Flow.ContentHeight;
            }
        }

        private sealed class InfoHead : AvPart
        {
            private const float Glyph = 40f;
            private readonly TMP_Text glyph, title, line;
            private bool lit;

            public InfoHead(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "InfoHead");
                glyph = AvIcons.Make(Rect, AvIcon.InfoCircle, Glyph, Color.clear);
                title = AvText.Make(Rect, "Title", AvTextRole.Title, "");
                AvText.Fit(title, false);
                line = AvText.Make(Rect, "Line", AvTextRole.DataSmall, "");
                Restyle();
            }

            public void Set(AvIcon icon, string titleText, string lineText, bool on)
            {
                AvIcons.Set(glyph, icon, Glyph);
                AvText.Set(title, titleText);
                AvText.Set(line, lineText);
                lit = on;
                Restyle();
            }

            public override float Measure(float width) => Glyph + 8f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float x = Glyph + 12f;
                AvLay.Place(glyph.rectTransform, 0f, 2f, Glyph, Glyph);
                AvLay.Place(title.rectTransform, x, 2f, s.W - x, 24f);
                AvLay.Place(line.rectTransform, x, 28f, s.W - x, 16f);
            }

            public override void Restyle()
            {
                Color on = AvStyleHost.FuiFill("cell-led", AvTheme.RailInert, "on");
                glyph.color = lit ? on : AvStyleHost.FuiInk("cell-sub", AvTheme.Dim);
                title.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
                line.color = lit ? on : AvStyleHost.FuiInk("cell-state", AvTheme.Disabled);
            }
        }
    }
}
