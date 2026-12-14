using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class FactionPoliticsUi
{
    private static readonly string[] BandNames =
    {
        MfdStrings.Faction.MobilizedHomeFront,
        MfdStrings.Faction.SteadfastMandate,
        MfdStrings.Faction.WarWeary,
        MfdStrings.Faction.CabinetInCrisis,
    };

    private static int BandOf(float morale) => morale >= 80f ? 0 : morale >= 50f ? 1 : morale >= 25f ? 2 : 3;

    internal sealed class PoliticsTopStrip : AvPart
    {
        private const int MaxSpirits = 8;
        private const float PadX = 10f, PadY = 7f;

        private readonly AvFrame frame;
        private readonly Image seal, divider;
        private readonly TMP_Text moraleLabel, moraleBand, moraleVal, spiritEmpty, activeLabel, activeTime;
        private readonly AvGaugeGraphic moraleBar, activeBar;
        private readonly AvFrame[] spiritFrames = new AvFrame[MaxSpirits];
        private readonly TMP_Text[] spiritIcons = new TMP_Text[MaxSpirits];
        private readonly AvState[] spiritStates = new AvState[MaxSpirits];
        private readonly AvHit activeHit;
        private int spiritCount;
        private AvState moraleState = AvState.Inert;
        private bool hasActiveFocus;
        private int activeFocusId;

        public PoliticsTopStrip(RectTransform parent, Action<int> onJumpToActive)
        {
            Rect = AvLay.Child(parent, "PoliticsTopStrip");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            seal = AvLay.Solid(Rect, "Seal", Color.white);
            seal.preserveAspect = true;
            seal.enabled = false;

            moraleLabel = AvText.Make(Rect, "MoraleLabel", AvTextRole.Label, "Morale", TextAlignmentOptions.MidlineLeft);
            moraleBand = AvText.Make(Rect, "MoraleBand", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
            moraleVal = AvText.Make(Rect, "MoraleVal", AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight);
            AvText.Fit(moraleLabel, false);
            AvText.Fit(moraleBand, false);
            AvText.Fit(moraleVal, false);

            var mBarGo = new GameObject("MoraleBar", typeof(RectTransform), typeof(CanvasRenderer));
            mBarGo.transform.SetParent(Rect, false);
            moraleBar = mBarGo.AddComponent<AvGaugeGraphic>();
            moraleBar.Shape = AvGaugeShape.Bar;
            moraleBar.raycastTarget = false;

            divider = AvLay.Solid(Rect, "Divider", Color.clear);

            for (int i = 0; i < MaxSpirits; i++)
            {
                AvFrame sf = AvFrame.Add(Rect, "Spirit" + i, default);
                sf.Radius = 0f;
                sf.Stroke = 1f;
                sf.Bracket = 0f;
                TMP_Text si = AvIcons.Make(sf.rectTransform, AvIcon.Star, 14f, Color.white);
                AvLay.Fill(si.rectTransform);
                sf.gameObject.SetActive(false);
                spiritFrames[i] = sf;
                spiritIcons[i] = si;
            }
            spiritEmpty = AvText.Make(Rect, "SpiritEmpty", AvTextRole.ProseSmall, "No national spirits", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(spiritEmpty, false);

            activeLabel = AvText.Make(Rect, "ActiveFocus", AvTextRole.ProseSmall, "No active focus", TextAlignmentOptions.MidlineLeft);
            activeTime = AvText.Make(Rect, "ActiveTime", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(activeLabel, false);
            AvText.Fit(activeTime, false);

            var aBarGo = new GameObject("ActiveBar", typeof(RectTransform), typeof(CanvasRenderer));
            aBarGo.transform.SetParent(Rect, false);
            activeBar = aBarGo.AddComponent<AvGaugeGraphic>();
            activeBar.Shape = AvGaugeShape.Bar;
            activeBar.raycastTarget = false;

            activeHit = AvHit.On(activeLabel);
            activeHit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Left && activeFocusId > 0)
                    onJumpToActive?.Invoke(activeFocusId);
            };
            Restyle();
        }

        public void Bind(FactionHQ hq, bool moraleKnown, float morale, float multiplier, in WarFocusTreeView tree, bool hasWar)
        {
            Sprite logo = hq != null && hq.faction != null ? hq.faction.factionColorLogo : null;
            bool showSeal = logo != null;
            seal.sprite = logo;
            if (seal.enabled != showSeal)
            {
                seal.enabled = showSeal;
                Changed();
            }

            moraleState = !moraleKnown ? AvState.Inert : morale >= 50f ? AvState.Ready : morale >= 25f ? AvState.Caution : AvState.Danger;
            AvText.Set(moraleBand, moraleKnown ? BandNames[BandOf(morale)] : MfdStrings.Faction.ReportUnavailable);
            AvText.Set(moraleVal, moraleKnown ? AvNum.Fixed(morale, 1) + " / 100" : "—");
            moraleBar.Value = moraleKnown ? Mathf.Clamp01(morale / 100f) : 0f;
            int pct = moraleKnown ? Mathf.RoundToInt((multiplier - 1f) * 100f) : 0;
            AvTip.Set(moraleBar.rectTransform, moraleKnown
                ? $"Faction Morale: {morale:0.0} / 100\n{BandNames[BandOf(morale)]}\n{MfdStrings.Faction.ContractsMoneyXp(AvNum.Signed(pct, 0))}"
                : "Morale telemetry unavailable.");
            AvTip.Set(moraleLabel.rectTransform, moraleKnown
                ? $"Faction Morale ({BandNames[BandOf(morale)]}): {MfdStrings.Faction.ContractsMoneyXp(AvNum.Signed(pct, 0))}"
                : "Morale telemetry unavailable.");

            WarNationalSpiritView[] spirits = hasWar ? tree.Spirits : null;
            int nextSpirits = spirits != null ? Mathf.Min(MaxSpirits, spirits.Length) : 0;
            spiritCount = nextSpirits;
            spiritEmpty.gameObject.SetActive(spiritCount == 0);
            for (int i = 0; i < MaxSpirits; i++)
            {
                bool on = i < spiritCount;
                AvLay.Show(spiritFrames[i], on);
                if (!on) continue;
                WarNationalSpiritView sp = spirits[i];
                spiritStates[i] = sp.Tone switch
                {
                    1 => AvState.Ready,
                    2 => AvState.Caution,
                    3 => AvState.Danger,
                    _ => AvState.Info,
                };
                AvIcons.Set(spiritIcons[i], SpiritIcon(sp.Id, sp.Title), 14f);
                AvTip.Set(spiritFrames[i].rectTransform, $"{sp.Title}\n{sp.ModifiersSummary}");
            }

            hasActiveFocus = hasWar && tree.ActiveFocusId > 0;
            activeFocusId = hasActiveFocus ? tree.ActiveFocusId : 0;
            activeHit.Interactable = hasActiveFocus;
            if (hasActiveFocus)
            {
                string clock = AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, tree.RemainingSeconds)));
                AvText.Set(activeLabel, "Active: " + tree.ActiveFocusTitle);
                AvText.Set(activeTime, clock);
                activeBar.Value = Mathf.Clamp01(tree.ActiveProgress01);
                AvTip.Set(activeLabel.rectTransform, $"Active focus: {tree.ActiveFocusTitle}\nRemaining: {clock}\nClick to inspect in tree.");
            }
            else
            {
                AvText.Set(activeLabel, hasWar ? "No active focus" : "Focus tree offline");
                AvText.Set(activeTime, "");
                activeBar.Value = 0f;
                AvTip.Set(activeLabel.rectTransform, hasWar ? "Select an available focus below to start." : "War Spine inactive.");
            }

            Restyle();
        }

        private static AvIcon SpiritIcon(string id, string title)
        {
            string s = (id ?? "") + " " + (title ?? "");
            if (s.IndexOf("AIR", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("SKY", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Plane;
            if (s.IndexOf("IND", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("FACT", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("ECON", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.BuildingFactory;
            if (s.IndexOf("SPACE", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("SAT", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Satellite;
            if (s.IndexOf("EW", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("CYBER", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Antenna;
            if (s.IndexOf("ARMOR", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("GROUND", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("FORT", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Shield;
            if (s.IndexOf("OIL", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("RES", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Database;
            return AvIcon.Star;
        }

        public override float Measure(float width) => 78f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float sealSpace = seal.enabled ? 38f : 0f;
            if (seal.enabled) AvLay.Place(seal.rectTransform, PadX, PadY, 32f, 32f);

            float left = PadX + sealSpace;
            float iw = Mathf.Max(40f, s.W - left - PadX);
            float valW = 72f;
            float labelW = 54f;
            AvLay.Place(moraleLabel.rectTransform, left, PadY, labelW, 16f);
            AvLay.Place(moraleBand.rectTransform, left + labelW + 4f, PadY, Mathf.Max(20f, iw - labelW - valW - 8f), 16f);
            AvLay.Place(moraleVal.rectTransform, s.W - PadX - valW, PadY, valW, 16f);
            AvLay.Place((RectTransform)moraleBar.transform, left, PadY + 19f, iw, 5f);

            AvLay.Place(divider.rectTransform, PadX, 40f, Mathf.Max(0f, s.W - 2f * PadX), 1f);

            float row2Y = 46f;
            float spiritW = spiritCount > 0 ? spiritCount * 26f : 126f;
            spiritW = Mathf.Min(spiritW, s.W * 0.46f);
            if (spiritCount == 0)
            {
                AvLay.Place(spiritEmpty.rectTransform, PadX, row2Y, spiritW, 24f);
            }
            else
            {
                for (int i = 0; i < spiritCount; i++)
                    AvLay.Place(spiritFrames[i].rectTransform, PadX + i * 26f, row2Y, 22f, 22f);
            }

            float focusX = PadX + spiritW + 10f;
            float focusW = Mathf.Max(60f, s.W - focusX - PadX);
            float timeW = 46f;
            AvLay.Place(activeLabel.rectTransform, focusX, row2Y - 1f, Mathf.Max(20f, focusW - timeW - 4f), 17f);
            AvLay.Place(activeTime.rectTransform, focusX + focusW - timeW, row2Y - 1f, timeW, 17f);
            AvLay.Place((RectTransform)activeBar.transform, focusX, row2Y + 19f, focusW, 4f);
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            Color mInk = moraleState == AvState.Inert ? AvInk.Dim : AvInk.State(moraleState);
            frame.SetLeftBar(moraleState == AvState.Inert ? 0f : 3f, mInk);
            moraleLabel.color = AvInk.Dim;
            moraleBand.color = mInk;
            moraleVal.color = AvInk.Ink;
            moraleBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            moraleBar.FillColor = moraleBar.FillEnd = mInk;
            moraleBar.SetVerticesDirty();

            divider.color = AvInk.Hairline.WithAlpha(0.4f);
            spiritEmpty.color = AvInk.Muted;
            for (int i = 0; i < spiritCount; i++)
            {
                Color c = AvInk.State(spiritStates[i]);
                spiritFrames[i].Paint(c.WithAlpha(0.14f), c.WithAlpha(0.75f));
                spiritIcons[i].color = c;
            }

            activeLabel.color = hasActiveFocus ? AvInk.Ink : AvInk.Muted;
            activeTime.color = AvInk.Select;
            activeBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            activeBar.FillColor = activeBar.FillEnd = AvInk.Select;
            activeBar.SetVerticesDirty();
        }
    }

    internal sealed class FocusScrollRect : ScrollRect
    {
        public override void OnScroll(PointerEventData data)
        {
            if (!IsActive()) return;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            {
                var shifted = new PointerEventData(EventSystem.current)
                {
                    scrollDelta = new Vector2(-data.scrollDelta.y, data.scrollDelta.x),
                    position = data.position,
                };
                base.OnScroll(shifted);
                return;
            }
            base.OnScroll(data);
        }
    }

    internal sealed class FocusTreeLinesGraphic : MaskableGraphic
    {
        private struct LineItem
        {
            public float Ax, Ay, Bx, By, Width;
            public Color Color;
            public bool Dashed;
        }

        private struct DiamondItem
        {
            public float X, Y, Radius;
            public Color Color;
        }

        private readonly List<LineItem> lines = new List<LineItem>(128);
        private readonly List<DiamondItem> diamonds = new List<DiamondItem>(8);

        public void ClearGeometry()
        {
            lines.Clear();
            diamonds.Clear();
        }

        public void AddLine(float ax, float ay, float bx, float by, float width, Color color, bool dashed = false)
        {
            lines.Add(new LineItem { Ax = ax, Ay = ay, Bx = bx, By = by, Width = width, Color = color, Dashed = dashed });
        }

        public void AddDiamond(float x, float y, float radius, Color color)
        {
            diamonds.Add(new DiamondItem { X = x, Y = y, Radius = radius, Color = color });
        }

        public void Commit() => SetVerticesDirty();

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            for (int i = 0; i < lines.Count; i++)
            {
                LineItem l = lines[i];
                float ax = r.xMin + l.Ax, ay = r.yMax - l.Ay;
                float bx = r.xMin + l.Bx, by = r.yMax - l.By;
                if (l.Dashed) DrawDashed(vh, ax, ay, bx, by, l.Width, l.Color, 5f, 4f);
                else DrawSegment(vh, ax, ay, bx, by, l.Width, l.Color);
            }
            for (int i = 0; i < diamonds.Count; i++)
            {
                DiamondItem d = diamonds[i];
                float cx = r.xMin + d.X, cy = r.yMax - d.Y, rad = d.Radius;
                int s = vh.currentVertCount;
                vh.AddVert(new Vector3(cx, cy + rad), d.Color, Vector4.zero);
                vh.AddVert(new Vector3(cx + rad, cy), d.Color, Vector4.zero);
                vh.AddVert(new Vector3(cx, cy - rad), d.Color, Vector4.zero);
                vh.AddVert(new Vector3(cx - rad, cy), d.Color, Vector4.zero);
                vh.AddTriangle(s, s + 1, s + 2);
                vh.AddTriangle(s, s + 2, s + 3);
            }
        }

        private static void DrawDashed(VertexHelper vh, float ax, float ay, float bx, float by, float w, Color c, float dash, float gap)
        {
            float dx = bx - ax, dy = by - ay;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 0.5f) return;
            float ux = dx / len, uy = dy / len;
            float t = 0f;
            while (t < len)
            {
                float t1 = Mathf.Min(len, t + dash);
                DrawSegment(vh, ax + ux * t, ay + uy * t, ax + ux * t1, ay + uy * t1, w, c);
                t += dash + gap;
            }
        }

        private static void DrawSegment(VertexHelper vh, float ax, float ay, float bx, float by, float width, Color c)
        {
            float dx = bx - ax, dy = by - ay;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 0.1f) return;
            float nx = -dy / len * (width * 0.5f), ny = dx / len * (width * 0.5f);
            int idx = vh.currentVertCount;
            vh.AddVert(new Vector3(ax - nx, ay - ny), c, Vector4.zero);
            vh.AddVert(new Vector3(ax + nx, ay + ny), c, Vector4.zero);
            vh.AddVert(new Vector3(bx + nx, by + ny), c, Vector4.zero);
            vh.AddVert(new Vector3(bx - nx, by - ny), c, Vector4.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }
    }

    internal sealed class FocusTreeCanvasPart : AvPart
    {
        private const float NodeW = 122f, NodeH = 48f, ColStep = 144f, RowStep = 76f, Pad = 18f;

        private sealed class NodeTile
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Strike;
            public AvGaugeGraphic Progress;
            public TMP_Text Icon, Title, Meta;
            public AvHit Hit;
            public int NodeId;
            public WarFocusStatus Status;
            public bool Selected, Hover;
        }

        private readonly AvFrame backdrop;
        private readonly FocusScrollRect scroll;
        private readonly RectTransform viewport, content;
        private readonly FocusTreeLinesGraphic linesGraphic;
        private readonly AvNote emptyNote;
        private readonly List<NodeTile> pool = new List<NodeTile>(24);
        private readonly Dictionary<int, (WarFocusNodeView node, float x, float y)> byId = new Dictionary<int, (WarFocusNodeView, float, float)>(32);
        private readonly Action<int> onSelect;

        private WarFocusNodeView[] cachedNodes;
        private int activeFocusId, selectedNodeId;
        private float activeProgress;
        private byte cachedSide;
        private float contentW = 480f, contentH = 320f;
        private bool needsInitialScroll;
        private int pendingCenterId;

        public FocusTreeCanvasPart(RectTransform parent, Action<int> selectNode)
        {
            onSelect = selectNode;
            Rect = AvLay.Child(parent, "FocusTreeCanvas");
            Grow = 1f;

            backdrop = AvFrame.Add(Rect, "Backdrop", default);
            backdrop.Radius = 0f;
            backdrop.Stroke = 1f;
            backdrop.Bracket = 0f;
            AvLay.Fill(backdrop.rectTransform);

            var vpGo = AvLay.Child(Rect, "Viewport");
            AvLay.Fill(vpGo, 1f);
            vpGo.gameObject.AddComponent<RectMask2D>();
            var vpHit = vpGo.gameObject.AddComponent<Image>();
            vpHit.color = Color.clear;
            vpHit.raycastTarget = true;
            viewport = vpGo;

            content = AvLay.Child(viewport, "Content");
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0f, 1f);

            var lineGo = new GameObject("TreeConnectors", typeof(RectTransform), typeof(CanvasRenderer));
            lineGo.transform.SetParent(content, false);
            linesGraphic = lineGo.AddComponent<FocusTreeLinesGraphic>();
            linesGraphic.raycastTarget = false;
            AvLay.Fill(linesGraphic.rectTransform);

            scroll = Rect.gameObject.AddComponent<FocusScrollRect>();
            scroll.horizontal = true;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.decelerationRate = 0.135f;
            scroll.scrollSensitivity = 32f;
            scroll.viewport = viewport;
            scroll.content = content;

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set("No focus tree active for this theater.");
            emptyNote.SetShown(false);
            Restyle();
        }

        public void Bind(byte side, in WarFocusTreeView tree, int selectedId, bool hasWar)
        {
            if (side != cachedSide)
            {
                cachedSide = side;
                needsInitialScroll = true;
            }
            selectedNodeId = selectedId;
            activeFocusId = hasWar ? tree.ActiveFocusId : 0;
            activeProgress = hasWar ? Mathf.Clamp01(tree.ActiveProgress01) : 0f;
            cachedNodes = hasWar ? tree.Nodes : null;

            int count = cachedNodes != null ? cachedNodes.Length : 0;
            emptyNote.SetShown(count == 0);
            if (count == 0)
            {
                for (int i = 0; i < pool.Count; i++) AvLay.Show(pool[i].Rect, false);
                linesGraphic.ClearGeometry();
                linesGraphic.Commit();
                contentW = 460f;
                contentH = 220f;
                content.sizeDelta = new Vector2(contentW, contentH);
                return;
            }

            int minCol = int.MaxValue, maxCol = int.MinValue, minRow = int.MaxValue, maxRow = int.MinValue;
            for (int i = 0; i < count; i++)
            {
                WarFocusNodeView n = cachedNodes[i];
                if (n.Col < minCol) minCol = n.Col;
                if (n.Col > maxCol) maxCol = n.Col;
                if (n.Row < minRow) minRow = n.Row;
                if (n.Row > maxRow) maxRow = n.Row;
            }
            contentW = Pad * 2f + Mathf.Max(0, maxCol - minCol) * ColStep + NodeW;
            contentH = Pad * 2f + Mathf.Max(0, maxRow - minRow) * RowStep + NodeH;
            content.sizeDelta = new Vector2(contentW, contentH);

            byId.Clear();
            EnsurePool(count);
            for (int i = 0; i < pool.Count; i++)
            {
                NodeTile tile = pool[i];
                bool show = i < count;
                AvLay.Show(tile.Rect, show);
                if (!show) { tile.NodeId = 0; continue; }

                WarFocusNodeView n = cachedNodes[i];
                float nx = Pad + (n.Col - minCol) * ColStep;
                float ny = Pad + (n.Row - minRow) * RowStep;
                byId[n.Id] = (n, nx, ny);

                tile.NodeId = n.Id;
                tile.Status = n.Status;
                tile.Selected = n.Id == selectedNodeId;
                AvLay.Place(tile.Rect, nx, ny, NodeW, NodeH);
                AvText.Set(tile.Title, n.Title);
                string meta = n.Status switch
                {
                    WarFocusStatus.Completed => "DONE",
                    WarFocusStatus.Active => AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, tree.RemainingSeconds))),
                    WarFocusStatus.MutuallyExcluded => "EXCL",
                    WarFocusStatus.Available => n.DurationSec.ToString(CultureInfo.InvariantCulture) + "s",
                    _ => n.DurationSec.ToString(CultureInfo.InvariantCulture) + "s",
                };
                AvText.Set(tile.Meta, meta);
                AvIcons.Set(tile.Icon, NodeIcon(n), 13f);
                tile.Progress.gameObject.SetActive(n.Status == WarFocusStatus.Active);
                if (n.Status == WarFocusStatus.Active) tile.Progress.Value = activeProgress;
                tile.Strike.enabled = n.Status == WarFocusStatus.MutuallyExcluded;

                string stWord = n.Status switch
                {
                    WarFocusStatus.Completed => "Completed",
                    WarFocusStatus.Active => "Active",
                    WarFocusStatus.Available => "Available",
                    WarFocusStatus.MutuallyExcluded => "Mutually Excluded",
                    _ => "Locked",
                };
                AvTip.Set(tile.Rect, $"{n.Title} ({n.DurationSec}s)\n{n.Branch} · {stWord}\n{n.EffectsSummary}\n{n.Lore}");
                PaintTile(tile);
            }

            RebuildLines();
            if (needsInitialScroll)
            {
                needsInitialScroll = false;
                CenterOnNode(selectedNodeId > 0 ? selectedNodeId : activeFocusId);
            }
        }

        public void CenterOnNode(int nodeId)
        {
            if (nodeId <= 0 || !byId.TryGetValue(nodeId, out var info)) return;
            float vw = viewport.rect.width, vh = viewport.rect.height;
            if (vw <= 1f || vh <= 1f)
            {
                pendingCenterId = nodeId;
                return;
            }
            pendingCenterId = 0;
            float maxX = Mathf.Max(0f, contentW - vw);
            float maxY = Mathf.Max(0f, contentH - vh);
            float targetX = Mathf.Clamp(info.x + NodeW * 0.5f - vw * 0.5f, 0f, maxX);
            float targetY = Mathf.Clamp(info.y + NodeH * 0.5f - vh * 0.5f, 0f, maxY);
            scroll.StopMovement();
            content.anchoredPosition = new Vector2(-targetX, targetY);
        }

        private void EnsurePool(int count)
        {
            while (pool.Count < count)
            {
                int idx = pool.Count;
                var tile = new NodeTile { Rect = AvLay.Child(content, "FocusNode_" + idx) };
                tile.Frame = AvFrame.Add(tile.Rect, "Frame", default);
                tile.Frame.Radius = 0f;
                tile.Frame.Stroke = 1f;
                tile.Frame.Bracket = 0f;
                AvLay.Fill(tile.Frame.rectTransform);

                tile.Icon = AvIcons.Make(tile.Rect, AvIcon.Flag, 13f, Color.white);
                tile.Meta = AvText.Make(tile.Rect, "Meta", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                tile.Title = AvText.Make(tile.Rect, "Title", AvTextRole.Label, "", TextAlignmentOptions.TopLeft, true);
                AvText.Fit(tile.Meta, false);
                AvText.Fit(tile.Title, true);

                tile.Strike = AvLay.Solid(tile.Rect, "Strike", Color.clear);
                tile.Strike.enabled = false;

                var progGo = new GameObject("Prog", typeof(RectTransform), typeof(CanvasRenderer));
                progGo.transform.SetParent(tile.Rect, false);
                tile.Progress = progGo.AddComponent<AvGaugeGraphic>();
                tile.Progress.Shape = AvGaugeShape.Bar;
                tile.Progress.raycastTarget = false;
                tile.Progress.gameObject.SetActive(false);

                AvLay.Place(tile.Icon.rectTransform, 6f, 5f, 14f, 14f);
                AvLay.Place(tile.Meta.rectTransform, NodeW - 46f, 4f, 40f, 15f);
                AvLay.Place(tile.Title.rectTransform, 6f, 19f, NodeW - 12f, 25f);
                AvLay.Place(tile.Strike.rectTransform, 6f, 28f, NodeW - 12f, 1f);
                AvLay.Place((RectTransform)tile.Progress.transform, 2f, NodeH - 4f, NodeW - 4f, 3f);

                tile.Hit = AvHit.On(tile.Frame);
                tile.Hit.Hover = h => { tile.Hover = h; PaintTile(tile); };
                tile.Hit.Click = e =>
                {
                    if (!e.dragging && e.button == PointerEventData.InputButton.Left && tile.NodeId != 0)
                        onSelect?.Invoke(tile.NodeId);
                };
                pool.Add(tile);
            }
        }

        private void RebuildLines()
        {
            linesGraphic.ClearGeometry();
            if (cachedNodes == null) { linesGraphic.Commit(); return; }

            for (int i = 0; i < cachedNodes.Length; i++)
            {
                WarFocusNodeView child = cachedNodes[i];
                if (!byId.TryGetValue(child.Id, out var cPos)) continue;
                float cx = cPos.x + NodeW * 0.5f;
                float cyTop = cPos.y;

                DrawPrereqGroup(child.PrereqAll, child.Status, cx, cyTop, dashed: false);
                DrawPrereqGroup(child.PrereqAny, child.Status, cx, cyTop, dashed: true);

                if (child.ExclusiveWith != null)
                {
                    for (int k = 0; k < child.ExclusiveWith.Length; k++)
                    {
                        int otherId = child.ExclusiveWith[k];
                        if (otherId <= child.Id || !byId.TryGetValue(otherId, out var oPos)) continue;
                        DrawExclusiveFork(cPos.x, cPos.y, child.Status, oPos.x, oPos.y, oPos.node.Status);
                    }
                }
            }
            linesGraphic.Commit();
        }

        private void DrawPrereqGroup(int[] parents, WarFocusStatus childStatus, float cx, float cyTop, bool dashed)
        {
            if (parents == null) return;
            for (int i = 0; i < parents.Length; i++)
            {
                if (!byId.TryGetValue(parents[i], out var pPos)) continue;
                float px = pPos.x + NodeW * 0.5f;
                float pyBot = pPos.y + NodeH;
                float midY = (pyBot + cyTop) * 0.5f;

                Color lineCol = LinkColor(pPos.node.Status, childStatus);
                float width = childStatus == WarFocusStatus.Active || childStatus == WarFocusStatus.Completed ? 2f : 1.5f;

                if (Mathf.Abs(px - cx) < 1f)
                {
                    linesGraphic.AddLine(px, pyBot, cx, cyTop, width, lineCol, dashed);
                }
                else
                {
                    linesGraphic.AddLine(px, pyBot, px, midY, width, lineCol, dashed);
                    linesGraphic.AddLine(px, midY, cx, midY, width, lineCol, dashed);
                    linesGraphic.AddLine(cx, midY, cx, cyTop, width, lineCol, dashed);
                }
            }
        }

        private void DrawExclusiveFork(float ax, float ay, WarFocusStatus aStatus, float bx, float by, WarFocusStatus bStatus)
        {
            float leftX = ax < bx ? ax + NodeW : bx + NodeW;
            float rightX = ax < bx ? bx : ax;
            float y = (ay + by) * 0.5f + NodeH * 0.5f;
            bool settled = aStatus == WarFocusStatus.Completed || bStatus == WarFocusStatus.Completed ||
                           aStatus == WarFocusStatus.MutuallyExcluded || bStatus == WarFocusStatus.MutuallyExcluded;
            Color col = settled ? AvInk.Muted.WithAlpha(0.55f) : AvInk.State(AvState.Caution);
            if (rightX > leftX + 2f)
                linesGraphic.AddLine(leftX, y, rightX, y, 1.5f, col, dashed: true);
            float mx = (leftX + rightX) * 0.5f;
            linesGraphic.AddDiamond(mx, y, 5.5f, col);
        }

        private static Color LinkColor(WarFocusStatus parent, WarFocusStatus child)
        {
            if (child == WarFocusStatus.MutuallyExcluded) return AvInk.Muted.WithAlpha(0.32f);
            if (parent == WarFocusStatus.Completed && (child == WarFocusStatus.Completed || child == WarFocusStatus.Active))
                return AvInk.State(AvState.Ready);
            if (parent == WarFocusStatus.Completed && child == WarFocusStatus.Available)
                return AvInk.Select.WithAlpha(0.8f);
            return AvInk.Hairline.WithAlpha(0.55f);
        }

        private static AvIcon NodeIcon(in WarFocusNodeView n)
        {
            if (n.Status == WarFocusStatus.Completed) return AvIcon.Check;
            if (n.Status == WarFocusStatus.Active) return AvIcon.Clock;
            if (n.Status == WarFocusStatus.MutuallyExcluded) return AvIcon.X;
            if (n.Status == WarFocusStatus.Locked) return AvIcon.Lock;
            string b = n.Branch ?? "";
            if (b.IndexOf("AIR", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("SPACE", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Plane;
            if (b.IndexOf("GROUND", StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf("ARMY", StringComparison.OrdinalIgnoreCase) >= 0) return AvIcon.Tank;
            return AvIcon.BuildingFactory;
        }

        public override float Measure(float width) => 176f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (emptyNote.Shown)
                emptyNote.Place(new AvSlot(12f, (s.H - 24f) * 0.5f, Mathf.Max(40f, s.W - 24f), 24f));
            if (pendingCenterId > 0) CenterOnNode(pendingCenterId);
        }

        public override void Restyle()
        {
            backdrop.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), AvInk.Hairline.WithAlpha(0.45f));
            emptyNote.Restyle();
            for (int i = 0; i < pool.Count; i++)
                if (pool[i].NodeId != 0) PaintTile(pool[i]);
            RebuildLines();
        }

        private static void PaintTile(NodeTile t)
        {
            Color fill, border, leftBar, titleCol, metaCol, iconCol;
            switch (t.Status)
            {
                case WarFocusStatus.Completed:
                    Color ready = AvInk.State(AvState.Ready);
                    fill = Color.Lerp(AvInk.Surface, ready, t.Hover ? 0.16f : 0.10f);
                    border = ready.WithAlpha(0.7f);
                    leftBar = ready;
                    titleCol = AvInk.Ink;
                    metaCol = ready;
                    iconCol = ready;
                    break;
                case WarFocusStatus.Active:
                    Color sel = AvInk.Select;
                    fill = Color.Lerp(AvInk.Raised, sel, t.Hover ? 0.20f : 0.14f);
                    border = sel;
                    leftBar = sel;
                    titleCol = AvInk.Ink;
                    metaCol = sel;
                    iconCol = sel;
                    break;
                case WarFocusStatus.Available:
                    Color act = AvInk.Frame;
                    fill = t.Hover ? AvInk.Raised : AvInk.Surface;
                    border = t.Hover ? AvInk.Select : act;
                    leftBar = AvInk.Select;
                    titleCol = AvInk.Ink;
                    metaCol = AvInk.Select;
                    iconCol = AvInk.Ink;
                    break;
                case WarFocusStatus.MutuallyExcluded:
                    fill = AvInk.Inert.WithAlpha(0.6f);
                    border = AvInk.Hairline.WithAlpha(0.28f);
                    leftBar = Color.clear;
                    titleCol = AvInk.Muted;
                    metaCol = AvInk.Muted;
                    iconCol = AvInk.Muted;
                    break;
                default: // Locked
                    fill = AvInk.Ground.WithAlpha(0.85f);
                    border = AvInk.Hairline.WithAlpha(t.Hover ? 0.6f : 0.35f);
                    leftBar = Color.clear;
                    titleCol = AvInk.Dim;
                    metaCol = AvInk.Muted;
                    iconCol = AvInk.Dim;
                    break;
            }
            if (t.Selected)
            {
                border = AvTheme.Picked;
                leftBar = AvTheme.Picked;
            }
            t.Frame.Paint(fill, border);
            t.Frame.SetLeftBar(leftBar.a > 0.01f ? 3f : 0f, leftBar);
            t.Title.color = titleCol;
            t.Meta.color = metaCol;
            t.Icon.color = iconCol;
            t.Strike.color = AvInk.Muted.WithAlpha(0.7f);
            t.Progress.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            t.Progress.FillColor = t.Progress.FillEnd = AvInk.Select;
            t.Progress.SetVerticesDirty();
        }
    }

    internal sealed class FocusInspectorBar : AvPart
    {
        private const float BarH = 104f, PadX = 10f, PadY = 7f;

        private readonly AvFrame frame;
        private readonly Image topRule;
        private readonly TMP_Text title, meta, effects, lore, seatHint;
        private readonly AvControl enactBtn;
        private int currentNodeId;
        private bool canEnact, canTakeSeat, placed;
        private AvSlot lastSlot;
        private AvState statusState = AvState.Inert;

        public FocusInspectorBar(RectTransform parent, Action<int> onStartFocus, Action onTakeSeat)
        {
            Rect = AvLay.Child(parent, "FocusInspector");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            topRule = AvLay.Solid(Rect, "TopRule", Color.clear);

            title = AvText.Make(Rect, "Title", AvTextRole.Head, "SELECT A FOCUS", TextAlignmentOptions.MidlineLeft);
            meta = AvText.Make(Rect, "Meta", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            effects = AvText.Make(Rect, "Effects", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            lore = AvText.Make(Rect, "Lore", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            seatHint = AvText.Make(Rect, "SeatHint", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);
            AvText.Fit(meta, false);
            AvText.Fit(seatHint, false);

            enactBtn = AvControl.Make(Rect, new AvControl.Spec("START FOCUS", () =>
            {
                if (canTakeSeat) onTakeSeat?.Invoke();
                else if (canEnact && currentNodeId > 0) onStartFocus?.Invoke(currentNodeId);
            }, AvButtonStyle.Primary, AvIcon.PlayerPlay));
            enactBtn.SingleLine();
            Restyle();
        }

        public void Bind(in WarFocusTreeView tree, WarFocusNodeView node, bool hasNode, bool hasWar, bool ownFaction, WarSeatView seat, bool seated)
        {
            if (!hasWar)
            {
                currentNodeId = 0;
                canEnact = canTakeSeat = false;
                statusState = AvState.Inert;
                AvText.Set(title, "FOCUS TREE OFFLINE");
                AvText.Set(meta, "");
                AvText.Set(effects, "Theater War is inactive for this mission.");
                AvText.Set(lore, "");
                AvText.Set(seatHint, "");
                enactBtn.gameObject.SetActive(false);
                Restyle();
                return;
            }

            if (!hasNode)
            {
                currentNodeId = 0;
                canEnact = canTakeSeat = false;
                statusState = AvState.Inert;
                AvText.Set(title, "NO FOCUS SELECTED");
                AvText.Set(meta, "");
                AvText.Set(effects, "Click any node in the focus tree above to inspect modifiers and enact.");
                AvText.Set(lore, "");
            }
            else
            {
                currentNodeId = node.Id;
                statusState = node.Status switch
                {
                    WarFocusStatus.Completed => AvState.Ready,
                    WarFocusStatus.Active => AvState.Info,
                    WarFocusStatus.Available => AvState.Ready,
                    WarFocusStatus.MutuallyExcluded => AvState.Danger,
                    _ => AvState.Inert,
                };
                string stTag = node.Status switch
                {
                    WarFocusStatus.Completed => "DONE",
                    WarFocusStatus.Active => "ACTIVE · " + AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, tree.RemainingSeconds))),
                    WarFocusStatus.Available => "AVAILABLE",
                    WarFocusStatus.MutuallyExcluded => "EXCLUDED",
                    _ => "LOCKED",
                };
                AvText.Set(title, node.Title);
                AvText.Set(meta, $"{node.Branch} · {node.DurationSec}s · {stTag}");
                AvText.Set(effects, string.IsNullOrEmpty(node.EffectsSummary) ? "No modifier summary." : node.EffectsSummary);
                AvText.Set(lore, node.Lore ?? "");
            }

            canEnact = false;
            canTakeSeat = false;
            if (!ownFaction)
            {
                AvText.Set(seatHint, "Viewing opposition focus tree (read-only).");
                enactBtn.gameObject.SetActive(false);
            }
            else if (!seated)
            {
                if (!seat.HasPlayerSeat && seat.LocalCanTake)
                {
                    string aiText = tree.ActiveFocusId > 0 && !string.IsNullOrEmpty(tree.ActiveFocusTitle)
                        ? "AI General pursuing: " + tree.ActiveFocusTitle
                        : "AI General idle";
                    AvText.Set(seatHint, aiText);
                    canTakeSeat = true;
                    enactBtn.gameObject.SetActive(true);
                    enactBtn.Label = "TAKE SEAT";
                    enactBtn.SetStyle(AvButtonStyle.Default);
                    enactBtn.Interactable = true;
                    AvTip.Set(enactBtn.Rect, "Take Theater Command seat to choose national focuses.");
                }
                else
                {
                    AvText.Set(seatHint, "Seat held by " + (string.IsNullOrEmpty(seat.HolderName) ? "Commander" : seat.HolderName));
                    enactBtn.gameObject.SetActive(false);
                }
            }
            else
            {
                enactBtn.gameObject.SetActive(true);
                bool avail = hasNode && node.Status == WarFocusStatus.Available;
                canEnact = avail;
                enactBtn.Label = hasNode && node.Status == WarFocusStatus.Active ? "IN PROGRESS"
                    : hasNode && node.Status == WarFocusStatus.Completed ? "COMPLETED" : "START FOCUS";
                enactBtn.SetStyle(avail ? AvButtonStyle.Primary : AvButtonStyle.Quiet);
                enactBtn.Interactable = avail;
                AvText.Set(seatHint, avail ? "Ready to enact immediately."
                    : !hasNode ? ""
                    : node.Status == WarFocusStatus.Active ? "Currently researching this focus."
                    : node.Status == WarFocusStatus.Completed ? "Focus already completed."
                    : node.Status == WarFocusStatus.MutuallyExcluded ? "Blocked by a mutually exclusive focus."
                    : "Complete prerequisite focuses first.");
                AvTip.Set(enactBtn.Rect, avail ? $"Enact {node.Title} ({node.DurationSec}s)." : seatHint.text);
            }

            Restyle();
            if (placed) Place(lastSlot);
        }

        public override float Measure(float width) => BarH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            AvLay.Place(topRule.rectTransform, 0f, 0f, s.W, 1f);
            float iw = Mathf.Max(40f, s.W - 2f * PadX);
            float metaW = Mathf.Min(iw * 0.48f, 200f);
            AvLay.Place(title.rectTransform, PadX, PadY, Mathf.Max(40f, iw - metaW - 6f), 18f);
            AvLay.Place(meta.rectTransform, s.W - PadX - metaW, PadY, metaW, 18f);
            AvLay.Place(effects.rectTransform, PadX, PadY + 20f, iw, 28f);
            AvLay.Place(lore.rectTransform, PadX, PadY + 48f, iw, 22f);

            float botY = s.H - 28f;
            float btnW = enactBtn.gameObject.activeSelf ? 120f : 0f;
            AvLay.Place(seatHint.rectTransform, PadX, botY, Mathf.Max(40f, iw - btnW - (btnW > 0f ? 8f : 0f)), 24f);
            if (btnW > 0f)
                AvLay.Place(enactBtn.Rect, s.W - PadX - btnW, botY - 1f, btnW, 24f);
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            topRule.color = AvInk.Select.WithAlpha(0.45f);
            title.color = AvInk.Ink;
            meta.color = statusState == AvState.Inert ? AvInk.Dim : AvInk.State(statusState);
            effects.color = AvInk.Select;
            lore.color = AvInk.Dim;
            seatHint.color = AvInk.Dim;
            enactBtn.Restyle();
        }
    }
}
