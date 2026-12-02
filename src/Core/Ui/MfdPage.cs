using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Core.Ui
{
    [Flags]
    internal enum MfdMount { Claim = 0, Host = 1, Wrap = 2, Plate = 4, NoClamp = 8, PreferNative = 16 }

    internal enum MfdRailGroup { Sortie, War, Map, System, Aux }

    internal readonly struct MfdRailInfo
    {
        public MfdRailInfo(string name, AvIcon glyph, MfdRailGroup group, int place)
        {
            Name = name;
            Glyph = glyph;
            Group = group;
            Place = place;
        }

        public readonly string Name;
        public readonly AvIcon Glyph;
        public readonly MfdRailGroup Group;
        public readonly int Place;
    }

    internal abstract class MfdPage
    {
        private readonly MfdPanelInstaller installer;
        private float nextRefresh;

        protected MfdPage(string code, string title, string rootName, bool left, MfdMount mount,
            params (AvIcon icon, string label)[] tabs)
        {
            Code = code;
            Title = title;
            Tabs = tabs;
            installer = new MfdPanelInstaller(code, rootName, left)
            {
                Host = (mount & MfdMount.Host) != 0,
                Wrap = (mount & MfdMount.Wrap) != 0,
                Plate = (mount & MfdMount.Plate) != 0,
                Clamp = (mount & MfdMount.NoClamp) == 0,
                PreferNative = (mount & MfdMount.PreferNative) != 0,
                Builder = Build,
                Installed = OnInstalled,
            };
        }

        public readonly string Code;
        public readonly string Title;
        protected readonly (AvIcon icon, string label)[] Tabs;
        public MfdRailInfo Rail { get; protected set; }
        protected string ShortName { set => installer.ShortName = value; }
        public string Key => installer.ShortName ?? Code;
        public ManualLogSource Log { get => installer.Log; set => installer.Log = value; }

        protected virtual float RefreshInterval => 0.25f;
        public virtual bool Enabled => true;
        public virtual bool ForegroundsMapLayer => false;

        public AvConsole Console { get; private set; }
        protected AvTabBar TabBar { get; private set; }
        public MFDScreen Screen => installer.Screen;
        public Button Bezel => installer.Bezel;
        public GameObject Root => installer.Root;
        public bool Failed => installer.Failed;

        public virtual bool Visible
        {
            get
            {
                if (Screen == null || !Screen.isActive) return false;
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                return map != null && map.maximizedMapCanvas != null && map.maximizedMapCanvas.isActiveAndEnabled;
            }
        }

        protected virtual RectTransform Build(RectTransform host, float height)
        {
            Console = AvConsole.Build(host, Key, Title, Mathf.Max(1, Tabs.Length), AvTokens.PanelWidth, height);
            if (Tabs.Length > 0) TabBar = Console.Tabs(Tabs);
            Compose(Console);
            Console.Finish();
            return null;
        }

        protected virtual void Compose(AvConsole console) { }
        public virtual void Refresh() { }
        protected virtual void Tick() { }
        protected virtual void Poll() { }
        protected virtual void OnInstalled() { }
        protected virtual void Clear() { }

        public void RefreshSoon() => nextRefresh = 0f;

        public virtual bool Open()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && !DynamicMap.mapMaximized) map.Maximize();
            if (Screen == null || Bezel == null) return false;
            if (!Screen.isActive) Bezel.onClick.Invoke();
            nextRefresh = 0f;
            return Screen.isActive;
        }

        public void Reset()
        {
            installer.Reset();
            Console = null;
            TabBar = null;
            nextRefresh = 0f;
            Clear();
        }

        internal void HostTick()
        {
            try
            {
                if (!Enabled)
                {
                    if (Screen != null && Screen.isActive) Screen.CloseScreen(Screen.transform.localPosition);
                    if (Root != null || Failed) Reset();
                    return;
                }
                Poll();
                if (!installer.Tick()) return;
                if (installer.Host && Bezel != null) Bezel.enabled = Bezel.interactable = true;
                Tick();
                float interval = RefreshInterval;
                if (interval <= 0f || !Visible || Time.unscaledTime < nextRefresh) return;
                nextRefresh = Time.unscaledTime + interval;
                Refresh();
            }
            catch (Exception e)
            {
                PatchGuard.Report("MfdPage." + Code, e);
            }
        }
    }

    internal static class MfdPages
    {
        private static readonly List<MfdPage> pages = new List<MfdPage>();

        public static void Add(MfdPage page)
        {
            if (page != null && !pages.Contains(page)) pages.Add(page);
        }

        public static void Remove(MfdPage page) => pages.Remove(page);

        public static MfdPage Find(string code)
        {
            for (int i = 0; i < pages.Count; i++)
                if (pages[i].Code == code || pages[i].Key == code) return pages[i];
            return null;
        }

        public static bool Open(string code)
        {
            MfdPage page = Find(code);
            return page != null && page.Open();
        }

        internal static bool HasForegroundMapLayer
        {
            get
            {
                for (int i = 0; i < pages.Count; i++)
                    if (pages[i].ForegroundsMapLayer) return true;
                return false;
            }
        }

        internal static void Tick()
        {
            for (int i = 0; i < pages.Count; i++) pages[i].HostTick();
        }

        internal static void ResetAll()
        {
            for (int i = 0; i < pages.Count; i++) pages[i].Reset();
        }
    }

    internal sealed class MfdPageHost : MonoBehaviour, ISceneService
    {
        private void Update() => MfdPages.Tick();
        public void ResetForScene() => MfdPages.ResetAll();
        private void OnDestroy() => MfdPages.ResetAll();
    }
}
