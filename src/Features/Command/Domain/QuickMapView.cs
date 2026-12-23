using System;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>
/// Where the quick map looks: a ground point, a zoom and a turn. World metres, x east and z north. While it follows,
/// the point is the player's own position (ahead of it in heading-up) plus what zooming at the pointer has shifted;
/// a drag leaves it where it is put, and the picture stops turning until it is centred again.
/// </summary>
internal sealed class QuickMapView
{
    private float baseX, baseZ, offsetX, offsetZ, heading;

    public float X { get; private set; }
    public float Z { get; private set; }
    public float Zoom { get; private set; } = QuickMapMath.DefaultZoom;
    /// <summary>Degrees the picture is turned anticlockwise, so that this compass heading points up.</summary>
    public float Rotation { get; private set; }
    public bool NorthUp { get; private set; }
    public bool Following { get; private set; } = true;

    public void Open(float zoom, bool northUp)
    {
        Zoom = QuickMapMath.StepZoom(zoom, 0f);
        NorthUp = northUp;
        Recentre();
    }

    public void Recentre()
    {
        Following = true;
        offsetX = offsetZ = 0f;
    }

    /// <summary>Every frame: the player's position and heading, and how far ahead of it to look in heading-up.</summary>
    public void Track(float anchorX, float anchorZ, float headingDeg, float lookAheadMetres)
    {
        heading = float.IsFinite(headingDeg) ? headingDeg : 0f;
        if (!Following) return;
        Rotation = NorthUp ? 0f : heading;
        float ahead = NorthUp ? 0f : lookAheadMetres;
        float radians = heading * (MathF.PI / 180f);
        baseX = anchorX + MathF.Sin(radians) * ahead;
        baseZ = anchorZ + MathF.Cos(radians) * ahead;
        X = baseX + offsetX;
        Z = baseZ + offsetZ;
    }

    public void SetNorthUp(bool northUp)
    {
        NorthUp = northUp;
        Rotation = northUp ? 0f : heading;
    }

    /// <summary>The pointer dragged the ground by this much: the view moves the other way and stays there.</summary>
    public void Drag(float eastMetres, float northMetres)
    {
        if (!float.IsFinite(eastMetres) || !float.IsFinite(northMetres)) return;
        Following = false;
        X -= eastMetres;
        Z -= northMetres;
    }

    /// <summary>Buttons and keys zoom about the middle: centred on you stays centred on you.</summary>
    public void ZoomMiddle(float newZoom) => Zoom = QuickMapMath.StepZoom(newZoom, 0f);

    /// <summary>Zooms so that the ground under the pointer stays under it.</summary>
    public void ZoomAt(float pointX, float pointZ, float newZoom)
    {
        newZoom = QuickMapMath.StepZoom(newZoom, 0f);
        if (!float.IsFinite(pointX) || !float.IsFinite(pointZ)) { Zoom = newZoom; return; }
        float keep = Zoom / newZoom;
        float x = pointX - (pointX - X) * keep, z = pointZ - (pointZ - Z) * keep;
        offsetX = x - baseX; // not "+=": the drawn centre may have been clamped away from base plus offset
        offsetZ = z - baseZ;
        X = x;
        Z = z;
        Zoom = newZoom;
    }

    /// <summary>North up, the window stays on the map (the map in the middle along an axis it fits in), and goes past
    /// its edge only to keep you in it while following. Turned, only a dragged view is held on the map.</summary>
    public void Clamp(float halfMapX, float halfMapZ, float halfViewX, float halfViewZ)
    {
        if (!float.IsFinite(halfMapX) || !float.IsFinite(halfMapZ) || halfMapX <= 0f || halfMapZ <= 0f) return;
        X = Axis(X, baseX, ref offsetX, halfMapX, halfViewX);
        Z = Axis(Z, baseZ, ref offsetZ, halfMapZ, halfViewZ);
    }

    private float Axis(float at, float you, ref float offset, float halfSpan, float halfView)
    {
        if (Rotation == 0f && halfView >= halfSpan) offset = 0f; // the whole axis shows: the next zoom in is on you
        float limit = halfSpan;
        if (Rotation != 0f)
        {
            if (Following) return at;
        }
        else if (float.IsFinite(halfView))
        {
            limit = MathF.Max(0f, halfSpan - halfView);
            if (Following) limit = MathF.Max(limit, MathF.Abs(you) - halfView * .9f);
        }
        return at < -limit ? -limit : at > limit ? limit : at;
    }
}
