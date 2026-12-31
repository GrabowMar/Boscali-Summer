using System;

namespace BoscaliSummer.Features.World.Domain;

// The machinery of a Comma and its interlocks. Every machine in a game runs its own from the same signals: only the host asks it when to fire.
internal sealed class CommaWorks
{
    internal readonly float[] At = new float[(int)CommaDrive.Count];

    // Signals, set before each step.
    internal bool Clear, Homing, Torpedo, Shoot, Braking; // Clear: off the ship's stern; Homing: about to be hooked on
    internal float Knots, Helm;                           // Helm: -1 to 1, positive turns her to port, as in the game

    internal float this[CommaDrive drive] => At[(int)drive];
    internal bool TorpedoReady => Clear && Torpedo && this[CommaDrive.Caps] >= 1f;
    internal bool GunReady => this[CommaDrive.Gun] >= 1f;

    internal void Step(float dt)
    {
        Move(CommaDrive.Mast, Clear ? 1f : 0f, dt);
        Move(CommaDrive.Tubes, (Clear && Torpedo) || this[CommaDrive.Caps] > 0f ? 1f : 0f, dt);
        Move(CommaDrive.Caps, Clear && Torpedo && this[CommaDrive.Tubes] >= 1f ? 1f : 0f, dt);
        Move(CommaDrive.Gun, Clear && Shoot ? 1f : 0f, dt);
        Move(CommaDrive.Tabs, Knots > 15f ? 1f : 0f, dt);
        Move(CommaDrive.Reverse, Braking ? 1f : 0f, dt);
        Move(CommaDrive.Hook, Homing ? 1f : 0f, dt);
        // A bucket that is down would catch on the transom if its nozzle were hard over.
        float free = 1f - 0.7f * this[CommaDrive.Reverse];
        Move(CommaDrive.Steer, Math.Max(-free, Math.Min(free, Helm)), dt);
        if (this[CommaDrive.Mast] >= 1f) At[(int)CommaDrive.Radar] = (this[CommaDrive.Radar] + dt / CommaLayout.Seconds[(int)CommaDrive.Radar]) % 1f;
        else At[(int)CommaDrive.Radar] = 0f; // the bar lies along the mast's cradle
    }

    private void Move(CommaDrive drive, float want, float dt)
    {
        float step = dt / CommaLayout.Seconds[(int)drive], gap = want - this[drive];
        At[(int)drive] = Math.Abs(gap) <= step ? want : this[drive] + Math.Sign(gap) * step;
    }
}

// Where a Comma goes, on the host. Points are metres on the map, x east and z north; angles in degrees clockwise.
internal static class CommaHelm
{
    internal enum Errand { Free, Attack, Home }

    // With no ship to go home to she fights on as any boat does.
    internal static Errand Next(int torpedoes, bool enemy, bool home) =>
        torpedoes > 0 && enemy ? Errand.Attack : home ? Errand.Home : Errand.Free;

    // The three boats of a ship come at the enemy from bearings 55 degrees apart: slip 0 to 2, seen from the enemy, around the way she came.
    internal static (float X, float Z) FiringPoint(float enemyX, float enemyZ, float fromX, float fromZ, int slip)
    {
        double away = Math.Atan2(fromX - enemyX, fromZ - enemyZ) + (slip - 1) * 55.0 * Math.PI / 180.0;
        // The game's helmsman brakes two kilometres before a place, and the enemy sails on: this one she never reaches, having fired on the way.
        const float range = 0.5f * CommaLayout.FiringRange;
        return (enemyX + (float)Math.Sin(away) * range, enemyZ + (float)Math.Cos(away) * range);
    }

    // The last stretch, up to the slip. x and z: where she is from the berth, in its own axes, z forward, the way she must come in; off: her
    // heading less the berth's. Gives throttle and rudder as the game takes them. lined: on the line to the berth, kept between calls; off it
    // she first goes back to its start, wide of the ship.
    internal static (float Throttle, float Rudder) Dock(float x, float z, float off, float speed, ref bool lined)
    {
        float room = 1.5f - z * 0.35f;
        lined = lined ? z < -2f && Math.Abs(x) < room : z < -75f && Math.Abs(x) < room;
        float aimX = -x, aimZ = lined ? Math.Max(10f, Math.Abs(x) * 2.5f) : -110f - z;
        if (!lined && z > -20f) { aimX += x < 0f ? -45f : 45f; aimZ = -40f - z; }
        double way = Math.Atan2(aimX, aimZ) * 180.0 / Math.PI;
        float turn = Wrap((float)way - off);
        float want = lined ? Math.Max(1.2f, Math.Min(9f, -z * 0.12f)) : Math.Max(7f, Math.Min(18f, (float)Math.Sqrt(x * x + (110f + z) * (110f + z)) * 0.05f));
        if (Math.Abs(turn) > 40f) want = Math.Min(want, lined || Math.Abs(z) < 200f ? 3.5f : 9f);
        return (Clamp((want - speed) * 0.7f), Clamp(-turn * 0.05f));
    }

    internal static bool Docked(float x, float z, float off, float speed) =>
        z > -3f && z < 6f && Math.Abs(x) < 2f && Math.Abs(Wrap(off)) < 20f && Math.Abs(speed) < 3f;

    private static float Clamp(float v) => Math.Max(-1f, Math.Min(1f, v));
    private static float Wrap(float a) => a - 360f * (float)Math.Floor((a + 180f) / 360f);
}
