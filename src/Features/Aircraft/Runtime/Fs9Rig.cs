using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Moves the FS-9B's joints from the table that ships with its model. A hinge turns about its own X axis and a slide runs
/// along its own Y axis, from the table's first value at drive 0 to its second at drive 1 (-1 to 1 for the steering surfaces).</summary>
internal sealed class Fs9Rig : MonoBehaviour
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Transform[] nodes;
    [SerializeField] private bool[] slides;
    [SerializeField] private int[] drive;
    [SerializeField] private float[] from, to;

    private Vector3[] restPosition;
    private Quaternion[] restRotation;
    private float[] shown;

    internal void Configure(string json, Dictionary<string, Transform> model)
    {
        var rows = new List<(Transform node, bool slide, int drive, float from, float to)>();
        foreach (JToken joint in (JArray)JObject.Parse(json)["joints"])
        {
            string name = (string)joint["name"], kind = (string)joint["kind"];
            int by = Fs9Domain.DriveFor((string)joint["param"], name);
            if (by < 0 || kind == "aim") continue; // the game's own legs, hoods and jacks
            if (!model.TryGetValue(name, out Transform node)) throw new InvalidOperationException("The FS-9B model has no joint " + name + ".");
            float at0 = (float)joint["at0"], at1 = (float)joint["at1"];
            rows.Add((node, kind == "slide", by, at0 == -at1 ? 0f : at0, at1));
        }
        nodes = rows.ConvertAll(r => r.node).ToArray();
        slides = rows.ConvertAll(r => r.slide).ToArray();
        drive = rows.ConvertAll(r => r.drive).ToArray();
        from = rows.ConvertAll(r => r.from).ToArray();
        to = rows.ConvertAll(r => r.to).ToArray();
    }

    private void Awake()
    {
        restPosition = Array.ConvertAll(nodes, n => n.localPosition);
        restRotation = Array.ConvertAll(nodes, n => n.localRotation);
        shown = new float[nodes.Length];
    }

    /// <summary>Poses every joint that has moved since the last call.</summary>
    internal void Apply(float[] drives)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            float value = from[i] + (to[i] - from[i]) * drives[drive[i]];
            if (value == shown[i] || nodes[i] == null) continue;
            shown[i] = value;
            // The table counts turns the way Blender does, the other way round from Unity.
            if (slides[i]) nodes[i].localPosition = restPosition[i] + restRotation[i] * new Vector3(0f, value, 0f);
            else nodes[i].localRotation = restRotation[i] * Quaternion.AngleAxis(-value, Vector3.right);
        }
    }
}
