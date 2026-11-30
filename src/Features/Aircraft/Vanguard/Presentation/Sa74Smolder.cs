using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    [DefaultExecutionOrder(1900)]
    internal sealed class Sa74Smolder : MonoBehaviour, ISceneService
    {
        private struct Candidate
        {
            internal Vector3 Position;
            internal float Start, Scale;
            internal uint Seed;
        }

        private sealed class BurnSystem
        {
            internal ParticleSystem System;
            internal float BaseRate;
        }

        private sealed class BurnRig
        {
            internal GameObject Root;
            internal readonly List<BurnSystem> Systems = new List<BurnSystem>();
            internal int SiteIndex = -1;
            internal bool NeedsPrewarm;
        }

        // Flame columns only: ground embers and thin smoke are Sa74GroundFx's job.
        private const int Rigs = 12;

        private sealed class Ground
        {
            internal Material Material;
            internal string Property;
            internal Texture Original;
            internal RenderTexture Burned;
            internal bool Cover;
        }

        private static readonly string[] GroundMaps = { "_macro_basecolor", "_macro_ao", "_splat_fields", "_splat_grass", "_splat_lush" };

        private readonly Candidate[] candidates = new Candidate[Sa74Firestorm.CandidateSites];
        private readonly List<BurnRig> pool = new List<BurnRig>(Rigs);
        private readonly List<int> selected = new List<int>(Sa74Firestorm.CandidateSites);
        private readonly List<Ground> grounds = new List<Ground>();

        private Sa74Fallout.Site site;
        private GameObject root;
        private Material charMaterial;
        private GameObject burnTemplate;
        private readonly HashSet<string> burnFlamePaths = new HashSet<string>(StringComparer.Ordinal);
        private bool templatesSearched, flamesOut;
        private int count;
        private int charStep = -1;
        private float lastCharReach = -1f;
        private float lastAge = float.NaN;
        private float nextSelect, nextTick;
        private Vector3 eye;
        private Comparison<int> byDistance;


        public void ResetForScene() => Clear();

        private void LateUpdate()
        {
            if (Application.isBatchMode || Datum.origin == null) return;
            Sa74Fallout.Site newest = Sa74Fallout.Sites.Count > 0 ? Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1] : null;
            if (!ReferenceEquals(newest, site)) { Clear(); site = newest; }
            if (site == null) return;
            float age = Mathf.Max(0f, Time.time - site.Started);
            if (age < Sa74Burn.StartSeconds || (root == null && !Build())) return;
            root.transform.position = site.Position.ToLocalPosition();
            Char(age);
            TickBurns(age);
        }

        private bool Build()
        {
            ResolveTemplates();
            foreach (BurnRig rig in pool) if (rig.Root != null) Destroy(rig.Root);
            pool.Clear(); selected.Clear();
            root = new GameObject("SA-74N burned land / " + site.Id);
            root.transform.SetParent(Datum.origin, false);
            root.transform.position = site.Position.ToLocalPosition();
            Vector3 centre = site.Position.ToLocalPosition();
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings map = level != null ? level.LoadedMapSettings : null;
            Vector2 span = map != null ? map.MapSize : Core.Game.TheaterFrame.Resolve();
            float reach = Sa74Burn.EffectiveRadius(Sa74Firestorm.Reach(span.x, span.y), Sa74Fallout.ShockRadius, site.GroundClearance);
            count = 0;
            if (reach <= 1f) return true;
            if (Physics.Raycast(centre + Vector3.up * 20000f, Vector3.down, out RaycastHit gz, 45000f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) && gz.point.y > Datum.LocalSeaY + 1f)
            {
                candidates[count++] = new Candidate
                {
                    Position = Datum.origin.InverseTransformPoint(gz.point),
                    Scale = 4f,
                    Start = Sa74BlastShape.ArrivalSeconds(site.GroundClearance) + 1f,
                    Seed = unchecked(site.Id * 7919u + 5741u)
                };
            }
            float minR = Mathf.Min(Sa74Fallout.CraterRadius * .6f, reach * .15f), maxR = reach * .92f;
            for (int i = 1; i < Sa74Firestorm.CandidateSites && maxR > minR; i++)
            {
                uint seed = unchecked(site.Id * 7919u + (uint)i * 104729u + 5741u);
                float distance = minR + Sa74Firestorm.Hash(seed) * (maxR - minR);
                float angle = i * 2.39996323f + Sa74Firestorm.Hash(seed + 7u);
                Vector3 above = centre + new Vector3(Mathf.Cos(angle) * distance, 20000f, Mathf.Sin(angle) * distance);

                if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 45000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                    hit.point.y <= Datum.LocalSeaY + 1f) continue;
                candidates[count++] = new Candidate
                {
                    Position = Datum.origin.InverseTransformPoint(hit.point),
                    Scale = Sa74Firestorm.Scale(distance, reach),
                    Start = Sa74BlastShape.ArrivalSeconds(distance) + Sa74Firestorm.IgnitionDelay(seed, distance, reach),
                    Seed = seed
                };
            }
            return true;
        }

        private void Char(float age)
        {
            if (count == 0) return;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings map = level != null ? level.LoadedMapSettings : null;
            Vector2 span = map != null ? map.MapSize : Core.Game.TheaterFrame.Resolve();
            if (span.x <= 0f || span.y <= 0f) return;
            float maxReach = Sa74Burn.Reach(span.x, span.y);
            float reach = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.FrontRadius(age), site.GroundClearance);
            float strength = Sa74Burn.Strength(age);
            int step = Sa74Burn.Step(age);
            if (reach <= 1f || (step == charStep && Mathf.Abs(reach - lastCharReach) < 500f)) return;
            Shader shader = Sa74Mushroom.BlastShader();
            if (shader == null || shader.passCount < 3) return;
            if (charMaterial == null) charMaterial = new Material(shader) { name = "SA-74N terrain char" };
            if (grounds.Count == 0)
                foreach (MeshRenderer renderer in FindObjectsOfType<MeshRenderer>())
                {
                    Material material = renderer.sharedMaterial;
                    if (material == null || !material.HasProperty("_macro_basecolor") || grounds.Exists(ground => ground.Material == material)) continue;

                    if (level != null && level.ocean != null && renderer.transform.IsChildOf(level.ocean.transform)) continue;
                    if (grounds.Count >= 20) break;
                    foreach (string property in GroundMaps)
                    {
                        Texture original = material.HasProperty(property) ? material.GetTexture(property) : null;
                        if (original == null || original is RenderTexture || original.width < 16) continue;
                        bool cover = property != "_macro_basecolor" && property != "_macro_ao";

                        int limit = cover || property == "_macro_ao" ? 2048 : 4096;
                        var burned = new RenderTexture(Mathf.Min(limit, original.width), Mathf.Min(limit, original.height), 0, RenderTextureFormat.ARGB32,
                            cover || property == "_macro_ao" ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
                        {
                            name = "SA-74N burned " + original.name, useMipMap = true, autoGenerateMips = true,
                            wrapMode = original.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = Mathf.Max(original.anisoLevel, 4)
                        };
                        if (!burned.Create()) { Destroy(burned); continue; }
                        grounds.Add(new Ground { Material = material, Property = property, Original = original, Burned = burned, Cover = cover });
                    }
                }
            if (grounds.Count == 0) return;
            charStep = step;
            lastCharReach = reach;
            GlobalPosition at = site.Position;
            foreach (Ground ground in grounds)
            {
                charMaterial.SetTexture("_Sa74Macro", ground.Original);
                charMaterial.SetFloat("_Sa74CharMode", ground.Cover ? 1f : 0f);
                charMaterial.SetVector("_Sa74Char", new Vector4(at.x / span.x + .5f, at.z / span.y + .5f, reach / span.x, strength));
                charMaterial.SetVector("_Sa74CharSize", new Vector4(1f / ground.Burned.width, 1f / ground.Burned.height, span.y / span.x, 0f));
                var commands = new CommandBuffer { name = "SA-74N terrain char" };
                commands.SetRenderTarget(ground.Burned);
                commands.SetViewport(new Rect(0f, 0f, ground.Burned.width, ground.Burned.height));
                commands.DrawProcedural(Matrix4x4.identity, charMaterial, 2, MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(commands);
                commands.Release();
                ground.Material.SetTexture(ground.Property, ground.Burned);
            }
        }

        private void TickBurns(float age)
        {
            if (count == 0 || burnTemplate == null) return;
            float fade = Sa74Firestorm.FlameFade(age);
            if (fade <= 0f)
            {
                if (!flamesOut) foreach (BurnRig rig in pool) ReleaseRig(rig);
                flamesOut = true;
                return;
            }
            flamesOut = false;
            bool ageJumped = !float.IsNaN(lastAge) && Mathf.Abs(age - lastAge) > 5f;
            lastAge = age;
            float now = Time.unscaledTime;
            if (ageJumped || now >= nextSelect)
            {
                nextSelect = now + .5f;
                SelectSites(age);
            }
            bool updateRates = ageJumped || now >= nextTick;
            if (updateRates) nextTick = now + .25f;
            foreach (BurnRig rig in pool)
            {
                if (rig.SiteIndex < 0) continue;
                bool prewarm = rig.NeedsPrewarm || ageJumped;
                if (!updateRates && !prewarm) continue;
                float flameMul = Sa74Firestorm.Growth(age, candidates[rig.SiteIndex].Start) * fade * FxBus.Scales.Particles;
                foreach (BurnSystem s in rig.Systems)
                {
                    if (s.System == null) continue;
                    var emission = s.System.emission;
                    emission.rateOverTimeMultiplier = s.BaseRate * flameMul;
                    if (prewarm)
                    {
                        s.System.Simulate(6f, true, true, false);
                        s.System.Play(true);
                    }
                    else if (!s.System.isPlaying) s.System.Play(true);
                }
                rig.NeedsPrewarm = false;
            }
        }

        private void SelectSites(float age)
        {
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameras != null ? cameras.mainCamera : null;
            if (camera == null) camera = Camera.main;
            eye = camera != null ? camera.transform.position : Vector3.zero;
            float rangeSq = Sa74Firestorm.ActiveRange * Sa74Firestorm.ActiveRange;
            selected.Clear();
            for (int i = 0; i < count; i++)
            {
                if (Sa74Firestorm.Growth(age, candidates[i].Start) <= .001f) continue;
                if (camera != null && (Datum.origin.TransformPoint(candidates[i].Position) - eye).sqrMagnitude > rangeSq) continue;
                selected.Add(i);
            }
            if (camera != null && selected.Count > Rigs)
                selected.Sort(byDistance ?? (byDistance = ByDistance));
            if (selected.Count > Rigs)
                selected.RemoveRange(Rigs, selected.Count - Rigs);

            foreach (BurnRig rig in pool)
                if (rig.SiteIndex >= 0 && !selected.Contains(rig.SiteIndex)) ReleaseRig(rig);
            foreach (int idx in selected)
            {
                if (Assigned(idx)) continue;
                BurnRig rig = AcquireRig();
                if (rig == null) break;
                rig.SiteIndex = idx;
                rig.NeedsPrewarm = true;
                Candidate c = candidates[idx];
                rig.Root.transform.SetPositionAndRotation(Datum.origin.TransformPoint(c.Position), Quaternion.Euler(0f, Sa74Firestorm.Hash(c.Seed + 19u) * 360f, 0f));
                rig.Root.transform.localScale = Vector3.one * (2.5f + 1.5f * c.Scale);
                rig.Root.SetActive(true);
            }
        }

        private int ByDistance(int a, int b) =>
            (Datum.origin.TransformPoint(candidates[a].Position) - eye).sqrMagnitude.CompareTo(
                (Datum.origin.TransformPoint(candidates[b].Position) - eye).sqrMagnitude);

        private bool Assigned(int index)
        {
            foreach (BurnRig rig in pool) if (rig.SiteIndex == index) return true;
            return false;
        }

        private BurnRig AcquireRig()
        {
            foreach (BurnRig existing in pool)
                if (existing.SiteIndex < 0) return existing;
            if (pool.Count >= Rigs) return null;
            BurnRig created = CreateRig();
            if (created != null) pool.Add(created);
            return created;
        }

        private static void ReleaseRig(BurnRig rig)
        {
            rig.SiteIndex = -1;
            rig.NeedsPrewarm = false;
            foreach (BurnSystem s in rig.Systems)
                if (s.System != null) s.System.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (rig.Root != null) rig.Root.SetActive(false);
        }

        private BurnRig CreateRig()
        {
            var rigRoot = new GameObject("SA-74N vanilla burn");
            rigRoot.SetActive(false);
            rigRoot.transform.SetParent(root.transform, false);
            var rig = new BurnRig { Root = rigRoot };
            if (burnTemplate != null)
                StripAndCollect(Instantiate(burnTemplate, rigRoot.transform, false), burnFlamePaths, rig.Systems);
            if (rig.Systems.Count == 0) { Destroy(rigRoot); return null; }
            return rig;
        }

        private static void StripAndCollect(GameObject clone, HashSet<string> flamePaths, List<BurnSystem> collected)
        {
            foreach (AudioSource audio in clone.GetComponentsInChildren<AudioSource>(true))
            {
                audio.Stop(); audio.enabled = false; Destroy(audio);
            }
            foreach (Light light in clone.GetComponentsInChildren<Light>(true))
            {
                light.enabled = false;
                if (light.TryGetComponent(out UniversalAdditionalLightData urp)) DestroyImmediate(urp);
                Destroy(light);
            }
            foreach (Collider collider in clone.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false; Destroy(collider);
            }
            foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true))
            {
                rb.detectCollisions = false; rb.isKinematic = true; Destroy(rb);
            }
            foreach (Renderer renderer in clone.GetComponentsInChildren<Renderer>(true))
                if (!(renderer is ParticleSystemRenderer)) { renderer.enabled = false; Destroy(renderer); }
            foreach (MonoBehaviour behaviour in clone.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null) Destroy(behaviour);

            foreach (ParticleSystem system in clone.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (flamePaths == null || !flamePaths.Contains(GetPath(clone.transform, system.transform)))
                {
                    var em = system.emission; em.enabled = false;
                    system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    if (system.TryGetComponent<ParticleSystemRenderer>(out var r)) { r.enabled = false; Destroy(r); }
                    Destroy(system);
                    continue;
                }
                var main = system.main;
                main.playOnAwake = false; main.loop = true; main.stopAction = ParticleSystemStopAction.None;
                main.simulationSpace = ParticleSystemSimulationSpace.Custom; main.customSimulationSpace = Datum.origin;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.maxParticles = Mathf.Min(main.maxParticles, 32);
                var emission = system.emission; emission.enabled = true;
                collected.Add(new BurnSystem { System = system, BaseRate = emission.rateOverTimeMultiplier });
                system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void ResolveTemplates()
        {
            if (templatesSearched) return;
            templatesSearched = true;
            burnFlamePaths.Clear();
            ResolveBurnTemplate();
        }
        private void ResolveBurnTemplate()
        {
            int bestScore = int.MinValue;
            ParticleSystem bestFlame = null;
            foreach (DamageParticles fx in Resources.FindObjectsOfTypeAll<DamageParticles>())
            {
                if (fx == null) continue;
                foreach (ParticleSystem system in fx.GetComponentsInChildren<ParticleSystem>(true))
                {
                    string desc = (fx.name + "/" + DescribeLayer(fx.transform, system)).ToLowerInvariant();
                    if (!desc.Contains("fire") && !desc.Contains("flame")) continue;
                    int score = ScoreFlameSystem(desc);
                    if (score > bestScore) { bestScore = score; burnTemplate = fx.gameObject; bestFlame = system; }
                }
            }
            if (burnTemplate == null)
            {
                Encyclopedia e = GameAccess.EncyclopediaOrNull;
                if (e != null && e.aircraft != null)
                    foreach (AircraftDefinition ac in e.aircraft)
                    {
                        if (ac == null || ac.unitPrefab == null) continue;
                        foreach (FuelTank tank in ac.unitPrefab.GetComponentsInChildren<FuelTank>(true))
                        {
                            GameObject fireFx = tank.fireEffect;
                            if (fireFx == null) continue;
                            foreach (ParticleSystem system in fireFx.GetComponentsInChildren<ParticleSystem>(true))
                            {
                                string desc = (fireFx.name + "/" + DescribeLayer(fireFx.transform, system)).ToLowerInvariant();
                                if (!desc.Contains("fire") && !desc.Contains("flame")) continue;
                                int score = ScoreFlameSystem(desc);
                                if (score > bestScore) { bestScore = score; burnTemplate = fireFx; bestFlame = system; }
                            }
                        }
                    }
            }
            if (burnTemplate == null || bestFlame == null) { burnTemplate = null; return; }
            foreach (ParticleSystem system in burnTemplate.GetComponentsInChildren<ParticleSystem>(true))
            {
                string desc = (burnTemplate.name + "/" + DescribeLayer(burnTemplate.transform, system)).ToLowerInvariant();
                if ((desc.Contains("fire") || desc.Contains("flame")) && !IsTransientExplosion(desc))
                    burnFlamePaths.Add(GetPath(burnTemplate.transform, system.transform));
            }
            if (burnFlamePaths.Count == 0) burnFlamePaths.Add(GetPath(burnTemplate.transform, bestFlame.transform));
        }

        private static int ScoreFlameSystem(string desc)
        {
            int score = desc.Contains("flame") ? 60 : 40;
            if (desc.Contains("damage") || desc.Contains("burn")) score += 25;
            if (desc.Contains("engine")) score += 8;
            if (IsTransientExplosion(desc) || desc.Contains("explosion") || desc.Contains("impact") || desc.Contains("muzzle"))
                score -= 80;
            return score;
        }

        private static string DescribeLayer(Transform root, ParticleSystem system)
        {
            ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
            string material = renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial.name : string.Empty;
            return (GetPath(root, system.transform) + "/" + material).ToLowerInvariant();
        }

        private static bool IsTransientExplosion(string desc) =>
            desc.Contains("fireball") || desc.Contains("flash") || desc.Contains("spark") ||
            desc.Contains("debris") || desc.Contains("fragment") || desc.Contains("shrapnel");

        private static string GetPath(Transform root, Transform target)
        {
            if (target == root) return string.Empty;
            var names = new List<string>(8);
            Transform current = target;
            while (current != null && current != root) { names.Add(current.name); current = current.parent; }
            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        private void Clear()
        {
            foreach (BurnRig rig in pool) if (rig.Root != null) Destroy(rig.Root);
            pool.Clear(); selected.Clear();
            if (root != null) Destroy(root);
            if (charMaterial != null) Destroy(charMaterial);
            foreach (Ground ground in grounds)
            {
                if (ground.Material != null) ground.Material.SetTexture(ground.Property, ground.Original);
                if (ground.Burned != null) { ground.Burned.Release(); Destroy(ground.Burned); }
            }
            grounds.Clear(); charStep = -1; lastCharReach = -1f; lastAge = float.NaN;
            nextSelect = nextTick = 0f; flamesOut = false;
            root = null; charMaterial = null; site = null;
            burnTemplate = null; templatesSearched = false;
            burnFlamePaths.Clear();
            count = 0;
        }

        private void OnDestroy() => Clear();
    }
}
