using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.CockpitControls.Domain.Menu;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    internal static partial class MenuGame
    {
        private const int MaxCalls = 12, MaxFilters = 8;
        private const string FilterOn = " [ON]";

        private static void ReadSkylark(MenuWorld w)
        {
            ISkylarkControl skylark = Service<ISkylarkControl>();
            if (skylark == null || !skylark.Active) return;
            w.SkylarkActive = true;
            w.SkylarkDrive = skylark.Drive;
            w.SkylarkVector = skylark.Vector;
            w.SkylarkMast = skylark.MastDeployed;
            w.SkylarkBattery = skylark.Battery ?? "";
        }

        private static void ReadSupport(MenuWorld w)
        {
            ICameraTargetService camera = Service<ICameraTargetService>();
            if (camera != null && camera.Available)
            {
                w.MarkAvailable = true;
                w.HasMark = camera.HasMark;
                w.MarkAgeSeconds = camera.AgeSeconds;
                w.CanCapture = camera.CanCapture;
                w.CanCallAtMark = camera.CanCallAtMark;
                w.Armed = MenuText.Upper(camera.ArmedActionName, 18);
            }
            IOpsPerks perks = Service<IOpsPerks>();
            if (perks != null)
            {
                w.PerksAvailable = true;
                int count = Math.Min(perks.PerkCount, IOpsPerks.MaxPerks);
                for (int i = 0; i < count; i++)
                {
                    string label = perks.PerkLabel(i);
                    if (string.IsNullOrEmpty(label)) continue;
                    w.Perks.Add(new WorldPerk { Label = label, Note = MenuText.Upper(perks.PerkNote(i), 30), Armed = perks.PerkArmed(i), Front = perks.PerkFront(i) ?? "", Cooldown = perks.PerkCooldown(i) });
                }
            }
            ISkywellControl kit = Service<ISkywellControl>();
            if (kit != null && kit.Carried) { w.SkywellCarried = true; w.SkywellDeployed = kit.Deployed; w.SkywellStock = kit.Stock ?? ""; }
            if (kit != null && kit.PitAvailable)
            {
                w.PitAvailable = true;
                w.PitMode = kit.PitMode;
                for (int i = 0, n = Math.Min(kit.PitStationCount, 8); i < n; i++)
                {
                    int station = kit.PitStationAt(i);
                    string label = kit.PitStationLabel(station);
                    if (station < 0 || string.IsNullOrEmpty(label)) continue;
                    string state = kit.PitStationStatus(station) ?? "";
                    w.PitStations.Add(new WorldPitStation { Index = station, Label = label, State = state, First = state.EndsWith("FIRST", StringComparison.Ordinal) });
                }
            }
            w.CanExfil = Service<IAirAssaultOrders>()?.CanRequestExfil == true;
        }

        private static void ReadBoard(MenuWorld w)
        {
            ITacBoardSettings board = Service<ITacBoardSettings>();
            if (board == null) return;
            w.BoardAvailable = true;
            w.BoardOn = board.Enabled;
            w.BoardScope = MenuCatalog.ScopeIndex(board.ScopeMode);
        }

        private static void ReadCabin(MenuWorld w)
        {
            IKneeboardGallery cards = Service<IKneeboardGallery>();
            if (cards != null && cards.Count > 1) { w.KneeboardAvailable = true; w.KneeboardCard = cards.Name(cards.Selected) ?? ""; }
            IVisorTerrainSettings terrain = Service<IVisorTerrainSettings>();
            if (terrain != null)
            {
                w.TerrainAvailable = true;
                w.TerrainGhost = MenuCatalog.Nearest(MenuCatalog.GhostSteps, terrain.TerrainGhost);
            }
        }

        private static void ReadRadio(MenuWorld w)
        {
            IRadioRemote radio = Service<IRadioRemote>();
            if (radio == null) return;
            w.DeckAvailable = radio.DeckAvailable;
            w.DeckPlaying = radio.DeckPlaying;
            w.DeckTitle = radio.DeckTitle ?? "";
            w.ReceiverAvailable = radio.ReceiverAvailable;
            w.ReceiverOn = radio.ReceiverOn;
            w.Station = radio.ReceiverStation ?? "";
        }

        private static void ReadComms(MenuWorld w)
        {
            IQuickCalls calls = Service<IQuickCalls>();
            if (calls == null) return;
            w.CallsAvailable = true;
            w.CanCall = calls.CanCall;
            int count = Math.Min(calls.CallCount, MaxCalls);
            for (int i = 0; i < count; i++) w.CallLabels.Add(calls.CallLabel(i) ?? "");
        }

        private static void ReadWing(MenuWorld w)
        {
            IWingOrders wing = Service<IWingOrders>();
            if (wing == null) return;
            w.Wingmen = wing.Members;
            w.Shape = MenuText.Upper(wing.Shape, 40);
            for (int i = 0, n = wing.ShapeCount; i < n; i++)
                w.Shapes.Add(new WorldShape { Name = wing.ShapeLabel(i), Family = wing.ShapeFamily(i), Active = wing.ShapeActive(i) });
        }

        private static void ReadFilters(MenuWorld w)
        {
            IRadialMenuPage page = Service<IRadialMenuPage>();
            if (page == null) return;
            int count = Math.Min(page.EntryCount, MaxFilters);
            for (int i = 0; i < count; i++)
            {
                string label = page.EntryLabel(i);
                if (string.IsNullOrEmpty(label)) continue;
                w.Filters.Add(new WorldFilter { Name = FilterName(label), Active = label.EndsWith(FilterOn, StringComparison.Ordinal), Allowed = page.EntryAllowed(i), Slot = i + 1 });
            }
        }

        private static string FilterName(string label) => label.EndsWith(FilterOn, StringComparison.Ordinal) ? label.Substring(0, label.Length - FilterOn.Length) : label;

        private static Action BySlug<T>(string id, string prefix, Func<T, int> count, Func<T, int, string> label, Action<T, int> press) where T : class
        {
            string slug = id.Substring(prefix.Length);
            return () =>
            {
                T owner = Service<T>();
                if (owner == null) return;
                for (int i = 0, n = count(owner); i < n; i++)
                    if (MenuText.Slug(label(owner, i) ?? "") == slug) { press(owner, i); return; }
            };
        }

        private static Action BindContracts(MenuRow row)
        {
            int index = row.Index;
            switch (row.Id)
            {
                case "wing/formup": return () => Service<IWingOrders>()?.FormUp();
                case "wing/engage": return () => Service<IWingOrders>()?.Engage();
                case "wing/breakoff": return () => Service<IWingOrders>()?.BreakOff();
                case "wing/six": return () => Service<IWingOrders>()?.ClearMySix();
                case "wing/dope": return () => Service<IWingOrders>()?.BogeyDope();
                case "wing/escort": return () => Service<IWingOrders>()?.EscortMe();
                case "wing/rtb": return () => Service<IWingOrders>()?.ReturnToBase();
                case "cockpit/music": return () => Service<IRadioRemote>()?.DeckTogglePlayback();
                case "cockpit/trknext": return () => Service<IRadioRemote>()?.DeckNext();
                case "cockpit/trkprev": return () => Service<IRadioRemote>()?.DeckPrevious();
                case "cockpit/receiver": return () => Service<IRadioRemote>()?.ReceiverToggle();
                case "cockpit/seek": return () => Service<IRadioRemote>()?.ReceiverSeek(1);
                case "cockpit/kneeboard": return () => { IKneeboardGallery cards = Service<IKneeboardGallery>(); if (cards != null) cards.Selected = cards.Selected + 1; };
                case "hud/grid": return () => { IVisorTerrainSettings t = Service<IVisorTerrainSettings>(); if (t != null) t.TerrainGhost = Next(MenuCatalog.GhostSteps, t.TerrainGhost); };
                case "support/mark": return () => Service<ICameraTargetService>()?.Capture();
                case "support/callmark": return () => Service<ICameraTargetService>()?.CallAtMark();
                case "support/clearmark": return () => Service<ICameraTargetService>()?.Clear();
                case "flight/sk/drive": return () => { ISkylarkControl s = Service<ISkylarkControl>(); if (s != null) s.SetDrive((s.Drive + 1) % MenuCatalog.SkylarkDrives.Length); };
                case "flight/sk/vector": return () => { ISkylarkControl s = Service<ISkylarkControl>(); if (s != null) s.SetVector((s.Vector + 1) % MenuCatalog.SkylarkVectors.Length); };
                case "flight/sk/mast": return () => Service<ISkylarkControl>()?.ToggleMast();
                case "support/skywell": return () => Service<ISkywellControl>()?.Toggle();
                case "support/pit/cycle": return () => { ISkywellControl k = Service<ISkywellControl>(); if (k != null) k.SetPitMode((byte)((k.PitMode + 1) % 3)); };
                case "support/pit/both": return () => Service<ISkywellControl>()?.SetPitMode(0);
                case "support/pit/fuel": return () => Service<ISkywellControl>()?.SetPitMode(1);
                case "support/pit/mun": return () => Service<ISkywellControl>()?.SetPitMode(2);
                case "support/pit/auto": return () => Service<ISkywellControl>()?.PrioritiseStation(-1);
                case "support/exfil": return () => Service<IAirAssaultOrders>()?.RequestExfil();
                case "view/mslview": return () => Service<IMissileView>()?.Enter();
                case "view/mslnext": return () => Service<IMissileView>()?.Next();
                case "view/mslprev": return () => Service<IMissileView>()?.Prev();
                case "view/mslexit": return () => Service<IMissileView>()?.Exit();
                case "view/drone-command/targeted-assault": return DroneOrder(DroneTacticalOrder.TargetedAssault);
                case "view/drone-command/dispersed-assault": return DroneOrder(DroneTacticalOrder.DispersedAssault);
                case "view/drone-command/ground-strike": return DroneOrder(DroneTacticalOrder.GroundStrike);
                case "view/drone-command/cover": return DroneOrder(DroneTacticalOrder.Cover);
                case "view/drone-command/radar-decoy": return DroneOrder(DroneTacticalOrder.RadarDecoy);
                case "hud/board": return OnBoard(board => board.Enabled = !board.Enabled);
                case "hud/scope": return OnBoard(board => CycleScope(board));
                case "hud/sway": return OnBoard(board => board.Sway = !board.Sway);
                case "hud/reset": return OnBoard(board => board.ResetToDefaults());
                case "weapons/drones/attack": return StrikeOrScreen;
                case "weapons/drones/pilot": return () => { IDroneCommand d = Service<IDroneCommand>(); if (d != null && d.LinkedIndex >= 0) d.Pilot(d.LinkedIndex); };
                case "weapons/drones/link/next": return () => { IDroneCommand d = Service<IDroneCommand>(); if (d != null && d.Linkable > 1) d.Link((d.LinkedIndex + 1) % d.Linkable); };
                case "weapons/drones/ram": return () => Service<IDroneCommand>()?.ToggleRamMode();
                case "weapons/drones/return": return () => Service<IDroneCommand>()?.StopPiloting();
                case "weapons/drones/feed": return () => Service<IDroneCommand>()?.ToggleFeed();
                case "weapons/drones/look": return () => Service<IDroneCommand>()?.ToggleLook();
                case "weapons/drones/zoom": return () => Service<IDroneCommand>()?.CycleZoom();
                case "weapons/drones/weapon": return () => Service<IDroneCommand>()?.PilotSwitchWeapon();
                case "weapons/drones/target": return () => Service<IDroneCommand>()?.PilotNextTarget();
                case "weapons/drones/view": return () => Service<IDroneCommand>()?.PilotSwitchView();
                case "weapons/drones/map": return () => { OpenMap(); BoscaliSummer.Ui.Fui.AvConsole.Open(MfdSlots.Drones, "DRONES"); };
                case "wing/shape/next": return CycleShape;
            }
            if (row.Id.StartsWith("comms/c", StringComparison.Ordinal)) return () => Service<IQuickCalls>()?.Call(index);
            const string Perks = "support/perks/", Filters = "targets/filters/";
            if (row.Id.StartsWith(Perks, StringComparison.Ordinal)) return BySlug<IOpsPerks>(row.Id, Perks, p => p.PerkCount, (p, i) => p.PerkLabel(i), (p, i) => p.PerkPress(i));
            if (row.Id.StartsWith(Filters, StringComparison.Ordinal))
                return BySlug<IRadialMenuPage>(row.Id, Filters, p => Math.Min(p.EntryCount, MaxFilters), (p, i) => FilterName(p.EntryLabel(i) ?? ""), (p, i) => p.InvokeEntry(i));
            return null;
        }

        private static float Next(float[] steps, float value) => steps[(MenuCatalog.Nearest(steps, value) + 1) % steps.Length];

        private static void CycleScope(ITacBoardSettings board) =>
            board.ScopeMode = MenuCatalog.ScopeAt((MenuCatalog.ScopeIndex(board.ScopeMode) + 1) % MenuCatalog.BoardScopes.Length);

        private static Action OnBoard(Action<ITacBoardSettings> run) =>
            () => { ITacBoardSettings board = Service<ITacBoardSettings>(); if (board != null) run(board); };

        private static Action DroneOrder(DroneTacticalOrder order) => () => Service<IDroneCommand>()?.IssueTacticalOrder(order);

        private static void StrikeOrScreen()
        {
            IDroneCommand drones = Service<IDroneCommand>();
            if (drones == null) return;
            if (drones.Striking) drones.Screen(); else drones.Strike();
        }

        private static void CycleShape()
        {
            IWingOrders wing = Service<IWingOrders>();
            if (wing == null) return;
            int n = wing.ShapeCount;
            if (n <= 1) return;
            int cur = 0;
            for (int i = 0; i < n; i++) if (wing.ShapeActive(i)) { cur = i; break; }
            wing.SelectShape((cur + 1) % n);
        }
    }
}
