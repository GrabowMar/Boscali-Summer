using Unity.Collections;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private static readonly Color ShadeColor = HudSprites.ShadeTint;

        private RectTransform shadeRect;
        private Image shadeBand;
        private Vector2 shadeBandBase;
        private RawImage shadeField;
        private Texture2D fieldTexture;

        private BoardGeometry fieldFor;

        private byte[] fieldBytes;

        private void BuildShade()
        {
            shadeRect = Pinned(root, "Shade", false);
            shadeRect.gameObject.AddComponent<VisorGlitchExempt>();
            CanvasGroup group = shadeRect.gameObject.AddComponent<CanvasGroup>();
            group.ignoreParentGroups = true;
            group.interactable = group.blocksRaycasts = false;
            shadeBand = ShadeChild<Image>(shadeRect, "SunBand");
            shadeBand.sprite = HudSprites.SunBand(0f);
            shadeBand.type = Image.Type.Sliced;
            shadeField = ShadeChild<RawImage>(shadeRect, "CloudField");
            shadeField.texture = fieldTexture;
        }

        private static T ShadeChild<T>(RectTransform parent, string name) where T : MaskableGraphic
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(T));
            go.SetActive(false);
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            T graphic = go.GetComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private void PaintShade(in BoardGeometry geo, float fromTop)
        {
            float strength = Mathf.Clamp01(Options.Shade);
            bool on = strength > 0.001f;
            Show(shadeRect, on);
            if (!on) return;

            BoardRect area = ShadeField.Area(geo);
            if (area.Present)
            {
                if (fieldTexture == null || !ShadeField.SameBlocks(fieldFor, geo))
                {
                    BakeField(geo, area, ref fieldTexture, shadeField, ref fieldBytes);
                    fieldFor = geo;
                }
                PlaceBox(shadeField.rectTransform, area);
                var cloud = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, ScopeLayout.CloudAlpha * strength);
                if (shadeField.color != cloud) shadeField.color = cloud;
            }
            Show(shadeField, area.Present);

            float margin = ScopeLayout.Margin * baseUnit / unit;
            bool fadedTop = fromTop > (ScopeLayout.Margin + 0.5f) * baseUnit;
            Show(shadeBand, true);
            Sprite sprite = HudSprites.SunBand(fadedTop ? ScopeLayout.BandFadeTop / ScopeLayout.BandHeight : 0f);
            if (shadeBand.sprite != sprite) shadeBand.sprite = sprite;
            PlaceBox(shadeBand.rectTransform, new BoardRect(-ScopeLayout.BandRamp, -ScopeLayout.Margin * baseUnit / unit, geo.Width + margin + ScopeLayout.BandRamp * 2f, ScopeLayout.BandHeight));
            shadeBandBase = shadeBand.rectTransform.anchoredPosition;
            shadeBand.rectTransform.anchoredPosition = shadeBandBase - new Vector2(0f, swayShift.y);
            float ramp = HudSprites.BandRamp / (ScopeLayout.BandRamp * unit);
            if (shadeBand.pixelsPerUnitMultiplier != ramp) shadeBand.pixelsPerUnitMultiplier = ramp;
            var band = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, ScopeLayout.BandAlpha * strength);
            if (shadeBand.color != band) shadeBand.color = band;
        }

        private static void BakeField(in BoardGeometry geo, in BoardRect area, ref Texture2D texture, RawImage image, ref byte[] bytes)
        {
            ShadeField.Texels(area, out int w, out int h);
            if (texture == null)
            {
                texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "BoscaliHud_CloudField", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                image.texture = texture;
            }
            else if (texture.width != w || texture.height != h) texture.Reinitialize(w, h);
            if (bytes == null || bytes.Length < w * h) bytes = new byte[w * h];
            ShadeField.Bake(geo, area, bytes);
            NativeArray<Color32> texels = texture.GetRawTextureData<Color32>();
            for (int j = 0; j < h; j++)
            {
                int from = (h - 1 - j) * w, to = j * w;
                for (int i = 0; i < w; i++) texels[to + i] = new Color32(255, 255, 255, bytes[from + i]);
            }
            texture.Apply(false, false);
        }

        private void PlaceBox(RectTransform rect, in BoardRect r) => PlaceBoxAt(rect, r, unit);

        private void PlaceBoxAt(RectTransform rect, in BoardRect r, float u) => PlaceOnGrid(rect, r.X * u, r.Y * u, Whole(r.W * u), Whole(r.H * u));

        private void DestroyShade()
        {
            if (fieldTexture != null) UnityEngine.Object.Destroy(fieldTexture);
            fieldTexture = null;
            fieldBytes = null;
            fieldFor = default;
            shadeRect = null;
            shadeBand = null;
            shadeField = null;
        }
    }
}
