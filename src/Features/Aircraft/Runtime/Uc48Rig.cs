using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Moves the UC-48's joints from the table that ships with its model. Each joint turns about one of its own axes and
/// slides along them, by the values of the drives that name it.</summary>
internal sealed class Uc48Rig : MonoBehaviour
{
    // Plain Unity types only: these survive the cloning of the aircraft prefab.
    [SerializeField] private Transform[] nodes;
    [SerializeField] private Vector3[] axes;
    [SerializeField] private int[] turnNode, turnDrive, slideNode, slideDrive;
    [SerializeField] private float[] turnValue;
    [SerializeField] private Vector3[] slideValue;

    private Transform[] parents;
    private Vector3[] restPosition;
    private Quaternion[] restRotation;
    private float[] angle, shown;
    private Vector3[] shift;
    private bool[] dirty;

    internal void Configure(string json, Dictionary<string, Transform> model)
    {
        var joints = new List<Transform>();
        var axis = new List<Vector3>();
        var turns = new List<(int node, int drive, float value)>();
        var slides = new List<(int node, int drive, Vector3 value)>();
        foreach (JToken joint in (JArray)JObject.Parse(json)["joints"])
        {
            string name = (string)joint["node"];
            int index = joints.Count;
            int before = turns.Count + slides.Count;
            foreach (JToken turn in joint["turn"])
            {
                int drive = Uc48Domain.DriveFor((string)turn["by"], name);
                if (drive >= 0) turns.Add((index, drive, (float)turn["value"]));
            }
            foreach (JToken slide in joint["slide"])
            {
                int drive = Uc48Domain.DriveFor((string)slide["by"], name);
                if (drive >= 0) slides.Add((index, drive, new Vector3((float)slide["x"], (float)slide["y"], (float)slide["z"])));
            }
            if (turns.Count + slides.Count == before) continue;
            if (!model.TryGetValue(name, out Transform node))
                throw new InvalidOperationException("The UC-48 model has no joint " + name + ".");
            joints.Add(node);
            var unit = Vector3.zero;
            unit[(int)joint["axis"]] = 1f;
            axis.Add(unit);
        }

        nodes = joints.ToArray();
        axes = axis.ToArray();
        turnNode = turns.ConvertAll(t => t.node).ToArray();
        turnDrive = turns.ConvertAll(t => t.drive).ToArray();
        turnValue = turns.ConvertAll(t => t.value).ToArray();
        slideNode = slides.ConvertAll(s => s.node).ToArray();
        slideDrive = slides.ConvertAll(s => s.drive).ToArray();
        slideValue = slides.ConvertAll(s => s.value).ToArray();
    }

    private void Awake()
    {
        int n = nodes.Length;
        parents = new Transform[n];
        restPosition = new Vector3[n];
        restRotation = new Quaternion[n];
        angle = new float[n];
        shift = new Vector3[n];
        dirty = new bool[n];
        shown = new float[Uc48Domain.DriveCount];
        for (int i = 0; i < n; i++)
        {
            parents[i] = nodes[i].parent;
            restPosition[i] = nodes[i].localPosition;
            restRotation[i] = nodes[i].localRotation;
        }
    }

    /// <summary>Poses every joint whose drive has changed since the last call.</summary>
    internal void Apply(float[] drives)
    {
        Array.Clear(dirty, 0, dirty.Length);
        Array.Clear(angle, 0, angle.Length);
        Array.Clear(shift, 0, shift.Length);
        bool any = false;
        for (int i = 0; i < turnNode.Length; i++)
        {
            angle[turnNode[i]] += turnValue[i] * drives[turnDrive[i]];
            if (drives[turnDrive[i]] != shown[turnDrive[i]]) any = dirty[turnNode[i]] = true;
        }
        for (int i = 0; i < slideNode.Length; i++)
        {
            shift[slideNode[i]] += slideValue[i] * drives[slideDrive[i]];
            if (drives[slideDrive[i]] != shown[slideDrive[i]]) any = dirty[slideNode[i]] = true;
        }
        if (!any) return;
        Array.Copy(drives, shown, shown.Length);
        for (int i = 0; i < nodes.Length; i++)
        {
            // A jettisoned crew door has left its parent and flies on its own.
            if (!dirty[i] || nodes[i] == null || nodes[i].parent != parents[i]) continue;
            nodes[i].SetLocalPositionAndRotation(restPosition[i] + restRotation[i] * shift[i],
                restRotation[i] * Quaternion.AngleAxis(angle[i], axes[i]));
        }
    }
}
