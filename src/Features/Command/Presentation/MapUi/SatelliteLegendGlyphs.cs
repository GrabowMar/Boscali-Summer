using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using Shape = BoscaliSummer.Features.Command.Presentation.MapUi.SatelliteOverlay.Shape;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// The MAP page shows the same silhouettes a pilot sees at theatre scale.
internal sealed class SatelliteLegendGlyphs : MaskableGraphic
{
    internal static readonly (Shape shape, string label)[] Items =
    {
        (Shape.Aircraft, MfdStrings.Map.Aircraft), (Shape.Rotor, MfdStrings.Map.Rotorcraft),
        (Shape.Ship, MfdStrings.Map.Ship), (Shape.Missile, MfdStrings.Map.MissileContact),
        (Shape.Armor, MfdStrings.Map.Armour), (Shape.Artillery, MfdStrings.Map.Artillery),
        (Shape.Truck, MfdStrings.Map.TruckContact), (Shape.Radar, MfdStrings.Map.RadarAndAirDefence),
        (Shape.Vehicle, MfdStrings.Map.Vehicle), (Shape.Airfield, MfdStrings.Map.Airfield),
        (Shape.Site, MfdStrings.Map.Site), (Shape.Unknown, MfdStrings.Map.Unknown)
    };

    internal readonly Vector2[] Centres = new Vector2[Items.Length];

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        for (int i = 0; i < Items.Length; i++)
        {
            Shape shape = Items[i].shape;
            float radius = shape == Shape.Site ? 3f : 6.5f;
            SatelliteOverlay.DrawGlyph(vh, shape, Centres[i], radius, 1f, 0f, SatelliteOverlay.Neutral, false);
        }
    }
}
