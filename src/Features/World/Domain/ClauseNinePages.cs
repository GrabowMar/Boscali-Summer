using System;
using System.Collections.Generic;
using System.Globalization;
using static BoscaliSummer.Features.World.Domain.PixelBoard;
using Motor = BoscaliSummer.Features.World.Domain.ClauseNinePlant.Motor;

namespace BoscaliSummer.Features.World.Domain;

// What the live screens aboard Clause Nine show, drawn from her machinery and from what is really about. Runtime/ClauseNineScreens
// asks for them and lays them over the painted ones.
internal static class ClauseNinePages
{
    private static readonly uint Back = Rgb(0x0A1014), Ink = Rgb(0xCFE3EA), Dim = Rgb(0x8FB0BA), Rule = Rgb(0x35505A), Blue = Rgb(0x58C8E8), Amber = Rgb(0xFFB02E), Red = Rgb(0xFF5A3C),
        Green = Rgb(0x7DFFB8), Scope = Rgb(0x04100C), Trace = Rgb(0x1D6B4C), Land = Rgb(0x3E8F62), Black = Rgb(0x000000), White = Rgb(0xFFFFFF), Deep = Rgb(0x1C4F9C), Bright = Rgb(0xFFE36B);
    private static readonly int[] Stations = { 38, 92, 98, 160, 214, 280 };

    private static string N(float value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    internal static string Clock(float hour) => ((int)hour % 24).ToString("00") + ":" + ((int)(hour * 60f) % 60).ToString("00");

    private static void Head(PixelBoard b, string title, float hour, uint back)
    {
        b.Clear(back);
        b.Box(0, 0, Width, 15, Mix(back, Blue, .16f));
        b.Text(6, 4, title, Ink);
        b.Right(Width - 6, 4, Clock(hour), Ink);
    }

    // ---- bridge and operations ----------------------------------------------------------------------------------------------------

    internal enum Blip { Buoy, Ship, Plane }

    // Contacts in metres east and north of her; sweep in degrees from the bow.
    internal static void Radar(PixelBoard b, float sweep, IReadOnlyList<(float East, float North, Blip Kind)> contacts)
    {
        const float x = 92, y = 92, r = 84, reach = 18520f;     // ten sea miles
        b.Clear(Scope);
        for (int k = 1; k <= 4; k++) b.Ring(x, y, r * k / 4f, Trace);
        b.Stroke(x, y - r, x, y + r, Mix(Scope, Trace, .5f));
        b.Stroke(x - r, y, x + r, y, Mix(Scope, Trace, .5f));
        for (int k = 60; k >= 0; k--)
        {
            float a = (sweep - k * .7f) * MathF.PI / 180f;
            b.Stroke(x, y, x + r * MathF.Sin(a), y - r * MathF.Cos(a), Mix(Trace, Scope, .25f + k / 80f));
        }
        void Mark(float east, float north, Action<float, float> draw)
        {
            float px = east / reach * r, py = -north / reach * r;
            if (px * px + py * py < (r - 2) * (r - 2)) draw(x + px, y + py);
        }
        var shore = ClauseNineLayout.Shore;
        for (int i = 1; i < shore.Length; i++)
            for (int k = 0; k < 12; k++)
            {
                float t = k / 12f, north = shore[i - 1].North + (shore[i].North - shore[i - 1].North) * t;
                Mark(shore[i - 1].Near + (shore[i].Near - shore[i - 1].Near) * t, north, (px, py) => b.Box(px - 2, py, 3, 1, Land));
                Mark(shore[i - 1].Far + (shore[i].Far - shore[i - 1].Far) * t, north, (px, py) => b.Dot((int)px, (int)py, Trace));
            }
        foreach (var c in contacts)
        {
            float behind = ((sweep - MathF.Atan2(c.East, c.North) * 180f / MathF.PI) % 360f + 360f) % 360f;
            uint glow = Mix(c.Kind == Blip.Plane ? Amber : Green, Trace, behind / 360f * .8f);
            Mark(c.East, c.North, (px, py) =>
            {
                if (c.Kind == Blip.Buoy) b.Dot((int)px, (int)py, glow);
                else b.Box(px - 1, py - 1, 3, 3, glow);
                if (c.Kind == Blip.Plane) b.Frame(px - 4, py - 4, 9, 9, glow);
            });
        }
        b.Box(x - 1, y - 2, 3, 5, White);
        int planes = 0, ships = 0;
        foreach (var c in contacts)
            if (c.Kind == Blip.Plane) planes++;
            else if (c.Kind == Blip.Ship) ships++;
        string[] text = { "RANGE 10", "HDG   000", "SPD   0.0", "SHIPS " + ships, "AIR   " + planes, "GAIN  62", "", "TRAILER", "SET 2", "ON LOAN" };
        for (int i = 0; i < text.Length; i++) b.Text(190, 12 + 16 * i, text[i], i < 6 ? Green : Trace, i < 6 ? 2 : 1);
    }

    // The plotter keeps its painted chart; only what changes is new.
    internal static void Plotter(PixelBoard b, ClauseNinePlant p, float hour)
    {
        b.Clear();
        b.Box(0, 0, Width, 14, Rgb(0x0A1822));
        b.Text(4, 4, "AT ANCHOR  DEPTH 41 M  CHAIN " + N(p.Chain / ClauseNinePlant.Shackle, "0.0") + " SHACKLES", Rgb(0xBFE6FF));
        b.Right(Width - 4, 4, Clock(hour), Rgb(0xBFE6FF));
    }

    internal static void Weather(PixelBoard b, float hour, string sky, float wind, float from, float gusts, float glass)
    {
        Head(b, "WEATHER", hour, Back);
        b.Ring(62, 92, 44, Rule);
        b.Ring(62, 92, 30, Rule);
        foreach (var (name, x, y) in new[] { ("N", 60, 52), ("S", 60, 126), ("W", 22, 89), ("E", 98, 89) }) b.Text(x, y, name, Dim);
        float a = from * MathF.PI / 180f, sx = MathF.Sin(a), sy = -MathF.Cos(a);
        for (int k = -1; k <= 1; k++) b.Stroke(62 + sx * 30 + k * sy, 92 + sy * 30 - k * sx, 62 - sx * 22, 92 - sy * 22, Blue);    // blows from its thick end
        b.Text(124, 30, N(wind * 1.944f, "0") + " KN", Ink, 4);
        b.Text(124, 66, "GUSTS " + N(gusts * 1.944f, "0") + "   FROM " + N(from, "000"), Dim);
        b.Text(124, 84, "GLASS " + N(glass, "0") + " HPA", Dim);
        b.Text(124, 102, Fit((sky ?? "NO READING").ToUpperInvariant(), 31), Amber);
        b.Frame(124, 118, 186, 50, Rule);
        for (int i = 1; i < 182; i++)       // the barograph's line, a day of it, ending at the glass now
        {
            float past = (182 - i) / 182f;
            b.Box(125 + i, 142 - (glass - 1013f) * .5f * (1f - past) + 6f * MathF.Sin(hour * .4f - past * 7f) * past, 1, 2, Blue);
        }
    }

    // Lines of what stands, flies or is missing; the crew's own board.
    internal static void Flights(PixelBoard b, float hour, IReadOnlyList<(string Name, string State, float Fuel)> planes, bool strip, bool lift)
    {
        Head(b, "FLIGHT DECK", hour, Back);
        b.Text(6, 22, "AIRCRAFT           STATE           FUEL", Dim);
        for (int i = 0; i < planes.Count && i < 7; i++)
        {
            float y = 35 + 15 * i;
            b.Text(6, y, Fit(planes[i].Name, 18), Ink);
            b.Text(120, y, planes[i].State, planes[i].State == "READY" ? Green : Amber);
            b.Gauge(216, y - 1, 96, 9, planes[i].Fuel, Blue, Rule);
        }
        b.Box(0, 148, Width, 1, Rule);
        b.Text(6, 154, "STRIP  " + (strip ? "TAKEN" : "CLEAR"), strip ? Red : Green);
        b.Text(120, 154, "LIFT  " + (lift ? "UP" : "DOWN"), lift ? Green : Amber);
        b.Text(6, 167, "161 M. THE HOUSE DOES NOT MOVE.", Dim);
    }

    // Four cameras with their painted pictures; the fourth has given up.
    internal static void Cameras(PixelBoard b, float hour, float time)
    {
        b.Clear();
        for (int i = 0; i < 4; i++)
        {
            int x = i % 2 * 160, y = i / 2 * 90;
            if (i == 3) Noise(b, x + 4, y + 4, 152, 82, (int)(time * 12f));
            b.Text(x + 10, y + 74, Clock(hour) + ":" + ((int)(time % 60f)).ToString("00"), White);
            if (time % 1.4f < .9f) b.Disc(x + 146, y + 14, 3, Red);
        }
        b.Box(196, 126, 88, 16, Black);
        b.Text(205, 131, "NO SIGNAL", White);
    }

    internal static void Radio(PixelBoard b, float hour, float time, bool traffic)
    {
        Head(b, "RADIO", hour, Back);
        var bands = new[] { ("GUARD", "121.500"), ("DECK", "128.350"), ("BOSCALI TOWER", "118.700"), ("SHIPS", "CH 16"), ("RAO'S YARD", "CH 72") };
        for (int i = 0; i < bands.Length; i++)
        {
            float y = 24 + 24 * i, talk = traffic ? MathF.Max(0f, MathF.Sin(time * (.31f + .07f * i) + i * 2f) - .35f) * (.5f + .5f * MathF.Abs(MathF.Sin(time * 9f + i))) : 0f;
            b.Text(6, y + 4, bands[i].Item1, Ink);
            b.Text(98, y + 4, bands[i].Item2, Amber);
            b.Gauge(160, y, 150, 16, talk * 1.5f, talk > .4f ? Amber : Green, Rule);
        }
        b.Text(6, 154, traffic ? "LISTENING" : "TRAFFIC MUTED", traffic ? Green : Red);
        b.Text(6, 167, "SAY LESS. SOMEBODY ELSE HAS A RADIO.", Dim);
    }

    // ---- the control room ------------------------------------------------------------------------------------------------------------

    internal static void Engine(PixelBoard b, ClauseNinePlant p, float hour)
    {
        Head(b, "MAIN ENGINE, ONE OF TWO", hour, Back);
        string state = p.Firing ? "RUNNING" : p.Cranking ? "STARTING" : p.Trip != null ? "TRIPPED" : p.Hindrance == null ? "READY" : "STOPPED";
        b.Text(6, 24, N(p.Speed, "0"), Ink, 4);
        b.Text(106, 45, "RPM", Dim);
        b.Text(180, 26, state, p.Firing || state == "READY" ? Green : p.Cranking ? Amber : p.Trip != null ? Red : Dim, 2);
        var rows = new[]
        {
            ("LUBE OIL", N(p.Oil, "0.0") + " BAR", p.Oil / 6f, p.Oil < 1.5f), ("WATER", N(p.Water, "0") + " C", p.Water / 120f, p.Water > ClauseNinePlant.WaterHot),
            ("START AIR", N(p.Air, "0") + " BAR", p.Air / 30f, p.Air < ClauseNinePlant.AirLeast), ("DAY TANK", N(p.DayTank * 100f, "0") + " %", p.DayTank, p.DayTank < .2f),
            ("SHAFT", N(p.ShaftSpeed, "0") + " RPM", p.ShaftSpeed / 60f, false), ("BILGE", N(p.Bilge * 100f, "0") + " %", p.Bilge, p.Bilge > .8f),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 64 + 18 * i;
            b.Text(6, y + 3, rows[i].Item1, Dim);
            b.Gauge(70, y, 172, 13, rows[i].Item3, rows[i].Item4 ? Red : Blue, Rule);
            b.Text(250, y + 3, rows[i].Item2, rows[i].Item4 ? Red : Ink);
        }
    }

    internal static void Mimic(PixelBoard b, ClauseNinePlant p, float hour)
    {
        Head(b, "PROPULSION", hour, Back);
        for (int i = 0; i < 8; i++)     // the cylinders, filled as hot as each runs
        {
            float x = 16 + 24 * i, hot = p.Exhaust(i) / 420f;
            b.Frame(x, 26, 18, 52, Rule);
            b.Box(x + 2, 76 - 48 * MathF.Min(hot, 1f), 14, 48 * MathF.Min(hot, 1f), Mix(Blue, Red, hot * 1.15f));
            b.Text(x + (p.Exhaust(i) > 99.5f ? 0 : 3), 82, N(p.Exhaust(i), "0"), Dim);
        }
        b.Box(212, 48, 16, 6, p.Speed > 1f ? Green : Rule);
        b.Frame(228, 34, 36, 34, p.ShaftSpeed > 1f ? Green : Rule);
        b.Text(234, 47, "GEAR", Dim);
        b.Box(264, 48, 50, 6, p.ShaftSpeed > 1f ? Green : Rule);
        b.Text(268, 58, N(p.ShaftSpeed, "0") + " RPM", Dim);
        b.Text(212, 72, N(p.Speed, "0") + " RPM", Ink);
        var lines = new[]
        {
            ("COOLING WATER", p.Runs(Motor.FreshWater), N(p.Water, "0") + " C"), ("SEA WATER", p.Runs(Motor.SeaWater), "28 C"), ("LUBE OIL", p.Oil > 1.5f, N(p.Oil, "0.0") + " BAR"),
            ("METHANOL", p.Runs(Motor.Methanol), N(p.DayTank * 100f, "0") + " %"), ("START AIR", p.AirOpen && p.Air > ClauseNinePlant.AirLeast, N(p.Air, "0") + " BAR"), ("TURNING GEAR OUT", !p.TurningGearIn, ""),
        };
        for (int i = 0; i < lines.Length; i++)
        {
            float y = 100 + 12 * i;
            uint c = lines[i].Item2 ? Green : Red;
            b.Text(16, y, lines[i].Item1, Ink);
            b.Box(124, y + 3, 110, 1, c);
            b.Disc(179, y + 3, 3, c);
            b.Right(306, y, lines[i].Item3, Dim);
        }
    }

    internal static void Power(PixelBoard b, ClauseNinePlant p, float hour)
    {
        Head(b, "POWER", hour, Back);
        for (int i = 0; i < 3; i++)
        {
            float x = 10 + 78 * i;
            ClauseNinePlant.Set set = p.Sets[i];
            uint c = set.Up ? Green : set.Speed > 0f ? Amber : Rule;
            b.Frame(x, 22, 70, 34, c);
            b.Text(x + 6, 27, "GEN " + (i + 1), Ink);
            b.Text(x + 6, 41, set.Up && p.Live ? N(p.Demand / p.Running, "0") + " KW" : set.Up ? "IDLE" : set.Speed > 0f ? "..." : "OFF", c);
            b.Box(x + 34, 56, 2, 12, c);
        }
        b.Text(252, 27, "BATTERY", Dim);
        b.Text(252, 41, p.Live ? "FULL" : "IN USE", p.Live ? Green : Amber);
        b.Box(10, 68, 300, 3, p.Live ? Green : Red);
        b.Text(10, 76, p.Live ? "LOAD " + N(p.Load * 100f, "0") + " %" : "BLACKOUT: " + p.Blackout, p.Live ? p.Load > .95f ? Red : Ink : Red);
        b.Gauge(100, 75, 210, 9, p.Load, p.Load > .95f ? Red : p.Load > .8f ? Amber : Blue, Rule);
        var users = new[] { ("SEA WATER", Motor.SeaWater), ("COOLING", Motor.FreshWater), ("PRIMING", Motor.Priming), ("METHANOL", Motor.Methanol), ("AIR", Motor.Compressor), ("BOILER", Motor.Boiler),
            ("WATER MAKER", Motor.Evaporator), ("PURIFIER", Motor.Purifier), ("BILGE", Motor.Bilge), ("SEWAGE", Motor.Sewage), ("FIRE PUMP", Motor.Fire), ("STEERING 1", Motor.SteeringOne), ("STEERING 2", Motor.SteeringTwo), ("ROTOR SAIL", Motor.Rotor) };
        for (int i = 0; i < users.Length; i++)
        {
            float x = 10 + 104 * (i / 5), y = 94 + 16 * (i % 5);
            bool on = p.Runs(users[i].Item2);
            b.Box(x, y, 8, 8, on ? Green : Rule);
            b.Text(x + 13, y + 1, users[i].Item1, on ? Ink : Dim);
        }
    }

    internal static void Tanks(PixelBoard b, ClauseNinePlant p, float hour)
    {
        Head(b, "TANKS", hour, Back);
        var tanks = new[] { ("FRESH", p.FreshTank, Blue), ("HOT", (p.HotWater - 18f) / 64f, Red), ("DAY", p.DayTank, Amber), ("MTH P", .62f, Amber), ("MTH S", .58f, Amber), ("JET", .83f, Amber), ("BILGE", p.Bilge, p.Bilge > .8f ? Red : Dim), ("SEWAGE", .37f, Dim) };
        for (int i = 0; i < tanks.Length; i++)
        {
            float x = 8 + 39 * i, full = 118 * MathF.Min(MathF.Max(tanks[i].Item2, 0f), 1f);
            b.Frame(x, 30, 32, 122, Rule);
            b.Box(x + 2, 150 - full, 28, full, tanks[i].Item3);
            b.Text(x + 16 - tanks[i].Item1.Length * 3, 156, tanks[i].Item1, Ink);
            b.Text(x + 4, 20, N(tanks[i].Item2 * 100f, "0") + "%", Dim);
        }
        b.Text(8, 169, "JET FUEL IS LEDGER'S. ASK FIRST.", Dim);
    }

    internal static void Steering(PixelBoard b, ClauseNinePlant p, float hour)
    {
        Head(b, "STEERING GEAR", hour, Back);
        const float x = 160, y = 48, r = 88;
        for (int d = -35; d <= 35; d += 5)
        {
            float a = d * MathF.PI / 180f, s = d % 10 == 0 ? 12f : 6f;
            b.Stroke(x + MathF.Sin(a) * r, y + MathF.Cos(a) * r, x + MathF.Sin(a) * (r + s), y + MathF.Cos(a) * (r + s), d == 0 ? Ink : d < 0 ? Red : Green);
        }
        void Needle(float degrees, uint c, int thick)
        {
            float a = degrees * MathF.PI / 180f;
            for (int k = -thick; k <= thick; k++) b.Stroke(x + k, y, x + k + MathF.Sin(a) * (r - 6), y + MathF.Cos(a) * (r - 6), c);
        }
        Needle(p.RudderOrder, Rule, 0);
        Needle(p.Rudder, Amber, 1);
        b.Disc(x, y, 6, Ink);
        b.Middle(24, MathF.Abs(p.Rudder) < .5f ? "MIDSHIPS" : N(MathF.Abs(p.Rudder), "0") + (p.Rudder > 0f ? " STARBOARD" : " PORT"), Ink, 1);
        b.Text(8, 156, "PUMP 1 " + (p.Runs(Motor.SteeringOne) ? "RUN" : "OFF"), p.Runs(Motor.SteeringOne) ? Green : Red);
        b.Text(8, 168, "PUMP 2 " + (p.Runs(Motor.SteeringTwo) ? "RUN" : "OFF"), p.Runs(Motor.SteeringTwo) ? Green : Dim);
        b.Right(Width - 8, 168, "ORDER " + N(p.RudderOrder, "0"), Dim);
    }

    // ---- shops and cabins --------------------------------------------------------------------------------------------------------------

    // The test stand: turns, heat and shaking of the engine in the cell, the newest at the right.
    internal static void TestStand(PixelBoard b, float hour, float[] turns, float[] heat, float[] shake, int newest)
    {
        Head(b, "TEST CELL", hour, Back);
        for (int k = 0; k < 3; k++)
        {
            float y = 22 + 52 * k;
            float[] line = k == 0 ? turns : k == 1 ? heat : shake;
            uint c = k == 0 ? Green : k == 1 ? Amber : Red;
            b.Frame(64, y, 250, 46, Rule);
            b.Text(6, y + 4, k == 0 ? "RPM" : k == 1 ? "EGT" : "VIB", c);
            b.Text(6, y + 18, k == 0 ? N(line[newest] * 2200f, "0") : k == 1 ? N(28f + line[newest] * 690f, "0") + " C" : N(line[newest] * 9f, "0.0"), Ink);
            for (int i = 0; i < line.Length; i++)
            {
                float v = line[(newest + 1 + i) % line.Length];
                b.Box(66 + 246f * i / line.Length, y + 43 - 40 * MathF.Min(v, 1f), 246f / line.Length + 1, 2, c);
            }
        }
    }

    internal static void Waterfall(PixelBoard b, float hour, float time)
    {
        Head(b, "7 042.5 KHZ  USB", hour, Back);
        int now = (int)(time * 4f);
        for (int row = 0; row < 130; row += 2)
            for (int x = 0; x < Width; x += 2)
            {
                int age = now - row / 2;
                float v = .16f * Hash(x, age);
                foreach (int station in Stations)
                {
                    float off = MathF.Abs(x - station - 2f * MathF.Sin(age * .06f + station));
                    if (off < 5f) v += (1f - off / 5f) * (.35f + .5f * Hash(station, age / 2)) * (station == 160 ? 1f : .7f + .3f * MathF.Sin(age * .042f + station));
                }
                b.Box(x, 16 + row, 2, 2, v < .5f ? Mix(Black, Deep, v * 2f) : Mix(Deep, Bright, v * 2f - 1f));
            }
        b.Box(160, 16, 1, 130, Red);
        b.Text(6, 152, "THE WOMAN WHO READS NUMBERS. EVERY NIGHT.", Ink);
        b.Text(6, 166, "TOWER 2 BY LEFT, WATCH THE ACCENT", Dim);
    }

    // ---- film night ----------------------------------------------------------------------------------------------------------------------

    internal const float FilmSeconds = 74f;

    internal static void Film(PixelBoard b, float t)
    {
        uint dusk = Rgb(0xE0713C), night = Rgb(0x10162C), sea = Rgb(0x1A3348), shade = Rgb(0x090B12), sun = Rgb(0xFFD98A);
        string line = null;
        if (t < 5f)         // the leader counts down
        {
            b.Clear(Rgb(0x8C8A80));
            float a = t % 1f * 2f * MathF.PI;
            b.Ring(160, 86, 62, shade);
            b.Ring(160, 86, 54, shade);
            b.Stroke(160, 86, 160 + 90 * MathF.Sin(a), 86 - 90 * MathF.Cos(a), shade);
            b.Middle(68, (5 - (int)t).ToString(), shade, 5);
        }
        else if (t < 12f)
        {
            b.Fade(0, Height, night, shade);
            b.Middle(62, "THE EASY PART", sun, 3);
            b.Middle(104, "A PICTURE BY NOBODY YOU KNOW", Dim);
        }
        else if (t < 24f)   // two on a pier
        {
            b.Fade(0, 110, Rgb(0x3B2B52), dusk);
            b.Disc(214, 104, 20, sun);
            b.Fade(110, 70, Rgb(0x8A4A3C), sea);
            for (int i = 0; i < 14; i++) b.Box(190 + (i * 13 + (int)(t * 6f)) % 48, 113 + i * 4, 10 + i, 1, sun);
            b.Box(0, 132, 150, 5, shade);
            for (int i = 0; i < 6; i++) b.Box(12 + 26 * i, 137, 3, 40, shade);
            Person(b, 96, 132, shade);
            Person(b, 118, 132, shade);
            line = t < 18f ? "YOU SAID YOU WOULD BE BACK BY SEVEN." : "IT IS SEVEN SOMEWHERE.";
        }
        else if (t < 36f)   // over the clouds
        {
            b.Fade(0, Height, Rgb(0x2B4C86), Rgb(0xBFD3E6));
            for (int i = 0; i < 16; i++)
            {
                float x = (i * 61 + 800 - t * (16 + i % 4 * 14)) % 400 - 40, y = 96 + i * 37 % 60;
                b.Disc(x, y, 13 + i % 5 * 3, White);
                b.Disc(x + 18, y + 4, 10 + i % 3 * 3, Rgb(0xE3EBF2));
            }
            Plane(b, 150 + 20 * MathF.Sin(t * .4f), 66 + 5 * MathF.Sin(t * .9f), 0f, shade, t);
            line = t < 30f ? "TOWER, I HAVE ONE ENGINE AND NO PLAN." : "COPY. SAME HERE.";
        }
        else if (t < 48f)   // the storm
        {
            bool flash = Hash((int)(t * 7f), 3) > .9f;
            b.Fade(0, Height, flash ? Rgb(0x9AA6C4) : night, flash ? Rgb(0x5B6684) : shade);
            if (flash)
                for (int k = 0, x = 70 + (int)(140 * Hash((int)(t * 7f), 9)); k < 9; k++)
                {
                    int to = x + (int)(26 * Hash(k, (int)(t * 7f))) - 13;
                    b.Stroke(x, k * 11, to, k * 11 + 11, White);
                    x = to;
                }
            Plane(b, 150, 92 + 8 * MathF.Sin(t * 2.3f), 5f * MathF.Sin(t * 1.7f), flash ? shade : Rgb(0x4A5470), t);
            for (int i = 0; i < 90; i++)
            {
                float x = (i * 53 + t * 190f) % 340, y = (i * 97 + t * 430f) % 190;
                b.Stroke(x, y, x + 3, y + 9, Rgb(0x55648A));
            }
            line = t < 42f ? "TAKING OFF IS THE EASY PART." : "WHAT IS THE HARD PART?";
        }
        else if (t < 58f)   // the lights of a deck
        {
            b.Fade(0, 108, shade, night);
            b.Box(0, 108, Width, 72, Rgb(0x070A14));
            for (int i = 0; i < 9; i++)
            {
                float far = i / 9f, half = 90f * (1f - far) + 5f, y = 172 - 60f * MathF.Sqrt(far);
                b.Disc(160 - half, y, 2.2f - 1.6f * far, sun);
                b.Disc(160 + half, y, 2.2f - 1.6f * far, sun);
            }
            Plane(b, 160, 34 + (t - 48f) * 6.4f, 0f, Rgb(0x59627A), t);
            line = t < 53f ? "COMING HOME." : null;
        }
        else if (t < 68f)
        {
            b.Fade(0, 118, Rgb(0x57304A), dusk);
            b.Disc(160, 112, 34, sun);
            b.Box(0, 118, Width, 62, shade);
            Person(b, 146, 124, shade);
            Person(b, 174, 124, shade);
            line = t < 63f ? "DID YOU BRING THE BREAD?" : "I BROUGHT THE AEROPLANE.";
        }
        else
        {
            b.Clear(shade);
            b.Middle(66, "THE END", sun, 3);
            b.Middle(108, "SHOWN ABOARD BY RONIN", Dim);
            b.Middle(120, "LOUDSPEAKERS BY HAMMER", Dim);
        }
        if (line != null) b.Middle(162, line, White);
        for (int i = 0; i < 5; i++) b.Box((int)(Width * Hash(i, (int)(t * 11f))), (int)(Height * Hash(i + 9, (int)(t * 11f))), 1, 2 + i, Rgb(0xD8D4C8));     // dust on the film
    }

    // Before anybody has started it.
    internal static void Screenless(PixelBoard b, float hour)
    {
        b.Clear(Rgb(0x12141A));
        b.Middle(52, "FILM NIGHT", Amber, 3);
        b.Middle(92, "THE EASY PART", Ink, 2);
        b.Middle(122, "SUNDAY, AND WHENEVER SOMEBODY FEELS LIKE IT", Dim);
        b.Middle(164, Clock(hour), Rule);
    }

    private static void Person(PixelBoard b, float x, float foot, uint c)
    {
        b.Disc(x, foot - 34, 4, c);
        b.Box(x - 5, foot - 29, 11, 16, c);
        b.Box(x - 4, foot - 13, 4, 13, c);
        b.Box(x + 1, foot - 13, 4, 13, c);
    }

    private static void Plane(PixelBoard b, float x, float y, float tilt, uint c, float t)
    {
        for (int k = -2; k <= 2; k++) b.Stroke(x - 34 + MathF.Abs(k) * 3, y + k - tilt, x + 30 - MathF.Abs(k) * 4, y + k + tilt, c);
        b.Box(x - 8, y - 6, 22, 3, c);
        b.Box(x - 33, y - 12 - tilt, 6, 12, c);
        b.Box(x + 2, y - 9, 10, 4, c);
        float blade = MathF.Abs(MathF.Sin(t * 31f)) * 13f;
        b.Box(x + 31, y - blade + tilt, 1, blade * 2f, c);
    }

    // ---- small things ------------------------------------------------------------------------------------------------------------------------

    private static string Fit(string text, int letters) => text.Length <= letters ? text : text.Substring(0, letters);

    private static void Noise(PixelBoard b, int x, int y, int width, int height, int seed)
    {
        for (int row = 0; row < height; row++)
            for (int i = 0; i < width; i++) b.Dot(x + i, y + row, Mix(Black, White, .15f + .6f * Hash(i / 2 + seed * 31, row)));
    }

    private static float Hash(int a, int b)
    {
        uint h = (uint)(a * 374761393 + b * 668265263);
        h = (h ^ h >> 13) * 1274126177u;
        return ((h ^ h >> 16) & 0xFFFF) / 65535f;
    }
}
