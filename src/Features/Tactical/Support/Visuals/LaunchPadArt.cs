using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class LaunchPadArt : MonoBehaviour, IDamageable
    {
        internal const string PadPrefix = SupportNaming.Prefix + "LaunchBay:";
        internal const float DeckHeight = 0.55f;
        internal static readonly Vector3 DeckOffset = new Vector3(0f, 0f, 14f);

        private const string ModelName = "BoscaliLaunchPad";
        private const int Concrete = 0, Steel = 1, Paint = 2, Amber = 3;
        private static readonly Vector3 DeckSize = new Vector3(16f, DeckHeight, 16f);
        private static readonly Vector3 DeckCenter = Vector3.up * (DeckHeight * 0.5f);

        private Building building;
        private UnitPart part;
        private BoxCollider deck;
        private Mesh fallbackMesh;
        private Renderer[] fallbackRenderers;
        private Material[] fallbackMaterials;
        private GameObject tierModel;
        private Light beacon;
        private int shownTier = 0, padSlot = -1;
        private float nextSync;
        private bool activeCountdown;

        internal static void Attach(Building building)
        {
            if (building == null || building.disabled ||
                building.NetworkUniqueName?.StartsWith(PadPrefix, StringComparison.Ordinal) != true ||
                building.transform.Find(ModelName) != null) return;
            var go = new GameObject(ModelName);
            go.transform.SetParent(building.transform, false);
            try
            {
                go.transform.SetPositionAndRotation(Ground(building), Quaternion.identity);
                go.AddComponent<LaunchPadArt>().Build(building);
            }
            catch
            {
                go.SetActive(false);
                Destroy(go);
                throw;
            }
        }

        private static Vector3 Ground(Building building)
        {
            Vector3 center = building.transform.position + DeckOffset;
            if (GroundPlacement.DryGround(center, out Vector3 ground)) return ground;
            SupportTargeting.TryMapPoint(center.ToGlobalPosition(), out ground);
            return ground;
        }

        private static int ParsePadSlot(string unique)
        {
            if (string.IsNullOrEmpty(unique)) return -1;
            string[] parts = unique.Split(':');
            // Format: BoscaliSummer:Support:LaunchBay:<owner>:<pad>:<serial>
            if (parts.Length >= 5 && int.TryParse(parts[4], out int slot)) return Mathf.Clamp(slot, 0, SpaceProgression.MaxPads - 1);
            return -1;
        }

        private void Build(Building donor)
        {
            building = donor;
            padSlot = ParsePadSlot(donor.NetworkUniqueName);
            part = donor.GetComponent<UnitPart>();
            if (part == null) part = donor.GetComponentInChildren<UnitPart>();
            if (part != null)
            {
                gameObject.layer = part.gameObject.layer;
                deck = gameObject.AddComponent<BoxCollider>();
                deck.center = DeckCenter;
                deck.size = DeckSize;
                Collider surface = part.GetComponent<Collider>();
                if (surface != null) deck.sharedMaterial = surface.sharedMaterial;
            }
            donor.onDisableUnit += Hide;
            if (GameManager.IsHeadless) return;

            var bGo = new GameObject("PadStatusBeacon");
            bGo.transform.SetParent(transform, false);
            bGo.transform.localPosition = new Vector3(-3.8f, 15.5f, 0.2f);
            beacon = bGo.AddComponent<Light>();
            beacon.type = LightType.Point;
            beacon.color = new Color(1f, 0.58f, 0.14f);
            beacon.range = 42f;
            beacon.intensity = 6f;
            beacon.enabled = false;

            ApplyTier(1);
        }

        private void Update()
        {
            if (GameManager.IsHeadless || building == null || building.disabled) return;
            if (activeCountdown && beacon != null)
            {
                float s = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6.5f);
                beacon.enabled = true;
                beacon.intensity = 3f + 8f * s;
            }
            else if (beacon != null && beacon.enabled) beacon.enabled = false;

            if (Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 0.5f;
            QuerySiteState(out int liveTier, out bool busy);
            activeCountdown = busy;
            if (liveTier > 0 && liveTier != shownTier) ApplyTier(liveTier);
        }

        private void QuerySiteState(out int tier, out bool countdownOrAscent)
        {
            tier = shownTier > 0 ? shownTier : 1;
            countdownOrAscent = false;
            if (building == null) return;
            if (GameAccess.IsServer() && SpaceService.Active != null && building.NetworkHQ != null &&
                SpaceService.Active.TryGetFleet(building.NetworkHQ, out SpaceFleet fleet) && padSlot >= 0)
            {
                tier = Mathf.Max(1, fleet.PadTier(padSlot));
                PadPhase ph = fleet.Pad(padSlot).Phase;
                countdownOrAscent = ph == PadPhase.Countdown || ph == PadPhase.Ascent;
                return;
            }
            SupportManager mgr = SupportManager.Active;
            if (mgr == null || !mgr.OpsMirror.Known || !mgr.OpsMirror.State.Active) return;
            Vector3 pos = transform.position;
            float bestSq = 2500f * 2500f;
            OpsStateData ops = mgr.OpsMirror.State;
            void Scan(System.Collections.Generic.List<OpsSiteRow> list, ref int bestTier, ref bool bestBusy)
            {
                for (int i = 0; list != null && i < list.Count; i++)
                {
                    OpsSiteRow r = list[i];
                    if (padSlot >= 0 && r.Slot == padSlot && ((r.X - pos.x) * (r.X - pos.x) + (r.Z - pos.z) * (r.Z - pos.z) < bestSq))
                    {
                        bestSq = (r.X - pos.x) * (r.X - pos.x) + (r.Z - pos.z) * (r.Z - pos.z);
                        bestTier = Mathf.Max(1, (int)r.Tier);
                        bestBusy = r.Phase == PadPhase.Countdown || r.Phase == PadPhase.Ascent;
                    }
                }
            }
            Scan(ops.Sites, ref tier, ref countdownOrAscent);
            Scan(ops.EnemySites, ref tier, ref countdownOrAscent);
        }

        private void ApplyTier(int tier)
        {
            tier = Mathf.Clamp(tier, 1, SpaceProgression.MaxPadTier);
            shownTier = tier;
            if (tierModel != null) { Destroy(tierModel); tierModel = null; }
            tierModel = SpaceModelArt.Spawn(SpaceModelArt.PadPrefab(tier), transform, "PadComplex_T" + tier, stripColliders: true);
            if (tierModel != null)
            {
                if (fallbackRenderers != null)
                    foreach (Renderer r in fallbackRenderers) if (r != null) r.enabled = false;
                if (beacon != null) beacon.transform.localPosition = new Vector3(-5.4f, tier == 3 ? 25f : tier == 2 ? 22f : 15f, 0.5f);
                return;
            }
            if (fallbackMesh == null) EnsureFallbackMesh();
            if (fallbackRenderers != null)
                foreach (Renderer r in fallbackRenderers) if (r != null) r.enabled = true;
        }

        private void EnsureFallbackMesh()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return;
            fallbackMaterials = new[]
            {
                new Material(shader) { name = "LaunchPadConcrete", color = new Color(.46f, .47f, .45f) },
                new Material(shader) { name = "LaunchPadSteel", color = new Color(.16f, .19f, .2f) },
                new Material(shader) { name = "LaunchPadPaint", color = new Color(.8f, .81f, .76f) },
                new Material(shader) { name = "LaunchPadAmber", color = new Color(.89f, .53f, .1f) }
            };
            var kit = new SatelliteModels.Kit();
            kit.Box(Concrete, DeckCenter, DeckSize);
            kit.Box(Steel, new Vector3(0f, DeckHeight + .015f, 0f), new Vector3(4.5f, .03f, 4.5f));
            fallbackMesh = kit.Build(ModelName);
            gameObject.AddComponent<MeshFilter>().sharedMesh = fallbackMesh;
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterials = fallbackMaterials;
            fallbackRenderers = new Renderer[] { mr };
        }

        private void Hide(Unit _)
        {
            if (deck != null) deck.enabled = false;
            if (beacon != null) beacon.enabled = false;
            if (tierModel != null) tierModel.SetActive(false);
            if (fallbackRenderers != null)
                foreach (Renderer r in fallbackRenderers) if (r != null) r.enabled = false;
        }

        private void OnDestroy()
        {
            if (building != null) building.onDisableUnit -= Hide;
            if (tierModel != null) Destroy(tierModel);
            if (fallbackMesh != null) Destroy(fallbackMesh);
            if (fallbackMaterials != null)
                foreach (Material material in fallbackMaterials)
                    if (material != null) Destroy(material);
        }

        public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer) =>
            part.TakeDamage(pierce, blast, affected, fire, impact, dealer);

        public void ApplyDamage(float pierce, float blast, float fire, float impact) => part.ApplyDamage(pierce, blast, fire, impact);
        public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) => part.TakeShockwave(origin, overpressure, blastPower);
        public void Detach(Vector3 velocity, Vector3 relativePos) => part.Detach(velocity, relativePos);
        public ArmorProperties GetArmorProperties() => part.GetArmorProperties();
        public Unit GetUnit() => building;
        public float GetMass() => part.GetMass();
        public Transform GetTransform() => part.GetTransform();
    }
}
