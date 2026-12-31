using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>Fuzzball's scoreboard at the top centre: both scores and the clock, and one line when something needs saying.</summary>
internal sealed class FuzzballHud : ITickRunner, ISceneService, System.IDisposable
{
    private const int Order = 230;   // over the game HUD, under the live editor
    private const float Width = 460f, ScoreHeight = 32f, LineHeight = 24f, Refresh = 0.2f, CalloutSeconds = 3f, GoalSeconds = 8f;
    private static readonly Color Gold = new Color(1f, 0.8f, 0.25f);

    private GamemodeRuntime runtime;
    private Transform hostParent;
    private AvHudHost layer;
    private RectTransform plate, linePlate;
    private TMP_Text score, line;
    private float nextRefresh, calloutUntil, outsideSince = -1f;
    private string callout, colour0, colour1;
    private int kills, shownLeft = -1, shown0, shown1;
    private GamemodePhase shownPhase;
    private Aircraft plane;

    public void Configure(GamemodeRuntime owner, Transform parent = null)
    {
        runtime = owner;
        hostParent = parent;
    }

    public void ResetForScene()
    {
        layer?.Destroy();
        layer = null;
        callout = colour0 = colour1 = null;
        kills = 0;
        shownLeft = -1;
        plane = null;
        outsideSince = -1f;
    }

    public void Dispose() => ResetForScene();

    public void Tick(float dt)
    {
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + Refresh;
        if (runtime == null || !MissionManager.IsRunning || GamemodeRuntime.Kind != GameModeKind.Fuzzball ||
            runtime.Current.Mode != GameModeKind.Fuzzball)
        {
            layer?.SetVisible(false);
            return;
        }
        if (layer == null) Build();
        layer.SetVisible(true);
        if (layer.Refresh(1f)) Place();
        GamemodeStatus status = runtime.Current;
        GameManager.GetLocalAircraft(out Aircraft local);
        Watch(status, local);

        int left = Mathf.CeilToInt(status.Remaining);
        if (left != shownLeft || status.Score0 != shown0 || status.Score1 != shown1 || status.Phase != shownPhase)
        {
            shownLeft = left; shown0 = status.Score0; shown1 = status.Score1; shownPhase = status.Phase;
            colour0 ??= Colour(SideNames.Bdf);
            colour1 ??= Colour(SideNames.Pala);
            AvText.Set(score, "<color=#" + colour0 + ">BDF " + status.Score0 + "</color>     " +
                (status.Phase == GamemodePhase.Finished ? "FINAL" : left / 60 + ":" + (left % 60).ToString("00")) +
                "     <color=#" + colour1 + ">" + status.Score1 + " PALA</color>");
        }

        Color ink = AvInk.Ink;
        string text = null;   // nothing to say in a normal fight: the line and its plate are gone
        if (status.Phase == GamemodePhase.Finished)
        {
            text = (status.Winner < 0 ? "DRAW" : (status.Winner == 0 ? "BDF" : "PALA") + " WINS") + "   -   NEXT ROUND IN " + left;
            ink = Gold;
        }
        else if (outsideSince >= 0f)
        {
            text = "TURN BACK TO THE FIGHT   -   " + Mathf.CeilToInt(Mathf.Max(0f, FuzzballRules.OutsideSeconds - (Time.time - outsideSince)));
            ink = AvInk.Hostile;
        }
        else if (local == null || local.disabled)
            text = ReferenceEquals(plane, null) ? "PICK A PLANE AT YOUR AIRFIELD" : "NEXT PLANE ...";   // a plane the game has removed is still not null
        else if (callout != null && Time.unscaledTime < calloutUntil) { text = callout; ink = Gold; }
        else if (left > GamemodeRules.FuzzballSeconds - GoalSeconds)
            text = "FIRST TO " + GamemodeRules.FuzzballKillTarget + " KILLS   -   SHOOT DOWN EVERY ENEMY";
        bool showLine = text != null;
        if (linePlate.gameObject.activeSelf != showLine) linePlate.gameObject.SetActive(showLine);
        if (line.gameObject.activeSelf != showLine) line.gameObject.SetActive(showLine);
        if (!showLine) return;
        AvText.Set(line, text);
        AvBind.Color(line, ink);
    }

    // What the status does not say: a new plane under you, a kill of your own, and leaving the arena.
    private void Watch(GamemodeStatus status, Aircraft local)
    {
        if (local != null && !ReferenceEquals(local, plane))
        {
            if (plane != null && local.definition != null && local.definition.unitName != null) Say("NOW FLYING " + local.definition.unitName.ToUpperInvariant());
            plane = local;
        }
        if (status.Kills > kills) Say(status.Streak > 1 ? "SPLASH!   " + status.Streak + " IN A ROW" : "SPLASH!");
        kills = status.Kills;
        bool outside = local != null && !local.disabled && FuzzballFlight.Outside(local.transform.position);
        outsideSince = !outside ? -1f : outsideSince < 0f ? Time.time : outsideSince;
    }

    private void Say(string text)
    {
        callout = text;
        calloutUntil = Time.unscaledTime + CalloutSeconds;
    }

    private static string Colour(string faction)
    {
        FactionHQ hq = FactionRegistry.HqFromName(faction);
        return ColorUtility.ToHtmlStringRGB(hq != null && hq.faction != null ? Color.Lerp(hq.faction.color, Color.white, 0.2f) : Color.white);
    }

    private void Build()
    {
        layer = AvHudHost.Create("FuzzballScoreboard", hostParent, Order);
        plate = AvLay.Solid(layer.Static, "Plate", new Color(0f, 0f, 0f, 0.55f)).rectTransform;
        linePlate = AvLay.Solid(layer.Static, "LinePlate", new Color(0f, 0f, 0f, 0.55f)).rectTransform;
        score = AvText.Make(layer.Data, "Score", AvTextRole.Headline, "", TextAlignmentOptions.Center);
        AvText.Size(score, 26f);
        line = AvText.Make(layer.Data, "Line", AvTextRole.Head, "", TextAlignmentOptions.Center);
    }

    // Both rows sit above the warning banners' lane: they cover neither a missile warning nor the heading tape.
    private void Place()
    {
        Vector2 canvas = new Vector2(Screen.width, Screen.height) / layer.ScaleFactor;
        float x = (canvas.x - Width) * 0.5f;
        float lineY = canvas.y * (1f - HudGlass.Plan.Lane.Y / HudGlass.Height) + 2f, scoreY = lineY + LineHeight + 4f;
        AvHudHost.Place(plate, x, scoreY, Width, ScoreHeight);
        AvHudHost.Place(score.rectTransform, x, scoreY, Width, ScoreHeight);
        AvHudHost.Place(linePlate, x, lineY, Width, LineHeight);
        AvHudHost.Place(line.rectTransform, x, lineY, Width, LineHeight);
    }
}
