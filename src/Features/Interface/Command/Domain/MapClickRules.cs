namespace BoscaliSummer.Features.Command.Domain
{
    internal enum MapBoxSide { All, Hostile, Friendly }

    internal enum MapBoxMode { None, Add, Drop }

    internal enum MapRightClick { Tool, Wing, Native, Card }

    internal static class MapClickRules
    {
        public static MapBoxMode BoxMode(bool ctrl, bool shift, bool dragBoxes) =>
            ctrl ? MapBoxMode.Drop : shift != dragBoxes ? MapBoxMode.Add : MapBoxMode.None;

        public static MapRightClick RightClick(bool toolArmed, bool wingTakes, bool nativeCommand) =>
            toolArmed ? MapRightClick.Tool : wingTakes ? MapRightClick.Wing : nativeCommand ? MapRightClick.Native : MapRightClick.Card;

        public static bool BoxTakes(MapBoxSide side, bool hasFaction, bool own) =>
            side == MapBoxSide.All || (hasFaction && own == (side == MapBoxSide.Friendly));
    }
}
