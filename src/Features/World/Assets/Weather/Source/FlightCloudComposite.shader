Shader "Boscali/FlightCloudComposite"
{
    // Draws the reduced-resolution cloud target over the scene at the volume's render queue,
    // so water, cloud and vanilla smoke keep their order. A joint bilateral upsample: each
    // pixel blends the nine nearest cloud texels against the nearest relevant depth, so
    // opaque foreground stays clear and terrain behind visible cloud cannot cut holes in it.
    Properties
    {
        [HideInInspector] _CloudLowResColour ("Cloud colour", 2D) = "black" { }
        [HideInInspector] _CloudLowResDepth ("Cloud depth", 2D) = "black" { }
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Name "CloudComposite"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _CameraDepthTexture;
            sampler2D _CloudLowResColour;
            sampler2D _CloudLowResDepth;
            float4 _CloudLowResSize;

            // The curved Earth seen from high up (HighAltitudeSky): x camera height above the sea (m), y fade 0..1 (0 below 12 km),
            // z column optical depth (the scene fog density times the height, so the far plane meets the backdrop in the same haze), w planet radius.
            float4 _EarthView;
            float4 _EarthHaze; // rgb: the fog colour, linear
            float4 _EarthSun;  // xyz: toward the sun
            float4 _EarthSea;  // rgb: the ocean's deep colour under this light, linear (OceanDressing.CalmDeep)

            struct appdata { float4 vertex : POSITION; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screen : TEXCOORD0;
                float3 world : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screen = ComputeScreenPos(o.pos);
                o.world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                return o;
            }

            // Kasten-Young air mass for a zenith cosine (38 at the horizon).
            float AirMass(float mu)
            {
                mu = saturate(mu);
                return 1.0 / (mu + 0.50572 * pow(max(96.07995 - degrees(acos(mu)), 0.01), -1.6364));
            }

            // Daylight on ground whose up has cosine mu with the sun, relative to the camera's own ground: 1 across a sunlit theatre (so the
            // haze meets the fogged sea at the far plane), darker past the terminator, up to twice as bright toward a dawn the camera has not seen yet.
            float DayRatio(float mu)
            {
                return clamp(lerp(0.12, 1.0, smoothstep(-0.12, 0.08, mu)) / lerp(0.12, 1.0, smoothstep(-0.12, 0.08, _EarthSun.y)), 0.1, 2.0);
            }

            // Past the far plane from high up the skybox drew black below the horizon and the flat world just ended (2026-10-28). The planet
            // instead, premultiplied: a sphere of radius _EarthView.w under the camera, its sea seen through the column haze (air mass at the
            // ground point times _EarthView.z), and above its horizon the limb: the tangent path's Rayleigh glow, white at the rim, deep blue above
            // it, brighter toward the sun and orange along the terminator, translucent so the stars show through.
            float4 EarthBeyond(float3 ray)
            {
                float h = max(_EarthView.x, 1.0), R = _EarthView.w, tau0 = _EarthView.z;
                float3 o = float3(0.0, R + h, 0.0);
                float3 sun = _EarthSun.xyz;
                float B = (R + h) * ray.y;
                float near = h * (2.0 * R + h);
                float disc = B * B - near;
                float3 haze = _EarthHaze.rgb;
                if (B < 0.0 && disc >= 0.0)
                {
                    float t = near / (-B + sqrt(disc));
                    float3 n = normalize(o + ray * t);
                    float T = exp(-tau0 * AirMass(dot(n, -ray)));
                    // Sun glint (2026-11-06): a wind-roughened sea seen from orbit shows a broad bright patch around the sun's mirror point.
                    float3 hv = normalize(sun - ray);
                    float nh = saturate(dot(n, hv)), nv = max(dot(n, -ray), 0.05), a2 = 0.04;
                    float dd = nh * nh * (a2 - 1.0) + 1.0;
                    float fres = 0.02 + 0.98 * pow(1.0 - saturate(dot(-ray, hv)), 5.0);
                    float glint = min(a2 / (3.14159 * dd * dd) * fres / (4.0 * nv), 6.0) * saturate(dot(n, sun));
                    float3 glintColour = float3(1.0, 0.93, 0.80) * glint * 0.35 * T * T;
                    return float4((_EarthSea.rgb * T + haze * (1.0 - T)) * DayRatio(dot(n, sun)) + glintColour, 1.0);
                }
                // Tangent height of a ray over the limb (the camera's own height for a ray going up) and its path through the air in scale heights:
                // the Chapman integral from the camera on, sqrt(2 pi R / H) = 70.7 for the whole pass, half of it for a level ray (erf ~ tanh(1.2 x),
                // sqrt(2 R H) = 319 km); an upward ray takes the air mass, scaled to meet the level value. A faint 25 km tail stands in for multiple scattering.
                bool grazing = B < 0.0;
                float tangent = grazing ? sqrt(max(0.0, (R + h) * (R + h) - B * B)) - R : h;
                float path = grazing ? 35.35 * (1.0 + tanh(1.2 * -B / 319000.0)) : 0.93 * AirMass(ray.y);
                float tau = tau0 * path * (exp(-tangent / 8000.0) + 0.05 * exp(-tangent / 25000.0));
                // The tangent point (closest approach to the planet's centre): the sun there lights this stretch of limb, not the camera's own ground,
                // so from high up at dusk the limb toward the sun still glows while the ground below is dark (2026-10-28: lit by the local fog colour,
                // which vanilla darkens at dusk, the whole limb went black). The hue stays the fog's at a clear day's brightness; a near-black fog
                // (night) carries no hue, so a plain sky blue stands in.
                float mu = dot(normalize(grazing ? o - ray * B : o), sun);
                float lum = dot(haze, float3(0.2126, 0.7152, 0.0722));
                float3 day = lerp(float3(0.22, 0.42, 0.85), haze * (0.45 / max(lum, 0.02)), smoothstep(0.02, 0.12, lum));
                float3 glow = day * 1.25 * (1.0 - exp(-tau * float3(0.45, 1.0, 2.2))) * smoothstep(-0.1, 0.1, mu) * (1.0 + 1.5 * pow(saturate(dot(ray, sun)), 6.0));
                float dusk = exp(-mu * mu / 0.005) * smoothstep(-0.2, 0.0, mu);
                glow = lerp(glow, dot(glow, float3(0.3, 0.5, 0.2)) * float3(1.7, 0.75, 0.32), dusk * 0.6);
                return float4(glow, 1.0 - exp(-tau));
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.screen.xy / i.screen.w;
                float depth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv));
                // A silhouette pixel (a ridge, a tree, a mast against the sky) is part sky after anti-aliasing, but its depth says ground, so the cloud behind it
                // was rejected and the clear-sky colour baked into it stayed: a bright outline a few pixels wide around everything in front of a dark cloud.
                // Where a neighbour 1.5 px away is far behind this pixel, composite the cloud against that neighbour's depth at part strength.
                float ownDepth = depth;
                bool rim = false;
                // Sky and far-horizon pixels cannot satisfy behind > depth * 1.5 + 50.0, so skip the 4 extra depth reads.
                [branch]
                if (depth * 1.5 + 50.0 < _ProjectionParams.z)
                {
                    float2 rimStep = 1.5 / _ScreenParams.xy;
                    float behind = max(
                        max(LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(rimStep.x, 0.0))), LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - float2(rimStep.x, 0.0)))),
                        max(LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(0.0, rimStep.y))), LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - float2(0.0, rimStep.y)))));
                    rim = behind > depth * 1.5 + 50.0;
                    if (rim) depth = behind;
                }
                // Check the 4 bilinear low-res corners first; depth-matched pixels (>96% of 1080p) use 1 hardware bilinear fetch instead of 18 tex2Dlod calls.
                float2 p = uv * _CloudLowResSize.xy - 0.5;
                float2 centre = floor(p + 0.5);
                float2 corner = floor(p);
                float2 uv00 = (corner + float2(0.5, 0.5)) * _CloudLowResSize.zw;
                float2 uv10 = (corner + float2(1.5, 0.5)) * _CloudLowResSize.zw;
                float2 uv01 = (corner + float2(0.5, 1.5)) * _CloudLowResSize.zw;
                float2 uv11 = (corner + float2(1.5, 1.5)) * _CloudLowResSize.zw;
                float2 d00 = tex2Dlod(_CloudLowResDepth, float4(uv00, 0, 0)).rg;
                float2 d10 = tex2Dlod(_CloudLowResDepth, float4(uv10, 0, 0)).rg;
                float2 d01 = tex2Dlod(_CloudLowResDepth, float4(uv01, 0, 0)).rg;
                float2 d11 = tex2Dlod(_CloudLowResDepth, float4(uv11, 0, 0)).rg;
                float p00 = d00.r == d00.g ? min(depth, d00.r) : depth;
                float p10 = d10.r == d10.g ? min(depth, d10.r) : depth;
                float p01 = d01.r == d01.g ? min(depth, d01.r) : depth;
                float p11 = d11.r == d11.g ? min(depth, d11.r) : depth;
                float diff00 = abs(d00.r - p00) / max(1.0, min(d00.r, p00));
                float diff10 = abs(d10.r - p10) / max(1.0, min(d10.r, p10));
                float diff01 = abs(d01.r - p01) / max(1.0, min(d01.r, p01));
                float diff11 = abs(d11.r - p11) / max(1.0, min(d11.r, p11));
                float minQuadDepth = min(min(min(d00.r, p00), min(d10.r, p10)), min(min(d01.r, p01), min(d11.r, p11)));
                float quadDist = smoothstep(20000.0, 50000.0, minQuadDepth);
                float maxDiff = max(max(diff00, diff10), max(diff01, diff11));
                float orbit = _EarthView.y > 0.0 ? smoothstep(16000.0, 32000.0, _EarthView.x) : 0.0;
                bool fastBilinear = !rim && maxDiff < (0.015 + 4.0 * quadDist);
                float4 c = 0.0;
                float total = 1.0, depthSum = minQuadDepth;

                [branch]
                if (fastBilinear)
                {
                    c = tex2Dlod(_CloudLowResColour, float4(uv, 0, 0));
                }
                else
                {
                    float far = smoothstep(15000.0, 60000.0, min(depth, tex2Dlod(_CloudLowResDepth, float4((centre + 0.5) * _CloudLowResSize.zw, 0, 0)).r));
                    float spread = lerp(1.3, 0.6, far * (1.0 - orbit));
                    total = 0.0;
                    depthSum = 0.0;
                    float4 nearest = 0.0;
                    float nearestDifference = 1e9, nearestDepth = depth, tapNear = 1e20, tapFar = 0.0;
                    [unroll]
                    for (int y = -1; y <= 1; y++)
                    {
                        [unroll]
                        for (int x = -1; x <= 1; x++)
                        {
                            float2 texel = centre + float2(x, y);
                            float2 tuv = (texel + 0.5) * _CloudLowResSize.zw;
                            float2 offset = texel - p;
                            float spatial = saturate(1.0 - abs(offset.x)) * saturate(1.0 - abs(offset.y)) + 0.02 * exp(-dot(offset, offset) * spread);
                            float2 texelDepths = tex2Dlod(_CloudLowResDepth, float4(tuv, 0, 0)).rg;
                            float texelDepth = texelDepths.r;
                            float4 sample = tex2Dlod(_CloudLowResColour, float4(tuv, 0, 0));
                            float pixelDepth = texelDepths.r == texelDepths.g ? min(depth, texelDepth) : depth;
                            float difference = abs(texelDepth - pixelDepth) / max(1.0, min(texelDepth, pixelDepth));
                            float distant = smoothstep(20000.0, 50000.0, min(texelDepth, pixelDepth));
                            float w = difference < 0.1 + 4.0 * distant ? spatial / (0.02 + difference * (1.0 - distant)) : 0.0;
                            c += sample * w;
                            total += w;
                            depthSum += min(texelDepth, pixelDepth) * w;
                            if (difference < nearestDifference) { nearestDifference = difference; nearest = sample; nearestDepth = min(texelDepth, pixelDepth); }
                            tapNear = min(tapNear, texelDepth);
                            tapFar = max(tapFar, texelDepth);
                        }
                    }
                    if (total <= 1e-5 && depth >= tapNear && depth <= tapFar) { c = nearest; total = 1.0; depthSum = nearestDepth; }
                    c /= max(1e-5, total);
                }
                // Only cloud behind the silhouette is thinned (2026-10-18): cloud in front of the ridge covers it whole. Thinned everywhere, every
                // ridge hidden in cloud, or seen from inside it, showed through as a thin line.
                if (rim)
                {
                    float cloudDepth = depthSum / max(1e-5, total);
                    c *= lerp(0.65, 1.0, saturate((ownDepth - cloudDepth) / max(1.0, ownDepth * 0.1)));
                }
                // The planet goes behind the cloud in sky pixels, and the last stretch before the far plane fades into it: the clipped sea's edge
                // drew a thin bright line where the world met the backdrop (2026-10-28).
                float beyond = ownDepth >= _ProjectionParams.z * 0.98 ? 1.0 : smoothstep(_ProjectionParams.z * 0.88, _ProjectionParams.z * 0.98, ownDepth);
                // From high up the map's own sea (the ocean disc, its macro tint, its fog) and the backdrop's sea past the far plane disagreed in
                // colour and drew bands across the view (2026-11-06, user screenshot from ~50 km). Sea pixels (a surface within 3 m of sea
                // level) take the backdrop's sea too, with the orbit deck's fade, so the planet is one sea out to the limb.
                if (orbit > 0.0 && beyond < 1.0)
                {
                    float3 viewRay = normalize(i.world - _WorldSpaceCameraPos);
                    float along = ownDepth / max(dot(viewRay, -UNITY_MATRIX_V[2].xyz), 0.02);
                    float surfaceHeight = _EarthView.x + viewRay.y * along;
                    beyond = max(beyond, orbit * (1.0 - smoothstep(1.0, 3.0, surfaceHeight)));
                }
                if (_EarthView.y > 0.0 && beyond > 0.0)
                {
                    float4 earth = EarthBeyond(normalize(i.world - _WorldSpaceCameraPos)) * (_EarthView.y * beyond);
                    c += (1.0 - c.a) * earth;
                }
                if (c.a < 0.002) discard;
                return c;
            }
            ENDHLSL
        }
        // Temporal resolve (drawn by the render pass only). The march moves its samples along every ray each frame; this blends each
        // new frame into what the same cloud point showed before (reprojected along the cloud's own distance), clamped to the range of
        // the new texels around it, so a cloud that moved or appeared leaves no ghost and a still view settles in about ten frames.
        Pass
        {
            Name "CloudResolve"
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex resolveVert
            #pragma fragment resolveFrag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _CloudFreshColour, _CloudLowResDepth, _CloudHistoryTex, _CloudPrevDepth;
            float4 _CloudLowResSize;
            float4x4 _CloudFrustum, _CloudPrevMatrix;
            float4 _CloudCamDelta;
            float4 _CloudChecker; // w: last frame's camera can be reused
            float _CloudHistoryValid;
            float _CloudFlashChange;

            struct rv2f { float4 pos : SV_POSITION; };

            rv2f resolveVert(uint id : SV_VertexID)
            {
                rv2f o;
                float2 p = float2((id << 1) & 2, id & 2);
                o.pos = float4(p * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            float4 ToPerceptualYCoCgA(float4 c)
            {
                float peak = max(c.r, max(c.g, c.b));
                float3 tc = c.rgb / (1.0 + peak);
                float Y = 0.25 * tc.r + 0.5 * tc.g + 0.25 * tc.b;
                float Co = 0.5 * tc.r - 0.5 * tc.b;
                float Cg = -0.25 * tc.r + 0.5 * tc.g - 0.25 * tc.b;
                return float4(Y, Co, Cg, c.a);
            }

            float4 FromPerceptualYCoCgA(float4 ycca)
            {
                float tmp = ycca.x - ycca.z;
                float3 tc = max(0.0, float3(tmp + ycca.y, ycca.x + ycca.z, tmp - ycca.y));
                float peak = min(0.999, max(tc.r, max(tc.g, tc.b)));
                float3 rgb = tc / max(1e-4, 1.0 - peak);
                return float4(rgb, saturate(ycca.w));
            }

            float3 ClipAABB(float3 aabbMin, float3 aabbMax, float3 history)
            {
                float3 halfExt = 0.5 * (aabbMax - aabbMin) + 1e-5;
                float3 mid = 0.5 * (aabbMax + aabbMin);
                float3 offset = history - mid;
                float3 unit = abs(offset / halfExt);
                float maxUnit = max(unit.x, max(unit.y, unit.z));
                return maxUnit > 1.0 ? mid + offset / maxUnit : history;
            }

            // 5-tap Jimenez Catmull-Rom history resampling prevents recursive bilinear blur during camera motion.
            float4 SampleHistoryBicubic(float2 uv)
            {
                float2 samplePos = uv * _CloudLowResSize.xy;
                float2 texPos1 = floor(samplePos - 0.5) + 0.5;
                float2 f = samplePos - texPos1;
                if (max(abs(f.x - 0.5), abs(f.y - 0.5)) > 0.47)
                {
                    float4 center = max(0.0, tex2Dlod(_CloudHistoryTex, float4(uv, 0, 0)));
                    center.a = saturate(center.a);
                    return center;
                }
                float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
                float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
                float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
                float2 w3 = f * f * (-0.5 + 0.5 * f);
                float2 w12 = w1 + w2;
                float2 offset12 = w2 / max(1e-5, w12);
                float2 tc0 = saturate((texPos1 - 1.0) * _CloudLowResSize.zw);
                float2 tc3 = saturate((texPos1 + 2.0) * _CloudLowResSize.zw);
                float2 tc12 = saturate((texPos1 + offset12) * _CloudLowResSize.zw);
                float wT = w12.x * w0.y, wL = w0.x * w12.y, wC = w12.x * w12.y, wR = w3.x * w12.y, wB = w12.x * w3.y;
                float4 c =
                    tex2Dlod(_CloudHistoryTex, float4(tc12.x, tc0.y, 0, 0)) * wT +
                    tex2Dlod(_CloudHistoryTex, float4(tc0.x, tc12.y, 0, 0)) * wL +
                    tex2Dlod(_CloudHistoryTex, float4(tc12.x, tc12.y, 0, 0)) * wC +
                    tex2Dlod(_CloudHistoryTex, float4(tc3.x, tc12.y, 0, 0)) * wR +
                    tex2Dlod(_CloudHistoryTex, float4(tc12.x, tc3.y, 0, 0)) * wB;
                c = max(0.0, c / max(1e-5, wT + wL + wC + wR + wB));
                c.a = saturate(c.a);
                return c;
            }

            // A texel with no history (a camera cut, disocclusion, the strip a roll or a turn brings on screen, the blend switched off)
            // averages its depth-matched 3x3 neighbours so fresh rays settle smoothly with zero grain.
            float4 Spatial(float2 uv, float4 fresh, float own)
            {
                float4 sum = fresh * 4.0;
                float total = 4.0;
                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        if (x == 0 && y == 0) continue;
                        float2 nuv = uv + float2(x, y) * _CloudLowResSize.zw;
                        float d = tex2Dlod(_CloudLowResDepth, float4(nuv, 0, 0)).r;
                        float w = (x == 0 || y == 0 ? 2.0 : 1.0) * step(abs(d - own), 0.12 * min(d, own));
                        sum += tex2Dlod(_CloudFreshColour, float4(nuv, 0, 0)) * w;
                        total += w;
                    }
                }
                return sum / total;
            }

            float4 resolveFrag(rv2f i) : SV_Target
            {
                float2 uv = i.pos.xy * _CloudLowResSize.zw;
                float4 fresh = tex2Dlod(_CloudFreshColour, float4(uv, 0, 0));
                float2 depths = tex2Dlod(_CloudLowResDepth, float4(uv, 0, 0)).rg;
                float3 view = lerp(lerp(_CloudFrustum[0].xyz, _CloudFrustum[1].xyz, uv.x), lerp(_CloudFrustum[2].xyz, _CloudFrustum[3].xyz, uv.x), uv.y);
                // G of the depth target is the foreground cloud's eye depth (or far limit on an empty ray), and view has unit length along the camera axis.
                float4 clip = mul(_CloudPrevMatrix, float4(view * depths.g + _CloudCamDelta.xyz, 1.0));
                float2 previous = clip.xy / max(1e-5, clip.w) * 0.5 + 0.5;
                [branch]
                if (_CloudHistoryValid < 0.5 || _CloudChecker.w < 0.5 || clip.w <= 0.0 || any(previous <= 0.001) || any(previous >= 0.999))
                    return Spatial(uv, fresh, depths.r);

                float screenVel = length((previous - uv) * _CloudLowResSize.xy);
                float camTrans = length(_CloudCamDelta.xyz);
                float disoccluded = 0.0;
                // Disocclusion check against previous-frame depth only when camera translates or rotates meaningfully.
                [branch]
                if (screenVel > 0.20 || camTrans > 0.02)
                {
                    float2 prevD = tex2Dlod(_CloudPrevDepth, float4(previous, 0, 0)).rg;
                    float minPrevScene = prevD.r != prevD.g ? prevD.r : 1e9;
                    float2 dStep = 0.75 * _CloudLowResSize.zw;
                    float2 pd0 = tex2Dlod(_CloudPrevDepth, float4(previous + float2(dStep.x, 0.0), 0, 0)).rg;
                    float2 pd1 = tex2Dlod(_CloudPrevDepth, float4(previous - float2(dStep.x, 0.0), 0, 0)).rg;
                    float2 pd2 = tex2Dlod(_CloudPrevDepth, float4(previous + float2(0.0, dStep.y), 0, 0)).rg;
                    float2 pd3 = tex2Dlod(_CloudPrevDepth, float4(previous - float2(0.0, dStep.y), 0, 0)).rg;
                    if (pd0.r != pd0.g) minPrevScene = min(minPrevScene, pd0.r);
                    if (pd1.r != pd1.g) minPrevScene = min(minPrevScene, pd1.r);
                    if (pd2.r != pd2.g) minPrevScene = min(minPrevScene, pd2.r);
                    if (pd3.r != pd3.g) minPrevScene = min(minPrevScene, pd3.r);

                    float expectedEye = clip.w;
                    float geomDisoccl = 0.0;
                    if (depths.r > minPrevScene * 1.25 + 2.0 && minPrevScene < min(expectedEye, depths.g) * 0.82)
                        geomDisoccl = saturate((min(expectedEye, depths.g) * 0.85 - minPrevScene) / max(1.0, minPrevScene * 0.25));

                    float paraDisoccl = 0.0;
                    if (camTrans > 0.02 && prevD.g < expectedEye * 0.60)
                    {
                        float parallaxPx = (camTrans / max(80.0, prevD.g)) * _CloudLowResSize.y;
                        paraDisoccl = saturate((parallaxPx - 0.35) * 1.5) * saturate((expectedEye - prevD.g) / max(200.0, prevD.g));
                    }

                    disoccluded = max(geomDisoccl, paraDisoccl);
                }
                [branch]
                if (disoccluded > 0.96)
                    return Spatial(uv, fresh, depths.r);

                // Unified 3x3 pass: perceptual YCoCg-A AABB + variance stats AND depth-aware tent denoise for rapid motion.
                float4 fy = ToPerceptualYCoCgA(fresh);
                float4 nMin = fy, nMax = fy, m1 = fy, m2 = fy * fy;
                float count = 1.0;
                float4 spatialSum = fresh * 4.0;
                float spatialWeight = 4.0;
                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        if (x == 0 && y == 0) continue;
                        float2 nuv = uv + float2(x, y) * _CloudLowResSize.zw;
                        float2 nd = tex2Dlod(_CloudLowResDepth, float4(nuv, 0, 0)).rg;
                        float minD = min(nd.r, depths.r);
                        bool anyNonOpaque = (nd.r != nd.g) || (depths.r != depths.g);
                        if (minD < 25000.0 && anyNonOpaque && abs(nd.r - depths.r) > 0.16 * minD) continue;
                        float4 n = tex2Dlod(_CloudFreshColour, float4(nuv, 0, 0));
                        float4 ny = ToPerceptualYCoCgA(n);
                        nMin = min(nMin, ny);
                        nMax = max(nMax, ny);
                        m1 += ny;
                        m2 += ny * ny;
                        count += 1.0;
                        float tent = (x == 0 || y == 0) ? 2.0 : 1.0;
                        spatialSum += n * tent;
                        spatialWeight += tent;
                    }
                }
                float4 mean = m1 / count;
                float4 sigma = sqrt(max(0.0, m2 / count - mean * mean));
                float motion01 = saturate(max(_CloudCamDelta.w, screenVel / 4.5));
                float gamma = lerp(1.15, 0.55, motion01) * (1.0 - 0.45 * disoccluded);
                float slack = lerp(0.0025, 0.0005, motion01);
                float4 low = max(nMin - slack, mean - gamma * sigma - slack);
                float4 high = min(nMax + slack, mean + gamma * sigma + slack);

                float4 rawHistory;
                [branch]
                if (motion01 > 0.015 && disoccluded < 0.35)
                    rawHistory = SampleHistoryBicubic(previous);
                else
                    rawHistory = max(0.0, tex2Dlod(_CloudHistoryTex, float4(previous, 0, 0)));
                float4 hy = ToPerceptualYCoCgA(rawHistory);
                hy.xyz = ClipAABB(low.xyz, high.xyz, hy.xyz);
                hy.w = clamp(hy.w, low.w, high.w);
                float4 history = FromPerceptualYCoCgA(hy);

                float baseBlend = lerp(0.11, 0.65, saturate(max(_CloudCamDelta.w * 0.85, screenVel / 5.0)));
                baseBlend = lerp(baseBlend, 1.0, max(disoccluded, saturate(_CloudFlashChange * 4.0)));
                float4 spatialFresh = spatialSum / spatialWeight;
                float4 current = lerp(fresh, spatialFresh, saturate((baseBlend - 0.20) * 0.90));
                return lerp(history, current, baseBlend);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
