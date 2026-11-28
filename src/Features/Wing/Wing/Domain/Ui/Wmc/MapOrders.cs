using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Tasks;
namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal enum MapMode : byte { Off, Move, Route, Orbit, Hold, Attack, Cargo, Land, Cap, Sweep }

    internal enum MapPointer : byte { Empty, Enemy, Other }

    internal enum MapClick : byte { None, Move, AddPoint, Orbit, Hold, Attack, AddTarget, Cargo, NeedEnemy, Land, Cap, Sweep }

    internal static class MapOrders
    {
        public static string Label(MapMode m) => m == MapMode.Off ? "OFF" : m.ToString().ToUpperInvariant();

        public static bool Consumes(bool armed, bool selection, bool otherOwner) => !otherOwner && (armed || selection);

        public static bool IsArea(MapMode mode) => mode == MapMode.Cap || mode == MapMode.Sweep;

        public static float DragRadius(float pressX, float pressZ, float releaseX, float releaseZ)
        {
            float dx = releaseX - pressX, dz = releaseZ - pressZ;
            return AreaGuard.Clamp((float)System.Math.Sqrt(dx * dx + dz * dz));
        }

        public static MapClick Resolve(MapMode mode, bool selection, MapPointer pointer, bool shift)
        {
            switch (mode)
            {
                case MapMode.Off: return selection ? MapClick.Move : MapClick.None;
                case MapMode.Move: return MapClick.Move;
                case MapMode.Route: return MapClick.AddPoint;
                case MapMode.Orbit: return MapClick.Orbit;
                case MapMode.Hold: return MapClick.Hold;
                case MapMode.Cargo: return MapClick.Cargo;
                case MapMode.Land: return MapClick.Land;
                case MapMode.Cap: return MapClick.Cap;
                case MapMode.Sweep: return MapClick.Sweep;
                case MapMode.Attack:
                    return pointer != MapPointer.Enemy ? MapClick.NeedEnemy : shift ? MapClick.AddTarget : MapClick.Attack;
                default: return MapClick.None;
            }
        }

        public static string Prompt(MapMode mode, string scope)
        {
            switch (mode)
            {
                case MapMode.Off: return null;
                case MapMode.Attack: return "ATTACK · " + scope + " · RIGHT-CLICK AN ENEMY (SHIFT ADDS)";
                case MapMode.Route: return "ROUTE · " + scope + " · RIGHT-CLICK TO ADD POINTS, THEN SEND";
                default: return Label(mode) + " · " + scope + " · RIGHT-CLICK THE MAP";
            }
        }
    }
}
