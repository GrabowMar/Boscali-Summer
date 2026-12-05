// Bakes a winter copy of one native whole-map terrain texture (macro colour or a vegetation splat).
// The game's own terrain shader then draws the snow everywhere, so it has no tile seams or draw range.
// Output texel = source texel (pos.xy / target size), whatever the target's vertical convention.
Shader "Boscali/TerrainSnowBake"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _SnowHeight ("Global Ground Height Grid", 2D) = "black" {}
        _SnowRock ("Rock Splat", 2D) = "black" {}
    }
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            sampler2D _MainTex, _SnowHeight, _SnowRock;
            // xy = 1 / target size, zw = map span metres.
            float4 _SnowSize;
            // x = fresh-fall cover 0..1, y = snow line global Y, z = line transition metres, w = 1 for a vegetation splat.
            float4 _Snow;
            // Channel weights of the rock splat (its format decides which channel holds the weight).
            float4 _SnowRockMask;

            float4 vert(uint id:SV_VertexID):SV_POSITION
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                return float4(uv * 2 - 1, 0, 1);
            }

            float hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3 - 2 * f);
                float a = hash21(i), b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1)), d = hash21(i + 1);
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float4 frag(float4 pos:SV_POSITION):SV_Target
            {
                float2 uv = pos.xy * _SnowSize.xy;
                float4 colour = tex2D(_MainTex, uv);
                float2 g = uv * _SnowSize.zw;
                // Noisy snow line; old pack thickens to full ~1 km above it (about -6 C), so cold maps start white.
                float height = tex2D(_SnowHeight, uv).r - _Snow.y + (vnoise(g * 0.002 + 3.1) - 0.5) * 2 * _Snow.z;
                float above = smoothstep(-_Snow.z, _Snow.z, height);
                float cover = max(saturate(_Snow.x), smoothstep(0, 1000, height));
                // Patches at macro-texel scale (tens of metres) that close up as cover builds.
                float patch = vnoise(g * 0.0025 + 7.7) * 0.6 + vnoise(g * 0.009 + 2.9) * 0.4;
                float patches = smoothstep(0, 0.25, patch + cover - 0.75) * saturate(cover * 2);
                // Cliffs and scree stay dark: the rock splat marks them better than a coarse height grid.
                float rock = saturate(dot(tex2D(_SnowRock, uv), _SnowRockMask));
                float snow = patches * above * (1 - 0.85 * smoothstep(0.2, 0.7, rock));
                // Vegetation weights fade under snow, leaving the base ground layer's detail as exposed soil.
                if (_Snow.w > 0.5) return colour * (1 - snow);
                // Keep a little of the macro shading so relief and field edges still read through the snow.
                float lum = dot(colour.rgb, float3(0.30, 0.59, 0.11));
                float3 white = float3(0.80, 0.83, 0.88) * (0.86 + 0.28 * lum);
                colour.rgb = lerp(colour.rgb, white, snow);
                return colour;
            }
            ENDHLSL
        }
    }
}
