using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Cockpit.Runtime;

// Keep the game's transforms, textures, scrolling UVs and visibility. Only the final UI mesh
// is tinted, so settings changes and the nozzle fade never read our output as their next input.
internal sealed class NativeFlightMarks
{
    private readonly List<FlightMarkInk> effects = new List<FlightMarkInk>(12);
    private FlightHud owner;
    private HUDAppManager apps;
    private bool cockpit;
    private float lastEdge;
    private Color lastInk;

    public void Tick(FlightHud flight, HUDAppManager manager, bool inside)
    {
        if (!ReferenceEquals(flight, owner) || !ReferenceEquals(manager, apps) || cockpit != inside)
        {
            Release();
            if (inside && flight != null)
            {
                Add(flight.pitchCompass, true);
                Add(flight.compass);
                if (flight.compass != null)
                {
                    Transform pointer = flight.compass.transform.Find("compassPoint");
                    if (pointer != null) Add(pointer.GetComponent<Image>());
                }
                Add(flight.waterline);
                Add(flight.velocityVector);
            }
            if (manager != null && manager.apps != null)
                foreach (HUDApp app in manager.apps)
                    if (app is NozzleGauge nozzle && nozzle != null && nozzle.fadeImages != null)
                        foreach (Image image in nozzle.fadeImages) Add(image, tintOnly: true);
            owner = flight;
            apps = manager;
            cockpit = inside;
        }

        Color ink = VanillaHudStyle.Ink;
        float edge = VanillaHudStyle.Edge;
        if (ink == lastInk && edge == lastEdge) return;
        lastInk = ink;
        lastEdge = edge;
        foreach (FlightMarkInk effect in effects)
            if (effect != null) effect.Refresh(edge);
    }

    private void Add(Graphic image, bool ladder = false, bool tintOnly = false)
    {
        if (image == null) return;
        foreach (FlightMarkInk effect in effects)
            if (effect.gameObject == image.gameObject) return;
        FlightMarkInk mark = image.gameObject.AddComponent<FlightMarkInk>();
        effects.Add(mark);
        mark.Ladder = ladder;
        mark.TintOnly = tintOnly;
        lastEdge = -1f;
    }

    public void Release()
    {
        foreach (FlightMarkInk effect in effects)
        {
            if (effect == null) continue;
            // Destroy is deferred. Stop modifying this frame's mesh and material immediately.
            effect.enabled = false;
            UnityEngine.Object.Destroy(effect);
        }
        effects.Clear();
        owner = null;
        apps = null;
        cockpit = false;
    }
}

internal sealed class FlightMarkInk : Shadow, IMaterialModifier
{
    internal bool Ladder, TintOnly;
    private bool drawEdge;
    private UIVertex[] compassFace;

    internal void Refresh(float edge)
    {
        drawEdge = false;
        graphic.SetVerticesDirty();
        graphic.SetMaterialDirty();
    }

    public Material GetModifiedMaterial(Material source) => source;

    protected override void OnDisable()
    {
        base.OnDisable();
        if (graphic != null) graphic.SetMaterialDirty();
    }

    public override void ModifyMesh(VertexHelper vertices)
    {
        if (!IsActive()) return;
        // The small compass figures have very little coverage after the scrolling texture
        // is filtered. A second face in the same mesh strengthens the antialiased strokes.
        bool compass = graphic is RawImage && !Ladder && vertices.currentVertCount == 4;
        if (compass && compassFace == null) compassFace = new UIVertex[4];
        Color32 ink = VanillaHudStyle.Ink;
        UIVertex v = default;
        for (int i = 0; i < vertices.currentVertCount; i++)
        {
            vertices.PopulateUIVertex(ref v, i);
            ink.a = Ladder ? (byte)Mathf.Min(255, Mathf.RoundToInt(v.color.a * 1.65f)) : v.color.a;
            v.color = ink;
            vertices.SetUIVertex(v, i);
            if (compass) compassFace[i] = v;
        }
        if (drawEdge) base.ModifyMesh(vertices);
        if (compass) vertices.AddUIVertexQuad(compassFace);
    }
}
