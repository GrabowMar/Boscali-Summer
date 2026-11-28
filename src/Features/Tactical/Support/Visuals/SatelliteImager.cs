using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal readonly struct OpticalBracket
    {
        public readonly int Id;
        public readonly Vector2 Uv;
        public readonly ProbableClass Class;
        public readonly bool Moving;
        public readonly string Label;

        public OpticalBracket(int id, Vector2 uv, ProbableClass probable, bool moving, string label)
        {
            Id = id; Uv = uv; Class = probable; Moving = moving; Label = label;
        }
    }

    internal sealed class SatelliteImager : MonoBehaviour
    {
        public const float MaxStandoff = 24000f;
        public const float MinStandoff = 250f;

        private const float HazeOpticalDepth = 1.2f;
        private static readonly Color HazeColour = new Color(0.62f, 0.66f, 0.70f, 1f);

        private int width = 640;
        private int height = 400;
        private Camera cam;
        private RenderTexture colour;
        private float nextFrame;
        private int enabledFrame = -1;
        private float standoff = MinStandoff;
        private float softness;
        private OpticalVerdict verdict = OpticalVerdict.Ok;
        private bool posed, cleared;

        private bool fogSaved;
        private int fogSavedFrame;
        private bool fogWas = true;
        private FogMode fogModeWas;
        private float fogDensityWas;
        private Color fogColourWas;

        private readonly FeedContact[] rows = new FeedContact[SpaceWire.MaxContacts];
        private readonly GlobalPosition[] rowPoints = new GlobalPosition[SpaceWire.MaxContacts];
        private readonly string[] rowLabels = new string[SpaceWire.MaxContacts];
        private int rowCount;
        private readonly List<OpticalBracket> brackets = new List<OpticalBracket>(SpaceWire.MaxContacts);

        public Texture Output => Renders ? colour : null;
        public int FramesRendered { get; private set; }

        public bool Ready => colour != null;

        public bool Visible { get; set; } = true;

        public bool NightCapable { get; set; }

        private bool Renders => verdict == OpticalVerdict.Ok || (verdict == OpticalVerdict.NightUnavailable && NightCapable);

        public OpticalVerdict Verdict => verdict;

        public string Words => SpaceFeedRules.OpticalRefusal(verdict);

        public IReadOnlyList<OpticalBracket> Brackets => brackets;

        public static SatelliteImager Create(int pixelsWide, int pixelsHigh)
        {
            var go = new GameObject("BoscaliStationImager");
            DontDestroyOnLoad(go);
            go.SetActive(false);
            SatelliteImager imager = go.AddComponent<SatelliteImager>();
            float scale = FxBus.Scales.RenderTargets;
            int width = Mathf.RoundToInt(pixelsWide * scale);
            int height = Mathf.RoundToInt(pixelsHigh * scale);
            imager.width = Mathf.Clamp(width - width % 2, 64, 2048);
            imager.height = Mathf.Clamp(height - height % 2, 64, 2048);
            go.SetActive(true);
            return imager;
        }

        private void Awake()
        {
            colour = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "BoscaliStationEO" };
            colour.Create();
            if (!FxRtPool.Own(colour))
            {
                colour.Release();
                Destroy(colour);
                colour = null;
            }
            cam = gameObject.AddComponent<Camera>();
            cam.enabled = false;
            cam.targetTexture = colour;
            cam.aspect = width / (float)height;
            cam.nearClipPlane = 20f;
            cam.farClipPlane = MaxStandoff * 3.5f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.depth = -10f;
            cam.cullingMask = WorldMask();

            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            if (data != null)
            {
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                data.renderShadows = true;
            }

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        private static int WorldMask()
        {
            int excluded = (1 << PhysicsLayers.UI) | (1 << PhysicsLayers.HUD) | (1 << PhysicsLayers.Cockpit);
            int world = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.DefaultMask | (int)PhysicsLayers.WaterMask |
                        (int)PhysicsLayers.ShipsMask | (int)PhysicsLayers.EffectsMask | (int)PhysicsLayers.TransparentFXMask;
            return world & ~excluded;
        }

        public void SetSky(bool known, in WeatherViewSample sky)
        {
            verdict = SpaceFeedRules.Optical(known, sky);
            softness = Renders ? SpaceFeedRules.Softness(sky) : 0f;
            if (!Renders)
            {
                posed = false;
                brackets.Clear();
                ClearPicture();
            }
        }

        private void ClearPicture()
        {
            if (colour == null || cleared) return;
            cleared = true;
            if (cam != null) cam.enabled = false;
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = colour;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = previous;
        }

        public void SetApprovedContacts(IReadOnlyList<FeedContact> hostMirroredContacts)
        {
            int had = rowCount;
            rowCount = 0;
            if (hostMirroredContacts != null)
            {
                float now = Runtime.SupportManager.MissionNow();
                bool filter = SpaceRules.MissionTime(now);
                for (int i = 0; i < hostMirroredContacts.Count && rowCount < rows.Length; i++)
                {
                    FeedContact row = hostMirroredContacts[i];
                    if (!float.IsFinite(row.X) || !float.IsFinite(row.Z)) continue;
                    if (filter && row.Expires <= now) continue;
                    FeedContact old = rows[rowCount];
                    bool same = rowCount < had && old.Id == row.Id && old.X == row.X && old.Z == row.Z && old.Class == row.Class && old.Percent == row.Percent;
                    if (!same)
                    {
                        var point = new GlobalPosition(row.X, 0f, row.Z);
                        Vector3 local = point.ToLocalPosition();
                        if (Runtime.SupportTargeting.TryMapPoint(point, out Vector3 ground)) local = ground;
                        rowPoints[rowCount] = local.ToGlobalPosition();
                        rowLabels[rowCount] = SpaceFeedRules.ContactLabel(row.Class, row.Percent);
                    }
                    rows[rowCount] = row;
                    rowCount++;
                }
            }
            Project();
        }

        public void Aim(Vector3 aimLocal, Vector3 lineOfSight, Vector3 along, float footprint, float framesPerSecond)
        {
            if (cam == null || colour == null || !Renders) return;
            cleared = false;
            Vector3 los = lineOfSight.sqrMagnitude > 1e-6f ? lineOfSight.normalized : Vector3.up;

            standoff = Mathf.Clamp(footprint * 2.8f, MinStandoff, MaxStandoff);
            Vector3 camPos = aimLocal + los * standoff;

            float minAlt = aimLocal.y + Mathf.Max(50f, standoff * 0.12f);
            if (camPos.y < minAlt) camPos.y = minAlt;
            transform.position = camPos;

            Vector3 up = Vector3.ProjectOnPlane(along, los);
            if (up.sqrMagnitude < 1e-4f) up = Vector3.ProjectOnPlane(Vector3.forward, los);
            transform.rotation = Quaternion.LookRotation((aimLocal - camPos).normalized, up.normalized);

            float tall = footprint / Mathf.Max(0.1f, cam.aspect);
            cam.fieldOfView = Mathf.Clamp(2f * Mathf.Atan(tall * 0.5f / standoff) * Mathf.Rad2Deg, 8f, 55f);
            cam.nearClipPlane = Mathf.Max(2f, standoff * 0.015f);
            cam.farClipPlane = standoff * 4.0f;
            posed = true;
            Project();

            if (!Visible) return;
            float interval = 1f / Mathf.Clamp(framesPerSecond, 0.5f, 15f);
            if (Time.unscaledTime >= nextFrame)
            {
                nextFrame = Time.unscaledTime + interval;
                cam.enabled = true;
                enabledFrame = Time.frameCount;
            }
        }

        public bool TryProject(Vector3 local, out Vector2 uv)
        {
            uv = default;
            if (cam == null || !posed || !Renders) return false;
            Vector3 view = cam.WorldToViewportPoint(local);
            uv = new Vector2(view.x, view.y);
            return view.z > 0f && view.x >= 0f && view.x <= 1f && view.y >= 0f && view.y <= 1f;
        }

        private void Project()
        {
            brackets.Clear();
            if (cam == null || !posed || !Renders) return;
            for (int i = 0; i < rowCount; i++)
            {
                Vector3 view = cam.WorldToViewportPoint(rowPoints[i].ToLocalPosition());
                if (view.z <= 0f || view.x < 0f || view.x > 1f || view.y < 0f || view.y > 1f) continue;
                brackets.Add(new OpticalBracket(rows[i].Id, new Vector2(view.x, view.y), rows[i].Class, rows[i].Moving, rowLabels[i]));
            }
        }

        private void LateUpdate()
        {
            if (cam != null && cam.enabled && Time.frameCount > enabledFrame) cam.enabled = false;

            if (fogSaved && Time.frameCount > fogSavedFrame) RestoreFog();
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera != cam) return;
            if (!fogSaved)
            {
                fogWas = RenderSettings.fog;
                fogModeWas = RenderSettings.fogMode;
                fogDensityWas = RenderSettings.fogDensity;
                fogColourWas = RenderSettings.fogColor;
                fogSaved = true;
                fogSavedFrame = Time.frameCount;
            }

            if (softness > 0.01f)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = HazeColour;
                RenderSettings.fogDensity = Mathf.Sqrt(HazeOpticalDepth * softness) / Mathf.Max(MinStandoff, standoff);
            }
            else RenderSettings.fog = false;
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera != cam) return;
            RestoreFog();
            FramesRendered++;
        }

        private void RestoreFog()
        {
            if (!fogSaved) return;
            RenderSettings.fog = fogWas;
            RenderSettings.fogMode = fogModeWas;
            RenderSettings.fogDensity = fogDensityWas;
            RenderSettings.fogColor = fogColourWas;
            fogSaved = false;
        }

        private void OnDisable() => RestoreFog();

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            RestoreFog();
            brackets.Clear();
            rowCount = 0;
            if (cam != null) cam.targetTexture = null;
            if (colour != null)
            {
                colour.Release();
                Destroy(colour);
            }
            FxRtPool.Disown(colour);
        }
    }
}
