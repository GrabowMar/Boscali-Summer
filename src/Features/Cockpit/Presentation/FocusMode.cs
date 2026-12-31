using BepInEx.Configuration;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using NuclearOption.MissionEditorScripts;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// One key takes the whole HUD away, the game's and the mod's, and leaves a faint dot where the nose points. The cockpit's own
/// instruments, the sounds and every menu the pilot opens stay. The quick map hides it the same way while it is open. Runs after the game's glass (order 3) and before all that draws on it.
/// </summary>
[DefaultExecutionOrder(4)]
internal sealed class FocusMode : MonoBehaviour, ISceneService
{
    private const float DotR = 2.5f, DotAlpha = 0.5f;

    private ConfigEntry<KeyCode> key;
    private bool on, dotted;
    private Aircraft flown;
    private Canvas flat, feed;
    private AvHudHost host;
    private GlassPen dot;

    public void Configure(ConfigEntry<KeyCode> focusKey) => key = focusKey;

    public void ResetForScene()
    {
        on = false;
        flown = null;
        Apply(false);
    }

    private void OnDisable() => ResetForScene();

    private void OnDestroy()
    {
        dot?.Destroy();
        host?.Destroy();
    }

    private void Update()
    {
        if (key == null || Application.isBatchMode) return;
        // A new or lost aircraft always starts with its HUD.
        if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled) aircraft = null;
        if (aircraft != flown) { flown = aircraft; on = false; }
        if (flown != null && !GameplayUI.GameIsPaused && !DynamicMap.mapMaximized && !UnitControlState.IsPossessing && !InputFieldChecker.InsideInputField && ForeignMods.KeyDown(key.Value))
        {
            on = !on;
            VisorSound.Play(on ? VisorClip.Hide : VisorClip.Show);
        }
        bool map = flown != null && MapTool.QuickMapActive;
        Apply(HudCurtain.Hides(on, map, map && Hunted(), UnitControlState.IsPossessing), map);
    }

    private bool Hunted()
    {
        MissileWarning warning = flown.GetMissileWarningSystem();
        return warning != null && warning.knownMissiles != null && warning.knownMissiles.Count > 0;
    }

    private void Apply(bool hide, bool map = false)
    {
        CockpitOverlayGate.Focus = hide;
        dotted = hide && !map;
        FlightHud hud = SceneSingleton<FlightHud>.i;
        Off(ref flat, hide && hud != null ? hud.canvas : null);
        // Whoever types a message wants to see it, and the quick map leaves room for the messages.
        MessageUI messages = SceneSingleton<MessageUI>.i;
        Off(ref feed, dotted && !InputFieldChecker.InsideInputField && messages != null && messages.messageBackground != null ? messages.messageBackground.GetComponentInParent<Canvas>() : null);
        if (!dotted) host?.SetVisible(false);
    }

    private static void Off(ref Canvas held, Canvas now)
    {
        if (held != now)
        {
            if (held != null) held.enabled = true;
            held = now;
        }
        if (held != null && held.enabled) held.enabled = false;
    }

    private void LateUpdate()
    {
        if (!CockpitOverlayGate.Focus) return;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        bool flying = HudGlass.Up(out _);
        // The game switches its HUD camera on again every frame.
        if (flying) glass.HUDOverlayCamera.enabled = false;
        if (dotted) Dot(flying, glass);
    }

    private void Dot(bool flying, PhysicalHUDRoot glass)
    {
        Camera cam = flying ? glass.MainCamera : null;
        Vector3 at = cam != null ? cam.WorldToScreenPoint(glass.HUDCenter.position) : default;
        bool seen = at.z > 0f;
        if (seen && host == null) host = AvHudHost.Create("Boscali / Focus", transform, 2);
        host?.SetVisible(seen);
        if (!seen || !GlassPen.Ready(ref dot, host.Data, "Dot", flat: true)) return;
        host.RefreshLikeGlass();
        float px = HudGlass.Height / Mathf.Max(1, Screen.height);
        dot.Place(at.x * px, (Screen.height - at.y) * px, 1f);
        dot.Begin();
        dot.Disc(0f, 0f, DotR + 1.5f, ScopeTone.Bg, 0.5f * DotAlpha);
        dot.Disc(0f, 0f, DotR, ScopeTone.White, DotAlpha);
        dot.End();
    }
}
