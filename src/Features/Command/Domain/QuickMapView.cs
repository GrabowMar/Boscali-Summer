using System;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>
/// Where the quick map looks: a ground point, a zoom and a turn. World metres, x east and z north. While it follows,
/// the point is the player's own position (ahead of it in heading-up) plus what zooming at the pointer has shifted;
/// a drag leaves it where it is put, and the picture stops turning until it is centred again.
/// </summary>
internal sealed class QuickMapView
{
    private float offsetX, offsetZ, heading;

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
        X = anchorX + offsetX + MathF.Sin(radians) * ahead;
        Z = anchorZ + offsetZ + MathF.Cos(radians) * ahead;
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

    /// <summary>Zooms so that the ground under the pointer stays under it.</summary>
    public void ZoomAt(float pointX, float pointZ, float newZoom)
    {
        newZoom = QuickMapMath.StepZoom(newZoom, 0f);
        if (!float.IsFinite(pointX) || !float.IsFinite(pointZ)) { Zoom = newZoom; return; }
        float keep = Zoom / newZoom;
        float x = pointX - (pointX - X) * keep, z = pointZ - (pointZ - Z) * keep;
        offsetX += x - X;
        offsetZ += z - Z;
        X = x;
        Z = z;
        Zoom = newZoom;
    }

    /// <summary>Keeps a dragged view from leaving the map.</summary>
    public void Clamp(float halfSpanMetres)
    {
        if (Following || !float.IsFinite(halfSpanMetres) || halfSpanMetres <= 0f) return;
        X = X < -halfSpanMetres ? -halfSpanMetres : X > halfSpanMetres ? halfSpanMetres : X;
        Z = Z < -halfSpanMetres ? -halfSpanMetres : Z > halfSpanMetres ? halfSpanMetres : Z;
    }
}
