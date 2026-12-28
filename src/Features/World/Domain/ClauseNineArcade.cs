using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

// BOSCALI ACE, the machine in the corner of the ship's bar: a Cricket, masts to fly between, and one button, the throttle.
internal sealed class ClauseNineArcade
{
    private const float Gravity = 260f, Kick = 92f, PlaneX = 70f, Apart = 104f, MastWidth = 14f, Sea = 158f, HalfPlane = 5f;
    private static readonly (string Name, int Score)[] House = { ("WIDOW", 41), ("DEACON", 33), ("PICKLE", 12), ("SPEEDBUMP", 9), ("LEDGER", 2) };
    private static readonly uint SkyTop = PixelBoard.Rgb(0x203A6B), SkyLow = PixelBoard.Rgb(0xE88A4C), Water = PixelBoard.Rgb(0x14506A), Foam = PixelBoard.Rgb(0x6FB6C4),
        Steel = PixelBoard.Rgb(0x2B2F36), Edge = PixelBoard.Rgb(0x707884), White = PixelBoard.Rgb(0xFFFFFF), Gold = PixelBoard.Rgb(0xFFD23C), Red = PixelBoard.Rgb(0xFF5A3C),
        Green = PixelBoard.Rgb(0x5E8A46), Dark = PixelBoard.Rgb(0x0A0E18);

    private sealed class Gate
    {
        internal float X, Gap, Half;
        internal bool Passed;
    }

    private readonly Random dice;
    private readonly List<Gate> gates = new List<Gate>();
    private float y, vy, clock, over;

    internal ClauseNineArcade(Random dice) => this.dice = dice;

    internal bool Playing { get; private set; }
    internal int Score { get; private set; }
    internal int Best { get; private set; }

    // The button: throttle in flight, else a new game.
    internal void Press()
    {
        if (Playing)
        {
            vy = -Kick;
            return;
        }
        if (over > 0f) return;      // the last press of a lost game does not start the next
        Playing = true;
        Score = 0;
        y = 80f;
        vy = -Kick * .6f;
        gates.Clear();
        for (int i = 0; i < 4; i++) gates.Add(Next(PixelBoard.Width + i * Apart));
    }

    // True at the moment she hits something.
    internal bool Step(float dt)
    {
        clock += dt;
        over -= dt;
        if (!Playing) return false;
        vy += Gravity * dt;
        y += vy * dt;
        float speed = 74f + Score * 1.4f;
        bool hit = y < 14f || y > Sea - 4f;
        foreach (Gate gate in gates)
        {
            gate.X -= speed * dt;
            if (MathF.Abs(gate.X - PlaneX) < MastWidth * .5f + 9f && MathF.Abs(y - gate.Gap) > gate.Half - HalfPlane) hit = true;
            if (gate.Passed || gate.X > PlaneX) continue;
            gate.Passed = true;
            Score++;
        }
        if (gates[0].X < -MastWidth)
        {
            gates.RemoveAt(0);
            gates.Add(Next(gates[gates.Count - 1].X + Apart));
        }
        if (!hit) return false;
        Playing = false;
        over = .8f;
        Best = Math.Max(Best, Score);
        return true;
    }

    private Gate Next(float x) => new Gate { X = x, Gap = 46f + 74f * (float)dice.NextDouble(), Half = MathF.Max(19f, 30f - Score * .35f) };

    // For a test, and for the picture that shows when nobody plays: where the button should be pressed.
    internal bool Wants()
    {
        foreach (Gate gate in gates)
            if (gate.X > PlaneX - MastWidth) return y > gate.Gap + 6f && vy > -10f;
        return y > 90f;
    }

    internal void Paint(PixelBoard b)
    {
        b.Fade(0, Sea, SkyTop, SkyLow);
        b.Disc(236, 128, 22, Gold);
        b.Box(0, Sea, PixelBoard.Width, PixelBoard.Height - Sea, Water);
        for (int i = 0; i < 26; i++)
        {
            float x = (i * 47 + 400 - clock * (18 + i % 3 * 22)) % (PixelBoard.Width + 20);
            b.Box(x < 0 ? x + PixelBoard.Width + 20 : x, Sea + 3 + i * 7 % 18, 6 + i % 4 * 3, 1, Foam);
        }
        if (!Playing)
        {
            b.Box(58, 26, 204, 118, Dark);
            b.Frame(60, 28, 200, 114, Gold);
            b.Middle(36, "BOSCALI ACE", Gold, 2);
            for (int i = 0; i < House.Length; i++)
            {
                b.Text(96, 60 + 11 * i, House[i].Name, White);
                b.Right(226, 60 + 11 * i, House[i].Score.ToString(), White);
            }
            b.Text(96, 116, "YOU", Red);
            b.Right(226, 116, Best.ToString(), Red);
            if (clock % 1f < .6f) b.Middle(129, "PRESS THE BUTTON", White);
            return;
        }
        foreach (Gate gate in gates)
        {
            float top = gate.Gap - gate.Half, low = gate.Gap + gate.Half, x = gate.X - MastWidth * .5f;
            b.Box(x, 0, MastWidth, top, Steel);
            b.Box(x, 0, 2, top, Edge);
            b.Box(x - 3, top - 5, MastWidth + 6, 5, Red);
            b.Box(x, low, MastWidth, Sea - low, Steel);
            b.Box(x, low, 2, Sea - low, Edge);
            b.Box(x - 3, low, MastWidth + 6, 5, Red);
        }
        float nose = MathF.Max(-6f, MathF.Min(6f, vy * .06f));
        b.Stroke(PlaneX - 12, y - nose * .5f, PlaneX + 10, y + nose * .5f, Green);
        b.Stroke(PlaneX - 12, y + 1 - nose * .5f, PlaneX + 10, y + 1 + nose * .5f, Green);
        b.Stroke(PlaneX - 10, y - 1, PlaneX + 7, y + 2, Green);
        b.Box(PlaneX - 3, y - 4, 8, 2, Foam);
        b.Box(PlaneX - 13, y - 7 - nose * .4f, 3, 7, Green);
        b.Box(PlaneX - 5, y + 2, 9, 2, Dark);
        float blade = clock * 40f % 2f < 1f ? 6f : 3f;
        b.Box(PlaneX + 11, y - blade + nose * .5f, 1, blade * 2f, White);
        b.Middle(6, Score.ToString(), White, 2);
    }
}
