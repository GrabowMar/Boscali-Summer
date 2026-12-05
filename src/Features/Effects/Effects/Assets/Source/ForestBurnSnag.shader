Shader "Boscali/ForestBurnSnag"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Back

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 worldXZ : TEXCOORD0;
                float2 burnClock : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : COLOR;
                float2 worldXZ : TEXCOORD2;
                float2 burnClock : TEXCOORD3;
                float fog : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.worldXZ = v.worldXZ;
                o.burnClock = v.burnClock;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(Hash21(i), Hash21(i + float2(1.0, 0.0)), f.x),
                    lerp(Hash21(i + float2(0.0, 1.0)), Hash21(i + float2(1.0, 1.0)), f.x),
                    f.y);
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 normal = normalize(i.normalWS);
                float barkNoise = Noise(float2(i.worldXZ.x * 1.4 + i.positionWS.y * 0.35, i.positionWS.y * 2.6 + i.worldXZ.y * 1.4));
                half3 albedo = i.color.rgb * (0.78 + 0.44 * barkNoise);

                float age = max(0.0, _Time.y - i.burnClock.x);
                float t = age / max(i.burnClock.y, 1.0);
                float heat = smoothstep(0.0, 0.08, t) * (1.0 - smoothstep(0.55, 1.05, t));
                float emberMask = saturate(i.color.a) * smoothstep(0.68, 0.94, barkNoise) * heat;
                half3 emberColor = lerp(half3(0.48, 0.05, 0.005), half3(1.55, 0.34, 0.025), smoothstep(0.18, 0.78, heat)) * emberMask;

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                float4 shadowCoord = ComputeScreenPos(TransformWorldToHClip(i.positionWS));
                #else
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                #endif
                Light sun = GetMainLight(shadowCoord);
                half diffuse = saturate((dot(normal, sun.direction) + 0.15) / 1.15) * sun.distanceAttenuation * sun.shadowAttenuation;
                half3 ambient = max(half3(0.025, 0.028, 0.032), SampleSH(normal));
                half3 lit = albedo * (ambient + sun.color * diffuse) + emberColor;

                return half4(MixFog(lit, i.fog), 1.0);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            fixed4 _LightColor0;

            struct A
            {
                float4 p : POSITION;
                float3 n : NORMAL;
                fixed4 c : COLOR;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
            };

            struct V
            {
                float4 p : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                fixed4 c : COLOR;
                float2 worldXZ : TEXCOORD2;
                float2 burnClock : TEXCOORD3;
                UNITY_FOG_COORDS(4)
            };

            V vert(A v)
            {
                V o;
                o.world = mul(unity_ObjectToWorld, v.p).xyz;
                o.p = UnityObjectToClipPos(v.p);
                o.normal = UnityObjectToWorldNormal(v.n);
                o.c = v.c;
                o.worldXZ = v.uv;
                o.burnClock = v.uv2;
                UNITY_TRANSFER_FOG(o, o.p);
                return o;
            }

            fixed4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float3 l = normalize(_WorldSpaceLightPos0.xyz);
                float diff = saturate((dot(n, l) + 0.15) / 1.15);
                float3 amb = max(float3(0.025, 0.028, 0.032), ShadeSH9(float4(n, 1)));
                fixed4 col = fixed4(i.c.rgb * (amb + _LightColor0.rgb * diff), 1.0);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
