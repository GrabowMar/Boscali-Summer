using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>Runs what moves on a map's built structures by the mission clock: the children called "ring [seconds a lap] [stops]" (BuildBuiltBundle in the kit) turn about the map's middle, the cars under a "line [metres a second]" or "lift [metres a second]" run along its points. As long as it stands, the towns' windows are lit after dusk.</summary>
internal sealed class MapMoves : MonoBehaviour
{
    private readonly List<(Transform part, Quaternion start, float lap, int stops)> rings = new();
    private readonly List<(Transform car, Vector3[] points, float length, float speed, float start, bool back, float axle)> cars = new();
    private double clock;
    private static readonly int TownNight = Shader.PropertyToID("_TownNight"), SpaceClock = Shader.PropertyToID("_BS_SpaceClock");
    private bool dust;   // the grains of an airless map (the kit's dust.py) fly by the same clock

    private void Start()   // not in Attach: the map stands as a template first, and only its copy runs
    {
        Shader.SetGlobalFloat(TownNight, 1f);
        foreach (Transform part in transform)
        {
            string[] word = part.name.Split(' ');
            dust |= part.name == "dust";
            if (word.Length == 3 && word[0] == "ring" && float.TryParse(word[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float lap) && lap != 0f && int.TryParse(word[2], out int stops))
                rings.Add((part, part.localRotation, lap, stops));
        }
        foreach (LineRenderer line in GetComponentsInChildren<LineRenderer>(true))   // never drawn: it keeps the points, evenly spaced
        {
            string[] word = line.name.Split(' ');
            var points = new Vector3[line.positionCount];
            if (line.GetPositions(points) < 2 || word.Length != 2 || !float.TryParse(word[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float speed)) continue;
            float length = Vector3.Distance(points[0], points[1]) * (points.Length - 1);
            foreach (Transform car in line.transform)
                if (float.TryParse(car.name, NumberStyles.Float, CultureInfo.InvariantCulture, out float start) && car.TryGetComponent(out MeshFilter shape))
                    cars.Add((car, points, length, speed, start, word[0] == "lift", shape.sharedMesh.bounds.extents.z * .7f));
        }
        enabled = dust || rings.Count + cars.Count > 0;
    }

    private void OnDestroy() => Shader.SetGlobalFloat(TownNight, 0f);

    private void Update()
    {
        // The mission clock is a float: after some hours it steps by 1 ms, 14 cm at 500 km/h. So the trains run on frame time and are only drawn towards it.
        clock += Time.deltaTime;
        double off = MissionTimeSource.Now() - clock;
        clock += Math.Abs(off) > 1 ? off : off * Math.Min(1, Time.deltaTime);
        Show(clock);
    }

    private void Show(double clock)
    {
        if (dust) Shader.SetGlobalFloat(SpaceClock, (float)(clock - 3600 * Math.Floor(clock / 3600)));
        foreach (var (part, start, lap, stops) in rings) part.localRotation = Quaternion.AngleAxis(MapMotion.Turned(clock, lap, stops), Vector3.up) * start;
        foreach (var (car, points, length, speed, start, back, axle) in cars)
        {
            float at = MapMotion.Along(clock, speed, length, start, back);
            Vector3 rear = Point(points, length, at - axle), front = Point(points, length, at + axle), way = front - rear;
            car.localPosition = (rear + front) * .5f;
            if (way.x * way.x + way.z * way.z > way.y * way.y) car.localRotation = Quaternion.LookRotation(way);   // what climbs stays as it was built
        }
    }

    private static Vector3 Point(Vector3[] points, float length, float at)
    {
        float k = (points[0] == points[points.Length - 1] ? Mathf.Repeat(at / length, 1f) : Mathf.Clamp01(at / length)) * (points.Length - 1);   // a line that ends where it begins has no end
        int i = Mathf.Min((int)k, points.Length - 2);
        return Vector3.LerpUnclamped(points[i], points[i + 1], k - i);
    }
}
