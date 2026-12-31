using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// What is drawn for the eye that looks: of her inside only the places it can see (the bundle's table "see", ClauseNineSight), and no sea
// for a camera below her waterline, where the water's level would run through the engine room.
internal sealed class ClauseNineView : MonoBehaviour
{
    private const float Linger = 1.5f;  // seconds a place stays drawn after it was last to be seen, so that no step switches it off and on
    private const ulong All = ulong.MaxValue;
    private static ClauseNineView active;

    private readonly Dictionary<string, ulong> places = new Dictionary<string, ulong>();
    private readonly List<(Renderer Look, ulong Mask)> looks = new List<(Renderer, ulong)>();
    private readonly List<(GameObject Thing, ulong Mask)> groups = new List<(GameObject, ulong)>();
    private readonly float[] seenAt = new float[64];
    private readonly Concealed sea = new Concealed();
    private ClauseNineRooms rooms;
    private ClauseNineSight sight;
    private ulong drawn;

    internal ulong Seen { get; private set; } = All;
    internal Vector3 Eye { get; private set; }      // in her drawings: x aft from the stem, y to starboard, z up from the keel
    internal bool Aboard { get; private set; }      // inside her hull or her house, or on her decks

    internal void Fit(ClauseNineRooms owner, AssetBundle bundle)
    {
        rooms = owner;
        TextAsset see = bundle.LoadAsset<TextAsset>("see"), names = bundle.LoadAsset<TextAsset>("places");
        if (see == null || names == null) ModLog.WarnOnce("ClauseNineView", "the map's bundle is older than the code: all of her inside is drawn, always");
        else
        {
            sight = new ClauseNineSight(see.bytes);
            string[] lines = names.text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string[] order = lines[0].Split(' ');
            for (int i = 0; i < order.Length; i++) places[order[i]] = 1ul << i;
            for (int i = 1; i < lines.Length; i++)      // a piece that moves or a thing of the game's, and the places it can be seen in
            {
                string[] words = lines[i].Split(' ');
                ulong mask = 0;
                for (int k = 1; k < words.Length; k++) mask |= places[words[k]];
                places[words[0]] = mask;
            }
        }
        foreach (string kind in new[] { "rooms", "move", "spin" })
        {
            Transform all = transform.Find(kind);
            if (all == null) continue;
            foreach (Transform one in all)
                foreach (Renderer look in one.GetComponentsInChildren<Renderer>(true)) looks.Add((look, Mask(kind == "rooms" ? one.name : kind + "/" + one.name)));
        }
        foreach (Transform one in transform.Find("props")) groups.Add((one.gameObject, Mask(one.name)));
        Transform stock = transform.Find("stock");
        for (int i = 0; i < stock.childCount; i++) groups.Add((stock.GetChild(i).gameObject, Mask("stock/" + i)));
        drawn = All;
    }

    // Where one thing can be seen, or which places these are, with spaces between. Everywhere for a name the bundle does not know: better
    // drawn for nothing than missing.
    internal ulong Mask(string names)
    {
        ulong all = 0;
        foreach (string name in names.Split(' ')) all |= places.TryGetValue(name, out ulong mask) ? mask : All;
        return all;
    }

    internal bool Sees(ulong mask) => (Seen & mask) != 0;

    private void OnEnable()
    {
        active = this;
        RenderPipelineManager.beginCameraRendering += Begin;
    }

    private void OnDisable()
    {
        if (ReferenceEquals(active, this)) active = null;
        RenderPipelineManager.beginCameraRendering -= Begin;
        sea.Show();
    }

    private void LateUpdate()
    {
        Camera eye = Camera.main;
        if (eye == null || rooms == null) return;
        Eye = rooms.Drawn(eye.transform.position);
        Aboard = ClauseNineLayout.Aboard(Eye.x, Eye.y, Eye.z);
        if (sight == null) return;
        Seen = sight.From(Eye.x, Eye.y, Eye.z);
        float now = Time.unscaledTime;
        ulong draw = 0;
        for (int i = 0; i < seenAt.Length; i++)
        {
            if ((Seen >> i & 1) != 0) seenAt[i] = now;
            if (now - seenAt[i] < Linger) draw |= 1ul << i;
        }
        if (draw == drawn) return;
        ulong change = draw ^ drawn;
        drawn = draw;
        foreach ((Renderer look, ulong mask) in looks)
            if ((mask & change) != 0 && look != null) look.forceRenderingOff = (mask & draw) == 0;
        foreach ((GameObject thing, ulong mask) in groups)
            if ((mask & change) != 0 && thing != null && thing.activeSelf != ((mask & draw) != 0)) thing.SetActive(!thing.activeSelf);
    }

    // Is this place dry although it lies below the sea's level?
    internal static bool Dry(Vector3 world)
    {
        if (active == null || active.rooms == null) return false;
        Vector3 at = active.rooms.Drawn(world);
        return ClauseNineLayout.BelowDeck(at.x, at.y, at.z);
    }

    // For one camera, not per frame: another one may look at her from outside in the same frame.
    private void Begin(ScriptableRenderContext context, Camera view)
    {
        LevelInfo level = LevelInfo.i;
        if (level == null || !Dry(view.transform.position))
        {
            sea.Show();
            return;
        }
        if (level.ocean != null) sea.Hide(level.ocean.transform, null);
        if (level.waterPlane != null) sea.Hide(level.waterPlane.transform, null);
    }
}
