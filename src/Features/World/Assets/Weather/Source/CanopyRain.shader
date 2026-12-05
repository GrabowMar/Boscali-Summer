// Boscali canopy rain render: a pure heightfield visualizer over the per-pane
// droplet simulation (Hidden/BoscaliCanopyDroplets). Every pane samples the same
// nominal metric density (3 tiles/m on a per-pane planar frame picked from mesh
// bounds), so split windscreens agree on drop size by construction. The render
// holds no time and no flow: all motion lives in the sim, which is what keeps
// panes from ever disagreeing frame to frame. Beads refract the finished world frame
// (CanopySceneCopy), film blurs it; dry glass clips to fully transparent.
Shader "Boscali/CanopyRain"
{
    Properties
    {
        _Intensity ("Glass Wetness", Range(0, 1)) = 0
        _Frost ("Cold Moisture Edge", Range(0, 1)) = 0
        _Snow ("Snow On Glass", Range(0, 1)) = 0
        _PaneBounds ("Pane Bounds", Vector) = (-1,-1,1,1)
        _DropTex ("Droplet State", 2D) = "black" {}
        _Salt ("Pane Salt", Vector) = (0, 0, 0, 0)
        _MapAxis ("Planar Axis (0=z 1=x 2=y)", Float) = 0
        _LightLevel ("Ambient Light", Range(0, 1)) = 1
        _SunDir ("World Sun Direction", Vector) = (0, 0, 0, 0)
        _SunColor ("Sun Color", Color) = (0, 0, 0, 0)
        _FogColor ("Fog Color", Color) = (0.55, 0.6, 0.68, 1)
        _Refract ("Scene Refraction", Range(0, 1)) = 0
        _Distortion ("Distortion", Float) = 0.010
        _Tint ("Tint", Color) = (0.92, 0.95, 0.96, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+100" }
        ZWrite Off
        ZTest LEqual
        Cull Off
        Offset -1, -1
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            // Untagged passes use SRPDefaultUnlit in URP and also render in the standalone fixture.
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _SceneTex; // finished world frame, half size, mipmapped (CanopySceneCopy)
            sampler2D _DropTex;
            float _Intensity, _LightLevel, _Refract, _Distortion, _MapAxis, _Frost, _Snow;
            float4 _PaneBounds;
            float4 _Salt, _SunDir, _SunColor, _FogColor, _Tint;

            #define DENSITY 3.0 // pattern tiles per metre, identical on every pane
            #define TEXEL (1.0 / 256.0)

            struct Input
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct Interpolated
            {
                float4 pos : SV_POSITION;
                float2 simUv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float4 screen : TEXCOORD2;
                float3 objNormal : TEXCOORD3;
                float2 paneUv : TEXCOORD4;
                float3 worldPos : TEXCOORD5;
            };

            Interpolated vert(Input v)
            {
                Interpolated o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 scale = float3(
                    length(unity_ObjectToWorld._m00_m10_m20),
                    length(unity_ObjectToWorld._m01_m11_m21),
                    length(unity_ObjectToWorld._m02_m12_m22));
                float3 meters = v.vertex.xyz * scale;
                float2 planar = _MapAxis < 0.5 ? meters.xy : (_MapAxis < 1.5 ? meters.zy : meters.xz);
                o.simUv = planar * DENSITY + _Salt.xy;
                float2 pane = _MapAxis < 0.5 ? v.vertex.xy : (_MapAxis < 1.5 ? v.vertex.zy : v.vertex.xz);
                o.paneUv = (pane - _PaneBounds.xy) / max(float2(0.001,0.001), _PaneBounds.zw - _PaneBounds.xy);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.objNormal = v.normal;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.screen = ComputeScreenPos(o.pos);
                return o;
            }

            float4 frag(Interpolated i) : SV_Target
            {
                clip(max(max(_Intensity, _Frost), _Snow) - 0.001);

                // Fixed, gentle domain variation breaks the larger repeating state tile.
                // It follows the glass, never time/camera motion, and adds no texture taps.
                float2 phase = float2(dot(i.simUv, float2(0.73, 1.17)),
                    dot(i.simUv, float2(-0.91, 0.67))) + _Salt.xy;
                float2 wave, derivative;
                sincos(phase, wave, derivative);
                float2 simUv = i.simUv + wave * 0.17;
                derivative *= 0.17;
                float4 drop = tex2D(_DropTex, simUv);
                float hC = drop.r;
                // Screen-width filtering steadies tiny beads on raked panes. Bound the
                // width so dry texels stay dry, even when a bead is smaller than a pixel.
                float waterWidth = min(fwidth(hC), 0.04);
                float filmWidth = min(waterWidth, 0.01);
                float bead = smoothstep(0.08 - waterWidth, 0.32 + waterWidth, hC);
                // B is fine cloud moisture, separate from R beads and G runner memory:
                // it softens the scene through film blur without inventing raindrops.
                float film = saturate(smoothstep(0.015 - filmWidth, 0.1 + filmWidth, hC) * 0.6
                    + drop.g * 0.8 + drop.b * 0.7) * (1.0 - bead);
                float cover = saturate(bead + drop.g * 0.25 + drop.b * 0.2);
                float paneEdge = max(abs(i.paneUv.x * 2.0 - 1.0), abs(i.paneUv.y * 2.0 - 1.0));
                float grain = frac(sin(dot(floor(i.simUv * 24.0), float2(12.9898,78.233))) * 43758.5453);
                float cold = _Frost * smoothstep(0.68, 0.98, paneEdge) * (0.5 + grain * 0.5);
                // A = settled snowflakes from the sim; gated so no snow is byte-identical.
                float flake = smoothstep(0.08, 0.45, drop.a) * saturate(_Snow * 8.0);
                // Dry glass needs no gradient taps, lighting or scene refraction.
                clip(max(max(cover, film * _Refract), max(cold, flake)) - 0.004);
                float hx = tex2D(_DropTex, simUv + float2(TEXEL, 0.0)).r
                    - tex2D(_DropTex, simUv - float2(TEXEL, 0.0)).r;
                float hy = tex2D(_DropTex, simUv + float2(0.0, TEXEL)).r
                    - tex2D(_DropTex, simUv - float2(0.0, TEXEL)).r;
                // Chain rule keeps the lens normal consistent with the varied footprint.
                float2 gradient = float2(hx, hy);
                hx = gradient.x * (1.0 + derivative.x * 0.73) - gradient.y * derivative.y * 0.91;
                hy = gradient.x * derivative.x * 1.17 + gradient.y * (1.0 + derivative.y * 0.67);

                // Pane basis in object space, flipped to the authored normal side.
                float3 exO = _MapAxis < 0.5 ? float3(1, 0, 0) : (_MapAxis < 1.5 ? float3(0, 0, 1) : float3(1, 0, 0));
                float3 eyO = _MapAxis < 0.5 ? float3(0, 1, 0) : (_MapAxis < 1.5 ? float3(0, 1, 0) : float3(0, 0, 1));
                float3 nO = _MapAxis < 0.5 ? float3(0, 0, 1) : (_MapAxis < 1.5 ? float3(1, 0, 0) : float3(0, 1, 0));
                float side = dot(normalize(i.objNormal), nO) >= 0.0 ? 1.0 : -1.0;
                float3x3 objToWorld = (float3x3)unity_ObjectToWorld;
                float3 exW = normalize(mul(objToWorld, exO));
                float3 eyW = normalize(mul(objToWorld, eyO));
                float3 baseW = normalize(mul(objToWorld, nO)) * side;

                // Lens normal (RainyGlass style): the slope's tangent part of a unit normal,
                // so steep bead edges saturate instead of exploding. Paraboloid beads give a
                // smooth radial ramp: a clear centre and a steep, dark rim.
                float2 slope = float2(hx, hy) * side;
                float2 t = -slope * 1.8;
                float2 nT = t * rsqrt(1.0 + dot(t, t));
                float tilt = length(nT);
                float3 nW = normalize(baseW * sqrt(saturate(1.0 - tilt * tilt)) + exW * nT.x + eyW * nT.y);

                // Pane-space "up": light from the sky lands on the upper face, the lens
                // focuses it into a bright crescent on the lower inside edge.
                float2 upT = float2(dot(exW, float3(0, 1, 0)), dot(eyW, float3(0, 1, 0)));
                upT = upT / max(length(upT), 0.001);
                float lit = dot(nT, upT);

                float sunLen = length(_SunDir.xyz);
                float glint = 0.0;
                if (sunLen > 0.05)
                {
                    float3 sunDir = _SunDir.xyz / sunLen;
                    float3 toEye = normalize(_WorldSpaceCameraPos - i.worldPos);
                    float3 h = normalize(sunDir + toEye);
                    glint = pow(saturate(dot(nW, h)), 220.0) * 4.0;
                }
                // Overcast still gives each bead a tiny catch-light near its top.
                float catchLight = smoothstep(0.55, 0.8, lit) * smoothstep(0.95, 0.7, tilt);
                float rimDark = smoothstep(0.45, 0.92, tilt);           // total internal reflection band
                float caustic = smoothstep(0.15, 0.6, -lit) * (1.0 - rimDark);
                // An inverted lens is dark along its upper edge and bright in the lower
                // crescent. An even rim drew outline rings; a view fresnel on the pane
                // normal whitened every whole bead on a raked windscreen.
                float topShade = saturate(rimDark * saturate(0.6 + lit) + smoothstep(0.1, 0.7, lit) * 0.3);

                float2 suv = i.screen.xy / max(i.screen.w, 0.0001);
                float3 finalColor;
                float alpha;
                if (_Refract > 0.5)
                {
                    // librain-style: the glass shows only the displaced, darkened scene, never
                    // an added colour. A bead is a convex lens (small inverted image of its
                    // surroundings); film smears slightly along its slope and blurs through the
                    // copy's mips, like sheet water in DCS / MSFS.
                    float2 lensView = mul((float3x3)UNITY_MATRIX_V, exW * nT.x + eyW * nT.y).xy;
                    float2 lensUv = -lensView * _Distortion * (3.0 * bead + 0.6 * film)
                        * float2(_ScreenParams.y / _ScreenParams.x, 1.0);
                    float3 body = tex2Dlod(_SceneTex, float4(saturate(suv + lensUv), 0.0, film * 2.5 + bead * 0.4)).rgb;
                    // What a bead mirrors is the blurred scene above it, not a fixed sky colour.
                    float3 env = tex2Dlod(_SceneTex, float4(saturate(suv + float2(0.0, 0.12)), 0.0, 5.0)).rgb;
                    float3 water = body * (1.0 - topShade * 0.5 + caustic * 0.4)
                        + env * catchLight * 0.3 + _SunColor.rgb * glint;
                    finalColor = lerp(body * 0.94, water, bead);
                    alpha = saturate(bead * 0.97 + film * 0.55);
                }
                else
                {
                    // No scene copy: draw only what a clear lens adds, its dark rim and its
                    // highlights. A fog-coloured body read as a sticker on the glass.
                    float3 fog = _FogColor.rgb * _LightLevel * _Tint.rgb;
                    float3 sky = lerp(_FogColor.rgb, float3(1, 1, 1), 0.35) * _LightLevel;
                    float shade = topShade * 0.55;
                    float light = caustic * 0.4 + catchLight * 0.6;
                    finalColor = lerp(fog * 0.35, sky, light / (light + shade + 0.001))
                        + _SunColor.rgb * glint;
                    alpha = bead * saturate(shade + light + glint) + film * 0.08;
                }
                // The simulation already controls how much water rain deposits. Multiplying
                // opacity by rain again made individual light-shower beads disappear.
                // Snow keeps meltwater visible when no rain is wetting the glass.
                alpha *= smoothstep(0.0, 0.12, max(_Intensity, _Snow));
                finalColor = lerp(finalColor, float3(0.70,0.78,0.82) * max(0.08,_LightLevel), saturate(cold * 3.0));
                alpha = max(alpha, cold * 0.65);
                // Flakes are matte white, composited over the water ("over" operator).
                float flakeA = flake * 0.85;
                float3 snowColor = float3(0.9, 0.93, 0.97) * max(0.08, _LightLevel) + _SunColor.rgb * 0.15;
                float outA = flakeA + alpha * (1.0 - flakeA);
                finalColor = lerp(finalColor, snowColor, flakeA / max(outA, 0.001));
                alpha = outA;
                return float4(finalColor, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
