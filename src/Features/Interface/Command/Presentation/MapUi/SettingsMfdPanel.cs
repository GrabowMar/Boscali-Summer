using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed partial class SettingsMfdPanel : MfdPage
    {
        private const int CPanels = 0, CMap = 1, CHud = 2, CVisuals = 3, CPerf = 4, CCompat = 5;
        private const int SRules = 0;

        private static bool lastServerMode;

        private CommandSettings settings;
        private ComMapOverlay overlay;
        private HostSettingsBoard hostSettings;
        private ClientSettingsBoard clientSettings;
        private GameObject surface;
        private AvConsole con;
        private AvConsole clientCon;
        private AvConsole serverCon;
        private bool serverMode;
        private float nextTick;
        private string actionEcho;
        private float actionEchoUntil;
        private bool appearancePending;
        private bool overlayPending;
        private bool layoutPending;
        private bool tickerPending;

        public SettingsMfdPanel(CommandSettings config, ComMapOverlay mapOverlay,
            HostSettingsBoard hostSettingsBoard, ClientSettingsBoard clientSettingsBoard)
            : base(MfdSlots.Set, "SETTINGS", "BoscaliSummer.SET", false, MfdMount.Wrap)
        {
            Rail = new MfdRailInfo("SETTINGS", AvIcon.AdjustmentsHorizontal, MfdRailGroup.System, 0);
            settings = config;
            overlay = mapOverlay;
            hostSettings = hostSettingsBoard;
            clientSettings = clientSettingsBoard;
            MfdMapDeck.Configure(config);
            ApplyDisplayEffects();
            configFile = config.ExpandedMapUi.ConfigFile;
            configFile.SettingChanged += OnSettingChanged;
        }

        private readonly ConfigFile configFile;

        public void Release() => configFile.SettingChanged -= OnSettingChanged;

        protected override float RefreshInterval => 0f;

        private void OnSettingChanged(object sender, SettingChangedEventArgs args)
        {
            string section = args.ChangedSetting.Definition.Section;
            if (section != "Command") return;
            switch (args.ChangedSetting.Definition.Key)
            {
                case "ExpandedMapUi": layoutPending = true; break;
                case "GridRefreshInterval": overlayPending = true; break;
                case "NewsTicker": tickerPending = true; break;
                case "DisplayEffects":
                case "DisplayAutoLight":
                case "DisplayGlass":
                case "DisplayScanlines":
                case "DisplayVignette":
                case "DeckOpacity":
                case "MapTerrainOpacity":
                case "MapTrayOpacity":
                    appearancePending = true; break;
            }
        }

        protected override void Poll()
        {
            if (Application.isBatchMode || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + (Screen == null ? 1f : 0.25f);
            ApplyPending();
            bool visible = Visible && DynamicMap.mapMaximized;
            if (!visible && maintenanceAction != MaintenanceAction.None) CancelMaintenance();
            if (surface != null && surface.activeSelf != visible) surface.SetActive(visible);
        }

        private static bool HostAuthority() => GameAccess.IsServer();

        private static string AmbientStatus(bool server)
        {
            if (server)
                return HostAuthority()
                    ? "Host controls are saved automatically."
                    : "Locked. These are the host's values for this server.";
            return "Changes apply now and are saved automatically.";
        }

        protected override RectTransform Build(RectTransform host, float height)
        {
            surface = host.gameObject;
            BuildConsoles(host, height);
            return null;
        }

        protected override void OnInstalled()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (DynamicMap.mapMaximized && map != null) MfdRailPatch.OnStructureChanged(map);
            MfdMapDeck.ApplyAppearance(settings);
        }

        private void RefreshChrome(AvConsole c, ModeSwitch mode, bool server)
        {
            AvUiSound.Volume = settings.UiSoundVolume.Value;
            mode.Set(serverMode, HostAuthority());
            string echo = Time.unscaledTime < actionEchoUntil ? actionEcho : null;
            c.Footer.Set(echo ?? AmbientStatus(server), echo != null ? AvState.Info : AvState.Inert);
        }

        private void Echo(string text)
        {
            actionEcho = text;
            actionEchoUntil = Time.unscaledTime + 1.6f;
        }

        private void ApplyDisplayEffects()
        {
            AvDisplayGlass.Configure(settings.DisplayEffects.Value, settings.DisplayGlass.Value,
                settings.DisplayAutoLight.Value, settings.DisplayScanlines.Value,
                settings.DisplayVignette.Value);
        }

        private void ApplyPending()
        {
            if (appearancePending || layoutPending) ApplyDisplayEffects();
            if (layoutPending) MfdRailPatch.Reconcile();
            if (appearancePending || layoutPending) MfdMapDeck.ApplyAppearance(settings);
            if (overlayPending && overlay != null) overlay.SyncSettings();
            if (tickerPending)
            {
                var map = SceneSingleton<DynamicMap>.i;
                if (DynamicMap.mapMaximized && map != null &&
                    MfdLayout.TryResolve(map.maximizedMapCanvas, out var columns))
                    MfdNewsTicker.Ensure(map.maximizedMapCanvas, columns, settings);
            }
            appearancePending = overlayPending = layoutPending = tickerPending = false;
        }

        private void Changed() => ApplyPending();

        private void BatchSave(Action work)
        {
            if (configFile == null) { work(); return; }
            bool save = configFile.SaveOnConfigSet;
            configFile.SaveOnConfigSet = false;
            try { work(); }
            finally { configFile.SaveOnConfigSet = save; }
            if (save) configFile.Save();
        }

        private SetToggleBar ToggleCell(AvFlow flow, int page, string title, string help, Func<bool> get,
            Action<bool> set, Func<bool> enabled = null, Func<string> reason = null)
        {
            SetToggleBar bar = null;
            bar = flow.Add(new SetToggleBar(flow.Content, title, get, v =>
            {
                if (enabled != null && !enabled()) return;
                set(v);
                Echo(title + " — " + (get() ? "ON" : "OFF"));
                Changed();
            }));
            void RefreshBar()
            {
                bool avail = enabled == null || enabled();
                bar.Interactable = avail;
                bar.Help = avail ? help : (reason != null ? reason() : help);
                bar.Refresh();
            }
            RefreshBar();
            flow.Ticker.Add(page, AvTickRate.Slow, RefreshBar);
            return bar;
        }

        private SetRingCell Ring(AvFlow flow, SetRingRow row, int page, string title, Func<string> get, Func<float> level01,
            Action<int> change, Func<bool> decrease, Func<bool> increase, string help, Func<bool> enabled = null,
            Func<string> reason = null, Func<string> ringText = null)
        {
            SetRingCell cell = null;
            bool init = false, lastAvail = false, lastDec = false, lastInc = false;
            float lastLevel = -1f;
            string lastText = null, lastShown = null, lastWhy = null;
            void Refresh()
            {
                bool avail = enabled == null || enabled();
                string text = get();
                string shown = ringText != null ? ringText() : text;
                float lvl = level01();
                bool dec = decrease();
                bool inc = increase();
                string why = avail ? help : (reason != null ? reason() : help);
                if (init && avail == lastAvail && dec == lastDec && inc == lastInc &&
                    Mathf.Approximately(lvl, lastLevel) && text == lastText && shown == lastShown && why == lastWhy)
                    return;
                init = true; lastAvail = avail; lastDec = dec; lastInc = inc;
                lastLevel = lvl; lastText = text; lastShown = shown; lastWhy = why;
                cell.Bind(shown, lvl, avail, dec, inc,
                    avail ? help + " Now " + text + "." : why,
                    avail ? help + " Decrease. Now " + text + "." : why,
                    avail ? help + " Increase. Now " + text + "." : why);
            }
            void Nudge(int d)
            {
                if ((enabled != null && !enabled()) || !(d < 0 ? decrease() : increase())) return;
                change(d);
                Echo(title + " — " + get());
                Changed();
                Refresh();
            }
            cell = new SetRingCell(flow.Content, title, () => Nudge(-1), () => Nudge(1));
            row.Add(cell);
            Refresh();
            flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
            return cell;
        }

        private SetRingCell EntryRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
            float min, float max, float step, Func<float, string> text, string help, Func<bool> enabled = null, Func<string> reason = null) =>
            Ring(flow, row, page, title, () => text(entry.Value), () => Mathf.Clamp01((entry.Value - min) / (max - min)),
                d => entry.Value = Mathf.Clamp(Mathf.Round((entry.Value + d * step) * 100f) / 100f, min, max),
                () => entry.Value > min + .001f, () => entry.Value < max - .001f, help, enabled, reason);

        private SetRingCell PercentRing(AvFlow flow, SetRingRow row, int page, string title, ConfigEntry<float> entry,
            float min, float max, float step, string help, Func<bool> enabled = null, Func<string> reason = null) =>
            EntryRing(flow, row, page, title, entry, min, max, step, v => AvNum.Percent(v), help, enabled, reason);

        private AvRow Stepper(AvFlow flow, int page, string title, Func<string> get, Action<int> change,
            Func<bool> decrease, Func<bool> increase, string help, Func<bool> enabled = null,
            Func<string> reason = null, bool readOnlyValue = false)
        {
            var row = new AvRow(flow.Content);
            AvControl minus = row.AddTrailing(new AvControl.Spec("", () =>
            {
                if ((enabled != null && !enabled()) || !decrease()) return;
                change(-1);
                Echo(title + " — " + get());
                Changed();
            }, AvButtonStyle.Quiet, AvIcon.Minus));
            AvControl plus = row.AddTrailing(new AvControl.Spec("", () =>
            {
                if ((enabled != null && !enabled()) || !increase()) return;
                change(1);
                Echo(title + " — " + get());
                Changed();
            }, AvButtonStyle.Quiet, AvIcon.Plus));
            bool init = false, lastAvail = false, lastDec = false, lastInc = false;
            string lastText = null, lastWhy = null;
            void Refresh()
            {
                bool avail = enabled == null || enabled();
                bool dec = avail && decrease();
                bool inc = avail && increase();
                string text = avail || readOnlyValue ? get() : "--";
                string why = avail ? help : (reason != null ? reason() : help);
                if (init && avail == lastAvail && dec == lastDec && inc == lastInc && text == lastText && why == lastWhy)
                    return;
                init = true; lastAvail = avail; lastDec = dec; lastInc = inc; lastText = text; lastWhy = why;
                minus.Interactable = dec;
                plus.Interactable = inc;
                row.Help = why;
                minus.Help = avail ? help + " Previous / decrease. " + text : why;
                plus.Help = avail ? help + " Next / increase. " + text : why;
                row.Set(title, avail ? "" : why, text, AvState.Info);
            }
            flow.Add(row);
            Refresh();
            flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
            return row;
        }

        protected override void Clear()
        {
            maintenanceAction = MaintenanceAction.None;
            savesArmed = null;
            maintenanceMessage = null;
            maintenanceState = AvState.Inert;
            refreshMaintenance = null;
            surface = null;
            con = clientCon = serverCon = null;
            nextTick = 0f;
            actionEcho = null;
            actionEchoUntil = 0f;
            AvUiSound.Reset();
        }
    }
}
