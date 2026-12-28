using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.State;

internal enum BoardLayout { Wide, Stack }

internal enum BoardDeclutter { Full, Lean, Minimal }

internal enum BoardScopeMode : byte { Manual = 0, Off = 1, Auto = 2 }

internal enum BoardPage { Threat, Shot, MissileCam, Approach, Wing, Strike, Dock, Objective, Systems, Cargo }

internal sealed class TacBoardProfile
{
    public Func<bool> GetEnabled;
    public Action<bool> SetEnabled;
    public Func<BoardLayout> GetLayout;
    public Action<BoardLayout> SetLayout;
    public Func<HudSpan> GetSpan;
    public Action<HudSpan> SetSpan;
    public Func<float> GetScale;
    public Action<float> SetScale;
    public Func<BoardDeclutter> GetDeclutter;
    public Action<BoardDeclutter> SetDeclutter;
    public Func<float> GetShade;
    public Action<float> SetShade;
    public Func<BoardScopeMode> GetScopeMode;
    public Action<BoardScopeMode> SetScopeMode;
    public Func<bool> GetShowStores;
    public Action<bool> SetShowStores;
    public Func<bool> GetPageMissileCam;
    public Action<bool> SetPageMissileCam;
    public Func<bool> GetShowLamps;
    public Action<bool> SetShowLamps;
    public Func<bool> GetShowGauges;
    public Action<bool> SetShowGauges;
    public Func<bool> GetShowTicker;
    public Action<bool> SetShowTicker;
    public Func<bool> GetShowSystems;
    public Action<bool> SetShowSystems;
    public Func<bool> GetSway;
    public Action<bool> SetSway;
    public Func<bool> GetCorners;
    public Action<bool> SetCorners;
    public Func<bool> GetCentreAlerts;
    public Action<bool> SetCentreAlerts;
    public Func<bool> GetArMissiles;
    public Action<bool> SetArMissiles;
    public Func<bool> GetArBeacons;
    public Action<bool> SetArBeacons;
    public Func<bool> GetHudFx;
    public Action<bool> SetHudFx;
    public Func<bool> GetBrow;
    public Action<bool> SetBrow;
    public Func<bool> GetArcs;
    public Action<bool> SetArcs;
    public Func<bool> GetBoot;
    public Action<bool> SetBoot;
    public Func<bool> GetReactive;
    public Action<bool> SetReactive;
    public Func<float> GetVisorSound;
    public Action<float> SetVisorSound;
    public Func<float> GetTextEdge;
    public Action<float> SetTextEdge;
    public Func<int> GetLook;
    public Action<int> SetLook;
    public Action OnResetToDefaults;
}

/// <summary>
/// Lets the settings page read and change the mod HUD's look, layout, scale, shade, gauges, lamps, scopes and visor effects
/// on the local player's machine.
/// </summary>
internal static class TacBoardState
{
    private static TacBoardProfile bound;

    public static bool Available => bound != null;

    public static void Bind(TacBoardProfile profile) => bound = profile;
    public static void Unbind() => bound = null;
    public static void ResetForScene() { }
    public static void ClearBindings() => Unbind();

    public static bool Enabled { get => bound?.GetEnabled != null && bound.GetEnabled(); set => bound?.SetEnabled?.Invoke(value); }
    public static BoardLayout Layout { get => bound?.GetLayout != null ? bound.GetLayout() : BoardLayout.Wide; set => bound?.SetLayout?.Invoke(value); }
    public static HudSpan Span { get => bound?.GetSpan != null ? bound.GetSpan() : HudSpan.Full; set => bound?.SetSpan?.Invoke(value); }
    public static float Scale { get => bound?.GetScale != null ? bound.GetScale() : 1f; set => bound?.SetScale?.Invoke(value); }
    public static BoardDeclutter Declutter { get => bound?.GetDeclutter != null ? bound.GetDeclutter() : BoardDeclutter.Full; set => bound?.SetDeclutter?.Invoke(value); }
    public static float Shade { get => bound?.GetShade != null ? bound.GetShade() : 0f; set => bound?.SetShade?.Invoke(value); }
    public static BoardScopeMode ScopeMode { get => bound?.GetScopeMode != null ? bound.GetScopeMode() : BoardScopeMode.Auto; set => bound?.SetScopeMode?.Invoke(value); }
    public static bool ShowStores { get => bound?.GetShowStores != null && bound.GetShowStores(); set => bound?.SetShowStores?.Invoke(value); }
    public static bool PageMissileCam { get => bound?.GetPageMissileCam != null && bound.GetPageMissileCam(); set => bound?.SetPageMissileCam?.Invoke(value); }
    public static bool ShowLamps { get => bound?.GetShowLamps != null && bound.GetShowLamps(); set => bound?.SetShowLamps?.Invoke(value); }
    public static bool ShowGauges { get => bound?.GetShowGauges != null && bound.GetShowGauges(); set => bound?.SetShowGauges?.Invoke(value); }
    public static bool ShowTicker { get => bound?.GetShowTicker != null && bound.GetShowTicker(); set => bound?.SetShowTicker?.Invoke(value); }
    public static bool ShowSystems { get => bound?.GetShowSystems != null && bound.GetShowSystems(); set => bound?.SetShowSystems?.Invoke(value); }
    public static bool Sway { get => bound?.GetSway != null && bound.GetSway(); set => bound?.SetSway?.Invoke(value); }
    public static bool Corners { get => bound?.GetCorners != null && bound.GetCorners(); set => bound?.SetCorners?.Invoke(value); }
    public static bool CentreAlerts { get => bound?.GetCentreAlerts != null && bound.GetCentreAlerts(); set => bound?.SetCentreAlerts?.Invoke(value); }
    public static bool ArMissiles { get => bound?.GetArMissiles != null && bound.GetArMissiles(); set => bound?.SetArMissiles?.Invoke(value); }
    public static bool ArBeacons { get => bound?.GetArBeacons != null && bound.GetArBeacons(); set => bound?.SetArBeacons?.Invoke(value); }
    public static bool HudFx { get => bound?.GetHudFx != null && bound.GetHudFx(); set => bound?.SetHudFx?.Invoke(value); }
    public static bool Brow { get => bound?.GetBrow != null && bound.GetBrow(); set => bound?.SetBrow?.Invoke(value); }
    public static bool Arcs { get => bound?.GetArcs != null && bound.GetArcs(); set => bound?.SetArcs?.Invoke(value); }
    public static bool Boot { get => bound?.GetBoot != null && bound.GetBoot(); set => bound?.SetBoot?.Invoke(value); }
    public static bool Reactive { get => bound?.GetReactive != null && bound.GetReactive(); set => bound?.SetReactive?.Invoke(value); }
    public static float VisorSound { get => bound?.GetVisorSound != null ? bound.GetVisorSound() : 0f; set => bound?.SetVisorSound?.Invoke(value); }
    public static float TextEdge { get => bound?.GetTextEdge != null ? bound.GetTextEdge() : 0f; set => bound?.SetTextEdge?.Invoke(value); }

    public static int Look { get => bound?.GetLook != null ? bound.GetLook() : -1; set => bound?.SetLook?.Invoke(value); }

    public static void ResetToDefaults() => bound?.OnResetToDefaults?.Invoke();
}
