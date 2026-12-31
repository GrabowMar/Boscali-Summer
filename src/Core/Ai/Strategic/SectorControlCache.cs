using System;
using UnityEngine;

namespace BoscaliSummer.Core.Ai.Strategic;

/// <summary>
/// Unified sector-cached off-thread compositor for both 2D and 3D relief control washes, contested
/// tactical hex grids, and coastline-masked enemy density overlays. Unchanged safe sectors perform
/// zero pixel work, zero hex lookups, and zero BFS.
/// </summary>
internal sealed class SectorControlCache
{
    private const int Rims = 64;

    internal struct SectorBox
    {
        public int MinX;
        public int MaxX;
        public int MinY;
        public int MaxY;
        public int LandPixels;
    }

    internal struct SectorState
    {
        public byte Owner;
        public bool IsContested;
        public bool IsSelected;
        public int ContestedStamp;
        public bool Painted;
    }

    private ControlTiles cachedTiles;
    private int cachedWidth;
    private int cachedHeight;
    private int cachedTownHash;
    private int cachedMaxSectorId;
    private short[] pixelSector = Array.Empty<short>();
    private ushort[] pixelTile = Array.Empty<ushort>();
    private byte[] pixelRim = Array.Empty<byte>();
    private bool[] isShore = Array.Empty<bool>();
    private SectorBox[] boxes = Array.Empty<SectorBox>();
    private SectorState[] states = Array.Empty<SectorState>();
    private Color32[] basePixels = Array.Empty<Color32>();

    private byte lastViewerSide;
    private bool lastSatellite;
    private int lastOpacityQ = -1;
    private bool hasViewState;
    private ulong lastThreatHash;
    private bool lastHadThreat;

    public int TotalTopologyRebuilds { get; private set; }
    public int LastRepaintedSectors { get; private set; }
    public int LastSkippedSafeSectors { get; private set; }
    public int LastRepaintedPixels { get; private set; }

    public void Reset()
    {
        cachedTiles = null;
        cachedWidth = 0;
        cachedHeight = 0;
        cachedTownHash = 0;
        cachedMaxSectorId = 0;
        pixelSector = Array.Empty<short>();
        pixelTile = Array.Empty<ushort>();
        pixelRim = Array.Empty<byte>();
        isShore = Array.Empty<bool>();
        boxes = Array.Empty<SectorBox>();
        states = Array.Empty<SectorState>();
        basePixels = Array.Empty<Color32>();
        lastViewerSide = 0;
        lastSatellite = false;
        lastOpacityQ = -1;
        hasViewState = false;
        lastThreatHash = 0UL;
        lastHadThreat = false;
        LastRepaintedSectors = 0;
        LastSkippedSafeSectors = 0;
        LastRepaintedPixels = 0;
    }

    public void EnsureTopology(ControlTiles tiles, int[] townSectors, int width, int height)
    {
        if (tiles == null || townSectors == null || width <= 0 || height <= 0) return;

        int townHash = ComputeTownHash(townSectors);
        if (ReferenceEquals(cachedTiles, tiles) &&
            cachedTownHash == townHash &&
            cachedWidth == width &&
            cachedHeight == height)
            return;

        TotalTopologyRebuilds++;
        cachedTiles = tiles;
        cachedTownHash = townHash;
        cachedWidth = width;
        cachedHeight = height;

        int pixelCount = width * height;
        if (pixelSector.Length != pixelCount) pixelSector = new short[pixelCount];
        if (pixelTile.Length != pixelCount) pixelTile = new ushort[pixelCount];
        if (pixelRim.Length != pixelCount) pixelRim = new byte[pixelCount];
        if (isShore.Length != pixelCount) isShore = new bool[pixelCount];
        if (basePixels.Length != pixelCount) basePixels = new Color32[pixelCount];
        Array.Clear(basePixels, 0, pixelCount);
        Array.Clear(isShore, 0, pixelCount);

        int[] tileSectors = SectorBorders.MapTilesToSectors(tiles, townSectors);
        int maxSec = 0;
        for (int i = 0; i < tileSectors.Length; i++)
        {
            if (tileSectors[i] > maxSec) maxSec = tileSectors[i];
        }
        if (maxSec > short.MaxValue) maxSec = short.MaxValue;
        cachedMaxSectorId = maxSec;

        boxes = new SectorBox[maxSec + 1];
        states = new SectorState[maxSec + 1];
        for (int s = 1; s <= maxSec; s++)
        {
            boxes[s].MinX = width;
            boxes[s].MinY = height;
            boxes[s].MaxX = -1;
            boxes[s].MaxY = -1;
        }

        (ushort[] picTile, byte[] picRim) = tiles.Picture();
        (int picW, int picH) = ControlTiles.PictureSize(tiles.WorldX, tiles.WorldZ);
        if (picW <= 0 || picH <= 0 || picTile.Length < picW * picH || picRim.Length < picW * picH)
        {
            Array.Clear(pixelSector, 0, pixelCount);
            hasViewState = false;
            lastThreatHash = 0UL;
            lastHadThreat = false;
            return;
        }

        for (int y = 0; y < height; y++)
        {
            int sy = System.Math.Clamp((int)((y + 0.5f) * picH / height), 0, picH - 1);
            int rowBase = y * width;
            int picRow = sy * picW;
            for (int x = 0; x < width; x++)
            {
                int sx = System.Math.Clamp((int)((x + 0.5f) * picW / width), 0, picW - 1);
                int dst = rowBase + x;
                int src = picRow + sx;

                byte rim = picRim[src];
                ushort t = picTile[src];
                pixelTile[dst] = t;
                pixelRim[dst] = rim;

                if (rim == ControlTiles.Water)
                {
                    pixelSector[dst] = 0;
                    continue;
                }

                int sec = t < tileSectors.Length ? tileSectors[t] : 0;
                if (sec <= 0 || sec > maxSec)
                {
                    pixelSector[dst] = 0;
                    continue;
                }

                pixelSector[dst] = (short)sec;
                ref SectorBox box = ref boxes[sec];
                box.LandPixels++;
                if (x < box.MinX) box.MinX = x;
                if (x > box.MaxX) box.MaxX = x;
                if (y < box.MinY) box.MinY = y;
                if (y > box.MaxY) box.MaxY = y;
            }
        }

        for (int y = 0; y < height; y++)
        {
            int rowBase = y * width;
            for (int x = 0; x < width; x++)
            {
                int dst = rowBase + x;
                if (pixelRim[dst] == ControlTiles.Water) continue;
                bool edge = (x > 0 && pixelRim[dst - 1] == ControlTiles.Water)
                    || (x + 1 < width && pixelRim[dst + 1] == ControlTiles.Water)
                    || (y > 0 && pixelRim[dst - width] == ControlTiles.Water)
                    || (y + 1 < height && pixelRim[dst + width] == ControlTiles.Water);
                isShore[dst] = edge;
            }
        }

        hasViewState = false;
        lastThreatHash = 0UL;
        lastHadThreat = false;
    }

    public bool Compose(
        ControlTiles tiles,
        int[] townSectors,
        byte[] ownersById,
        bool[] contestedById,
        int[] contestedStamps,
        byte viewerSide,
        int selectedSectorId,
        float opacity,
        bool satellite,
        ControlZones controlZones,
        ThreatMap threat,
        Color32[] outPixels,
        int width,
        int height)
    {
        if (tiles == null || townSectors == null || outPixels == null || width <= 0 || height <= 0) return false;
        int pixelCount = width * height;
        if (outPixels.Length < pixelCount) return false;

        EnsureTopology(tiles, townSectors, width, height);

        int opacityQ = System.Math.Clamp((int)MathF.Round(opacity * 255f), 0, 255);
        bool viewChanged = !hasViewState || viewerSide != lastViewerSide || satellite != lastSatellite || opacityQ != lastOpacityQ;
        if (viewChanged)
        {
            for (int s = 1; s <= cachedMaxSectorId; s++) states[s].Painted = false;
        }

        float strength = opacity / 0.35f;
        float alphaScale = System.Math.Clamp(strength, 0f, 2f);
        float baseBlu = (satellite ? 0.23f : 0.17f) * alphaScale;
        float baseRed = (satellite ? 0.25f : 0.18f) * alphaScale;
        float baseNeut = (satellite ? 0.10f : 0.07f) * alphaScale;
        float selBoost = (satellite ? 0.10f : 0.09f) * alphaScale;
        byte rimByte = ToByteAlpha((satellite ? 0.52f : 0.60f) * alphaScale);
        byte neutralRimByte = ToByteAlpha((satellite ? 0.52f : 0.60f) * 0.6f * alphaScale);
        float contestedUnderlay = (satellite ? 0.12f : 0.09f) * alphaScale;
        float contestedSelBoost = 0.05f * alphaScale;

        Color32[] hexTable = null;
        int repaintedSectors = 0;
        int skippedSafe = 0;
        int repaintedPixels = 0;
        bool anySectorDirty = false;

        for (int sec = 1; sec <= cachedMaxSectorId; sec++)
        {
            SectorBox box = boxes[sec];
            if (box.LandPixels == 0) continue;

            byte owner = ownersById != null && sec < ownersById.Length ? ownersById[sec] : (byte)0;
            bool isContested = contestedById != null && sec < contestedById.Length && contestedById[sec];
            bool isSelected = selectedSectorId > 0 && sec == selectedSectorId;
            int stamp = isContested && contestedStamps != null && sec < contestedStamps.Length ? contestedStamps[sec] : 0;

            SectorState prev = states[sec];
            if (!viewChanged &&
                prev.Painted &&
                prev.Owner == owner &&
                prev.IsContested == isContested &&
                prev.IsSelected == isSelected &&
                prev.ContestedStamp == stamp)
            {
                skippedSafe++;
                continue;
            }

            anySectorDirty = true;
            repaintedSectors++;

            byte r, g, b;
            bool isNeutral;
            float safeAlpha;
            if (owner != 0 && viewerSide != 0 && owner == viewerSide)
            {
                r = 44; g = 158; b = 255; isNeutral = false;
                safeAlpha = baseBlu + (isSelected ? selBoost : 0f);
            }
            else if (owner != 0)
            {
                r = 255; g = 68; b = 58; isNeutral = false;
                safeAlpha = baseRed + (isSelected ? selBoost : 0f);
            }
            else
            {
                r = 170; g = 185; b = 200; isNeutral = true;
                safeAlpha = baseNeut + (isSelected ? selBoost : 0f);
            }

            byte safeByte = ToByteAlpha(safeAlpha);
            byte secRimByte = isNeutral ? neutralRimByte : rimByte;
            bool paintHex = isContested && controlZones != null;
            if (paintHex && hexTable == null)
                hexTable = controlZones.BuildHexLookup(strength * (satellite ? 1.25f : 1.45f), satellite);

            float da = System.Math.Clamp(contestedUnderlay + (isSelected ? contestedSelBoost : 0f), 0f, 1f);
            int touched = 0;

            for (int y = box.MinY; y <= box.MaxY; y++)
            {
                int rowBase = y * width;
                for (int x = box.MinX; x <= box.MaxX; x++)
                {
                    int dst = rowBase + x;
                    if (pixelSector[dst] != sec) continue;
                    touched++;

                    if (!paintHex)
                    {
                        byte outA = isShore[dst] && secRimByte > safeByte ? secRimByte : safeByte;
                        basePixels[dst] = new Color32(r, g, b, outA);
                        continue;
                    }

                    byte pr = r, pg = g, pb = b;
                    float pa = da;
                    int rim = pixelRim[dst] < Rims ? pixelRim[dst] : 0;
                    byte look = controlZones.LookAt(pixelTile[dst]);
                    int idx = look * Rims + rim;
                    if (look != 0 && idx < hexTable.Length)
                    {
                        Color32 hx = hexTable[idx];
                        float sa = hx.a * (1f / 255f);
                        float outA = sa + da * (1f - sa);
                        if (outA > 0.0001f)
                        {
                            float invOutA = 1f / outA;
                            pr = (byte)System.Math.Clamp((int)MathF.Round((hx.r * sa + r * da * (1f - sa)) * invOutA), 0, 255);
                            pg = (byte)System.Math.Clamp((int)MathF.Round((hx.g * sa + g * da * (1f - sa)) * invOutA), 0, 255);
                            pb = (byte)System.Math.Clamp((int)MathF.Round((hx.b * sa + b * da * (1f - sa)) * invOutA), 0, 255);
                        }
                        pa = outA;
                    }
                    else if (look == 0 && rim >= 54)
                    {
                        const float sa = 0.28f;
                        float outA = sa + da * (1f - sa);
                        float invOutA = 1f / outA;
                        pr = (byte)System.Math.Clamp((int)MathF.Round((245f * sa + r * da * (1f - sa)) * invOutA), 0, 255);
                        pg = (byte)System.Math.Clamp((int)MathF.Round((190f * sa + g * da * (1f - sa)) * invOutA), 0, 255);
                        pb = (byte)System.Math.Clamp((int)MathF.Round((80f * sa + b * da * (1f - sa)) * invOutA), 0, 255);
                        pa = outA;
                    }

                    byte alphaByte = ToByteAlpha(pa);
                    if (isShore[dst] && secRimByte > alphaByte) alphaByte = secRimByte;
                    basePixels[dst] = new Color32(pr, pg, pb, alphaByte);
                }
            }

            repaintedPixels += touched;
            states[sec] = new SectorState
            {
                Owner = owner,
                IsContested = isContested,
                IsSelected = isSelected,
                ContestedStamp = stamp,
                Painted = true,
            };
        }

        LastRepaintedSectors = repaintedSectors;
        LastSkippedSafeSectors = skippedSafe;
        LastRepaintedPixels = repaintedPixels;

        bool hasThreat = threat != null && threat.Hash != 0UL;
        ulong threatHash = hasThreat ? threat.Hash : 0UL;
        if (!anySectorDirty && !viewChanged && hasThreat == lastHadThreat && threatHash == lastThreatHash)
            return false;

        lastViewerSide = viewerSide;
        lastSatellite = satellite;
        lastOpacityQ = opacityQ;
        hasViewState = true;
        lastHadThreat = hasThreat;
        lastThreatHash = threatHash;

        Array.Copy(basePixels, outPixels, pixelCount);
        if (hasThreat)
            threat.Paint(outPixels, width, height, tiles.WorldX, tiles.WorldZ, opacity, satellite, pixelSector);
        return true;
    }

    private static int ComputeTownHash(int[] townSectors)
    {
        unchecked
        {
            int h = 17;
            for (int i = 0; i < townSectors.Length; i++)
                h = h * 31 + townSectors[i];
            return h;
        }
    }

    private static byte ToByteAlpha(float a) =>
        (byte)System.Math.Clamp((int)MathF.Round(a * 255f), 0, 255);
}
