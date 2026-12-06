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
