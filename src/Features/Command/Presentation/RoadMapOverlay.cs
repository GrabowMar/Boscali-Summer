using System;
using RoadPathfinding;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed class RoadMapOverlay : MapInkOverlay<RoadMapOverlay.RoadGraphic>
{
    internal static RoadMapOverlay Active { get; private set; }

    public new void Configure(CommandSettings config)
    {
        base.Configure(config);
        Active = this;
    }

    private void OnDisable()
    {
        if (Active == this) Active = null;
    }

    public bool Visible => settings != null && settings.MapRoads.Value;

    public void SetVisible(bool visible)
    {
        if (settings != null) settings.MapRoads.Value = visible;
    }

    protected override string RootName => "BoscaliRoads";

    protected override bool Wanted =>
        settings.MapRoads.Value && MfdTerrainRelief.IsDrawing;

    [RequireComponent(typeof(CanvasRenderer))]
    [DefaultExecutionOrder(101)]
    internal sealed class RoadGraphic : MaskableGraphic
    {
        private const int VertexBudget = 30000;
        private const float MinimumStepPixels = 2f;
        private static readonly Color32 Casing = new Color32(10, 16, 22, 185);
        private static readonly Color32 Core = new Color32(214, 198, 158, 225);

        private Vector2[] points = new Vector2[1024];
        private int count, revision = -1;
        private float lastScale;

        protected override void OnEnable()
        {
            base.OnEnable();
            revision = -1;
        }

        private void LateUpdate()
        {
            MfdMapProjection projection = MfdMapProjection.Instance;
            if (!projection.IsActive) return;
            float scale = transform.lossyScale.x;
            if (projection.Revision == revision && scale == lastScale) return;
            revision = projection.Revision; lastScale = scale;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            RoadNetwork network = level != null ? level.roadNetwork : null;
            MfdMapProjection projection = MfdMapProjection.Instance;
            if (network?.roads == null || !projection.IsActive) return;
            float scale = Mathf.Max(.001f, Mathf.Abs(transform.lossyScale.x));
            const float minimumStepSq = MinimumStepPixels * MinimumStepPixels;
            foreach (Road road in network.roads)
            {
                if (road?.points == null || road.points.Count < 2) continue;
                count = 0;
                int last = road.points.Count - 1;
                for (int i = 0; i <= last; i++)
                {
                    GlobalPosition at = road.points[i];
                    if (!projection.TryProject(at.x, at.z, out float x, out float y))
                    {
                        if (!Flush(vh, scale)) return;
                        continue;
                    }
                    Vector2 pixel = new Vector2(x, y) * scale;
                    if (count > 0 && i < last && (pixel - points[count - 1]).sqrMagnitude < minimumStepSq) continue;
                    if (count == points.Length) Array.Resize(ref points, count * 2);
                    points[count++] = pixel;
                }
                if (!Flush(vh, scale)) return;
            }
        }

        private bool Flush(VertexHelper vh, float scale)
        {
            int length = count;
            count = 0;
            if (length < 2) return true;
            if (vh.currentVertCount + length * MapStroke.RibbonVertices * 2 > VertexBudget) return false;
            float toLocal = 1f / scale;
            MapStroke.Ribbon(vh, points, 0, length, toLocal, 1.3f, .8f, Casing);
            MapStroke.Ribbon(vh, points, 0, length, toLocal, .72f, .8f, Core);
            return true;
        }
    }
}
