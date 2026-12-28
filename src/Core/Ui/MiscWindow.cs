using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The free-standing MISC / EXTRAS window opened with the MISC menu key (F7 by default) without the map; closes on Esc, on
/// the same key, or when the mission start screen appears.
/// </summary>
internal sealed class MiscWindow : MonoBehaviour, ISceneService
{
    private const float TitleHeight = 30f;
    private const float Pad = 8f;
    private const float WindowWidth = AvTokens.PanelWidth + Pad * 2f;
    private const float WindowHeight = 820f;
    private const float ConsoleHeight = WindowHeight - TitleHeight - Pad * 2f;
    private const int SortingOrder = 260;

    private readonly WindowInput input = new WindowInput();
    private ConfigEntry<KeyCode> toggleKey;
    private AvWindow window;
    private RectTransform consoleHost;
    private AvConsole console;
    private int builtRevision = -1;

    internal static MiscWindow Active { get; private set; }

    internal void Configure(ConfigEntry<KeyCode> key) => toggleKey = key;

    private void OnEnable() => Active = this;

    public void ResetForScene()
    {
        Close();
        DestroyWindow();
    }

    private void OnDisable() => input.Force();

    private void OnDestroy()
    {
        input.Force();
        DestroyWindow();
        if (Active == this) Active = null;
    }

    private void Update()
    {
        input.Tick();
        if (toggleKey == null || Application.isBatchMode) return;
        if (MissionPrompt.Active != null || MiscTabRegistry.Tabs.Count == 0)
        {
            if (window != null && window.Visible) Close();
            return;
        }

        if (window != null && window.Visible)
        {
            if (builtRevision != MiscTabRegistry.Revision) RebuildConsole();

            if (Input.GetKeyDown(KeyCode.Escape) ||
                (!InputFieldChecker.InsideInputField && KeyPressed()))
            {
                Close();
                return;
            }

            input.Keep();
            input.Pointer(window.Root, Input.mousePosition, Input.GetMouseButtonDown(0));
            return;
        }

        if (!InputFieldChecker.InsideInputField && KeyPressed())
            Open();
    }

    private bool KeyPressed()
    {
        KeyCode key = toggleKey.Value;
        return key != KeyCode.None && Input.GetKeyDown(key);
    }

    internal void Open()
    {
        if (MiscTabRegistry.Tabs.Count == 0 || (window != null && window.Visible)) return;
        EnsureWindow();
        if (window == null) return;
        if (console == null || builtRevision != MiscTabRegistry.Revision)
            RebuildConsole();
        window.Show();
        MapControlRects.Register(window.Root);
        input.Take();
    }

    internal void Close()
    {
        if (window == null || !window.Visible) return;
        MapControlRects.Unregister(window.Root);
        window.Hide();
        input.GiveBack();
    }

    private void EnsureWindow()
    {
        if (window != null) return;
        window = AvWindow.Build(transform, "misc-extras", MfdStrings.Extras.MiscExtras, WindowWidth, WindowHeight, SortingOrder);
        window.Closed += OnWindowClosed;
        window.FocusScope.OnPrevPage = () => console?.StepPage(-1);
        window.FocusScope.OnNextPage = () => console?.StepPage(1);
        // The embedded console already provides a live footer for the selected page.
        window.Footer.SetShown(false);
        consoleHost = AvLay.Child(window.Root, "MiscConsoleHost");
        AvLay.Place(consoleHost, Pad, TitleHeight + Pad, AvTokens.PanelWidth, ConsoleHeight);
    }

    private void RebuildConsole()
    {
        if (consoleHost == null) return;
        console?.Unregister();
        for (int i = consoleHost.childCount - 1; i >= 0; i--)
            Destroy(consoleHost.GetChild(i).gameObject);
        console = null;

        console = MiscConsoleBuilder.Build(consoleHost, "", ConsoleHeight, finish: true);
        builtRevision = MiscTabRegistry.Revision;
    }

    private void OnWindowClosed()
    {
        MapControlRects.Unregister(window.Root);
        input.GiveBack();
    }

    private void DestroyWindow()
    {
        console?.Unregister();
        if (window != null)
        {
            window.Closed -= OnWindowClosed;
            window.Hide();
            if (window.Root != null) Destroy(window.Root.gameObject);
            window = null;
        }
        consoleHost = null;
        console = null;
        builtRevision = -1;
    }
}
