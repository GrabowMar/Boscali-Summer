using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// What the parts of life aboard the company's ship share: her machinery, the things one can use, and what the pilot carries about.
// It sits on her rooms, the prefab Aboard of the map's bundle.
internal sealed class ClauseNineRooms : MonoBehaviour
{
    internal const float Reach = 2.3f, PageSeconds = 16f;
    private const float LineSeconds = 2.6f;
    private const byte Moulded = 20;    // the fourth byte of her paint says which surface it is: this one is smooth plastic (cn_look.py)

    // Words that stand in the place of a prompt for a while: a line, or a page to read.
    internal sealed class Slip
    {
        private string words;
        private float until;

        internal bool Shown => Time.time < until;
        internal bool Page => Shown && words.IndexOf('\n') >= 0;
        internal string Or(string prompt) => Shown ? words : prompt;
        internal void Clear() => until = 0f;

        internal void Say(string text)
        {
            words = text;
            until = Time.time + (text.IndexOf('\n') >= 0 ? PageSeconds : LineSeconds);
        }
    }

    internal readonly ClauseNinePlant Plant = new ClauseNinePlant();
    internal readonly System.Random Dice = new System.Random();
    internal ClauseNineAboard Aboard;
    internal Ship Ship;
    internal ClauseNineView View;
    internal ClauseNineSound Sound;
    internal ClauseNineLight Light;
    internal ClauseNineFittings Fittings;
    internal ClauseNineMachines Machines;
    internal ClauseNineScreens Screens;
    internal float Shops, Kitchen;      // kW at work there
    internal int Fish, Tomatoes;        // in the pilot's pockets
    private readonly List<OnFootThing> things = new List<OnFootThing>();
    private readonly List<Mesh> shapes = new List<Mesh>();
    private Material paint;

    internal static float Hour => LevelInfo.i != null ? LevelInfo.i.timeOfDay : 12f;
    internal static bool Night => Hour is < 5.5f or > 18.5f;

    // A place of her drawings, x aft from the stem, y to starboard, z up from the keel, in the scene and back.
    internal Vector3 World(float x, float y, float z) => transform.TransformPoint(new Vector3(y, z - 13.166f, 103f - x));

    internal Vector3 Drawn(Vector3 world)
    {
        Vector3 at = transform.InverseTransformPoint(world);
        return new Vector3(103f - at.z, at.x, at.y + 13.166f);
    }

    // Null, and one line in the log, for a bundle that is older than this code.
    internal Transform Place(string name)
    {
        Transform at = transform.Find("use/" + name);
        if (at == null) ModLog.WarnOnce("ClauseNineRooms." + name, "the map's bundle has no place called " + name);
        return at;
    }

    // A place of our own beside those of the bundle.
    internal Transform Place(string name, float x, float y, float z)
    {
        Transform at = new GameObject(name).transform;
        at.SetParent(transform, false);
        at.position = World(x, y, z);
        return at;
    }

    // A small thing that is not in the bundle, such as a ball: painted with her own paint, so that it lies in the same light as what stands round it.
    internal Transform Loose(string name, PrimitiveType shape, Vector3 size, Color32 colour)
    {
        if (paint == null)
            foreach (Renderer look in transform.Find("rooms").GetComponentsInChildren<Renderer>(true))
                foreach (Material one in look.sharedMaterials)
                    if (one != null && one.name.StartsWith("cn9-tiles")) paint = one;
        GameObject thing = GameObject.CreatePrimitive(shape);
        thing.name = name;
        Collider solid = thing.GetComponent<Collider>();
        solid.enabled = false;
        Destroy(solid);
        thing.transform.SetParent(transform, false);
        thing.transform.localScale = size;
        Mesh mesh = thing.GetComponent<MeshFilter>().mesh;      // a copy of its own
        var colours = new Color32[mesh.vertexCount];
        for (int i = 0; i < colours.Length; i++) colours[i] = new Color32(colour.r, colour.g, colour.b, Moulded);
        mesh.colors32 = colours;
        shapes.Add(mesh);
        if (paint != null) thing.GetComponent<MeshRenderer>().sharedMaterial = paint;
        return thing.transform;
    }

    internal void Offer(string name, Func<string> label, Action use, Func<string> detail = null)
    {
        Transform at = Place(name);
        if (at != null) Offer(at, label, use, detail);
    }

    internal OnFootThing Offer(Transform at, Func<string> label, Action use, Func<string> detail = null, float reach = Reach)
    {
        var thing = new OnFootThing(at, reach, label, use, detail);
        things.Add(thing);
        OnFootState.Things.Add(thing);
        return thing;
    }

    internal void Withdraw(OnFootThing thing)
    {
        things.Remove(thing);
        OnFootState.Things.Remove(thing);
    }

    // As Offer, where use answers with what is to be read then: a line that says why nothing came of it, a page, or null. The next press puts a page away.
    internal void Work(string name, Func<string> label, Func<string> use, Func<string> detail = null, string clip = "clause-switch")
    {
        Transform at = Place(name);
        if (at == null) return;
        var slip = new Slip();
        Offer(at, () => slip.Or(label()), () =>
        {
            if (slip.Page)
            {
                slip.Clear();
                return;
            }
            string said = use();
            bool no = said != null && said.IndexOf('\n') < 0;
            if (said != null) slip.Say(said);
            if (no || clip != null) Sound.Play(no ? "clause-beep" : clip, at.position, .7f);
        }, detail);
    }

    // Each press turns a page; after the last one, or a while, only the prompt is left.
    internal void Read(string name, string prompt, string[] pages, Action<int> turned = null)
    {
        int page = -1;
        var slip = new Slip();
        Offer(name, () => slip.Or(prompt), () =>
        {
            page = slip.Shown ? page + 1 : 0;
            if (page == pages.Length)
            {
                slip.Clear();
                return;
            }
            slip.Say(pages[page]);
            Sound.Play("clause-paper", Place(name).position, .6f);
            turned?.Invoke(page);
        });
    }

    private void OnDestroy()
    {
        foreach (OnFootThing thing in things) OnFootState.Things.Remove(thing);
        foreach (Mesh shape in shapes) Destroy(shape);
    }
}
