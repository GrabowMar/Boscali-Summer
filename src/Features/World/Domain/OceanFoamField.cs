using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

// Single-channel residual whitecap foam memory grid. Anchor-aligned in world space so the
// texture stays centred near the active camera/sea anchor while foam is advected downwind.
internal sealed class OceanFoamField
{
    internal const int DefaultSize = 96;
    internal const int MinSize = 16;
    internal const int MaxSize = 128;
    internal const float DefaultCellMetres = 36f;
    internal const float MinCellMetres = 8f;
    internal const float MaxCellMetres = 128f;
    internal const int AnchorStepCells = 8;
    internal const float MaxStepS = 0.3f;

    private readonly int _size;
    private float _cellMetres;
    private float[] _cells;
    private float[] _scratch;
    private double _originX;
    private double _originZ;
    private bool _anchored;
    // No cell holds foam, the usual case in a calm sea: nothing to move, fade or upload.
    private bool _empty = true;
    private int _version;

    internal OceanFoamField(int size = DefaultSize, float cellMetres = DefaultCellMetres)
    {
        if (size < MinSize) size = MinSize;
        else if (size > MaxSize) size = MaxSize;

        if (!Scalar.IsFinite(cellMetres) || cellMetres <= 0f) cellMetres = DefaultCellMetres;
        _cellMetres = Scalar.Clamp(cellMetres, MinCellMetres, MaxCellMetres);
        _size = size;
        _cells = new float[size * size];
        _scratch = new float[size * size];
    }

    internal int Size => _size;
    internal int CellCount => _size * _size;
    internal float CellMetres => _cellMetres;
    internal float OriginX => (float)_originX;
    internal float OriginZ => (float)_originZ;
    internal double OriginXDouble => _originX;
    internal double OriginZDouble => _originZ;
    internal float GridAnchorSize => AnchorStepCells * _cellMetres;
    internal int Version => _version;

    internal float Get(int x, int z)
    {
        if ((uint)x >= (uint)_size || (uint)z >= (uint)_size) return 0f;
        return _cells[z * _size + x];
    }

    internal void CopyTo(float[] destination)
    {
        if (destination == null) return;
        int count = Math.Min(_cells.Length, destination.Length);
        Array.Copy(_cells, destination, count);
    }

    internal void CopyTo(byte[] destination)
    {
        if (destination == null) return;
        int count = Math.Min(_cells.Length, destination.Length);
        for (int i = 0; i < count; i++)
        {
            float raw = _cells[i];
            float v = Scalar.IsFinite(raw) ? Scalar.Clamp01(raw) : 0f;
            destination[i] = (byte)(v * 255f + 0.5f);
        }
    }

    internal bool TryWorldToCell(float worldX, float worldZ, out int x, out int z)
    {
        x = 0;
        z = 0;
        if (!_anchored || !Scalar.IsFinite(worldX) || !Scalar.IsFinite(worldZ)) return false;
        double rx = ((double)worldX - _originX) / _cellMetres;
        double rz = ((double)worldZ - _originZ) / _cellMetres;
        if (rx < 0.0 || rz < 0.0 || rx >= _size || rz >= _size) return false;
        x = (int)rx;
        z = (int)rz;
        return true;
    }

    internal void CellCenterWorld(int x, int z, out float worldX, out float worldZ)
    {
        worldX = (float)(_originX + (x + 0.5) * _cellMetres);
        worldZ = (float)(_originZ + (z + 0.5) * _cellMetres);
    }

    internal float Sample(float worldX, float worldZ) => SampleBilinear(worldX, worldZ);

    internal float SampleBilinear(float worldX, float worldZ)
    {
        if (!_anchored || !Scalar.IsFinite(worldX) || !Scalar.IsFinite(worldZ)) return 0f;
        double u = ((double)worldX - _originX) / _cellMetres - 0.5;
        double v = ((double)worldZ - _originZ) / _cellMetres - 0.5;
        return OceanFoamMath.SampleCellCoordinates(_cells, _size, u, v);
    }

    internal void BindAnchor(double anchorX, double anchorZ, float cellMetres = 0f)
    {
        double ax = SafeAnchor(anchorX);
        double az = SafeAnchor(anchorZ);
        bool cellChanged = false;
        if (Scalar.IsFinite(cellMetres) && cellMetres > 0f)
        {
            float next = Scalar.Clamp(cellMetres, MinCellMetres, MaxCellMetres);
            if (Math.Abs(next - _cellMetres) > 1e-4f)
            {
                _cellMetres = next;
                cellChanged = true;
            }
        }

        if (!_anchored || cellChanged)
        {
            ComputeOrigin(ax, az, _size, _cellMetres, out _originX, out _originZ);
            Array.Clear(_cells, 0, _cells.Length);
            Array.Clear(_scratch, 0, _scratch.Length);
            _empty = true;
            _anchored = true;
            _version++;
            return;
        }
        RebaseCore(ax, az);
    }

    internal void Rebase(double anchorX, double anchorZ)
    {
        double ax = SafeAnchor(anchorX);
        double az = SafeAnchor(anchorZ);
        if (!_anchored)
        {
            ComputeOrigin(ax, az, _size, _cellMetres, out _originX, out _originZ);
            Array.Clear(_cells, 0, _cells.Length);
            Array.Clear(_scratch, 0, _scratch.Length);
            _empty = true;
            _anchored = true;
            _version++;
            return;
        }
        RebaseCore(ax, az);
    }

    internal void InjectCell(int x, int z, float amount)
    {
        if ((uint)x >= (uint)_size || (uint)z >= (uint)_size) return;
        if (!Scalar.IsFinite(amount)) return;
        float a = Scalar.Clamp01(amount);
        if (a <= 0f) return;
        if (ApplyCellGrowth(x, z, a)) _version++;
    }

    internal void InjectAt(float worldX, float worldZ, float amount, float radiusMetres = 0f)
    {
        if (!_anchored || !Scalar.IsFinite(worldX) || !Scalar.IsFinite(worldZ) || !Scalar.IsFinite(amount)) return;
        float a = Scalar.Clamp01(amount);
        if (a <= 0f) return;
        float radius = Scalar.IsFinite(radiusMetres) ? Math.Max(0f, radiusMetres) : 0f;
        bool changed = false;

        if (radius <= _cellMetres * 0.01f)
        {
            double u = ((double)worldX - _originX) / _cellMetres - 0.5;
            double v = ((double)worldZ - _originZ) / _cellMetres - 0.5;
            if (u < -0.5 || u > _size - 0.5 || v < -0.5 || v > _size - 0.5) return;
            if (u < 0.0) u = 0.0; else if (u > _size - 1) u = _size - 1;
            if (v < 0.0) v = 0.0; else if (v > _size - 1) v = _size - 1;
            int x0 = (int)u;
            int z0 = (int)v;
            int x1 = x0 + 1 < _size ? x0 + 1 : _size - 1;
            int z1 = z0 + 1 < _size ? z0 + 1 : _size - 1;
            float fx = (float)(u - x0);
            float fz = (float)(v - z0);
            changed |= ApplyCellGrowth(x0, z0, a * (1f - fx) * (1f - fz));
            changed |= ApplyCellGrowth(x1, z0, a * fx * (1f - fz));
            changed |= ApplyCellGrowth(x0, z1, a * (1f - fx) * fz);
            changed |= ApplyCellGrowth(x1, z1, a * fx * fz);
            if (changed) _version++;
            return;
        }

        double inv = 1.0 / _cellMetres;
        double relMinX = ((double)worldX - radius - _originX) * inv - 0.5;
        double relMaxX = ((double)worldX + radius - _originX) * inv - 0.5;
        double relMinZ = ((double)worldZ - radius - _originZ) * inv - 0.5;
        double relMaxZ = ((double)worldZ + radius - _originZ) * inv - 0.5;
        if (relMaxX < 0.0 || relMaxZ < 0.0 || relMinX > _size - 1 || relMinZ > _size - 1) return;
        if (relMinX < 0.0) relMinX = 0.0;
        if (relMinZ < 0.0) relMinZ = 0.0;
        if (relMaxX > _size - 1) relMaxX = _size - 1;
        if (relMaxZ > _size - 1) relMaxZ = _size - 1;
        int minX = (int)relMinX, maxX = (int)relMaxX;
        int minZ = (int)relMinZ, maxZ = (int)relMaxZ;
        double r2 = (double)radius * radius;

        for (int z = minZ; z <= maxZ; z++)
        {
            double cz = _originZ + (z + 0.5) * _cellMetres - worldZ;
            for (int x = minX; x <= maxX; x++)
            {
                double cx = _originX + (x + 0.5) * _cellMetres - worldX;
                double d2 = cx * cx + cz * cz;
                if (d2 > r2) continue;
                float t = (float)(1.0 - Math.Sqrt(d2) / radius);
                float w = t * t * (3f - 2f * t);
                if (w <= 0f) continue;
                changed |= ApplyCellGrowth(x, z, a * w);
            }
        }
        if (changed) _version++;
    }

    internal void Advance(float dt, float windX, float windZ, float decayPerSecond = 0.1f)
    {
        if (_empty || !Scalar.IsFinite(dt)) return;
        float step = Scalar.Clamp(dt, 0f, MaxStepS);
        if (step <= 0f) return;

        float wx = Scalar.IsFinite(windX) ? windX : 0f;
        float wz = Scalar.IsFinite(windZ) ? windZ : 0f;
        float speed = (float)Math.Sqrt((double)wx * wx + (double)wz * wz);
        float driftSpeed = OceanFoamMath.DriftMetresPerSecond(speed);
        float driftX = 0f, driftZ = 0f;
        if (speed > 1e-5f && driftSpeed > 0f)
        {
            float k = driftSpeed / speed;
            driftX = wx * k;
            driftZ = wz * k;
        }
        float dxCells = driftX * step / _cellMetres;
        float dzCells = driftZ * step / _cellMetres;
        float decay = Scalar.IsFinite(decayPerSecond) ? Math.Max(0f, decayPerSecond) : 0f;
        float keep = (float)Math.Exp(-(double)decay * step);
        bool anyDrift = Math.Abs(dxCells) > 1e-7f || Math.Abs(dzCells) > 1e-7f;
        bool anyDecay = decay > 0f && keep < 0.999999f;
        if (!anyDrift && !anyDecay) return;

        if (anyDrift)
        {
            OceanFoamMath.AdvectBilinear(_cells, _scratch, _size, dxCells, dzCells);
            float[] tmp = _cells;
            _cells = _scratch;
            _scratch = tmp;
        }
        float most = 0f;
        for (int i = 0; i < _cells.Length; i++)
        {
            float cell = Scalar.Clamp01(_cells[i] * keep);
            _cells[i] = cell;
            if (cell > most) most = cell;
        }
        // Below half a step of the 8-bit texture.
        if (most < 1f / 512f) { Clear(); return; }
        _version++;
    }

    internal void Clear()
    {
        Array.Clear(_cells, 0, _cells.Length);
        Array.Clear(_scratch, 0, _scratch.Length);
        _empty = true;
        _version++;
    }

    private void RebaseCore(double anchorX, double anchorZ)
    {
        ComputeOrigin(anchorX, anchorZ, _size, _cellMetres, out double newOriginX, out double newOriginZ);
        if (Math.Abs(newOriginX - _originX) < 1e-6 && Math.Abs(newOriginZ - _originZ) < 1e-6) return;

        if (_empty)
        {
            _originX = newOriginX;
            _originZ = newOriginZ;
            return;
        }

        double span = _size * (double)_cellMetres;
        double dx = newOriginX - _originX;
        double dz = newOriginZ - _originZ;
        if (Math.Abs(dx) >= span - 1e-6 || Math.Abs(dz) >= span - 1e-6)
        {
            _originX = newOriginX;
            _originZ = newOriginZ;
            Array.Clear(_cells, 0, _cells.Length);
            Array.Clear(_scratch, 0, _scratch.Length);
            _empty = true;
            _version++;
            return;
        }

        OceanFoamMath.AdvectBilinear(_cells, _scratch, _size, (float)(-dx / _cellMetres), (float)(-dz / _cellMetres));
        _originX = newOriginX;
        _originZ = newOriginZ;
        float[] tmp = _cells;
        _cells = _scratch;
        _scratch = tmp;
        _version++;
    }

    private bool ApplyCellGrowth(int x, int z, float amount)
    {
        float a = Scalar.Clamp01(amount);
        if (a <= 0f) return false;
        int index = z * _size + x;
        float prev = _cells[index];
        if (!Scalar.IsFinite(prev) || prev < 0f) prev = 0f;
        if (prev >= 1f) return false;
        float next = prev + (1f - prev) * a;
        if (next > 1f) next = 1f;
        if (next <= prev) return false;
        _cells[index] = next;
        _empty = false;
        return true;
    }

    private static void ComputeOrigin(double anchorX, double anchorZ, int size, float cellMetres,
        out double originX, out double originZ)
    {
        double step = AnchorStepCells * (double)cellMetres;
        double half = 0.5 * size * (double)cellMetres;
        originX = Math.Floor((anchorX - half) / step) * step;
        originZ = Math.Floor((anchorZ - half) / step) * step;
    }

    private static double SafeAnchor(double value) =>
        double.IsNaN(value) || double.IsInfinity(value) ? 0.0 : value;
}

/// <summary>
/// Pure maths for whitecaps by wind speed: when a wave breaks, how much foam it makes, how fast foam drifts and fades, and
/// shifting a foam grid.
/// </summary>
internal static class OceanFoamMath
{
    private static readonly float[] DecayWind = { 5f, 8.5f, 14f, 18f, 24f };
    private static readonly float[] DecayRate = { 0.3f, 0.1f, 0.075f, 0.058f, 0.05f };
    private static readonly float[] ZWind = { 3f, 5f, 8.5f, 11f, 15f, 21f, 28f };
    private static readonly float[] ZValue = { 3.2f, 2.62f, 2.16f, 1.97f, 1.69f, 1.22f, 0.52f };

    internal static float Growth(float current, float source, float dt, float growRate = 1.5f, float decayPerSecond = 0.1f)
    {
        float cur = Scalar.IsFinite(current) ? Scalar.Clamp01(current) : 0f;
        float src = Scalar.IsFinite(source) ? Scalar.Clamp01(source) : 0f;
        float step = Scalar.IsFinite(dt) ? Math.Max(0f, dt) : 0f;
        if (step <= 0f) return cur;
        float rate = Scalar.IsFinite(growRate) ? Math.Max(0f, growRate) : 0f;
        float decay = Scalar.IsFinite(decayPerSecond) ? Math.Max(0f, decayPerSecond) : 0f;
        float kept = cur * (float)Math.Exp(-(double)decay * step);
        float grown = kept + (1f - cur) * src * rate * step;
        return Scalar.Clamp01(grown);
    }

    internal static float DriftMetresPerSecond(float windSpeed)
    {
        if (!Scalar.IsFinite(windSpeed) || windSpeed <= 0f) return 0f;
        return 0.035f * Scalar.Clamp(windSpeed, 0f, 40f);
    }

    internal static float DecayForWind(float wind)
    {
        if (!Scalar.IsFinite(wind)) return 0.1f;
        return SampleTable(wind, DecayWind, DecayRate);
    }

    internal static float ZFactorForWind(float wind)
    {
        if (!Scalar.IsFinite(wind)) return 2.16f;
        return SampleTable(wind, ZWind, ZValue);
    }

    internal static float ThresholdForWind(float wind) => 0.010f * ZFactorForWind(wind);

    internal static float WhitecapLevel(float wind)
    {
        if (!Scalar.IsFinite(wind) || wind <= 0f) return 0f;
        double u = Math.Min((double)wind, 40.0);
        double coverage = 4.5e-6 * Math.Pow(u, 3.45);
        return (float)Math.Min(0.48, coverage);
    }

    // Returns a saturating 0..1 breaker source drive from local band slope variance; higher
    // choppiness and wind lower the critical slope variance and raise whitecap coverage.
    internal static float BreakerThreshold(float bandSlopeVariance, float choppiness, float wind)
    {
        if (!Scalar.IsFinite(bandSlopeVariance)) return 0f;
        float variance = Math.Max(0f, bandSlopeVariance);
        float chop = Scalar.IsFinite(choppiness) ? Scalar.Clamp01(choppiness) : 0f;
        float threshold = ThresholdForWind(wind) * (1f - 0.30f * chop);
        if (threshold < 0.0005f) threshold = 0.0005f;
        float excess = variance - threshold;
        if (excess <= 0f) return 0f;
        float drive = excess / (threshold * 2f + 1e-5f);
        return Scalar.Clamp01(drive) * WhitecapLevel(wind);
    }

    internal static void AdvectBilinear(float[] src, float[] dst, int size, float dxCells, float dzCells)
    {
        if (src == null || dst == null || size <= 0) return;
        int count = size * size;
        if (src.Length < count || dst.Length < count || ReferenceEquals(src, dst)) return;
        if (!Scalar.IsFinite(dxCells)) dxCells = 0f;
        if (!Scalar.IsFinite(dzCells)) dzCells = 0f;
        // The shift is the same everywhere, so away from the rim every cell uses one set of weights.
        int stepX = (int)Math.Floor(-dxCells), stepZ = (int)Math.Floor(-dzCells);
        float fx = -dxCells - stepX, fz = -dzCells - stepZ;
        int firstX = Math.Max(0, -stepX), endX = Math.Min(size, size - 1 - stepX);
        for (int z = 0; z < size; z++)
        {
            int row = z * size, fromZ = z + stepZ;
            bool inside = fromZ >= 0 && fromZ < size - 1 && firstX < endX;
            for (int x = 0; x < size; x++)
            {
                if (inside && x == firstX)
                {
                    for (int from = fromZ * size + x + stepX; x < endX; x++, from++)
                    {
                        float a = src[from] + (src[from + 1] - src[from]) * fx;
                        float b = src[from + size] + (src[from + size + 1] - src[from + size]) * fx;
                        dst[row + x] = a + (b - a) * fz;
                    }
                    if (x == size) break;
                }
                dst[row + x] = SampleCellCoordinates(src, size, x - (double)dxCells, z - (double)dzCells);
            }
        }
    }

    private static float SampleTable(float value, float[] xs, float[] ys)
    {
        int n = xs.Length;
        if (value <= xs[0]) return ys[0];
        if (value >= xs[n - 1]) return ys[n - 1];
        for (int i = 1; i < n; i++)
        {
            if (value <= xs[i])
            {
                float span = xs[i] - xs[i - 1];
                float t = span > 0f ? (value - xs[i - 1]) / span : 0f;
                return ys[i - 1] + (ys[i] - ys[i - 1]) * t;
            }
        }
        return ys[n - 1];
    }

    internal static float SampleCellCoordinates(float[] grid, int size, double u, double v)
    {
        if (!(u >= -0.5 && u <= size - 0.5 && v >= -0.5 && v <= size - 0.5)) return 0f;
        if (u < 0.0) u = 0.0; else if (u > size - 1) u = size - 1;
        if (v < 0.0) v = 0.0; else if (v > size - 1) v = size - 1;
        int x0 = (int)u;
        int z0 = (int)v;
        int x1 = x0 + 1 < size ? x0 + 1 : size - 1;
        int z1 = z0 + 1 < size ? z0 + 1 : size - 1;
        float fx = (float)(u - x0);
        float fz = (float)(v - z0);
        int row0 = z0 * size;
        int row1 = z1 * size;
        float a = grid[row0 + x0] + (grid[row0 + x1] - grid[row0 + x0]) * fx;
        float b = grid[row1 + x0] + (grid[row1 + x1] - grid[row1 + x0]) * fx;
        float result = a + (b - a) * fz;
        return Scalar.IsFinite(result) ? Scalar.Clamp01(result) : 0f;
    }
}
