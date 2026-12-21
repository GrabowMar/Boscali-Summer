using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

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
    private bool wasVisible;
    private float nextBgTick;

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

    public AvConsole Console { get; protected set; }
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
        // Pages unsubscribe from the live console in Clear, before the installer removes its screen.
        try { Clear(); }
        finally
        {
            Console?.Unregister();
            Console = null;
            TabBar = null;
            nextRefresh = 0f;
            wasVisible = false;
            nextBgTick = 0f;
            installer.Reset();
        }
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
            float now = Time.unscaledTime;
            bool visible = Visible;
            if (!visible)
            {
                if (wasVisible)
                {
                    wasVisible = false;
                    nextBgTick = now + 0.5f;
                    Tick();
                }
                else if (now >= nextBgTick)
                {
                    nextBgTick = now + 0.5f;
                    if (installer.Host && Bezel != null && (!Bezel.enabled || !Bezel.interactable))
                        Bezel.enabled = Bezel.interactable = true;
                    Tick();
                }
                return;
            }
            if (!wasVisible)
            {
                wasVisible = true;
                nextRefresh = 0f;
            }
            if (installer.Host && Bezel != null && (!Bezel.enabled || !Bezel.interactable))
                Bezel.enabled = Bezel.interactable = true;
            Tick();
            float interval = RefreshInterval;
            if (interval <= 0f || now < nextRefresh) return;
            nextRefresh = now + interval;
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

    internal static bool AnyOpenOrClosing
    {
        get
        {
            if (DynamicMap.mapMaximized) return true;
            for (int i = 0; i < pages.Count; i++)
                if (pages[i].Screen != null && pages[i].Screen.isActive) return true;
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
    private int activeTaskId;
    private int idleTaskId;
    private bool wasMapActive;

    private void Awake()
    {
        UiScheduler scheduler = gameObject.GetComponent<UiScheduler>();
        if (scheduler == null) scheduler = gameObject.AddComponent<UiScheduler>();
        BoscaliSummer.Core.Lifecycle.SceneLifecycle lifecycle = gameObject.GetComponent<BoscaliSummer.Core.Lifecycle.SceneLifecycle>();
        if (lifecycle != null) lifecycle.Register("core", scheduler, 47);
    }

    private void OnEnable()
    {
        UiScheduler scheduler = UiScheduler.Ensure();
        if (activeTaskId == 0)
            activeTaskId = scheduler.Register(UiScheduleTier.Custom, TickActive, ShouldTickActive, 0f, persistent: true);
        if (idleTaskId == 0)
            idleTaskId = scheduler.Register(UiScheduleTier.Slow, TickIdle, () => !ShouldTickActive() && SceneSingleton<DynamicMap>.i != null, 0.5f, persistent: true);
    }

    private bool ShouldTickActive()
    {
        bool active = MfdPages.AnyOpenOrClosing;
        if (active) { wasMapActive = true; return true; }
        if (wasMapActive) { wasMapActive = false; return true; }
        return false;
    }

    private static void TickActive()
    {
        AvConsole.ParkHidden();
        MfdPages.Tick();
    }

    private static void TickIdle()
    {
        AvConsole.ParkHidden();
        MfdPages.Tick();
    }

    private void OnDisable()
    {
        if (UiScheduler.Instance != null)
        {
            UiScheduler.Instance.Unregister(activeTaskId);
            UiScheduler.Instance.Unregister(idleTaskId);
        }
        activeTaskId = 0;
        idleTaskId = 0;
    }

    public void ResetForScene()
    {
        wasMapActive = false;
        MfdPages.ResetAll();
        HudLayer.ResetScene();
        AvLabelPool.ClearCache();
    }

    private void OnDestroy()
    {
        OnDisable();
        MfdPages.ResetAll();
        HudLayer.Teardown();
        AvConsole.ClearRegistry();
        AvLabelPool.ClearCache();
        BoscaliSummer.Core.Game.MfdBezel.ClearBoundButtons();
    }
}
