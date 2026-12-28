using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Fills the weather console (Ctrl+O) with sky, cloud layers, wind and fronts from the live weather, and passes on the
/// host's choice of a sky or a new cloud layout.
/// </summary>
internal sealed class MetOfficeAdapter
{
    private const float KmPerMetre = 0.001f;
    private const float StormSeconds = 1f;
    private readonly WeatherManager w;
    private readonly StormCell[] stormScratch = new StormCell[MetOfficeModel.MaxStorms];
    private readonly MetStorm[] storms = new MetStorm[MetOfficeModel.MaxStorms];
    private int stormCount;
    private float stormsUntil;
    private WeatherKey stormsOf;

    public MetOfficeAdapter(WeatherManager manager) { w = manager; }

    public void Fill(MetOfficeModel m)
    {
        m.Reset();
        m.Host = w.CanCommand;
        WeatherKey key = w.LiveKey;
        WeatherField field = w.Field;
        if (key == null || field == null || !w.IsCaptured || !w.TryMissionSeconds(out float now)) return;
        m.Captured = true;
        m.MissionSeconds = now;

        WeatherPoint p = w.LocalWeather;
        WeatherTape tape = field.TapeSource;
        float camX = w.FieldPosition.x, camZ = w.FieldPosition.y;
        float sCam = field.Frame.S(camX, camZ);
        int skyHere = tape != null ? tape.SkyIndexAt(sCam) : -1;
        m.Class = SkyMath.ClassOf(field.RowAt(camX, camZ));
        m.Cover = p.SkyCover;
        m.PinnedSky = key.SkyPin < SkyLibrary.Count ? key.SkyPin : -1;

        // The climate's own sets (an alpine map's wave clouds) and the map's own story are mission weather, not something the host forced.
        byte own = WeatherClimate.Sets(key.Climate, key.Seed, key.MissionClass);
        m.LocalStorms = (key.Sets & Superstructures.LocalStormSet) != 0;
        m.Forced = (key.Sets & ~own) != 0 || (own & ~key.Sets & Superstructures.LocalStormSet) != 0 ||
            key.Story < WeatherStories.Count && key.Story != WeatherClimate.Story(WeatherClimate.Local) || key.HasAnchor ||
            w.ForcedRainIntensity.HasValue;
        m.SkyNumber = skyHere + 1;
        m.SkyName = skyHere >= 0 ? SkyLibrary.Get(skyHere).Name : RegimeSnapshot.FromType(m.Class).Name;
        m.Metar = WeatherMetar.Line(p);
        SetLayer(m, 0, "HIGH", p.HighCover, p.HighBase);
        SetLayer(m, 1, "MID", p.MidCover, p.MidBase);
        SetLayer(m, 2, "LOW", p.LowCover, p.CloudBase);

        Vector3 wind = w.CurrentWindVelocity;
        WeatherForecast.FormatWind(wind.x, wind.z, out float kts, out _, out int from);
        m.WindFromDeg = from;
        m.WindMps = kts / 1.943844f;

        CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameraState != null ? cameraState.mainCamera : null;
        if (camera != null)
        {
            GlobalPosition at = camera.transform.GlobalPosition();
            m.HasCamera = true;
            m.CamX = at.x * KmPerMetre; m.CamZ = at.z * KmPerMetre;
        }
        if (tape != null)
        {
            MetOfficeTapeFill.Strip(m, tape, sCam);
            MetOfficeTapeFill.Fronts(m, tape, field.Frame, m.CamX * 1000f, m.CamZ * 1000f);
        }
        MetOfficeTapeFill.Profile(m, field.Tape, sCam);
        if (Time.unscaledTime >= stormsUntil || !ReferenceEquals(stormsOf, key))
        {
            stormsUntil = Time.unscaledTime + StormSeconds;
            stormsOf = key;
            stormCount = MetOfficeTapeFill.Storms(field, camX, camZ, stormScratch, storms);
        }
        m.StormCount = stormCount;
        System.Array.Copy(storms, m.Storms, stormCount);
        m.LayoutSalt = key.LayoutSalt;
        m.Sanitize();
    }

    private static void SetLayer(MetOfficeModel m, int i, string label, float cover, float baseMetres) =>
        m.Layers[i] = new MetLayer { Present = cover >= 0.05f, Label = label, Cover = cover, BaseMetres = baseMetres };

    private bool Ready => w.CanCommand && w.IsCaptured;

    // A command rekeys the weather and its field is rebuilt the frame after: until then there is nothing new to show.
    public bool Rebuilding => w.LiveKey != null && w.Field == null && w.IsCaptured;

    public bool PinSky(int sky)
    {
        if (!Ready) return false;
        return sky < 0 ? w.ApplyScenario(WeatherScenario.ResetAll) : w.PinSky((byte)sky);
    }

    public bool ToggleLocalStorms() => Ready && w.SetLocalStorms((w.LiveKey.Sets & Superstructures.LocalStormSet) == 0);

    public bool Reroll()
    {
        if (!Ready) return false;
        w.RerollLayout();
        return true;
    }
}
