using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;
using Blip = BoscaliSummer.Features.World.Domain.ClauseNinePages.Blip;

namespace BoscaliSummer.Features.World.Runtime;

// The screens aboard the company's ship that show what is really going on: ClauseNinePages draws them, ClauseNine.hlsl lays each over its
// painted one. One is redrawn a frame at the most, and only those that can be seen.
internal sealed class ClauseNineScreens : MonoBehaviour
{
    // In the order of the painted sheet: the row with the ten sea miles, then the row with her machinery.
    private enum Page { Radar, Nav, Engine, Stability, Weather, Cameras, Air, Radio, Mimic, Power, Tanks, Steering, Film, Arcade, Test, Shortwave }

    private const int Pages = 16, Trail = 64;
    private const float Sweep = 144f;       // degrees a second
    private static readonly int Screens = Shader.PropertyToID("_CN9_Screens"), Live = Shader.PropertyToID("_CN9_Live");

    private sealed class Screen
    {
        internal ulong Places;
        internal float Seconds, Due;        // between two pictures; when the next is
        internal bool Battery;              // on without her generators
        internal Action<float> Draw;
    }

    private readonly Screen[] screens = new Screen[Pages];
    private readonly PixelBoard board = new PixelBoard();
    private readonly List<(float East, float North, Blip Kind)> contacts = new List<(float, float, Blip)>();
    private readonly List<(string Name, string State, float Fuel)> planes = new List<(string, string, float)>();
    private readonly float[] turns = new float[Trail], heat = new float[Trail], shake = new float[Trail];
    private ClauseNineRooms rooms;
    private Texture2DArray shown;
    private Texture2D sheet;
    private int newest;

    internal readonly ClauseNineArcade Arcade = new ClauseNineArcade(new System.Random());
    internal float Film = -1f;              // seconds into it; below zero nobody has started it
    internal float TestSpeed;               // of the engine in the test cell, 0 to 1

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        ClauseNinePlant plant = owner.Plant;
        shown = new Texture2DArray(PixelBoard.Width, PixelBoard.Height, Pages, TextureFormat.RGBA32, true, false) { name = "ClauseNineScreens", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        sheet = new Texture2D(PixelBoard.Width, PixelBoard.Height, TextureFormat.RGBA32, true, false) { name = "ClauseNineScreen" };
        Put(Page.Radar, .12f, false, hour => ClauseNinePages.Radar(board, Time.time * Sweep % 360f, About()), "bridge ops");
        Put(Page.Nav, 1f, true, hour => ClauseNinePages.Plotter(board, plant, hour), "bridge ops");
        Put(Page.Engine, .3f, true, hour => ClauseNinePages.Engine(board, plant, hour), "bridge control engine_fit machines ops");
        Put(Page.Stability, 5f, false, hour => board.Clear(), "bridge control ops");      // the painted one: she lies still
        Put(Page.Weather, 2f, false, hour =>
        {
            var (sky, wind, from, gusts, glass) = Weather();
            ClauseNinePages.Weather(board, hour, sky, wind, from, gusts, glass);
        }, "bridge mess ops");
        Put(Page.Cameras, .25f, false, hour => ClauseNinePages.Cameras(board, hour, Time.time), "bridge control ops");
        Put(Page.Air, 1f, false, hour =>
        {
            planes.Clear();
            rooms.Aboard.Flights(planes);
            ClauseNinePages.Flights(board, hour, planes, rooms.Fittings.StripTaken, rooms.Fittings.LiftUp);
        }, "bridge ops");
        Put(Page.Radio, .2f, true, hour => ClauseNinePages.Radio(board, hour, Time.time, RadioState.MilitaryChatterOn), "bridge fore_4");
        Put(Page.Mimic, .4f, true, hour => ClauseNinePages.Mimic(board, plant, hour), "control");
        Put(Page.Power, .4f, true, hour => ClauseNinePages.Power(board, plant, hour), "control");
        Put(Page.Tanks, 1f, true, hour => ClauseNinePages.Tanks(board, plant, hour), "control");
        Put(Page.Steering, .2f, true, hour => ClauseNinePages.Steering(board, plant, hour), "steering");
        Put(Page.Film, 1f / 15f, false, hour =>
        {
            if (Film < 0f) ClauseNinePages.Screenless(board, hour);
            else ClauseNinePages.Film(board, Film % ClauseNinePages.FilmSeconds);
        }, "aft_store");
        Put(Page.Arcade, 1f / 40f, false, hour => Arcade.Paint(board), "aft_store");
        Put(Page.Test, .25f, false, hour =>
        {
            float jitter = Mathf.PerlinNoise(Time.time * 3f, .5f) - .5f;
            newest = (newest + 1) % Trail;
            turns[newest] = Mathf.Clamp01(TestSpeed + jitter * .04f * TestSpeed);
            heat[newest] = Mathf.Lerp(heat[(newest + Trail - 1) % Trail], TestSpeed > 0f ? .35f + .5f * TestSpeed : 0f, .06f);
            shake[newest] = TestSpeed * (.16f + .3f * Mathf.Abs(jitter)) + (TestSpeed is > .42f and < .52f ? .35f : 0f);      // it has a turn it does not like
            ClauseNinePages.TestStand(board, hour, turns, heat, shake, newest);
        }, "between engine_shop");
        Put(Page.Shortwave, .25f, false, hour => ClauseNinePages.Waterfall(board, hour, Time.time), "fore_4");
        Shader.SetGlobalTexture(Screens, shown);
        Shader.SetGlobalFloat(Live, 1f);
    }

    private void Put(Page page, float seconds, bool battery, Action<float> draw, string places) =>
        screens[(int)page] = new Screen { Places = rooms.View.Mask(places), Seconds = seconds, Battery = battery, Draw = draw };

    private void OnDestroy()
    {
        Shader.SetGlobalFloat(Live, 0f);    // back to the painted ones
        if (shown != null) Destroy(shown);
        if (sheet != null) Destroy(sheet);
    }

    private void LateUpdate()
    {
        if (rooms == null || !rooms.View.Aboard) return;
        float now = Time.unscaledTime, late = 0f;
        int next = -1;
        for (int i = 0; i < Pages; i++)
        {
            if (now - screens[i].Due < late || !rooms.View.Sees(screens[i].Places)) continue;
            late = now - screens[i].Due;
            next = i;
        }
        if (next < 0) return;
        Screen screen = screens[next];
        screen.Due = now + screen.Seconds;
        if (screen.Battery || rooms.Plant.Live) screen.Draw(ClauseNineRooms.Hour);
        else board.Clear(PixelBoard.Rgb(0x020304));
        sheet.SetPixelData(board.Dots, 0);
        sheet.Apply(true);
        Graphics.CopyTexture(sheet, 0, shown, next);
    }

    // What the radar sees: the buoys and wrecks of the roads, and everything that flies or floats.
    private List<(float East, float North, Blip Kind)> About()
    {
        contacts.Clear();
        foreach (var thing in ClauseNineLayout.Roads) contacts.Add((thing.East, thing.North, thing.Ship ? Blip.Ship : Blip.Buoy));
        Vector3 here = rooms.transform.position;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (unit == null || unit.disabled || unit == rooms.Ship) continue;
            bool plane = unit is Aircraft;
            if (!plane && !(unit is Ship)) continue;
            Vector3 off = unit.transform.position - here;
            if (!plane || off.y > 30f) contacts.Add((off.x, off.z, plane ? Blip.Plane : Blip.Ship));
        }
        return contacts;
    }

    // Sky, wind in metres a second, where from in degrees, gusts, and the height of the glass in hectopascals.
    internal static (string Sky, float Wind, float From, float Gusts, float Glass) Weather()
    {
        WeatherManager weather = WeatherManager.Live;
        bool ours = weather != null && weather.IsEnabled;
        LevelInfo level = LevelInfo.i;
        Vector3 wind = ours ? weather.CurrentWindVelocity : level != null ? level.GetWind() : Vector3.zero;
        wind.y = 0f;
        float speed = wind.magnitude, from = speed > .1f ? Mathf.Repeat(Mathf.Atan2(-wind.x, -wind.z) * Mathf.Rad2Deg, 360f) : 0f;
        float rough = ours ? weather.CurrentTurbulence : .2f, bad = ours ? weather.CurrentConditions : .15f;
        return (ours ? weather.CurrentRegime.Name : null, speed, from, speed * (1.15f + rough), 1024f - 34f * bad);
    }
}
