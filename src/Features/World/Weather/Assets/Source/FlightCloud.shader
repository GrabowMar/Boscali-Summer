Shader "Boscali/FlightCloud"
{
    Properties
    {
        _CloudDensity ("Density", Range(0,2)) = 1
        [HideInInspector] _CloudPhaseMask ("Checker Sample Phases", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }

        HLSLINCLUDE
        #include "UnityCG.cginc"

        sampler2D _CameraDepthTexture;
        sampler2D _WeatherMapTex;
        sampler2D _WeatherProfileTex;
        sampler2D _WeatherFarMapTex;
        sampler2D _WeatherFarProfileTex;
        // Conservative empty space over the near map (CloudMaps.Envelope), point sampled.
        sampler2D _WeatherEnvelopeTex;
        float _WeatherEnvelopeOn;
        sampler3D _CloudNoiseTex;
        Texture3D _CloudDetailTex;
        SamplerState sampler_CloudDetailTex;
        Texture2D _CloudSteerTex;
        SamplerState sampler_CloudSteerTex;
        sampler2D _CloudPhaseMask;
        float4 _CloudPhaseMask_TexelSize;
        float _CloudDebugMode;
        float3 _CloudWorldOffset, _CloudCameraForward, _CloudSunDirection, _CloudCameraPos;
        float3 _CloudSunColor, _CloudAmbientColor, _CloudGroundColor, _CloudFogColor;
        float2 _CloudWindOffset, _CloudAltitudeBounds, _CloudHeroBounds;
        float _CloudSteps, _CloudFarSteps, _WeatherMapSpan, _WeatherFarSpan;
        float _CloudBase;
        float _CloudAirExtinction;
        // The AtmosphericHaze setting, 0..1 (global, WeatherManager.Visuals); 0 keeps the native look.
        float _CloudHaze;
        // Lightning flash envelope, 0..1 (LightningDirector.FlashNow).
        float _CloudFlash;
        float4 _CloudFlashA, _CloudFlashB;
        // Expanding blast holes in global metres; Core.Math.CloudClearance is the CPU mirror.
        float _CloudBlastCount;
        float4 _CloudBlastA[4], _CloudBlastB[4];

        float BlastCloudKeep(float3 g)
        {
            float keep = 1.0;
            [loop] for (int i = 0; i < min(4, (int)_CloudBlastCount); i++)
            {
                float radius = _CloudBlastA[i].w, edge = _CloudBlastB[i].y;
                float boundary = smoothstep(max(0.0, radius - edge), radius + edge, length(g - _CloudBlastA[i].xyz));
                keep *= 1.0 - saturate(_CloudBlastB[i].x) * (1.0 - boundary);
            }
            return keep;
        }
        // The weather tape (BakedTape, uploaded by TapeTexture): every per-sample low genus and thin layer column comes from it.
        // RGBAFloat, _TapeInfo.x texels by 11 rows, point sampled and lerped by hand along s (TapeRow). Rows 0-2 hold the low
        // genus, 3-6 the middle layer, 7-10 the high layer; SkyColumns.GpuRow / GpuChannel say which column sits where.
        // ShapeProfile / ShapeFootprint / BaseGate match CloudShape.cs. Change both together.
        sampler2D _TapeTex;
        float4 _TapeInfo;   // x = texel count, y = 1 / texel count, z = 1 / texel metres
        float4 _TapeFrame;  // xy = tape axis u (unit, toward upwind), z = meander amplitude (m), w = meander wavelength (m)
        float4 _TapeFrame2; // x = meander phase, y = D, the tape offset at the map origin (m), z = spacing of the cloud-street rows (m), w = their phase
        float4 _TapeChord;  // x,y = middle layer chord y0,y1 (m); z,w = high layer chord y0,y1
        float4 _TapeFlags;  // x = a middle layer exists on the tape, y = a high layer exists, z = the tape is one texel (read _TapeConstLow)
        float4 _TapeConstLow0, _TapeConstLow1, _TapeConstLow2; // rows 0-2 of a one-texel tape: live play reads these instead of the texture
        // The noise decorrelation of this tape (NoiseXform.cs): per noise layer cos, sin, offset x, offset z. Every tap of the shared noise
        // volume reads the position NoiseXZ gives it; none divides a raw world coordinate (a source scan and a grep prove it).
        float4 _NoiseXf0, _NoiseXf1, _NoiseXf2, _NoiseXf3, _NoiseXf4, _NoiseXf5;
        float2 _CloudWindDir;
        // Radians one screen pixel spans: sets the noise level of detail by footprint.
        float _CloudPixelAngle;
        // The horizon deck: an analytic cloud plane continuing the weather past the march, at the tape's fixed deck altitude (BakedTape.DeckAltitude).
        float _HorizonDeck;
        // The curved Earth seen from high up (HighAltitudeSky): x camera height above the sea (m), y fade 0..1 (0 below 12 km), z column optical depth, w planet radius (m).
        float4 _EarthView;
        // Set-piece storms: xy position, z heading (radians), w kind; B: size, top,
        // strength, extent. Static scenery the weather state builds up or lets decay.
        float4 _HeroA[5];
        float4 _HeroB[5];
        // Console fog bank over sea and valleys, 0..1.
        float _FogBank;
        float4 _CloudEye; // centre x/z, radius, faded strength
        float _HeroCount;

        // 0..1 how deep the camera is inside cloud: near-field density and wisps.
        // Reduced-resolution march: world view rays through the screen corners (rows:
        // bottom-left, bottom-right, top-left, top-right) and the target size (w, h, 1/w, 1/h).
        float4x4 _CloudFrustum;
        float4 _CloudLowResSize;

        // Pixel footprint of the current march sample in metres: noise is filtered to it,
        // and to the step length, so sparse samples never pick out single speckles.
        static float gFoot = 0.0;
        // Half the altitude a far march step spans: thin layers average over it instead of
        // being hit or missed by whole steps (the source of banding on distant decks).
        static float gVert = 0.0;
        // Set-pieces this ray passes near; the rest are never evaluated along it.
        static uint gHeroMask = 0u;
        static bool gHeroOnly = false;
        // The primary sample leaves the set-pieces out (MarchSky's ordinary stream past 2 km: they have their own).
        static bool gNoHero = false;
        // Dominant density body's own normalized height. Capture after the primary sample;
        // subsequent shadow-density samples overwrite it. Empty samples always reset it.
        static float gLocalLightingHeight = 0.0;
        // Round 6: how much a lit sample belongs to a smooth deck (the low layer won the sample and its genus is a sheet), 0 elsewhere. Captured like the height.
        static float gDeckSheet = 0.0;
        // 2026-10-28: sky-light occlusion of the eroded gaps between billows (HDRP erosion occlusion, via jiaozi158/UnityVolumetricCloudsURP,
        // MIT), 1 = open. Captured like the height; lighting only, so CloudBodies has no twin.
        static float gErodeAO = 1.0;
        // The low-genus row of the sample being shaded. A primary sample fetches its own; the sun taps of that march sample
        // (gLowReuse, set by MarchSky) reuse it: they lie within 1.5 km and a ramp is at least 12 km wide.
        static bool gLowValid = false;
        static bool gLowReuse = false;

        // Near march limit: beyond it the far map's level of detail takes over.
        // The weather map profiles: the cloud-base byte spans 0-4096 m (CloudMaps.BaseRange); the structure
        // tops 0-16000 m (CloudMaps.VolumeTop).
        #define CLOUD_BASE_RANGE 4096.0
        // Cloud streets (StreetMath.cs): the body field is stretched along the wind by 1 + STREET_STRETCH * Streets, and rows of
        // amplitude STREET_ROW_AMP * Streets run across it.
        #define STREET_STRETCH 3.0
        #define STREET_ROW_AMP 0.45
        #define CLOUD_NEAR_LIMIT 45000.0
        #define CLOUD_FAR_LIMIT 220000.0
        // Thin layers and the horizon deck reach this far along sky pixels; haze hides the rest.
        #define CLOUD_HORIZON_LIMIT 1200000.0
        #define CLOUD_HORIZON_FADE 450000.0

        // A 16-bit map height (CloudMaps.Word, CloudBodies.Word): high byte in the old channel, low byte in a spare one. Linear in both,
        // so bilinear filtering and the near/far blend stay exact. One byte was 16 m of base and 63 m of top: smooth bases came out as
        // flat terraces with straight edges along the map texels (2026-10-18).
        float MapWord(float high, float low) { return (high * 65280.0 + low * 255.0) / 65535.0; }

        // The near map covers the flight domain; the coarse far map continues the same
        // field to the horizon. They agree in their overlap, so a short band blends them.
        bool SampleWeather(float2 xz, out float4 weather, out float4 profile, out float farShare)
        {
            float2 nearUv = xz / _WeatherMapSpan + 0.5;
            float2 farUv = xz / _WeatherFarSpan + 0.5;
            float2 nearEdge = min(nearUv, 1.0 - nearUv);
            float2 farEdge = min(farUv, 1.0 - farUv);
            float nearWeight = smoothstep(0.0, 0.04, min(nearEdge.x, nearEdge.y));
            float farFade = smoothstep(0.0, 0.08, min(farEdge.x, farEdge.y));
            farShare = 1.0 - nearWeight;
            weather = 0.0;
            profile = 0.0;
            if (farFade <= 0.0) return false;
            if (nearWeight >= 1.0)
            {
                weather = tex2Dlod(_WeatherMapTex, float4(nearUv, 0, 0));
                profile = tex2Dlod(_WeatherProfileTex, float4(nearUv, 0, 0));
                return true;
            }
            float4 farWeather = tex2Dlod(_WeatherFarMapTex, float4(farUv, 0, 0));
            float4 farProfile = tex2Dlod(_WeatherFarProfileTex, float4(farUv, 0, 0));
            // Coverage fades toward the far edge; heights stay put so the fade thins
            // the cloud instead of lowering it into the ground. (g carries the top's low byte since 2026-10-18.)
            farWeather.rb *= farFade;
            if (nearWeight <= 0.0) { weather = farWeather; profile = farProfile; return true; }
            weather = lerp(farWeather, tex2Dlod(_WeatherMapTex, float4(nearUv, 0, 0)), nearWeight);
            profile = lerp(farProfile, tex2Dlod(_WeatherProfileTex, float4(nearUv, 0, 0)), nearWeight);
            return true;
        }

        #define NOISE_LOW 0
        #define NOISE_MID 1
        #define NOISE_HIGH 2
        #define NOISE_HORIZON 3
        #define NOISE_MID_ALIGNED 4
        #define NOISE_HIGH_ALIGNED 5

        float4 NoiseXf(int layer)
        {
            if (layer == 0) return _NoiseXf0;
            if (layer == 1) return _NoiseXf1;
            if (layer == 2) return _NoiseXf2;
            if (layer == 3) return _NoiseXf3;
            if (layer == 4) return _NoiseXf4;
            return _NoiseXf5;
        }

        // Where the noise volume is read for a position: TapeFrame.NoiseXZ in BakedTape.cs is the twin. The aligned layers (streak taps)
        // carry no rotation, so a stretch along the wind stays along the wind.
        float2 NoiseXZ(float2 xz, int layer)
        {
            float4 t = NoiseXf(layer);
            return float2(t.x * xz.x - t.y * xz.y + t.z, t.y * xz.x + t.x * xz.y + t.w);
        }

        // A world position as the point the low volume's noise is read at: (NoiseXZ(x, z), y).
        float3 NoiseG(float3 g, int layer)
        {
            float2 n = NoiseXZ(g.xz, layer);
            return float3(n.x, g.y, n.y);
        }

        // Smooth two-channel value noise from an integer hash (SmoothNoise.cs is the twin; change both together). The look pass's warps need a bounded
        // slope, which the noise volume's fine octaves cannot give (they folded the warped coordinate over a third of the plane).
        #define SALT_BEND 0x1B3Du
        #define SALT_CURL 0x2C57u
        #define SALT_MEANDER 0x3E91u
        #define SALT_LOBE_A 0x4A05u
        #define SALT_LOBE_B 0x5D73u
        #define SALT_CELL_A 0x6A11u
        #define SALT_CELL_B 0x6A22u
        #define SALT_CELL_C 0x6A33u
        #define SALT_CELL_S 0x6A44u
        #define SALT_STREAK_WIDTH 0x7A10u
        #define SALT_STREAK_A 0x7A21u
        #define SALT_STREAK_B 0x7A32u
        #define SALT_STREAK_SEG 0x7A43u
        #define SALT_ROWS 0x8B15u
        #define SALT_MESO 0x9D41u
        #define SALT_DECK_A 0x9C21u
        #define SALT_DECK_B 0x9C32u

        uint SmoothHash(int x, int z, uint salt)
        {
            uint h = (uint)x * 0x27D4EB2Fu + (uint)z * 0x165667B1u + salt * 0x9E3779B1u;
            h ^= h >> 15; h *= 0x85EBCA6Bu;
            h ^= h >> 13; h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }

        float2 SmoothNoise2(float2 uv, uint salt)
        {
            float2 f = floor(uv);
            int2 i = (int2)f;
            float2 t = uv - f;
            t = t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
            uint h00 = SmoothHash(i.x, i.y, salt), h10 = SmoothHash(i.x + 1, i.y, salt);
            uint h01 = SmoothHash(i.x, i.y + 1, salt), h11 = SmoothHash(i.x + 1, i.y + 1, salt);
            const float k = 1.0 / 65535.0;
            float2 v00 = float2(h00 & 0xFFFFu, h00 >> 16) * k, v10 = float2(h10 & 0xFFFFu, h10 >> 16) * k;
            float2 v01 = float2(h01 & 0xFFFFu, h01 >> 16) * k, v11 = float2(h11 & 0xFFFFu, h11 >> 16) * k;
            return lerp(lerp(v00, v10, t.x), lerp(v01, v11, t.x), t.y);
        }

        // Cloud streets (StreetMath.Compress, Rows and Body are the twins). The share of the along-wind coordinate removed before the
        // noise is read, the 0..1 rows across the wind (the broad noise bends them) and the body value with the rows added.
        float StreetCompress(float streets)
        {
            float k = STREET_STRETCH * streets;
            return k / (1.0 + k);
        }

        float StreetRows(float across, float wobble)
        {
            return 0.5 + 0.5 * sin(6.2831853 * across / _TapeFrame2.z + _TapeFrame2.w + wobble);
        }

        float StreetBody(float body, float streets, float rows)
        {
            return saturate(body + streets * STREET_ROW_AMP * (rows - 0.5));
        }

        float LodFor(float foot, float period);
        float LadderMix(float raw0, float raw1, float w, float mean);

        // Individual cloud bodies: cellular noise at non-integer scales (so the 64^3
        // tile never visibly repeats), in [0, 1]. Coverage thresholds it into separate
        // clouds with sky between them, the way broken and scattered decks really look.
        // The raw weighted sum of the three lobe taps at one lobe size (mean about 0.5), before the remap.
        // Lobe dropout and amplitude variance from the broad tap's lobe (B) and erosion (G) channels (SlabMath.LobeKeep is the twin): a lobe-channel value under 0.38
        // removes the lobe (0.40 stays inside the hole), over 0.56 keeps it; the erosion channel scales the rest by 0.5-1.4; 1.475 restores the mean.
        float LobeKeep(float lobe, float erosion)
        {
            return lerp(0.40, 1.0, smoothstep(0.38, 0.56, lobe)) * lerp(0.5, 1.4, smoothstep(0.3, 0.7, erosion)) * 1.475;
        }

        float BodiesRaw(float3 ng, float scale, float lod)
        {
            float period = scale * 4.0;
            float a = tex3Dlod(_CloudNoiseTex, float4(ng.xz / period, ng.y / (period * 0.9), lod)).b;
            float4 bt = tex3Dlod(_CloudNoiseTex, float4(float2(ng.z, -ng.x) / (period * 2.73) + 0.37,
                ng.y / (period * 2.1), lod));
            float b = bt.r;
            // Lobe size varies inside a group (SlabMath.LobeSmall): where the slow field b is high a second, smaller lobe tap (0.6, turned 37 degrees) takes over.
            float fineMix = smoothstep(0.46, 0.60, b);
            if (fineMix > 0.0)
            {
                float2 nrp = float2(ng.x * 0.8 + ng.z * 0.6, ng.z * 0.8 - ng.x * 0.6);
                float pf = period * 0.6;
                float a2 = tex3Dlod(_CloudNoiseTex, float4(nrp / pf + float2(0.29, 0.17), ng.y / (period * 0.9), max(lod, LodFor(gFoot, pf)))).b;
                a = LadderMix(a, a2, fineMix, 0.5);
            }
            a *= LobeKeep(bt.b, bt.g);
            float c = tex3Dlod(_CloudNoiseTex, float4(ng.xz / (period * 0.29) + float2(0.17, 0.61),
                ng.y / (period * 0.24), max(lod, LodFor(gFoot, period * 0.29)))).b;
            return a * 0.65 + b * 0.15 + c * 0.20;
        }

        float BodiesRemap(float raw)
        {
            return saturate((raw - 0.22) * 2.5);
        }

        float Bodies(float3 ng, float scale, float lod)
        {
            return BodiesRemap(BodiesRaw(ng, scale, lod));
        }

        // The feature-size ladders (Ladder.cs): sqrt(2) steps, 700 m lobes and 250 m periods.
        float LobeMetres(float rung) { return 700.0 * exp2(0.5 * rung); }
        float PeriodMetres(float rung) { return 250.0 * exp2(0.5 * rung); }
        // The edge texture follows the lobe: clamp(0.9 * lobe, 600, 2500) / 1250 (Ladder.EdgeScale).
        float EdgeScale(float lobeMetres) { return clamp(0.9 * lobeMetres, 600.0, 2500.0) / 1250.0; }

        // A fractional rung index to (lower rung, weight of the next one): w = smoothstep(0.35, 0.65, frac).
        float2 LadderSplit(float index)
        {
            float r0 = floor(index);
            return float2(r0, smoothstep(0.35, 0.65, index - r0));
        }

        // Two raw values mixed at w with the contrast kept (Ladder.Mix). Outside 0.02 < w < 0.98 one rung decides.
        float LadderMix(float raw0, float raw1, float w, float mean)
        {
            if (w <= 0.02) return raw0;
            if (w >= 0.98) return raw1;
            return mean + (lerp(raw0, raw1, w) - mean) * rsqrt((1.0 - w) * (1.0 - w) + w * w);
        }

        // Bodies at a lobe rung index: one call in steady state, two inside a ramp (CloudBodies.BodiesLadder is the twin).
        // Noise is never sampled at a scale that varies in space or time: the scale is the rung's lobe.
        float BodiesLadder(float3 ng, float rungIndex, float lod)
        {
            float2 sp = LadderSplit(rungIndex);
            float raw0 = 0.0, raw1 = 0.0;
            if (sp.y < 0.98) raw0 = BodiesRaw(ng, LobeMetres(sp.x), lod);
            if (sp.y > 0.02) raw1 = BodiesRaw(ng, LobeMetres(sp.x + 1.0), lod);
            return BodiesRemap(LadderMix(raw0, raw1, sp.y, 0.5));
        }

        // Coverage remap: `cover` of the sky becomes cloud, the rest stays clear. Near full
        // cover the deck closes but keeps its lumps.
        float CoverMask(float body, float cover)
        {
            float open = saturate((body - (1.0 - cover)) / max(0.18, cover));
            return lerp(open, max(open, 0.55 + body * 0.45), smoothstep(0.82, 1.0, cover));
        }

        // Mip level for a noise feature of `period` metres (one 64-texel tile) seen with a
        // pixel footprint of `foot` metres: filters instead of aliasing into speckle.
        float LodFor(float foot, float period)
        {
            return clamp(log2(max(1.0, foot * 64.0 / period)), 0.0, 5.0);
        }

        // Fraction of the current far step's altitude window [y - gVert, y + gVert] that lies
        // inside [y0, y1]: the vertical average of a thin layer along a long step.
        float LayerOverlap(float y, float y0, float y1)
        {
            return max(0.0, min(y + gVert, y1) - max(y - gVert, y0)) / (2.0 * gVert);
        }

        // ---- the weather tape ---------------------------------------------------------------------
        // Position along the tape of a map point: TapeFrame.S in BakedTape.cs is the twin.
        float TapeS(float2 xz)
        {
            if (_TapeFrame.z == 0.0) return dot(xz, _TapeFrame.xy) + _TapeFrame2.y; // no meander: skip the sines
            float across = -xz.x * _TapeFrame.y + xz.y * _TapeFrame.x;
            float f = 6.2831853 * across / _TapeFrame.w + _TapeFrame2.x;
            float meander = _TapeFrame.z * (sin(f) + 0.35 * sin(2.1 * f)) / 1.35;
            return dot(xz, _TapeFrame.xy) + _TapeFrame2.y + meander;
        }

        // The one accessor to the tape texture: row `row` at position s, lerped by hand between the two nearest texels
        // (TapeSampler.At on the CPU reads the same numbers). s clamps to the ends.
        float4 TapeRow(float row, float s)
        {
            float u = s * _TapeInfo.z - 0.5;
            float fl = floor(u);
            float last = _TapeInfo.x - 1.0;
            float i0 = clamp(fl, 0.0, last);
            float i1 = clamp(fl + 1.0, 0.0, last);
            float v = (row + 0.5) / 11.0;
            float4 a = tex2Dlod(_TapeTex, float4((i0 + 0.5) * _TapeInfo.y, v, 0, 0));
            if (i0 == i1) return a;
            float4 b = tex2Dlod(_TapeTex, float4((i1 + 0.5) * _TapeInfo.y, v, 0, 0));
            return lerp(a, b, u - fl);
        }

        // Row 2 of the tape at s (Streets, HorizonCover, HorizonDepth in z, w): the horizon deck's cover and depth. A one-texel tape reads the bound constant.
        float4 TapeDeckRow(float s) { return _TapeFlags.z > 0.5 ? _TapeConstLow2 : TapeRow(2.0, s); }

        // The share of the deck the march did not reach (spec 7.3): the deck's chord [t0, t1] is the deck plane thickened to its depth along the ray;
        // 0 while the whole chord lies inside 220 km, 1 once it starts beyond it. Needs rayY != 0. The density check probes this function.
        float DeckWeight(float roY, float rayY, float hd)
        {
            float yb = _HorizonDeck - 0.4 * hd, yt = _HorizonDeck + 0.6 * hd;
            float ta = (yb - roY) / rayY, tb = (yt - roY) / rayY;
            float t0 = max(0.0, min(ta, tb)), t1 = max(ta, tb);
            float hw = 0.5 * max(t1 - t0, 0.25 * CLOUD_FAR_LIMIT);
            return saturate((0.5 * (t0 + t1) + hw - CLOUD_FAR_LIMIT) / (2.0 * hw));
        }

        struct LowRow
        {
            float lobeRung, puffDepth, baseSharp, baseWobble;
            float dome, billow, anvil, deckDepth;
            float deckSmooth, streets, horizonCover, horizonDepth;
        };

        // Rows 0-2: the low genus at position s. Smoothness fades lobes into a sheet; shape formulas match CloudShape.cs.
        LowRow TapeLow(float s)
        {
            float4 r0, r1, r2;
            if (_TapeFlags.z > 0.5) { r0 = _TapeConstLow0; r1 = _TapeConstLow1; r2 = _TapeConstLow2; }
            else { r0 = TapeRow(0.0, s); r1 = TapeRow(1.0, s); r2 = TapeRow(2.0, s); }
            LowRow o;
            o.lobeRung = r0.x; o.puffDepth = r0.y; o.baseSharp = r0.z; o.baseWobble = r0.w;
            o.dome = r1.x; o.billow = r1.y; o.anvil = r1.z; o.deckDepth = r1.w;
            o.deckSmooth = r2.x; o.streets = r2.y; o.horizonCover = r2.z; o.horizonDepth = r2.w;
            return o;
        }

        static LowRow gLow;

        struct LayerRow
        {
            float baseY, thick, cover, periodRung;
            float softness, detail, strength, cells;
            float ripples, streaks, veil, curl;
            float aspect, rippleWave;
        };

        // Rows 3-6 (layer 0, the middle layer) or 7-10 (layer 1, the high layer) at position s.
        LayerRow TapeLayer(float s, float layer)
        {
            float first = layer < 0.5 ? 3.0 : 7.0;
            float4 r0 = TapeRow(first, s), r1 = TapeRow(first + 1.0, s), r2 = TapeRow(first + 2.0, s), r3 = TapeRow(first + 3.0, s);
            LayerRow o;
            o.baseY = r0.x; o.thick = r0.y; o.cover = r0.z; o.periodRung = r0.w;
            o.softness = r1.x; o.detail = r1.y; o.strength = r1.z; o.cells = r1.w;
            o.ripples = r2.x; o.streaks = r2.y; o.veil = r2.z; o.curl = r2.w;
            o.aspect = r3.x; o.rippleWave = r3.y;
            return o;
        }

        // The console fog bank as a constant layer (-30..330 m): a veil with a little streaking.
        LayerRow FogRow()
        {
            LayerRow o;
            o.baseY = -30.0; o.thick = 360.0; o.cover = _FogBank; o.periodRung = 7.0;
            o.softness = 0.5; o.detail = 0.7; o.strength = 0.55; o.cells = 0.0;
            o.ripples = 0.0; o.streaks = 0.15; o.veil = 0.85; o.curl = 0.0;
            o.aspect = 1.6; o.rippleWave = 0.0;
            return o;
        }


        float4 SampleSteer(float2 nxz, float scale, float lod)
        {
            return _CloudSteerTex.SampleLevel(sampler_CloudSteerTex, nxz / scale, lod);
        }

        // Cauliflower erosion for the set-pieces: smooth macro Worley domes with subtle curl warp
        // so CloudCacheShape stores silky silhouettes without voxel aliasing (fine erosion happens in CloudBody).
        float Billow(float3 g, float lod)
        {
            float3 ng = NoiseG(g, NOISE_LOW);
            ng.xz += (SampleSteer(ng.xz, 28000.0, lod).ba - 0.5) * 420.0;
            float a = tex3Dlod(_CloudNoiseTex, float4(ng.xz / 12000.0 + 0.43, ng.y / 10000.0 + 0.11, lod)).b;
            float b = tex3Dlod(_CloudNoiseTex, float4(float2(ng.z, -ng.x) / 4600.0 + 0.71, ng.y / 3800.0 + 0.57, lod)).b;
            return saturate((a * 0.64 + b * 0.36 - 0.22) * 2.5);
        }

        // Turns a smooth set-piece envelope into a lumpy cumuliform surface.
        float Erode(float shape, float3 g, float lod)
        {
            return saturate((shape * 1.30 - (1.0 - Billow(g, lod)) * 0.46) / 0.84);
        }

        float HeroNoise(float3 g, float scale, float lod)
        {
            float3 ng = NoiseG(g, NOISE_LOW);
            return tex3Dlod(_CloudNoiseTex, float4(ng.xz / scale + 0.17, ng.y / (scale * 0.8) + 0.23, lod)).r;
        }

        // Bounding circle of a set-piece on the ground (xy centre, z radius). Mirrored by
        // each shape's early-out, so a ray culled here never misses cloud.
        float3 HeroReach(float4 a, float4 b)
        {
            float2 dir = float2(cos(a.z), sin(a.z));
            if (a.w < 0.5)
            {
                // Squall line: u along the line, v ahead of it (from -extent-7 km to +10 km).
                float2 ahead = float2(dir.y, -dir.x);
                float lengthHalf = b.x + 9000.0, depthHalf = (b.w + 17000.0) * 0.5;
                return float3(a.xy + ahead * (10000.0 - depthHalf), sqrt(lengthHalf * lengthHalf + depthHalf * depthHalf));
            }
            if (a.w < 1.5) return float3(a.xy, max(b.w * 2.8, b.x * 1.4 + 4000.0) + 1000.0);
            if (a.w < 2.5) return float3(a.xy, b.x + b.w * 4.0);
            float lengthHalf = b.w + 1.5 * b.x;
            return float3(a.xy + dir * b.w, sqrt(lengthHalf * lengthHalf + b.x * b.x));
        }

        // A squall line: towering convective turrets behind a 3-tier undercut arcus shelf cloud
        // with smooth macro whale's-mouth underside turbulence ahead of the gust front.
        float ShelfLine(float3 g, float4 a, float4 b, float lod)
        {
            float2 along = float2(cos(a.z), sin(a.z));
            float2 ahead = float2(along.y, -along.x);
            float2 d = g.xz - a.xy;
            float u = dot(d, along), v = dot(d, ahead);
            const float shelfReach = 7000.0;
            if (abs(u) > b.x + 9000.0 || v < -b.w - 7000.0 || v > shelfReach + 3000.0 || g.y > b.y + 1500.0) return 0.0;
            float3 ng = NoiseG(g, NOISE_LOW);
            float4 steer = SampleSteer(ng.xz, 30000.0, lod);
            float n = HeroNoise(g, 26000.0, lod);
            float n2 = HeroNoise(g + 911.0, 6500.0, lod);
            float n3 = HeroNoise(g + 317.0, 4200.0, lod);
            float uW = u + (steer.b - 0.5) * 1400.0;
            float taper = 1.0 - smoothstep(b.x * 0.55, b.x + 7000.0 * n, abs(uW));
            // Towering convective crests along the squall core boosted by thermal plumes.
            float crest = 0.70 + 0.30 * saturate(n * 0.65 + steer.r * 0.35);
            float stormTop = b.y * crest;
            float mass = (1.0 - smoothstep(stormTop - 1350.0, stormTop + 350.0, g.y)) * smoothstep(1150.0, 1550.0, g.y) *
                smoothstep(-b.w - 5000.0 * n, -b.w * 0.52, v) * (1.0 - smoothstep(-650.0, 550.0, v)) *
                smoothstep(0.26, 0.54, n * 0.55 + n2 * 0.45 + 0.20);
            float f = saturate(v / shelfReach);
            float bottom = 420.0 + 230.0 * f + (n2 - 0.5) * 160.0 + (steer.a - 0.5) * 110.0;
            float top = bottom + 220.0 + pow(1.0 - f, 0.78) * 3350.0;
            float reach = shelfReach * (0.80 + 0.35 * n + 0.14 * (steer.r - 0.5));
            float inShelf = smoothstep(-450.0, 0.0, v) * (1.0 - smoothstep(reach - 650.0, reach, v)) *
                smoothstep(bottom - 50.0, bottom + 110.0, g.y) * (1.0 - smoothstep(top - 360.0, top, g.y));
            // Three crisp arcus shelf terraces + smooth macro whale's-mouth underside.
            float wavePhase = (g.y + (n - 0.5) * 1300.0 + v * 0.10 + (n3 - 0.5) * 320.0) * 0.0085;
            float tiers = 0.80 + 0.20 * sin(wavePhase);
            float whaleMouth = lerp(1.0, 0.68 + 0.50 * n3, (1.0 - smoothstep(bottom, bottom + 650.0, g.y)) * smoothstep(0.10, 0.65, f));
            float shelf = inShelf * lerp(1.0, tiers, smoothstep(0.20, 0.90, f)) * whaleMouth *
                smoothstep(0.28, 0.52, n2 * 0.5 + n * 0.5 + 0.08);
            gLocalLightingHeight = shelf * 0.74 > mass * 0.88
                ? saturate((g.y - bottom) / max(1.0, top - bottom))
                : saturate((g.y - 1150.0) / max(1.0, stormTop + 350.0 - 1150.0));
            return Erode(max(mass * 0.88, shelf * 0.74), g, lod) * taper * b.z;
        }

        float FlankTower(float2 d, float y, float2 center, float2 windLean, float rad, float topY, float n)
        {
            float fh = saturate((y - 1050.0) / max(1.0, topY - 1050.0));
            float domeF = sqrt(saturate(1.0 - pow(max(0.0, fh - 0.35) / 0.65, 2.0)));
            float rFlank = rad * (0.85 + 0.25 * n) * domeF;
            return (1.0 - smoothstep(rFlank * 0.62, rFlank * 1.05, length(d - center - windLean * fh))) *
                smoothstep(1050.0, 1400.0, y) * (1.0 - smoothstep(topY * 0.86, topY + 120.0, y));
        }

        // Supercell: curved rotating mesocyclone vault with helical inflow striations, lowered wall
        // collar, domed flanking-line feeder towers, overshooting top dome, vaulted anvil, and mammatus.
        float Supercell(float3 g, float4 a, float4 b, float lod)
        {
            float2 dir = float2(cos(a.z), sin(a.z));
            float2 right = float2(-dir.y, dir.x);
            float2 d = g.xz - a.xy;
            float reach = max(b.w * 2.8, b.x * 1.4 + 4000.0) + 1000.0;
            if (dot(d, d) > reach * reach || g.y > b.y + 1500.0) return 0.0;

            float3 ng = NoiseG(g, NOISE_LOW);
            float4 steer = SampleSteer(ng.xz, 32000.0, lod);
            float n = HeroNoise(g, 22000.0, lod);
            float n2 = HeroNoise(g + 1733.0, 6500.0, lod);
            float bulge = HeroNoise(g + 517.0, 10000.0, lod);

            float height = saturate(g.y / b.y);
            float2 lean = dir * (pow(height, 1.2) * 2200.0) + (steer.ba - 0.5) * 550.0 * height;
            float2 dl = d - lean;
            float rCore = length(dl);
            float ang = atan2(dl.y, dl.x);

            // Rotating helical inflow striations + lowered rain-free wall collar on main updraft.
            float striation = sin(ang * 2.0 + height * 11.0 - rCore * 0.00035 + n * 2.5);
            float striaMask = smoothstep(0.18, 0.34, height) * (1.0 - smoothstep(0.64, 0.78, height));
            float dome = sqrt(saturate(1.0 - pow(max(0.0, g.y / b.y - 0.74) / 0.36, 2.0)));
            float radius = b.x * (0.52 + 0.28 * n + 0.28 * bulge + 0.64 * smoothstep(0.35, 0.82, height) + 0.065 * striation * striaMask) * dome;
            float baseFloor = lerp(1100.0, 880.0, 1.0 - smoothstep(b.x * 0.45, b.x * 0.90, rCore));
            float tower = (1.0 - smoothstep(radius * 0.70, radius * 1.12, rCore)) *
                smoothstep(baseFloor, baseFloor + 360.0, g.y);

            // Bold overshooting top dome punching above the anvil crown right above the updraft core.
            float overDome = (1.0 - smoothstep(b.x * 0.20, b.x * 0.52, rCore)) *
                smoothstep(b.y * 0.74, b.y * 0.90, g.y) * (1.0 - smoothstep(b.y + 240.0, b.y + 820.0, g.y)) * 0.95;
            tower = max(tower, overDome);

            // Ascending domed flanking-line cumulus/congestus feeder towers along the upwind inflow flank.
            float f1 = FlankTower(d, g.y, (-dir * 1.05 + right * 0.62) * b.x, dir * 850.0, b.x * 0.52, b.y * 0.78, n2) * 0.88;
            float f2 = FlankTower(d, g.y, (-dir * 1.72 + right * 1.05) * b.x, dir * 500.0, b.x * 0.44, b.y * 0.56, bulge) * 0.82;
            float f3 = FlankTower(d, g.y, (-dir * 0.78 - right * 0.72) * b.x, dir * 650.0, b.x * 0.48, b.y * 0.66, n) * 0.84;
            float towerMass = max(tower, max(f1, max(f2, f3)));

            // Vaulted swept anvil: smooth scalloped edge and broad mammatus pouches (no high-freq cache aliasing).
            float along = dot(d, dir) - b.w * 0.36;
            float across = dot(d, right) + (steer.a - 0.5) * 900.0;
            float e = length(float2(along * 0.54, across)) / b.w;
            float pouch = pow(saturate(n2 * 1.55 - 0.42), 2.0) * smoothstep(0.16, 0.36, e) * (1.0 - smoothstep(0.66, 0.88, e));
            float edge = 0.70 + 0.42 * (n - 0.5) + 0.20 * (bulge - 0.5);
            float outline = 1.0 - smoothstep(edge - 0.32, edge + 0.10, e);
            float anvilTop = b.y + 140.0 - 1150.0 * e * e + (n2 - 0.5) * 350.0;
            float anvilBase = anvilTop - lerp(5800.0, 480.0, smoothstep(0.05, 0.76, e)) - 750.0 * pouch;
            float anvil = outline * smoothstep(anvilBase - 70.0, anvilBase + 300.0, g.y) *
                (1.0 - smoothstep(anvilTop - 380.0, anvilTop + 130.0, g.y));

            float towerDensity = Erode(towerMass * 0.94, g, lod);
            float anvilDensity = anvil * 0.36 * (0.58 + 0.42 * n2);
            gLocalLightingHeight = anvilDensity > towerDensity
                ? saturate((g.y - anvilBase) / max(1.0, anvilTop - anvilBase))
                : saturate((g.y - baseFloor) / max(1.0, b.y * 1.08 - baseFloor));
            return max(towerDensity, anvilDensity) * b.z;
        }

        // A hurricane eyewall: a clear eye whose wall leans outward with height (the
        // stadium effect), spiral rain bands wrapping outside it, and low cloud on the floor.
        float StormEye(float3 g, float4 a, float4 b, float lod)
        {
            float2 d = g.xz - a.xy;
            float r = length(d);
            float eye = b.x, wallWidth = b.w, top = b.y;
            if (r > eye + wallWidth * 4.0 || g.y > top + 1000.0) return 0.0;
            float3 ng = NoiseG(g, NOISE_LOW);
            float4 steer = SampleSteer(ng.xz, 36000.0, lod);
            float n = HeroNoise(g, 7000.0, lod);
            float height = saturate(g.y / top);
            float inner = eye * (1.0 + 0.9 * height * height) + (steer.b - 0.5) * 500.0;
            float crown = top * (0.82 + 0.18 * n);
            float wall = smoothstep(inner - 1500.0, inner + 1500.0 + 2500.0 * n, r) *
                (1.0 - smoothstep(eye + wallWidth * 0.8, eye + wallWidth * 1.6 + 3000.0 * n, r)) *
                smoothstep(300.0, 900.0, g.y) * (1.0 - smoothstep(crown - 1500.0, crown, g.y));
            float angle = atan2(d.y, d.x);
            float spiral = 0.5 + 0.5 * sin(angle * 2.0 - log(max(r, 1.0)) * 9.0 + n * 3.0 + (steer.a - 0.5) * 1.4);
            float bands = smoothstep(0.55, 0.85, spiral) * smoothstep(eye + wallWidth, eye + wallWidth * 1.4, r) *
                (1.0 - smoothstep(eye + wallWidth * 2.5, eye + wallWidth * 4.0, r)) *
                smoothstep(400.0, 900.0, g.y) * (1.0 - smoothstep(5000.0, 7500.0 + 2000.0 * n, g.y));
            float floorCloud = (1.0 - smoothstep(inner * 0.7, inner, r)) * smoothstep(500.0, 700.0, g.y) *
                (1.0 - smoothstep(1300.0, 1800.0, g.y)) * smoothstep(0.55, 0.7, HeroNoise(g + 300.0, 2500.0, lod));
            float stormDensity = Erode(max(wall, bands * 0.8), g, lod);
            gLocalLightingHeight = floorCloud * 0.6 > stormDensity
                ? saturate((g.y - 500.0) / 1300.0)
                : wall >= bands * 0.8 ? saturate((g.y - 300.0) / max(1.0, crown - 300.0))
                : saturate((g.y - 400.0) / max(1.0, 7100.0 + 2000.0 * n));
            return max(stormDensity, floorCloud * 0.6) * b.z;
        }

        // Lenticular (mountain-wave) clouds: smooth stacked aerodynamic lenses in a downwind train.
        float Lenticulars(float3 g, float4 a, float4 b)
        {
            float2 dir = float2(cos(a.z), sin(a.z));
            float2 d = g.xz - a.xy;
            float along = dot(d, dir), across = dot(d, float2(-dir.y, dir.x));
            float radius = b.x, spacing = b.w;
            if (abs(across) > radius || along < -radius * 1.5 || along > spacing * 2.0 + radius * 1.5 ||
                g.y < b.y - 400.0 || g.y > b.y + 1800.0) return 0.0;
            float best = 0.0;
            [loop]
            for (int k = 0; k < 3; k++)
            {
                float scale = 1.0 - 0.22 * k;
                float ca = along - spacing * k;
                [loop]
                for (int j = 0; j < 3; j++)
                {
                    float ra = radius * scale * (1.0 - 0.18 * j);
                    float yCenter = b.y + j * 560.0 * scale + 35.0 * sin(across / max(1.0, ra) * 3.14159);
                    float dy = g.y - yCenter;
                    float lens = (ca / ra) * (ca / ra) + (across / (ra * 0.45)) * (across / (ra * 0.45)) +
                        (dy / (170.0 * scale)) * (dy / (170.0 * scale));
                    if (1.0 - lens > best)
                    {
                        best = 1.0 - lens;
                        gLocalLightingHeight = saturate((dy + 170.0 * scale) / (340.0 * scale));
                    }
                }
            }
            return smoothstep(0.0, 0.3, best) * 0.72 * b.z;
        }

        float Heroes(float3 g, float lod)
        {
            float hero = 0.0;
            float heroHeight = 0.0;
            [loop]
            for (int k = 0; k < 5; k++)
            {
                if ((gHeroMask & (1u << k)) == 0u) continue;
                float kind = _HeroA[k].w;
                float h = kind < 0.5 ? ShelfLine(g, _HeroA[k], _HeroB[k], lod)
                    : kind < 1.5 ? Supercell(g, _HeroA[k], _HeroB[k], lod)
                    : kind < 2.5 ? StormEye(g, _HeroA[k], _HeroB[k], lod)
                    : Lenticulars(g, _HeroA[k], _HeroB[k]);
                if (h > hero) { hero = h; heroHeight = gLocalLightingHeight; }
            }
            gLocalLightingHeight = heroHeight;
            return hero;
        }

        // True where no cloud can be drawn: no cover within ~2.5 km, or above the highest top
        // or below the lowest base there (CloudMaps.Envelope). One fetch instead of a density.
        bool EmptyAt(float3 g)
        {
            float2 uv = g.xz / _WeatherMapSpan + 0.5;
            // The outer band blends in the far map, which the envelope does not cover.
            if (_WeatherEnvelopeOn < 0.5 || min(uv.x, uv.y) < 0.05 || max(uv.x, uv.y) > 0.95) return false;
            float4 e = tex2Dlod(_WeatherEnvelopeTex, float4(uv, 0, 0));
            if (e.r <= 0.0) return true;
            return g.y > e.g * 16000.0 + 800.0 || g.y < e.b * 16000.0 - 800.0;
        }

        // True near a set-piece this ray passes (the envelope does not know about them).
        bool NearHero(float3 g)
        {
            if (gHeroMask == 0u) return false;
            [loop]
            for (int k = 0; k < 5; k++)
            {
                if ((gHeroMask & (1u << k)) == 0u) continue;
                float3 reach = HeroReach(_HeroA[k], _HeroB[k]);
                float2 d = g.xz - reach.xy;
                if (dot(d, d) < reach.z * reach.z && g.y < _HeroB[k].y + 1600.0) return true;
            }
            return false;
        }

        // CloudShape.Profile (Nubis Dimensional Profile). h is 0 at the base and 1 at the top.
        float ShapeProfile(float h, float dome, float anvil)
        {
            if (h <= 0.0 || h >= 1.0) return 0.0;
            float anvilW = smoothstep(0.15, 0.55, anvil);
            float rise = smoothstep(0.0, 0.16, h);
            float round = smoothstep(0.20, 1.0, h);
            float domeCurve = pow(max(0.0, 1.0 - round), lerp(1.10, 1.65, saturate(dome - 0.35)));
            float body = lerp(1.0 - round * saturate(dome), domeCurve, smoothstep(0.35, 0.75, dome) * (1.0 - anvilW * 0.65));
            float pinch = max(0.0, dome - 1.0) * smoothstep(0.18, 0.58, h) * (1.0 - smoothstep(0.72, 0.92, h) * anvilW);
            float cap = smoothstep(0.62, 0.82, h) * (1.0 - smoothstep(0.88, 1.0, h));
            float topFade = lerp(1.0 - smoothstep(0.78, 1.0, h), 1.0 - smoothstep(0.90, 1.0, h), max(anvilW, 1.0 - smoothstep(0.35, 0.75, dome)));
            return saturate((body - pinch) * lerp(0.85, 1.0, rise) + anvil * cap) * topFade;
        }

        // CloudShape.Mass: round the boundary without turning the whole cloud into mist; anti-alias gain to cache texel size when baking.
        float ShapeMass(float mask, float profile)
        {
            float gain = lerp(2.6, 1.65, smoothstep(40.0, 120.0, max(gFoot, gVert * 1.5)));
            return saturate((mask - (1.0 - profile) * 0.8) * gain) * smoothstep(0.0, 0.18, profile);
        }

        // CloudShape.LocalAnvil / LocalDome. Shallow ordinary clouds remain rounded
        // under a deep independent shield; no extra weather-map or noise reads.
        float LocalAnvil(float depth, float anvil)
        {
            return saturate(anvil) * smoothstep(2400.0, 6500.0, depth);
        }

        float LocalDome(float dome, float anvil)
        {
            return lerp(min(1.0, dome), dome, smoothstep(0.18, 0.60, anvil));
        }

        // CloudShape.Footprint. The anvil widens the top of a tower.
        float ShapeFootprint(float h, float anvil)
        {
            float cap = smoothstep(0.58, 0.86, saturate(h));
            return 1.0 + anvil * cap * 1.7;
        }

        // CloudShape.BaseGate. Anti-aliased to cache slice half-thickness (gVert) when baking so tilted bases never form contour rings.
        float BaseGate(float y, float baseY, float sharp)
        {
            float s = max(max(20.0, sharp), gVert * 2.8);
            float lo = max(s * 0.2, gVert * 1.4);
            return smoothstep(baseY - lo, baseY + s, y);
        }

        float EyeCloudKeep(float3 g)
        {
            if (_CloudEye.z <= 0.0 || _CloudEye.w <= 0.0) return 1.0;
            float r = length(g.xz - _CloudEye.xy);
            return 1.0 - _CloudEye.w * (1.0 - smoothstep(_CloudEye.z * 0.65, _CloudEye.z * 0.98, r)) *
                smoothstep(1500.0, 2300.0, g.y);
        }

        // Boundary erosion at edge scale k (1 = the 1250 m erosion and 340 / 300 m micro periods). CloudBodies.EdgeDetail is the twin.
        float EdgeDetail(float3 ng, float coarse, float k, float edge, float sheetBlend)
        {
            float lod = max(coarse, LodFor(gFoot, 1250.0 * k));
            // Altitude shear (HDRP altitude distortion, 2026-10-28): the detail slides 350 m per km of height, so lobes lean and stack
            // like wind-blown turrets instead of repeating straight up the column. CloudBodies.EdgeDetail shears the same.
            ng.x += ng.y * 0.35;
            float3 n2 =float3((ng.xz - _CloudWindOffset * 1.7) / (1250.0 * k), ng.y / (1250.0 * k));
            // 2026-10-26 (user: more cauliflower): both octaves take the rounded Worley lobes (B), sheets included; a sheet keeps a third
            // of the broad (R) and stringy (G) texture. Before, sheets were G and the main octave R everywhere, and decks read as smooth smears.
            float4 t1 = tex3Dlod(_CloudNoiseTex, float4(n2, lod));
            float d1 = lerp(t1.b, t1.r, sheetBlend * 0.35);
            float nearDetail = saturate(1.0 - lod);
            float2 d2n = nearDetail > 0.0
                ? tex3Dlod(_CloudNoiseTex, float4(n2 * 3.1 + 0.21, lod)).gb : 0.5;
            float d2 = lerp(d2n.y, d2n.x, sheetBlend * 0.35);
            float detail = lerp(d1, d1 * 0.72 + d2 * 0.28, nearDetail);
            // The fine Worley octave (A, 12-48 cells a tile) rides on the same tap: small billows on every lobe (CloudBodies.EdgeDetail matches).
            detail = detail * 0.75 + t1.a * 0.25;
            float close = saturate(1.0 - gFoot / 3.0);
            if (close > 0.0 && edge > 0.35)
            {
                float micro = tex3Dlod(_CloudNoiseTex, float4(ng.xz / (340.0 * k) + 0.19, ng.y / (300.0 * k) + 0.83, 0.0)).g;
                detail = lerp(detail, detail * 0.65 + micro * 0.35, close);
            }
            return detail;
        }

        float Density(float3 world, float coarse)
        {
            gLocalLightingHeight = 0.0;
            gDeckSheet = 0.0;
            gErodeAO = 1.0;
            // A primary sample fetches its own genus row; the sun taps of one march sample reuse it.
            if (!gLowReuse) gLowValid = false;
            float3 g = world + _CloudWorldOffset;
            // The low volume's noise is read where this tape's rotation and offset put it.
            float3 ng = NoiseG(g, NOISE_LOW);
            // Filter the 1250 m detail to what one pixel and one step can resolve.
            float lod = max(coarse, LodFor(gFoot, 1250.0));
            float bodyLod = max(coarse, LodFor(gFoot, 24000.0));
            float hero = gHeroMask != 0u && !gNoHero ? Heroes(g, max(lod, 1.0)) : 0.0;
            float heroHeight = gLocalLightingHeight;
            if (gHeroOnly) return hero;
            if (g.y < _CloudAltitudeBounds.x || g.y > _CloudAltitudeBounds.y) return hero;
            float3 n1 = float3((ng.xz - _CloudWindOffset) / 24000.0, 0.37);
            float2 broad = tex3Dlod(_CloudNoiseTex, float4(n1, bodyLod)).rg;
            // Warp the meteorological boundary at cloud scale; otherwise a smooth
            // front map reads as a vertical polygon even when its rain band is curved.
            float2 warped = g.xz + (broad.rg - 0.5) * 2800.0;
            float4 weather, profile;
            float farShare;
            if (!SampleWeather(warped, weather, profile, farShare)) return hero;
            float layer = weather.r, cell = weather.b;
            if (max(layer, cell) < 0.025) return hero;
            // The low genus of this sample, read from the tape at the warped position: one s serves cover and genus (spec 7.3).
            if (!gLowValid) { gLow = TapeLow(_TapeFlags.z > 0.5 ? 0.0 : TapeS(warped)); gLowValid = true; }
            LowRow row = gLow;
            float2 lobe = LadderSplit(row.lobeRung);
            float puffLod = max(coarse, LodFor(gFoot, max(1200.0, LobeMetres(lobe.x) * 4.0)));
            // The far map cannot resolve erosion detail; keep its envelope smooth.
            coarse = max(coarse, farShare);
            float baseY = MapWord(profile.b, profile.g) * CLOUD_BASE_RANGE;
            float topY = max(baseY + 280.0, MapWord(weather.a, weather.g) * 16000.0);
            float towerBlend = smoothstep(0.18, 0.60, row.anvil);
            float capTop = baseY + max(280.0, max(row.puffDepth, row.deckDepth)) * 1.15;
            float columnTop = max(baseY + 280.0, lerp(min(topY, capTop), topY, towerBlend));
            float deckTop = baseY + max(row.puffDepth, row.deckDepth) + row.baseWobble * 0.5;
            float lowFloor = baseY;
            if (g.y < lowFloor - 700.0 - gVert || g.y > max(deckTop * 1.22, columnTop + 750.0) + 600.0 + gVert) return hero;

            // Physics-steered mesoscale convection (Miyazaki01 CML + Harris03 buoyancy + Dobashi00 CA).
            float4 steerMeso = SampleSteer(ng.xz, 28000.0, bodyLod);
            float4 steerPlume = SampleSteer(ng.xz, 8600.0, max(bodyLod, 0.5));
            float plume = steerMeso.r * 0.45 + steerPlume.r * 0.55;

            float smooth = saturate(row.deckSmooth);
            float sheetBlend = smoothstep(0.45, 0.85, smooth);
            bool sheet = sheetBlend >= 0.999;
            float3 gw = g + float3((broad.r - 0.5) * 1400.0, 0.0, (broad.g - 0.5) * 1400.0);
            // Cloud streets: where the row asks, the body field is stretched along the wind and given rows across it.
            float streets = saturate(row.streets);
            float3 gs = gw;
            if (streets > 0.0) gs.xz -= _TapeFrame.xy * (dot(gw.xz, _TapeFrame.xy) * StreetCompress(streets));
            float3 ngw = NoiseG(gs, NOISE_LOW);
            // Divergence-free curl macro warp & gentle vertical wind-shear turret tilt.
            float aboveBase = max(0.0, g.y - baseY);
            ngw.xz += (steerMeso.ba - 0.5) * 1450.0 * (1.0 - streets) * (1.0 - 0.45 * sheetBlend);
            ngw.xz -= _CloudWindDir * (aboveBase * lerp(0.05, 0.12, saturate(row.anvil + 0.15)) * (1.0 - 0.75 * sheetBlend));
            float puffBody = 0.72;
            if (!sheet)
            {
                // Warp before the lobe lookup (SlabMath.LobeWarp; CloudBodies.WarpLobes is the twin): two octaves of smooth noise, fades out with streets.
                float2 lobeWarp = (SmoothNoise2(ngw.xz / 3500.0 + float2(0.23, 0.41), SALT_LOBE_A) - 0.5) +
                    (SmoothNoise2(ngw.xz / 1500.0 + float2(0.61, 0.17), SALT_LOBE_B) - 0.5) * 0.3;
                ngw.xz += lobeWarp * (min(LobeMetres(row.lobeRung) * 1.6, 2200.0) * (1.0 - streets));
                float bodies = BodiesLadder(ngw, row.lobeRung, puffLod);
                if (streets > 0.0)
                    bodies = StreetBody(bodies, streets, StreetRows(dot(gw.xz, float2(-_TapeFrame.y, _TapeFrame.x)), (broad.g - 0.5) * 4.0));
                puffBody = lerp(bodies, 0.72, sheetBlend);
            }
            float relief = lerp(0.52, 1.0, smoothstep(0.2, 0.85, puffBody));
            float plumeRelief = lerp(0.62, 1.18, smoothstep(0.16, 0.86, plume));
            float localAnvil = LocalAnvil(columnTop - baseY, row.anvil);
            float localTowerBlend = smoothstep(0.18, 0.60, localAnvil);
            float boostedTop = min(min(columnTop + 720.0, _CloudAltitudeBounds.y - 100.0),
                baseY + (columnTop - baseY) * lerp(relief * plumeRelief, lerp(0.84, 1.12, plume), sheetBlend));
            columnTop = max(baseY + 280.0, boostedTop);

            // Low deck. Each puff has its own base and a domed top; a smooth genus is one sheet.
            float layerShape = 0.0;
            float layerHeight = 0.0;
            if (layer > 0.02)
            {
                float benardMod = (steerMeso.r - 0.5) * 0.22 * (1.0 - smooth * 0.5) * (1.0 - streets);
                float deckBody = saturate(lerp(puffBody, 0.72 + 0.28 * puffBody, smooth) + benardMod);
                float mask = CoverMask(deckBody, saturate(layer * 1.2));
                float thick = max(280.0, lerp(row.puffDepth, max(row.puffDepth, row.deckDepth), sheetBlend));
                thick *= lerp(0.75 + 0.10 * sheetBlend, 1.0, broad.r);
                thick *= lerp(relief, 1.0, sheetBlend) * lerp(plumeRelief, lerp(0.86, 1.12, plume), sheetBlend);
                thick = min(thick, max(280.0, _CloudAltitudeBounds.y - 100.0 - baseY));
                float layerBase = baseY + (puffBody - 0.5) * lerp(row.baseWobble, row.baseWobble * 0.3, smooth);
                float layerTop = layerBase + thick;
                layerHeight = saturate((g.y - layerBase) / max(1.0, thick));
                // The vertical average of a long far step and the near profile blend over a band of step heights (2026-10-26: a hard
                // switch at 40 m drew a ring in the deck where the march changed over).
                float averaged = smoothstep(40.0, 160.0, gVert);
                if (averaged > 0.0)
                    layerShape = saturate(mask) * LayerOverlap(g.y, layerBase, layerTop) * lerp(0.7, 0.9, sheetBlend) * averaged;
                if (averaged < 1.0)
                {
                    float hl = (g.y - layerBase) / max(1.0, thick);
                    float deckAnvil = LocalAnvil(thick, row.anvil) * (1.0 - smooth);
                    layerShape += (1.0 - averaged) * ShapeMass(mask, ShapeProfile(hl, LocalDome(lerp(row.dome, row.dome * 0.25, smooth), deckAnvil), deckAnvil)) *
                        BaseGate(g.y, layerBase, lerp(row.baseSharp, row.baseSharp * 2.2, smooth));
                }
            }


            // Towers follow the cell footprint: narrow with height, flare where the genus has an anvil.
            // Cumulus is carved into puffs. A cumulonimbus stays one mass.
            // Match CloudBodies: the cell gaussian is already ~0.2 at the stem edge, so the
            // footprint has to scale radius (cell ^ 1/foot²), not the threshold.
            float height01 = saturate((g.y - baseY) / max(1.0, columnTop - baseY));
            float foot = ShapeFootprint(height01, localAnvil);
            float wide = pow(saturate(cell), 1.0 / max(1.0, foot * foot));
            float need = 0.18 + lerp(0.52, 0.38, localTowerBlend) * height01 * height01;
            float cacheSmooth = smoothstep(0.5, 0.95, coarse);
            float insideHalf = lerp(0.12, 0.24, cacheSmooth);
            float inside = smoothstep(need - insideHalf, need + insideHalf, wide);
            float carved = lerp(CoverMask(puffBody, saturate(0.45 + 0.35 * cell)),
                lerp(0.55 + 0.45 * puffBody, 1.0, sheetBlend), max(sheetBlend, localTowerBlend));
            float towerShape = inside * ShapeMass(carved, ShapeProfile(height01, LocalDome(row.dome, localAnvil), localAnvil)) *
                BaseGate(g.y, baseY, row.baseSharp) * smoothstep(0.04, 0.20, wide);

            // Detail noise only on the boundary. The interior of a deck is one mass, and an
            // empty sample never pays for the 3D taps.
            float coarseShape = max(layerShape, towerShape);
            float edge = saturate(1.0 - abs(coarseShape - 0.42) * 2.4);
            float detail = 0.5;
            // Every genus billows at least this much (2026-10-26, user: cauliflower; stratus was 0.22 and read as a smear). CloudBodies mirrors it.
            float billow = max(row.billow, 0.45);
            if (coarse < 1.0 && edge > 0.08)
            {
                // The edge texture follows the lobe (spec 4.2): the erosion periods scale with the rung's lobe, and inside a
                // ramp the two rungs' textures mix by the weight of their bodies.
                if (lobe.y < 0.98) detail = EdgeDetail(ng, coarse, EdgeScale(LobeMetres(lobe.x)), edge, sheetBlend);
                if (lobe.y > 0.02)
                    detail = lerp(detail, EdgeDetail(ng, coarse, EdgeScale(LobeMetres(lobe.x + 1.0)), edge, sheetBlend),
                        lobe.y < 0.98 ? lobe.y : 1.0);
                // Fade to the coarse value before the gate above shuts, so the detail never stops on a line.
                detail = lerp(detail, 0.5, smoothstep(0.5, 1.0, coarse));
            }
            // Remap erosion (Schneider; skygl and Skybolt both erode this way, 2026-10-26): shape' = (shape - e) / (1 - e). Where the lobe
            // noise is low (the gaps between billows) e cuts deep into thin cloud while dense cores keep their mass, which is the cauliflower;
            // the old subtraction shaved every edge alike. Erosion only removes; signed noise made detached wisps. CloudBodies mirrors it.
            float erode = max(0.0, 0.80 - detail) * billow * edge * lerp(0.75, 0.55, sheetBlend);
            layerShape = saturate((layerShape - erode) / max(0.05, 1.0 - erode));
            towerShape = saturate((towerShape - erode) / max(0.05, 1.0 - erode));
            // Micro erosion (HDRP / UnityVolumetricCloudsURP, 2026-10-28): a second, finer remap after the lobe erosion, so each billow's
            // rim frays into small curls instead of ending on one smooth surface. Fades out by a 30-80 m footprint. CloudBodies mirrors it.
            float microErode = 0.0;
            float microFade = 1.0 - smoothstep(30.0, 80.0, gFoot);
            if (microFade > 0.0 && coarse < 1.0 && edge > 0.2)
            {
                float fine = tex3Dlod(_CloudNoiseTex, float4(ng.xz / 520.0 + 0.53, ng.y / 460.0 + 0.37, LodFor(gFoot, 520.0))).b;
                microErode = (1.0 - fine) * 0.30 * billow * edge * (1.0 - 0.5 * sheetBlend) * microFade;
                layerShape = saturate((layerShape - microErode) / (1.0 - microErode));
                towerShape = saturate((towerShape - microErode) / (1.0 - microErode));
            }
            // The gaps the erosion cut see less sky: the reference's AO -= sqrt(erosion * occlusion), so crevices shade darker than crowns.
            float erodeAO = saturate(1.0 - sqrt((erode + microErode) * 0.14));
            // A steeper boundary ramp after erosion: lobes end in a crisp sunlit rim instead of a soft halo. Sheets get 40 % of it.
            float crisp = (1.0 - 0.6 * sheetBlend) * 0.65 * edge * (1.0 - cacheSmooth);
            layerShape = lerp(layerShape, saturate((layerShape - 0.08) * 1.6), crisp);
            towerShape = lerp(towerShape, saturate((towerShape - 0.08) * 1.6), crisp);
            // Hard edges (2026-10-28, user: rougher clouds; live A/B showed close cumulus as soft blobs at any step size): heaped cloud
            // goes from clear to dense over a quarter of the shape range, so the see-through fringe hundreds of metres wide becomes a
            // crisp boundary and the eroded lobes read as solid billows. Sheets keep 40 % of their soft ramp. CloudBodies mirrors it.
            // Eased out with the far map's smoothing (coarse 0.5-1), where a hard step would alias; CloudBodies is the coarse 0 case.
            float hard = (1.0 - 0.6 * sheetBlend) * (1.0 - smoothstep(0.5, 1.0, coarse));
            layerShape = lerp(layerShape, saturate((layerShape - 0.10) / 0.25), hard);
            towerShape = lerp(towerShape, saturate((towerShape - 0.10) / 0.25), hard);
            // Pileus/velum and mammatus (2026-11-19; WMO supplementary features). Both are
            // driven by the broad/noise values this sample already read: no extra texture
            // tap, no new march step, and CloudBodies.DensityBody mirrors them.
            // Pileus: a thin smooth cap riding above a growing tower, before the anvil owns it.
            if (sheetBlend < 0.6 && localAnvil < 0.55 && coarse < 0.95)
            {
                float above = g.y - columnTop;
                float capBand = smoothstep(70.0, 210.0, above) * (1.0 - smoothstep(320.0, 640.0, above));
                float capWidth = smoothstep(0.34, 0.60, wide) * (1.0 - smoothstep(0.80, 0.97, wide));
                float pileus = 0.18 * (1.0 - sheetBlend) * capBand * capWidth * smoothstep(0.20, 0.50, cell);
                towerShape = max(towerShape, pileus * (1.0 - smoothstep(0.30, 0.70, localAnvil)));
            }
            // Mammatus: rounded pouches hanging under an anvil's outer underside, where the
            // tower itself has already thinned. The pouch field is the sample's own erosion
            // noise, so the shape survives the same LOD filtering as the cloud.
            if (localAnvil > 0.35 && sheetBlend < 0.6 && coarse < 0.95)
            {
                float anvilBase = columnTop - lerp(500.0, 1600.0, localAnvil);
                float below = anvilBase - g.y;
                float band = smoothstep(-80.0, 160.0, below) * (1.0 - smoothstep(420.0, 900.0, below));
                float pouch = smoothstep(0.42, 0.78, detail);
                float spread = smoothstep(0.15, 0.40, wide) * (1.0 - smoothstep(0.78, 0.98, wide));
                float mammatus = 0.26 * localAnvil * band * spread * pouch * smoothstep(0.30, 0.65, broad.r);
                towerShape = max(towerShape, mammatus);
            }
            float layerDensity = saturate((layerShape - 0.12) / 0.70) * smoothstep(0.02, 0.10, layer);
            float towerDensity = towerShape;

            // Fractus (scud): ragged fragments hanging under rain-bearing bases.
            float scud = 0.0;
            // 2026-11-06 (user: our overcast ends on one dead-flat base): a sheet deck trails ragged fragments too, as if it rained at half its
            // cover, so its base frays downward instead of cutting the sky (and the ridges) on a straight line. CloudBodies drives scud the same.
            float rain = max(profile.a, layer * sheetBlend * 0.55);
            float floorY = lowFloor;
            // Bounded (Task 13): with rain everywhere (skies 35, 36, 39, 40) the band lay under the whole view and cost up to +50 %. It fades out
            // from a pixel footprint of 30 m and is skipped from 60 m. gFoot is 0 in the density check and the cookie, so the CPU twin is unchanged.
            if (rain > 0.02 && gFoot < 60.0 && g.y < floorY && g.y > floorY - 700.0)
            {
                float frag = tex3Dlod(_CloudNoiseTex, float4(ng.xz / 900.0 + 0.29, ng.y / 420.0 + 0.61, lod)).r;
                float band = smoothstep(floorY - 700.0, floorY - 450.0, g.y) * (1.0 - smoothstep(floorY - 180.0, floorY, g.y));
                scud = smoothstep(0.62, 0.78, frag + rain * 0.35) * band * saturate(rain * 6.0) * (1.0 - smoothstep(30.0, 60.0, gFoot));
            }
            float keep = EyeCloudKeep(g);
            float field = hero;
            gLocalLightingHeight = heroHeight;
            if (layerDensity * 0.55 * keep > field) { field = layerDensity * 0.55 * keep; gLocalLightingHeight = layerHeight; gDeckSheet = sheetBlend; gErodeAO = erodeAO; }
            if (towerDensity * 0.85 * keep > field) { field = towerDensity * 0.85 * keep; gLocalLightingHeight = height01; gErodeAO = erodeAO; }
            if (scud * 0.4 * keep > field) { field = scud * 0.4 * keep; gLocalLightingHeight = saturate((g.y - floorY + 700.0) / 700.0); gErodeAO = 1.0; }
            // Near-field carving: filaments and thin slots around the camera, so flying inside
            // is rushing structure instead of flat murk. Inside-out only (never below 0.03 into
            // clear air, never through the densest cores): the CPU mirror and shadows agree.
            // Dense interiors keep most of their body (CloudBodies mirrors CarveKeep): slots
            // belong to thin cloud, not tunnels out of a core the aircraft is flying through.
            float carveFade = saturate(1.0 - gFoot / 120.0);
            if (carveFade > 0.01 && field > 0.03 && field < 0.98)
            {
                float cav = tex3Dlod(_CloudNoiseTex, float4(ng.xz / 900.0 + 0.71, ng.y / 760.0 + 0.29, LodFor(gFoot, 900.0))).g;
                float carveKeep = 1.0 - 0.7 * smoothstep(0.25, 0.6, field);
                field = saturate(field - (cav - 0.48) * 1.1 * carveFade * carveKeep);
            }
            if (field <= 0.0) { gLocalLightingHeight = 0.0; gDeckSheet = 0.0; }
            return field;
        }

        // Density, or zero at once where the envelope and set-pieces rule cloud out.
        float DensityOrEmpty(float3 world, float coarse)
        {
            gLocalLightingHeight = 0.0;
            gDeckSheet = 0.0;
            gErodeAO = 1.0;
            float3 g = world + _CloudWorldOffset;
            float blastKeep = BlastCloudKeep(g);
            if (blastKeep <= 0.001) return 0.0;
            if ((gNoHero || !NearHero(g)) && EmptyAt(g)) return 0.0;
            return Density(world, coarse) * blastKeep;
        }

        float AverageAirDensity(float cameraHeight, float sampleHeight, float scaleHeight)
        {
            float h0 = max(0.0, cameraHeight) / scaleHeight;
            float h1 = max(0.0, sampleHeight) / scaleHeight;
            float delta = h1 - h0;
            return abs(delta) < 0.01 ? exp(-0.5 * (h0 + h1)) : (exp(-h0) - exp(-h1)) / delta;
        }

        float AirTransmittance(float distanceToSample, float cameraHeight, float sampleHeight)
        {
            // Molecular haze thins too: a constant floor obscured storm silhouettes even
            // above the aerosol layer. Integrate both profiles along the same view chord.
            float molecular = AverageAirDensity(cameraHeight, sampleHeight, 8000.0);
            float aerosol = AverageAirDensity(cameraHeight, sampleHeight, 2200.0);
            float extinction = 0.000008 * molecular + max(0.0, _CloudAirExtinction - 0.000008) * aerosol;
            return exp(-distanceToSample * extinction);
        }

        // Cloud airlight. Round 6 hazes cloud at 0.7 of the ground haze so tops and bases keep contrast up close; from 10 km
        // the share grows from 10 km to 1.6 by 60 km (2026-10-14: distant cloud read as hard dark shapes on the horizon) and it melts into the haze.
        float CloudAir(float distanceToSample, float cameraHeight, float sampleHeight)
        {
            // Clear air has almost no extinction, so a power of it alone left distant cumulus as dark shapes: a visibility floor
            // (unchanged inside 8 km, ~0.45 at 40 km, ~0.15 at 100 km) melts them into the horizon haze whatever the air.
            float air = pow(AirTransmittance(distanceToSample, cameraHeight, sampleHeight), lerp(0.7, 1.6, smoothstep(10000.0, 60000.0, distanceToSample)));
            // 2026-10-18 (user: "haze of terrain and clouds differs"): terrain takes vanilla's exponential fog (fogDensity, no altitude term), and low
            // cloud took about half of it, so mountains washed blue while the cloud right above them stayed crisp. Low cloud now hazes no less
            // than the ground at the same range (0.9 of it, past the first 2 km); from 3.5 km up to 9 km the altitude relief returns.
            float ground = exp(-_CloudAirExtinction * 0.9 * max(0.0, distanceToSample - 2000.0));
            // 2026-10-26 (user's airliner photos: tops seen from above are white, only the ground under them is blue): the relief follows the
            // view path's mean height, not the sample's alone; looking down from 6 km on a 2 km deck no longer takes sea-level fog.
            float pathHeight = 0.5 * (max(cameraHeight, 0.0) + sampleHeight);
            // 2026-11-30 (user: "clouds should be affected by haze too"): the AtmosphericHaze mist thickens the terrain's fog, but this relief and the
            // 40 km floor left mid cloud and the horizon cumulus crisp in it. Full haze keeps half the ground haze on mid cloud and pulls the floor to 25 km.
            float relief = smoothstep(1500.0, 6000.0, max(pathHeight, sampleHeight - 2000.0)) * (1.0 - 0.5 * _CloudHaze);
            air = min(air, lerp(ground, 1.0, relief));
            // The floor's 40 km is a low-altitude visibility; from above 12 km the path to a cloud below is mostly thin air (2026-10-28: from 50 km
            // every cloud is 50+ km away and the whole deck sank into the fog colour), so the floor's reach grows with the camera's height.
            return min(air, exp(-max(0.0, distanceToSample - 8000.0) / (lerp(40000.0, 25000.0, _CloudHaze) * max(1.0, cameraHeight / 12000.0))));
        }

        // 1 where a cloud layer at layerHeight can show along this ray on the curved Earth, 0 on rays that pass over that layer's horizon. The flat
        // horizon deck and thin layers ran on to the flat horizon, so from high up they drew bands of cloud in black space above the planet's limb
        // (2026-10-28). Fades in with _EarthView.y: nothing changes below 12 km. A layer above the camera is never cut.
        float EarthLayerMask(float3 ray, float layerHeight, float cameraHeight)
        {
            if (_EarthView.y <= 0.0 || layerHeight >= cameraHeight) return 1.0;
            float R = _EarthView.w;
            // A ray from R + h just grazes the sphere R + y when the sine of its depression is sqrt(1 - ((R + y) / (R + h))^2).
            float k = (R + max(layerHeight, 0.0)) / (R + cameraHeight);
            float edge = sqrt(saturate(1.0 - k * k));
            float soft = max(_CloudPixelAngle, 0.0003) * 3.0;
            return lerp(1.0, smoothstep(edge - soft, edge + soft, -ray.y), _EarthView.y);
        }

        // ---- the orbit deck (2026-11-06) ------------------------------------------------------------
        // From 50 km every cloud lies in the far march, whose coarse noise drew the whole planet as one field of soft identical blobs
        // (user: "make prebaked asset for clouds that will look right from such above"). Above ORBIT_FROM the volume hands over to one
        // curved shell at the deck altitude, textured from a baked satellite-style tile (tools/Bake-OrbitClouds.py, set by HighAltitudeSky):
        // R cumulus fields, G mesoscale cells, B frontal sheets, each rank-equalised so `field > 1 - cover` covers exactly `cover`. The cover
        // is the same weather the volume reads (near map, far map, then the tape's horizon cover with synoptic noise), so the two agree on
        // where cloud is through the crossfade, only not on its small shapes. The shell casts its shadow on the sea.
        sampler2D _OrbitCloudTex;
        #define ORBIT_TILE 80000.0
        #define ORBIT_FROM 16000.0
        #define ORBIT_FULL 32000.0

        float OrbitFade() { return _EarthView.y > 0.0 ? smoothstep(ORBIT_FROM, ORBIT_FULL, _EarthView.x) : 0.0; }

        // Cloud cover at a map point: the maps where they reach, the tape's horizon cover broken into weather systems past them.
        float OrbitCover(float2 xz, float horizonCover)
        {
            float2 nearUv = xz / _WeatherMapSpan + 0.5, farUv = xz / _WeatherFarSpan + 0.5;
            float2 ne = min(nearUv, 1.0 - nearUv), fe = min(farUv, 1.0 - farUv);
            float nearW = smoothstep(0.0, 0.04, min(ne.x, ne.y));
            float farW = smoothstep(0.0, 0.08, min(fe.x, fe.y));
            float2 nxz = NoiseXZ(xz, NOISE_HORIZON);
            float hn = tex3Dlod(_CloudNoiseTex, float4(nxz / 260000.0 + 0.31, 0.47, 0.0)).r * 0.6 +
                tex3Dlod(_CloudNoiseTex, float4(float2(nxz.y, -nxz.x) / 700000.0 + 0.77, 0.19, 0.0)).r * 0.4;
            float c = saturate(horizonCover + (hn - 0.5) * 1.6);
            if (farW > 0.0) { float4 f = tex2Dlod(_WeatherFarMapTex, float4(farUv, 0, 0)); c = lerp(c, max(f.r, f.b), farW); }
            if (nearW > 0.0) { float4 w = tex2Dlod(_WeatherMapTex, float4(nearUv, 0, 0)); c = lerp(c, max(w.r, w.b), nearW); }
            return c;
        }

        // The baked field at a map point for this genus mix: two scales of the tile, the second turned and smaller, so it never repeats on a grid.
        float OrbitField(float2 xz, float cover, float sheet, float lod)
        {
            float2 uv = NoiseXZ(xz, NOISE_HORIZON) / ORBIT_TILE;
            float3 a = tex2Dlod(_OrbitCloudTex, float4(uv, 0, lod)).rgb;
            float3 b = tex2Dlod(_OrbitCloudTex, float4(float2(uv.x * 0.8 - uv.y * 0.6, uv.x * 0.6 + uv.y * 0.8) * 2.7 + 0.37, 0, lod + 1.4)).rgb;
            float3 f = smoothstep(0.0, 1.0, a * 0.7 + b * 0.3);
            float w = lerp(f.r, f.g, smoothstep(0.35, 0.7, cover));
            w = lerp(w, f.b, max(sheet, smoothstep(0.85, 1.0, cover)));
            // Layered 3D detail breaks satellite-scale patches into realistic fractal bays, turrets, and wispy fringes.
            float4 grain = tex3Dlod(_CloudNoiseTex, float4(uv * (ORBIT_TILE / 9000.0), 0.37, lod * 0.5));
            float4 fineG = _CloudDetailTex.SampleLevel(sampler_CloudDetailTex, float3(uv * (ORBIT_TILE / 2800.0) + 0.19, 0.43), lod * 0.5);
            w += (grain.r - 0.5) * 0.24 + (fineG.r - 0.5) * 0.18 + (fineG.a - 0.5) * 0.14;
            return saturate(w + (f.r - 0.5) * 0.20);
        }

        float OrbitAirMass(float mu)
        {
            mu = saturate(mu);
            return 1.0 / (mu + 0.50572 * pow(max(96.07995 - degrees(acos(mu)), 0.01), -1.6364));
        }

        // Premultiplied colour and opacity of the orbit deck along a view ray; deckDistance is where it was hit (or the ground behind, for shadow).
        float4 OrbitDeck(float3 ro, float3 ray, float sceneDistance, out float deckDistance)
        {
            deckDistance = CLOUD_FAR_LIMIT;
            float R = _EarthView.w, h = max(ro.y, 1.0), y = _HorizonDeck;
            if (h <= y + 500.0) return 0.0;
            float B = (R + h) * ray.y;
            float c = (R + h) * (R + h) - (R + y) * (R + y);
            float disc = B * B - c;
            if (B >= 0.0 || disc < 0.0) return 0.0;
            float t = c / (-B + sqrt(disc));
            if (sceneDistance < CLOUD_HORIZON_LIMIT && t > sceneDistance + 300.0) return 0.0; // a summit above the deck
            float3 n = normalize(float3(0.0, R + h, 0.0) + ray * t);
            float mu = dot(n, -ray);
            float2 xz = ro.xz + ray.xz * t;
            LowRow row = TapeLow(_TapeFlags.z > 0.5 ? 0.0 : TapeS(xz));
            float sheet = smoothstep(0.45, 0.85, row.deckSmooth);
            float cover = OrbitCover(xz, row.horizonCover);
            // Seen edge on toward the limb, gaps hide behind the cloud beside them.
            cover = lerp(cover, sqrt(cover), pow(1.0 - mu, 4.0));
            float foot = t * _CloudPixelAngle * 2.0 / max(mu, 0.15);
            float lod = clamp(log2(max(1.0, foot / (ORBIT_TILE / 1024.0))) - 1.0, 0.0, 9.0);
            // Parallax: the shell is flat but cloud is not. A ray that would land here first meets whatever stands up to 1.6 km tall a
            // little nearer the camera, so the field is read there: thick cloud leans over its own base and hides the gaps behind it,
            // which is what gives a deck seen from the stratosphere its depth. One more 2D lookup, and none of it below 16 km.
            float2 lean = ray.xz / max(mu, 0.3);
            xz -= lean * (1600.0 * OrbitField(xz, cover, sheet, lod + 1.0));
            float field = OrbitField(xz, cover, sheet, lod);
            float soft = 0.06 + 0.11 * cover;
            float dens = saturate((field - (1.0 - cover)) / soft);
            float wispEdge = tex3Dlod(_CloudNoiseTex, float4(NoiseXZ(xz, NOISE_HORIZON) / 3600.0 + 0.19, 0.27, min(3.0, lod * 0.5))).a;
            float feather = smoothstep(0.0, 0.42, dens * (0.72 + 0.48 * wispEdge));
            // The last few pixels before the limb fade into the glow above it: the shell's own edge is a razor line, which a
            // half-resolution target can only draw as a staircase.
            float opacity = feather * lerp(0.68, 1.0, dens) * smoothstep(0.02, 0.08, cover) * smoothstep(0.0, 0.055, mu);

            float3 sun = _CloudSunDirection;
            float sunMu = dot(n, sun);
            float day = smoothstep(-0.12, 0.15, sunMu);
            float terminator = exp(-sunMu * sunMu / 0.018) * smoothstep(-0.15, 0.05, sunMu);
            // Two-tap directional relief shading: catches macro cloud banks and finer turret ridges from orbit.
            float2 sunXZ = normalize(sun.xz + 1e-5);
            float fieldSunNear = OrbitField(xz + sunXZ * 450.0, cover, sheet, lod);
            float fieldSunFar = OrbitField(xz + sunXZ * 1400.0, cover, sheet, lod + 0.8);
            float relief = saturate(1.0 - ((fieldSunNear - field) * 5.0 + (fieldSunFar - field) * 3.5));
            float3 orbitSun = lerp(_CloudSunColor, _CloudSunColor * float3(1.25, 0.72, 0.42), terminator * 0.65);
            float3 light = _CloudAmbientColor * float3(0.76, 0.94, 1.28) * 0.58 +
                orbitSun * (0.45 + 0.55 * saturate(sunMu)) * lerp(0.34, 1.05, relief) * lerp(0.82, 1.10, dens) * day;
            float T = exp(-_EarthView.z * exp(-y / 8000.0) * OrbitAirMass(mu));
            float3 colour = lerp(_CloudFogColor, light, T) * opacity;

            // Its shadow on the sea behind the gaps: the ground point the ray reaches, and the cloud over it toward the sun.
            float shadow = 0.0;
            if (opacity < 0.98 && sun.y > 0.03 && ray.y < 0.0)
            {
                float tg = min(ro.y / -ray.y, sceneDistance);
                float2 gxz = ro.xz + ray.xz * tg + sun.xz / sun.y * y;
                float gc = OrbitCover(gxz, row.horizonCover);
                float gd = saturate((OrbitField(gxz, gc, sheet, lod) - (1.0 - gc)) / (0.05 + 0.08 * gc));
                shadow = smoothstep(0.0, 0.3, gd) * 0.55 * day * T;
                deckDistance = opacity > 0.02 ? t : tg;
            }
            else deckDistance = t;
            return float4(colour, opacity + (1.0 - opacity) * shadow);
        }

        // The thin layers (middle alto-, high cirro-) as a 2D field at the layer's mid altitude, from the tape row at the
        // sample: four weighted morphologies (cells, ripples, streaks, veil), each at the row's period rung (CloudBodies.Slab2D
        // is the twin at footprint zero). Two octaves at non-integer scales and a slow warp keep any tile from repeating visibly.
        // SlabCoverMask (SlabMath.SlabCoverMask): sharp below cover 0.15, the old CoverMask from 0.30. Softness 0.5 is the spec's edge.
        float SlabCoverMask(float body, float cover, float softness)
        {
            float edge = max(0.02, 0.5 * cover) * lerp(0.5, 1.5, softness);
            float sharp = saturate((body - (1.0 - cover)) / edge);
            return lerp(sharp, CoverMask(body, cover), smoothstep(0.15, 0.30, cover));
        }

        // The four morphology weights, normalised, any under 0.05 dropped and the rest renormalised (SlabMath.Weights).
        float4 SlabWeights(LayerRow row)
        {
            float sum = row.cells + row.ripples + row.streaks + row.veil;
            if (sum <= 0.0) return float4(0.0, 0.0, 0.0, 1.0);
            float4 w = float4(row.cells, row.ripples, row.streaks, row.veil) / sum;
            w *= step(0.05, w);
            return w / (w.x + w.y + w.z + w.w);
        }

        // The thin layers filter one step coarser than a pixel (Task 13): at the pixel's own footprint the cellular noise still held
        // detail near the pixel grid, and cirrocumulus beat against it as concentric arcs (moire). The extra step rises with the
        // footprint (none at zero, so the CPU twins are untouched).
        float SlabLod(float foot, float period)
        {
            float l = LodFor(foot, period);
            return min(5.0, l + saturate(l));
        }

        // The thin-layer rank law (SlabMath.Rank): the rank of a pattern value is its place in the pattern's own distribution, a Gaussian CDF
        // in the tanh form. The argument is clamped so tanh cannot overflow. SlabSigma is SlabMath.PatternSigma (the measured spreads).
        float SlabRank(float pattern, float sigma)
        {
            float z = clamp((pattern - 0.52) / sigma, -5.0, 5.0);
            return 0.5 + 0.5 * tanh(0.7978846 * (z + 0.044715 * z * z * z));
        }

        float SlabSigma(float3 wts)
        {
            float s = wts.x + wts.y + wts.z;
            return s <= 0.0 ? 0.071 : max(0.02, (wts.x * 0.071 + wts.y * 0.115 + wts.z * 0.082) / s);
        }

        // The weighted pattern value (about 0.52 on average) of a layer at one period. Streak and cell taps fade to their mean
        // once filtered past what the pixel resolves; a morphology with no weight is not fetched. sizeMask (0 large cells, 1 small) is
        // SlabMath.SizeMask of the mesoscale size field.
        // The share of an octave that survives the pixel footprint: full while the footprint is under a twentieth of its lattice, gone from a third (a hash noise has no mip chain,
        // so a lattice finer than the pixel would alias into the stipple the horizon showed). The CPU twin is at footprint zero.
        float OctaveFade(float foot, float lattice)
        {
            return 1.0 - smoothstep(0.05, 0.35, foot / lattice);
        }

        float SlabPattern(float3 g, float layer, LayerRow row, float scale, float2 low, float sizeMask, float patchMask, float foot, float3 wts)
        {
            if (wts.x + wts.y + wts.z <= 0.0) return 0.52;
            // Streak layers keep 30 % of the 27 km warp (SlabMath.StreakWarpCut): it bent fibres into marbled ribbons.
            float2 warp = (low - 0.5) * scale * (1.6 * (1.0 - 0.7 * wts.z / (wts.x + wts.y + wts.z)));
            float2 p = g.xz + warp;
            float2 w = float2(dot(p, _CloudWindDir), dot(p, float2(-_CloudWindDir.y, _CloudWindDir.x)));
            // Rounded taps read the noise where the layer's rotation puts it; streak taps keep their stretch along the wind, so they take
            // the layer's offset only (the aligned layers carry no rotation). The fog bank (layer 2) takes the high layer's.
            float2 np = NoiseXZ(p, layer < 0.5 ? NOISE_MID : NOISE_HIGH);
            float2 nsw = NoiseXZ(w, layer < 0.5 ? NOISE_MID_ALIGNED : NOISE_HIGH_ALIGNED);
            float streak = 0.52, cells = 0.52;
            float2 bend = float2(0.0, 0.0);
            if (wts.z > 0.0)
            {
                // Round 5 streaks (CloudBodies.SlabPattern is the twin): two octaves of smooth value noise stretched along the wind (fibres and broad streaks turned 7 degrees),
                // their weights shifted by a low-frequency width field, broken into dashes of random length by a low-frequency along-wind mask. Only low frequencies bend the coordinate.
                float span = scale * row.aspect;
                float2 sac = nsw;
                if (row.curl > 0.01)
                    sac += (SmoothNoise2(np / (scale * 3.1) + 0.61, SALT_CURL) - 0.5) * scale * 0.8 * row.curl;
                float2 ms = SmoothNoise2(np / (scale * 3.0) + float2(0.29, 0.83), SALT_MEANDER);
                sac.y += (ms.y - 0.5) * scale * 0.9;
                sac.x += (ms.x - 0.5) * span * 0.15;
                float widthField = SmoothNoise2(float2(sac.x / (span * 2.5) + 0.13, sac.y / (scale * 3.0) + 0.71), SALT_STREAK_WIDTH).x;
                float nA = SmoothNoise2(float2(sac.x / (span * 1.4) + 0.37, sac.y / (scale * 0.12) + 0.81), SALT_STREAK_A).x;
                float2 rb = float2(sac.x * 0.9925462 + sac.y * 0.1218693, sac.y * 0.9925462 - sac.x * 0.1218693);
                float nB = SmoothNoise2(float2(rb.x / (span * 0.8) + 0.53, rb.y / (scale * 0.28) + 0.29), SALT_STREAK_B).x;
                float seg = SmoothNoise2(float2(sac.x / (span * 0.9) + 0.77, sac.y / (scale * 0.8) + 0.23), SALT_STREAK_SEG).x;
                float sw = smoothstep(0.2, 0.8, widthField);
                float wA = 0.35 + 0.65 * (1.0 - sw), wB = 0.45 + 0.55 * sw;
                float segF = 0.25 + 1.25 * smoothstep(0.25, 0.75, seg);
                streak = 0.52 + 0.36 * ((wA * OctaveFade(foot, scale * 0.12) * (nA - 0.5) + wB * OctaveFade(foot, scale * 0.28) * (nB - 0.5)) * rsqrt(wA * wA + wB * wB)) * segF;
            }
            if (wts.x + wts.y > 0.0)
            {
                // Round 5 cells (CloudBodies.CellField is the twin): a thresholded sum of three octaves of smooth value noise at 1, 2.3 and 5.1 x 0.14 scale, turned 19, 37 and 71
                // degrees; the coarse octave warps the mid one and both warp the fine one, and a low-frequency size field shifts the weights between fine and coarse.
                // Each octave fades out as the pixel footprint nears its lattice (OctaveFade).
                float cs = scale * 0.45;
                bend = SmoothNoise2(np / (cs * 4.0) + 0.57, SALT_BEND) - 0.5;
                float2 q = np + bend * cs;
                float l1 = scale * 0.14;
                float2 r3 = float2(q.x * 0.3255682 + q.y * 0.9455186, q.y * 0.3255682 - q.x * 0.9455186);
                float2 n3 = SmoothNoise2(r3 / (l1 * 5.1) + float2(0.11, 0.43), SALT_CELL_C);
                float2 r2 = float2(q.x * 0.7986355 + q.y * 0.6018150, q.y * 0.7986355 - q.x * 0.6018150);
                r2 += (n3 - 0.5) * (l1 * 2.3 * 0.8);
                float2 n2 = SmoothNoise2(r2 / (l1 * 2.3) + float2(0.53, 0.19), SALT_CELL_B);
                float2 r1 = float2(q.x * 0.9455186 + q.y * 0.3255682, q.y * 0.9455186 - q.x * 0.3255682);
                r1 += ((n2 - 0.5) + (n3 - 0.5)) * (l1 * 1.2);
                float n1 = SmoothNoise2(r1 / l1 + float2(0.31, 0.77), SALT_CELL_A).x;
                float sizeField = SmoothNoise2(q / (l1 * 12.0) + float2(0.7, 0.2), SALT_CELL_S).x;
                float sblend = smoothstep(0.2, 0.8, sizeField + (sizeMask - 0.5) * 0.5);
                float w1 = 0.2 + 0.45 * sblend, w2 = 0.7, w3 = 1.0 - 0.7 * sblend;
                cells = 0.52 + 0.071 * (w1 * OctaveFade(foot, l1) * (n1 - 0.5) + w2 * OctaveFade(foot, l1 * 2.3) * (n2 - 0.5) + w3 * OctaveFade(foot, l1 * 5.1) * (n3 - 0.5))
                    * rsqrt(w1 * w1 + w2 * w2 + w3 * w3) / 0.226;
            }
            float ripples = cells;
            if (wts.y > 0.0)
            {
                // Parallel rows (altocumulus undulatus, cirrocumulus ripples), only where the Ripples weight is above 0.05 (SlabWeights drops the rest): their amplitude fades once
                // the row spacing is filtered past what the pixel resolves, so the horizon never moires. Round 5: the wavelength varies by about a third (a phase noise of 3 cycles on a
                // lattice of 7 wavelengths), two row sets (1 and 1.43 wavelengths, turned 17 degrees) mix at a weight that follows the size field so rows meet in dislocations, and the
                // patch mask gates the amplitude.
                float wavelength = max(1.0, row.rippleWave);
                float rippleKeep = 1.0 - smoothstep(1.0, 3.0, LodFor(foot, wavelength));
                float2 rowN = SmoothNoise2(np / (wavelength * 7.0) + float2(0.41, 0.17), SALT_ROWS);
                float rows1 = 0.55 + 0.45 * sin((w.y / wavelength + 3.0 * (rowN.x - 0.5)) * 6.2831853 + warp.x / scale * 3.0 + bend.x * 4.0);
                float across2 = w.y * 0.9563 + w.x * 0.2924;
                float rows2 = 0.55 + 0.45 * sin((across2 / (wavelength * 1.43) + 3.0 * (rowN.y - 0.5)) * 6.2831853 + warp.y / scale * 3.0 + bend.y * 3.6 + 1.7);
                float rows = lerp(rows1, rows2, 0.25 + 0.5 * sizeMask);
                float rowKeep = saturate(0.7 + bend.y * 3.5) * lerp(0.35, 1.0, patchMask);
                // rows averages 0.55: dividing by it keeps the pattern's mean at the cells' (CloudBodies.SlabPattern is the twin).
                ripples = cells * lerp(1.0, rows / 0.55, 0.8 * rippleKeep * rowKeep);
            }
            return dot(wts, float3(cells, ripples, streak)) / (wts.x + wts.y + wts.z);
        }

        // One thin layer's 2D field at a map point: pattern, flattening from the veil weight, the
        // edge from SlabCoverMask (with the Detail-independent rank, the covered area follows Cover) and the interior density
        // from Detail. No altitude profile and no strength.
        float Slab2D(float3 g, float layer, LayerRow row, float foot)
        {
            float cover = row.cover * EyeCloudKeep(g);
            float blastKeep = BlastCloudKeep(g);
            if (cover <= 0.005 || blastKeep <= 0.001) return 0.0;
            // Mesoscale patches (a layer is never uniform across the whole map) and a slow warp
            // that bends the streaks (hooked cirrus) and breaks the tile period: one fetch.
            float2 nlow = NoiseXZ(g.xz, layer < 0.5 ? NOISE_MID : NOISE_HIGH);
            // Round 6: the two mesoscale fetches are trilinear reads of a coarse mip, whose iso-contours are straight lines: the patch mask drew triangles and diamonds (sky 11). Bend the
            // lookup point by smooth noise first (SlabMath.MesoWarpTile / MesoWarpAmp; CloudBodies.Slab2D is the twin). Hash noise has no mip chain, so it fades with the footprint.
            nlow += (SmoothNoise2(nlow / 2400.0 + float2(0.37, 0.19), SALT_MESO) - 0.5) * (900.0 * OctaveFade(foot, 2400.0));
            float2 low = tex3Dlod(_CloudNoiseTex, float4(nlow / 27000.0 + 0.27, 0.71, 1.5)).rg;
            float patch = low.g;
            // The patch field (R) and the cell-size field (G) of a second mesoscale fetch at another tile (SlabMath.PatchTile).
            float2 mk = tex3Dlod(_CloudNoiseTex, float4(nlow / 31000.0 + float2(0.63, 0.19), 0.37, 1.5)).rg;
            float sizeMask = smoothstep(0.15, 0.85, mk.y);
            float4 wts = SlabWeights(row);
            float2 sp = LadderSplit(row.periodRung);
            float pat0 = 0.0, pat1 = 0.0;
            float patchMask = smoothstep(0.38, 0.66, mk.x);
            if (sp.y < 0.98) pat0 = SlabPattern(g, layer, row, PeriodMetres(sp.x), low, sizeMask, patchMask, foot, wts.xyz);
            if (sp.y > 0.02) pat1 = SlabPattern(g, layer, row, PeriodMetres(sp.x + 1.0), low, sizeMask, patchMask, foot, wts.xyz);
            float pattern = LadderMix(pat0, pat1, sp.y, 0.52);
            // The cover law (SlabMath.Rank): the rank is the pattern's place in its own distribution, so a layer covers about its Cover
            // however crisp or flat it is; Detail only scales the density inside the cover (the return below).
            float rank = SlabRank(pattern, SlabSigma(wts.xyz) * 1.25);
            float body = lerp(rank, 0.7 + 0.3 * rank, wts.w);
            // The mesoscale cover: the old slow modulation, times the patch mask that clusters the cover into patches and clears the lanes between
            // (SlabMath.PatchMask / Patchiness / PatchFactor / CoverTrim).
            float patchiness = (1.0 - smoothstep(0.6, 1.0, cover)) * (1.0 - wts.w);
            float c = saturate(cover * lerp(1.05 + (1.4 * wts.z + 1.2 * (1.0 - wts.z - wts.w)) * (1.0 - smoothstep(0.02, 0.3, cover)), 1.0, wts.w) * (0.55 + 0.9 * saturate(0.5 + (patch - 0.52) * 3.16)) *
                lerp(1.0, smoothstep(0.38, 0.66, mk.x) * 2.17, patchiness));
            // How deep a point sits inside the cover (0 at the edge, 1 at the top rank): Detail turns it into density.
            float depth = saturate((rank - (1.0 - c)) / max(c, 0.05));
            float interior = lerp(0.2 + 0.8 * depth, body, wts.w);
            float outMask = SlabCoverMask(body, c, row.softness) * lerp(1.0, interior, lerp(sqrt(row.detail), row.detail, wts.w)) * blastKeep;
            float microKeep = OctaveFade(foot, 1200.0) * (1.0 - wts.w) * row.detail;
            if (outMask > 0.002 && microKeep > 0.01 && (wts.z > 0.05 || wts.x > 0.05))
            {
                float2 wn = wts.z > wts.x ? NoiseXZ(float2(dot(g.xz, _CloudWindDir) * 0.28, dot(g.xz, float2(-_CloudWindDir.y, _CloudWindDir.x))), NOISE_HIGH_ALIGNED) : nlow;
                float4 wispTap = _CloudDetailTex.SampleLevel(sampler_CloudDetailTex, float3(wn / 2200.0 + 0.19, 0.37), LodFor(foot, 2200.0));
                float wispMod = lerp(1.0, 0.72 + 0.56 * wispTap.a, 0.55 * wts.z * microKeep) *
                    lerp(1.0, 0.80 + 0.42 * wispTap.g, 0.40 * wts.x * microKeep);
                outMask = saturate(outMask * wispMod);
            }
            return outMask;
        }

        // The layer's vertical profile saturate(5.2 h (1 - h)) and its integral (SlabMath.Profile / Integral).
        float SlabProfile(float h)
        {
            return (h <= 0.0 || h >= 1.0) ? 0.0 : min(1.0, 5.2 * h * (1.0 - h));
        }

        float SlabRise(float h) { return 5.2 * (0.5 * h * h - h * h * h / 3.0); }

        float SlabF(float h)
        {
            const float h1 = 0.2598076; // (1 - sqrt(1 - 4 / 5.2)) / 2: where the profile reaches 1
            h = saturate(h);
            float f = SlabRise(min(h, h1));
            if (h > h1) f += min(h, 1.0 - h1) - h1;
            if (h > 1.0 - h1) f += SlabRise(h1) - SlabRise(1.0 - h);
            return f;
        }

        // The optical weight of a ray sample spanning altitudes [lo, hi] through a layer [baseY, topY]: the mean of the profile
        // over the sample (SlabMath.Overlap). Length x overlap x density is the sample's optical depth whatever the slant.
        float SlabOverlap(float lo, float hi, float baseY, float topY)
        {
            if (hi < lo) { float t = lo; lo = hi; hi = t; }
            float thick = topY - baseY;
            if (thick <= 0.0) return 0.0;
            float span = hi - lo;
            if (span < 40.0) return SlabProfile(((lo + hi) * 0.5 - baseY) / thick);
            float ha = saturate((lo - baseY) / thick), hb = saturate((hi - baseY) / thick);
            if (hb <= ha) return 0.0;
            return thick * (SlabF(hb) - SlabF(ha)) / span;
        }

        struct SlabLayer
        {
            float3 colour;
            float opacity;
            float weightedDistance;
        };

        struct SlabLayers
        {
            SlabLayer front;
            SlabLayer back;
        };

        void ScaleSlabs(inout SlabLayers s, float k)
        {
            s.front.colour *= k; s.front.opacity *= k; s.front.weightedDistance *= k;
            s.back.colour *= k; s.back.opacity *= k; s.back.weightedDistance *= k;
        }

        // Look pass round 4, the tone shoulder: cloud light is linear HDR (a sunlit face toward the sun summed to 2-3) and the display
        // clipped every sunlit lobe to flat 255 white (about 17 of 47 skies). Linear up to the knee, then a tanh roll-off to one: the lit
        // side keeps its form, and storms flashed by lightning stop clipping too. Per channel, so the warm sun tint desaturates to white
        // in the brightest parts, as film does. GPU-only (the CPU twins are densities).
        // Round 6: a rational shoulder (t / (1 + t)) instead of tanh. tanh reached its ceiling within a knee width, so every lit face above about 1.6 came out the same flat
        // white (7-37 % of the sky pixels of skies 10, 17, 23, 27, 41 over 0.93); this one keeps gradation up to a light of 3 and costs less.
        float3 CloudShoulder(float3 x, float knee, float room)
        {
            float3 t = max(x - knee, 0.0) / room;
            return min(x, knee) + room * t / (1.0 + t);
        }

        // Luminance-preserving filmic highlight compression: keeps sunlit tops bright white while protecting sunsets.
        float3 CloudFilmic(float3 light)
        {
            float lum = max(dot(light, float3(0.2126, 0.7152, 0.0722)), 1e-4);
            float mapped = lum <= 1.25 ? lum : 1.25 + 1.55 * ((lum - 1.25) / 1.55) / (1.0 + (lum - 1.25) / 1.55);
            light *= mapped / lum;
            return lerp(light, mapped.xxx, saturate((lum - 2.3) * 0.22));
        }

        // Round 4: the in-scatter toward a cloud takes the cloud's own shade. Airlight was the full horizon colour for every sample, so a
        // shaded base 15 km away came out at about half the luminance of the fog (lit/dark of distant fair-weather cumulus stuck at 1.7,
        // overcast sheets at 1.1-1.4: flat). Air in the shadow of a cloud or a deck is dimmer too; the fog keeps 35 % of its brightness
        // at black and all of it from a luminance of 0.85 up, so lit tops and clear sky are unchanged.
        // The shading only holds while the air in the cloud's shadow is a real part of the path (tens of km). From 10 km it gives way to the
        // plain fog colour (from 10 km, fully by 60 km): shaded fog made distant cloud dark smudges on the horizon that more haze could never brighten.
        float3 ShadedFog(float3 light, float distance)
        {
            float l = dot(light, float3(0.2126, 0.7152, 0.0722));
            // Round 6: the shaded airlight is darker (0.35 -> 0.10 of the fog at black, curved) and sky-blue, so a distant shaded base keeps its depth against a lit top.
            float s = saturate(l / 0.85);
            // 2026-10-26 (user's airliner photos): distant shaded cumulus read as pale blue-grey haze, never dark smudges: floor 0.10 -> 0.40.
            float3 shaded = _CloudFogColor * lerp(0.40, 1.0, pow(s, 1.4)) * lerp(float3(0.88, 0.96, 1.10), 1.0, s);
            return lerp(shaded, _CloudFogColor, smoothstep(10000.0, 60000.0, distance));
        }

        void AddSlabSample(inout SlabLayer layer, float optical, float3 light, float distance)
        {
            float contribution = (1.0 - layer.opacity) * (1.0 - exp(-optical));
            layer.colour += contribution * light;
            layer.opacity += contribution;
            layer.weightedDistance += contribution * distance;
        }

        void FinishSlab(inout SlabLayer layer, float3 ro, float3 ray)
        {
            if (layer.opacity <= 0.0) return;
            float depth = layer.weightedDistance / layer.opacity;
            float fade = 1.0 - smoothstep(CLOUD_HORIZON_FADE, CLOUD_HORIZON_LIMIT, depth);
            float air = CloudAir(depth, ro.y, ro.y + ray.y * depth);
            layer.colour = lerp(ShadedFog(layer.colour / layer.opacity, depth) * layer.opacity, layer.colour, air) * fade;
            layer.opacity *= fade;
            layer.weightedDistance *= fade;
        }

        void AppendSlab(inout SlabLayer nearLayer, SlabLayer farLayer)
        {
            float transmit = 1.0 - nearLayer.opacity;
            nearLayer.colour += transmit * farLayer.colour;
            nearLayer.weightedDistance += transmit * farLayer.weightedDistance;
            nearLayer.opacity += transmit * farLayer.opacity;
        }

        // Sun light forward-scattered through cloud, by the cosine to the sun: 0.45 in a ~7 degree core, 0.10 in a ~22 degree skirt (2026-10-18).
        float SunGlowLobes(float cosine)
        {
            float a = 1.0 - cosine;
            return 0.45 * exp(-a * 130.0) + 0.10 * exp(-a * 14.0);
        }

        // March one chord (layer 0 = middle, 1 = high, 2 = the console fog bank), split around the opaque cloud's representative
        // distance. Camera altitude alone cannot order a nearby storm against an oblique layer. The chord [y0, y1] is the
        // tape-wide range of the layer; each sample reads its own row, so a base that changes along the tape is followed, and is
        // weighed by the part of the local layer its piece of chord crosses (SlabOverlap). Long chords get more samples and blur
        // the pattern to their step instead of aliasing.
        SlabLayers MarchSlab(float3 ro, float3 ray, float limit, float splitDistance, float layer, float y0, float y1,
            float phase, float jitter)
        {
            SlabLayers result = (SlabLayers)0;
            // A tape with no such layer costs nothing (spec 7.4).
            bool present = layer < 0.5 ? _TapeFlags.x > 0.5 : layer < 1.5 ? _TapeFlags.y > 0.5 : _FogBank > 0.005;
            if (!present || y1 <= y0) return result;
            // Inside the layer a level ray must not be skipped (a one-pixel gap at the
            // horizon) nor stretched to the horizon limit (ten samples over 1200 km drew a
            // bright speckled line); 60 km of layer is already opaque.
            bool insideSlab = ro.y > y0 && ro.y < y1;
            if (!insideSlab && abs(ray.y) < 0.0005) return result;
            float slope = abs(ray.y) < 0.0005 ? (ray.y < 0.0 ? -0.0005 : 0.0005) : ray.y;
            float ta = (y0 - ro.y) / slope, tb = (y1 - ro.y) / slope;
            float t0 = max(0.0, min(ta, tb)), t1 = min(max(ta, tb), insideSlab ? min(limit, 60000.0) : limit);
            if (t1 <= t0) return result;
            float span = t1 - t0;
            // A steep chord through a thin layer is one sample (a 2D texture, in effect);
            // grazing chords get up to 10 mildly stretched samples with early-out on opaque decks.
            float samples = clamp(ceil(span / 9500.0), 1.0, 10.0);
            float slant = length(ray.xz);
            bool single = samples < 1.5;
            float sinE = max(abs(ray.y), 0.02);
            float aniso = 1.0 + 4.0 * (1.0 - smoothstep(0.06, 0.22, sinE));
            float slantGain = layer < 1.5 ? pow(sinE, 0.15) : 1.0;

            [loop]
            for (int n = 0; n < 10; n++)
            {
                if (n >= samples) break;
                float s0 = t0 + span * pow(n / samples, 1.25);
                float s1 = t0 + span * pow((n + 1.0) / samples, 1.25);
                if (result.front.opacity >= 0.96 && s0 < splitDistance) break;
                float stepLength = s1 - s0;
                float patternFoot = single ? 0.0 : stepLength * 0.5 * slant * saturate((span - 6000.0) / 18000.0);
                float t = lerp(s0, s1, single ? 0.5 : jitter);
                float3 g = ro + ray * t;
                // (HLSL has no ?: on structs.)
                LayerRow row;
                if (layer > 1.5) row = FogRow(); else row = TapeLayer(TapeS(g.xz), layer);
                if (row.cover <= 0.005) continue;
                // Round 6: a thin layer dissolves into the haze over the last five degrees (its streaks and cells, foreshortened to nothing, were the converging wedges and stipple at the
                // horizon of skies 2, 3, 5 and 7); a full deck keeps its horizon.
                float horizonKeep = layer < 1.5 ? lerp(smoothstep(0.02, 0.09, sinE), 1.0, smoothstep(0.45, 0.75, row.cover)) : 1.0;
                // The altitudes this sample's piece of the chord spans, against the local layer.
                float yA = ro.y + ray.y * s0, yB = ro.y + ray.y * s1;
                float overlap = SlabOverlap(yA, yB, row.baseY, row.baseY + row.thick);
                if (overlap <= 0.002) continue;
                g.y = row.baseY + 0.5 * row.thick;
                // Horizon band (2026-10-14): where the cells foreshorten below a pixel the layer is not erased (that left a clear strip
                // above every horizon) but replaced by its own statistics: cover x a typical interior, broken up by one cheap 38 km
                // mesoscale noise. Hundreds of foreshortened cells stack in a grazing pixel, so the mean is what the eye would see;
                // it cannot alias, and skipping Slab2D there makes the band cheaper than the pattern it replaces.
                float bandMean = 0.0;
                if (layer < 1.5 && horizonKeep < 0.999)
                    bandMean = row.cover * 0.55 * (0.45 + 1.1 * SmoothNoise2(g.xz / 38000.0 + float2(0.13, 0.71), SALT_DECK_A).x);
                float pattern = horizonKeep > 0.001 ? Slab2D(g, layer, row, max(t * _CloudPixelAngle * aniso, patternFoot)) : 0.0;
                float d = lerp(bandMean, pattern, horizonKeep) * row.strength * slantGain;
                if (d <= 0.002) continue;
                // Thin cloud: its own depth toward the sun is all that shades it.
                float toSun = row.thick * 0.5 / max(0.12, _CloudSunDirection.y);
                float direct = exp(-d * toSun * 0.003);
                // Look pass round 4: the old constant 0.22 sun fill lit a thick sheet the same from every direction (lit/dark 1.1-1.5, luma
                // deviation under 0.02). It is now a dim base plus a glow toward the sun (hotspot, the reference's "light hotspot where the sun
                // is"), and the sum goes through the shoulder so a thin layer facing the sun no longer clips flat white.
                // 2026-10-18: the same plateau as the deck glow (a flat disc around the sun out to ~30 degrees); now the lobes, scaled to peak 1.
                float slabGlow = SunGlowLobes(dot(ray, _CloudSunDirection)) / 0.55;
                // A full deck of thin layer has no structure to light either (sky 27): the same two mesoscale lights as the low decks, gated by the layer's cover.
                float deckGate = layer < 1.5 ? smoothstep(0.55, 0.9, row.cover) : 0.0;
                // Darkens by at most 0.15 and brightens by up to 0.75: the density check holds that a middle layer seen through 40 km of air is visibly present (colour over 0.4; its probe sits at slabN 0.35,
                // where the colour is 0.50 x this factor), and the deck needs both sides to read as structure (lit/dark of the altostratus decks 31, 33, 38 fell under 1.5 when it only brightened).
                float slabN = SmoothNoise2(g.xz / 5200.0 + float2(0.37, 0.58), SALT_DECK_A).x * 0.65 + SmoothNoise2(g.xz / 1900.0 + float2(0.81, 0.12), SALT_DECK_B).x * 0.35;
                float slabMod = 1.0 + deckGate * (slabN < 0.5 ? 1.0 : 1.5) * (slabN - 0.5);
                float3 light = CloudShoulder((_CloudAmbientColor * float3(0.85, 0.96, 1.18) * 0.64 +
                    _CloudSunColor * (direct * lerp(1.0, phase, 0.6) * 0.7 + 0.08 + 0.60 * slabGlow)) * slabMod, 0.62, 0.30);
                float segmentStart = s0;
                float frontLength = clamp(splitDistance - segmentStart, 0.0, stepLength);
                float backLength = stepLength - frontLength;
                if (frontLength > 0.0)
                    AddSlabSample(result.front, d * overlap * frontLength * 0.003, light,
                        segmentStart + frontLength * jitter);
                if (backLength > 0.0)
                    AddSlabSample(result.back, d * overlap * backLength * 0.003, light,
                        segmentStart + frontLength + backLength * jitter);
            }
            FinishSlab(result.front, ro, ray);
            FinishSlab(result.back, ro, ray);
            return result;
        }

        float Phase(float cosine, float g)
        {
            // Henyey-Greenstein, normalised to an isotropic value of one.
            // A numerical epsilon must not clip the forward lobe into a broad flat halo.
            // The lobe weights below control its energy instead of changing its shape.
            float inverse = rsqrt(max(0.001, 1.0 + g * g - 2.0 * g * cosine));
            return (1.0 - g * g) * inverse * inverse * inverse;
        }

        // Jendersie & d'Eon (SIGGRAPH 2023) analytic Draine cloud-droplet phase function, normalised to isotropic 1.
        float PhaseDraine(float u, float g, float a)
        {
            float g2 = g * g;
            float inv = rsqrt(max(0.001, 1.0 + g2 - 2.0 * g * u));
            return ((1.0 - g2) * inv * inv * inv) * (1.0 + a * u * u) / (1.0 + a * (1.0 + 2.0 * g2) / 3.0);
        }

        // Independent precipitation optics from the displayed weather maps. Cloud
        // density, wetness, local falling rain and shadows retain their own authority.
        float _CloudRainVisuals;

        struct RainCurtainLayer
        {
            float3 colour;           // Premultiplied, with its own aerial perspective.
            float opacity;
            float weightedDistance; // Visible contribution times ray distance.
        };

        struct RainCurtainLayers
        {
            RainCurtainLayer front;
            RainCurtainLayer back;
        };

        void AccumulateRainCurtain(inout RainCurtainLayer layer, float opticalDepth,
            float3 light, float distance)
        {
            float contribution = (1.0 - layer.opacity) * (1.0 - exp(-min(20.0, opticalDepth)));
            layer.colour += contribution * light;
            layer.weightedDistance += contribution * distance;
            layer.opacity += contribution;
        }

        bool ClipRainCurtainHeight(float cameraHeight, float rayVertical, float ceiling,
            inout float start, inout float finish)
        {
            if (abs(rayVertical) < 0.00001)
                return cameraHeight >= -30.0 && cameraHeight <= ceiling && finish > start;
            float lowerT = (-30.0 - cameraHeight) / rayVertical;
            float upperT = (ceiling - cameraHeight) / rayVertical;
            start = max(start, min(lowerT, upperT));
            finish = min(finish, max(lowerT, upperT));
            return finish > start;
        }

        RainCurtainLayers MarchRainCurtain(float3 origin, float3 ray, float sceneDistance,
            float jitter, float phase, float cloudDistance)
        {
            RainCurtainLayers result = (RainCurtainLayers)0;
            const float nearLimit = 1500.0;
            float start = nearLimit;
            float finish = min(sceneDistance, 40000.0);
            // The client setting and displayed-map maximum gate before any map fetch.
            if (_CloudRainVisuals <= 0.001 || finish <= nearLimit ||
                _WeatherMapSpan <= 1.0 || _WeatherFarSpan <= 1.0) return result;

            float3 ro = origin + _CloudWorldOffset;
            if (!ClipRainCurtainHeight(ro.y, ray.y, _CloudAltitudeBounds.y, start, finish)) return result;
            // Eight bounded intervals reuse the existing temporal ray jitter. This
            // coarse quadrature can miss a narrow distant core; it adds no 3D taps.
            [loop]
            for (int k = 0; k < 8; k++)
            {
                float a = k / 8.0, b = (k + 1.0) / 8.0;
                float s0 = start + (finish - start) * a * a;
                float s1 = start + (finish - start) * b * b;
                // Per-pixel phase breaks the fixed interval rings; distant intervals span kilometres, so they settle to the
                // midpoint (as the hero stream does) instead of boiling.
                float j = clamp(lerp(jitter, 0.5, smoothstep(15000.0, 40000.0, s0)), 0.1, 0.9);
                float t = lerp(s0, s1, j);
                float3 p = ro + ray * t;

                float4 weather, profile;
                float farShare;
                if (!SampleWeather(p.xz, weather, profile, farShare) || profile.a <= 0.02) continue;
                float baseY = MapWord(profile.b, profile.g) * CLOUD_BASE_RANGE;
                // profile.r: snow fraction (CloudMaps). Snow hangs from the base as a soft veil, not a sharp-topped shaft.
                float snow = profile.r;
                float top = baseY + lerp(40.0, 250.0, snow);
                if (!ClipRainCurtainHeight(ro.y, ray.y, top, s0, s1)) continue;
                t = lerp(s0, s1, j);
                p = ro + ray * t;
                float heightGate = (1.0 - smoothstep(baseY - lerp(180.0, 900.0, snow), top, p.y)) *
                    smoothstep(-30.0, lerp(0.0, 300.0, snow), p.y);
                float rangeGate = smoothstep(nearLimit, 3500.0, t) *
                    (1.0 - smoothstep(32000.0, 40000.0, t));
                // Cloud coverage fades at the map edge; profile rain needs its own
                // fade so the field cannot end as a vertical precipitation wall.
                float mapEdge = 0.5 - max(abs(p.x), abs(p.z)) / _WeatherFarSpan;
                float mapGate = smoothstep(0.0, 0.08, mapEdge);
                float rain = saturate((profile.a - 0.02) / 0.98);
                // Snowfall cuts visibility harder per mm/h than rain.
                float extinction = 0.00022 * pow(rain, 0.85) * heightGate * rangeGate * mapGate * lerp(1.0, 1.8, snow);
                if (extinction <= 0.0) continue;

                float coverShade = 1.0 - 0.75 * saturate(max(weather.r, weather.b));
                float3 light = _CloudAmbientColor * 0.55 + _CloudGroundColor * 0.10 +
                    _CloudSunColor * (0.02 * coverShade * min(max(phase, 0.0), 2.0));
                // Flakes scatter broadly and bright: a white-grey veil with almost no sun lobe.
                light = lerp(light, _CloudAmbientColor * 0.85 + _CloudGroundColor * 0.12 + _CloudSunColor * (0.08 * coverShade), snow);
                if (_CloudFlash > 0.001)
                {
                    float flashA = saturate(1.0 - length(p - _CloudFlashA.xyz) / 12000.0);
                    float flashB = saturate(1.0 - length(p - _CloudFlashB.xyz) / 12000.0);
                    light += float3(0.65, 0.75, 1.0) * 0.4 *
                        (flashA * flashA * saturate(_CloudFlashA.w) +
                         flashB * flashB * saturate(_CloudFlashB.w));
                }
                // Clouds collapse to one representative depth: front/back ordering
                // approximates their volume rather than interleaving every sample.
                float frontLength = clamp(cloudDistance - s0, 0.0, s1 - s0);
                float backLength = (s1 - s0) - frontLength;
                float frontT = s0 + frontLength * j;
                float backT = s0 + frontLength + backLength * j;
                // Each half keeps its own atmosphere/depth: do not haze near rain
                // using a far cloud's representative distance.
                if (frontLength > 0.0)
                {
                    float3 frontLight = lerp(_CloudFogColor, light,
                        AirTransmittance(frontT, ro.y, ro.y + ray.y * frontT));
                    AccumulateRainCurtain(result.front, extinction * frontLength, frontLight, frontT);
                }
                if (backLength > 0.0)
                {
                    float3 backLight = lerp(_CloudFogColor, light,
                        AirTransmittance(backT, ro.y, ro.y + ray.y * backT));
                    AccumulateRainCurtain(result.back, extinction * backLength, backLight, backT);
                }
            }
            return result;
        }

        float4 CompositeRainCurtain(float4 cloud, inout float cloudDistance, RainCurtainLayers rain)
        {
            // Exact identity also preserves the depth of a dry/disabled cloud view.
            if (rain.front.opacity + rain.back.opacity <= 0.0) return cloud;
            float frontTransmit = 1.0 - rain.front.opacity;
            float cloudTransmit = 1.0 - cloud.a;
            float3 colour = rain.front.colour + frontTransmit *
                (cloud.rgb + cloudTransmit * rain.back.colour);
            float opacity = rain.front.opacity + frontTransmit *
                (cloud.a + cloudTransmit * rain.back.opacity);
            float weightedDistance = rain.front.weightedDistance + frontTransmit *
                (cloud.a * cloudDistance + cloudTransmit * rain.back.weightedDistance);
            if (opacity > 0.002) cloudDistance = weightedDistance / opacity;
            return float4(colour, opacity);
        }

        bool RayBox(float3 ro, float3 rd, float2 heights, out float start, out float finish)
        {
            float3 safeDir = rd + (1.0 - abs(sign(rd))) * 1e-6;
            float3 inv = 1.0 / safeDir;
            float3 lower = float3(-_WeatherFarSpan * 0.5, heights.x, -_WeatherFarSpan * 0.5);
            float3 upper = float3(_WeatherFarSpan * 0.5, heights.y, _WeatherFarSpan * 0.5);
            float3 lo = (lower - ro) * inv;
            float3 hi = (upper - ro) * inv;
            float3 a = min(lo, hi), b = max(lo, hi);
            start = max(0.0, max(a.x, max(a.y, a.z)));
            finish = min(b.x, min(b.y, b.z));
            return finish > start;
        }

        // The whole sky along one view ray: premultiplied colour and opacity.
        // origin: local camera position; ray: unit view direction; sceneDistance: metres to the
        // first opaque surface (or CLOUD_HORIZON_LIMIT for sky); pixel: screen pixel (dither).
        // Hill mist (2026-11-06, user: vanilla's low mist wraps the hills, ours ends on a flat base that cuts the ridge). The deck's moisture
        // gathers against high ground: banks of mist hug the terrain this ray hits, thickening toward the deck's base so a ridge that reaches
        // it fades into the cloud instead of meeting a hard line, with broken shelves lower down. Terrain pixels only (the depth hit is the
        // ground), six fixed-position samples over the last stretch before the hit, behind everything the march saw. View-dependent mist on
        // the ground's surface, not a cloud body (tuned live 2026-11-06 on sky 31 over the Free Flight hills): CloudBodies, the cookie and the in-cloud test do not carry it, like the composite's haze.
        // ro is global, the result premultiplied; mistDistance is its opacity-weighted distance.
        float4 TerrainMist(float3 ro, float3 ray, float sceneDistance, float ign, out float mistDistance)
        {
            mistDistance = sceneDistance;
            float3 hit = ro + ray * sceneDistance;
            float4 weather, profile;
            float farShare;
            if (!SampleWeather(hit.xz, weather, profile, farShare)) return 0.0;
            float layer = weather.r;
            float rain = profile.a;
            float baseY = MapWord(profile.b, profile.g) * CLOUD_BASE_RANGE;
            // Moisture: a broken or overcast low deck overhead, more under rain. Fair skies stay crisp.
            float wet = saturate(saturate((layer - 0.30) / 0.45) * 0.85 + saturate(rain * 4.0) * 0.35);
            // Only terrain within ~1.4 km under the base (and anything inside it) gathers mist.
            float reachHit = smoothstep(baseY - 1400.0, baseY - 200.0, hit.y);
            if (wet * reachHit < 0.02) return 0.0;
            // The last stretch before the hit: a few hundred metres up close, kilometres on a distant ridge.
            float span = min(sceneDistance, clamp(sceneDistance * 0.12, 500.0, 3500.0));
            float step = span / 6.0;
            float foot = max(sceneDistance * _CloudPixelAngle, step * 0.35);
            float lod = LodFor(foot, 2400.0);
            float fineLod = LodFor(foot, 650.0);
            bool fineOn = foot < 400.0;
            float transmit = 1.0;
            float3 colour = 0.0;
            float weighted = 0.0;
            // Lit like a deck's base: sky light from the open sides, the ground's bounce, little sun under a full deck.
            float3 light = _CloudAmbientColor * float3(0.86, 0.96, 1.12) * 0.62 + _CloudGroundColor * 0.30 +
                _CloudSunColor * 0.30 * (1.0 - saturate(layer));
            [loop]
            for (int i = 0; i < 6; i++)
            {
                float t = sceneDistance - span + step * (i + lerp(0.25, 0.75, ign));
                float3 p = ro + ray * t;
                // Height over the hit: mist lies on the slopes, a bank in front of a ridge at the ridge's own height.
                float above = p.y - hit.y;
                float hug = exp(-max(0.0, above) / 260.0) * exp(-(sceneDistance - t) / max(600.0, span * 0.6));
                // Thicker toward the base, where a ridge meets the deck (cap cloud); thin shelves lower down.
                float cap = smoothstep(baseY - 1400.0, baseY - 60.0, p.y);
                float3 ng = NoiseG(p, NOISE_LOW);
                float banks = tex3Dlod(_CloudNoiseTex, float4((ng.xz - _CloudWindOffset) / 2600.0 + 0.43, p.y / 520.0 + 0.17, lod)).r;
                if (fineOn)
                {
                    float wisp = tex3Dlod(_CloudNoiseTex, float4((ng.xz - _CloudWindOffset * 1.3) / 650.0 + 0.11, p.y / 240.0 + 0.59, fineLod)).g;
                    banks = lerp(banks, banks * 0.7 + wisp * 0.3, 1.0 - smoothstep(150.0, 400.0, foot));
                }
                float density = wet * hug * smoothstep(0.57 - 0.22 * cap, 0.81 - 0.15 * cap, banks + cap * 0.12) * lerp(0.3, 1.0, cap);
                if (density <= 0.002) continue;
                float absorb = exp(-density * step * 0.0054);
                float contribution = transmit * (1.0 - absorb);
                float air = CloudAir(t, ro.y, p.y);
                colour += contribution * lerp(ShadedFog(light, t), light, air);
                weighted += contribution * t;
                transmit *= absorb;
            }
            float opacity = 1.0 - transmit;
            if (opacity > 0.0001) mistDistance = weighted / opacity;
            return float4(colour, opacity);
        }

        // ---- the cloud cache -------------------------------------------------------------------------
        // The renderer (2026-11-30). Four camera-centred volumes, each three times wider than the one inside it, hold the weather model's
        // coarse shape (R; G = the share of it that is a smooth sheet), and four its light: what is left of the sun (R) and of the sky
        // overhead (G). CloudCache.cs bakes a few slices of each a frame with Density itself, so every genus, set-piece and blast hole
        // is in them; the march below reads a texel or two a step and erodes them into billows at the sample's own scale, instead of
        // evaluating Density and four sun taps at every step. Texels are 94 m to 11 km out, 280 m to 33 km, 840 m to 100 km and 2.5 km
        // beyond. World-anchored and wrapped in xz: flying re-bakes only what came into range. Altitude is stored as
        // sqrt(y / CACHE_TOP), which gives 60 m slices at 500 m and 240 m at 8 km in the nearest volume.
        #define CACHE_TOP 16000.0
        // Extinction per metre of full cloud: sight ends about 45 m into it, as in a real cumulus.
        #define CLOUD_SIGMA 0.022
        #define CACHE_SUN_TAU_MAX 14.0
        #define CACHE_SKY_TAU_MAX 10.0
        // One sampler for all eight (they are set up alike): a sampler each ran past the sixteen a pixel shader may have.
        Texture3D _CloudCache0, _CloudCache1, _CloudCache2, _CloudCache3, _CloudLight0, _CloudLight1, _CloudLight2, _CloudLight3;
        SamplerState sampler_CloudCache0;
        float4 _CloudCacheSpan;   // metres across each volume
        float4 _CloudCacheCentre; // xz: the global position the volumes follow
        float4 _CacheBake;        // the slice being baked: x span, y slice count, z slice, w 1 / texels across
        float _CloudFuzz;         // the CloudFuzz setting, 0..1: firm cauliflower to cotton candy

        float4 CacheUvw(float3 g, float span) { return float4(g.xz / span, sqrt(saturate(g.y / CACHE_TOP)), 0.0); }

        // 1 well inside a volume, 0 from 94 % of the way to its edge (where the wrap seam and stale slices are). By distance, so the
        // hand-over between two volumes is a ring around the camera and not a square.
        float CacheReach(float3 g, float span)
        {
            return 1.0 - smoothstep(0.78, 0.94, length(g.xz - _CloudCacheCentre.xz) * 2.0 / span);
        }

        float2 CacheTap(int k, float3 g)
        {
            float4 uvw = CacheUvw(g, _CloudCacheSpan[k]);
            if (k == 0) return _CloudCache0.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg;
            if (k == 1) return _CloudCache1.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg;
            if (k == 2) return _CloudCache2.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg;
            return _CloudCache3.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg * CacheReach(g, _CloudCacheSpan.w);
        }

        float2 LightTap(int k, float3 g)
        {
            float4 uvw = CacheUvw(g, _CloudCacheSpan[k]);
            if (k == 0) return _CloudLight0.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg;
            if (k == 1) return _CloudLight1.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg;
            if (k == 2) return _CloudLight2.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg;
            // Linear optical depth: 0 outside the outer volume rim = open sky.
            return _CloudLight3.SampleLevel(sampler_CloudCache0, uvw.xyz, 0.0).rg * CacheReach(g, _CloudCacheSpan.w);
        }

        // The finest volume that holds g, and how far inside its rim g is (1 inside, falling to 0 across the rim).
        int CacheLevel(float3 g, out float inside)
        {
            inside = CacheReach(g, _CloudCacheSpan.x);
            if (inside > 0.0) return 0;
            inside = CacheReach(g, _CloudCacheSpan.y);
            if (inside > 0.0) return 1;
            inside = CacheReach(g, _CloudCacheSpan.z);
            if (inside > 0.0) return 2;
            inside = 1.0;
            return 3;
        }

        // The shape at g: its own volume's, handed over to the next across the rim.
        float2 CacheShape(float3 g)
        {
            if (g.y <= -30.0 || g.y >= CACHE_TOP) return 0.0;
            float inside;
            int k = CacheLevel(g, inside);
            float2 fine = CacheTap(k, g);
            return inside >= 1.0 ? fine : lerp(CacheTap(k + 1, g), fine, inside);
        }

        // The same shape one volume coarser. Texels three times wider make it the shape blurred over a few of its own texels: zero only
        // where no cloud is near (the march's empty test), and a slope to erode along. Every band of distance has one, so billows are
        // carved the same way at 5 km and at 50; the last volume has nothing coarser and stands in for itself.
        float2 CacheBlur(float3 g)
        {
            if (g.y <= -30.0 || g.y >= CACHE_TOP) return 0.0;
            float inside;
            int k = min(CacheLevel(g, inside) + 1, 3);
            float2 fine = CacheTap(k, g);
            return inside >= 1.0 || k == 3 ? fine : lerp(CacheTap(k + 1, g), fine, inside);
        }

        // x: normalized optical depth toward the sun, y: normalized optical depth toward the zenith.
        float2 CacheLight(float3 g)
        {
            float inside;
            int k = CacheLevel(g, inside);
            float2 fine = LightTap(k, g);
            return inside >= 1.0 || k == 3 ? fine : lerp(LightTap(k + 1, g), fine, inside);
        }

        // Sculpted multi-scale cloud body from the cached coarse envelope, 3D Nubis alligator/curl detail, and 2D physics steering.
        float CloudBody(float3 g, float2 coarse, float foot, float stepLength, float crown, out float lobes)
        {
            lobes = 0.5;
            if (coarse.x < 0.002) return 0.0;
            float nyquistFoot = max(foot, stepLength * 0.30);
            float fuzz = _CloudFuzz * saturate(1.25 - foot / 200.0);
            float3 n = NoiseG(g, NOISE_LOW);
            n.xz += _CloudWindDir * (n.y * 0.25);
            float4 a = tex3Dlod(_CloudNoiseTex, float4(n.xz / 2200.0, n.y / 2200.0, LodFor(nyquistFoot, 2200.0)));

            float sheet = saturate(coarse.y / max(coarse.x, 1e-4));
            float warpHeight = lerp(0.60, 1.0, crown);
            float domeDispY = lerp(130.0, 270.0, crown) * (1.0 - 0.65 * sheet);
            float3 at = g + (float3(a.b, a.b, a.a) - 0.5) * float3(320.0 * warpHeight, domeDispY, 320.0 * warpHeight) * lerp(1.0, float3(0.35, 0.70, 0.35), sheet);
            float2 shape = CacheShape(at);
            if (shape.x < 0.004 && (fuzz <= 0.0 || coarse.x < 0.08)) return 0.0;
            sheet = shape.x > 0.004 ? saturate(shape.y / shape.x) : sheet;
            // Domain-warped Nyquist-smooth cache envelope carves deep billows without unwarped coarse grid/slice steps.
            float uSharp = saturate(shape.x / 0.66);
            float uBlur = saturate(coarse.x / 0.58);
            float u = lerp(uSharp, min(uSharp, saturate(uBlur * 1.05)) * 0.30 + uSharp * 0.70, (1.0 - sheet) * smoothstep(0.10, 0.45, crown));
            if (u <= 0.032 && (fuzz <= 0.001 || uSharp <= 0.04)) return 0.0;

            float4 steer = SampleSteer(n.xz, 22000.0, LodFor(nyquistFoot, 22000.0));
            float maturity = steer.g;
            float2 curl2D = (steer.ba - 0.5) * 2.0;

            // Anvil ice shearing & Dobashi lifecycle curl deformation: young convective turrets resist shear; mature/high edges comb & curl.
            float ice = sheet * smoothstep(6000.0, 9000.0, g.y);
            float wispiness = saturate(lerp(0.14, 0.68, maturity) * (1.0 - 0.55 * crown) + sheet * 0.42 + ice * 0.55);
            n.xz -= _CloudWindDir * (dot(n.xz, _CloudWindDir) * 0.72 * ice);
            n.xz += curl2D * lerp(90.0, 420.0, wispiness) * saturate(1.2 - foot / 450.0);

            float2 turned = float2(0.8 * n.x - 0.6 * n.z, 0.6 * n.x + 0.8 * n.z);
            float4 d1 = _CloudDetailTex.SampleLevel(sampler_CloudDetailTex, float3(n.xz / 640.0 + 0.17, n.y / 590.0 + 0.11), LodFor(nyquistFoot, 640.0));
            float d2Mix = smoothstep(145.0, 48.0, nyquistFoot);
            float4 d2 = d1;
            [branch]
            if (d2Mix > 0.0)
                d2 = _CloudDetailTex.SampleLevel(sampler_CloudDetailTex, float3(turned / 260.0 + 0.53, n.y / 240.0 + 0.37), LodFor(nyquistFoot, 260.0));

            // Focused Nubis alligator + curl-wisp hierarchy filtered to the march step's Nyquist scale to prevent stipple.
            float fineC = d2.g * 0.58 + d2.b * 0.42;
            float crownBillow = lerp(d1.r * 0.44 + d1.g * 0.56, fineC, d2Mix * 0.42);
            float baseWisp = lerp(d1.a * 0.64 + d1.g * 0.36, d2.a * 0.62 + d2.b * 0.38, d2Mix * 0.42);
            float billow = lerp(crownBillow, baseWisp, wispiness);
            billow = saturate(0.5 + (billow - 0.5) * lerp(1.42, 1.16, wispiness));

            float close = saturate(1.0 - nyquistFoot / 65.0) * (1.0 - sheet);
            if (close > 0.0)
                billow = lerp(billow, billow * 0.60 + (d2.b * 0.72 + d2.a * 0.28) * 0.40, close);

            float distant = smoothstep(145.0, 300.0, nyquistFoot);
            [branch]
            if (distant > 0.0)
            {
                float4 wide = _CloudDetailTex.SampleLevel(sampler_CloudDetailTex, float3(turned / 4600.0 + 0.13, n.y / 4200.0 + 0.57), LodFor(nyquistFoot, 4600.0));
                billow = lerp(billow, wide.r * 0.52 + wide.g * 0.30 + wide.a * 0.18, distant);
            }

            lobes = billow;
            float erode = saturate((0.84 - billow) * 1.92) * lerp(0.92, 0.50, sheet) * lerp(1.06, 0.90, crown);
            float x = saturate((u - erode) / max(0.05, 1.0 - erode));
            float edgeWidth = lerp(lerp(0.068, 0.140, wispiness), 0.22, fuzz) + foot / 1050.0 + stepLength / 1800.0;
            float body = saturate((x - 0.03) / edgeWidth);
            body = lerp(body, x, 0.35 * sheet) * lerp(1.0, 0.72, sheet) * lerp(1.0, 0.60 + 0.60 * billow, close);

            if (fuzz > 0.0 && uSharp > 0.04)
            {
                float wispFringe = saturate(d1.a * 1.5 - 0.35) * smoothstep(0.04, 0.25, uSharp) * (1.0 - 0.5 * sheet);
                body = lerp(body, max(body * (0.72 + 0.42 * wispFringe), x * wispFringe * 0.25), fuzz * 0.70);
            }
            return body;
        }

        // Fast 2-tap density evaluation for local self-shadowing cone taps.
        float CloudShadowDensity(float3 g, float foot)
        {
            float2 sh = CacheShape(g);
            if (sh.x < 0.004) return 0.0;
            float u = saturate(sh.x / 0.55);
            float3 n = NoiseG(g, NOISE_LOW);
            n.xz += _CloudWindDir * (n.y * 0.25);
            float4 d1 = _CloudDetailTex.SampleLevel(sampler_CloudDetailTex, float3(n.xz / 640.0 + 0.17, n.y / 590.0 + 0.11), LodFor(foot, 640.0));
            float sheet = saturate(sh.y / max(sh.x, 1e-4));
            float billow = lerp(d1.r * 0.48 + d1.g * 0.52, d1.a * 0.5 + d1.g * 0.5, sheet * 0.6);
            float erode = saturate((0.84 - billow) * 1.90) * lerp(0.90, 0.50, sheet);
            float x = saturate((u - erode) / max(0.05, 1.0 - erode));
            return saturate((x - 0.03) / (0.14 + foot / 1100.0)) * lerp(1.0, 0.72, sheet);
        }

        // The global position of the cache texel being baked and half the altitude its slice spans.
        float3 CacheTexel(float2 pixel, out float halfThick)
        {
            float2 uv = pixel * _CacheBake.w;
            float2 xz = _CloudCacheCentre.xz + (frac(uv - _CloudCacheCentre.xz / _CacheBake.x + 0.5) - 0.5) * _CacheBake.x;
            float v = (_CacheBake.z + 0.5) / _CacheBake.y;
            halfThick = CACHE_TOP * v / _CacheBake.y;
            return float3(xz.x, CACHE_TOP * v * v, xz.y);
        }

        float CloudSamplePhase(float2 pixel)
        {
            uint2 texel = (uint2)pixel;
            uint2 block = texel >> 1u;
            uint hash = SmoothHash((int)block.x, (int)block.y, 0xAB45u);

            // Permute the four quarters independently per block so the checker phases
            // have no directional lattice. Mirrored pairs keep the block mean at 0.5.
            uint cell = (texel.x & 1u) | ((texel.y & 1u) << 1u);
            uint stratum = cell ^ (hash >> 30u);
            uint pair = stratum & 1u;
            float offset = (((hash >> (pair * 15u)) & 32767u) + 0.5) / 32768.0;
            float low = (pair + offset) * 0.25;
            return stratum < 2u ? low : 1.0 - low;
        }

        // A blue-noise value per texel (the mask tiles; the 2x2 hash stands in without it), stepped by a [0,1) golden-ratio offset.
        float _CloudFrame;
        float BluePhase(float2 pixel)
        {
            if (_CloudPhaseMask_TexelSize.z < 128.0) return frac(CloudSamplePhase(pixel) + _CloudFrame);
            return frac((tex2Dlod(_CloudPhaseMask, float4((floor(pixel) + 0.5) * _CloudPhaseMask_TexelSize.xy, 0, 0)).r * 255.0 + 0.5) / 256.0 + _CloudFrame);
        }

        float4 MarchSky(float3 origin, float3 ray, float sceneDistance, float samplePhase, out float cloudDistance)
        {
            float3 ro = origin + _CloudWorldOffset;
            float sceneLimit = min(sceneDistance, CLOUD_HORIZON_LIMIT);
            // 2D ray-hero culling: only expand the march box vertically along rays that pass near an active hero storm.
            bool hitHero = false;
            if (_HeroCount > 0.0)
            {
                float2 rayXZ = ray.xz;
                float rayXZLenSq = dot(rayXZ, rayXZ);
                [loop]
                for (int hk = 0; hk < 5; hk++)
                {
                    if (_HeroB[hk].z <= 0.001) continue;
                    float3 reach = HeroReach(_HeroA[hk], _HeroB[hk]);
                    float2 toHero = reach.xy - ro.xz;
                    float proj = rayXZLenSq > 1e-6 ? clamp(dot(toHero, rayXZ) / rayXZLenSq, 0.0, CLOUD_FAR_LIMIT) : 0.0;
                    float2 closest = toHero - rayXZ * proj;
                    if (dot(closest, closest) <= reach.z * reach.z) { hitHero = true; break; }
                }
            }
            float2 heights = hitHero ? float2(min(_CloudAltitudeBounds.x, _CloudHeroBounds.x), max(_CloudAltitudeBounds.y, _CloudHeroBounds.y)) : _CloudAltitudeBounds;
            float start, finish;
            RayBox(ro, ray, heights, start, finish);
            finish = min(finish, min(sceneLimit, CLOUD_FAR_LIMIT));
            // High up the orbit deck takes over; once it is all there the volume is not marched at all.
            float orbit = OrbitFade();
            float orbitDistance = CLOUD_FAR_LIMIT;
            float4 orbitDeck = orbit > 0.0 ? OrbitDeck(ro, ray, sceneDistance, orbitDistance) : 0.0;
            if (orbit >= 0.999) finish = start;

            float transmittance = 1.0;
            float3 colour = 0.0;
            float weightedDistance = 0.0;
            float firstHitT = -1.0, frontWeightedDist = 0.0, frontWeight = 0.0;
            float cosine = dot(ray, _CloudSunDirection);
            // Precomputed 4-octave Jendersie & d'Eon (2023) HG-Draine Mie scattering phase outside the march loop.
            float oct0 = 0.62 * PhaseDraine(cosine, 0.54, 1.1) + 0.24 * Phase(cosine, 0.85) + 0.14 * Phase(cosine, -0.28);
            float oct1 = 0.52 * lerp(1.0, PhaseDraine(cosine, 0.30, 0.5), 0.72);
            float oct2 = 0.28 * lerp(1.0, Phase(cosine, 0.14), 0.55);
            float oct3 = 0.14;
            float phase = 0.55 * Phase(cosine, 0.58) + 0.12 * Phase(cosine, 0.84) + 0.33 * Phase(cosine, -0.22);
            float sunGlow = SunGlowLobes(cosine);
            float jitter = lerp(0.1, 0.9, samplePhase);
            // Keep golden-hour and mid-sun warmth; only mildly neutralize high noon sun.
            float sunHigh = smoothstep(0.25, 0.62, _CloudSunDirection.y);
            float3 lumW = float3(0.2126, 0.7152, 0.0722);
            float3 sunBase = lerp(_CloudSunColor, dot(_CloudSunColor, lumW).xxx, 0.45 * sunHigh);
            float sunLum = dot(_CloudSunColor, lumW);
            float golden = smoothstep(-0.02, 0.05, _CloudSunDirection.y) * (1.0 - smoothstep(0.08, 0.28, _CloudSunDirection.y)) * smoothstep(0.15, 0.45, sunLum);
            // Shade is crisp sky-blue by day, shifting slightly cooler slate-blue at golden hour for warm/cool contrast.
            float3 skyShade = lerp(_CloudAmbientColor * float3(0.68, 0.92, 1.38), dot(_CloudAmbientColor, lumW) * float3(0.72, 0.94, 1.34), 0.75 * sunHigh);
            skyShade = lerp(skyShade, max(skyShade, float3(0.08, 0.11, 0.19) * dot(_CloudAmbientColor, lumW) * 2.5), golden * 0.40);
            float3 groundShade = lerp(_CloudGroundColor, dot(_CloudGroundColor, lumW) * float3(0.85, 0.95, 1.12), 0.75 * sunHigh);
            float3 haze = lerp(_CloudFogColor, dot(_CloudFogColor, lumW) * float3(0.90, 0.97, 1.08), 0.72 * sunHigh);
            float3 hazeLit = haze * (1.0 + 0.20 * pow(saturate(cosine), 5.0));
            float powderDir = smoothstep(0.45, -0.45, cosine);
            float facing = saturate(0.5 + 0.5 * cosine);
            bool hasBlasts = _CloudBlastCount > 0.5;
            bool hasFlash = _CloudFlash > 0.001;

            // Analytic exponential sample pinning (Bowles & Zimmermann 2015): samples lie on camera-centered logarithmic shells.
            const float tPivot = 800.0;
            float kStep = 2.08 / clamp(_CloudSteps + _CloudFarSteps, 48.0, 192.0);
            float uStart = log(1.0 + start / tPivot) / kStep;
            float uMax = log(1.0 + finish / tPivot) / kStep;
            float uBase = floor(uStart) + samplePhase;
            if (uBase < uStart) uBase += 1.0;
            float u = uBase;
            float fineUntil = -1.0;
            float strideBack = 0.0;
            [loop]
            for (int i = 0; i < 192; i++)
            {
                if (u >= uMax || transmittance < 0.03) break;
                float t = tPivot * (exp(u * kStep) - 1.0);
                float du = 1.0 + 2.0 * smoothstep(130.0, 192.0, i);
                float stepLength = min(finish - t, (t + tPivot) * (exp(kStep * du) - 1.0));
                if (stepLength <= 0.1) break;
                float3 g = ro + ray * t;
                float foot = max(t * _CloudPixelAngle, stepLength * 0.28);
                float lobes = 0.5;
                float2 coarse = CacheBlur(g);
                if (coarse.x < 0.002)
                {
                    if (u > fineUntil) { float jump = coarse.x < 0.0002 ? 4.0 : 3.0; u += jump * du; strideBack = (jump - 1.0) * du; } else { u += du; strideBack = 0.0; }
                    continue;
                }
                if (strideBack > 0.0) { fineUntil = u + 0.5 * du; u = max(uBase, u - strideBack); strideBack = 0.0; continue; }
                float crownEst = saturate((g.y - _CloudBase) / 2800.0);
                float d = CloudBody(g, coarse, foot, stepLength, crownEst, lobes);
                if (hasBlasts) d *= BlastCloudKeep(g);
                if (d <= 0.002)
                {
                    if (u > fineUntil) { u += 2.0 * du; strideBack = du; } else { u += du; strideBack = 0.0; }
                    continue;
                }
                float2 lit = CacheLight(g);
                float tauSunCache = lit.x * CACHE_SUN_TAU_MAX;
                float tauSkyCache = lit.y * CACHE_SKY_TAU_MAX;
                float crown = exp(-tauSkyCache * 0.35);
                {
                    // Distance-adaptive aligned local self-shadowing along the sun direction (zero random cone stipple).
                    float nearShadow1 = saturate(1.0 - foot / 85.0) * step(0.05, transmittance) * step(0.04, d);
                    float tauNear = 0.0;
                    if (nearShadow1 > 0.0)
                    {
                        float nearShadow2 = saturate(1.0 - foot / 38.0) * nearShadow1;
                        float s0 = nearShadow2 > 0.0 ? CloudShadowDensity(g + _CloudSunDirection * 42.0, max(foot, 22.0)) : 0.0;
                        float s1 = CloudShadowDensity(g + _CloudSunDirection * 145.0, max(foot, 55.0));
                        tauNear = (s0 * 65.0 * nearShadow2 + s1 * 185.0 * nearShadow1) * CLOUD_SIGMA;
                    }
                    float tau = tauSunCache + tauNear;
                    // Powder effect (Schneider / RDR2): creases and down-sun billows darken where optical path is shallow.
                    float powder = 1.0 - exp(-(tauNear + d * stepLength * CLOUD_SIGMA) * 2.4);
                    float powderMod = lerp(1.0, 0.50 + 0.50 * powder, powderDir);
                    float crease = lerp(0.56, 1.0, smoothstep(0.20, 0.74, lobes));
                    // 4-octave multiple scattering with depth-softened crevice AO (Nubis Evolved).
                    float c1 = lerp(crease, 1.0, 0.35), c2 = lerp(crease, 1.0, 0.65), c3 = lerp(crease, 1.0, 0.85);
                    float sunScatter = (exp(-tau) * oct0 * lerp(crease, 1.0, exp(-tau)) +
                        exp(-tau * 0.38) * oct1 * c1 +
                        exp(-tau * 0.14) * oct2 * c2 +
                        exp(-tau * 0.05) * oct3 * c3) / 1.94;
                    // Bruneton17 / Hillaire16 altitude solar transmittance + golden-hour differential crown illumination.
                    float altLift = lerp(0.92, 1.12, smoothstep(1000.0, 9500.0, g.y));
                    float3 sunCol = sunBase * altLift * lerp(1.0, lerp(0.92, 1.08, smoothstep(1500.0, 9000.0, g.y)), golden);
                    float3 subsurface = sunCol * lerp(float3(1.0, 0.96, 0.92), float3(1.0, 0.88, 0.72), golden) *
                        (0.85 * facing * facing * exp(-tau * 0.18) * (1.0 - exp(-tau * 1.15)));
                    float skyVis = exp(-tauSkyCache * 0.45);
                    float skyMulti = exp(-tauSkyCache * 0.10);
                    // Bouthors08 anisotropic lateral sky-collector fill keeps thick storm walls cool-blue rather than flat grey.
                    float3 skyCollectorTint = lerp(1.0, float3(0.88, 0.96, 1.12), smoothstep(1.5, 6.0, tau));
                    float3 ambient = skyShade * skyCollectorTint * ((0.28 * skyMulti + 0.72 * skyVis) * crease) +
                        groundShade * ((0.16 + 0.42 * (1.0 - crown)) * (0.5 + 0.5 * crease));
                    float3 flash = 0.0;
                    if (hasFlash)
                    {
                        float fa = saturate(1.0 - length(g - _CloudFlashA.xyz) / 12000.0);
                        float fb = saturate(1.0 - length(g - _CloudFlashB.xyz) / 12000.0);
                        flash = float3(0.65, 0.75, 1.0) * (fa * fa * _CloudFlashA.w + fb * fb * _CloudFlashB.w) * 1.4;
                    }
                    float silverRim = sunGlow * exp(-tau * 0.65) * (1.0 - exp(-d * stepLength * CLOUD_SIGMA * 2.2)) * 1.65;
                    float3 light = subsurface + sunCol * (sunScatter * 1.55 * lerp(1.0, powderMod, 0.60) +
                        sunGlow * exp(-tau * 0.38) + silverRim) + ambient + flash;
                    light = CloudFilmic(light);
                    float absorb = exp(-d * stepLength * CLOUD_SIGMA);
                    float contribution = transmittance * (1.0 - absorb);
                    float sampleAir = CloudAir(t, ro.y, g.y);
                    float lightLum = dot(light, lumW);
                    float shadowHaze = lerp(0.48, 1.0, saturate(lightLum / 0.85));
                    float3 hazed = lerp(hazeLit * shadowHaze, light, sampleAir);
                    hazed += flash * max(0.0, exp(-_CloudAirExtinction * 0.3 * t) - sampleAir);
                    colour += contribution * hazed;
                    weightedDistance += contribution * t;
                    if (firstHitT < 0.0 && d > 0.008) firstHitT = t;
                    if (firstHitT > 0.0 && t <= firstHitT * 2.2 + 800.0)
                    {
                        float fw = contribution * transmittance;
                        frontWeightedDist += fw * t;
                        frontWeight += fw;
                    }
                    transmittance *= absorb;
                }
                u += du;
            }
            // The march stops at 1.5-5 % transmittance; scale up closed rays so terrain/sky cannot bleed through opaque storm cores.
            if (transmittance < 0.05)
            {
                float closed = 1.0 / (1.0 - transmittance);
                colour *= closed;
                weightedDistance *= closed;
                transmittance = 0.0;
            }
            float opacity = 1.0 - transmittance;
            // meanCloudDist splits front/back layers; reprojDist locks onto the foreground cloud cluster so distant clouds/cirrus/horizon never pin nearby clouds to infinity.
            float meanCloudDist = opacity > 0.002 ? weightedDistance / opacity : CLOUD_FAR_LIMIT;
            float reprojDist = frontWeight > 0.04 ? frontWeightedDist / frontWeight : meanCloudDist;
            // Airlight is already applied per sample inside the march.

            // Hill mist lies against the ground, behind every cloud sample of this ray (skip near aircraft/cockpit geometry).
            if (sceneDistance > 120.0 && sceneDistance < CLOUD_FAR_LIMIT && opacity < 0.99)
            {
                float mistDistance;
                float4 mist = TerrainMist(ro, ray, sceneDistance, samplePhase, mistDistance);
                float back = (1.0 - opacity) * mist.a;
                if (back > 0.0005)
                {
                    float oldOpacity = opacity;
                    colour += (1.0 - opacity) * mist.rgb;
                    opacity += back;
                    meanCloudDist = (oldOpacity * (oldOpacity > 0.002 ? meanCloudDist : 0.0) + back * mistDistance) / opacity;
                    if (oldOpacity < 0.12) reprojDist = meanCloudDist;
                }
            }

            RainCurtainLayers rain = MarchRainCurtain(origin, ray, sceneDistance,
                jitter, phase, meanCloudDist);
            float rainSplitDist = meanCloudDist;
            float4 rainyCloud = CompositeRainCurtain(float4(colour, opacity), rainSplitDist, rain);
            colour = rainyCloud.rgb;
            opacity = rainyCloud.a;
            if (rain.front.opacity > 0.15)
                reprojDist = lerp(reprojDist, rain.front.weightedDistance / rain.front.opacity, saturate(rain.front.opacity / max(opacity, 0.002)));
            else if (opacity > 0.002 && frontWeight <= 0.04)
                reprojDist = rainSplitDist;
            meanCloudDist = rainSplitDist;
            if (orbit > 0.0)
            {
                colour = lerp(colour, orbitDeck.rgb, orbit);
                bool orbitCloser = orbitDeck.a * orbit > opacity * (1.0 - orbit);
                meanCloudDist = orbitCloser ? orbitDistance : meanCloudDist;
                reprojDist = orbitCloser ? orbitDistance : reprojDist;
                opacity = lerp(opacity, orbitDeck.a, orbit);
            }

            // Horizon deck (spec 7.3): one plane at the tape's deck altitude; cover and depth per hit from the tape, and the deck supplies exactly the part of
            // its chord the march did not reach (wDeck): 0 while the whole chord is inside 220 km, 1 once it starts beyond it.
            bool below = ro.y < _HorizonDeck;
            // Under the deck, a sky pixel below the horizon is the sea or land past the camera's far plane (80 km). It takes the deck's own haze,
            // mirrored about the horizon, so the two meet seamlessly; it used to show the skybox's clear-day horizon, a bright band under storm
            // decks between the hazed deck and the hazed sea (2026-10-19).
            bool mirrored = below && ray.y < 0.0 && sceneDistance >= CLOUD_HORIZON_LIMIT;
            float deckY = mirrored ? -ray.y : ray.y;
            float horizonT = (_HorizonDeck - ro.y) / deckY;
            // Sky pixels carry no occluder: let the deck run past the horizon limit there
            // (aerial perspective whitens it), so its far edge never draws a line.
            float deckLimit = sceneDistance >= CLOUD_HORIZON_LIMIT ? 2e7 : sceneDistance;
            if (deckY != 0.0 && horizonT > 0.0 && horizonT < deckLimit)
            {
                float2 hp = ro.xz + ray.xz * horizonT;
                float4 hRow = TapeDeckRow(TapeS(hp));            // row 2: Streets, HorizonCover (z), HorizonDepth (w)
                float hd = max(1.0, hRow.w);
                // The mirrored strip is all past the far plane: the march never reached it.
                float wDeck = mirrored ? 1.0 : DeckWeight(ro.y, deckY, hd);
                if (hRow.z > 0.01 && wDeck > 0.001)
                {
                    float2 nhp = NoiseXZ(hp, NOISE_HORIZON);
                    float hn = tex3Dlod(_CloudNoiseTex, float4(nhp / 52000.0 + 0.31, 0.47, 3.0)).r * 0.62 +
                        tex3Dlod(_CloudNoiseTex, float4(float2(nhp.y, -nhp.x) / 141000.0 + 0.77, 0.19, 3.5)).r * 0.38;
                    float hBody = saturate(0.5 + (hn - 0.52) * 3.16);
                    float hCover = CoverMask(hBody, saturate(hRow.z));
                    float hPath = min(hd / max(0.0002, abs(ray.y)), 150000.0); // the slab's real chord; a 0.015 floor capped a grazing ray's optical depth at 0.45 (300 m)
                    float angleFade = below ? 1.0 : smoothstep(0.0, _CloudPixelAngle * 4.0, abs(ray.y));
                    angleFade *= EarthLayerMask(ray, _HorizonDeck, ro.y) * (1.0 - orbit);
                    float hOpacity = hCover * (1.0 - exp(-hPath * 0.00003)) * wDeck * angleFade;
                    float3 hLight = below
                        ? skyShade * 0.52 + groundShade * 0.30 + sunBase * 0.07
                        : skyShade * 0.82 + sunBase * (phase * 0.38 + 0.22);
                    hLight = CloudFilmic(hLight);
                    float hAir = AirTransmittance(horizonT, ro.y, _HorizonDeck);
                    float3 hColour = lerp(haze * hOpacity, hLight * hOpacity, hAir);
                    float oldOpacity = opacity;
                    float oldDistance = meanCloudDist;
                    float clampedHT = min(horizonT, CLOUD_HORIZON_LIMIT);
                    if (!mirrored && horizonT < meanCloudDist)
                    {
                        colour = hColour + (1.0 - hOpacity) * colour;
                        opacity = hOpacity + (1.0 - hOpacity) * opacity;
                        if (opacity > 0.002)
                            meanCloudDist = (hOpacity * clampedHT + (1.0 - hOpacity) * oldOpacity * oldDistance) / opacity;
                        if (oldOpacity < 0.12) reprojDist = meanCloudDist;
                    }
                    else
                    {
                        float contribution = (1.0 - opacity) * hOpacity;
                        colour += (1.0 - opacity) * hColour;
                        opacity += contribution;
                        if (opacity > 0.002)
                            meanCloudDist = (oldOpacity * oldDistance + contribution * clampedHT) / opacity;
                        if (oldOpacity < 0.12) reprojDist = meanCloudDist;
                    }
                }
            }

            // Thin layers sample at the fixed mid-step (0.5), like the rain curtain:
            // their chords reach the horizon, where a cycling offset moves a sample
            // plane by kilometres and the layer shimmered at the horizon.
            // Non-overlapping height bands have a known order along a rising/falling ray.
            // Split each chord at cloud depth, then compose its front and back portions in
            // that order. Reuse each density sample; no second slab march is needed.
            float slabLimit = min(sceneDistance, CLOUD_HORIZON_LIMIT);
            if (opacity > 0.985) slabLimit = min(slabLimit, meanCloudDist);
            bool skipBehind = opacity > 0.985;
            bool skipFog = skipBehind && ((ro.y < -30.0 && ray.y > 0.0005 && (-30.0 - ro.y) / ray.y > meanCloudDist) ||
                (ro.y > 330.0 && ray.y < -0.0005 && (330.0 - ro.y) / ray.y > meanCloudDist));
            bool skipMid = skipBehind && ((ro.y < _TapeChord.x && ray.y > 0.0005 && (_TapeChord.x - ro.y) / ray.y > meanCloudDist) ||
                (ro.y > _TapeChord.y && ray.y < -0.0005 && (_TapeChord.y - ro.y) / ray.y > meanCloudDist));
            bool skipHigh = skipBehind && ((ro.y < _TapeChord.z && ray.y > 0.0005 && (_TapeChord.z - ro.y) / ray.y > meanCloudDist) ||
                (ro.y > _TapeChord.w && ray.y < -0.0005 && (_TapeChord.w - ro.y) / ray.y > meanCloudDist));
            SlabLayers fog = (SlabLayers)0;
            SlabLayers middle = (SlabLayers)0;
            SlabLayers high = (SlabLayers)0;
            if (!skipFog) fog = MarchSlab(ro, ray, slabLimit, meanCloudDist, 2.0, -30.0, 330.0, phase, 0.5);
            if (!skipMid) middle = MarchSlab(ro, ray, slabLimit, meanCloudDist, 0.0, _TapeChord.x, _TapeChord.y, phase, 0.5);
            if (!skipHigh) high = MarchSlab(ro, ray, slabLimit, meanCloudDist, 1.0, _TapeChord.z, _TapeChord.w, phase, 0.5);
            if (_EarthView.y > 0.0)
            {
                ScaleSlabs(fog, EarthLayerMask(ray, 150.0, ro.y));
                ScaleSlabs(middle, EarthLayerMask(ray, 0.5 * (_TapeChord.x + _TapeChord.y), ro.y));
                ScaleSlabs(high, EarthLayerMask(ray, 0.5 * (_TapeChord.z + _TapeChord.w), ro.y));
            }
            SlabLayer front = fog.front;
            SlabLayer back = fog.back;
            if (ray.y < 0.0) { front = high.front; back = high.back; }
            AppendSlab(front, middle.front);
            AppendSlab(back, middle.back);
            if (ray.y >= 0.0) { AppendSlab(front, high.front); AppendSlab(back, high.back); }
            else { AppendSlab(front, fog.front); AppendSlab(back, fog.back); }
            float frontTransmit = 1.0 - front.opacity;
            float cloudTransmit = 1.0 - opacity;
            float totalOpacity = front.opacity + frontTransmit * (opacity + cloudTransmit * back.opacity);
            if (front.opacity > 0.15)
            {
                float fDist = front.weightedDistance / front.opacity;
                reprojDist = (front.opacity * fDist + frontTransmit * opacity * reprojDist) / max(0.002, front.opacity + frontTransmit * opacity);
            }
            else if (front.opacity + opacity < 0.12 && totalOpacity > 0.002)
            {
                reprojDist = (front.weightedDistance + frontTransmit *
                    (opacity * meanCloudDist + cloudTransmit * back.weightedDistance)) / totalOpacity;
            }
            cloudDistance = reprojDist;
            return float4(front.colour + frontTransmit * (colour + cloudTransmit * back.colour), totalOpacity);
        }

        // Metres along the view ray to the scene; sky pixels (far plane) lie beyond the horizon.
        float SceneDistance(float rawDepth, float rayDotForward)
        {
            #if defined(UNITY_REVERSED_Z)
            if (rawDepth <= 0.000001) return CLOUD_HORIZON_LIMIT;
            #else
            if (rawDepth >= 0.999999) return CLOUD_HORIZON_LIMIT;
            #endif
            return LinearEyeDepth(rawDepth) / max(0.025, rayDotForward);
        }
        ENDHLSL

        // Full resolution, drawn by the camera-following cube: the fallback when the
        // reduced-resolution pass cannot run.
        Pass
        {
            Name "CloudBody"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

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
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.screen.xy / i.screen.w;
                float3 origin = _WorldSpaceCameraPos.xyz;
                float3 ray = normalize(i.world - origin);
                float rawDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                float cloudDistance;
                float4 sky = MarchSky(origin, ray, SceneDistance(rawDepth, dot(ray, -UNITY_MATRIX_V[2].xyz)), CloudSamplePhase(i.pos.xy), cloudDistance);
                if (sky.a < 0.002) discard;
                return sky;
            }
            ENDHLSL
        }

        // Reduced resolution: a full-screen triangle into the cloud target (colour) and a
        // depth target (the scene eye depth each texel marched against), which the composite
        // uses to upsample without halos along terrain edges. Drawn by the render pass only.
        Pass
        {
            Name "CloudLowRes"
            Tags { "LightMode"="BoscaliCloudLowRes" }
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex lowVert
            #pragma fragment lowFrag
            #pragma target 3.5

            struct lowV2f { float4 pos : SV_POSITION; };
            struct LowOut
            {
                float4 colour : SV_Target0;
                float4 depth : SV_Target1;
            };

            lowV2f lowVert(uint id : SV_VertexID)
            {
                lowV2f o;
                float2 p = float2((id << 1) & 2, id & 2);
                o.pos = float4(p * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            LowOut lowFrag(lowV2f i)
            {
                // Texture-space uv of this texel: Unity's convention (v up), which is also how
                // the depth texture and the composite's screen uv address the screen.
                float2 texel = i.pos.xy;
                float2 uv = texel * _CloudLowResSize.zw;
                float3 bottom = lerp(_CloudFrustum[0].xyz, _CloudFrustum[1].xyz, uv.x);
                float3 top = lerp(_CloudFrustum[2].xyz, _CloudFrustum[3].xyz, uv.x);
                float3 view = lerp(bottom, top, uv.y);
                float viewLength = length(view);
                float3 ray = view / viewLength;
                float rawDepth = tex2Dlod(_CameraDepthTexture, float4(uv, 0, 0)).r;
                float eyeDepth = LinearEyeDepth(rawDepth);
                // view has unit length along the camera axis, so metres along the ray are
                // eye depth times its length.
                #if defined(UNITY_REVERSED_Z)
                float sceneDistance = rawDepth <= 0.000001 ? CLOUD_HORIZON_LIMIT : eyeDepth * viewLength;
                #else
                float sceneDistance = rawDepth >= 0.999999 ? CLOUD_HORIZON_LIMIT : eyeDepth * viewLength;
                #endif
                LowOut o;
                float cloudDistance;
                o.colour = MarchSky(_CloudCameraPos, ray, sceneDistance, BluePhase(texel), cloudDistance);
                // R: the nearest depth that matters to the upsample (an opaque cloud hides the scene behind it). G: the cloud's own eye depth.
                // The composite tells an opaque texel by R == G, bit for bit: both must stay this one value.
                float cloudEye = cloudDistance / viewLength;
                o.depth = float4(o.colour.a > 0.97 ? min(eyeDepth, cloudEye) : eyeDepth, cloudEye, 0.0, 0.0);
                return o;
            }
            ENDHLSL
        }

        // Reflection probe: the same march drawn straight onto a probe face and blended over the
        // sky and terrain it already holds, so water and airframes reflect the clouds. One sample
        // per texel, no temporal update. Drawn by CloudProbePass only, when the probe refreshes.
        Pass
        {
            Name "CloudProbe"
            Tags { "LightMode"="BoscaliCloudProbe" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex probeVert
            #pragma fragment probeFrag
            #pragma target 3.5

            struct probeV2f { float4 pos : SV_POSITION; };

            probeV2f probeVert(uint id : SV_VertexID)
            {
                probeV2f o;
                float2 p = float2((id << 1) & 2, id & 2);
                o.pos = float4(p * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            float4 probeFrag(probeV2f i) : SV_Target
            {
                float2 uv = i.pos.xy * _CloudLowResSize.zw;
                float3 bottom = lerp(_CloudFrustum[0].xyz, _CloudFrustum[1].xyz, uv.x);
                float3 top = lerp(_CloudFrustum[2].xyz, _CloudFrustum[3].xyz, uv.x);
                float3 view = lerp(bottom, top, uv.y);
                float viewLength = length(view);
                float rawDepth = tex2Dlod(_CameraDepthTexture, float4(uv, 0, 0)).r;
                #if defined(UNITY_REVERSED_Z)
                float sceneDistance = rawDepth <= 0.000001 ? CLOUD_HORIZON_LIMIT : LinearEyeDepth(rawDepth) * viewLength;
                #else
                float sceneDistance = rawDepth >= 0.999999 ? CLOUD_HORIZON_LIMIT : LinearEyeDepth(rawDepth) * viewLength;
                #endif
                float cloudDistance;
                return MarchSky(_CloudCameraPos, view / viewLength, sceneDistance, CloudSamplePhase(i.pos.xy), cloudDistance);
            }
            ENDHLSL
        }
        // The cache bakes, one slice of a volume per draw (CloudCache.cs).
        Pass
        {
            Name "CloudCacheShape"
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex cacheVert
            #pragma fragment shapeFrag
            #pragma target 3.5

            struct cacheV2f { float4 pos : SV_POSITION; };

            cacheV2f cacheVert(uint id : SV_VertexID)
            {
                cacheV2f o;
                float2 p = float2((id << 1) & 2, id & 2);
                o.pos = float4(p * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            float4 shapeFrag(cacheV2f i) : SV_Target
            {
                float halfThick;
                float3 g = CacheTexel(i.pos.xy, halfThick);
                float minY = _HeroCount > 0.0 ? min(_CloudAltitudeBounds.x, _CloudHeroBounds.x) : _CloudAltitudeBounds.x;
                float maxY = _HeroCount > 0.0 ? max(_CloudAltitudeBounds.y, _CloudHeroBounds.y) : _CloudAltitudeBounds.y;
                if (_FogBank > 0.005) { minY = min(minY, -30.0); maxY = max(maxY, 360.0); }
                if (g.y + halfThick < minY - 300.0 || g.y - halfThick > maxY + 300.0) return 0.0;
                // The model at the texel's own scale: its noise filtered to the texel, thin layers averaged over the slice, no edge detail
                // (coarse 1). The near volume asks for a little more (a close footprint, coarse just under 1): that keeps the model's scud
                // under rain, pileus caps, mammatus and near-field slots, which it only draws up close, while its edge erosion stays out
                // (the march does its own).
                bool close = _CacheBake.x < 30000.0;
                bool twoTap = _CacheBake.x < 80000.0;
                gFoot = close ? min(29.0, _CacheBake.x * _CacheBake.w) : _CacheBake.x * _CacheBake.w;
                gVert = halfThick;
                gHeroMask = _HeroCount > 0.0 ? 31u : 0u;
                float coarse = close ? 0.94 : 1.0;
                float3 basePos = g - _CloudWorldOffset;
                if (!twoTap)
                {
                    float d = DensityOrEmpty(basePos, coarse);
                    return float4(d, d * gDeckSheet, 0.0, 0.0);
                }
                float2 sum = 0.0;
                [unroll]
                for (int k = 0; k < 2; k++)
                {
                    float d = DensityOrEmpty(basePos + float3(0.0, (k - 0.5) * 0.75 * halfThick, 0.0), coarse);
                    sum += float2(d, d * gDeckSheet);
                }
                return float4(sum * 0.5, 0.0, 0.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CloudCacheLight"
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex cacheVert
            #pragma fragment lightFrag
            #pragma target 3.5

            struct cacheV2f { float4 pos : SV_POSITION; };

            cacheV2f cacheVert(uint id : SV_VertexID)
            {
                cacheV2f o;
                float2 p = float2((id << 1) & 2, id & 2);
                o.pos = float4(p * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            float4 lightFrag(cacheV2f i) : SV_Target
            {
                float halfThick;
                float3 g = CacheTexel(i.pos.xy, halfThick);
                if (CacheShape(g).x < 0.001 && CacheBlur(g).x < 0.001) return 0.0;
                // Eight growing steps toward the sun and six toward the zenith; store normalized linear optical depth in RG16.
                float t = max(220.0, _CacheBake.x * _CacheBake.w * 1.1), stepLength = max(140.0, t * 0.58), tau = 0.0;
                [loop]
                for (int k = 0; k < 8; k++)
                {
                    tau += saturate(CacheShape(g + _CloudSunDirection * (t + 0.5 * stepLength)).x / 0.55) * stepLength;
                    t += stepLength;
                    stepLength *= 1.62;
                }
                float up = 0.0, rise = 0.0, upStep = 120.0;
                [loop]
                for (int m = 0; m < 6; m++)
                {
                    up += saturate(CacheShape(g + float3(0.0, rise + 0.5 * upStep, 0.0)).x / 0.55) * upStep;
                    rise += upStep;
                    upStep *= 1.72;
                }
                float sigmaEff = CLOUD_SIGMA * 0.28;
                return float4(saturate(tau * sigmaEff / CACHE_SUN_TAU_MAX), saturate(up * sigmaEff / CACHE_SKY_TAU_MAX), 0.0, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
