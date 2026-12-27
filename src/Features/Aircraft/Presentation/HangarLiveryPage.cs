using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Every livery as a picture of the aircraft on the apron. One hidden copy of it is repainted and photographed once per
// livery while the page is open, and all pictures share one texture.
internal sealed class HangarLiveryPage : HangarPage
{
    private const int PictureWidth = 512, PictureHeight = 288, AtlasColumns = 4, MeshLimit = 900, SettleMilliseconds = 100;
    // shortcut: pictures for the first 32 liveries, the rest show their name; page the atlas when players collect more.
    private const int MaxPictures = 32;
    // Up to three liveries share the whole panel as large pictures.
    private const int Few = 3;
    private const float CardHeight = 156f, LargeHeight = 280f, Caption = 28f;
    private static readonly int LiveryId = ShaderIds.Livery;
    private static readonly int GlossId = ShaderIds.Glossiness;
    private static readonly int ColorId = ShaderIds.Color;
    private static readonly string[] ViewNames = MfdStrings.Hangar.LiveryViewLabels;
    private static AvModelPreview.PresetView view;

    private readonly List<Card> cards = new();
    private readonly List<HangarCard> shown = new();
    private readonly List<Renderer> painted = new(), tinted = new();
    private HangarCards grid;
    private AvSection title;
    private AvNote empty;
    private RenderTexture atlas;
    private AvModelPreview studio;
    private LiveryBehaviour loader;
    private MaterialPropertyBlock paint;
    private Aircraft pictured;
    private int run;
    private ulong ready, failed;

    private sealed class Card : HangarCard
    {
        public readonly RawImage Picture;
        private readonly AvFrame plate, footerBar, activeBadge;
        private readonly TMP_Text name, note, activeText;

        public Card(RectTransform parent) : base(parent, "Livery")
        {
            plate = AvFrame.Add(Rect, "Plate", default);
            plate.Radius = 0f;
            plate.Stroke = 1f;
            plate.Shade = 0.04f;
            plate.raycastTarget = false;
            var picture = new GameObject("Picture", typeof(RectTransform), typeof(CanvasRenderer));
            picture.transform.SetParent(Rect, false);
            Picture = picture.AddComponent<RawImage>();
            Picture.raycastTarget = false;
            footerBar = AvFrame.Add(Rect, "FooterBar", default);
            footerBar.Radius = 0f;
            footerBar.Stroke = 0f;
            footerBar.Bracket = 0f;
            footerBar.raycastTarget = false;
            note = AvText.Make(Rect, "Note", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center);
            note.raycastTarget = false;
            name = AvText.Make(Rect, "Name", AvTextRole.Label);
            name.raycastTarget = false;
            name.richText = false;
            AvText.Fit(name, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            activeBadge = AvFrame.Add(Rect, "ActiveBadge", default);
            activeBadge.Radius = 2f;
            activeBadge.Stroke = 1f;
            activeBadge.Bracket = 0f;
            activeText = AvText.Make(activeBadge.rectTransform, "Label", AvTextRole.Micro, MfdStrings.Hangar.LiveryActiveBadge, TextAlignmentOptions.Center);
            AvText.Fit(activeText, false);
            AvLay.Fill(activeText.rectTransform);
            Restyle();
        }

        public void Bind(string livery, string text, bool worn, bool usable)
        {
            AvText.Set(name, livery);
            AvText.Set(note, text ?? "");
            AvTip.Set(Rect, livery);
            AvLay.Show(Picture, text == null);
            AvLay.Show(activeBadge.rectTransform, worn);
            Selected = worn;
            Available = usable;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float height = slot.H - Caption - 6f, width = Mathf.Min(slot.W - 8f, height * PictureWidth / PictureHeight);
            AvLay.Place(plate.rectTransform, 4f, 4f, slot.W - 8f, height);
            AvLay.Place(footerBar.rectTransform, 4f, slot.H - Caption - 2f, slot.W - 8f, Caption - 2f);
            AvLay.Place(Picture.rectTransform, (slot.W - width) * .5f, 4f, width, height);
            AvLay.Place(note, 4f, 4f, slot.W - 8f, height);
            float badgeW = Mathf.Clamp(AvText.Width(activeText) + 12f, 52f, 76f);
            AvLay.Place(name, 12f, slot.H - Caption - 1f, Mathf.Max(40f, slot.W - 28f - badgeW), Caption);
            AvLay.Place(activeBadge.rectTransform, slot.W - 12f - badgeW, slot.H - Caption + 4f, badgeW, 18f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            plate.Paint(AvInk.Inert, Selected ? AvInk.Select.WithAlpha(.45f) : AvInk.Hairline.WithAlpha(.55f));
            plate.SetBracket(8f, Selected ? AvInk.Select.WithAlpha(.75f) : AvInk.Frame.WithAlpha(.45f));
            footerBar.Paint(Selected ? AvInk.Raised.WithAlpha(.82f) : AvInk.Ground.WithAlpha(.55f), Color.clear);
            name.color = ink;
            note.color = AvInk.Muted;
            activeBadge.Paint(AvInk.Select.WithAlpha(.16f), AvInk.Select.WithAlpha(.72f));
            activeText.color = AvInk.Select;
        }
    }

    protected override void Create()
    {
        Flow.Add(AvSegmented.Strip(Flow.Content, ViewNames, () => (int)view, next =>
        {
            if ((int)view == next) return;
            view = (AvModelPreview.PresetView)next;
            pictured = null;
            Refresh();
        }));
        title = Flow.Section(AvIcon.Livery, MfdStrings.Hangar.Liveries);
        empty = Flow.Add(new AvNote(Flow.Content, AvTextRole.Prose));
        empty.Set(MfdStrings.Hangar.LiveryEmpty);
        grid = Flow.Add(new HangarCards(Flow.Content, 2, CardHeight));
    }

    public override void Refresh()
    {
        int count = Model.PaintCount, worn = Model.Selector.liveryDropdown.value, pictures = Mathf.Min(count, MaxPictures);
        if (pictured != Model.Preview && pictures > 0) StartPictures(pictures);
        while (cards.Count < count) cards.Add(Make(cards.Count));
        shown.Clear();
        for (int i = 0; i < cards.Count; i++)
        {
            if (i >= count) { cards[i].SetShown(false); continue; }
            string name = Model.PaintName(i);
            if (name.EndsWith(MfdStrings.Hangar.LiverySuffixWorkshop, StringComparison.Ordinal) ||
                name.EndsWith(MfdStrings.Hangar.LiverySuffixAppData, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - MfdStrings.Hangar.LiverySuffixWorkshop.Length);
            bool taken = i < pictures && (ready >> i & 1) != 0;
            if (taken) Hang(cards[i].Picture, i);
            cards[i].Bind(name, taken ? null : i >= pictures || (failed >> i & 1) != 0 ? MfdStrings.Hangar.LiveryNoPicture : MfdStrings.Hangar.LiveryPainting,
                i == worn, Model.Selector.liveryDropdown.interactable);
            shown.Add(cards[i]);
        }
        grid.Shape(count > Few ? 2 : 1, count > Few ? CardHeight : LargeHeight);
        grid.Set(shown);
        title.SetCaption(count.ToString());
        empty.SetShown(count == 0);
    }

    public override void Close()
    {
        CloseStudio();
        ReleaseAtlas();
        pictured = null;
    }

    private Card Make(int index)
    {
        var card = new Card(grid.Rect) { Clicked = () => Model.Act(() => Model.SetLivery(index)) };
        Console.Ticker.Register(card);
        return card;
    }

    private void Hang(RawImage picture, int index)
    {
        float rows = atlas.height / PictureHeight;
        picture.texture = atlas;
        picture.uvRect = new Rect(index % AtlasColumns / (float)AtlasColumns, index / AtlasColumns / rows, 1f / AtlasColumns, 1f / rows);
    }

    // ---- the studio ----

    private void StartPictures(int count)
    {
        CloseStudio();
        ReleaseAtlas();
        pictured = Model.Preview;
        ready = 0;
        failed = 0;
        atlas = new RenderTexture(AtlasColumns * PictureWidth, (count + AtlasColumns - 1) / AtlasColumns * PictureHeight, 0, RenderTextureFormat.ARGB32)
            { name = "BS_LiveryPictures", useMipMap = false };
        atlas.Create();
        studio = new AvModelPreview(null, 2 * PictureWidth, 2 * PictureHeight) { StudioLight = true };
        if (studio.Texture == null || !FxRtPool.Own(atlas))
        {
            // No graphics memory left for pictures. The names still work.
            failed = ulong.MaxValue;
            CloseStudio();
            return;
        }
        studio.SetAspect(PictureWidth / (float)PictureHeight);
        // A loader per run: closing the page cancels its load and lets go of its texture.
        loader = new GameObject("Livery loader").AddComponent<LiveryBehaviour>();
        loader.transform.SetParent(Console.Root, false);
        loader.Setup(pictured);
        TakePictures(run, count).Forget();
    }

    private void CopyAircraft()
    {
        var skins = new HashSet<Renderer>();
        foreach (UnitPart part in pictured.partLookup)
            if (part != null && part.damageMaterial != null && part.damageMaterial.renderers != null) skins.UnionWith(part.damageMaterial.renderers);
        skins.UnionWith(pictured.weaponManager.skinnables);
        var colours = new HashSet<Renderer>(pictured.weaponManager.colorables);
        studio.Load(pictured.transform, Menu.aircraftPreview, MeshLimit, (source, copy) =>
        {
            if (skins.Contains(source)) painted.Add(copy);
            if (colours.Contains(source)) tinted.Add(copy);
        });
    }

    private async UniTaskVoid TakePictures(int mine, int count)
    {
        try
        {
            // An aircraft appears with its afterburner lit. The game puts it out in its first physics step.
            await UniTask.Delay(SettleMilliseconds, DelayType.UnscaledDeltaTime);
            if (mine != run) return;
            CopyAircraft();
            for (int i = 0; i < count; i++)
            {
                await UniTask.Yield();
                if (mine != run) return;
                LiveryData livery = await loader.GetLiveryData(Model.Selector.liveryOptions[i].Item1);
                if (mine != run) return;
                if (livery != null)
                {
                    Wear(livery);
                    studio.Look(view);
                    Develop(i);
                    ready |= 1ul << i;
                }
                else failed |= 1ul << i;
                Refresh();
            }
            CloseStudio();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Pictures", e);
            if (mine != run) return;
            failed = ~ready;
            CloseStudio();
            Refresh();
        }
    }

    // Same properties the game sets, without a material instance per picture.
    private void Wear(LiveryData livery)
    {
        paint ??= new MaterialPropertyBlock();
        paint.Clear();
        if (livery.Texture != null) paint.SetTexture(LiveryId, livery.Texture);
        paint.SetFloat(GlossId, livery.Glossiness);
        foreach (Renderer copy in painted) copy.SetPropertyBlock(paint, 0);
        if (livery.Colors == null || livery.Colors.Length == 0) return;
        paint.Clear();
        paint.SetColor(ColorId, livery.Colors[0].Color);
        foreach (Renderer copy in tinted) copy.SetPropertyBlock(paint, 0);
    }

    private void Develop(int index)
    {
        RenderTexture small = RenderTexture.GetTemporary(PictureWidth, PictureHeight, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(studio.Texture, small);
        Graphics.CopyTexture(small, 0, 0, 0, 0, PictureWidth, PictureHeight, atlas, 0, 0,
            index % AtlasColumns * PictureWidth, index / AtlasColumns * PictureHeight);
        RenderTexture.ReleaseTemporary(small);
    }

    private void CloseStudio()
    {
        run++;
        painted.Clear();
        tinted.Clear();
        studio?.Dispose();
        studio = null;
        if (loader != null) Object.Destroy(loader.gameObject);
        loader = null;
    }

    private void ReleaseAtlas()
    {
        if (atlas == null) return;
        FxRtPool.Disown(atlas);
        atlas.Release();
        Object.Destroy(atlas);
        atlas = null;
    }
}
