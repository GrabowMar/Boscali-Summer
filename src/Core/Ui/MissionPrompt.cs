using BoscaliSummer.Core.Ui;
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
            ("command", MfdStrings.Mission.Avionics, MfdStrings.Mission.MfdPanelsAndTacticalMap, MfdStrings.Mission.TheMfdPagesAndTheTacticalMap, AvIcon.Map2),
            ("autopilot", MfdStrings.Mission.Autopilot, MfdStrings.Mission.AutopilotHoldsAutoland, MfdStrings.Mission.HoldAutopilotLvlHdgAltVsSpd, AvIcon.FlightPath),
            ("immersion", MfdStrings.Mission.Immersion, MfdStrings.Mission.GCuesVisorPilotBody, MfdStrings.Mission.ThePilotSBodyAndSensesG, AvIcon.Pilot),
            ("qol", MfdStrings.Mission.QualityOfLife, MfdStrings.Mission.SmallCockpitConveniences, MfdStrings.Mission.SmallCockpitConveniencesThatSaveAFew, AvIcon.Coffee),
            ("radio", MfdStrings.Mission.Radio, MfdStrings.Mission.CockpitRadioStations, MfdStrings.Mission.MusicAndTalkStationsYouTuneFrom, AvIcon.Radio),
            ("chatter", MfdStrings.Mission.Chatter, MfdStrings.Mission.VoicesOnTheRadioNets, MfdStrings.Mission.VoicePacksOnTheRadioNetsTower, AvIcon.Headset),
            ("comms", MfdStrings.Mission.Comms, MfdStrings.Mission.MapPingsPollsTeamComms, MfdStrings.Mission.MapPingsPollsAndQuickTeamMessages, AvIcon.Message2),
            ("wing", MfdStrings.Mission.Wing, MfdStrings.Mission.WingmenOnYourOrders, MfdStrings.Mission.YourOwnAiWingmenTheyTaxiTake, AvIcon.Formation),
            ("strategic-command", MfdStrings.Mission.Str, MfdStrings.Mission.TheaterCommandWarMap, MfdStrings.Mission.TheaterCommandAStrategicMapWithStriped, AvIcon.Territory),
            ("support", MfdStrings.Mission.Ops, MfdStrings.Mission.SupportCallsAndFronts, MfdStrings.Mission.SupportCallsAndTheSpaceCyberAnd, AvIcon.CallDown),
            ("high-command", MfdStrings.Mission.HighCommand, MfdStrings.Mission.ChainOfCommandVipStaff, MfdStrings.Mission.AChainOfCommandAboveYouStaff, AvIcon.Crest),
            ("theater-ops", MfdStrings.Mission.LivingFront, MfdStrings.Mission.AiStaffSteerGroundForces, MfdStrings.Mission.AiStaffSteerTheGroundWarThey, AvIcon.ChartArrows),
            ("progression", MfdStrings.Mission.Progression, MfdStrings.Mission.OpsAuthorizations, MfdStrings.Mission.OpsAuthorizationsYouEarnByFlyingAndWinning, AvIcon.ChartLine),
            ("squad", MfdStrings.Mission.Squad, MfdStrings.Mission.SquadronAndAceHunts, MfdStrings.Mission.YourSquadronRosterAndHuntsForNamed, AvIcon.UsersGroup),
            ("dynamic-operations", MfdStrings.Mission.Contracts, MfdStrings.Mission.ExtraObjectivesInFlight, MfdStrings.Mission.ExtraObjectivesOfferedDuringTheMissionPaid, AvIcon.Clipboard),
            ("urban-combat", MfdStrings.Mission.UrbanCombat, MfdStrings.Mission.GarrisonsAirborneTroops, MfdStrings.Mission.GarrisonsHoldTownsAsStrongpointsAirborneTroops, AvIcon.Building),
            ("trenches", MfdStrings.Mission.Trenches, MfdStrings.Mission.FrontLineTrenchLines, MfdStrings.Mission.TrenchLinesDugAlongTheFrontFor, AvIcon.Shield),
            ("fire-and-destruction", MfdStrings.Mission.FireDestruction, MfdStrings.Mission.FireSpreadLastingWrecks, MfdStrings.Mission.FiresSpreadThroughForestsAndTownsAnd, AvIcon.Flame),
            ("combat", MfdStrings.Mission.Combat, MfdStrings.Mission.FogMissileFailuresSmoke, MfdStrings.Mission.LessArcadeSameRulesForBothSides, AvIcon.Crosshair),
            ("sea", MfdStrings.Mission.SeaStructures, MfdStrings.Mission.OilPlatformsSeaForts, MfdStrings.Mission.ArmedOilPlatformsAndSeaFortressesStand, AvIcon.Anchor),
            ("air-survival", MfdStrings.Mission.AirStations, MfdStrings.Mission.AiAirSurvivalStations, MfdStrings.Mission.AiAircraftSurviveSmarterAndHoldCombat, AvIcon.Runway),
            ("player-spawn-priority", MfdStrings.Mission.SpawnPriority, MfdStrings.Mission.PlayersGetHangarsFirst, MfdStrings.Mission.HumanPlayersGetHangarSlotsAheadOf, AvIcon.Plane),
            ("vanguard", MfdStrings.Mission.Vanguard, MfdStrings.Mission.ExtraWeaponsAndGliders, MfdStrings.Mission.ExtraWeaponsDronesAndGlidersDecoysLasers, AvIcon.Rocket),
            ("weather", MfdStrings.Mission.Weather, MfdStrings.Mission.WeatherAndClouds, MfdStrings.Mission.StaticWeatherRainStormsCloudLayers, AvIcon.CloudRain),
            ("events", MfdStrings.Mission.Events, MfdStrings.Mission.WorldEventsModifiers, MfdStrings.Mission.WorldEventsThatShakeUpTheMission, AvIcon.Bolt),
            ("spooktober", MfdStrings.Mission.Spooktober, MfdStrings.Mission.SeasonalHauntings, MfdStrings.Mission.TheSeasonalEventAMenuOfHaunted, AvIcon.Skull),
            ("ares", MfdStrings.Mission.Ares, MfdStrings.Mission.GameMasterTools, MfdStrings.Mission.HostOnlyCheatsOnMiscSpawnUnits, AvIcon.Crown),
            ("strategic", MfdStrings.Mission.Strategic, MfdStrings.Mission.TerritoryMoraleCensusNation, MfdStrings.Mission.TheTheaterSSharedStateTerritoryControl, AvIcon.World),
            ("hud", MfdStrings.Mission.Hud, MfdStrings.Mission.TacBoardHelmetDisplay, MfdStrings.Mission.TheTacBoardAndHelmetDisplayEvery, AvIcon.Crosshair),
            ("session", MfdStrings.Mission.Session, MfdStrings.Mission.MultiplayerHandshake, MfdStrings.Mission.TheMultiplayerHandshakeThatKeepsHostAnd, AvIcon.Link),
            ("scenario", MfdStrings.Mission.Scenario, MfdStrings.Mission.MissionScriptsCampaigns, MfdStrings.Mission.MissionScriptsDialogueAndTheBoscaliSummer, AvIcon.Flag),
            ("pmc", MfdStrings.Mission.Pmc, MfdStrings.Mission.ExtraSidesForScripts, MfdStrings.Mission.ExtraSidesPmcPiratesAndPeaceFor, AvIcon.Coins),
            ("performance", MfdStrings.Mission.Performance, MfdStrings.Mission.AdaptiveCosmeticBudget, MfdStrings.Mission.WatchesFrameTimeAndTrimsCosmeticEffects, AvIcon.Activity)
        };

        private static readonly (string title, AvIcon icon, string[] ids)[] Categories =
        {
            (MfdStrings.Mission.FlightDeck, AvIcon.Gauge, new[] { "command", "autopilot", "immersion", "qol" }),
            (MfdStrings.Mission.RadioAndWing, AvIcon.Broadcast, new[] { "radio", "chatter", "comms", "wing" }),
            (MfdStrings.Mission.WarRoom, AvIcon.Radar2, new[] { "strategic-command", "support", "high-command", "theater-ops" }),
            (MfdStrings.Mission.PilotCareer, AvIcon.Star, new[] { "progression", "squad", "dynamic-operations", "player-spawn-priority" }),
            (MfdStrings.Mission.Battlespace, AvIcon.Swords, new[] { "urban-combat", "trenches", "fire-and-destruction", "combat", "sea", "air-survival", "vanguard" }),
            (MfdStrings.Mission.SkyAndWorld, AvIcon.Cloud, new[] { "weather", "events" }),
            (MfdStrings.Mission.Specials, AvIcon.Burst, new[] { "spooktober", "ares" }),
            (MfdStrings.Mission.Core, AvIcon.ShieldLock, new[] { "strategic", "hud", "session", "scenario", "pmc", "performance" })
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

        private ModuleMetadata[] installed = Array.Empty<ModuleMetadata>();
        private ModuleMetadata[] clientSystems = Array.Empty<ModuleMetadata>();
        private bool showingHostSystems;
        internal ModuleMetadata[] Offered
        {
            get => showingHostSystems ? installed : clientSystems;
            set
            {
                installed = value;
                clientSystems = Array.FindAll(value, module => module.Id != "ares");
            }
        }

        internal ClientSettingsBoard Board;

        private void Update()
        {
            if (pendingRebuild || (window != null && showingHostSystems != GameAccess.IsServer()))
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
            bool host = GameAccess.IsServer();
            bool canReuse = showingHostSystems == host && parkedWindow != null && parkedWindow.Root != null && !profileDirty &&
                parkedMission == name && parkedMenu == nativeMenu;
            showingHostSystems = host;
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
            window = AvWindow.Build(transform, "mission-dashboard", MfdStrings.Mission.BoscaliSummerMissionControl, Width, Height, 30010);

            window.SetSurface(new Color(.055f, .085f, .115f, .90f), new Color(.56f, .69f, .78f, .38f));
            window.CloseControl.Rect.gameObject.SetActive(false);
            BuildDashboard();
            systems = window.Body.Add(new Split(window.Body.Content, window.Ticker,
                Width - 2f * AvGridTokens.Pad - AvGridTokens.Gutter, SideWidth));
            BuildSystems(systems.Left);
            BuildSide(systems.Right, title);
            systems.SetShown(false);
            window.Footer.Set(MfdStrings.Mission.MissionControlSelectAFactionToDeployLabel);
            RefreshCells();
            window.Show();
            MissionProfile.Changed -= OnProfileChanged;
            MissionProfile.Changed += OnProfileChanged;
            Active = this;
        }

        private void BuildSystems(AvFlow body)
        {
            body.Add(new AvNote(body.Content,
                MfdStrings.Mission.ChooseWhatBoscaliSummerRunsInThis));
            body.Buttons(new AvControl.Spec(MfdStrings.Mission.ApplySystemsReturnToDeployment, () => Done(false, false), AvButtonStyle.Primary, AvIcon.CircleCheck)).MinHeight = 40;
            body.Buttons(
                new AvControl.Spec(MfdStrings.Mission.EnableAvailableSystems, () => Preset(false), icon: AvIcon.CircleCheck),
                new AvControl.Spec(MfdStrings.Mission.BattlefieldOffImmersionOnly, () => Preset(true), icon: AvIcon.Pilot));
            for (int c = 0; c < Categories.Length; c++)
            {
                sections[c] = body.Section(Categories[c].icon, Categories[c].title);
                AvCellGrid grid = body.Grid(Columns);
                foreach (string id in Categories[c].ids)
                {
                    if (id == "ares" && !showingHostSystems) continue;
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
                new AvControl.Spec(MfdStrings.Mission.ApplySystems, () => Done(false, false), AvButtonStyle.Primary, AvIcon.CircleCheck),
                new AvControl.Spec(MfdStrings.Mission.ApplyRememberMission, () => Done(true, false), icon: AvIcon.Bookmark),
                new AvControl.Spec(MfdStrings.Mission.ApplyUseAsDefault, () => Done(false, true), icon: AvIcon.Lock));
        }

        private void BuildSide(AvFlow side, string title)
        {
            modeChip = new AvChip(side.Content);
            var version = new AvChip(side.Content);
            version.Set(MfdStrings.Mission.BoscaliSummer(Plugin.PluginVersion), AvState.Info);
            side.Row(modeChip, version);
            tally = side.Add(new AvReadout(side.Content));
            cockpitLoad = side.Add(new AvHazardBar(side.Content, MfdStrings.Mission.CockpitSide));
            battlefieldLoad = side.Add(new AvHazardBar(side.Content, MfdStrings.Mission.BattlefieldSide));

            var info = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, MfdStrings.Mission.SystemCard));
            infoHead = info.Flow.Add(new InfoHead(info.Flow.Content));
            infoBody = info.Flow.Add(new AvNote(info.Flow.Content));
            infoEffect = info.Flow.Add(new AvNote(info.Flow.Content, AvTextRole.DataSmall));
            infoHead.Set(AvIcon.InfoCircle, title, MfdStrings.Mission.HoverASystem, false);
            infoBody.Set(MfdStrings.Mission.HoverAnySystemOnTheLeftTo);
            infoEffect.Set("");

            bool promptKeys = false;
            if (Board != null) foreach (ClientKeySetting key in Board.Keys) promptKeys |= key.OnPrompt;
            if (promptKeys)
            {
                var controls = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, MfdStrings.Mission.Controls));
                foreach (ClientKeySetting key in Board.Keys) if (key.OnPrompt) KeyBindControl.Add(controls.Flow, key);
            }

            var notes = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, MfdStrings.Mission.WhatSNew));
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
                cell = grid.Toggle(title, sub, () => true, _ => ShowInfo(id, title, info, icon), icon, MfdStrings.Mission.Core);
            }
            else if (MissionProfile.RequiredOff(id))
            {
                cell = grid.Toggle(title, "Disabled by mission rules", () => false, null, icon, offWord: MfdStrings.Mission.Lock);
                cell.Interactable = false;
                return;
            }
            else if (Array.FindIndex(Offered, module => module.Id == id) < 0)
            {
                cell = grid.Toggle(title, sub, () => false, null, icon, offWord: MfdStrings.Mission.F1Off);
                cell.Interactable = false;
                return;
            }
            else if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(id))
            {
                cell = grid.Toggle(title, "Controlled by host", () => !off.Contains(id), null, icon, offWord: MfdStrings.Mission.HostOff);
                cell.Interactable = false;
            }
            else cells.Add(cell = grid.Toggle(title, sub, () => !off.Contains(id), on => { Set(id, on); RefreshCells(); ShowInfo(id, title, info, icon); }, icon));
            cell.Hovered = h => { if (h) ShowInfo(id, title, info, icon); };
        }

        private void ShowInfo(string id, string title, string info, AvIcon icon)
        {
            bool core = MissionProfile.IsCore(id), on = core || !off.Contains(id);
            infoHead.Set(icon, title, core ? MfdStrings.Mission.CoreAlwaysOn : on ? MfdStrings.Mission.OnInThisMission : MfdStrings.Mission.OffInThisMission, on);
            bool battlefield = MissionProfile.IsBattlefield(id);
            infoBody.Set(info + (core ? " Other systems lean on it, so it cannot be switched off."
                : battlefield ? " Switched on mid-mission, it joins the fight under way." : "") + Links(id));
            infoEffect.Set(core ? MfdStrings.Mission.AlwaysOn : battlefield ? MfdStrings.Mission.ChangesTheMission : MfdStrings.Mission.LeavesTheMissionAlone,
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
                    sections[c]?.SetCaption(MfdStrings.Mission.AlwaysOnEverythingElseLeansOnThem(ids.Length));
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
            modeChip?.Set(full ? MfdStrings.Mission.FullExperience : immersion ? MfdStrings.Mission.ImmersionOnly : MfdStrings.Mission.CustomMix,
                full ? AvState.Ready : immersion ? AvState.Info : AvState.Caution);
            tally?.Set(allOn + " / " + allTotal, MfdStrings.Mission.SystemsOn,
                off.Count == 0 ? MfdStrings.Mission.NothingSwitchedOff : MfdStrings.Mission.SwitchedOffForThisMission(off.Count));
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
