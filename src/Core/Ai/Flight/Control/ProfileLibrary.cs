using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Core.Ai.Flight.Control;

/// <summary>
/// Stacks JSON layers of airframe overrides (all aircraft under "*", then one by unit name) on top of the derived flight
/// profile and lists the keys it rejected; no file access.
/// </summary>
internal sealed class ProfileLibrary
{
    private readonly List<string> sources = new List<string>();
    private readonly List<Dictionary<string, JObject>> layers = new List<Dictionary<string, JObject>>();

    public List<string> AddLayer(string source, string json)
    {
        var errors = new List<string>();
        if (!JsonHelp.TryParseObject(json, out JObject top))
        {
            errors.Add($"{source}: expected a JSON object of airframes");
            return errors;
        }
        var layer = new Dictionary<string, JObject>(StringComparer.OrdinalIgnoreCase);
        foreach (JProperty kv in top.Properties())
        {
            if (kv.Name.Length == 0) continue;
            if (kv.Value is JObject fields) layer[kv.Name] = fields;
            else errors.Add($"{source}: {kv.Name} is not an object");
        }
        sources.Add(source);
        layers.Add(layer);
        return errors;
    }

    public AirframeProfile Build(in ProfileInputs inputs, List<string> rejected)
    {
        AirframeProfile p = AirframeProfile.Derive(inputs);
        for (int i = 0; i < layers.Count; i++)
        {
            if (layers[i].TryGetValue("*", out JObject all)) Apply(p, all, sources[i], "*", rejected);
            if (!string.IsNullOrEmpty(inputs.UnitName) && inputs.UnitName != "*" &&
                layers[i].TryGetValue(inputs.UnitName, out JObject own))
                Apply(p, own, sources[i], inputs.UnitName, rejected);
        }
        return p;
    }

    private static void Apply(AirframeProfile p, JObject values, string source, string unit, List<string> rejected)
    {
        foreach (string key in p.ApplyOverrides(values)) rejected.Add($"{source}:{unit}.{key}");
    }
}
