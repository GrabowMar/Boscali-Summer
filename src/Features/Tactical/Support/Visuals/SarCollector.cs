using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal enum SarPhase : byte
    {
        Idle = 0,
        Collecting = 1,
        Processing = 2,
        Complete = 3
    }

    internal sealed class SarCollector
    {
        public const int ImageWidth = 128;
        public const int ImageHeight = 80;
        public const float CollectSeconds = 6f;
        public const float ProcessingSeconds = 2f;
        private const int RangeOversample = 128;
        private const int MaximumRaysPerFrame = 400;
        private const float RayLift = 4000f;
        private const float PreviewInterval = 0.8f;
        private const int MaximumClassified = 4096;

        private const int MaximumUnitSkips = 12;
        private const float UnitSkipStep = 0.05f;

        private enum Surface : byte
        {
            Terrain,
            Smooth,
            Structure,
            Unit,
            Water
        }

        private enum Probe : byte { Hit, Open }

        private readonly Dictionary<int, Surface> surfaces = new Dictionary<int, Surface>();
        private readonly HashSet<int> approved = new HashSet<int>();
        private readonly Color32[] pixels = new Color32[ImageWidth * ImageHeight];
        private SarImageFormer former;
        private Vector3 centreLocal;
        private Vector3 los;
        private Vector3 rangeAxis;
        private float windRoughness;
        private int nextRay;
        private int totalRays;
        private float elapsed;
        private float lastMissionNow;
        private float nextPreview;
        private int layerMask;
        private int rangeOversample = RangeOversample;
        private bool dirty;

        public SarPhase Phase { get; private set; }
        public Texture2D Image { get; private set; }
        public float Progress => totalRays > 0 ? Mathf.Clamp01((float)nextRay / totalRays) : 0f;
        public float ProcessingProgress { get; private set; }
        public double SlantRange { get; private set; }
        public int Contacts { get; set; }

        public bool Visible { get; set; } = true;

        public void Begin(GlobalPosition target, double incidence, double azimuthX, double azimuthZ,
                          double slantRange, double altitude, double sceneHalfSize, int seed, float missionNow)
        {
            if (Image == null)
            {
                Image = new Texture2D(ImageWidth, ImageHeight, TextureFormat.RGBA32, false)
                {
                    name = "BoscaliSarProduct",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            Vector3 local = target.ToLocalPosition();
            if (Runtime.SupportTargeting.TryMapPoint(target, out Vector3 ground)) local = ground;
            centreLocal = local;

            double sinInc = Math.Sin(incidence), cosInc = Math.Cos(incidence);
            rangeAxis = new Vector3((float)azimuthX, 0f, (float)azimuthZ);
            los = new Vector3((float)(azimuthX * sinInc), (float)cosInc, (float)(azimuthZ * sinInc)).normalized;
            SlantRange = slantRange;

            var geometry = new SarGeometry(incidence, azimuthX, azimuthZ, slantRange,
                OrbitMath.Velocity(altitude));
            former = new SarImageFormer(ImageWidth, ImageHeight, sceneHalfSize, geometry, seed);
            rangeOversample = Mathf.Max(32, Mathf.RoundToInt(
                RangeOversample * FxBus.Scales.RenderTargets));
            totalRays = former.RayCount(rangeOversample);
            nextRay = 0;
            elapsed = 0f;
            lastMissionNow = missionNow;
            nextPreview = 0f;
            ProcessingProgress = 0f;
            Contacts = 0;
            dirty = false;
            surfaces.Clear();
            approved.Clear();

            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            float wind = level != null ? level.windSpeed : 5f;
            windRoughness = Mathf.Pow(1f + Mathf.Max(0f, wind) / 6f, 2f);
            layerMask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.WaterMask;

            Clear();
            Phase = SarPhase.Collecting;
        }

        public void Tick(float missionNow)
        {
            if (former == null) return;
            float delta = missionNow > lastMissionNow ? missionNow - lastMissionNow : 0f;
            lastMissionNow = missionNow;
            switch (Phase)
            {
                case SarPhase.Collecting:
                {
                    elapsed += delta;
                    int due = Mathf.Min(totalRays, Mathf.CeilToInt(totalRays * Mathf.Clamp01(elapsed / CollectSeconds)));
                    int budget = Mathf.Min(Mathf.Max(50, Mathf.RoundToInt(
                        MaximumRaysPerFrame * FxBus.Scales.RenderTargets)), due - nextRay);
                    for (int i = 0; i < budget; i++) Cast(nextRay++);
                    if (budget > 0) dirty = true;
                    if (Time.unscaledTime >= nextPreview && dirty && Visible)
                    {
                        nextPreview = Time.unscaledTime + PreviewInterval;
                        Render();
                    }
                    if (nextRay >= totalRays)
                    {
                        Phase = SarPhase.Processing;
                        elapsed = 0f;
                    }
                    break;
                }
                case SarPhase.Processing:
                    elapsed += delta;
                    ProcessingProgress = Mathf.Clamp01(elapsed / ProcessingSeconds);
                    if (elapsed >= ProcessingSeconds)
                    {
                        dirty = true;
                        if (Visible) Render();
                        Phase = SarPhase.Complete;
                    }
                    break;
                case SarPhase.Complete:
                    if (dirty && Visible) Render();
                    break;
            }
        }

        public void Dispose()
        {
            if (Image != null) UnityEngine.Object.Destroy(Image);
            Image = null;
            former = null;
            surfaces.Clear();
            approved.Clear();
            Contacts = 0;
            dirty = false;
            Phase = SarPhase.Idle;
        }

        public bool AddApprovedContact(float relativeX, float relativeY, float relativeZ, float radialVelocity, float sigma)
        {
            if (former == null || Phase == SarPhase.Idle || Contacts >= SpaceWire.MaxContacts ||
                !float.IsFinite(relativeX) || !float.IsFinite(relativeY) || !float.IsFinite(relativeZ) || !float.IsFinite(radialVelocity) || !float.IsFinite(sigma) || sigma <= 0f)
                return false;
            former.Add(relativeX, relativeY, relativeZ, sigma, radialVelocity);
            Contacts++;
            dirty = true;
            return true;
        }

        public bool AddApprovedContact(in FeedContact row)
        {
            if (former == null || !float.IsFinite(row.X) || !float.IsFinite(row.Z) || approved.Contains(row.Id) || approved.Count >= SpaceWire.MaxContacts)
                return false;
            var point = new GlobalPosition(row.X, 0f, row.Z);
            Vector3 local = point.ToLocalPosition();
            if (Runtime.SupportTargeting.TryMapPoint(point, out Vector3 ground)) local = ground;
            Vector3 relative = local - centreLocal;
            if (!AddApprovedContact(relative.x, relative.y, relative.z, SpaceFeedRules.SarContactRadial(row.Moving),
                SpaceFeedRules.SarApprovedSigma)) return false;
            approved.Add(row.Id);
            return true;
        }

        public bool TryProject(in FeedContact row, out Vector2 uv)
        {
            uv = default;
            if (former == null || !float.IsFinite(row.X) || !float.IsFinite(row.Z)) return false;
            var point = new GlobalPosition(row.X, 0f, row.Z);
            Vector3 local = point.ToLocalPosition();
            if (Runtime.SupportTargeting.TryMapPoint(point, out Vector3 ground)) local = ground;
            Vector3 relative = local - centreLocal;
            if (!former.Project(relative.x, relative.y, relative.z, SpaceFeedRules.SarContactRadial(row.Moving), out int column, out int rowIndex)) return false;
            uv = new Vector2((column + 0.5f) / ImageWidth, (ImageHeight - 1 - rowIndex + 0.5f) / ImageHeight);
            return true;
        }

        private void Cast(int index)
        {
            former.PlanRay(index, rangeOversample, out double x, out double z);
            Vector3 ground = centreLocal + new Vector3((float)x, 0f, (float)z);
            Vector3 origin = ground + los * RayLift;

            Probe probe = Trace(origin, out RaycastHit hit, out bool exhausted);
            if (probe == Probe.Hit)
            {
                Vector3 relative = hit.point - centreLocal;

                Surface surface = exhausted ? Surface.Terrain : Classify(hit.collider, hit.point.y);
                former.Add(relative.x, relative.y, relative.z, Backscatter(surface, exhausted ? Vector3.up : hit.normal), 0.0);
                return;
            }

            float sea = Datum.LocalSeaY;
            if (los.y <= 1e-3f) return;
            float t = (origin.y - sea) / los.y;
            Vector3 water = origin - los * t;
            Vector3 offset = water - centreLocal;
            former.Add(offset.x, offset.y, offset.z, 0.003 * windRoughness, 0.0);
        }

        private Probe Trace(Vector3 origin, out RaycastHit hit, out bool exhausted)
        {
            float remaining = RayLift * 2f;
            exhausted = false;
            RaycastHit last = default;
            for (int skips = 0; skips <= MaximumUnitSkips; skips++)
            {
                if (!Physics.Raycast(origin, -los, out hit, remaining, layerMask, QueryTriggerInteraction.Ignore)) return Probe.Open;
                if (Classify(hit.collider, hit.point.y) != Surface.Unit) return Probe.Hit;
                last = hit;
                float advance = hit.distance + UnitSkipStep;
                origin -= los * advance;
                remaining -= advance;
                if (remaining <= 0f) break;
            }
            hit = last;
            exhausted = true;
            return Probe.Hit;
        }

        private Surface Classify(Collider collider, float height)
        {
            if (collider.gameObject.layer == PhysicsLayers.Water) return Surface.Water;
            int id = collider.GetInstanceID();
            if (!surfaces.TryGetValue(id, out Surface known))
            {
                if (collider.GetComponentInParent<Unit>() != null)
                {
                    known = Surface.Unit;
                }
                else
                {
                    string name = collider.name;
                    if (name.IndexOf("terrain", StringComparison.OrdinalIgnoreCase) >= 0) known = Surface.Terrain;
                    else if (name.IndexOf("road", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             name.IndexOf("runway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             name.IndexOf("taxi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             name.IndexOf("apron", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             name.IndexOf("pad", StringComparison.OrdinalIgnoreCase) >= 0)
                        known = Surface.Smooth;
                    else known = Surface.Structure;
                }
                if (surfaces.Count >= MaximumClassified) surfaces.Clear();
                surfaces[id] = known;
            }

            if (known != Surface.Unit && height <= Datum.LocalSeaY + 0.3f) return Surface.Water;
            return known;
        }

        private double Backscatter(Surface surface, Vector3 normal)
        {
            double cosLocal = Math.Max(0.0, Vector3.Dot(normal, los));
            switch (surface)
            {
                case Surface.Smooth:

                    return 0.012 * Math.Pow(cosLocal, 6.0);
                case Surface.Structure:
                {
                    bool wall = Mathf.Abs(normal.y) < 0.35f;
                    if (!wall) return 0.45 * cosLocal + 0.05;

                    float facing = Vector3.Dot(new Vector3(normal.x, 0f, normal.z).normalized, rangeAxis);
                    return facing > 0.25f ? 4.0 * facing : 0.04;
                }
                case Surface.Water:
                    return 0.003 * windRoughness;
                default:
                    return 0.2 * Math.Pow(cosLocal, 1.5);
            }
        }

        private void Render()
        {
            if (former == null || Image == null) return;
            dirty = false;

            double floor = 0.0004 * Math.Pow(SlantRange / 600000.0, 2.0);
            byte[] bytes = former.Form(2, floor);

            for (int row = 0; row < ImageHeight; row++)
            {
                int target = (ImageHeight - 1 - row) * ImageWidth;
                int source = row * ImageWidth;
                for (int column = 0; column < ImageWidth; column++)
                {
                    byte v = bytes[source + column];
                    pixels[target + column] = new Color32(v, v, v, 255);
                }
            }
            Image.SetPixels32(pixels);
            Image.Apply(false);
        }

        private void Clear()
        {
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(6, 8, 7, 255);
            Image.SetPixels32(pixels);
            Image.Apply(false);
        }
    }
}
