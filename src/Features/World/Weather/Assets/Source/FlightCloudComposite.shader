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
            sampler2D _CloudFreshColour;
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
                float2 rimStep = 1.5 / _ScreenParams.xy;
                float behind = max(
                    max(LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(rimStep.x, 0.0))), LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - float2(rimStep.x, 0.0)))),
                    max(LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(0.0, rimStep.y))), LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - float2(0.0, rimStep.y)))));
                bool rim = behind > depth * 1.5 + 50.0;
                float ownDepth = depth;
                if (rim) depth = behind;
                // The 3x3 cloud texels around this pixel: a Gaussian over distance (which also
                // melts the march's per-texel dither) times a depth match.
                float2 p = uv * _CloudLowResSize.xy - 0.5;
                float2 centre = floor(p + 0.5);
                // Distant cloud is drawn soft: past 15-60 km the kernel widens to the whole 3x3 (about two texels of blur), which melts
                // the far march's coarse steps that otherwise read as hard horizontal slices along the horizon.
                float far = smoothstep(15000.0, 60000.0, min(depth, tex2Dlod(_CloudLowResDepth, float4((centre + 0.5) * _CloudLowResSize.zw, 0, 0)).r));
                // 2026-10-18: near 0.45 -> 0.35, so the kernel spans the 2x2 block whose texels march the four quarters of a step (FlightCloud's stratified dither).
                // High up the clouds are FlightCloud's orbit deck (2026-11-06), a baked texture with no march grain: keep its detail sharp.
                float orbit = _EarthView.y > 0.0 ? smoothstep(16000.0, 32000.0, _EarthView.x) : 0.0;
                // 2026-11-30: the resolve's history averages the march grain out now, so the kernel no longer has to: 0.35 / 0.15 -> 1.3 / 0.6
                // (about a third of the blur), which is most of what made the half-resolution sky look soft.
                float spread = lerp(1.3, 0.6, far * (1.0 - orbit));
                float4 c = 0.0;
                float total = 0.0, depthSum = 0.0;
                // The tap nearest in depth, for a pixel no tap matches within 10 %, and the taps' depth range.
                float4 nearest = 0.0;
                float nearestDifference = 1e9, nearestDepth = depth, tapNear = 1e20, tapFar = 0.0;
                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        // Taps stay one texel apart: spread two apart (bilinear colour, point depth) they disagreed along depth edges and
                        // drew distant cloud as 2-texel blocks on the sea horizon.
                        float2 texel = centre + float2(x, y);
                        float2 tuv = (texel + 0.5) * _CloudLowResSize.zw;
                        float2 offset = texel - p;
                        // 0.45: about one texel of blur. At 1.1 the kernel was so narrow that the dither of nearby cloud came through as speckle.
                        // Bilinear weights (a tent over the four nearest texels) with a faint Gaussian under them, so a pixel whose four are
                        // rejected by depth still finds a match among the nine. The Gaussian alone, tightened for sharpness, was close to
                        // nearest-texel and drew every sloping edge (the planet's limb most of all) as stair steps.
                        float spatial = saturate(1.0 - abs(offset.x)) * saturate(1.0 - abs(offset.y)) + 0.02 * exp(-dot(offset, offset) * spread);
                        float texelDepth = tex2Dlod(_CloudLowResDepth, float4(tuv, 0, 0)).r;
                        float4 sample = tex2Dlod(_CloudLowResColour, float4(tuv, 0, 0));
                        // Only a cloud that hides what is behind it may ignore that depth. A thin sample cut short by terrain is not the sky beside it:
                        // accepted there, it thinned the cloud over the sky along every ridge and the clear sky glowed through as a blue outline.
                        // Empty foreground samples retain their scene depth and must still
                        // be rejected completely, or they dilute the sky into a pale outline.
                        // 2026-11-30: decided on the fresh march's alpha, the one that chose R. The resolved alpha lags it, and where the two
                        // straddled 0.97 every tap was rejected and the sky cut through the cloud as a line along that contour.
                        float pixelDepth = tex2Dlod(_CloudFreshColour, float4(tuv, 0, 0)).a > 0.97 ? min(depth, texelDepth) : depth;
                        float difference = abs(texelDepth - pixelDepth) / max(1.0, min(texelDepth, pixelDepth));
                        // The depth match exists to keep cloud off foreground edges (an aircraft, a near ridge). Tens of kilometres out there are
                        // none: there it only split cloud from the hazed sea or far plane beside it and turned every distant outline, and the
                        // whole deck seen from the stratosphere, into half-resolution blocks. It lets go from 20 km and is gone by 50.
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
                // Near the horizon a grazing surface changes depth by more than 10 % from one row to the next (sea 72 km under sky at the
                // 80 km far plane, 61 km a row lower), so the first sea row matched no tap, was discarded and drew the sea unhazed: thin bright
                // segments along the horizon under storm decks (2026-10-19). Take the nearest tap where the pixel lies inside the taps' depth
                // range (a surface running on through it); a silhouette in front of every tap (an aircraft, a mast) still rejects the cloud behind.
                if (total <= 1e-5 && depth >= tapNear && depth <= tapFar) { c = nearest; total = 1.0; depthSum = nearestDepth; }
                c /= max(1e-5, total);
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

            sampler2D _CloudFreshColour, _CloudLowResDepth, _CloudHistoryTex;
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

            float4 resolveFrag(rv2f i) : SV_Target
            {
                float2 uv = i.pos.xy * _CloudLowResSize.zw;
                float4 fresh = tex2Dlod(_CloudFreshColour, float4(uv, 0, 0));
                if (_CloudHistoryValid < 0.5 || _CloudChecker.w < 0.5) return fresh;
                float4 low = fresh, high = fresh;
                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        if (x == 0 && y == 0) continue;
                        float4 n = tex2Dlod(_CloudFreshColour, float4(uv + float2(x, y) * _CloudLowResSize.zw, 0, 0));
                        low = min(low, n);
                        high = max(high, n);
                    }
                }
                float3 view = lerp(lerp(_CloudFrustum[0].xyz, _CloudFrustum[1].xyz, uv.x), lerp(_CloudFrustum[2].xyz, _CloudFrustum[3].xyz, uv.x), uv.y);
                // G of the depth target is the cloud's eye depth (the far limit on an empty ray), and view has unit length along the camera axis.
                float4 clip = mul(_CloudPrevMatrix, float4(view * tex2Dlod(_CloudLowResDepth, float4(uv, 0, 0)).g + _CloudCamDelta.xyz, 1.0));
                float2 previous = clip.xy / clip.w * 0.5 + 0.5;
                if (clip.w <= 0.0 || any(previous < 0.0) || any(previous > 1.0)) return fresh;
                float4 history = clamp(tex2Dlod(_CloudHistoryTex, float4(previous, 0, 0)), low, high);
                // A lightning flash is light arriving now: it must not fade in over ten frames.
                return lerp(history, fresh, lerp(0.12, 1.0, saturate(_CloudFlashChange * 4.0)));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
