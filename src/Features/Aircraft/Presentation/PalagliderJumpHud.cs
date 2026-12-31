using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What a jumper has instead of instruments: the keys for the first seconds, a small line with height and speed, and the word that
// it is time for the canopy. It only ever warns.
internal sealed class PalagliderJumpHud : MonoBehaviour
{
    private const int SortingOrder = 31000;
    private const float HintSeconds = 14f, FlareBelow = 25f;
    private static readonly Color Ink = new Color(.95f, .94f, .9f, 1f), Soon = new Color(1f, .74f, .30f, 1f), Now = new Color(1f, .36f, .26f, 1f);

    private TextMeshProUGUI keys, line, call;
    private string openKey = "";
    private string openCall = "";
    private ulong lineHash;
    private float shownAt, readAt;
    private bool flying;

    internal static PalagliderJumpHud Create()
    {
        var hud = new GameObject("BoscaliSummer.PalagliderJumpHud", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)).AddComponent<PalagliderJumpHud>();
        hud.Build();
        return hud;
    }

    private void Build()
    {
        Canvas canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        CanvasScaler scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        openKey = Key("Eject");
        openCall = openKey + "   OPEN CANOPY";
        call = Text("Call", AvTextRole.Head, 30f, TextAlignmentOptions.Center, new Vector2(.5f, 0f), new Vector2(0f, 250f));
        line = Text("Line", AvTextRole.Label, 20f, TextAlignmentOptions.Center, new Vector2(.5f, 0f), new Vector2(0f, 92f));
        keys = Text("Keys", AvTextRole.Label, 16f, TextAlignmentOptions.BottomLeft, Vector2.zero, new Vector2(48f, 44f));
        keys.characterSpacing = 4f;
        Hint("STICK  STEER     PULL  SLOWER     PUSH  DIVE     " + openKey + "  OPEN CANOPY     " + Key("Switch View") + "  VIEW");
    }

    private static string Key(string action)
    {
        Rewired.ActionElementMap bound = GameManager.playerInput.controllers.maps.GetFirstElementMapWithAction(action, false);
        return bound != null ? bound.elementIdentifierName.ToUpperInvariant() : "[" + action.ToUpperInvariant() + "]";
    }

    private void Hint(string text)
    {
        keys.text = text;
        shownAt = Time.unscaledTime;
    }

    private TextMeshProUGUI Text(string name, AvTextRole role, float size, TextAlignmentOptions align, Vector2 anchor, Vector2 at)
    {
        TextMeshProUGUI text = AvText.Make((RectTransform)transform, name, role, "", align, false);
        AvText.Size(text, size);
        text.richText = text.raycastTarget = false;
        text.color = Ink;
        text.outlineWidth = .2f;
        text.outlineColor = new Color32(0, 0, 0, 170);
        RectTransform rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = at;
        rect.sizeDelta = new Vector2(1500f, 44f);
        return text;
    }

    internal void Frame(WingsuitFlight flight, float height, float sink, float air, bool show)
    {
        if (!flying && flight.Open >= .85f)
        {
            flying = true;
            Hint("STICK LEFT / RIGHT  TURN     STICK BACK  BRAKE AND FLARE");
        }
        int alarm = flight.Pulled || flight.Airborne < 1f ? 0 : WingsuitFlight.Alarm(height, sink);
        if (Time.unscaledTime >= readAt)
        {
            readAt = Time.unscaledTime + .2f;
            using (var sb = ZString.CreateStringBuilder())
            {
                sb.Append(UnitConverter.AltitudeReading(height));
                sb.Append("     ");
                sb.Append(UnitConverter.SpeedReading(air));
                AvZString.Set(line, sb.AsArraySegment(), ref lineHash);
            }
            AvText.Set(call, alarm > 0 ? openCall : flying && height < FlareBelow ? "STICK BACK   FLARE" : "");
        }
        keys.alpha = show ? Mathf.Clamp01((HintSeconds - Time.unscaledTime + shownAt) / 2f) * .7f : 0f;
        line.alpha = show ? .75f : 0f;
        call.color = alarm == 2 ? Now : alarm == 1 ? Soon : Ink;
        call.alpha = !show ? 0f : alarm == 2 ? .7f + .3f * Mathf.Sin(Time.unscaledTime * 14f) : .9f;
    }
}
