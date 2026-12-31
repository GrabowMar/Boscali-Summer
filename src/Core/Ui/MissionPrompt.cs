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
    /// <summary>
    /// The mission start screen's window and its Systems page: choose the Boscali Summer modules for this mission, by preset or
    /// one by one; a client cannot switch those the host controls.
    /// </summary>
    internal sealed partial class MissionPrompt : MonoBehaviour
    {
        private const float Width = 1240f, Height = 760f, SideWidth = 360f;
        private const int Columns = 3;

        private readonly HashSet<string> off = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> initialOff = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<AvCell> cells = new List<AvCell>();
        private readonly AvSection[] sections = new AvSection[2];
        private AvWindow window, parkedWindow;
        private string mission, parkedMission;
        private AvChip modeChip;
        private AvHazardBar cockpitLoad, battlefieldLoad;
        private InfoHead infoHead;
        private AvNote infoBody, infoEffect;
        private bool applyingProfile, pendingRebuild, profileDirty;

        private ModuleMetadata[] installed = Array.Empty<ModuleMetadata>();
        private bool showingHostSystems;
        internal ModuleMetadata[] Offered
        {
            get => installed;
            set => installed = value ?? Array.Empty<ModuleMetadata>();
        }

        internal ClientSettingsBoard Board;

        private static AvIcon ModuleIcon(string id) => id switch
        {
            "aircraft" => AvIcon.Plane,
            "cockpit" => AvIcon.Joystick,
            "command" => AvIcon.Map2,
            "mission" => AvIcon.Clipboard,
            "multiplayer" => AvIcon.UsersGroup,
            "radio" => AvIcon.Headset,
            "support" => AvIcon.CallDown,
            "theater" => AvIcon.Territory,
            "wing" => AvIcon.Formation,
            "world" => AvIcon.World,
            "fire-and-destruction" => AvIcon.Flame,
            "immersion" => AvIcon.Pilot,
            _ => AvIcon.Stack2
        };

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
                    if (module != null && !MissionProfile.AllowsModule(module.Id)) off.Add(module.Id);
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
                if (module != null && !MissionProfile.AllowsModule(module.Id)) off.Add(module.Id);
            initialOff.Clear();
            initialOff.UnionWith(off);

            string title = string.IsNullOrEmpty(name) ? "Untitled" : name.ToUpperInvariant();
            window = AvWindow.Build(transform, "mission-dashboard", MfdStrings.Mission.BoscaliSummerMissionControl, Width, Height, 30010);

            window.SetSurface(new Color(.05f, .075f, .1f, .94f), new Color(.56f, .69f, .78f, .28f));
            window.CloseControl.Rect.gameObject.SetActive(false);
            BuildDashboard();
            systems = window.Body.Add(new Split(window.Body.Content, window.Ticker,
                Width - 2f * AvGridTokens.Pad - AvGridTokens.Gutter, SideWidth));
            BuildSystems(systems.Left);
            BuildSide(systems.Right, title);
            systems.SetShown(false);
            RefreshCells();
            window.Show();
            MissionProfile.Changed -= OnProfileChanged;
            MissionProfile.Changed += OnProfileChanged;
            Active = this;
        }

        private void BuildSystems(AvFlow body)
        {
            body.Buttons(
                new AvControl.Spec(MfdStrings.Mission.ApplyModules, () => Done(false, false), AvButtonStyle.Primary, AvIcon.CircleCheck),
                new AvControl.Spec(MfdStrings.Mission.ApplyRememberMission, () => Done(true, false), icon: AvIcon.Bookmark),
                new AvControl.Spec(MfdStrings.Mission.ApplyUseAsDefault, () => Done(false, true), icon: AvIcon.Lock)).MinHeight = 40;
            body.Buttons(
                new AvControl.Spec(MfdStrings.Mission.EnableAllModules, () => Preset(null), icon: AvIcon.CircleCheck),
                new AvControl.Spec(MfdStrings.Mission.VanillaPlusModules, () => Preset(MissionProfile.VanillaPlus), icon: AvIcon.Pilot),
                new AvControl.Spec(MfdStrings.Mission.ClientOnly, () => Preset(Array.Empty<string>()), icon: AvIcon.Gauge));

            var battlefield = new List<ModuleMetadata>();
            var client = new List<ModuleMetadata>();
            foreach (ModuleMetadata module in Offered)
            {
                if (module == null) continue;
                if (module.AffectsBattlefield) battlefield.Add(module);
                else client.Add(module);
            }
            BuildSection(body, 0, AvIcon.Swords, MfdStrings.Mission.BattlefieldModules, battlefield);
            BuildSection(body, 1, AvIcon.Gauge, MfdStrings.Mission.CockpitClientModules, client);
        }

        private void BuildSection(AvFlow body, int index, AvIcon icon, string title, List<ModuleMetadata> modules)
        {
            sections[index] = body.Section(icon, title);
            AvCellGrid grid = body.Grid(Columns);
            for (int i = 0; i < modules.Count; i++) AddCell(grid, modules[i]);
        }

        private void BuildSide(AvFlow side, string title)
        {
            modeChip = new AvChip(side.Content);
            var version = new AvChip(side.Content);
            version.Set(MfdStrings.Mission.BoscaliSummer(Plugin.PluginVersion), AvState.Info);
            side.Row(modeChip, version);
            cockpitLoad = side.Add(new AvHazardBar(side.Content, MfdStrings.Mission.CockpitSide));
            battlefieldLoad = side.Add(new AvHazardBar(side.Content, MfdStrings.Mission.BattlefieldSide));

            var info = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, MfdStrings.Mission.ModuleCard));
            infoHead = info.Flow.Add(new InfoHead(info.Flow.Content));
            infoBody = info.Flow.Add(new AvNote(info.Flow.Content));
            infoEffect = info.Flow.Add(new AvNote(info.Flow.Content, AvTextRole.DataSmall));
            infoHead.Set(AvIcon.InfoCircle, title, "", false);
            infoBody.Set("");
            infoEffect.Set("");

            bool promptKeys = false;
            if (Board != null) foreach (ClientKeySetting key in Board.Keys) promptKeys |= key.OnPrompt;
            if (promptKeys)
            {
                var controls = side.Add(new AvCard(side.Content, side.Ticker, side.Inner, MfdStrings.Mission.Controls));
                foreach (ClientKeySetting key in Board.Keys) if (key.OnPrompt) KeyBindControl.Add(controls.Flow, key);
            }
        }

        private void AddCell(AvCellGrid grid, ModuleMetadata module)
        {
            string id = module.Id;
            string title = (module.DisplayName ?? id ?? "").ToUpperInvariant();
            string sub = module.Summary ?? module.DisplayName ?? "";
            string info = module.Description ?? module.DisplayName ?? "";
            AvIcon icon = ModuleIcon(id);
            bool battlefield = module.AffectsBattlefield;

            AvCell cell;
            if (MissionProfile.RequiredOff(id))
            {
                cell = grid.Toggle(title, "Disabled by mission rules", () => false, null, icon, offWord: MfdStrings.Mission.Lock);
                cell.Interactable = false;
            }
            else if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(id))
            {
                cell = grid.Toggle(title, "Controlled by host", () => !off.Contains(id), null, icon, offWord: MfdStrings.Mission.HostOff);
                cell.Interactable = false;
            }
            else
            {
                cells.Add(cell = grid.Toggle(title, sub, () => !off.Contains(id), on =>
                {
                    Set(id, on);
                    RefreshCells();
                    ShowInfo(id, title, info, icon, battlefield);
                }, icon));
            }
            cell.Hovered = h => { if (h) ShowInfo(id, title, info, icon, battlefield); };
        }

        private void ShowInfo(string id, string title, string info, AvIcon icon, bool battlefield)
        {
            bool on = !off.Contains(id);
            infoHead.Set(icon, title, on ? MfdStrings.Mission.OnInThisMission : MfdStrings.Mission.OffInThisMission, on);
            infoBody.Set(info);
            infoEffect.Set(battlefield ? MfdStrings.Mission.ChangesTheMission : MfdStrings.Mission.LeavesTheMissionAlone,
                battlefield ? AvState.Caution : AvState.Ready);
        }

        private void Set(string id, bool on)
        {
            if (on && MissionProfile.RequiredOff(id)) return;
            if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(id)) return;
            if (on) off.Remove(id);
            else off.Add(id);
        }

        // keep: the battlefield modules that stay on; null = all of them.
        private void Preset(string[] keep)
        {
            off.Clear();
            if (keep != null)
                foreach (ModuleMetadata module in Offered)
                    if (module != null && module.AffectsBattlefield && Array.IndexOf(keep, module.Id) < 0) off.Add(module.Id);
            foreach (ModuleMetadata module in Offered)
            {
                if (module == null) continue;
                if (MissionProfile.RequiredOff(module.Id)) off.Add(module.Id);
                if (MissionProfile.HasRemoteBattlefieldOverrides && MissionProfile.IsBattlefield(module.Id))
                {
                    if (!MissionProfile.AllowsModule(module.Id)) off.Add(module.Id);
                    else off.Remove(module.Id);
                }
            }
            RefreshCells();
        }

        private void RefreshCells()
        {
            foreach (AvCell cell in cells) cell.Refresh();
            int allOn = 0, allTotal = 0, battlefieldOff = 0, battlefieldTotal = 0, vanillaMisses = 0;
            foreach (ModuleMetadata module in Offered)
            {
                if (module == null) continue;
                allTotal++;
                if (!off.Contains(module.Id)) allOn++;
                if (!module.AffectsBattlefield) continue;
                battlefieldTotal++;
                if (off.Contains(module.Id)) battlefieldOff++;
                if (off.Contains(module.Id) == (Array.IndexOf(MissionProfile.VanillaPlus, module.Id) >= 0)) vanillaMisses++;
            }
            int battlefieldOn = battlefieldTotal - battlefieldOff;
            int cockpitTotal = allTotal - battlefieldTotal;
            int cockpitOn = allOn - battlefieldOn;
            sections[0]?.SetCaption(battlefieldOn + " OF " + battlefieldTotal + " ON / " + MfdStrings.Mission.ChangesTheMission);
            sections[1]?.SetCaption(cockpitOn + " OF " + cockpitTotal + " ON / " + MfdStrings.Mission.LeavesTheMissionAlone);

            bool full = off.Count == 0;
            bool vanilla = !full && vanillaMisses == 0 && off.Count == battlefieldOff;
            bool clientOnly = !full && !vanilla && battlefieldTotal > 0 && battlefieldOff == battlefieldTotal && off.Count == battlefieldOff;
            modeChip?.Set(full ? MfdStrings.Mission.AllModules : vanilla ? MfdStrings.Mission.VanillaPlus : clientOnly ? MfdStrings.Mission.ClientOnly : MfdStrings.Mission.CustomMix,
                full ? AvState.Ready : (vanilla || clientOnly) ? AvState.Info : AvState.Caution);
            if (systemsTab != null) systemsTab.Label = MfdStrings.Mission.SystemsTab(allOn, allTotal);
            cockpitLoad?.Set(cockpitOn / (float)Mathf.Max(1, cockpitTotal), cockpitOn + " / " + cockpitTotal,
                cockpitOn == cockpitTotal ? AvState.Ready : AvState.Caution);
            battlefieldLoad?.Set(battlefieldOn / (float)Mathf.Max(1, battlefieldTotal), battlefieldOn + " / " + battlefieldTotal,
                battlefieldOn == battlefieldTotal ? AvState.Ready : battlefieldOn == 0 ? AvState.Info : AvState.Caution);
        }

        private void Done(bool keepForMission, bool neverAsk)
        {
            if (window == null) return;
            applyingProfile = true;
            var offeredIds = new List<string>(Offered.Length);
            for (int i = 0; i < Offered.Length; i++)
                if (Offered[i] != null) offeredIds.Add(Offered[i].Id);
            try { BoscaliMission.Confirm(mission, off, keepForMission, neverAsk, offeredIds); }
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
