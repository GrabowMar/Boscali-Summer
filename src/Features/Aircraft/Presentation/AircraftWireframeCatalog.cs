using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Bespoke, accurately proportioned orthographic wireframe catalogs for all six
/// shipped Boscali Summer aircraft. Every planform ratio and key station is sourced
/// directly from the aircraft's blueprint / PARTS.md / spec.json / build scripts:
///  - Groza (KY-44):     342.4 m span x 278.8 m length, cranked wing, 8 turbofan pods, twin booms + high bridge tail
///  - Nightjar (XF-72):  11.82 m span x 20.80 m length, cranked-delta waverider, twin canted fins, 2D TVC slots
///  - Skylark (VS-4):    7.30 m span x 10.12 m length, canard quad-ducted-fan VTOL, twin canted rear fins
///  - Sv78 (SV-78):      12.26 m folded / 18.70 m turning x 13.78 m length, tiltrotor w/ 4-blade proprotors & T-tail
///  - Kr37 (KR-37):      22.82 m span x 32.04 m length (drawn from the unscaled blueprint), forward-swept wing
///  - Gigafly (GF-01):   12.60 m span x 11.80 m length, Diptera housefly w/ compound eyes, 6 legs, boombox & JSID-500
/// </summary>
internal static class AircraftWireframeCatalog
{
    private const byte Outer = 0;
    private const byte Struct = 1;
    private const byte Detail = 2;

    private static readonly AircraftWireframeSpec[] Specs =
    {
        BuildGroza(),
        BuildNightjar(),
        BuildSkylark(),
        BuildSv78(),
        BuildKr37(),
        BuildGigafly(),
        BuildRh68(),
        BuildHx42(),
    };

    public static AircraftWireframeSpec For(AircraftId id)
    {
        int idx = (int)id;
        return idx >= 0 && idx < Specs.Length ? Specs[idx] : Specs[0];
    }

    // ------------------------------------------------------------------ 1. KY-44 GROZA
    // Source: outlines of the built model (docs/design/ky44-groza/tools/groza_lines.json, stretched by tools/stretch.py)
    // Span: 342.4 m, nose +148.7 m, boom tips -130.1 m (length 278.8 m, aspect 1.23); wheels at -15.9 m, tail bridge at 33 m
    private static AircraftWireframeSpec BuildGroza()
    {
        const float mid = 9.3f;
        static float Nx(float x) => x / 172f;
        static float Ny(float y) => (y - mid) / 172f;
        static float Sx(float y) => (y - mid) / 145f;
        static float Sz(float z) => z / 145f;
        static float Fz(float z) => z / 172f;

        var top = new List<WireframeSegment>(110);

        // Hull: bridge, the gear housings' full width, ramp and tail cone
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0f, 148.7f), (4.1f, 144.7f), (8.3f, 134.8f), (13f, 113.9f), (15.8f, 79.2f), (17.4f, 42.2f),
            (16f, 0f), (15.3f, -53.4f), (12.9f, -62.6f), (5.9f, -80.5f), (4.8f, -92f), (0f, -104.8f));

        // Cranked wing, leading edge out and trailing edge back
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (17.4f, 42.2f), (37.1f, 21.6f), (59.7f, 9.8f), (106f, -10.1f), (129.1f, -20.8f), (151.3f, -33.4f), (163.2f, -51.8f), (171.1f, -65.8f),
            (171.1f, -73.4f), (122.6f, -55.3f), (73.3f, -45.4f), (63.1f, -32.1f), (15.9f, -26f));

        // Tail booms and the bridge between their fins
        PolySym(top, Outer, 0.95f, Nx, Ny, (33.6f, -28.5f), (32.6f, -117f), (30.1f, -130.1f), (27.4f, -117.3f), (26.4f, -27.4f));
        PolySym(top, Outer, 0.95f, Nx, Ny, (0f, -96.5f), (35.9f, -98.4f), (35.9f, -116.3f), (0f, -120.1f));
        SymLine(top, Struct, 0.65f, 0f, -113.3f, 34.7f, -113.3f, Nx, Ny);

        // Wing splices, rear spar and lift-fan bays
        SymLine(top, Struct, 0.65f, 45.9f, 17f, 45.9f, -28.9f, Nx, Ny);
        SymLine(top, Struct, 0.65f, 84.9f, -1f, 84.9f, -47.7f, Nx, Ny);
        SymLine(top, Struct, 0.65f, 122.5f, -17.6f, 122.5f, -55.3f, Nx, Ny);
        PolySym(top, Struct, 0.65f, Nx, Ny, (16f, -14f), (45.9f, -19f), (84.9f, -35f), (122.5f, -46f), (163.2f, -64f));
        SymRect(top, Detail, 0.65f, 67f, 78f, -16.5f, 3.5f, Nx, Ny);

        // Four engines a side: fan face, nozzle
        float[] podX = { 30f, 53.1f, 110.9f, 134.1f }, podZ = { -6.9f, -5.8f, -3.4f, -2.7f }, podR = { 6.9f, 6.8f, 4.3f, 4.2f };
        float[] podFore = { 36.6f, 28.1f, -4.3f, -15.9f }, podAft = { 3f, -5.5f, -22.5f, -34f };
        for (int i = 0; i < podX.Length; i++)
            SymRect(top, Detail, 0.85f, podX[i] - podR[i], podX[i] + podR[i], podAft[i], podFore[i], Nx, Ny);

        // Radiator trunks on the crown and the bridge's glazing
        SymRect(top, Struct, 0.60f, 5.1f, 8.5f, -34f, 11f, Nx, Ny);
        PolySym(top, Detail, 0.70f, Nx, Ny, (0f, 134f), (5.2f, 130f), (6f, 122f), (0f, 123f));
        Line(top, Struct, 0.55f, 0f, -104.8f, 0f, 148.7f, Nx, Ny);

        var side = new List<WireframeSegment>(40);
        void Side(byte group, float weight, params (float y, float z)[] at)
        {
            for (int i = 0; i + 1 < at.Length; i++) AddSeg(side, Sx(at[i].y), Sz(at[i].z), Sx(at[i + 1].y), Sz(at[i + 1].z), group, weight);
        }
        Side(Outer, 1f, (148.7f, -3.8f), (147.1f, -1.6f), (133.9f, 6f), (116.2f, 9.2f), (78.5f, 11.6f), (-9.1f, 12.4f), (-70f, 11.6f), (-105f, 10f),
            (-93.3f, 5.8f), (-78.4f, 3.6f), (-57.3f, -9.1f), (-47.9f, -12f), (81.7f, -12.6f), (127.5f, -10.4f), (140.6f, -7.4f), (148.7f, -3.8f));
        Side(Outer, 0.95f, (-9.1f, 15.5f), (-77f, 16.2f), (-113.8f, 16.2f), (-130.1f, 14.5f), (-104.4f, 11f)); // boom
        Side(Outer, 0.95f, (-77f, 16.2f), (-96.1f, 29.9f), (-98.6f, 33f), (-120.1f, 31.4f), (-125.1f, 19.1f), (-125.1f, 15f)); // fin, bridge, rudder
        Side(Struct, 0.75f, (42.2f, 4f), (-28f, 6f));
        Side(Struct, 0.65f, (60f, -11f), (44.4f, -6.6f), (-39.4f, -6.6f), (-54f, -11f)); // gear housing
        Side(Detail, 0.70f, (36.6f, 0f), (3f, -1f), (3f, -13f), (36.6f, -13.8f), (36.6f, 0f)); // inner engine
        Side(Detail, 0.70f, (-36.5f, -15.9f), (41.4f, -15.9f));
        Side(Detail, 0.70f, (80.6f, -15.9f), (90.2f, -15.9f));

        var front = new List<WireframeSegment>(110);
        PolySym(front, Outer, 1.0f, Nx, Fz,
            (0f, -12.6f), (10.6f, -11.8f), (14.7f, -11.7f), (15.9f, -8.4f), (17.4f, 0.5f), (15.2f, 8.4f), (9f, 12f), (0f, 12.6f));
        PolySym(front, Outer, 1.0f, Nx, Fz, (17.4f, 0.8f), (85f, 1.9f), (133f, 2.9f), (163.2f, 4.8f), (171.2f, 9.6f), (123.2f, 6.6f), (84.8f, 7.6f), (16f, 9.4f));
        SymLine(front, Outer, 0.95f, 30f, 10.4f, 31f, 30f, Nx, Fz);
        PolySym(front, Outer, 0.95f, Nx, Fz, (0f, 30f), (35.1f, 30.1f), (36f, 31.9f), (0f, 33f));
        SymLine(front, Detail, 0.70f, 10.6f, -15.9f, 13.6f, -15.9f, Nx, Fz);
        for (int i = 0; i < podX.Length; i++) AddCircleSym(front, Detail, 0.8f, podX[i], podZ[i], podR[i], 10, Nx, Fz);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(128f), CalloutKind.Cockpit, "BRIDGE"),
            new WireframeCallout(Nx(0f), Ny(-6.8f), CalloutKind.Special, "REACTOR"),
            new WireframeCallout(Nx(110.9f), Ny(-4.3f), CalloutKind.Propulsion, "8x POD"),
            new WireframeCallout(Nx(-72.5f), Ny(-6f), CalloutKind.WeaponBay, "LIFT"),
            new WireframeCallout(Nx(35.9f), Ny(-107f), CalloutKind.Sensor, "EMPEN"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Groza, "KY-44", "KY-44 GROZA", "342.4 m", "278.8 m", 1.23f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 2. XF-72 NIGHTJAR
    // Source: aircraft/nightjar/art/PARTS.md Master Station Table
    // Length: 20.80 m (+10.30 .. -10.50), Wingspan: 11.82 m (±5.908)
    private static AircraftWireframeSpec BuildNightjar()
    {
        const float maxR = 11.0f;
        const float cy = -0.10f;
        static float Nx(float x) => x / maxR;
        static float Ny(float y) => (y - cy) / maxR;

        var top = new List<WireframeSegment>(96);

        // Exact cranked-delta waverider planform perimeter from PARTS.md section 3
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.000f, 10.300f), (0.334f, 8.955f), (0.708f, 7.403f), (0.988f, 6.108f),
            (1.188f, 5.080f), (1.722f, 1.742f), (2.016f, -0.300f), (2.163f, -1.235f),
            (2.416f, -1.809f), (2.777f, -2.623f), (4.152f, -4.239f), (5.420f, -5.734f),
            (5.908f, -6.295f), (5.908f, -8.457f), (5.420f, -8.626f), (4.152f, -9.064f),
            (2.777f, -9.540f), (2.016f, -9.803f), (1.188f, -10.089f), (0.334f, -10.500f),
            (0.000f, -10.010f));

        // Twin nacelle centerlines + 2D rectangular TVC nozzles (x = ±2.016 m)
        SymLine(top, Struct, 0.75f, 2.016f, -2.770f, 2.016f, -9.803f, Nx, Ny);
        SymLine(top, Struct, 0.65f, 1.31f, -2.770f, 1.31f, -9.96f, Nx, Ny);
        SymLine(top, Struct, 0.65f, 2.72f, -2.770f, 2.72f, -9.54f, Nx, Ny);
        // Twin rectangular exhaust slots
        SymRect(top, Detail, 0.90f, 1.31f, 2.72f, -10.00f, -9.35f, Nx, Ny);

        // Twin canted stealth tail fins (root x=±2.003, y=-5.639..-10.419 -> tip x=±2.230)
        SymLine(top, Outer, 0.90f, 2.003f, -5.639f, 2.230f, -7.418f, Nx, Ny);
        SymLine(top, Outer, 0.90f, 2.230f, -7.418f, 2.230f, -9.102f, Nx, Ny);
        SymLine(top, Outer, 0.90f, 2.230f, -9.102f, 2.003f, -10.419f, Nx, Ny);

        // Twin recessed gold-ITO forward pressure windows (no bubble canopy!)
        SymLine(top, Detail, 0.80f, 0.24f, 6.85f, 0.68f, 5.45f, Nx, Ny);
        SymLine(top, Detail, 0.80f, 0.68f, 5.45f, 0.34f, 4.95f, Nx, Ny);
        SymLine(top, Detail, 0.80f, 0.34f, 4.95f, 0.16f, 6.20f, Nx, Ny);

        // Dorsal cryo-radiator bays (|x|=0.42..0.84, y=-3.80..-5.90)
        SymRect(top, Detail, 0.65f, 0.42f, 0.84f, -5.90f, -3.80f, Nx, Ny);

        // Chine blend & centerline dorsal spine ridge
        SymLine(top, Struct, 0.55f, 0.00f, 10.30f, 0.93f, -4.25f, Nx, Ny);
        SymLine(top, Struct, 0.55f, 0.93f, -4.25f, 0.334f, -10.50f, Nx, Ny);
        // Control surface hinge lines
        SymLine(top, Struct, 0.55f, 2.777f, -8.85f, 5.908f, -7.90f, Nx, Ny);
        Line(top, Struct, 0.50f, 0f, -10.01f, 0f, 10.30f, Nx, Ny);

        // Side profile: razor-thin waverider body + low canted fin
        var side = new List<WireframeSegment>(20);
        AddSeg(side, 0.94f, -0.02f, 0.52f, 0.07f, Outer, 1f);
        AddSeg(side, 0.52f, 0.07f, 0.35f, 0.11f, Outer, 1f);
        AddSeg(side, 0.35f, 0.11f, -0.40f, 0.10f, Outer, 1f);
        AddSeg(side, -0.40f, 0.10f, -0.95f, 0.02f, Outer, 1f);
        AddSeg(side, -0.95f, 0.02f, -0.92f, -0.04f, Outer, 1f);
        AddSeg(side, -0.92f, -0.04f, 0.94f, -0.02f, Outer, 1f);
        // Canted fin
        AddSeg(side, -0.51f, 0.07f, -0.68f, 0.28f, Outer, 0.95f);
        AddSeg(side, -0.68f, 0.28f, -0.83f, 0.28f, Outer, 0.95f);
        AddSeg(side, -0.83f, 0.28f, -0.94f, 0.03f, Outer, 0.95f);
        // Ventral inlet scoop
        AddSeg(side, -0.25f, -0.03f, -0.35f, -0.10f, Detail, 0.75f);
        AddSeg(side, -0.35f, -0.10f, -0.90f, -0.08f, Detail, 0.75f);

        // Front profile: flat stealth lifting body + twin slightly canted fins
        var front = new List<WireframeSegment>(20);
        AddSeg(front, -0.92f, -0.02f, -0.38f, 0.05f, Outer, 1f);
        AddSeg(front, -0.38f, 0.05f, 0.00f, 0.14f, Outer, 1f);
        AddSeg(front, 0.00f, 0.14f, 0.38f, 0.05f, Outer, 1f);
        AddSeg(front, 0.38f, 0.05f, 0.92f, -0.02f, Outer, 1f);
        AddSeg(front, 0.92f, -0.02f, 0.34f, -0.08f, Outer, 1f);
        AddSeg(front, 0.34f, -0.08f, -0.34f, -0.08f, Outer, 1f);
        AddSeg(front, -0.34f, -0.08f, -0.92f, -0.02f, Outer, 1f);
        AddSeg(front, -0.32f, 0.04f, -0.39f, 0.30f, Outer, 0.95f);
        AddSeg(front, 0.32f, 0.04f, 0.39f, 0.30f, Outer, 0.95f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(8.6f), CalloutKind.Radar, "EOTS"),
            new WireframeCallout(Nx(0f), Ny(5.7f), CalloutKind.Cockpit, "OPTIC"),
            new WireframeCallout(Nx(0f), Ny(1.2f), CalloutKind.WeaponBay, "BAY-F"),
            new WireframeCallout(Nx(2.02f), Ny(-9.3f), CalloutKind.Propulsion, "2D TVC"),
            new WireframeCallout(Nx(-2.02f), Ny(-6.8f), CalloutKind.Special, "ARP-7"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Nightjar, "XF-72", "XF-72 NIGHTJAR", "11.82 m", "20.80 m", 0.57f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 3. VS-4 SKYLARK
    // Source: aircraft/skylark/art/PARTS.md & Runtime/SkylarkAirframe.cs
    // Length: ~10.12 m (+5.06..-5.06), Span: ~7.30 m (±3.65), quad-fan corner ducts + canards + twin fins
    private static AircraftWireframeSpec BuildSkylark()
    {
        const float maxR = 5.45f;
        static float Nx(float x) => x / maxR;
        static float Ny(float y) => y / maxR;

        var top = new List<WireframeSegment>(96);

        // Faceted compact fuselage hull
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0f, 4.95f), (0.48f, 3.60f), (0.72f, 2.05f), (0.95f, 0.30f),
            (0.95f, -2.50f), (0.58f, -4.45f), (0f, -4.85f));

        // Swept forward canards
        PolySym(top, Outer, 0.95f, Nx, Ny,
            (0.75f, 2.40f), (2.25f, 1.35f), (2.25f, 0.85f), (0.85f, 1.15f));

        // Swept main wings with upturned endplate tips
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.95f, 0.35f), (3.62f, -1.35f), (3.65f, -2.45f), (0.95f, -2.35f));
        SymLine(top, Outer, 0.90f, 3.62f, -1.10f, 3.65f, -2.75f, Nx, Ny);

        // Twin canted rear vertical fins
        SymLine(top, Outer, 0.90f, 0.78f, -2.95f, 1.32f, -4.35f, Nx, Ny);
        SymLine(top, Outer, 0.90f, 1.32f, -4.35f, 1.12f, -4.65f, Nx, Ny);
        SymLine(top, Outer, 0.90f, 1.12f, -4.65f, 0.62f, -3.55f, Nx, Ny);

        // Signature 4 corner vectoring ducted fans (FL/FR + RL/RR)
        AddCircleSym(top, Detail, 0.90f, 1.62f, 2.25f, 0.68f, 14, Nx, Ny);
        AddCircleSym(top, Struct, 0.55f, 1.62f, 2.25f, 0.42f, 10, Nx, Ny);
        AddCircleSym(top, Detail, 0.90f, 1.98f, -1.30f, 0.78f, 14, Nx, Ny);
        AddCircleSym(top, Struct, 0.55f, 1.98f, -1.30f, 0.48f, 10, Nx, Ny);

        // Bubble canopy frame & nose gun/sensor fairing
        PolySym(top, Detail, 0.75f, Nx, Ny, (0f, 3.15f), (0.44f, 2.20f), (0.48f, 1.05f), (0.30f, 0.25f), (0f, 0.15f));
        Line(top, Struct, 0.55f, 0f, -4.85f, 0f, 4.95f, Nx, Ny);
        SymLine(top, Struct, 0.60f, 1.10f, -1.95f, 3.55f, -2.28f, Nx, Ny);

        // Side profile: raised bubble canopy, compact tail, canted fin
        var side = new List<WireframeSegment>(20);
        AddSeg(side, 0.90f, -0.04f, 0.58f, 0.10f, Outer, 1f);
        AddSeg(side, 0.58f, 0.10f, 0.34f, 0.25f, Outer, 1f);
        AddSeg(side, 0.34f, 0.25f, 0.06f, 0.23f, Outer, 1f);
        AddSeg(side, 0.06f, 0.23f, -0.15f, 0.14f, Outer, 1f);
        AddSeg(side, -0.15f, 0.14f, -0.88f, 0.08f, Outer, 1f);
        AddSeg(side, -0.88f, 0.08f, -0.88f, -0.08f, Outer, 1f);
        AddSeg(side, -0.88f, -0.08f, 0.90f, -0.04f, Outer, 1f);
        AddSeg(side, -0.52f, 0.10f, -0.78f, 0.38f, Outer, 0.95f);
        AddSeg(side, -0.78f, 0.38f, -0.90f, 0.36f, Outer, 0.95f);
        AddSeg(side, -0.90f, 0.36f, -0.84f, 0.08f, Outer, 0.95f);
        // Fore/aft fan ducts
        AddSeg(side, 0.30f, -0.08f, 0.54f, -0.08f, Detail, 0.85f);
        AddSeg(side, -0.38f, -0.08f, -0.10f, -0.08f, Detail, 0.85f);

        // Front profile: bubble canopy, wing endplates, quad fan shrouds, twin canted fins
        var front = new List<WireframeSegment>(20);
        AddSeg(front, -0.68f, 0.04f, -0.18f, 0.06f, Outer, 1f);
        AddSeg(front, 0.18f, 0.06f, 0.68f, 0.04f, Outer, 1f);
        AddSeg(front, -0.68f, -0.02f, -0.68f, 0.18f, Outer, 0.9f);
        AddSeg(front, 0.68f, -0.02f, 0.68f, 0.18f, Outer, 0.9f);
        AddSeg(front, -0.18f, -0.10f, 0.18f, -0.10f, Outer, 1f);
        AddSeg(front, -0.18f, -0.10f, -0.16f, 0.16f, Outer, 1f);
        AddSeg(front, -0.16f, 0.16f, 0.00f, 0.28f, Outer, 1f);
        AddSeg(front, 0.00f, 0.28f, 0.16f, 0.16f, Outer, 1f);
        AddSeg(front, 0.16f, 0.16f, 0.18f, -0.10f, Outer, 1f);
        AddSeg(front, -0.16f, 0.10f, -0.26f, 0.36f, Outer, 0.9f);
        AddSeg(front, 0.16f, 0.10f, 0.26f, 0.36f, Outer, 0.9f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(2.1f), CalloutKind.Cockpit, "CANOPY"),
            new WireframeCallout(Nx(1.62f), Ny(2.25f), CalloutKind.Rotor, "DUCT-F"),
            new WireframeCallout(Nx(-1.98f), Ny(-1.30f), CalloutKind.Rotor, "DUCT-R"),
            new WireframeCallout(Nx(0f), Ny(-0.6f), CalloutKind.WeaponBay, "COIL"),
            new WireframeCallout(Nx(0f), Ny(-4.0f), CalloutKind.Sensor, "C2-MAST"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Skylark, "VS-4", "VS-4 SKYLARK", "7.30 m", "10.12 m", 0.72f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 4. SV-78 SHEARWATER
    // Source: aircraft/sv78/art/spec.json & PARTS.md (1.12x scaled frame)
    // Length: 12.30 m (unscaled) / 13.78 m (scaled), Nacelles: y=±5.40 m, Rotor r=3.95 m -> turning width 18.70 m
    private static AircraftWireframeSpec BuildSv78()
    {
        const float maxR = 9.75f;
        const float cy = 6.15f;
        // Generator frame: x aft from nose 0..12.30, y starboard. Map nose to +Y.
        static float Nx(float yStarboard) => yStarboard / maxR;
        static float Ny(float xAft) => (cy - xAft) / maxR;

        var top = new List<WireframeSegment>(96);

        // Dolphin faceted fuselage (nose x=0 .. tail cone x=12.30, half-width 0.90)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0f, 0.0f), (0.48f, 0.95f), (0.88f, 2.35f), (0.92f, 3.60f),
            (0.92f, 6.80f), (0.74f, 8.60f), (0.38f, 10.60f), (0f, 12.30f));

        // Main gear sponsons (x = 4.60..7.50, out to y = ±1.36)
        PolySym(top, Struct, 0.78f, Nx, Ny,
            (0.85f, 4.60f), (1.36f, 5.05f), (1.36f, 6.85f), (0.85f, 7.50f));

        // Slightly forward-swept shoulder wing (y = 0.45..5.02, LE ~4.55..4.95, TE ~6.33..6.47)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.45f, 4.46f), (5.02f, 4.59f), (5.02f, 6.11f), (0.45f, 6.24f));
        // Flaperon split line
        SymLine(top, Struct, 0.55f, 0.95f, 5.88f, 4.92f, 5.76f, Nx, Ny);

        // Wingtip octagonal tilt nacelles (x = 4.50..8.77, y = ±5.40, half-w = 0.48)
        SymRect(top, Outer, 0.95f, 4.92f, 5.88f, 4.65f, 8.77f, Nx, Ny);

        // Twin 4-blade proprotor arcs (tilt axis x=5.35, y=±5.40, r=3.95 m)
        AddDashedCircleSym(top, Detail, 0.65f, 5.40f, 5.35f, 3.95f, 20, Nx, Ny);
        // Indexed 45-degree 4-blade X-rotor silhouettes
        float b = 3.95f * 0.7071f;
        SymLine(top, Detail, 0.85f, 5.40f - b, 5.35f - b, 5.40f + b, 5.35f + b, Nx, Ny);
        SymLine(top, Detail, 0.85f, 5.40f - b, 5.35f + b, 5.40f + b, 5.35f - b, Nx, Ny);

        // Swept T-tailplane (root LE x=10.85, semi-span 1.95)
        PolySym(top, Outer, 0.95f, Nx, Ny,
            (0f, 10.85f), (1.95f, 11.75f), (1.95f, 12.25f), (0f, 11.90f));

        // Opaque XVS cockpit seam (windowless armor bay!) & centerline
        PolySym(top, Struct, 0.65f, Nx, Ny, (0f, 1.35f), (0.62f, 2.25f), (0.65f, 3.05f), (0f, 3.10f));
        Line(top, Struct, 0.50f, 0f, 0.0f, 0f, 12.30f, Nx, Ny);

        // Side profile: dolphin hull, upswept tailcone, tall 42-deg swept fin, T-tail
        var side = new List<WireframeSegment>(20);
        AddSeg(side, 0.94f, -0.08f, 0.68f, 0.09f, Outer, 1f);
        AddSeg(side, 0.68f, 0.09f, 0.38f, 0.16f, Outer, 1f);
        AddSeg(side, 0.38f, 0.16f, -0.22f, 0.15f, Outer, 1f);
        AddSeg(side, -0.22f, 0.15f, -0.84f, 0.02f, Outer, 1f);
        AddSeg(side, -0.84f, 0.02f, -0.78f, -0.06f, Outer, 1f);
        AddSeg(side, -0.78f, -0.06f, -0.18f, -0.14f, Outer, 1f);
        AddSeg(side, -0.18f, -0.14f, 0.72f, -0.14f, Outer, 1f);
        AddSeg(side, 0.72f, -0.14f, 0.94f, -0.08f, Outer, 1f);
        // Swept vertical fin + T-tailplane
        AddSeg(side, -0.50f, 0.09f, -0.80f, 0.40f, Outer, 0.95f);
        AddSeg(side, -0.80f, 0.40f, -0.94f, 0.39f, Outer, 0.95f);
        AddSeg(side, -0.94f, 0.39f, -0.82f, 0.02f, Outer, 0.95f);
        AddSeg(side, -0.74f, 0.40f, -0.96f, 0.38f, Detail, 0.85f);

        // Front profile: high shoulder wing, nacelles, rotor arcs, T-tail
        var front = new List<WireframeSegment>(20);
        AddSeg(front, -0.58f, 0.08f, 0.58f, 0.08f, Outer, 1f);
        AddSeg(front, -0.11f, -0.12f, 0.11f, -0.12f, Outer, 1f);
        AddSeg(front, -0.11f, -0.12f, -0.10f, 0.10f, Outer, 1f);
        AddSeg(front, -0.10f, 0.10f, 0.10f, 0.10f, Outer, 1f);
        AddSeg(front, 0.10f, 0.10f, 0.11f, -0.12f, Outer, 1f);
        AddSeg(front, 0f, 0.10f, 0f, 0.36f, Outer, 0.95f);
        AddSeg(front, -0.21f, 0.38f, 0.21f, 0.36f, Outer, 0.95f);
        // Rotor disc horizontal blades
        AddSeg(front, -0.96f, 0.08f, -0.18f, 0.08f, Detail, 0.70f);
        AddSeg(front, 0.18f, 0.08f, 0.96f, 0.08f, Detail, 0.70f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(2.1f), CalloutKind.Cockpit, "XVS-4K"),
            new WireframeCallout(Nx(5.40f), Ny(5.35f), CalloutKind.Rotor, "PROPR"),
            new WireframeCallout(Nx(-5.40f), Ny(5.35f), CalloutKind.Propulsion, "TILT"),
            new WireframeCallout(Nx(0f), Ny(4.5f), CalloutKind.WeaponBay, "DAIRCM"),
            new WireframeCallout(Nx(0f), Ny(11.3f), CalloutKind.Sensor, "T-TAIL"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Sv78, "SV-78", "SV-78 SHEARWATER", "18.70 m*", "13.78 m", 1.36f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 5. KR-37 ROSOMAKHA
    // Source: aircraft/kr37/tools/blueprints.py exact constants!
    // Length: 24.00 m (x=0..24.00 stinger), Span: 18.80 m (±9.40 m forward-swept wing!)
    private static AircraftWireframeSpec BuildKr37()
    {
        const float maxR = 12.6f;
        const float cy = 12.0f;
        // Blueprint frame: x aft from nose 0..24.0, y starboard. Map nose to +Y.
        static float Nx(float yStarboard) => yStarboard / maxR;
        static float Ny(float xAft) => (cy - xAft) / maxR;

        var top = new List<WireframeSegment>(96);

        // Chined faceted forward fuselage & centre body (blueprints.py FUSE)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.00f, 0.00f), (0.56f, 1.40f), (0.86f, 2.40f), (1.21f, 3.95f),
            (1.24f, 5.00f), (1.95f, 5.40f), (1.95f, 14.55f), (1.60f, 15.65f),
            (0.75f, 15.65f), (0.00f, 14.80f));

        // Swept-back canards (LE root 5.25 @ 1.95, sweep 42.4 deg, span to 3.70, tip c=0.90)
        PolySym(top, Outer, 0.95f, Nx, Ny,
            (1.95f, 5.25f), (3.70f, 6.85f), (3.70f, 7.75f), (1.95f, 7.65f));

        // Iconic FORWARD-SWEPT main wing (LE root 10.35 @ 1.95, -14 deg sweep, tip @ 9.40 -> LE 8.49!)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (1.95f, 10.35f), (9.40f, 8.49f), (9.40f, 10.19f), (1.95f, 15.35f));

        // Wingtip AAM/MAWS rods (ROD_X = 7.90..11.40 @ y = ±9.40)
        SymLine(top, Detail, 0.90f, 9.40f, 7.90f, 9.40f, 11.40f, Nx, Ny);
        // Wing fold joints (FOLD_Y = 5.90 m)
        SymLine(top, Struct, 0.65f, 5.90f, 9.36f, 5.90f, 12.68f, Nx, Ny);

        // Twin tail booms (Y_BOOM = 1.95, W_BOOM = 0.62, x = 13.05..23.40)
        SymRect(top, Outer, 0.95f, 1.64f, 2.26f, 13.05f, 23.40f, Nx, Ny);
        // Starboard rear-warning stinger to 24.00 m
        Line(top, Detail, 0.85f, 1.95f, 23.40f, 1.95f, 24.00f, Nx, Ny);

        // Swept tailplanes outboard of booms (LE 19.60 @ 2.26 -> tip @ 4.20)
        PolySym(top, Outer, 0.92f, Nx, Ny,
            (2.26f, 19.60f), (4.20f, 22.37f), (4.20f, 23.17f), (2.26f, 22.60f));

        // Outward-canted twin fins (15 deg cant, x=18.40..22.00)
        SymLine(top, Outer, 0.85f, 1.95f, 18.40f, 2.78f, 21.20f, Nx, Ny);
        SymLine(top, Outer, 0.85f, 2.78f, 21.20f, 2.78f, 22.50f, Nx, Ny);
        SymLine(top, Outer, 0.85f, 2.78f, 22.50f, 1.95f, 22.00f, Nx, Ny);

        // Dorsal 4x lift-jet bay (6.55..8.95) & 8/12-cell KRD-9 drone bay (9.15..14.55)
        SymRect(top, Detail, 0.70f, 0.0f, 0.72f, 6.55f, 8.95f, Nx, Ny);
        SymRect(top, Detail, 0.70f, 0.10f, 0.95f, 9.15f, 14.55f, Nx, Ny);
        // Tandem cockpit glazing
        PolySym(top, Detail, 0.75f, Nx, Ny, (0f, 2.85f), (0.52f, 4.10f), (0.48f, 5.95f), (0f, 6.05f));
        Line(top, Struct, 0.50f, 0f, 0.0f, 0f, 14.80f, Nx, Ny);

        // Side profile: chined nose, bubble tandem canopy, twin booms, outward canted fin
        var side = new List<WireframeSegment>(20);
        AddSeg(side, 0.96f, -0.02f, 0.72f, 0.08f, Outer, 1f);
        AddSeg(side, 0.72f, 0.08f, 0.58f, 0.22f, Outer, 1f);
        AddSeg(side, 0.58f, 0.22f, 0.36f, 0.18f, Outer, 1f);
        AddSeg(side, 0.36f, 0.18f, -0.35f, 0.16f, Outer, 1f);
        AddSeg(side, -0.35f, 0.16f, -0.88f, 0.08f, Outer, 1f);
        AddSeg(side, -0.88f, 0.08f, -0.96f, 0.04f, Outer, 1f);
        AddSeg(side, -0.96f, 0.04f, -0.85f, -0.06f, Outer, 1f);
        AddSeg(side, -0.85f, -0.06f, 0.96f, -0.02f, Outer, 1f);
        // Tall swept fin
        AddSeg(side, -0.52f, 0.10f, -0.78f, 0.42f, Outer, 0.95f);
        AddSeg(side, -0.78f, 0.42f, -0.90f, 0.40f, Outer, 0.95f);
        AddSeg(side, -0.90f, 0.40f, -0.86f, 0.08f, Outer, 0.95f);
        AddSeg(side, 0.15f, -0.08f, 0.32f, -0.08f, Detail, 0.75f);

        // Front profile: twin canted fins (15 deg), broad forward-swept wing, chined fuselage
        var front = new List<WireframeSegment>(20);
        AddSeg(front, -0.76f, 0.02f, -0.18f, 0.07f, Outer, 1f);
        AddSeg(front, 0.18f, 0.07f, 0.76f, 0.02f, Outer, 1f);
        AddSeg(front, -0.18f, -0.09f, 0.18f, -0.09f, Outer, 1f);
        AddSeg(front, -0.18f, -0.09f, -0.18f, 0.09f, Outer, 1f);
        AddSeg(front, -0.18f, 0.09f, 0.00f, 0.22f, Outer, 1f);
        AddSeg(front, 0.00f, 0.22f, 0.18f, 0.09f, Outer, 1f);
        AddSeg(front, 0.18f, 0.09f, 0.18f, -0.09f, Outer, 1f);
        AddSeg(front, -0.16f, 0.09f, -0.26f, 0.38f, Outer, 0.95f);
        AddSeg(front, 0.16f, 0.09f, 0.26f, 0.38f, Outer, 0.95f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(1.6f), CalloutKind.Radar, "AESA"),
            new WireframeCallout(Nx(0f), Ny(7.7f), CalloutKind.Propulsion, "4x LIFT"),
            new WireframeCallout(Nx(0f), Ny(11.9f), CalloutKind.WeaponBay, "12x KRD"),
            new WireframeCallout(Nx(9.40f), Ny(9.6f), CalloutKind.Sensor, "AAM"),
            new WireframeCallout(Nx(-1.95f), Ny(21.2f), CalloutKind.Propulsion, "BOOM"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Kr37, "KR-37", "KR-37 ROSOMAKHA", "22.82 m", "32.04 m", 0.78f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 6. GIGAFLY
    // Source: aircraft/gigafly/tools/PARTS.md exact coordinates!
    // Length: 11.80 m (+5.70 antennae .. -6.10 abdomen), Span: 12.60 m (±6.30 m Diptera wings!)
    private static AircraftWireframeSpec BuildGigafly()
    {
        const float maxR = 6.75f;
        const float cy = -0.20f;
        static float Nx(float x) => x / maxR;
        static float Ny(float y) => (y - cy) / maxR;

        var top = new List<WireframeSegment>(96);

        // Head capsule & bulging compound eyes (Y=+3.10..+5.25, X=±1.05)
        AddCircleSym(top, Outer, 0.95f, 0.56f, 4.20f, 0.62f, 10, Nx, Ny);
        // Plumose antennae (root ±0.14, 4.98 -> tip ±0.32, 5.70)
        SymLine(top, Detail, 0.80f, 0.14f, 4.98f, 0.36f, 5.72f, Nx, Ny);

        // Segmented thorax (Y=-0.95..+3.10, max ±1.35)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0f, 3.15f), (0.88f, 2.75f), (1.35f, 1.45f), (1.28f, -0.10f), (0.85f, -0.95f));

        // Tapered 5-tergite abdomen (Y=-0.85..-6.10, max ±1.25)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.85f, -0.85f), (1.25f, -2.40f), (1.12f, -3.95f), (0.68f, -5.30f), (0f, -6.10f));
        // Abdomen tergite stripe ribs
        float[] tergiteY = { -1.90f, -2.95f, -3.95f, -4.90f };
        float[] tergiteW = { 1.15f, 1.22f, 1.08f, 0.78f };
        for (int i = 0; i < tergiteY.Length; i++)
            SymLine(top, Struct, 0.55f, 0f, tergiteY[i], tergiteW[i], tergiteY[i], Nx, Ny);

        // Broad swept translucent housefly wings (root ±1.22, +1.35 -> tip ±6.30, -3.20)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (1.22f, 1.40f), (3.40f, 0.55f), (5.55f, -1.25f), (6.30f, -2.95f),
            (5.45f, -3.95f), (3.40f, -3.20f), (1.85f, -1.55f), (1.22f, 0.35f));
        // Iconic Diptera wing venation lines
        SymLine(top, Struct, 0.55f, 1.30f, 1.00f, 5.85f, -2.55f, Nx, Ny);
        SymLine(top, Struct, 0.50f, 1.55f, 0.60f, 4.95f, -3.35f, Nx, Ny);
        SymLine(top, Struct, 0.45f, 2.80f, -0.10f, 4.05f, -2.50f, Nx, Ny);

        // Six splayed articulated insect legs (FL/FR, ML/MR, RL/RR exact PARTS.md coordinates!)
        SymLine(top, Detail, 0.78f, 0.85f, 2.15f, 2.10f, 2.85f, Nx, Ny);
        SymLine(top, Detail, 0.78f, 2.10f, 2.85f, 2.35f, 3.45f, Nx, Ny);
        SymLine(top, Detail, 0.78f, 0.85f, 0.95f, 2.45f, 1.00f, Nx, Ny);
        SymLine(top, Detail, 0.78f, 2.45f, 1.00f, 3.05f, 1.05f, Nx, Ny);
        SymLine(top, Detail, 0.78f, 0.85f, -0.35f, 2.20f, -1.15f, Nx, Ny);
        SymLine(top, Detail, 0.78f, 2.20f, -1.15f, 2.55f, -2.10f, Nx, Ny);

        // Transverse rear Hardtek Boombox (±1.20, Y=-1.12) & GigaChad rider saddle mark
        SymRect(top, Detail, 0.88f, 0.0f, 1.20f, -1.54f, -0.70f, Nx, Ny);
        AddCircleSym(top, Detail, 0.75f, 0.0f, 1.25f, 0.52f, 10, Nx, Ny);

        // Side profile: fly thorax, curved abdomen, rider silhouette, splayed legs, JSID-500 belly canister
        var side = new List<WireframeSegment>(24);
        AddSeg(side, 0.78f, 0.02f, 0.56f, 0.14f, Outer, 1f);
        AddSeg(side, 0.56f, 0.14f, 0.25f, 0.22f, Outer, 1f);
        AddSeg(side, 0.25f, 0.22f, -0.15f, 0.18f, Outer, 1f);
        AddSeg(side, -0.15f, 0.18f, -0.68f, 0.12f, Outer, 1f);
        AddSeg(side, -0.68f, 0.12f, -0.90f, -0.05f, Outer, 1f);
        AddSeg(side, -0.90f, -0.05f, -0.50f, -0.18f, Outer, 1f);
        AddSeg(side, -0.50f, -0.18f, 0.45f, -0.16f, Outer, 1f);
        AddSeg(side, 0.45f, -0.16f, 0.78f, 0.02f, Outer, 1f);
        // Rider torso + head crown on saddle
        AddSeg(side, 0.12f, 0.20f, 0.16f, 0.44f, Detail, 0.90f);
        AddSeg(side, 0.16f, 0.44f, 0.22f, 0.44f, Detail, 0.90f);
        // Boombox silhouette behind saddle
        AddSeg(side, -0.24f, 0.22f, -0.12f, 0.30f, Detail, 0.85f);
        // Belly JSID-500 canister pod
        AddSeg(side, -0.14f, -0.26f, 0.34f, -0.26f, Detail, 0.85f);
        // Swept wing arc
        AddSeg(side, 0.18f, 0.20f, -0.52f, 0.34f, Struct, 0.75f);

        // Front profile: broad dihedral Diptera wings, compound eyes, rider shoulders, 6-leg stance
        var front = new List<WireframeSegment>(20);
        AddSeg(front, -0.94f, 0.24f, -0.20f, 0.08f, Outer, 1f);
        AddSeg(front, 0.20f, 0.08f, 0.94f, 0.24f, Outer, 1f);
        AddSeg(front, -0.20f, -0.12f, 0.20f, -0.12f, Outer, 1f);
        AddSeg(front, -0.20f, -0.12f, -0.20f, 0.14f, Outer, 1f);
        AddSeg(front, 0.20f, -0.12f, 0.20f, 0.14f, Outer, 1f);
        AddSeg(front, -0.20f, 0.14f, 0.20f, 0.14f, Outer, 1f);
        // Heroic rider shoulders + crown
        AddSeg(front, -0.12f, 0.28f, 0.12f, 0.28f, Detail, 0.90f);
        AddSeg(front, -0.05f, 0.28f, 0.00f, 0.42f, Detail, 0.90f);
        AddSeg(front, 0.05f, 0.28f, 0.00f, 0.42f, Detail, 0.90f);
        // Wide splayed legs
        AddSeg(front, -0.20f, -0.08f, -0.46f, -0.34f, Detail, 0.75f);
        AddSeg(front, 0.20f, -0.08f, 0.46f, -0.34f, Detail, 0.75f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(4.25f), CalloutKind.Sensor, "EYES"),
            new WireframeCallout(Nx(0f), Ny(1.25f), CalloutKind.Cockpit, "CHAD"),
            new WireframeCallout(Nx(0f), Ny(-1.12f), CalloutKind.Special, "SOY-BOX"),
            new WireframeCallout(Nx(4.20f), Ny(-1.40f), CalloutKind.Propulsion, "WING-B"),
            new WireframeCallout(Nx(0f), Ny(-3.5f), CalloutKind.WeaponBay, "JSID-500"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Gigafly, "GF-01", "GIGAFLY", "12.60 m", "11.80 m", 1.07f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 7. RH-68 SPARROWHAWK
    // Source: docs/design/rh68-sparrowhawk/art/blueprints/spec.json
    // Hull: 11.80 m (x=0..11.80), Width fuse: 1.84 m, Nacelles: y=±4.95 m (x=5.45), Rotor R=3.25 m -> turning span 16.40 m
    private static AircraftWireframeSpec BuildRh68()
    {
        const float maxR = 8.60f;
        const float cy = 5.90f;
        // Blueprint frame: x aft from nose 0..11.80, y starboard. Map nose to +Y.
        static float Nx(float yStarboard) => yStarboard / maxR;
        static float Ny(float xAft) => (cy - xAft) / maxR;

        var top = new List<WireframeSegment>(112);

        // Diamond-chined narrow stealth fuselage (nose beak 0..11.80, half-width 0.92 m)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0f, 0.00f), (0.38f, 0.55f), (0.76f, 1.85f), (0.92f, 3.60f),
            (0.92f, 6.25f), (0.72f, 8.20f), (0.42f, 10.20f), (0f, 11.80f));

        // High slender shaftless wing (y=0.72..4.65, c=1.62->1.06, -3.5 deg QC sweep)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.72f, 4.92f), (4.65f, 4.78f), (4.65f, 5.84f), (0.72f, 6.54f));
        // Split flaperon hinge line (74% chord)
        SymLine(top, Struct, 0.55f, 1.25f, 6.12f, 4.65f, 5.56f, Nx, Ny);
        SymLine(top, Struct, 0.50f, 2.80f, 5.85f, 2.80f, 6.19f, Nx, Ny);

        // Wingtip faceted tilting electric nacelles (y=±4.95, x=4.30..6.60)
        SymRect(top, Outer, 0.95f, 4.62f, 5.28f, 4.30f, 6.60f, Nx, Ny);

        // Twin 3-blade wide-chord OSTR proprotor arcs (pivot x=5.45, y=±4.95, R=3.25 m)
        AddDashedCircleSym(top, Detail, 0.65f, 4.95f, 5.45f, 3.25f, 18, Nx, Ny);
        // Indexed 90° / 210° / 330° 3-blade silhouettes
        float r = 3.25f;
        SymLine(top, Detail, 0.85f, 4.95f, 5.45f, 4.95f, 5.45f - r, Nx, Ny);
        SymLine(top, Detail, 0.85f, 4.95f, 5.45f, 4.95f + r * 0.866f, 5.45f + r * 0.5f, Nx, Ny);
        SymLine(top, Detail, 0.85f, 4.95f, 5.45f, 4.95f - r * 0.866f, 5.45f + r * 0.5f, Nx, Ny);

        // 40-deg butterfly V-tail (x0=9.55, y0=0.22, semi=2.05, sweep=38 deg -> tip y=1.79)
        PolySym(top, Outer, 0.95f, Nx, Ny,
            (0.22f, 9.55f), (1.79f, 10.95f), (1.79f, 11.67f), (0.22f, 11.17f));
        // Ruddervator hinge line (72% chord)
        SymLine(top, Struct, 0.55f, 0.22f, 10.72f, 1.79f, 11.47f, Nx, Ny);

        // Opaque XVS-4K clamshell cockpit seam (x=2.05..3.75) & 3x4 nose micro-VLS deck (x=0.55..1.85)
        PolySym(top, Struct, 0.65f, Nx, Ny, (0f, 2.05f), (0.64f, 2.45f), (0.68f, 3.70f), (0f, 3.75f));
        SymRect(top, Detail, 0.65f, 0.0f, 0.34f, 0.60f, 1.80f, Nx, Ny);

        // Flush 1.32 m dorsal wingbox satcom dome (x=5.25, r=0.66) & buried IR exhaust slot (x=8.95..10.15)
        AddCircleSym(top, Detail, 0.70f, 0f, 5.25f, 0.66f, 12, Nx, Ny);
        SymRect(top, Struct, 0.65f, 0.0f, 0.26f, 8.95f, 10.15f, Nx, Ny);

        // Twin flank weapon bay seams (x=3.85..6.15) & centerline spine
        SymRect(top, Struct, 0.55f, 0.48f, 0.90f, 3.85f, 6.15f, Nx, Ny);
        Line(top, Struct, 0.50f, 0f, 0.0f, 0f, 11.80f, Nx, Ny);

        // Side profile: overhanging beak, windowless stepped hull, flush satcom dome, 40 deg V-tail
        var side = new List<WireframeSegment>(20);
        AddSeg(side, 0.95f, -0.06f, 0.68f, 0.08f, Outer, 1f);
        AddSeg(side, 0.68f, 0.08f, 0.36f, 0.14f, Outer, 1f);
        AddSeg(side, 0.36f, 0.14f, -0.22f, 0.14f, Outer, 1f);
        AddSeg(side, -0.22f, 0.14f, -0.84f, 0.05f, Outer, 1f);
        AddSeg(side, -0.84f, 0.05f, -0.94f, 0.02f, Outer, 1f);
        AddSeg(side, -0.94f, 0.02f, -0.78f, -0.05f, Outer, 1f);
        AddSeg(side, -0.78f, -0.05f, -0.18f, -0.15f, Outer, 1f);
        AddSeg(side, -0.18f, -0.15f, 0.74f, -0.14f, Outer, 1f);
        AddSeg(side, 0.74f, -0.14f, 0.95f, -0.06f, Outer, 1f);
        // 40-deg V-tail fin & tip endcap
        AddSeg(side, -0.58f, 0.08f, -0.82f, 0.36f, Outer, 0.95f);
        AddSeg(side, -0.82f, 0.36f, -0.95f, 0.35f, Outer, 0.95f);
        AddSeg(side, -0.95f, 0.35f, -0.86f, 0.05f, Outer, 0.95f);
        // Flush satcom dome & chin gun bay
        AddSeg(side, -0.04f, 0.14f, 0.16f, 0.20f, Detail, 0.80f);
        AddSeg(side, 0.58f, -0.14f, 0.76f, -0.19f, Detail, 0.80f);

        // Front profile: diamond-chined hull, razor high wing, wingtip nacelles/discs, 40 deg V-tail
        var front = new List<WireframeSegment>(20);
        AddSeg(front, -0.58f, 0.09f, 0.58f, 0.09f, Outer, 1f);
        AddSeg(front, -0.12f, -0.12f, 0.12f, -0.12f, Outer, 1f);
        AddSeg(front, -0.12f, -0.12f, -0.14f, 0.00f, Outer, 1f);
        AddSeg(front, -0.14f, 0.00f, -0.10f, 0.12f, Outer, 1f);
        AddSeg(front, -0.10f, 0.12f, 0.10f, 0.12f, Outer, 1f);
        AddSeg(front, 0.10f, 0.12f, 0.14f, 0.00f, Outer, 1f);
        AddSeg(front, 0.14f, 0.00f, 0.12f, -0.12f, Outer, 1f);
        // 40-deg V-tail + beveled tip end-caps
        AddSeg(front, -0.04f, 0.06f, -0.24f, 0.32f, Outer, 0.95f);
        AddSeg(front, 0.04f, 0.06f, 0.24f, 0.32f, Outer, 0.95f);
        // Proprotor span arcs
        AddSeg(front, -0.95f, 0.09f, -0.20f, 0.09f, Detail, 0.72f);
        AddSeg(front, 0.20f, 0.09f, 0.95f, 0.09f, Detail, 0.72f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(2.90f), CalloutKind.Cockpit, "XVS-4K"),
            new WireframeCallout(Nx(4.95f), Ny(5.45f), CalloutKind.Rotor, "OSTR-R"),
            new WireframeCallout(Nx(-4.95f), Ny(5.45f), CalloutKind.Propulsion, "OSTR-L"),
            new WireframeCallout(Nx(0f), Ny(5.00f), CalloutKind.WeaponBay, "4-BAY"),
            new WireframeCallout(Nx(0f), Ny(10.50f), CalloutKind.Sensor, "V-TAIL"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Rh68, "RH-68", "RH-68 SPARROWHAWK", "16.40 m*", "11.80 m", 1.39f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ 8. HX-42 LINGFENG
    // Source: aircraft/hx42/art/blueprints/spec.json & hx42_spec.py Rev 5 exact stations!
    // Length: 20.40 m (x=0..20.40 sting), Span: 15.80 m (±7.90 m -36 deg scimitar FSW!)
    private static AircraftWireframeSpec BuildHx42()
    {
        const float maxR = 10.65f;
        const float cy = 10.20f;
        // Generator frame: x aft from nose 0..20.40, y starboard. Map nose to +Y.
        static float Nx(float yStarboard) => yStarboard / maxR;
        static float Ny(float xAft) => (cy - xAft) / maxR;

        var top = new List<WireframeSegment>(112);

        // Chined stealth fuselage needle nose -> mid body -> diamond tail sting (0..20.40 m)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.00f, 0.00f), (0.32f, 1.88f), (0.68f, 4.30f), (0.80f, 6.85f),
            (0.84f, 10.20f), (0.88f, 13.80f), (1.35f, 16.50f), (0.76f, 18.60f),
            (0.32f, 19.65f), (0.00f, 20.40f));

        // Lowered joined forward delta strakes framing open triangular vortex cutouts (x 5.1..11.55)
        PolySym(top, Outer, 0.96f, Nx, Ny,
            (0.74f, 5.20f), (3.16f, 11.45f), (3.16f, 12.66f), (0.82f, 10.22f));
        // Open triangular strake vortex cutout + 5 active louvers
        PolySym(top, Struct, 0.72f, Nx, Ny,
            (0.80f, 7.90f), (2.28f, 11.35f), (0.80f, 10.22f), (0.80f, 7.90f));
        SymLine(top, Detail, 0.55f, 0.82f, 8.75f, 1.04f, 8.75f, Nx, Ny);
        SymLine(top, Detail, 0.55f, 0.82f, 9.55f, 1.38f, 9.55f, Nx, Ny);
        SymLine(top, Detail, 0.55f, 0.95f, 10.35f, 1.72f, 10.35f, Nx, Ny);

        // Manta inner wing + iconic -36 deg scimitar forward-swept outer wing (y=0.78..7.90 m!)
        PolySym(top, Outer, 1.0f, Nx, Ny,
            (0.82f, 10.22f), (3.16f, 12.66f), (7.56f, 9.48f), (7.90f, 9.95f),
            (7.90f, 10.65f), (7.56f, 10.90f), (3.16f, 15.80f), (0.88f, 14.35f));
        // Wing kink splice, LE flap & flaperon/drag-rudder hinge lines
        SymLine(top, Struct, 0.62f, 3.16f, 12.66f, 3.16f, 15.80f, Nx, Ny);
        SymLine(top, Struct, 0.55f, 3.55f, 12.68f, 7.48f, 9.85f, Nx, Ny);
        SymLine(top, Struct, 0.55f, 3.85f, 14.32f, 7.52f, 10.55f, Nx, Ny);

        // Chiseled Darkstar over-wing anti-shock nacelle booms + 42-deg canted twin stealth fins
        PolySym(top, Outer, 0.92f, Nx, Ny,
            (2.82f, 13.45f), (3.28f, 14.60f), (3.24f, 17.80f), (2.94f, 18.85f),
            (2.68f, 17.80f), (2.64f, 14.60f), (2.82f, 13.45f));
        SymLine(top, Outer, 0.88f, 2.94f, 14.90f, 3.56f, 17.20f, Nx, Ny);
        SymLine(top, Outer, 0.88f, 3.56f, 17.20f, 3.54f, 17.95f, Nx, Ny);
        SymLine(top, Outer, 0.88f, 3.54f, 17.95f, 2.94f, 18.30f, Nx, Ny);

        // All-moving clipped-delta obsidian tailerons (y=1.58..4.42)
        PolySym(top, Outer, 0.95f, Nx, Ny,
            (1.58f, 16.55f), (4.42f, 18.18f), (4.42f, 18.78f), (1.58f, 18.92f));

        // Twin flat serrated 2D/3D TVC nozzles
        SymRect(top, Detail, 0.90f, 0.34f, 1.34f, 16.50f, 19.25f, Nx, Ny);

        // Armored opaque COFFIN cockpit hood outline & internal main weapon bay doors
        PolySym(top, Detail, 0.78f, Nx, Ny, (0f, 2.20f), (0.48f, 4.10f), (0.46f, 6.20f), (0f, 6.75f));
        SymRect(top, Struct, 0.60f, 0.0f, 0.62f, 8.15f, 13.45f, Nx, Ny);
        Line(top, Struct, 0.50f, 0f, 0.0f, 0f, 20.40f, Nx, Ny);

        // Side profile: razor dagger nose, faceted COFFIN spine, canted twin fins, folding ventral fin, 2D TVC
        var side = new List<WireframeSegment>(22);
        AddSeg(side, 0.96f, -0.02f, 0.68f, 0.09f, Outer, 1f);
        AddSeg(side, 0.68f, 0.09f, 0.48f, 0.16f, Outer, 1f);
        AddSeg(side, 0.48f, 0.16f, 0.24f, 0.12f, Outer, 1f);
        AddSeg(side, 0.24f, 0.12f, -0.42f, 0.11f, Outer, 1f);
        AddSeg(side, -0.42f, 0.11f, -0.96f, 0.01f, Outer, 1f);
        AddSeg(side, -0.96f, 0.01f, -0.84f, -0.05f, Outer, 1f);
        AddSeg(side, -0.84f, -0.05f, 0.66f, -0.09f, Outer, 1f);
        AddSeg(side, 0.66f, -0.09f, 0.96f, -0.02f, Outer, 1f);
        // Canted twin fin
        AddSeg(side, -0.44f, 0.10f, -0.66f, 0.30f, Outer, 0.95f);
        AddSeg(side, -0.66f, 0.30f, -0.78f, 0.30f, Outer, 0.95f);
        AddSeg(side, -0.78f, 0.30f, -0.82f, 0.08f, Outer, 0.95f);
        // Folding ventral fin deployed
        AddSeg(side, -0.54f, -0.06f, -0.64f, -0.22f, Detail, 0.85f);
        AddSeg(side, -0.64f, -0.22f, -0.78f, -0.20f, Detail, 0.85f);
        AddSeg(side, -0.78f, -0.20f, -0.84f, -0.05f, Detail, 0.85f);

        // Front profile: soaring +14.8-deg gull FSW dihedral, 42-deg canted twin fins, lowered strakes, ventral fin
        var front = new List<WireframeSegment>(22);
        AddSeg(front, -0.76f, 0.26f, -0.30f, 0.04f, Outer, 1f);
        AddSeg(front, 0.30f, 0.04f, 0.76f, 0.26f, Outer, 1f);
        AddSeg(front, -0.30f, 0.04f, -0.10f, 0.05f, Outer, 1f);
        AddSeg(front, 0.10f, 0.05f, 0.30f, 0.04f, Outer, 1f);
        AddSeg(front, -0.10f, -0.08f, 0.10f, -0.08f, Outer, 1f);
        AddSeg(front, -0.10f, -0.08f, -0.12f, 0.02f, Outer, 1f);
        AddSeg(front, -0.12f, 0.02f, 0.00f, 0.16f, Outer, 1f);
        AddSeg(front, 0.00f, 0.16f, 0.12f, 0.02f, Outer, 1f);
        AddSeg(front, 0.12f, 0.02f, 0.10f, -0.08f, Outer, 1f);
        // 42-deg outward-canted twin fins
        AddSeg(front, -0.28f, 0.08f, -0.44f, 0.28f, Outer, 0.95f);
        AddSeg(front, 0.28f, 0.08f, 0.44f, 0.28f, Outer, 0.95f);
        // Deployed ventral fin
        AddSeg(front, 0f, -0.08f, 0f, -0.24f, Detail, 0.85f);

        var callouts = new[]
        {
            new WireframeCallout(Nx(0f), Ny(4.45f), CalloutKind.Cockpit, "XVS-4K"),
            new WireframeCallout(Nx(1.85f), Ny(9.80f), CalloutKind.Special, "LOUVER"),
            new WireframeCallout(Nx(0f), Ny(10.80f), CalloutKind.WeaponBay, "10+4 BAY"),
            new WireframeCallout(Nx(5.60f), Ny(11.40f), CalloutKind.Sensor, "FSW -36°"),
            new WireframeCallout(Nx(-0.84f), Ny(18.20f), CalloutKind.Propulsion, "3D TVC"),
        };

        return new AircraftWireframeSpec(
            AircraftId.Hx42, "HX-42", "HX-42 LINGFENG", "15.80 m", "20.40 m", 0.77f,
            top.ToArray(), side.ToArray(), front.ToArray(), callouts);
    }

    // ------------------------------------------------------------------ Geometry builders

    private static void AddSeg(List<WireframeSegment> list, float x0, float y0, float x1, float y1, byte group, float weight)
    {
        list.Add(new WireframeSegment(x0, y0, x1, y1, group, weight));
    }

    private static void Line(List<WireframeSegment> list, byte group, float weight,
        float x0, float y0, float x1, float y1, Func<float, float> nx, Func<float, float> ny)
    {
        list.Add(new WireframeSegment(nx(x0), ny(y0), nx(x1), ny(y1), group, weight));
    }

    private static void SymLine(List<WireframeSegment> list, byte group, float weight,
        float x0, float y0, float x1, float y1, Func<float, float> nx, Func<float, float> ny)
    {
        list.Add(new WireframeSegment(nx(x0), ny(y0), nx(x1), ny(y1), group, weight));
        if (Math.Abs(x0) > 1e-4f || Math.Abs(x1) > 1e-4f)
            list.Add(new WireframeSegment(nx(-x0), ny(y0), nx(-x1), ny(y1), group, weight));
    }

    private static void PolySym(List<WireframeSegment> list, byte group, float weight,
        Func<float, float> nx, Func<float, float> ny, params (float x, float y)[] pts)
    {
        for (int i = 0; i < pts.Length - 1; i++)
            SymLine(list, group, weight, pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, nx, ny);
    }

    private static void SymRect(List<WireframeSegment> list, byte group, float weight,
        float x0, float x1, float y0, float y1, Func<float, float> nx, Func<float, float> ny)
    {
        SymLine(list, group, weight, x0, y0, x1, y0, nx, ny);
        SymLine(list, group, weight, x1, y0, x1, y1, nx, ny);
        SymLine(list, group, weight, x1, y1, x0, y1, nx, ny);
        SymLine(list, group, weight, x0, y1, x0, y0, nx, ny);
    }

    private static void AddCircleSym(List<WireframeSegment> list, byte group, float weight,
        float cx, float cy, float r, int segments, Func<float, float> nx, Func<float, float> ny)
    {
        double step = Math.PI * 2.0 / segments;
        for (int i = 0; i < segments; i++)
        {
            double a0 = i * step;
            double a1 = (i + 1) * step;
            float x0 = cx + (float)Math.Cos(a0) * r;
            float y0 = cy + (float)Math.Sin(a0) * r;
            float x1 = cx + (float)Math.Cos(a1) * r;
            float y1 = cy + (float)Math.Sin(a1) * r;
            SymLine(list, group, weight, x0, y0, x1, y1, nx, ny);
        }
    }

    private static void AddDashedCircleSym(List<WireframeSegment> list, byte group, float weight,
        float cx, float cy, float r, int segments, Func<float, float> nx, Func<float, float> ny)
    {
        double step = Math.PI * 2.0 / segments;
        for (int i = 0; i < segments; i += 2)
        {
            double a0 = i * step;
            double a1 = (i + 1) * step;
            float x0 = cx + (float)Math.Cos(a0) * r;
            float y0 = cy + (float)Math.Sin(a0) * r;
            float x1 = cx + (float)Math.Cos(a1) * r;
            float y1 = cy + (float)Math.Sin(a1) * r;
            SymLine(list, group, weight, x0, y0, x1, y1, nx, ny);
        }
    }
}
