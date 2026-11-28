using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.DynamicOperations.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.DynamicOperations.Runtime
{
    internal sealed class ContractHud : MonoBehaviour, ISceneService
    {
        private const int MaxMarkers = OperationBoard.MaximumCards;
        private const float ContentSeconds = 0.5f;
        private const float EdgeMarginX = 170f;
        private const float EdgeMarginY = 130f;

        private OperationsManager manager;
        private readonly HudMarkerCanvas canvas = new HudMarkerCanvas();
        private ContractMarker[] markers;
        private readonly ContractCard[] cards = new ContractCard[MaxMarkers];
        private int cardCount;
        private float nextContent, textSize;
        private bool styleWarned;
        private bool wanted;
        private Vector3 self;

        internal void Configure(OperationsManager owner)
        {
            manager = owner;
            for (int i = 0; i < cards.Length; i++) cards[i] = default;
        }

        public void ResetForScene()
        {
            VanillaHudStyle.Invalidate();
            canvas.Clear();
            markers = null; cardCount = 0;
            nextContent = 0f; textSize = 0f;
            for (int i = 0; i < cards.Length; i++) cards[i] = default;
            ground.Clear();
        }

        private readonly Dictionary<long, (float y, bool hit, float retry)> ground = new Dictionary<long, (float, bool, float)>();
        private const float MarkerGroundClearanceM = 12f;

        private float GroundY(float x, float z)
        {
            long key = ((long)Mathf.RoundToInt(x) << 32) ^ (uint)Mathf.RoundToInt(z);
            if (ground.TryGetValue(key, out var known) && (known.hit || Time.unscaledTime < known.retry)) return known.y;
            if (ground.Count > 64) ground.Clear();
            Vector3 top = new GlobalPosition(x, 9000f, z).ToLocalPosition();
            bool hit = Physics.Raycast(top, Vector3.down, out RaycastHit ray, 12000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            float y;
            if (hit)
            {
                y = Mathf.Max(0f, ray.point.ToGlobalPosition().y) + MarkerGroundClearanceM;
            }
            else if (TrySampleTerrainY(x, z, out float terrainY))
            {
                y = Mathf.Max(0f, terrainY) + MarkerGroundClearanceM;
            }
            else
            {
                y = MarkerGroundClearanceM;
            }
            ground[key] = (y, hit, Time.unscaledTime + 2f);
            return y;
        }

        private static bool TrySampleTerrainY(float globalX, float globalZ, out float globalY)
        {
            globalY = 0f;
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0) return false;
            Vector3 local = new GlobalPosition(globalX, 0f, globalZ).ToLocalPosition();
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null) continue;
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (local.x < origin.x || local.x > origin.x + size.x || local.z < origin.z || local.z > origin.z + size.z)
                    continue;
                float localY = origin.y + terrain.SampleHeight(local);
                globalY = new Vector3(local.x, localY, local.z).ToGlobalPosition().y;
                return true;
            }
            return false;
        }

        private void OnDestroy() => ResetForScene();

        private void OnEnable() => HudLayer.Paint += OnPaint;

        private void OnDisable() => HudLayer.Paint -= OnPaint;

        private void Update()
        {
            if (manager == null) { Hide(); return; }
            if (!CockpitOverlayGate.Open() || !GameManager.GetLocalAircraft(out Aircraft aircraft) ||
                aircraft == null || aircraft.disabled || aircraft.HasEjected())
            { Hide(); return; }

            if (Time.unscaledTime >= nextContent)
            {
                nextContent = Time.unscaledTime + ContentSeconds;
                Pull();
            }
            if (cardCount == 0) { Hide(); return; }

            Camera camera = SceneSingleton<CameraStateManager>.i != null
                ? SceneSingleton<CameraStateManager>.i.mainCamera
                : Camera.main;
            if (camera == null) { Hide(); return; }
            bool layer = HudLayer.Enabled && HudLayer.Ensure();
            if (canvas.Root != null && layer != canvas.InLayer) ResetForScene();
            if (canvas.Root == null) Build(layer);
            if (canvas.Root == null) return;

            self = aircraft.transform.position.ToGlobalPosition().AsVector3();
            wanted = true;
            if (!canvas.InLayer) Render(camera, default);
        }

        private void OnPaint(HudView view)
        {
            if (!canvas.InLayer || !wanted || canvas.Root == null || !view.Valid || !HudLayer.Enabled) return;
            canvas.FitToLayer(view);
            Render(view.Cam, view);
        }

        private void Pull()
        {
            IReadOnlyList<SecondaryObjectiveView> views = manager.Objectives;
            cardCount = 0;
            if (manager.IsFresh && views != null)
                for (int i = 0; i < views.Count && cardCount < MaxMarkers; i++)
                    if (ContractCard.TryRead(views[i], out ContractCard card) &&
                        (manager.SelectedForHud == 0 || card.Id == manager.SelectedForHud)) cards[cardCount++] = card;
        }

        private void Render(Camera camera, HudView hud)
        {
            float canvasHeight = canvas.Root.rect.height;
            float halfWidth = canvas.Root.rect.width * 0.5f - EdgeMarginX;
            float halfHeight = canvasHeight * 0.5f - EdgeMarginY;
            if (halfWidth < 1f || halfHeight < 1f) { Hide(); return; }

            float size = VanillaHudStyle.OverlayTextSize;
            if (float.IsFinite(size) && size >= 1f && !Mathf.Approximately(size, textSize))
            {
                textSize = size;
                for (int i = 0; i < markers.Length; i++) markers[i].SetTextSize(size);
            }
            bool metric = VanillaHudStyle.Metric;
            VanillaHudStyle.Palette colours = VanillaHudStyle.Colours;

            int visible = 0;
            for (int i = 0; i < markers.Length; i++)
            {
                ContractMarker marker = markers[i];
                if (i >= cardCount || !cards[i].HasMarker)
                {
                    marker.SetVisible(false);
                    continue;
                }

                ContractCard card = cards[i];
                GlobalPosition target = new GlobalPosition(card.X, GroundY(card.X, card.Z), card.Z);
                Vector3 world = target.ToLocalPosition();
                if (!Project(camera, hud, world, halfWidth, halfHeight, out float x, out float y, out float bearing, out bool clamped))
                {
                    marker.SetVisible(false);
                    continue;
                }

                Vector3 toTarget = target.AsVector3() - self;
                marker.SetVisible(true);
                marker.Place(x, y);
                marker.SetPointer(bearing, clamped);

                float range = toTarget.magnitude;
                marker.SetRing(card.Radius, range, canvasHeight, camera, clamped, Ranged(colours.AllClear, range));
                float distance = ContractMarkerMath.Distance(self.x, self.z, card.X, card.Z);
                marker.SetLabel(card, distance, metric, x, halfWidth, clamped, Ranged(colours.AllClear, range), Ranged(ToneColour(colours, card.Tone), range));
                visible++;
            }

            if (visible == 0) return;
            ResolveLabels();
        }

        private void ResolveLabels()
        {
            for (int i = 0; i < markers.Length; i++)
                if (markers[i].Visible) markers[i].DecayNudge();
            for (int i = 0; i < markers.Length; i++)
            {
                if (!markers[i].Visible) continue;
                for (int j = i + 1; j < markers.Length; j++)
                {
                    if (!markers[j].Visible) continue;
                    Vector2 delta = markers[j].LabelAnchor - markers[i].LabelAnchor;
                    if (delta.sqrMagnitude >= ContractMarkerLook.LabelSeparation * ContractMarkerLook.LabelSeparation) continue;
                    markers[j].Nudge(delta.x, delta.y, Time.deltaTime);
                    markers[i].Nudge(-delta.x, -delta.y, Time.deltaTime);
                }
            }
            for (int i = 0; i < markers.Length; i++)
                if (markers[i].Visible) markers[i].GlideLabel();
        }

        private static Color Ranged(Color c, float metres)
        {
            Rgba r = HudInk.Range(c.ToRgba(), metres);
            return new Color(r.R, r.G, r.B, r.A);
        }

        private static Color ToneColour(VanillaHudStyle.Palette colours, MarkerTone tone) =>
            tone == MarkerTone.Caution ? colours.Warning : colours.AllClear;

        private bool Project(Camera camera, HudView hud, Vector3 world, float halfWidth, float halfHeight,
            out float x, out float y, out float bearing, out bool clamped)
        {
            x = 0f; y = 0f; bearing = 0f; clamped = false;
            if (canvas.Project(camera, hud, world, out Vector2 local))
            {
                bearing = Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg;
                clamped = ContractMarkerMath.TryClampToBox(local.x, local.y, halfWidth, halfHeight,
                    out float cx, out float cy);
                x = cx;
                y = cy;
                return true;
            }

            Vector3 local3 = camera.transform.InverseTransformPoint(world);
            float angle = Mathf.Atan2(local3.y, local3.x);
            bearing = angle * Mathf.Rad2Deg;
            if (!ContractMarkerMath.TryEdgePoint(Mathf.Cos(angle), Mathf.Sin(angle), halfWidth, halfHeight,
                    out float ex, out float ey))
                return false;
            x = ex;
            y = ey;
            clamped = true;
            return true;
        }

        private void Hide()
        {
            wanted = false;
            if (markers == null) return;
            for (int i = 0; i < markers.Length; i++) markers[i].SetVisible(false);
        }

        private void Build(bool layer)
        {
            if (!VanillaHudStyle.TryCockpit(out VanillaHudStyle.CockpitStyle style))
            {
                if (!styleWarned)
                {
                    styleWarned = true;
                    Plugin.Logger?.LogWarning("[Operations] Vanilla cockpit marker style unavailable; contract markers stay hidden.");
                }
                return;
            }

            canvas.Create("Boscali Contract Markers", transform, layer);
            markers = new ContractMarker[MaxMarkers];
            for (int i = 0; i < markers.Length; i++)
            {
                markers[i] = new ContractMarker(canvas.Root, "Contract " + i, style);
                markers[i].SetVisible(false);
            }
            foreach (Graphic graphic in canvas.Root.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        }
    }
}
