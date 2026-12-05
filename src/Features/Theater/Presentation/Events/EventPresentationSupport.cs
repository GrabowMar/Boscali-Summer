using System;
using BoscaliSummer.Features.Theater.Domain.Nation;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.Theater.Presentation.Events;

internal sealed class CabinetDispatch
{
    internal static CabinetDispatch Active { get; set; }

    public CabinetCard Card { get; private set; }
    private Action<int> pick;

    public void Show(CabinetCard card, Action<int> onPick)
    {
        Card = card;
        pick = onPick;
    }

    public void Close(int serial)
    {
        if (Card != null && Card.Serial == serial) { Card = null; pick = null; }
    }

    public void Choose(int option)
    {
        if (Card != null && Card.Chosen < 0) pick?.Invoke(option);
    }

    public bool Waiting => Card != null && Card.Chosen < 0;
}

internal sealed class EventAlertTone
{
    private const float Interval = 8f;

    private readonly AudioSource source;
    private float nextAllowed;

    public EventAlertTone(Transform parent)
    {
        var host = new GameObject("BoscaliEventAlertTone");
        host.transform.SetParent(parent, false);
        source = host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0.3f;
    }

    public void Play()
    {
        AudioClip clip = SfxClips.Get("master-caution");
        if (source == null || clip == null || Time.unscaledTime < nextAllowed) return;
        nextAllowed = Time.unscaledTime + Interval;
        if (source.outputAudioMixerGroup == null && SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
        source.PlayOneShot(clip);
    }
}

internal sealed class EventDocEntry
{
    internal string Code { get; }
    internal string Title { get; }
    internal string Body { get; }

    internal EventDocEntry(string code, string title, string body)
    {
        Code = code;
        Title = title;
        Body = body;
    }
}

internal static class EventDocs
{
    internal static readonly EventDocEntry[] World =
    {
        new EventDocEntry("DIRECTORATE / 01", "THE FIELD DESK",
            "A cockpit receives the last sentence of a much longer report. Before a dispatch reaches the wire, a convoy clerk has counted the missing trucks, an airbase has revised its stores, and somebody in the rear has decided whose signature can move the reserve. The directorate keeps those fragments together. Its brief tells crews what changed; its archive keeps the reasons close enough to examine."),
        new EventDocEntry("DIRECTORATE / 02", "THE PRICE OF DISTANCE",
            "A support request is a route through fuel, roads, spare parts, crews and permission. The price on the cockpit display compresses all of them into one number. Bad weather can slow the next request without changing that price. A freight shock can raise the price while aircraft remain ready. Neither signal tells the whole story alone."),
        new EventDocEntry("DIRECTORATE / 03", "BASES ARE VOTES",
            "Airbases are the visible ledger of the ground war. A strip holds more than a runway: it anchors repair crews, stores and the chance to keep aircraft in the fight. The event director watches custody of ground bases when judging whether the theater has tipped far enough for an extraordinary intervention. A carrier is not a ground base."),
        new EventDocEntry("DIRECTORATE / 04", "THE PUBLIC SIGNAL",
            "A rumor can travel faster than a tanker. In the rear, speeches, censorship, bond drives and sanctions alter what the public believes the war can afford. At the front, that pressure arrives as a changing requisition price, a treasury order or a timed field dispatch. The archive records the message crews heard, never a claim that every rumor came true."),
        new EventDocEntry("DIRECTORATE / 05", "THE CONVOY CLOCK",
            "A supply column does not materialize because a dispatch says one was requested. It needs an available mission group and a funded route. When a theater order clears those conditions, the host queues the existing convoy system. If the route cannot be paid for or the mission has no ready group, the order remains a line in the log, not a ghost vehicle on the road."),
    };

    internal static readonly EventDocEntry[] Guide =
    {
        new EventDocEntry("FIELD MANUAL / 01", "READING A DISPATCH",
            "Only one world event is live at a time. Its target, price factor and support reset factor are separate readouts. The event clock counts mission time; a super-event may carry additional timed orders. An event runs its course; there is nothing to answer, only a price to plan around."),
        new EventDocEntry("FIELD MANUAL / 02", "THE EVENT LOG",
            "The log is a bounded local record of completed events in this mission. It is newest first and is not backfilled for a pilot who joins late. A fresh scene clears it. The dossier library is different: it describes authored theater scenarios and can be read even while the director is quiet."),
        new EventDocEntry("FIELD MANUAL / 03", "RECOGNITION CARDS",
            "The five card shelves read the game's loaded encyclopedia when the reading room opens. Names, notes and figures come from native definitions. A bar sets each figure against the largest on the same shelf, and a dash means the definition does not establish it. The plate is a local render-mesh copy of the selected prefab, drawn to scale; it has no flight logic, network identity or collision, and it is redrawn only when you change the selection or the view."),
    };
}

internal static class EventPlate
{
    private const int Size = 16;
    private const int Period = 8;
    private const int Band = 3;

    private static Sprite stripes;

    public static Sprite Stripes()
    {
        if (stripes != null) return stripes;

        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false, false)
        {
            name = "BoscaliEvents.Plate",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Repeat,
            hideFlags = HideFlags.HideAndDontSave
        };

        var pixels = new Color32[Size * Size];
        Color32 ink = Color.white;
        Color32 clear = new Color32(255, 255, 255, 0);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                int band = (x + y) % Period;
                pixels[y * Size + x] = band < Band ? ink : clear;
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        stripes = Sprite.Create(texture, new Rect(0f, 0f, Size, Size),
            new Vector2(0.5f, 0.5f), 100f);
        stripes.name = "BoscaliEvents.PlateSprite";
        stripes.hideFlags = HideFlags.HideAndDontSave;
        return stripes;
    }
}
