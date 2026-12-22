using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Moves the FS-76's joints from the table that ships with its model. A hinge turns about its own X axis and a slide runs
/// along its own Y axis; each term of the table goes from its first value at drive 0 to its second at drive 1.</summary>
internal sealed class Fs76Rig : MonoBehaviour
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Transform[] nodes;
    [SerializeField] private bool[] slides;
    [SerializeField] private int[] termNode, termDrive;
    [SerializeField] private float[] termFrom, termTo;

    private Vector3[] restPosition;
    private Quaternion[] restRotation;
    private float[] value, shown;

    internal void Configure(string json, Dictionary<string, Transform> model)
    {
        var joints = new List<Transform>();
        var slide = new List<bool>();
        var terms = new List<(int node, int drive, float from, float to)>();
        void Add(Transform node, JToken joint)
        {
            int before = terms.Count;
            foreach (JProperty term in ((JObject)joint["terms"]).Properties())
            {
                int drive = Fs76Domain.DriveFor(term.Name, node.name);
                if (drive >= 0) terms.Add((joints.Count, drive, (float)term.Value[0], (float)term.Value[1]));
            }
            if (terms.Count == before) return;
            joints.Add(node);
            slide.Add((string)joint["kind"] == "slide");
        }
        foreach (JToken joint in (JArray)JObject.Parse(json)["joints"])
        {
            if (joint["terms"] == null) continue; // jacks: the game's own gear aims them
            string name = (string)joint["name"];
            if (!model.TryGetValue(name, out Transform node))
                throw new InvalidOperationException("The FS-76 model has no joint " + name + ".");
            Add(node, joint);
            if (name.StartsWith("Fin_", StringComparison.Ordinal)) Add(model[name.Replace("Fin_", "RuddervatorFold_")], joint);
        }

        nodes = joints.ToArray();
        slides = slide.ToArray();
        termNode = terms.ConvertAll(t => t.node).ToArray();
        termDrive = terms.ConvertAll(t => t.drive).ToArray();
        termFrom = terms.ConvertAll(t => t.from).ToArray();
        termTo = terms.ConvertAll(t => t.to).ToArray();
    }

    private void Awake()
    {
        restPosition = new Vector3[nodes.Length];
        restRotation = new Quaternion[nodes.Length];
        value = new float[nodes.Length];
        shown = new float[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            restPosition[i] = nodes[i].localPosition;
            restRotation[i] = nodes[i].localRotation;
        }
    }

    /// <summary>Poses every joint that has moved since the last call.</summary>
    internal void Apply(float[] drives)
    {
        Array.Clear(value, 0, value.Length);
        for (int i = 0; i < termNode.Length; i++)
            value[termNode[i]] += termFrom[i] + (termTo[i] - termFrom[i]) * drives[termDrive[i]];
        for (int i = 0; i < nodes.Length; i++)
        {
            if (value[i] == shown[i] || nodes[i] == null) continue;
            shown[i] = value[i];
            // The table counts turns the way Blender does, the other way round from Unity.
            if (slides[i]) nodes[i].localPosition = restPosition[i] + restRotation[i] * new Vector3(0f, value[i], 0f);
            else nodes[i].localRotation = restRotation[i] * Quaternion.AngleAxis(-value[i], Vector3.right);
        }
    }
}
