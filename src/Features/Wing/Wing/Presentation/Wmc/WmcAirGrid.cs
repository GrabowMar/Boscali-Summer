using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcAirGrid : AvPart
    {
        public const int Capacity = 30;
        private const float TileH = 58f, Gap = 4f;

        private sealed class Tile
        {
            public RectTransform Root;
            public AvFrame Frame;
            public Image Rail, Icon;
            public TMP_Text Code, Name, Foot, Status;
            public string CodeFull, NameFull, FootFull, StatusFull, Level = "";
            public int Key = int.MinValue;
            public bool Selected, Enabled = true, Hover, Shown;
            public AvState State = AvState.Inert;
        }

        private readonly Tile[] tiles = new Tile[Capacity];
        private readonly TMP_Text emptyText;
        private bool empty;
        private float tileW = 140f;

        public WmcAirGrid(RectTransform parent, Action<int> pick)
        {
            Rect = AvLay.Child(parent, "AirGrid");
            for (int i = 0; i < Capacity; i++) tiles[i] = Build(i, pick);
            emptyText = AvText.Make(Rect, "EmptyText", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            emptyText.gameObject.SetActive(false);
            Restyle();
        }

        private Tile Build(int slot, Action<int> pick)
        {
            var t = new Tile { Root = AvLay.Child(Rect, "Tile" + slot) };
            t.Frame = WmcDraw.FillFrame(t.Root, AvChamfer.Diagonal(5f));
            t.Rail = AvLay.Solid(t.Root, "Rail", Color.clear);
            t.Icon = AvLay.Solid(t.Root, "Icon", Color.white);
            t.Icon.preserveAspect = true;
            t.Code = WmcSheet.Text(t.Root, "Code", AvTextRole.Label);
            t.Name = WmcSheet.Text(t.Root, "Name", AvTextRole.ProseSmall);
            t.Foot = WmcSheet.Text(t.Root, "Foot", AvTextRole.DataSmall);
            t.Status = WmcSheet.Text(t.Root, "Status", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
            AvHit hit = AvHit.On(t.Frame);
            hit.Hover = h => { t.Hover = h; Paint(t); };
            hit.Click = e => pick(slot);
            t.Root.gameObject.SetActive(false);
            return t;
        }

        public bool NeedsBind(int slot, int key)
        {
            Tile t = tiles[slot];
            if (t.Key == key && t.Shown) return false;
            t.Key = key;
            return true;
        }

        public void Bind(int slot, Sprite icon, string code, string name, string foot, string status, string level, string railClass,
            bool selected, bool enabled, string tip)
        {
            Tile t = tiles[slot];
            if (!t.Shown)
            {
                t.Shown = true;
                t.Root.gameObject.SetActive(true);
                Changed();
            }
            t.Icon.sprite = icon;
            t.Icon.enabled = icon != null;
            t.CodeFull = code ?? "";
            t.NameFull = name ?? "";
            t.FootFull = foot ?? "";
            t.StatusFull = status ?? "";
            t.Level = level ?? "";
            t.State = WmcState.Of(railClass);
            t.Selected = selected;
            t.Enabled = enabled;
            AvHit hit = t.Frame.GetComponent<AvHit>();
            if (hit != null) hit.Interactable = enabled;
            AvHelpTip.Attach(t.Frame.gameObject, tip);
            Fit(t);
            Paint(t);
        }

        public void Hide(int slot)
        {
            Tile t = tiles[slot];
            t.Key = int.MinValue;
            if (!t.Shown) return;
            t.Shown = false;
            t.Root.gameObject.SetActive(false);
            Changed();
        }

        public void ShowEmpty(string text)
        {
            bool on = text != null;
            if (on) AvText.Set(emptyText, text);
            if (on == empty) return;
            empty = on;
            emptyText.gameObject.SetActive(on);
            Changed();
        }

        private int ShownCount()
        {
            int n = 0;
            foreach (Tile t in tiles)
                if (t.Shown) n++;
            return n;
        }

        public override float Measure(float w)
        {
            if (empty) return Mathf.Max(WmcSheet.RowH, AvText.Height(emptyText, w - 16f) + 10f);
            int columns = Columns(w);
            int rows = (ShownCount() + columns - 1) / columns;
            return rows == 0 ? 0f : rows * (TileH + Gap) - Gap;
        }

        private static int Columns(float width) => Mathf.Clamp(Mathf.FloorToInt((width + Gap) / (180f + Gap)), 1, 3);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            int columns = Columns(s.W);
            tileW = AvFlowMath.ColumnWidth(s.W, columns, Gap);
            AvLay.Place(emptyText.rectTransform, 8f, 5f, Mathf.Max(0f, s.W - 16f), AvText.Height(emptyText, s.W - 16f));
            int at = 0;
            foreach (Tile t in tiles)
            {
                if (!t.Shown) continue;
                AvLay.Place(t.Root, at % columns * (tileW + Gap), at / columns * (TileH + Gap), tileW, TileH);
                at++;
                Fit(t);
            }
        }

        private void Fit(Tile t)
        {
            float w = tileW, textX = 44f, textW = Mathf.Max(0f, w - textX - 6f);
            AvLay.Place(t.Rail.rectTransform, 0f, 0f, 3f, TileH);
            AvLay.Place(t.Icon.rectTransform, 8f, 6f, 30f, 30f);
            AvText.Set(t.Code, t.CodeFull);
            AvLay.Place(t.Code.rectTransform, textX, 4f, textW, 18f);
            AvText.Set(t.Name, t.NameFull);
            AvLay.Place(t.Name.rectTransform, textX, 21f, textW, 15f);

            float inner = Mathf.Max(0f, w - 12f);
            AvText.Set(t.Status, t.StatusFull);
            float sw = Mathf.Min(inner * 0.55f, AvText.Width(t.Status) + 2f);
            AvLay.Place(t.Status.rectTransform, w - 6f - sw, TileH - 19f, sw, 15f);
            float fw = Mathf.Max(0f, inner - sw - 2f);
            AvText.Set(t.Foot, t.FootFull);
            AvLay.Place(t.Foot.rectTransform, 7f, TileH - 19f, fw, 15f);
        }

        private void Paint(Tile t)
        {
            WmcSheet.PaintRow(t.Frame, t.Rail, t.State, !t.Enabled ? "disabled" : t.Selected ? "armed" : t.Hover ? "hover" : null);
            t.Frame.Bracket = t.Selected ? 6f : 0f;
            t.Frame.BracketColor = AvStyleHost.FuiColor("select", AvTheme.Accent);
            t.Frame.SetVerticesDirty();
            t.Code.color = !t.Enabled ? AvTheme.Disabled : AvInk.Ink;
            t.Name.color = AvInk.Dim;
            t.Foot.color = AvInk.Ink;
            t.Status.color = t.Level.Length == 0 ? AvInk.Dim : WmcSheet.Level(t.Level);
            t.Icon.color = t.Selected ? Color.white : t.Enabled ? AvTheme.Friendly : AvTheme.Dim;
        }

        public override void Restyle()
        {
            foreach (Tile t in tiles)
                if (t != null) Paint(t);
            if (emptyText != null) emptyText.color = AvInk.Dim;
        }
    }
}
