using System;
using Newtonsoft.Json;

namespace BoscaliSummer.Features.Maps.Domain
{
#pragma warning disable 0649
    [Serializable]
    internal sealed class KitManifest
    {
        public int version;
        public Kind[] kinds = Array.Empty<Kind>();

        [Serializable]
        internal sealed class Kind
        {
            public string name = "";
            public int variants, triangles;

            public bool solid;

            public string draw = "";

            public float radius;
        }

        public static KitManifest Parse(string json) =>
            JsonConvert.DeserializeObject<KitManifest>((json ?? "").TrimStart('﻿'), new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

        public Kind Find(string name)
        {
            foreach (Kind kind in kinds ?? Array.Empty<Kind>())
                if (kind != null && string.Equals(kind.name, name, StringComparison.Ordinal)) return kind;
            return null;
        }
    }
}
