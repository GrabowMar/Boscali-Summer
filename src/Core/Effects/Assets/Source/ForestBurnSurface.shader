Shader "Boscali/ForestBurnSurface"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-450" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Back
        Offset -2, -2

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

            float2 RotateWorld(float2 xz)
            {
                return float2(xz.x * 0.83 + xz.y * 0.56, xz.y * 0.83 - xz.x * 0.56);
            }

            float FloorRelief(float2 p)
            {
                return Noise(p * 0.32) * 0.55 + Noise(p * 1.35) * 0.45;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float dist = distance(_WorldSpaceCameraPos, i.positionWS);
                float distFade = 1.0 - smoothstep(3800.0, 4400.0, dist);
                clip(distFade - 0.004);

                float2 p = RotateWorld(i.worldXZ);
                float2 warp = float2(Noise(p * 0.045 + 1.7), Noise(p * 0.045 + 9.3)) - 0.5;
                float2 wp = p + warp * 10.0;
                float edgeN = Noise(wp * 0.055) * 0.55 + Noise(wp * 0.16 + 11.3) * 0.30 + Noise(p * 0.48 + 27.1) * 0.15;

                float w = saturate(i.color.r);
                float shaped = w - (1.0 - w) * (0.10 + 0.72 * edgeN);
                float fringeAlpha = smoothstep(0.0, 0.78, shaped) * distFade;
                clip(fringeAlpha - 0.004);

                float charMask = smoothstep(0.18, 0.80, shaped);

                // Zone 1: Scorched dark humus & needle litter perimeter
                float litterGrain = Noise(p * 0.35 + 3.7) * 0.6 + Noise(p * 1.40 + 9.2) * 0.4;
                half3 singed = half3(0.048, 0.042, 0.026) * (0.72 + 0.52 * litterGrain);

                // Zone 2: Charred soil & soot
                float soilGrain = Noise(p * 1.60 + 19.4) * 0.55 + Noise(p * 0.28 + 5.1) * 0.45;
                half3 charred = half3(0.030, 0.027, 0.024) * (0.72 + 0.56 * soilGrain);

                // Zone 3: Subtle weathered wood-ash drifts & fallen charred timber streaks
                float ashNoise = Noise(p * 0.14 + 41.7) * 0.62 + Noise(p * 0.46 + 13.8) * 0.38;
                float ashDrift = smoothstep(0.56, 0.88, ashNoise) * 0.55;
                half3 ashColor = half3(0.085, 0.082, 0.078) * (0.85 + 0.28 * Noise(p * 2.1));

                float2 logCoord = float2(p.x * 0.18 + p.y * 0.98, p.y * 0.18 - p.x * 0.98);
                float timberStreak = smoothstep(0.76, 0.92, Noise(float2(logCoord.x * 0.18, logCoord.y * 1.65) + 7.4));

                half3 coreAlbedo = lerp(charred, ashColor, ashDrift);
                coreAlbedo = lerp(coreAlbedo, half3(0.015, 0.014, 0.013), timberStreak * 0.62);

                half3 albedo = lerp(singed, coreAlbedo, charMask);

                // Procedural micro-normal relief fading cleanly beyond 280 m
                half3 normal = normalize(i.normalWS);
                float reliefFade = 1.0 - smoothstep(140.0, 280.0, dist);
                if (reliefFade > 0.01)
                {
                    float e = 0.28;
                    float hC = FloorRelief(p);
                    float hX = FloorRelief(p + float2(e, 0.0));
                    float hZ = FloorRelief(p + float2(0.0, e));
                    half3 grad = half3(hC - hX, 0.0, hC - hZ) * (1.35 * reliefFade);
                    normal = normalize(normal + grad);
                }

                // Realistic fine cooling embers in root pockets (never large blotches)
                float age = max(0.0, _Time.y - i.burnClock.x);
                float t = age / max(i.burnClock.y, 1.0);
                float heat = smoothstep(0.0, 0.08, t) * (1.0 - smoothstep(0.55, 1.08, t));
                float emberDistFade = 1.0 - smoothstep(450.0, 1400.0, dist);
                half3 emberColor = half3(0.0, 0.0, 0.0);
                if (heat > 0.004 && emberDistFade > 0.004)
                {
                    float pocketEnv = smoothstep(0.62, 0.86, Noise(p * 0.12 + 63.1));
                    float coalFine = Noise(p * 0.75 + 21.5) * 0.55 + Noise(p * 2.20 + 8.9) * 0.45;
                    float coalVein = smoothstep(0.74, 0.94, coalFine);
                    float innerOnly = smoothstep(0.45, 0.78, charMask);
                    float windPulse = 0.70 + 0.30 * sin(_Time.y * 2.2 + i.worldXZ.x * 0.15 + i.worldXZ.y * 0.11);
                    float emberMask = pocketEnv * coalVein * innerOnly * emberDistFade * windPulse * heat;

                    half3 hotColor = half3(1.90, 0.42, 0.035);
                    half3 coolColor = half3(0.55, 0.05, 0.006);
                    half3 glow = lerp(coolColor, hotColor, smoothstep(0.18, 0.78, heat));
                    emberColor = glow * emberMask;
                }

                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                float4 shadowCoord = ComputeScreenPos(TransformWorldToHClip(i.positionWS));
                #else
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                #endif
                Light sun = GetMainLight(shadowCoord);
                half diffuse = saturate((dot(normal, sun.direction) + 0.15) / 1.15) * sun.distanceAttenuation * sun.shadowAttenuation;
                half3 ambient = max(half3(0.025, 0.028, 0.032), SampleSH(normal));
                half3 lit = albedo * (ambient + sun.color * diffuse) + emberColor;

                return half4(MixFog(lit, i.fog), fringeAlpha);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "Queue"="Transparent-450" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Back
        Offset -2, -2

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

            float hash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float noise(float2 p)
            {
                float2 cell = floor(p), t = frac(p);
                t = t * t * (3.0 - 2.0 * t);
                return lerp(lerp(hash(cell), hash(cell + float2(1, 0)), t.x),
                    lerp(hash(cell + float2(0, 1)), hash(cell + float2(1, 1)), t.x), t.y);
            }

            fixed4 frag(V i) : SV_Target
            {
                float dist = distance(_WorldSpaceCameraPos, i.world);
                float distFade = 1.0 - smoothstep(3800.0, 4400.0, dist);
                clip(distFade - 0.004);

                float2 p = float2(i.worldXZ.x * 0.83 + i.worldXZ.y * 0.56, i.worldXZ.y * 0.83 - i.worldXZ.x * 0.56);
                float2 warp = float2(noise(p * 0.045 + 1.7), noise(p * 0.045 + 9.3)) - 0.5;
                float2 wp = p + warp * 10.0;
                float edgeN = noise(wp * 0.055) * 0.55 + noise(wp * 0.16 + 11.3) * 0.30 + noise(p * 0.48 + 27.1) * 0.15;
                float w = saturate(i.c.r);
                float shaped = w - (1.0 - w) * (0.10 + 0.72 * edgeN);
                float fringeAlpha = smoothstep(0.0, 0.78, shaped) * distFade;
                clip(fringeAlpha - 0.004);

                float charMask = smoothstep(0.18, 0.80, shaped);
                float litterGrain = noise(p * 0.35 + 3.7) * 0.6 + noise(p * 1.40 + 9.2) * 0.4;
                float3 singed = float3(0.048, 0.042, 0.026) * (0.72 + 0.52 * litterGrain);
                float soilGrain = noise(p * 1.60 + 19.4) * 0.55 + noise(p * 0.28 + 5.1) * 0.45;
                float3 charred = float3(0.030, 0.027, 0.024) * (0.72 + 0.56 * soilGrain);
                float ashNoise = noise(p * 0.14 + 41.7) * 0.62 + noise(p * 0.46 + 13.8) * 0.38;
                float ashDrift = smoothstep(0.56, 0.88, ashNoise) * 0.55;
                float3 ashColor = float3(0.085, 0.082, 0.078) * (0.85 + 0.28 * noise(p * 2.1));
                float3 albedo = lerp(singed, lerp(charred, ashColor, ashDrift), charMask);

                float age = max(0.0, _Time.y - i.burnClock.x);
                float t = age / max(i.burnClock.y, 1.0);
                float heat = smoothstep(0.0, 0.08, t) * (1.0 - smoothstep(0.55, 1.08, t));
                float pocketEnv = smoothstep(0.62, 0.86, noise(p * 0.12 + 63.1));
                float coalFine = noise(p * 0.75 + 21.5) * 0.55 + noise(p * 2.20 + 8.9) * 0.45;
                float emberMask = pocketEnv * smoothstep(0.74, 0.94, coalFine) * smoothstep(0.45, 0.78, charMask) * heat;
                float3 emberColor = lerp(float3(0.55, 0.05, 0.006), float3(1.90, 0.42, 0.035), smoothstep(0.18, 0.78, heat)) * emberMask;

                float3 n = normalize(i.normal);
                float3 l = normalize(_WorldSpaceLightPos0.xyz);
                float diff = saturate((dot(n, l) + 0.15) / 1.15);
                float3 amb = max(float3(0.025, 0.028, 0.032), ShadeSH9(float4(n, 1)));
                fixed4 col = fixed4(albedo * (amb + _LightColor0.rgb * diff) + emberColor, fringeAlpha);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
