using UnityEngine;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Where Savra's ring, second sun, moon and orbital yard stand in a map's sky. The kit's tools/sky/preview.py does the same sums.
/// Ring and stars are true to the map's latitude and hour. Moon, second sun and yard are placed: which season it is and where the yard
/// is on its orbit are free, so every flight gets them above the horizon and on the side away from the sun, where they are lit.
/// </summary>
internal readonly struct SkySystem
{
    // Vela is really half a degree wide and the yard far less. The moon is drawn as big as people remember it, the yard just big enough to know its shape.
    internal const float VelaRadius = 1.8f, YardRadius = 1.5f;
    private const float YardOrbit = 2.6f, YardLowest = 15f;
    internal const string OnVela = "vela", AtCrown = "crown";       // a map's "space": it lies above Savra's air

    internal readonly Vector3 Pole, Amber, Vela, VelaUp, Yard, YardUp;
    /// <summary>1: they stand in the west (morning flights), -1: in the east.</summary>
    internal readonly float Side;
    /// <summary>Drawn radius of the moon and half width of the yard, degrees; 0: not in this sky.</summary>
    internal readonly float VelaSize, YardSize;
    /// <summary>Savra is a globe in the sky, for the maps above its air: seen from Eye, in its own radii, its longitude 0 toward East, the sun toward Sun.</summary>
    internal readonly bool Globe;
    internal readonly Vector3 Eye, East, Sun;
    /// <summary>How the stars are turned on such a map: the latitude they are seen from and the hour.</summary>
    internal readonly float StarLatitude, StarHour;

    private SkySystem(Vector3 pole, Vector3 amber, Vector3 vela, Vector3 yard, Vector3 yardOut, float side) : this()
    {
        Pole = pole; Amber = amber; Vela = vela; Yard = yard; Side = side;
        VelaUp = Upright(vela, pole);
        YardUp = Upright(yard, yardOut);
        VelaSize = VelaRadius; YardSize = YardRadius;
        Eye = Vector3.up;
    }

    private SkySystem(Vector3 pole, Vector3 eye, float longitude, Vector3 sun, Vector3 amber, Vector3 vela, float velaSize, Vector3 yard, float yardSize, float starLatitude, float starHour) :
        this(pole, amber, vela, yard, pole, 1f)
    {
        Globe = true; Eye = eye; Sun = sun; VelaSize = velaSize; YardSize = yardSize; StarLatitude = starLatitude; StarHour = starHour;
        Vector3 toward = (eye - pole * Vector3.Dot(eye, pole)).normalized;
        float turned = longitude * Mathf.Deg2Rad;
        East = toward * Mathf.Cos(turned) + Vector3.Cross(pole, toward) * Mathf.Sin(turned);
    }

    /// <summary>The sky of a map above the air. Its numbers are agreed with the maps, whose shadows are painted for them.</summary>
    internal static SkySystem Above(string space, float hour) => space == AtCrown ? Crown(hour) : Rim(hour);

    // On the south rim of Vela. Savra hangs upside down over the north; the sun stands still, low in the west, and so do the stars.
    private static SkySystem Rim(float hour)
    {
        Vector3 savra = Bearing(4f, 13f), sun = Bearing(281f, 9f);
        Vector3 down = (savra * savra.y - Vector3.up).normalized, right = Vector3.Cross(Vector3.up, savra).normalized;
        const float lean = 17f * Mathf.Deg2Rad, open = 8.5f * Mathf.Deg2Rad;
        Vector3 pole = ((down * Mathf.Cos(lean) + right * Mathf.Sin(lean)) * Mathf.Cos(open) - savra * Mathf.Sin(open)).normalized;
        return new SkySystem(pole, savra * -9.57f, 95f + hour * 15f, sun, new Vector3(0.52f, 0.42f, 0.74f).normalized, Vector3.down, 0f, Vector3.down, 0f, 38f, 12f);
    }

    // Beside the elevator's cable at 6.61 radii, Savra due south along it. Up is the sky's north, leaning 9 degrees so that the ring opens.
    // The sun goes round once a day: at noon it stands behind whoever looks at Savra.
    private static SkySystem Crown(float hour)
    {
        const float up = 81f * Mathf.Deg2Rad;
        Vector3 pole = new Vector3(0f, Mathf.Sin(up), Mathf.Cos(up)), outward = new Vector3(0f, -Mathf.Cos(up), Mathf.Sin(up)), east = new Vector3(1f, 0f, 0f), eye = Vector3.forward * 6.61f;
        Vector3 sun = Toward(pole, east, outward, (12f - hour) * 15f, 23.4f);
        Vector3 yard = (Toward(pole, east, outward, -128f, 0f) * YardOrbit - eye).normalized;
        return new SkySystem(pole, eye, 156f, sun, new Vector3(0.62f, 0.34f, -0.70f).normalized, new Vector3(-0.80f, 0.30f, -0.52f).normalized, 0.55f, yard, 0.2f, 81f, hour);
    }

    private static Vector3 Bearing(float bearing, float up)
    {
        float b = bearing * Mathf.Deg2Rad, u = up * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(b) * Mathf.Cos(u), Mathf.Sin(u), Mathf.Cos(b) * Mathf.Cos(u));
    }

    /// <param name="pole">Toward the sky's north pole; its height is the map's latitude.</param>
    /// <param name="start">Time of day when the mission began.</param>
    /// <param name="hour">Time of day now.</param>
    /// <param name="moon">Where the game's own moon stands, null when the mission sets no moon phase.</param>
    internal static SkySystem At(Vector3 pole, float start, float hour, Vector3? moon)
    {
        pole = pole.normalized;
        Vector3 north = new Vector3(pole.x, 0f, pole.z);
        north = north.sqrMagnitude > 1e-6f ? north.normalized : Vector3.forward;
        Vector3 east = Vector3.Cross(Vector3.up, north), noon = Vector3.Cross(pole, east);
        float latitude = Mathf.Atan2(pole.y, Mathf.Sqrt(pole.x * pole.x + pole.z * pole.z)) * Mathf.Rad2Deg;
        float half = latitude >= 0f ? 1f : -1f, steep = Mathf.Abs(latitude);
        float side = start >= 3f && start < 11f ? 1f : -1f;
        float sunAtStart = (start - 12f) * 15f, turned = Mathf.Repeat(hour - start, 24f) * 15f;

        float velaAngle;
        Vector3 vela;
        if (moon.HasValue)
        {
            vela = moon.Value.normalized;
            velaAngle = Mathf.Atan2(-Vector3.Dot(vela, east), Vector3.Dot(vela, noon)) * Mathf.Rad2Deg - turned;
        }
        else
        {
            velaAngle = side * 52f;
            if (Mathf.Abs(sunAtStart) < 120f && side * (velaAngle - sunAtStart) < 62f) velaAngle = sunAtStart + side * 62f;
            // near the equator the ring stands where the moon would be; near the pole a low moon would never rise
            float lift = 7f - 13f * Mathf.Clamp01((steep - 5f) / 20f) + 20f * Mathf.Clamp01((steep - 45f) / 25f);
            vela = Toward(pole, east, noon, velaAngle + turned, half * lift);
        }

        float amberAngle = side * 34f;
        if (Mathf.Abs(Mathf.DeltaAngle(velaAngle, amberAngle)) < 12f) amberAngle = velaAngle - side * 16f;
        Vector3 amber = Toward(pole, east, noon, amberAngle + turned, half * 14f);

        // The yard rides just outside the ring, in its plane. shortcut: it keeps its place in the sky, really it crosses it in two hours;
        // move it when something in the game is meant to happen there.
        Vector3 seat = Toward(pole, east, noon, side * 24f, 0f);
        Vector3 yard = (seat * YardOrbit - Vector3.up).normalized;
        float lowest = Mathf.Sin(YardLowest * Mathf.Deg2Rad);
        if (yard.y < lowest)
        {
            Vector3 flat = new Vector3(yard.x, 0f, yard.z);
            flat = flat.sqrMagnitude > 1e-6f ? flat.normalized : north * -half;
            yard = flat * Mathf.Cos(YardLowest * Mathf.Deg2Rad) + Vector3.up * lowest;
        }
        return new SkySystem(pole, amber, vela, yard, seat, side);
    }

    /// <summary>A place in the sky by its angle west of the meridian and north of the equator, in degrees.</summary>
    private static Vector3 Toward(Vector3 pole, Vector3 east, Vector3 noon, float west, float north)
    {
        float h = west * Mathf.Deg2Rad, d = north * Mathf.Deg2Rad;
        return (noon * Mathf.Cos(h) - east * Mathf.Sin(h)) * Mathf.Cos(d) + pole * Mathf.Sin(d);
    }

    private static Vector3 Upright(Vector3 toward, Vector3 up)
    {
        Vector3 square = up - toward * Vector3.Dot(up, toward);
        return square.sqrMagnitude > 1e-4f ? square.normalized : Vector3.Cross(toward, Mathf.Abs(toward.x) < 0.9f ? new Vector3(1f, 0f, 0f) : Vector3.up).normalized;
    }
}

/// <summary>Where a map lies on Savra (the lore's planet/seed101_anchors.json), for the planet seen from the stratosphere: SkyLand.hlsl.</summary>
internal readonly struct SavraPlace
{
    /// <summary>The map's middle on the globe: x toward longitude 0, z to the north pole.</summary>
    internal readonly Vector3 Up;
    /// <summary>So far round it, in km on the globe, the view shows open sea: these maps end in the sea.</summary>
    internal readonly float OpenSea;
    /// <summary>How many km of the globe are drawn as one, which brings the next lands out of the haze. 1: the map goes on as land, in picture sky-near-(id).</summary>
    internal readonly float Shrink;

    private SavraPlace(float latitude, float longitude, float openSea, float shrink)
    {
        float up = latitude * Mathf.Deg2Rad, east = longitude * Mathf.Deg2Rad;
        Up = new Vector3(Mathf.Cos(up) * Mathf.Cos(east), Mathf.Cos(up) * Mathf.Sin(east), Mathf.Sin(up));
        OpenSea = openSea;
        Shrink = shrink;
    }

    /// <summary>preview.py's MAPS has the same numbers. A map that is not in the lore lies where Heartland does.</summary>
    internal static SavraPlace Of(string map) => map switch
    {
        "ignus" => new SavraPlace(45.05f, 141.57f, 240f, 4f),
        "marisol" => new SavraPlace(41.47f, 105.18f, 280f, 3f),
        "ashkara" => new SavraPlace(27.98f, -31.93f, 0f, 1f),
        "hollin" => new SavraPlace(-4.12f, 129.43f, 0f, 1f),
        "hvitsund" => new SavraPlace(71.40f, 53.09f, 0f, 1f),
        "kaizen" => new SavraPlace(0f, 156.03f, 290f, 5f),
        "tassara" => new SavraPlace(-21f, 22.44f, 0f, 1f),
        "suhul" => new SavraPlace(-23.95f, 31.35f, 250f, 3.5f),
        "kairun" => new SavraPlace(41.37f, 131.52f, 300f, 4f),
        "clausenine" => new SavraPlace(12f, 70f, 240f, 4f),     // the lore has no point for her: open sea on her way from Varunda to Marisol
        _ => new SavraPlace(35f, 139.04f, 300f, 5f),
    };

    /// <summary>The same place without a picture of its own country, or with nothing but sea when there is no globe to draw.</summary>
    internal SavraPlace Alone(bool globe) => new SavraPlace(this, globe ? 400f : 1e6f);

    private SavraPlace(SavraPlace at, float openSea) { Up = at.Up; OpenSea = openSea; Shrink = 4f; }
}
