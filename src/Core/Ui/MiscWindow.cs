using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class MiscWindow : MonoBehaviour, ISceneService
{
    private const float TitleHeight = 30f;
    private const float Pad = 8f;
    private const float WindowWidth = AvTokens.PanelWidth + Pad * 2f;
    private const float WindowHeight = 820f;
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
        if (MissionPrompt.Active != null)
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
        if (window != null && window.Visible) return;
        EnsureWindow();
        if (window == null) return;
        if (console == null || builtRevision != MiscTabRegistry.Revision)
            RebuildConsole();
        UpdateFooter();
        window.Show();
        input.Take();
    }

    internal void Close()
    {
        if (window == null || !window.Visible) return;
        window.Hide();
        input.GiveBack();
    }

    private void EnsureWindow()
    {
        if (window != null) return;
        window = AvWindow.Build(transform, "misc-extras", "MISC  /  EXTRAS", WindowWidth, WindowHeight, SortingOrder);
        window.Closed += OnWindowClosed;
        window.CloseControl.Help = "Close (Esc)";
        consoleHost = AvLay.Child(window.Root, "MiscConsoleHost");
        float consoleHeight = WindowHeight - TitleHeight - AvGridTokens.Footer - Pad * 2f;
        AvLay.Place(consoleHost, Pad, TitleHeight + Pad, AvTokens.PanelWidth, consoleHeight);
        UpdateFooter();
    }

    private void RebuildConsole()
    {
        if (consoleHost == null) return;
        for (int i = consoleHost.childCount - 1; i >= 0; i--)
            Destroy(consoleHost.GetChild(i).gameObject);
        console = null;

        float consoleHeight = WindowHeight - TitleHeight - AvGridTokens.Footer - Pad * 2f;
        console = MiscConsoleBuilder.Build(consoleHost, "", consoleHeight, finish: true);
        builtRevision = MiscTabRegistry.Revision;
    }

    private void UpdateFooter()
    {
        if (window == null) return;
        KeyCode key = toggleKey != null ? toggleKey.Value : KeyCode.None;
        string closeHint = key != KeyCode.None ? "Press Esc or " + key + " to close." : "Press Esc to close.";
        window.Footer.Set("MISC / EXTRAS  ·  " + closeHint);
    }

    private void OnWindowClosed() => input.GiveBack();

    private void DestroyWindow()
    {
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
