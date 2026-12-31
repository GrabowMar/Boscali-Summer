using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

// What the crew of Clause Nine does when nothing flies, as rules only: the ship's bell, darts, the hoop, table tennis for one, football
// on rods, the fishing line, the grill.
internal static class ClauseNineGames
{
    // The ship's bell: one stroke for every half hour of a watch of four, eight at its end.
    internal static int Bells(float hour)
    {
        int halves = (int)MathF.Floor(hour * 2f) % 8;
        return halves == 0 ? 8 : halves;
    }

    // ---- darts: 301, three darts a turn, no double needed to finish -----------------------------------------------------------

    private static readonly int[] Round = { 20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5 };

    // Where a dart counts, in metres right of and above the middle of a board of the usual size.
    internal static (int Points, string Name) Dart(float x, float y)
    {
        float r = MathF.Sqrt(x * x + y * y);
        if (r > .170f) return (0, r > .225f ? "THE WALL" : "OUTSIDE THE WIRE");
        if (r < .0064f) return (50, "BULL'S EYE");
        if (r < .0159f) return (25, "OUTER BULL");
        float turn = MathF.Atan2(x, y) / (2f * MathF.PI) * 20f + .5f;
        int points = Round[((int)MathF.Floor(turn) % 20 + 20) % 20];
        if (r > .099f && r < .107f) return (points * 3, "TREBLE " + points);
        return r > .162f ? (points * 2, "DOUBLE " + points) : (points, points.ToString());
    }

    internal sealed class Darts
    {
        internal const int Start = 301;
        internal int Left { get; private set; } = Start;
        internal int Thrown { get; private set; }       // all of this game
        internal string Last { get; private set; }
        private int turnStart = Start;

        // True when that dart ends the game.
        internal bool Throw(float x, float y)
        {
            if (Left == 0) (Left, turnStart, Thrown) = (Start, Start, 0);
            if (Thrown % 3 == 0) turnStart = Left;
            var (points, name) = Dart(x, y);
            Thrown++;
            Last = name;
            if (points > Left)      // bust: the turn does not count
            {
                Left = turnStart;
                Last = name + ", BUST";
                Thrown += (3 - Thrown % 3) % 3;
            }
            else Left -= points;
            return Left == 0;
        }
    }

    // ---- the hoop: a ball seen from the middle of its ring, x to the side, y up, z away from the board --------------------------

    internal sealed class Ball
    {
        internal const float Radius = .12f, Ring = .225f;
        private const float Gravity = 9.81f, BoardZ = -.38f, BoardSide = .8f, BoardLow = -.15f, BoardHigh = .8f, Floor = -3.05f, Wire = .011f;

        internal float X, Y, Z, Vx, Vy, Vz;
        internal bool In { get; private set; }
        internal bool Knocked { get; private set; }     // on the ring, the board or the deck since last asked
        internal bool Resting { get; private set; }

        internal bool TakeKnock()
        {
            bool was = Knocked;
            Knocked = false;
            return was;
        }

        internal void Step(float dt)
        {
            for (int n = Math.Max(1, (int)MathF.Ceiling(dt / .005f)), i = 0; i < n && !Resting; i++) Move(dt / n);
        }

        private void Move(float dt)
        {
            float before = Y, front = Z - Radius;
            Vy -= Gravity * dt;
            X += Vx * dt;
            Y += Vy * dt;
            Z += Vz * dt;
            if (front >= BoardZ && Z - Radius < BoardZ && Math.Abs(X) < BoardSide && Y > BoardLow && Y < BoardHigh)
            {
                Z = 2f * (BoardZ + Radius) - Z;
                Vz = -Vz * .65f;
                Knocked = true;
            }
            float side = MathF.Sqrt(X * X + Z * Z);
            if (side > 1e-4f)
            {
                // the nearest place on the ring
                float rx = X / side * Ring, rz = Z / side * Ring, dx = X - rx, dz = Z - rz, away = MathF.Sqrt(dx * dx + Y * Y + dz * dz), touch = Radius + Wire;
                if (away < touch && away > 1e-4f)
                {
                    float nx = dx / away, ny = Y / away, nz = dz / away, into = Vx * nx + Vy * ny + Vz * nz;
                    (X, Y, Z) = (rx + nx * touch, ny * touch, rz + nz * touch);
                    if (into < 0f)
                    {
                        (Vx, Vy, Vz) = (Vx - 1.55f * into * nx, Vy - 1.55f * into * ny, Vz - 1.55f * into * nz);
                        Knocked |= into < -.4f;
                    }
                }
            }
            if (before >= 0f && Y < 0f && side < Ring - Radius * .5f)
            {
                In = true;
                Vx *= .3f;      // the net takes it
                Vz *= .3f;
            }
            if (Y - Radius < Floor)
            {
                Y = Floor + Radius;
                Knocked |= Vy < -.6f;
                Vy = Vy < -.6f ? -Vy * .68f : 0f;
                Vx *= .8f;
                Vz *= .8f;
                Resting = Vy == 0f && Vx * Vx + Vz * Vz < .04f;
            }
        }
    }

    // ---- table tennis for one: keep the ball in the air. It leaves the bat, and has to be met as it comes down --------------------

    internal sealed class Rally
    {
        internal const float Window = .13f, Highest = .62f;     // seconds either side of the meeting that count; metres over the bat
        private const float First = 1.15f, Fastest = .52f, Quicker = .96f;
        private float flight = First, since;

        internal bool On { get; private set; }
        internal int Count { get; private set; }
        internal int Best { get; private set; }
        // How high the ball is over the bat now, in metres.
        internal float Height => On ? MathF.Max(-.2f, 4f * Highest * (flight / First) * (since / flight) * (1f - since / flight)) : 0f;

        // A stroke: the first one starts it, a wrong one ends it. True when the ball was met.
        internal bool Strike()
        {
            if (!On)
            {
                (On, Count, flight, since) = (true, 0, First, 0f);
                return true;
            }
            if (MathF.Abs(since - flight) > Window)
            {
                On = false;
                return false;
            }
            Best = Math.Max(Best, ++Count);
            flight = MathF.Max(Fastest, flight * Quicker);
            since = 0f;
            return true;
        }

        // True at the moment the ball is lost.
        internal bool Step(float dt)
        {
            if (!On || (since += dt) < flight + Window) return false;
            On = false;
            return true;
        }
    }

    // ---- football on rods, both sides played by the same hands -------------------------------------------------------------------------

    internal sealed class Table
    {
        internal const int Full = 10;
        private static readonly string[] Missed = { "THE KEEPER HAS IT.", "OFF THE BAR.", "INTO SOMEBODY'S BEER.", "OFF THE SHIP'S BELL. HOW." };
        private readonly Random dice;

        internal Table(Random dice) => this.dice = dice;

        internal int Red { get; private set; }
        internal int Blue { get; private set; }
        internal bool RedShoots { get; private set; } = true;

        // One shot; what is said about it, with the score below.
        internal string Shoot()
        {
            if (Red == Full || Blue == Full) Red = Blue = 0;
            bool goal = dice.NextDouble() < .45;
            if (goal && RedShoots) Red++;
            else if (goal) Blue++;
            string said = !goal ? Missed[dice.Next(Missed.Length)]
                : Red == Full ? "RED WINS. SO DO YOU." : Blue == Full ? "BLUE WINS. SO DO YOU." : "GOAL FOR " + (RedShoots ? "RED." : "BLUE.");
            RedShoots = !RedShoots;
            return said + "\nRed " + Red + ", Blue " + Blue;
        }
    }

    // ---- the grill on the boat deck: each side its time, and off before it is coal --------------------------------------------------------

    internal sealed class Grill
    {
        internal const float SideSeconds = 9f, CoalSeconds = 26f;
        private float side;

        internal bool Lit { get; private set; }
        internal bool Fish { get; private set; }
        internal int Sides { get; private set; } = -1;      // done; -1 with nothing on it
        internal bool Coal => side > CoalSeconds;
        internal bool Hissing => Lit && Sides >= 0;

        internal void Step(float dt)
        {
            if (Hissing) side += dt;
        }

        internal string Next(int fish) => !Lit ? "LIGHT THE GRILL" : Sides < 0 ? (fish > 0 ? "PUT YOUR FISH ON" : "PUT A SAUSAGE ON")
            : Coal ? "TAKE THE COAL OFF" : side < SideSeconds ? "WAIT FOR IT" : Sides == 0 ? "TURN IT" : "TAKE IT OFF";

        // Does what Next says; what is said about it, or null.
        internal string Work(ref int fish)
        {
            if (!Lit) Lit = true;
            else if (Sides < 0)
            {
                Fish = fish > 0;
                if (Fish) fish--;
                (Sides, side) = (0, 0f);
            }
            else if (Coal) return Off("THE GRILL\nThat was food once. The gulls will not take it either.");
            else if (side < SideSeconds) return "THE GRILL\nNot yet. It knows when you are looking.";
            else if (Sides == 0) (Sides, side) = (1, 0f);
            else return Off(Fish ? "THE GRILL\nFish, salt, and the end of a long day.\nWIDOW holds out a plate without a word."
                : "THE GRILL\nOne sausage, perfect, seven kilometres from the next one.");
            return null;
        }

        private string Off(string said)
        {
            Sides = -1;
            return said;
        }
    }

    // ---- the fishing line -------------------------------------------------------------------------------------------------------

    internal sealed class Line
    {
        internal const float BiteSeconds = 1.6f;
        private static readonly (string Name, int Weight, bool Food)[] Sea =
        {
            ("A MACKEREL", 30, true), ("A SEA BREAM", 20, true), ("TWO MACKEREL AT ONCE", 8, true), ("A SQUID, VERY ANGRY", 10, true), ("A GROUPER, FOUR KILOS", 6, true),
            ("A BOOT, SIZE 44", 8, false), ("A CALDER LINES LIFE JACKET", 6, false), ("SOMEBODY ELSE'S HOOK", 6, false), ("A TIN OF PEACHES, STILL GOOD", 3, true), ("A HARD HAT WITH A CRAB IN IT", 3, false),
        };

        private readonly Random dice;
        private float left;

        internal Line(Random dice) => this.dice = dice;

        internal bool Out { get; private set; }
        internal bool Biting { get; private set; }

        internal void Cast()
        {
            Out = true;
            Biting = false;
            left = 5f + 16f * (float)dice.NextDouble();
        }

        // True at the moment something bites.
        internal bool Step(float dt)
        {
            if (!Out || (left -= dt) > 0f) return false;
            if (Biting)         // it has gone again, with the bait or without
            {
                Biting = false;
                left = 6f + 14f * (float)dice.NextDouble();
                return false;
            }
            Biting = true;
            left = BiteSeconds;
            return true;
        }

        // What comes up on the hook, null for nothing, and whether one would eat it.
        internal (string Name, bool Food) Haul()
        {
            bool caught = Biting;
            Out = Biting = false;
            if (!caught) return default;
            int sum = 0;
            foreach (var thing in Sea) sum += thing.Weight;
            int pick = dice.Next(sum), i = 0;
            while ((pick -= Sea[i].Weight) >= 0) i++;
            return (Sea[i].Name, Sea[i].Food);
        }
    }
}
