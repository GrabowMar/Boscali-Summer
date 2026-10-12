using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Effects.Configuration;
using BoscaliSummer.Features.Effects.Fire;

namespace BoscaliSummer.Features.Effects.Buildings
{
    internal sealed class RuinAftermathManager : MonoBehaviour, ISceneService
    {
        private sealed class RuinSite
        {
            public GlobalPosition Position;
            public Vector2 HalfExtents;
            public float Born;
            public bool Desired;
            public FuelDepotSmokePool.Visual Smoke;
        }

        public static RuinAftermathManager Instance { get; private set; }

        private readonly List<RuinSite> ruins = new List<RuinSite>(128);
        private readonly FuelDepotSmokePool smokePool = new FuelDepotSmokePool(24);
        private readonly CollapseBurstPool collapsePool = new CollapseBurstPool();
        private readonly RuinDebrisPool debrisPool = new RuinDebrisPool();
        private float nextSelection;
        private float nextVisualTick;

        private EffectsSettings Settings { get; set; }

        internal void Configure(EffectsSettings fire)
        {
            Settings = fire;
            collapsePool.Configure(fire);
        }

        private void Awake() { Instance = this; debrisPool.Landing = collapsePool.EmitLanding; }
        private void Start() { if (!GameManager.IsHeadless) collapsePool.Warm(); }

        private void OnDestroy()
        {
            Clear();
            if (Instance == this) Instance = null;
        }

        public void ResetForScene() { Clear(); if (isActiveAndEnabled) Start(); }
        internal void LandingDust(GlobalPosition position) => collapsePool.EmitLanding(position, 3f);
        internal void SectionDust(GlobalPosition position, float size) => collapsePool.EmitLanding(position, size);
        internal void AuditDust(IDictionary<string, object> state) => collapsePool.Audit(state, "collapseDust");

        internal void RegisterRuin(
            GlobalPosition position, Vector2 halfExtents, float ageSeconds = 0f,
            bool collapseBurst = true, bool genericDebris = true)
        {
            for (int i = 0; i < ruins.Count; i++)
                if ((ruins[i].Position - position).sqrMagnitude < 64f) return;
            if (ruins.Count >= Settings.MaximumPersistentRuins) return;

            halfExtents.x = Mathf.Clamp(halfExtents.x, 3f, 32f);
            halfExtents.y = Mathf.Clamp(halfExtents.y, 3f, 32f);
            var site = new RuinSite
            {
                Position = position,
                HalfExtents = halfExtents,
                Born = Time.timeSinceLevelLoad - Mathf.Max(0f, ageSeconds)
            };
            ruins.Add(site);
            if (genericDebris) debrisPool.Place(position, halfExtents, collapseBurst && ageSeconds < 2f);
            if (collapseBurst && ageSeconds < 2f) collapsePool.Emit(position, halfExtents);
            nextSelection = 0f;
        }

        internal GameObject AttachFacade(
            GlobalPosition position, List<RuinDebrisPool.FacadePiece> pieces, bool nativeRubble = false) =>
            debrisPool.AttachShell(position, pieces, nativeRubble);

        internal void Poke(Vector3 point, float power)
        {
            if (GameManager.IsHeadless) return;
            if (BuildingCarver.Instance != null && BuildingCarver.Instance.Poke(point, power))
            {
                collapsePool.EmitImpact(point.ToGlobalPosition(), Vector3.up, 6f);
                return;
            }
            if (!debrisPool.Nudge(point, power)) return;
            if (power >= HitEscalation.MinBlastPower)
                collapsePool.EmitImpact(point.ToGlobalPosition(), Vector3.up, 6f);
        }

        private void Update()
        {
            float now = Time.timeSinceLevelLoad;
            collapsePool.Update(now);
            debrisPool.Tick(now);
            if (now < nextSelection && now < nextVisualTick) return;
            if (ruins.Count == 0) return;

            CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameraState != null && cameraState.mainCamera != null ? cameraState.mainCamera : Camera.main;
            if (camera == null) return;
            Vector3 camPos = camera.transform.position;
            if (now >= nextSelection)
            {
                nextSelection = now + 0.5f;
                SelectVisuals(camPos);
                debrisPool.ApplyAttention(camPos);
            }
            if (now < nextVisualTick) return;
            nextVisualTick = now + 0.25f;

            Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null
                ? NetworkSceneSingleton<LevelInfo>.i.GetWind()
                : Vector3.zero;
            float hotSeconds = Settings.HotRuinSeconds;
            for (int i = 0; i < ruins.Count; i++)
            {
                RuinSite site = ruins[i];
                if (site.Smoke == null) continue;
                float age = Mathf.Max(0f, now - site.Born);
                float distanceSq = (camPos - site.Position.ToLocalPosition()).sqrMagnitude;
                float distanceScale = distanceSq < 1200f * 1200f
                    ? 1f : distanceSq < 3000f * 3000f ? 0.68f : 0.46f;
                float ageScale;
                if (age < hotSeconds)
                    ageScale = Mathf.Lerp(1f, 0.52f, Mathf.Clamp01(age / Mathf.Max(hotSeconds, 1f)));
                else
                    ageScale = 0.25f + Mathf.PerlinNoise(
                        site.Position.x * 0.007f + site.Position.z * 0.011f,
                        now * 0.018f) * 0.16f;
                site.Smoke.ExternalIntensity = ageScale * distanceScale;
                site.Smoke.SetPosition(site.Position);
                site.Smoke.SetPhase(age, 1f, wind);
            }
        }

        private void SelectVisuals(Vector3 cameraPosition)
        {
            for (int i = 0; i < ruins.Count; i++) ruins[i].Desired = false;
            int budget = Mathf.Min(Settings.MaximumRuinSmokeVisuals, ruins.Count);
            float maximumDistanceSq = 6000f * 6000f;
            for (int slot = 0; slot < budget; slot++)
            {
                int best = -1;
                float bestDistance = maximumDistanceSq;
                for (int i = 0; i < ruins.Count; i++)
                {
                    RuinSite site = ruins[i];
                    if (site.Desired) continue;
                    float distance = (cameraPosition - site.Position.ToLocalPosition()).sqrMagnitude;
                    if (distance >= bestDistance) continue;
                    bestDistance = distance;
                    best = i;
                }
                if (best < 0) break;
                ruins[best].Desired = true;
            }

            int acquireBudget = 2;
            for (int i = 0; i < ruins.Count; i++)
            {
                RuinSite site = ruins[i];
                if (!site.Desired && site.Smoke != null)
                {
                    smokePool.Release(site.Smoke);
                    site.Smoke = null;
                }
                else if (site.Desired && site.Smoke == null && !GameManager.IsHeadless && acquireBudget > 0)
                {
                    site.Smoke = smokePool.Acquire(
                        site.Position, site.HalfExtents,
                        FuelDepotSmokePool.SmokeProfile.Ruin);
                    if (site.Smoke != null) acquireBudget--;
                }
            }
        }

        private void Clear()
        {
            for (int i = 0; i < ruins.Count; i++) smokePool.Release(ruins[i].Smoke);
            ruins.Clear();
            smokePool.Clear();
            collapsePool.Clear();
            debrisPool.Clear();
            nextSelection = nextVisualTick = 0f;
        }
    }
}
