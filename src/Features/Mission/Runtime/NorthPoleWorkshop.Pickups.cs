using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// The two pickups, made from the yard's own presents and crates and told apart by shape and colour: health is a white present
// under a green plus, ammo an olive crate under three brass shells. Each glows and stands under a beam of its colour, to be
// found across the snow at night. Each is built once, hidden, and copied per drop: no lights, no colliders.
internal static partial class NorthPoleWorkshop
{
    internal const float PickupIconHeight = 3.2f;
    private static GameObject healthPickup, ammoPickup;

    // A fresh copy in the pocket: the child "Look" is what blinks, "Look/Icon" what bobs and turns.
    internal static GameObject PickupCopy(PickupKind kind)
    {
        if (root == null) return null;
        GameObject model = kind == PickupKind.Health ? healthPickup : ammoPickup;
        if (model == null)
        {
            model = BuildPickup(kind);
            if (kind == PickupKind.Health) healthPickup = model;
            else ammoPickup = model;
        }
        GameObject copy = Object.Instantiate(model, root, false);
        copy.SetActive(true);
        return copy;
    }

    private static GameObject BuildPickup(PickupKind kind)
    {
        bool health = kind == PickupKind.Health;
        var model = new GameObject("Pickup " + kind);
        model.SetActive(false);
        model.transform.SetParent(root, false);
        var look = new GameObject("Look");
        look.transform.SetParent(model.transform, false);
        var icon = new GameObject("Icon");
        icon.transform.SetParent(look.transform, false);
        icon.transform.localPosition = new Vector3(0f, PickupIconHeight, 0f);

        Material glow = health ? ChristmasArt.Glow("pickup-health", new Color(.2f, 2.2f, .45f))
            : ChristmasArt.Glow("pickup-ammo", new Color(2.4f, 1.3f, .2f));
        var box = new Batch();
        var top = new Batch();
        if (health)
        {
            Present(box, new Vector3(0f, .65f, 0f), 1.3f, 30f, 3);
            top.Box(Vector3.zero, new Vector3(.55f, 1.9f, .55f), glow);
            top.Box(Vector3.zero, new Vector3(1.9f, .55f, .55f), glow);
            top.Box(Vector3.zero, new Vector3(.55f, .55f, 1.9f), glow);
        }
        else
        {
            box.Box(new Vector3(0f, .55f, 0f), new Vector3(1.7f, 1.1f, 1.3f), Mats.Olive);
            box.Box(new Vector3(0f, .55f, 0f), new Vector3(1.74f, .24f, 1.34f), Mats.Hazard);
            Material tip = ChristmasArt.Glow("pickup-ammo-tip", new Color(1.1f, .4f, .15f));
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                var at = new Vector3(Mathf.Cos(a) * .48f, -.25f, Mathf.Sin(a) * .48f);
                top.Add(Shapes.Drum, at, new Vector3(.46f, .6f, .46f), glow);
                top.Add(Shapes.Cone, at + Vector3.up * .92f, new Vector3(.46f, .65f, .46f), tip);
            }
        }
        box.Build(look.transform);
        top.Build(icon.transform);

        var beam = new GameObject("Beam", typeof(MeshFilter), typeof(MeshRenderer));
        beam.transform.SetParent(look.transform, false);
        beam.transform.localPosition = new Vector3(0f, 1.3f, 0f);
        beam.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // the cone runs along +z: stand it up
        beam.transform.localScale = new Vector3(.45f, .45f, .5f);
        beam.GetComponent<MeshFilter>().sharedMesh = BeamMesh();
        MeshRenderer r = beam.GetComponent<MeshRenderer>();
        r.sharedMaterial = health ? ChristmasArt.Haze("pickup-beam-health", new Color(.25f, 1f, .4f, .14f))
            : ChristmasArt.Haze("pickup-beam-ammo", new Color(1f, .66f, .12f, .14f));
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return model;
    }
}
