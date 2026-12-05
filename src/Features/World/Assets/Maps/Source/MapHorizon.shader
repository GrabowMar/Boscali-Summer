Shader "Boscali/MapHorizon"
{
    // The land and sea beyond a Boscali map's square, out to four map sides from its centre: one coarse mesh from
    // mapgen/backdrop.py, coloured per vertex (alpha 1 marks sea). Looks only: no shadows, no textures.
    //  - Depth: the mesh reaches far past the camera's far plane, so past 0.995 of it the depth is squeezed into the
    //    last half per cent before the plane. Nothing is far-clipped and the order of horizon triangles is kept; only
    //    real geometry in that last half per cent could be overdrawn. _HorizonFar is the main camera's far plane, set
    //    once by MapHorizon, so a camera with a shorter one (the targeting pod) simply clips the far rings.
    //  - The earth curves: past 0.85 of the far plane a vertex sinks by distance squared over twice the earth's
    //    radius (7/6 of it, for refraction), so from altitude the sea closes in a curved horizon.
    //  - Sea is drawn only past the far plane, where the game's own sea plane has ended.
    //  - Haze is the game's exponential fog to 60 km and a quarter as dense beyond, so far ranges stay faint shapes.
    Properties
    {
        _HazeK ("Haze beyond 60 km, share of the fog", Float) = 0.25
        _HazeDarken ("Haze colour, share of the fog colour", Float) = 0.97
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+450" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _HazeK, _HazeDarken;
            CBUFFER_END
            float _HorizonFar;
            struct Attributes { float3 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;   // before the curvature drop: light and haze are those of the true place
                float3 depths : TEXCOORD1;       // true view depth, the far plane, height above the map's sea level
                half4 color : COLOR;
            };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                float far = _HorizonFar > 1 ? _HorizonFar : _ProjectionParams.z;
                float3 dropped = o.positionWS;
                float beyond = max(0, distance(dropped.xz, GetCameraPositionWS().xz) - .85 * far);
                dropped.y -= beyond * beyond / (2 * 7.43e6);
                float3 positionVS = TransformWorldToView(dropped);
                float zv = -positionVS.z;
                o.positionCS = TransformWViewToHClip(positionVS);
                if (zv > .995 * far)
                {
                    float s = (zv - .995 * far) / far;
                    float4 squeezed = TransformWViewToHClip(float3(0, 0, -far * (.995 + .0049 * s / (s + 1))));
                    o.positionCS.z = squeezed.z / squeezed.w * o.positionCS.w;
                }
                o.depths = float3(zv, far, v.positionOS.y);
                o.color = v.color;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                clip(i.depths.z + .5);                                    // the skirt where it hangs into the sea
                if (i.color.a > .5) clip(i.depths.x - i.depths.y);       // sea: only past the game's own
                float3 normal = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                if (normal.y < 0) normal = -normal;
                Light sun = GetMainLight();
                half3 lit = i.color.rgb * (max(half3(.03, .035, .04), SampleSH(normal)) + sun.color * saturate(dot(normal, sun.direction)));
                float d = distance(i.positionWS, GetCameraPositionWS());
                float rho = unity_FogParams.y * .6931472;                // Exponential fog: y is density / ln 2
                float tau = rho * (min(d, 60000) + max(d - 60000, 0) * _HazeK);
                return half4(lerp(unity_FogColor.rgb * _HazeDarken, lit, exp(-tau)), 1);
            }
            ENDHLSL
        }
    }
}
