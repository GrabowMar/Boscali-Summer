using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class LaunchPadArt : MonoBehaviour, IDamageable
    {
        internal const string PadPrefix = SupportNaming.Prefix + "LaunchBay:";
        internal const float DeckHeight = 0.6f;
        internal static readonly Vector3 DeckOffset = new Vector3(0f, 0f, 14f);

        private const string ModelName = "BoscaliLaunchPad";
        private const int Concrete = 0, Steel = 1, Paint = 2, Amber = 3;
        private static readonly Vector3 DeckSize = new Vector3(12f, DeckHeight, 12f);
        private static readonly Vector3 DeckCenter = Vector3.up * (DeckHeight * 0.5f);

        private Building building;
        private UnitPart part;
        private BoxCollider deck;
        private Mesh mesh;
        private MeshRenderer model;
        private Material[] materials;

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

        private void Build(Building donor)
        {
            building = donor;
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

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return;
            materials = new[]
            {
                Material(shader, "Concrete", new Color(.46f, .47f, .45f)),
                Material(shader, "Steel", new Color(.16f, .19f, .2f)),
                Material(shader, "Paint", new Color(.8f, .81f, .76f)),
                Material(shader, "Amber", new Color(.89f, .53f, .1f))
            };
            mesh = BuildMesh();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            model = gameObject.AddComponent<MeshRenderer>();
            model.sharedMaterials = materials;
        }

        private static Material Material(Shader shader, string name, Color color) =>
            new Material(shader) { name = "LaunchPad" + name, color = color };

        private static Mesh BuildMesh()
        {
            var kit = new SatelliteModels.Kit();
            kit.Box(Concrete, DeckCenter, DeckSize);
            kit.Box(Steel, new Vector3(0f, DeckHeight + .015f, 0f), new Vector3(4.5f, .03f, 4.5f));
            kit.Box(Concrete, new Vector3(0f, .14f, -7.5f), new Vector3(3.2f, .28f, 3f));
            for (int i = 0; i < 8; i++)
                Beam(kit, Paint, DeckMark(i), DeckMark(i + 1), .14f, .035f);
            for (int i = -4; i <= 4; i++)
                kit.Box(Amber, new Vector3(i, DeckHeight + .018f, 5.55f),
                    new Vector3(.43f, .036f, .22f), Quaternion.AngleAxis(30f, Vector3.up));

            kit.Box(Concrete, new Vector3(-4.65f, .8f, 2f), new Vector3(2.45f, .4f, 2.45f));
            Vector3[] corners =
            {
                new Vector3(-5.65f, 0f, 1f), new Vector3(-3.65f, 0f, 1f),
                new Vector3(-3.65f, 0f, 3f), new Vector3(-5.65f, 0f, 3f)
            };
            foreach (Vector3 corner in corners)
                kit.Box(Steel, corner + Vector3.up * 9f, new Vector3(.22f, 16f, .22f));
            for (int level = 0; level <= 4; level++)
            {
                Vector3 floor = Vector3.up * (1f + level * 4f);
                for (int i = 0; i < corners.Length; i++)
                {
                    Vector3 a = corners[i] + floor, b = corners[(i + 1) % corners.Length] + floor;
                    Beam(kit, Steel, a, b, .16f, .16f);
                    if (level < 4) Beam(kit, Steel, level % 2 == 0 ? a : b,
                        (level % 2 == 0 ? b : a) + Vector3.up * 4f, .12f, .12f);
                }
            }
            foreach (float height in new[] { 5.5f, 13.5f })
            {
                kit.Box(Steel, new Vector3(-3.8f, height, 2f), new Vector3(3.7f, .18f, 1.4f));
                kit.Box(Amber, new Vector3(-2.02f, height + .25f, 2f), new Vector3(.16f, .5f, 1.4f));
            }
            kit.Box(Paint, new Vector3(-4.65f, 17.45f, 2f), new Vector3(2.55f, .9f, 2.55f));
            kit.Box(Amber, new Vector3(-4.65f, 18f, 2f), new Vector3(.3f, .26f, .3f));
            return kit.Build(ModelName);
        }

        private static Vector3 DeckMark(int point)
        {
            float angle = point * Mathf.PI / 4f;
            return new Vector3(3.4f * Mathf.Cos(angle), DeckHeight + .0175f, 3.4f * Mathf.Sin(angle));
        }

        private static void Beam(SatelliteModels.Kit kit, int finish, Vector3 a, Vector3 b, float width, float height)
        {
            Vector3 delta = b - a;
            kit.Box(finish, (a + b) * .5f, new Vector3(width, height, delta.magnitude),
                Quaternion.FromToRotation(Vector3.forward, delta));
        }

        private void Hide(Unit _)
        {
            if (deck != null) deck.enabled = false;
            if (model != null) model.enabled = false;
        }

        private void OnDestroy()
        {
            if (building != null) building.onDisableUnit -= Hide;
            if (mesh != null) Destroy(mesh);
            if (materials != null)
                foreach (Material material in materials)
                    if (material != null) Destroy(material);
        }

        // The native damage system looks up IDamageable on the exact object that owns the collider.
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
