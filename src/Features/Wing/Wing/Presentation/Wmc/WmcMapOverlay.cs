using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcMapOverlay
    {
        private const float LineWidth = 2f, NodeSize = 9f, LabelWidth = 190f, LabelHeight = 16f, PingSeconds = 1.2f;
        private const int RingSegments = 32;
        private static readonly Color DraftColor = new Color(1f, 1f, 1f, 0.85f);

        private static readonly Color[] Elements =
        {
            new Color(0.22f, 1f, 0.40f), new Color(0.30f, 0.85f, 1f), new Color(0.72f, 0.58f, 1f), new Color(1f, 0.45f, 0.85f),
        };

        private readonly List<RouteLeg> legs = new List<RouteLeg>();
        private readonly List<RouteRing> rings = new List<RouteRing>();
        private readonly List<Color> legColors = new List<Color>();
        private readonly List<Color> ringColors = new List<Color>();

        private readonly List<Unit> tetherFrom = new List<Unit>(), tetherTo = new List<Unit>();
        private readonly List<Color> tetherColors = new List<Color>();
        private readonly List<Image> lines = new List<Image>();
        private readonly List<Image> nodes = new List<Image>();
        private readonly List<Image> ringImages = new List<Image>();
        private readonly List<TMP_Text> labels = new List<TMP_Text>();
        private readonly List<long> labelKeys = new List<long>();
        private Transform layer;
        private Image ping, ghost;
        private TMP_Text ghostLabel;
        private float ghostRadius = -1f;
        private GlobalPosition pingAt;
        private float pingStart = -1f, nextRefresh, drawnInverse = -1f;
        private int drawnRevision;
        private bool dirty, shown;
        private static Sprite disc, ring;

        public static Color ElementColor(int e) => Elements[e >= 0 && e < Elements.Length ? e : 0];

        public void Dirty() => dirty = true;

        public void Ping(GlobalPosition at)
        {
            pingAt = at;
            pingStart = Time.unscaledTime;
        }

        public void Tick(WmcContext c, bool wmcVisible)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null || !DynamicMap.mapMaximized || map.iconLayer == null)
            {
                Hide();
                return;
            }
            if (layer != map.iconLayer.transform) Rebind(map);
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + WingFidelity.Interval(0.2f);
                Collect(c, wmcVisible);
                Draw(map);
            }
            else if ((dirty && !Mathf.Approximately(Inverse(map), drawnInverse)) || WmcMapProjection.Revision != drawnRevision) Draw(map);
            dirty = false;
            AnimatePing(map);
            DrawGhost(map, c.Map);
        }

        public void LateTick()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (!shown || map == null || map.iconLayer == null || layer != map.iconLayer.transform || !DynamicMap.mapMaximized) return;
            if (WmcMapProjection.Revision != drawnRevision) Draw(map);
        }

        private void DrawGhost(DynamicMap map, WmcMapInput input)
        {
            if (!input.Dragging)
            {
                HideObject(ghost);
                HideObject(ghostLabel);
                return;
            }
            if (ghost == null) ghost = MakeImage("WmcAreaGhost", Ring());
            if (ghostLabel == null)
            {
                ghostLabel = WmcKit.Text((RectTransform)layer, new Rect(0f, 0f, LabelWidth, LabelHeight), "row-sub");
                ghostLabel.isTextObjectScaleStatic = false;
                RectTransform lt = ghostLabel.rectTransform;
                lt.anchorMin = lt.anchorMax = new Vector2(0.5f, 0.5f);
                lt.pivot = Vector2.zero;
                ghostLabel.raycastTarget = false;
                ghostLabel.enableWordWrapping = false;
                ghostLabel.overflowMode = TextOverflowModes.Overflow;
            }
            float inverse = Inverse(map);
            Vector3 at = At(map, input.DragX, input.DragZ);

            float radius = Mathf.Max((At(map, input.DragX + input.DragRadius, input.DragZ) - at).magnitude,
                (At(map, input.DragX, input.DragZ + input.DragRadius) - at).magnitude);
            ghost.rectTransform.localPosition = at;
            ghost.rectTransform.sizeDelta = Vector2.one * Mathf.Max(2f * radius, NodeSize * 2f * inverse);
            ghost.color = new Color(1f, 1f, 1f, 0.9f);
            ghostLabel.rectTransform.localPosition = at + new Vector3(7f, 3f, 0f) * inverse;
            ghostLabel.rectTransform.localScale = Vector3.one * inverse;
            if (!Mathf.Approximately(ghostRadius, input.DragRadius))
            {
                ghostRadius = input.DragRadius;
                ghostLabel.text = "R " + (input.DragRadius / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " KM";
            }
            Show(ghost.gameObject);
            Show(ghostLabel.gameObject);
        }

        private void Collect(WmcContext c, bool wmcVisible)
        {
            legs.Clear();
            rings.Clear();
            legColors.Clear();
            ringColors.Clear();
            tetherFrom.Clear();
            tetherTo.Clear();
            tetherColors.Clear();
            WingService w = WingService.Instance;
            if (w != null && WingSettings.Instance.MapMarkers.Value == HighlightMode.WingAndTargets)
                foreach (WingMember m in w.Members)
                {
                    if (!m.Alive || m.Released) continue;
                    Unit t = WingMarkers.TargetOf(m);
                    if (t == null) continue;
                    tetherFrom.Add(m.Aircraft);
                    tetherTo.Add(t);
                    tetherColors.Add(ElementColor(w.ElementOf(m)));
                }
            if (w != null && w.Selection != null && !c.Client)
                for (int e = 0; e < ElementRoster.MaxElements; e++)
                {
                    if (!w.Roster.InUse(e)) continue;
                    WingPlanner p = w.PlannerOf(e);
                    if (!p.Active || p.Lead == null) continue;
                    RouteView.Task(p.Current, p.Leg, p.Lead.Position, p.Lead.Speed, legs, rings);
                    while (legColors.Count < legs.Count) legColors.Add(ElementColor(e));
                    while (ringColors.Count < rings.Count) ringColors.Add(ElementColor(e));
                }
            if (wmcVisible && c.Draft.Count > 0)
            {
                Vec3 from = WmcMapInput.From(c, out float speed);
                RouteView.Draft(c.Draft, from, speed, legs);
                while (legColors.Count < legs.Count) legColors.Add(DraftColor);
            }
            WingPlans plans = WingPlans.Instance;
            WmcPanel panel = WmcPanel.Instance;
            bool planShowing = wmcVisible && panel != null && panel.OrdersShowing;
            if (w != null && plans != null && !c.Client && (planShowing || plans.Running))
                CollectPlan(w, plans, -1, -1);
        }

        private void CollectPlan(WingService w, WingPlans plans, int selLane, int selStep)
        {
            WingPlan plan = plans.Plan;
            PlanRunner r = plans.Runner;
            bool live = r != null && (r.Running || plans.Completed);
            for (int e = 0; e < WingPlan.Lanes; e++)
            {
                var steps = plan.Steps[e];
                if (steps.Count == 0) continue;
                if (!WingPlans.ElementFrom(w, e, out float x0, out float z0, out float speed) && !PlanEdit.EndPoint(steps[0], out x0, out z0)) continue;
                Color color = ElementColor(e);
                for (int i = 0; i < steps.Count; i++)
                {
                    PlanStep p = steps[i];
                    StepState st = live ? r.State(e, i) : StepState.Pending;
                    bool gone = live && (st == StepState.Done || st == StepState.Skipped), selected = e == selLane && i == selStep;
                    if (!gone)
                    {
                        int first = legs.Count, firstRing = rings.Count;
                        if (p.Kind == PlanKind.Attack)
                        {
                            foreach (uint id in p.Targets ?? new uint[0])
                            {
                                Unit u = WmcContext.UnitOf(id);
                                if (u == null) continue;
                                GlobalPosition t = u.GlobalPosition();
                                legs.Add(new RouteLeg { FromX = x0, FromZ = z0, ToX = t.x, ToZ = t.z, Number = 1, Km = float.NaN, Eta = float.NaN });
                                rings.Add(new RouteRing { X = t.x, Z = t.z, Radius = 400f });
                            }
                        }
                        else if (p.Points != null && p.Points.Length > 0)
                            RouteView.Task(PlanCompile.Order(p, e).Task, 0, new Vec3(x0, 0f, z0), speed, legs, rings);
                        string tag = PlanRules.Name(e, i) + " " + PlanWords.Kind(p.Kind) + " · " + PlanWords.Start(plan, e, i)
                                     + (st == StepState.Held ? " · HELD" : st == StepState.Blocked ? " · BLOCKED" : "");

                        bool anchored = false;
                        for (int j = first; j < legs.Count; j++) anchored |= legs[j].Number > 0;
                        if (!anchored && p.Points != null && p.Points.Length > 0)
                            legs.Add(new RouteLeg { FromX = p.Points[0].X, FromZ = p.Points[0].Z, ToX = p.Points[0].X, ToZ = p.Points[0].Z, Number = 1 });
                        float alpha = selected || st == StepState.Running ? 1f : 0.55f;
                        for (int j = first; j < legs.Count; j++)
                        {
                            RouteLeg l = legs[j];

                            if (j == legs.Count - 1) l.Text = tag;
                            else if (!selected) l.Number = 0;
                            l.Wide = selected;
                            legs[j] = l;
                            Color lc = color;
                            lc.a *= alpha;
                            legColors.Add(lc);
                        }
                        for (int j = firstRing; j < rings.Count; j++)
                        {
                            Color rc = color;
                            rc.a *= alpha;
                            ringColors.Add(rc);
                        }
                    }
                    if (PlanEdit.EndPoint(p, out float ex, out float ez))
                    {
                        x0 = ex;
                        z0 = ez;
                    }
                }
            }
        }

        private static float Inverse(DynamicMap map) => 1f / Mathf.Max(0.01f, map.mapImage.transform.localScale.x);

        private Vector3 At(DynamicMap map, float x, float z) => WmcMapProjection.At(map, layer, x, z);

        private void Draw(DynamicMap map)
        {
            float inverse = Inverse(map);
            bool relief = WmcMapProjection.Relief;
            drawnInverse = inverse;
            drawnRevision = WmcMapProjection.Revision;
            int node = 0, line = 0;
            for (int i = 0; i < legs.Count; i++)
            {
                RouteLeg l = legs[i];
                Color color = legColors[i];
                if (l.Closing) color.a *= 0.5f;
                Vector3 to = At(map, l.ToX, l.ToZ);
                Segment(line++, At(map, l.FromX, l.FromZ), to, (l.Wide ? 1.5f * LineWidth : LineWidth) * inverse, color);
                if (l.Number <= 0) continue;
                Image n = Node(node);
                n.rectTransform.localPosition = to;
                n.rectTransform.sizeDelta = Vector2.one * NodeSize * inverse;
                if (n.color != color) n.color = color;
                Show(n.gameObject);
                TMP_Text label = Label(node);
                label.rectTransform.localPosition = to + new Vector3(7f, 3f, 0f) * inverse;
                label.rectTransform.localScale = Vector3.one * inverse;
                long key = Key(l);
                if (labelKeys[node] != key)
                {
                    labelKeys[node] = key;
                    label.text = l.Text != null ? l.Text
                        : l.Action == ArrivalAction.None || l.Action == ArrivalAction.Orbit
                        ? RouteView.Label(l) : RouteView.Label(l) + " · " + (l.Action == ArrivalAction.Land ? "LAND" : "CARGO");
                }
                if (label.color != color) label.color = color;
                Show(label.gameObject);
                node++;
            }
            int ringShown = 0;
            for (int i = 0; i < rings.Count; i++)
            {
                Color color = ringColors[i];
                color.a *= 0.8f;
                RouteRing g = rings[i];
                if (relief)
                {
                    Vector3 prev = At(map, g.X + g.Radius, g.Z);
                    for (int k = 1; k <= RingSegments; k++)
                    {
                        float a = k * 2f * Mathf.PI / RingSegments;
                        Vector3 next = At(map, g.X + Mathf.Cos(a) * g.Radius, g.Z + Mathf.Sin(a) * g.Radius);
                        Segment(line++, prev, next, LineWidth * inverse, color);
                        prev = next;
                    }
                    continue;
                }
                Image r = RingImage(ringShown++);
                r.rectTransform.localPosition = At(map, g.X, g.Z);
                r.rectTransform.sizeDelta = Vector2.one * Mathf.Max(2f * g.Radius * map.mapDisplayFactor, NodeSize * 2f * inverse);
                if (r.color != color) r.color = color;
                Show(r.gameObject);
            }

            for (int i = 0; i < tetherFrom.Count; i++)
            {
                if (!IconAt(tetherFrom[i], out Vector3 from) || !IconAt(tetherTo[i], out Vector3 to)) continue;
                Color color = tetherColors[i];
                color.a = 0.55f;
                Segment(line++, from, to, inverse, color);
            }

            for (int i = line; i < lines.Count; i++) HideObject(lines[i]);
            for (int i = node; i < nodes.Count; i++)
            {
                HideObject(nodes[i]);
                HideObject(labels[i]);
            }
            for (int i = ringShown; i < ringImages.Count; i++) HideObject(ringImages[i]);
            shown = true;
        }

        private bool IconAt(Unit unit, out Vector3 at)
        {
            at = default;
            if (unit == null || !DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon) || icon == null || icon.iconImage == null ||
                !icon.iconImage.gameObject.activeInHierarchy) return false;
            at = layer.InverseTransformPoint(icon.iconImage.transform.position);
            at.z = 0f;
            return true;
        }

        private void Segment(int i, Vector3 from, Vector3 to, float width, Color color)
        {
            Vector3 d = to - from;
            Image img = Line(i);
            RectTransform rt = img.rectTransform;
            rt.localPosition = from;
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            rt.sizeDelta = new Vector2(d.magnitude, width);
            if (img.color != color) img.color = color;
            Show(img.gameObject);
        }

        private static long Key(in RouteLeg l)
        {
            long km = float.IsNaN(l.Km) ? 0xFFFFF : (long)(l.Km * 10f) & 0xFFFFF;
            long eta = float.IsNaN(l.Eta) ? 0xFFFFF : (long)l.Eta & 0xFFFFF;
            return (((long)l.Number << 44) | (km << 24) | (eta << 4) | (long)l.Action) ^ ((long)(l.Text?.GetHashCode() ?? 0) << 12);
        }

        private void AnimatePing(DynamicMap map)
        {
            if (pingStart < 0f) return;
            float t = (Time.unscaledTime - pingStart) / PingSeconds;
            if (ping == null) ping = MakeImage("WmcPing", Ring());
            if (t >= 1f)
            {
                pingStart = -1f;
                HideObject(ping);
                return;
            }
            float inverse = Inverse(map);
            ping.rectTransform.localPosition = At(map, pingAt.x, pingAt.z);
            ping.rectTransform.sizeDelta = Vector2.one * Mathf.Lerp(24f, 96f, t) * inverse;
            ping.color = new Color(1f, 1f, 1f, 1f - t);
            Show(ping.gameObject);
        }

        public void Hide()
        {
            if (!shown && pingStart < 0f) return;
            foreach (Image i in lines) HideObject(i);
            foreach (Image i in nodes) HideObject(i);
            foreach (TMP_Text t in labels) HideObject(t);
            foreach (Image i in ringImages) HideObject(i);
            HideObject(ping);
            HideObject(ghost);
            HideObject(ghostLabel);
            pingStart = -1f;
            shown = false;
        }

        public void Destroy()
        {
            foreach (Image i in lines) if (i != null) Object.Destroy(i.gameObject);
            foreach (Image i in nodes) if (i != null) Object.Destroy(i.gameObject);
            foreach (TMP_Text t in labels) if (t != null) Object.Destroy(t.gameObject);
            foreach (Image i in ringImages) if (i != null) Object.Destroy(i.gameObject);
            if (ping != null) Object.Destroy(ping.gameObject);
            if (ghost != null) Object.Destroy(ghost.gameObject);
            if (ghostLabel != null) Object.Destroy(ghostLabel.gameObject);
            ghost = null;
            ghostLabel = null;
            ghostRadius = -1f;
            lines.Clear();
            nodes.Clear();
            labels.Clear();
            labelKeys.Clear();
            ringImages.Clear();
            ping = null;
            layer = null;
            pingStart = -1f;
            shown = false;
        }

        private void Rebind(DynamicMap map)
        {
            Destroy();
            layer = map.iconLayer.transform;
        }

        private Image Line(int i)
        {
            while (lines.Count <= i)
            {
                Image img = MakeImage("WmcRouteLine", null);
                img.rectTransform.pivot = new Vector2(0f, 0.5f);

                img.rectTransform.SetAsFirstSibling();
                lines.Add(img);
            }
            return lines[i];
        }

        private Image Node(int i)
        {
            while (nodes.Count <= i) nodes.Add(MakeImage("WmcRoutePoint", Disc()));
            return nodes[i];
        }

        private TMP_Text Label(int i)
        {
            while (labels.Count <= i)
            {
                TMP_Text t = WmcKit.Text((RectTransform)layer, new Rect(0f, 0f, LabelWidth, LabelHeight), "row-sub");
                t.isTextObjectScaleStatic = false;
                RectTransform rt = t.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = Vector2.zero;
                t.raycastTarget = false;
                t.enableWordWrapping = false;
                t.overflowMode = TextOverflowModes.Overflow;
                labels.Add(t);
                labelKeys.Add(-1L);
            }
            return labels[i];
        }

        private Image RingImage(int i)
        {
            while (ringImages.Count <= i)
            {
                Image img = MakeImage("WmcOrbitRing", Ring());
                img.rectTransform.SetAsFirstSibling();
                ringImages.Add(img);
            }
            return ringImages[i];
        }

        private Image MakeImage(string name, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(layer, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            img.preserveAspect = sprite != null;
            go.SetActive(false);
            return img;
        }

        private static void Show(GameObject go)
        {
            if (!go.activeSelf) go.SetActive(true);
        }

        private static void HideObject(Component c)
        {
            if (c != null && c.gameObject.activeSelf) c.gameObject.SetActive(false);
        }

        internal static Sprite Disc() => disc != null ? disc : disc = Circle("WmcDisc", 16, 0f);

        internal static Sprite Ring() => ring != null ? ring : ring = Circle("WmcRing", 64, 2f);

        private static Sprite Circle(string name, int size, float stroke)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            float c = size * 0.5f, outer = c - 1f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - c) * (x + 0.5f - c) + (y + 0.5f - c) * (y + 0.5f - c));
                    float a = Mathf.Clamp01(outer - d + 0.5f);
                    if (stroke > 0f) a *= Mathf.Clamp01(d - (outer - stroke) + 0.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply(false, true);
            Sprite s = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            s.name = name;
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }
    }
}
