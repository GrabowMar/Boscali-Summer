using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// The top-right pill: FEED shows or hides the feed card, HIDE CARDS clears every card off the map.
internal static class MfdColumnFold
{
    private const string Name = "NOAvionics.CardToggles";
    private const float Pad = 8f, KeyHeight = 32f, FeedWidth = 76f, CardsWidth = 124f, KeyGap = 4f;
    private const float Width = Pad * 2f + FeedWidth + KeyGap + CardsWidth;

    private static RectTransform pill;
    private static AvFrame plate;
    private static AvControl feed, cards;
    private static MFDScreen stowed;

    internal static bool Folded { get; private set; } = true;
    internal static bool CardsHidden { get; private set; }

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        if (pill == null || pill.parent != canvas.transform) Build(canvas);
        pill.anchorMin = pill.anchorMax = new Vector2(0.5f, 0.5f);
        pill.pivot = new Vector2(0f, 1f);
        pill.sizeDelta = new Vector2(Width, MfdLayout.BarHeight);
        pill.anchoredPosition = new Vector2(columns.Corner.xMax - Width, columns.Corner.y);
        if (!pill.gameObject.activeSelf) pill.gameObject.SetActive(true);
        pill.SetAsLastSibling();
        MfdChromeLay.PaintGlass(plate);
        Sync();
    }

    private static void Build(Canvas canvas)
    {
        Reset();
        pill = AvLay.Child((RectTransform)canvas.transform, Name);
        AvLay.Nest(pill, true);
        plate = MfdChromeLay.Glass(pill, "Plate");
        AvLay.Fill(plate.rectTransform);
        plate.raycastTarget = true;
        feed = Key("FEED", ToggleFeed, Pad, FeedWidth,
            "Show or hide the feed card: kills, captures, chat, the radio and the wire.");
        cards = Key("HIDE CARDS", ToggleCards, Pad + FeedWidth + KeyGap, CardsWidth,
            "Clear every card off the map to see all of it; SHOW CARDS (or any page key) brings them back.");
        MapUiPointer.Register(pill);
    }

    private static AvControl Key(string label, System.Action onClick, float x, float width, string help)
    {
        AvControl control = AvControl.Make(pill, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet));
        MfdChromeLay.Place(control.Rect, new Rect(x, -Pad, width, KeyHeight));
        control.SingleLine();
        control.Bracket = 0f;
        control.Help = help;
        return control;
    }

    private static void Sync()
    {
        if (feed == null) return;
        feed.Latched = !MfdFieldLog.Hidden && !CardsHidden;
        feed.Interactable = !CardsHidden;
        cards.Label = CardsHidden ? "SHOW CARDS" : "HIDE CARDS";
        cards.Latched = CardsHidden;
    }

    private static void ToggleFeed()
    {
        MfdFieldLog.Hidden = !MfdFieldLog.Hidden;
        MfdRailPatch.ReLayoutNow();
    }

    private static void ToggleCards()
    {
        if (CardsHidden) Unfold(true);
        else
        {
            CardsHidden = true;
            Fold();
        }
    }

    internal static void Toggle()
    {
        if (Folded) Unfold(true);
        else Fold();
    }

    internal static void Fold(MFDScreen screen = null)
    {
        stowed = screen != null ? screen : MfdSinglePanelPatch.ActiveScreen;
        Folded = true;
        if (stowed != null && stowed.isActive) stowed.CloseScreen(Screen.width * Vector3.left);

        MfdSinglePanelPatch.Reset();
        MfdRailPatch.ReLayoutNow();
    }

    internal static void Unfold(bool reopen)
    {
        CardsHidden = false;
        if (!Folded)
        {
            MfdRailPatch.ReLayoutNow();
            return;
        }
        Folded = false;
        MFDScreen back = reopen ? stowed : null;
        stowed = null;
        if (back != null && !back.isActive && MfdPanelDock.IsDocked(back))
        {
            back.ShowScreen(Vector3.zero);
            MfdSinglePanelPatch.Adopt(back);
        }
        MfdRailPatch.ReLayoutNow();
    }

    internal static void Hide()
    {
        if (pill != null && pill.gameObject.activeSelf) pill.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        if (pill != null)
        {
            MapUiPointer.Unregister(pill);
            Object.Destroy(pill.gameObject);
        }
        pill = null;
        plate = null;
        feed = cards = null;
        stowed = null;
    }
}
