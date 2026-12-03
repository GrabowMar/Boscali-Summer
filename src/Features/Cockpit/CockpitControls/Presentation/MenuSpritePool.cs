using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.CockpitControls.Domain.Menu;

namespace BoscaliSummer.Features.CockpitControls.Presentation
{
    internal sealed class MenuSpritePool
    {
        private struct Slot
        {
            public Image Image;
            public Sprite Last;
            public Color Color;
            public float X, Y, W, H;
        }

        private readonly RectTransform parent;
        private readonly List<Slot> slots = new List<Slot>(16);
        private int used;
        private float screenHeight;

        public MenuSpritePool(RectTransform parent) { this.parent = parent; }

        public void Begin(float screenH)
        {
            used = 0;
            screenHeight = screenH;
        }

        public void Draw(Sprite sprite, MenuRect r, Color color)
        {
            if (sprite == null) return;
            Slot s = used < slots.Count ? slots[used] : new Slot { Image = NewImage("Sprite" + slots.Count) };
            if (!s.Image.gameObject.activeSelf) s.Image.gameObject.SetActive(true);
            if (s.Last != sprite) { s.Image.sprite = sprite; s.Last = sprite; }
            if (s.Color != color) { s.Image.color = color; s.Color = color; }
            float y = screenHeight - r.B;
            if (s.X != r.L || s.Y != y || s.W != r.W || s.H != r.H)
            {
                RectTransform rt = s.Image.rectTransform;
                rt.anchoredPosition = new Vector2(r.L, y);
                rt.sizeDelta = new Vector2(r.W, r.H);
                s.X = r.L; s.Y = y; s.W = r.W; s.H = r.H;
            }
            if (used < slots.Count) slots[used] = s; else slots.Add(s);
            used++;
        }

        public void End()
        {
            for (int i = used; i < slots.Count; i++)
                if (slots[i].Image != null && slots[i].Image.gameObject.activeSelf)
                    slots[i].Image.gameObject.SetActive(false);
        }

        public void Prewarm(int count)
        {
            while (slots.Count < count)
            {
                Image img = NewImage("Sprite" + slots.Count);
                img.gameObject.SetActive(false);
                slots.Add(new Slot { Image = img });
            }
        }

        private Image NewImage(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero;
            Image img = go.GetComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }
    }
}
