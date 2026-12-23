using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>Fuzzball's scoreboard at the top centre: both scores, the clock, and one line that says what now.</summary>
internal sealed class FuzzballHud : MonoBehaviour, ISceneService
{
    private const int Order = 230;   // over the game HUD, under the live editor
    private const float Width = 460f, ScoreHeight = 36f, LineHeight = 24f, Refresh = 0.2f, CalloutSeconds = 3f;
    private static readonly Color Gold = new Color(1f, 0.8f, 0.25f);

    private GamemodeRuntime runtime;
    private AvHudHost layer;
    private RectTransform plate;
    private TMP_Text score, line;
    private float nextRefresh, calloutUntil, outsideSince = -1f;
    private string callout, colour0, colour1;
    private int kills, shownLeft = -1, shown0, shown1;
    private GamemodePhase shownPhase;
    private Aircraft plane;

    public void Configure(GamemodeRuntime owner) => runtime = owner;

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

    private void OnDestroy() => ResetForScene();

    private void Update()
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
            colour0 ??= Colour("Boscali");
            colour1 ??= Colour("Primeva");
            AvText.Set(score, "<color=#" + colour0 + ">BDF " + status.Score0 + "</color>     " +
                (status.Phase == GamemodePhase.Finished ? "FINAL" : left / 60 + ":" + (left % 60).ToString("00")) +
                "     <color=#" + colour1 + ">" + status.Score1 + " PALA</color>");
        }

        Color ink = AvInk.Ink;
        string text;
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
            text = plane == null ? "PICK A PLANE AT YOUR AIRFIELD" : "NEXT PLANE ...";
        else if (callout != null && Time.unscaledTime < calloutUntil) { text = callout; ink = Gold; }
        else text = "FIRST TO " + GamemodeRules.FuzzballKillTarget + " KILLS   -   SHOOT DOWN EVERY ENEMY";
        AvText.Set(line, text);
        line.color = ink;
    }

    // What the status does not say: a new plane under you, a kill of your own, and leaving the arena.
    private void Watch(GamemodeStatus status, Aircraft local)
    {
        if (local != null && !ReferenceEquals(local, plane))
        {
            if (plane != null) Say("NOW FLYING " + local.definition.unitName.ToUpperInvariant());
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
        layer = AvHudHost.Create("FuzzballScoreboard", transform, Order);
        plate = AvLay.Solid(layer.Static, "Plate", new Color(0f, 0f, 0f, 0.55f)).rectTransform;
        score = AvText.Make(layer.Data, "Score", AvTextRole.Headline, "", TextAlignmentOptions.Center);
        AvText.Size(score, 28f);
        line = AvText.Make(layer.Data, "Line", AvTextRole.Head, "", TextAlignmentOptions.Center);
    }

    // Under the game's top bar, over the heading tape.
    private void Place()
    {
        Vector2 canvas = new Vector2(Screen.width, Screen.height) / layer.ScaleFactor;
        float x = (canvas.x - Width) * 0.5f, y = canvas.y - (TopCentre.LineTop - 30f) - ScoreHeight - LineHeight;
        AvHudHost.Place(plate, x, y, Width, ScoreHeight + LineHeight);
        AvHudHost.Place(line.rectTransform, x, y, Width, LineHeight);
        AvHudHost.Place(score.rectTransform, x, y + LineHeight, Width, ScoreHeight);
    }
}
