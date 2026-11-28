using System.Collections.Generic;

namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal readonly struct IconPoly
    {
        public IconPoly(bool closed, bool filled, float[] points) { Closed = closed; Filled = filled; Points = points; }
        public bool Closed { get; }

        public bool Filled { get; }
        public float[] Points { get; }
    }

    internal static partial class MenuIcons
    {
        public const float Stroke = 2f;

        public static readonly Dictionary<string, IconPoly[]> Table = new Dictionary<string, IconPoly[]>(89)
        {
            ["weapons"] = new[]
            {
                new IconPoly(true, false, new[] { 18.01f, 5.99f, 17.3f, 10.23f, 10.59f, 16.95f, 10.59f, 19.78f, 9.17f, 21.19f, 2.81f, 14.83f, 4.22f, 13.41f, 7.05f, 13.41f, 13.77f, 6.7f }),
            },
            ["hud"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 6f, 21f, 6f, 21f, 14f, 17f, 18f, 7f, 18f, 3f, 14f }),
                new IconPoly(false, false, new[] { 6f, 12f, 10f, 12f }),
                new IconPoly(false, false, new[] { 14f, 12f, 18f, 12f }),
                new IconPoly(false, false, new[] { 12f, 8f, 12f, 10f }),
                new IconPoly(true, true, new[] { 11f, 11f, 13f, 11f, 13f, 13f, 11f, 13f }),
            },
            ["cockpit"] = new[]
            {
                new IconPoly(true, false, new[] { 4f, 18f, 4f, 11f, 8f, 6f, 16f, 6f, 20f, 11f, 20f, 18f }),
                new IconPoly(false, false, new[] { 4f, 13f, 20f, 13f }),
            },
            ["lights"] = new[]
            {
                new IconPoly(true, false, new[] { 9.5f, 3f, 14.5f, 3f, 18f, 6.5f, 18f, 11.5f, 14.5f, 15f, 9.5f, 15f, 6f, 11.5f, 6f, 6.5f }),
                new IconPoly(false, false, new[] { 9.5f, 18f, 14.5f, 18f }),
                new IconPoly(false, false, new[] { 10.5f, 21f, 13.5f, 21f }),
            },
            ["resize"] = new[]
            {
                new IconPoly(false, false, new[] { 4f, 10f, 4f, 4f, 10f, 4f }),
                new IconPoly(false, false, new[] { 20f, 14f, 20f, 20f, 14f, 20f }),
                new IconPoly(false, false, new[] { 5f, 5f, 19f, 19f }),
            },
            ["dark"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 3f, 12f, 7f }),
                new IconPoly(false, false, new[] { 12f, 17f, 12f, 21f }),
                new IconPoly(false, false, new[] { 3f, 12f, 7f, 12f }),
                new IconPoly(false, false, new[] { 17f, 12f, 21f, 12f }),
                new IconPoly(true, true, new[] { 10.5f, 10.5f, 13.5f, 10.5f, 13.5f, 13.5f, 10.5f, 13.5f }),
                new IconPoly(false, false, new[] { 5f, 19f, 19f, 5f }),
            },
            ["kneeboard"] = new[]
            {
                new IconPoly(true, false, new[] { 6f, 3f, 18f, 3f, 18f, 21f, 6f, 21f }),
                new IconPoly(false, false, new[] { 9f, 8f, 15f, 8f }),
                new IconPoly(false, false, new[] { 9f, 12f, 15f, 12f }),
                new IconPoly(false, false, new[] { 9f, 16f, 13f, 16f }),
            },
            ["flight"] = new[]
            {
                new IconPoly(true, false, new[] { 11f, 3f, 13f, 3f, 14f, 9f, 21f, 15f, 21f, 18f, 14f, 16f, 14f, 19f, 16f, 21f, 8f, 21f, 10f, 19f, 10f, 16f, 3f, 18f, 3f, 15f, 10f, 9f }),
            },
            ["wing"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 3f, 15.5f, 10f, 8.5f, 10f }),
                new IconPoly(true, false, new[] { 6f, 13f, 9.5f, 20f, 2.5f, 20f }),
                new IconPoly(true, false, new[] { 18f, 13f, 21.5f, 20f, 14.5f, 20f }),
            },
            ["comms"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 4f, 21f, 4f, 21f, 16f, 12f, 16f, 7f, 21f, 7f, 16f, 3f, 16f }),
                new IconPoly(false, false, new[] { 7f, 8.5f, 17f, 8.5f }),
                new IconPoly(false, false, new[] { 7f, 12f, 13f, 12f }),
            },
            ["radio"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 8f, 21f, 8f, 21f, 20f, 3f, 20f }),
                new IconPoly(false, false, new[] { 7f, 8f, 16f, 3f }),
                new IconPoly(true, true, new[] { 14f, 11f, 18f, 11f, 18f, 15f, 14f, 15f }),
                new IconPoly(false, false, new[] { 6f, 12f, 10f, 12f }),
                new IconPoly(false, false, new[] { 6f, 16f, 10f, 16f }),
            },
            ["support"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 11f, 3f, 7f, 7f, 3f, 17f, 3f, 21f, 7f, 21f, 11f }),
                new IconPoly(false, false, new[] { 9f, 3f, 9f, 11f }),
                new IconPoly(false, false, new[] { 15f, 3f, 15f, 11f }),
                new IconPoly(false, false, new[] { 5f, 11f, 10f, 17f }),
                new IconPoly(false, false, new[] { 19f, 11f, 14f, 17f }),
                new IconPoly(true, true, new[] { 9.5f, 17f, 14.5f, 17f, 14.5f, 21.5f, 9.5f, 21.5f }),
            },
            ["view"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 12f, 7.5f, 7.5f, 16.5f, 7.5f, 21f, 12f, 16.5f, 16.5f, 7.5f, 16.5f }),
                new IconPoly(true, true, new[] { 10f, 10f, 14f, 10f, 14f, 14f, 10f, 14f }),
            },
            ["defence"] = new[]
            {
                new IconPoly(true, false, new[] { 5f, 4f, 19f, 4f, 19f, 13f, 12f, 21f, 5f, 13f }),
            },
            ["targets"] = new[]
            {
                new IconPoly(true, false, new[] { 8f, 3f, 16f, 3f, 21f, 8f, 21f, 16f, 16f, 21f, 8f, 21f, 3f, 16f, 3f, 8f }),
                new IconPoly(false, false, new[] { 12f, 3f, 12f, 7f }),
                new IconPoly(false, false, new[] { 12f, 17f, 12f, 21f }),
                new IconPoly(false, false, new[] { 3f, 12f, 7f, 12f }),
                new IconPoly(false, false, new[] { 17f, 12f, 21f, 12f }),
                new IconPoly(true, true, new[] { 10.5f, 10.5f, 13.5f, 10.5f, 13.5f, 13.5f, 10.5f, 13.5f }),
            },
            ["aircraft"] = new[]
            {
                new IconPoly(true, false, new[] { 11f, 3f, 13f, 3f, 14f, 9f, 21f, 15f, 21f, 18f, 14f, 16f, 14f, 19f, 16f, 21f, 8f, 21f, 10f, 19f, 10f, 16f, 3f, 18f, 3f, 15f, 10f, 9f }),
            },
            ["gear"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 3f, 12f, 11f }),
                new IconPoly(false, false, new[] { 7f, 8f, 17f, 8f }),
                new IconPoly(true, false, new[] { 10f, 11f, 14f, 11f, 17f, 14f, 17f, 18f, 14f, 21f, 10f, 21f, 7f, 18f, 7f, 14f }),
                new IconPoly(true, true, new[] { 11f, 15f, 13f, 15f, 13f, 17f, 11f, 17f }),
            },
            ["flight-assist"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 18f, 3f, 12f, 7f, 6f, 17f, 6f, 21f, 12f, 21f, 18f }),
                new IconPoly(false, false, new[] { 12f, 17f, 15.5f, 10.5f }),
            },
            ["auto-hover"] = new[]
            {
                new IconPoly(false, false, new[] { 2f, 5f, 20f, 5f }),
                new IconPoly(false, false, new[] { 11f, 5f, 11f, 8f }),
                new IconPoly(true, false, new[] { 4f, 14f, 4f, 11f, 7f, 8f, 13f, 8f, 16f, 12f, 16f, 16f, 6f, 16f }),
                new IconPoly(false, false, new[] { 16f, 12f, 22f, 12f }),
                new IconPoly(false, false, new[] { 21f, 9f, 21f, 15f }),
                new IconPoly(false, false, new[] { 5f, 20f, 17f, 20f }),
                new IconPoly(false, false, new[] { 8f, 16f, 8f, 20f }),
                new IconPoly(false, false, new[] { 13f, 16f, 13f, 20f }),
            },
            ["autoland"] = new[]
            {
                new IconPoly(true, false, new[] { 8f, 21f, 10f, 10f, 14f, 10f, 16f, 21f }),
                new IconPoly(false, false, new[] { 12f, 2f, 12f, 7f }),
                new IconPoly(false, false, new[] { 9.5f, 4.5f, 12f, 7f, 14.5f, 4.5f }),
            },
            ["autoland-cancel"] = new[]
            {
                new IconPoly(true, false, new[] { 8f, 21f, 10f, 11f, 14f, 11f, 16f, 21f }),
                new IconPoly(false, false, new[] { 9f, 3f, 15f, 8f }),
                new IconPoly(false, false, new[] { 15f, 3f, 9f, 8f }),
            },
            ["engine"] = new[]
            {
                new IconPoly(true, false, new[] { 11f, 3.5f, 16f, 9f, 16f, 11.5f, 18.5f, 9f, 18.5f, 15f, 15f, 20.5f, 9f, 20.5f, 5.5f, 16f, 5.5f, 12f, 8f, 14f, 8f, 7.5f }),
            },
            ["eject"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 14f, 12f, 4f }),
                new IconPoly(false, false, new[] { 7f, 9f, 12f, 4f, 17f, 9f }),
                new IconPoly(false, false, new[] { 5f, 20f, 5f, 17f, 19f, 17f, 19f, 20f }),
            },
            ["warning"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 4.5f, 20.5f, 19.5f, 3.5f, 19.5f }),
                new IconPoly(false, false, new[] { 12f, 9.5f, 12f, 14f }),
                new IconPoly(true, true, new[] { 11f, 15.5f, 13f, 15.5f, 13f, 17.5f, 11f, 17.5f }),
            },
            ["nav-lights"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 4f, 12f, 19f }),
                new IconPoly(false, false, new[] { 5f, 12f, 19f, 12f }),
                new IconPoly(true, true, new[] { 2f, 10.5f, 5f, 10.5f, 5f, 13.5f, 2f, 13.5f }),
                new IconPoly(true, true, new[] { 19f, 10.5f, 22f, 10.5f, 22f, 13.5f, 19f, 13.5f }),
                new IconPoly(true, true, new[] { 10.5f, 19f, 13.5f, 19f, 13.5f, 22f, 10.5f, 22f }),
            },
            ["landing-light"] = new[]
            {
                new IconPoly(true, false, new[] { 4f, 8f, 10f, 8f, 13f, 11f, 13f, 13f, 10f, 16f, 4f, 16f }),
                new IconPoly(false, false, new[] { 16f, 12f, 21f, 12f }),
                new IconPoly(false, false, new[] { 15.5f, 7.5f, 19.5f, 4.5f }),
                new IconPoly(false, false, new[] { 15.5f, 16.5f, 19.5f, 19.5f }),
            },
            ["night-vision"] = new[]
            {
                new IconPoly(true, false, new[] { 5f, 9.5f, 9f, 9.5f, 11.5f, 12f, 11.5f, 16f, 9f, 18.5f, 5f, 18.5f, 2.5f, 16f, 2.5f, 12f }),
                new IconPoly(true, false, new[] { 15f, 9.5f, 19f, 9.5f, 21.5f, 12f, 21.5f, 16f, 19f, 18.5f, 15f, 18.5f, 12.5f, 16f, 12.5f, 12f }),
                new IconPoly(false, false, new[] { 5f, 9.5f, 5f, 5f, 19f, 5f, 19f, 9.5f }),
            },
            ["station-next"] = new[]
            {
                new IconPoly(false, false, new[] { 6f, 5f, 13f, 12f, 6f, 19f }),
                new IconPoly(false, false, new[] { 18f, 5f, 18f, 19f }),
            },
            ["station-prev"] = new[]
            {
                new IconPoly(false, false, new[] { 18f, 5f, 11f, 12f, 18f, 19f }),
                new IconPoly(false, false, new[] { 6f, 5f, 6f, 19f }),
            },
            ["station-select"] = new[]
            {
                new IconPoly(false, false, new[] { 9f, 6f, 21f, 6f }),
                new IconPoly(false, false, new[] { 9f, 12f, 21f, 12f }),
                new IconPoly(false, false, new[] { 9f, 18f, 21f, 18f }),
                new IconPoly(true, true, new[] { 3f, 4.5f, 6f, 4.5f, 6f, 7.5f, 3f, 7.5f }),
                new IconPoly(true, true, new[] { 3f, 10.5f, 6f, 10.5f, 6f, 13.5f, 3f, 13.5f }),
                new IconPoly(true, true, new[] { 3f, 16.5f, 6f, 16.5f, 6f, 19.5f, 3f, 19.5f }),
            },
            ["hardpoint"] = new[]
            {
                new IconPoly(false, false, new[] { 4f, 5f, 20f, 5f }),
                new IconPoly(false, false, new[] { 12f, 5f, 12f, 10f }),
                new IconPoly(true, false, new[] { 7f, 10f, 17f, 10f, 17f, 15f, 12f, 20f, 7f, 15f }),
            },
            ["link-guns"] = new[]
            {
                new IconPoly(false, false, new[] { 10f, 8f, 6f, 8f, 3f, 11f, 3f, 13f, 6f, 16f, 10f, 16f }),
                new IconPoly(false, false, new[] { 14f, 8f, 18f, 8f, 21f, 11f, 21f, 13f, 18f, 16f, 14f, 16f }),
                new IconPoly(false, false, new[] { 8f, 12f, 16f, 12f }),
            },
            ["turret-auto"] = new[]
            {
                new IconPoly(false, false, new[] { 4f, 20f, 20f, 20f }),
                new IconPoly(false, false, new[] { 7f, 20f, 7f, 14f, 10f, 11f, 14f, 11f, 17f, 14f, 17f, 20f }),
                new IconPoly(false, false, new[] { 12f, 11f, 12f, 3f }),
            },
            ["gun"] = new[]
            {
                new IconPoly(true, false, new[] { 2f, 9f, 18f, 9f, 18f, 13f, 12f, 13f, 10f, 19f, 6f, 19f, 7f, 13f, 2f, 13f }),
                new IconPoly(false, false, new[] { 18f, 11f, 22f, 11f }),
            },
            ["aam"] = new[]
            {
                new IconPoly(true, false, new[] { 18.01f, 5.99f, 17.3f, 10.23f, 10.59f, 16.95f, 10.59f, 19.78f, 9.17f, 21.19f, 2.81f, 14.83f, 4.22f, 13.41f, 7.05f, 13.41f, 13.77f, 6.7f }),
            },
            ["agm"] = new[]
            {
                new IconPoly(true, false, new[] { 18.01f, 18.01f, 13.77f, 17.3f, 7.05f, 10.59f, 4.22f, 10.59f, 2.81f, 9.17f, 9.17f, 2.81f, 10.59f, 4.22f, 10.59f, 7.05f, 17.3f, 13.77f }),
            },
            ["bomb"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 21f, 8f, 17f, 8f, 11f, 10f, 9f, 14f, 9f, 16f, 11f, 16f, 17f }),
                new IconPoly(true, false, new[] { 9f, 3f, 15f, 3f, 14f, 9f, 10f, 9f }),
            },
            ["turret"] = new[]
            {
                new IconPoly(true, false, new[] { 2f, 13f, 22f, 13f, 22f, 16f, 19f, 20f, 5f, 20f, 2f, 16f }),
                new IconPoly(false, false, new[] { 7f, 13f, 7f, 9f, 14f, 9f, 14f, 13f }),
                new IconPoly(false, false, new[] { 14f, 10.5f, 22f, 10.5f }),
            },
            ["target-keep"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 8f, 3f, 3f, 8f, 3f }),
                new IconPoly(false, false, new[] { 16f, 3f, 21f, 3f, 21f, 8f }),
                new IconPoly(false, false, new[] { 21f, 16f, 21f, 21f, 16f, 21f }),
                new IconPoly(false, false, new[] { 8f, 21f, 3f, 21f, 3f, 16f }),
                new IconPoly(false, false, new[] { 8f, 12f, 11f, 15f, 16f, 9f }),
            },
            ["target-drop"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 8f, 3f, 3f, 8f, 3f }),
                new IconPoly(false, false, new[] { 16f, 3f, 21f, 3f, 21f, 8f }),
                new IconPoly(false, false, new[] { 21f, 16f, 21f, 21f, 16f, 21f }),
                new IconPoly(false, false, new[] { 8f, 21f, 3f, 21f, 3f, 16f }),
                new IconPoly(false, false, new[] { 8f, 12f, 16f, 12f }),
            },
            ["target-clear"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 8f, 3f, 3f, 8f, 3f }),
                new IconPoly(false, false, new[] { 16f, 3f, 21f, 3f, 21f, 8f }),
                new IconPoly(false, false, new[] { 21f, 16f, 21f, 21f, 16f, 21f }),
                new IconPoly(false, false, new[] { 8f, 21f, 3f, 21f, 3f, 16f }),
                new IconPoly(false, false, new[] { 8.5f, 8.5f, 15.5f, 15.5f }),
                new IconPoly(false, false, new[] { 15.5f, 8.5f, 8.5f, 15.5f }),
            },
            ["target-filter"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 4f, 21f, 4f, 21f, 6f, 14f, 13f, 14f, 20f, 10f, 18f, 10f, 13f, 3f, 6f }),
            },
            ["threat-lock"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 8f, 3f, 3f, 8f, 3f }),
                new IconPoly(false, false, new[] { 16f, 3f, 21f, 3f, 21f, 8f }),
                new IconPoly(false, false, new[] { 21f, 16f, 21f, 21f, 16f, 21f }),
                new IconPoly(false, false, new[] { 8f, 21f, 3f, 21f, 3f, 16f }),
                new IconPoly(true, false, new[] { 12f, 7f, 17f, 12f, 12f, 17f, 7f, 12f }),
            },
            ["missile-lock"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 8f, 3f, 3f, 8f, 3f }),
                new IconPoly(false, false, new[] { 16f, 3f, 21f, 3f, 21f, 8f }),
                new IconPoly(false, false, new[] { 21f, 16f, 21f, 21f, 16f, 21f }),
                new IconPoly(false, false, new[] { 8f, 21f, 3f, 21f, 3f, 16f }),
                new IconPoly(true, false, new[] { 12f, 6.5f, 14f, 9.5f, 14f, 16.5f, 10f, 16.5f, 10f, 9.5f }),
            },
            ["bay-doors"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 7f, 21f, 7f }),
                new IconPoly(false, false, new[] { 7f, 7f, 4f, 15f }),
                new IconPoly(false, false, new[] { 17f, 7f, 20f, 15f }),
                new IconPoly(false, false, new[] { 12f, 10f, 12f, 16f }),
                new IconPoly(true, true, new[] { 10.5f, 16f, 13.5f, 16f, 13.5f, 19f, 10.5f, 19f }),
            },
            ["chaff"] = new[]
            {
                new IconPoly(false, false, new[] { 5f, 5f, 8f, 8f }),
                new IconPoly(false, false, new[] { 15f, 4f, 18f, 7f }),
                new IconPoly(false, false, new[] { 10f, 10f, 13f, 13f }),
                new IconPoly(false, false, new[] { 4f, 14f, 7f, 17f }),
                new IconPoly(false, false, new[] { 17f, 12f, 20f, 15f }),
                new IconPoly(false, false, new[] { 11f, 17f, 14f, 20f }),
                new IconPoly(true, true, new[] { 18f, 18f, 20.5f, 18f, 20.5f, 20.5f, 18f, 20.5f }),
            },
            ["flare"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 3f, 12f, 8f }),
                new IconPoly(false, false, new[] { 12f, 16f, 12f, 21f }),
                new IconPoly(false, false, new[] { 3f, 12f, 8f, 12f }),
                new IconPoly(false, false, new[] { 16f, 12f, 21f, 12f }),
                new IconPoly(false, false, new[] { 5.5f, 5.5f, 9f, 9f }),
                new IconPoly(false, false, new[] { 15f, 15f, 18.5f, 18.5f }),
                new IconPoly(false, false, new[] { 18.5f, 5.5f, 15f, 9f }),
                new IconPoly(false, false, new[] { 9f, 15f, 5.5f, 18.5f }),
                new IconPoly(true, true, new[] { 10.5f, 10.5f, 13.5f, 10.5f, 13.5f, 13.5f, 10.5f, 13.5f }),
            },
            ["countermeasure-cycle"] = new[]
            {
                new IconPoly(false, false, new[] { 19f, 11f, 19f, 16f, 16f, 19f, 8f, 19f, 5f, 16f, 5f, 8.5f, 8f, 5.5f, 15.5f, 5.5f }),
                new IconPoly(false, false, new[] { 12.5f, 2.5f, 15.5f, 5.5f, 12.5f, 8.5f }),
            },
            ["radar"] = new[]
            {
                new IconPoly(true, false, new[] { 8f, 3f, 16f, 3f, 21f, 8f, 21f, 16f, 16f, 21f, 8f, 21f, 3f, 16f, 3f, 8f }),
                new IconPoly(false, false, new[] { 12f, 12f, 17.5f, 6.5f }),
                new IconPoly(true, true, new[] { 11f, 11f, 13f, 11f, 13f, 13f, 11f, 13f }),
                new IconPoly(true, true, new[] { 7f, 14f, 9f, 14f, 9f, 16f, 7f, 16f }),
            },
            ["drone-strike"] = new[]
            {
                new IconPoly(false, false, new[] { 7f, 7f, 17f, 17f }),
                new IconPoly(false, false, new[] { 17f, 7f, 7f, 17f }),
                new IconPoly(true, true, new[] { 3f, 3f, 7f, 3f, 7f, 7f, 3f, 7f }),
                new IconPoly(true, true, new[] { 17f, 3f, 21f, 3f, 21f, 7f, 17f, 7f }),
                new IconPoly(true, true, new[] { 3f, 17f, 7f, 17f, 7f, 21f, 3f, 21f }),
                new IconPoly(true, true, new[] { 17f, 17f, 21f, 17f, 21f, 21f, 17f, 21f }),
                new IconPoly(true, true, new[] { 10f, 10f, 14f, 10f, 14f, 14f, 10f, 14f }),
            },
            ["drone-screen"] = new[]
            {
                new IconPoly(true, false, new[] { 5f, 4f, 19f, 4f, 19f, 13f, 12f, 21f, 5f, 13f }),
                new IconPoly(true, true, new[] { 8f, 8f, 10.5f, 8f, 10.5f, 10.5f, 8f, 10.5f }),
                new IconPoly(true, true, new[] { 13.5f, 8f, 16f, 8f, 16f, 10.5f, 13.5f, 10.5f }),
                new IconPoly(true, true, new[] { 10.75f, 12f, 13.25f, 12f, 13.25f, 14.5f, 10.75f, 14.5f }),
            },
            ["cockpit-view"] = new[]
            {
                new IconPoly(true, false, new[] { 4f, 18f, 4f, 11f, 8f, 6f, 16f, 6f, 20f, 11f, 20f, 18f }),
                new IconPoly(false, false, new[] { 4f, 13f, 20f, 13f }),
            },
            ["external-view"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 7f, 7f, 7f, 9f, 4f, 15f, 4f, 17f, 7f, 21f, 7f, 21f, 20f, 3f, 20f }),
                new IconPoly(true, false, new[] { 9.5f, 10.5f, 14.5f, 10.5f, 14.5f, 15.5f, 9.5f, 15.5f }),
            },
            ["map"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 6f, 9f, 4f, 15f, 6f, 21f, 4f, 21f, 18f, 15f, 20f, 9f, 18f, 3f, 20f }),
                new IconPoly(false, false, new[] { 9f, 4f, 9f, 18f }),
                new IconPoly(false, false, new[] { 15f, 6f, 15f, 20f }),
            },
            ["missile-view"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 2f, 12f, 9f }),
                new IconPoly(false, false, new[] { 12f, 15f, 12f, 22f }),
                new IconPoly(false, false, new[] { 2f, 12f, 9f, 12f }),
                new IconPoly(false, false, new[] { 15f, 12f, 22f, 12f }),
                new IconPoly(true, true, new[] { 11f, 11f, 13f, 11f, 13f, 13f, 11f, 13f }),
            },
            ["missile-next"] = new[]
            {
                new IconPoly(false, false, new[] { 4f, 12f, 19f, 12f }),
                new IconPoly(false, false, new[] { 13f, 5f, 20f, 12f, 13f, 19f }),
            },
            ["missile-prev"] = new[]
            {
                new IconPoly(false, false, new[] { 20f, 12f, 5f, 12f }),
                new IconPoly(false, false, new[] { 11f, 5f, 4f, 12f, 11f, 19f }),
            },
            ["missile-exit"] = new[]
            {
                new IconPoly(false, false, new[] { 9f, 14f, 4f, 9f, 9f, 4f }),
                new IconPoly(false, false, new[] { 4f, 9f, 17f, 9f, 20f, 12f, 20f, 17f, 17f, 20f, 11f, 20f }),
            },
            ["camera-mark"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 21f, 5.5f, 13f, 5.5f, 7f, 9f, 3.5f, 15f, 3.5f, 18.5f, 7f, 18.5f, 13f }),
                new IconPoly(true, true, new[] { 10.5f, 7.5f, 13.5f, 7.5f, 13.5f, 10.5f, 10.5f, 10.5f }),
            },
            ["call-at-mark"] = new[]
            {
                new IconPoly(true, true, new[] { 10.5f, 10.5f, 13.5f, 10.5f, 13.5f, 13.5f, 10.5f, 13.5f }),
                new IconPoly(false, false, new[] { 8f, 7f, 5f, 12f, 8f, 17f }),
                new IconPoly(false, false, new[] { 16f, 7f, 19f, 12f, 16f, 17f }),
            },
            ["mark-clear"] = new[]
            {
                new IconPoly(true, false, new[] { 3.5f, 15.5f, 13f, 6f, 19.5f, 12.5f, 13f, 19f, 7f, 19f }),
                new IconPoly(false, false, new[] { 8.5f, 10.5f, 15f, 17f }),
                new IconPoly(false, false, new[] { 13f, 19f, 21f, 19f }),
            },
            ["exfil"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 21f, 12f, 8f }),
                new IconPoly(false, false, new[] { 7f, 13f, 12f, 8f, 17f, 13f }),
                new IconPoly(false, false, new[] { 4f, 4f, 20f, 4f }),
            },
            ["skywell"] = new[]
            {
                new IconPoly(false, false, new[] { 2f, 11f, 22f, 11f }),
                new IconPoly(false, false, new[] { 12f, 4f, 12f, 19f }),
                new IconPoly(false, false, new[] { 9f, 19f, 15f, 19f }),
                new IconPoly(true, true, new[] { 10.5f, 6f, 13.5f, 6f, 13.5f, 9f, 10.5f, 9f }),
            },
            ["perk"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 3.5f, 14.35f, 9.26f, 20.56f, 9.72f, 15.8f, 13.74f, 17.29f, 19.78f, 12f, 16.5f, 6.71f, 19.78f, 8.2f, 13.74f, 3.44f, 9.72f, 9.65f, 9.26f }),
            },
            ["front-space"] = new[]
            {
                new IconPoly(true, false, new[] { 9.5f, 9.5f, 14.5f, 9.5f, 14.5f, 14.5f, 9.5f, 14.5f }),
                new IconPoly(true, false, new[] { 2f, 9f, 7f, 9f, 7f, 15f, 2f, 15f }),
                new IconPoly(true, false, new[] { 17f, 9f, 22f, 9f, 22f, 15f, 17f, 15f }),
                new IconPoly(false, false, new[] { 7f, 12f, 9.5f, 12f }),
                new IconPoly(false, false, new[] { 14.5f, 12f, 17f, 12f }),
                new IconPoly(false, false, new[] { 12f, 9.5f, 12f, 6f }),
                new IconPoly(false, false, new[] { 9f, 3f, 12f, 6f, 15f, 3f }),
            },
            ["front-cyber"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 4f, 21f, 4f, 21f, 20f, 3f, 20f }),
                new IconPoly(false, false, new[] { 7f, 9f, 10f, 12f, 7f, 15f }),
                new IconPoly(false, false, new[] { 12f, 15f, 17f, 15f }),
            },
            ["front-sof"] = new[]
            {
                new IconPoly(true, false, new[] { 9f, 3f, 15f, 3f, 17f, 5f, 17f, 9f, 15f, 11f, 9f, 11f, 7f, 9f, 7f, 5f }),
                new IconPoly(false, false, new[] { 4f, 21f, 4f, 18f, 7f, 15f, 17f, 15f, 20f, 18f, 20f, 21f }),
            },
            ["music"] = new[]
            {
                new IconPoly(false, false, new[] { 9f, 18f, 9f, 5f, 19f, 5f, 19f, 16f }),
                new IconPoly(true, true, new[] { 5f, 16f, 10f, 16f, 10f, 20f, 5f, 20f }),
                new IconPoly(true, true, new[] { 15f, 14f, 20f, 14f, 20f, 18f, 15f, 18f }),
            },
            ["track-next"] = new[]
            {
                new IconPoly(true, false, new[] { 5f, 5f, 14f, 12f, 5f, 19f }),
                new IconPoly(false, false, new[] { 18f, 5f, 18f, 19f }),
            },
            ["track-prev"] = new[]
            {
                new IconPoly(true, false, new[] { 19f, 5f, 10f, 12f, 19f, 19f }),
                new IconPoly(false, false, new[] { 6f, 5f, 6f, 19f }),
            },
            ["receiver"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 21f, 12f, 11f }),
                new IconPoly(false, false, new[] { 7f, 21f, 17f, 21f }),
                new IconPoly(true, true, new[] { 10.5f, 7f, 13.5f, 7f, 13.5f, 10f, 10.5f, 10f }),
                new IconPoly(false, false, new[] { 7f, 4f, 4f, 8.5f, 7f, 13f }),
                new IconPoly(false, false, new[] { 17f, 4f, 20f, 8.5f, 17f, 13f }),
            },
            ["seek"] = new[]
            {
                new IconPoly(false, false, new[] { 2f, 12f, 5f, 6f, 9f, 6f, 15f, 18f, 19f, 18f, 22f, 12f }),
            },
            ["stop-audio"] = new[]
            {
                new IconPoly(true, false, new[] { 5f, 5f, 19f, 5f, 19f, 19f, 5f, 19f }),
            },
            ["call-tactical"] = new[]
            {
                new IconPoly(false, false, new[] { 4f, 4f, 20f, 20f }),
                new IconPoly(false, false, new[] { 20f, 4f, 4f, 20f }),
                new IconPoly(false, false, new[] { 13.5f, 18.5f, 18.5f, 13.5f }),
                new IconPoly(false, false, new[] { 10.5f, 18.5f, 5.5f, 13.5f }),
            },
            ["call-logistics"] = new[]
            {
                new IconPoly(true, false, new[] { 2f, 6f, 14f, 6f, 14f, 17f, 2f, 17f }),
                new IconPoly(false, false, new[] { 14f, 10f, 19f, 10f, 22f, 13f, 22f, 17f, 14f, 17f }),
                new IconPoly(true, true, new[] { 5f, 17f, 9f, 17f, 9f, 20.5f, 5f, 20.5f }),
                new IconPoly(true, true, new[] { 16f, 17f, 20f, 17f, 20f, 20.5f, 16f, 20.5f }),
            },
            ["call-chatter"] = new[]
            {
                new IconPoly(true, false, new[] { 3f, 4f, 21f, 4f, 21f, 16f, 12f, 16f, 7f, 21f, 7f, 16f, 3f, 16f }),
                new IconPoly(false, false, new[] { 7f, 8.5f, 17f, 8.5f }),
                new IconPoly(false, false, new[] { 7f, 12f, 13f, 12f }),
            },
            ["ping-help"] = new[]
            {
                new IconPoly(true, false, new[] { 8f, 3f, 16f, 3f, 21f, 8f, 21f, 16f, 16f, 21f, 8f, 21f, 3f, 16f, 3f, 8f }),
                new IconPoly(false, false, new[] { 12f, 7f, 12f, 13f }),
                new IconPoly(true, true, new[] { 11f, 15f, 13f, 15f, 13f, 17f, 11f, 17f }),
            },
            ["ping-attack"] = new[]
            {
                new IconPoly(false, false, new[] { 12f, 2f, 12f, 9f }),
                new IconPoly(false, false, new[] { 12f, 15f, 12f, 22f }),
                new IconPoly(false, false, new[] { 2f, 12f, 9f, 12f }),
                new IconPoly(false, false, new[] { 15f, 12f, 22f, 12f }),
                new IconPoly(true, true, new[] { 11f, 11f, 13f, 11f, 13f, 13f, 11f, 13f }),
            },
            ["ping-spike"] = new[]
            {
                new IconPoly(false, false, new[] { 2.94f, 10.3f, 4.44f, 12.9f, 9.9f, 14.37f, 15.1f, 11.37f, 16.56f, 5.9f, 15.06f, 3.3f }),
                new IconPoly(true, false, new[] { 7.2f, 6.69f, 9.8f, 5.19f, 11.3f, 7.79f, 8.7f, 9.29f }),
                new IconPoly(false, false, new[] { 12f, 14f, 12f, 20f }),
                new IconPoly(false, false, new[] { 7f, 20f, 17f, 20f }),
            },
            ["ping-rally"] = new[]
            {
                new IconPoly(false, false, new[] { 5f, 22f, 5f, 3f }),
                new IconPoly(false, false, new[] { 5f, 4f, 19f, 4f, 16f, 8.5f, 19f, 13f, 5f, 13f }),
            },
            ["form-up"] = new[]
            {
                new IconPoly(true, true, new[] { 10f, 3.5f, 14f, 3.5f, 14f, 8.5f, 10f, 8.5f }),
                new IconPoly(false, false, new[] { 7f, 21f, 7f, 14f, 9f, 12f, 15f, 12f, 17f, 14f, 17f, 21f }),
                new IconPoly(true, true, new[] { 2f, 7f, 5f, 7f, 5f, 10f, 2f, 10f }),
                new IconPoly(false, false, new[] { 3f, 19f, 3f, 13.5f, 4.5f, 13.5f }),
                new IconPoly(true, true, new[] { 19f, 7f, 22f, 7f, 22f, 10f, 19f, 10f }),
                new IconPoly(false, false, new[] { 21f, 19f, 21f, 13.5f, 19.5f, 13.5f }),
            },
            ["engage"] = new[]
            {
                new IconPoly(false, false, new[] { 4f, 4f, 20f, 20f }),
                new IconPoly(false, false, new[] { 20f, 4f, 4f, 20f }),
                new IconPoly(false, false, new[] { 13.5f, 18.5f, 18.5f, 13.5f }),
                new IconPoly(false, false, new[] { 10.5f, 18.5f, 5.5f, 13.5f }),
            },
            ["break-off"] = new[]
            {
                new IconPoly(false, false, new[] { 9f, 14f, 4f, 9f, 9f, 4f }),
                new IconPoly(false, false, new[] { 4f, 9f, 17f, 9f, 20f, 12f, 20f, 17f, 17f, 20f, 11f, 20f }),
            },
            ["clear-six"] = new[]
            {
                new IconPoly(true, false, new[] { 8f, 3f, 16f, 3f, 21f, 8f, 21f, 16f, 16f, 21f, 8f, 21f, 3f, 16f, 3f, 8f }),
                new IconPoly(false, false, new[] { 12f, 12f, 12f, 18f }),
                new IconPoly(true, true, new[] { 11f, 10f, 13f, 10f, 13f, 12f, 11f, 12f }),
            },
            ["bogey-dope"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 3.5f, 20.5f, 12f, 12f, 20.5f, 3.5f, 12f }),
                new IconPoly(false, false, new[] { 12f, 9f, 12f, 15f }),
                new IconPoly(false, false, new[] { 9f, 12f, 15f, 12f }),
            },
            ["escort"] = new[]
            {
                new IconPoly(true, false, new[] { 5f, 4f, 19f, 4f, 19f, 13f, 12f, 21f, 5f, 13f }),
                new IconPoly(false, false, new[] { 12f, 8f, 12f, 15f }),
                new IconPoly(false, false, new[] { 8.5f, 11.5f, 15.5f, 11.5f }),
            },
            ["shape"] = new[]
            {
                new IconPoly(true, false, new[] { 12f, 3f, 20f, 7.5f, 12f, 12f, 4f, 7.5f }),
                new IconPoly(false, false, new[] { 4f, 12f, 12f, 16.5f, 20f, 12f }),
                new IconPoly(false, false, new[] { 4f, 16.5f, 12f, 21f, 20f, 16.5f }),
            },
            ["rtb"] = new[]
            {
                new IconPoly(false, false, new[] { 3f, 11f, 12f, 3f, 21f, 11f }),
                new IconPoly(false, false, new[] { 6f, 9f, 6f, 20f, 18f, 20f, 18f, 9f }),
                new IconPoly(false, false, new[] { 10f, 20f, 10f, 14f, 14f, 14f, 14f, 20f }),
            },
            ["back"] = new[]
            {
                new IconPoly(false, false, new[] { 20f, 12f, 5f, 12f }),
                new IconPoly(false, false, new[] { 11f, 5f, 4f, 12f, 11f, 19f }),
            },
        };
    }
}
