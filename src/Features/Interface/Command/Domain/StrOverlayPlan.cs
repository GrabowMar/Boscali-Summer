using System;

namespace BoscaliSummer.Features.Command.Domain
{
    internal enum StrShape : byte { Ring, DashedRing, Arrow, DashedArrow, DashedLine, Diamond, DiamondSolid, Hex, Box, Cross, Notch, Offensive }

    internal delegate bool StrStartFinder(float fixX, float fixZ, out float startX, out float startZ);

    internal struct StrPrim
    {
        public StrShape Shape;
        public StrInkRole Ink;
        public StrItemId Id;

        public float X, Z, X2, Z2;

        public float RadiusMetres;

        public bool Pulse, Selected, Hollow;
    }

    internal enum StrTagKind : byte { Effort, Proposal, Front, Sortie, Post }

    internal struct StrTagSpec
    {
        public StrItemId Id;
        public StrTagKind Kind;

        public float X, Z;

        public string Text, Sub;
        public StrInkRole Ink;

        public string Note;

        public float Value, Trend;

        public bool Ghost, Hot, Selected;
    }

    internal struct StrLegendEntry { public string Label; public StrShape Shape; public StrInkRole Ink; }

    internal sealed class StrOverlayPlan
    {
        public const int MaxPrims = 48, MaxTags = 24, MaxLegend = 10;

        public readonly StrPrim[] Prims = new StrPrim[MaxPrims];
        public int PrimCount;
        public readonly StrTagSpec[] Tags = new StrTagSpec[MaxTags];
        public int TagCount;
        public readonly StrLegendEntry[] Legend = new StrLegendEntry[MaxLegend];
        public int LegendCount;

        private const int EffortSlot = 0, FrontSlots = 1, ProposalSlots = 9, PostSlots = 17, EffortNote = MaxTags * 2 - 2;
        private readonly string[] joinA = new string[MaxTags * 2], joinB = new string[MaxTags * 2], joinSep = new string[MaxTags * 2], joinOut = new string[MaxTags * 2];

        private static readonly string[] LegendLabels =
        {
            "FRONT", "OPERATION AXIS", "OBJECTIVE", "ASSIGNED GROUP", "WAVE ROUTE", "PROPOSAL",
            "SORTIE OFFERED", "SORTIE ACCEPTED", "STRIKE TARGET", "NOTCH = HOSTILE SHARE",
        };
        private const int NotchEntry = 9;
        private readonly bool[] legendSeen = new bool[MaxLegend];
        private readonly StrInkRole[] legendInk = new StrInkRole[MaxLegend];
        private readonly StrShape[] legendShape = new StrShape[MaxLegend];
        private StrStartFinder finder;

        public const float MinimumAxisMetres = 3000f;

        public static StrLayers LayerOf(StrItemKind kind)
        {
            switch (kind)
            {
                case StrItemKind.Front: return StrLayers.Fronts;
                case StrItemKind.Effort:
                case StrItemKind.Proposal: return StrLayers.Operation;
                case StrItemKind.Sortie:
                case StrItemKind.Post: return StrLayers.Sorties;
                default: return StrLayers.None;
            }
        }

        public static void Build(StrOverlayPlan into, StrViewModel vm, StrLayers layers, StrStartFinder start = null)
        {
            if (into == null) return;
            into.PrimCount = into.TagCount = into.LegendCount = 0;
            if (vm == null || layers == StrLayers.None) return;
            into.finder = start;
            into.Fill(vm, layers);
            into.finder = null;
        }

        private void Fill(StrViewModel vm, StrLayers layers)
        {
            bool fronts = (layers & StrLayers.Fronts) != 0, op = (layers & StrLayers.Operation) != 0, sorties = (layers & StrLayers.Sorties) != 0;
            StrEffortView e = vm.Effort;
            bool ghost = e != null && e.Live;
            bool live = ghost && Finite(e.X, e.Z);

            if (op && live)
                AddTag(StrTagKind.Effort, e.Id, e.X, e.Z, Join(EffortSlot * 2, e.Tag, " ", e.KindText), Join(EffortSlot * 2 + 1, e.FrontTag, " ", e.Name),
                       StrInkRole.Effort, Unit(e.Pressure), Unit(e.Trend), false, vm, Join(EffortNote, e.PressureText, HostileSep, e.TrendText));

            if (fronts)
            {
                int n = Limit(vm.FrontCount, vm.Fronts);
                for (int i = 0; i < n; i++)
                {
                    StrFrontRow r = vm.Fronts[i];
                    if (r == null || !Finite(r.X, r.Z)) continue;
                    AddPrim(StrShape.Cross, r.Ink, r.Id, r.X, r.Z, 0f, 0f, 0f, false);
                    AddTag(StrTagKind.Front, r.Id, r.X, r.Z, Join((FrontSlots + i) * 2, r.Tag, " ", r.Name),
                           r.Observed ? Join((FrontSlots + i) * 2 + 1, r.PressureText, HostileSep, r.TrendText) : r.StatusText,
                           r.Ink, Unit(r.Pressure), Unit(r.Trend), false, vm);
                }
            }

            if (op && live)
            {
                if (AxisStart(e, finder, out float sx, out float sz)) AddPrim(StrShape.Offensive, StrInkRole.Effort, e.Id, sx, sz, e.X, e.Z, 0f, e.Advancing);
                else if (Radius(e.Radius) > 0f) AddPrim(StrShape.DashedRing, StrInkRole.Effort, e.Id, e.X, e.Z, 0f, 0f, e.Radius, false);
                int marks = e.Marks == null ? 0 : Math.Min(e.MarkCount, e.Marks.Length);
                for (int k = 0; k < marks; k++)
                    if (Finite(e.Marks[k].X, e.Marks[k].Z)) AddPrim(StrShape.Box, StrInkRole.Effort, e.Id, e.Marks[k].X, e.Marks[k].Z, 0f, 0f, 0f, false);
                StrWaveView w = vm.Wave;
                if (w != null && w.Present && w.DepotKnown && Finite(w.DepotX, w.DepotZ))
                    AddPrim(StrShape.DashedLine, StrInkRole.Wave, e.Id, w.DepotX, w.DepotZ, e.X, e.Z, 0f, false);
            }

            if (op)
            {
                int n = Limit(vm.ProposalCount, vm.Proposals);
                for (int i = 0; i < n; i++)
                {
                    StrProposalRow p = vm.Proposals[i];
                    if (p == null || !Finite(p.X, p.Z)) continue;
                    bool hot = Is(vm.HoverId, p.Id), chosen = Is(vm.SelectedId, p.Id);
                    StrInkRole ink = ghost && !hot && !chosen ? StrInkRole.Muted : StrInkRole.Effort;
                    if (finder != null && finder(p.X, p.Z, out float px0, out float pz0) && Finite(px0, pz0))
                        AddPrim(StrShape.Offensive, ink, p.Id, px0, pz0, p.X, p.Z, 0f, false, false, !hot && !chosen);
                    else if (Radius(p.Radius) > 0f) AddPrim(hot || chosen ? StrShape.Ring : StrShape.DashedRing, ink, p.Id, p.X, p.Z, 0f, 0f, p.Radius, false);
                    AddTag(StrTagKind.Proposal, p.Id, p.X, p.Z, Join((ProposalSlots + i) * 2, p.Tag, " ", p.KindText), p.Name, ink, float.NaN, float.NaN, ghost, vm);
                }
            }

            if (sorties)
            {
                int n = Limit(vm.SortieCount, vm.Sorties);
                for (int i = 0; i < n; i++)
                {
                    StrSortieRow s = vm.Sorties[i];
                    if (s == null || !s.SiteKnown || !Finite(s.X, s.Z) || (!s.Offered && !s.Active)) continue;
                    StrInkRole ink = s.Offered ? StrInkRole.Offered : StrInkRole.Effort;
                    AddPrim(s.Offered ? StrShape.Diamond : StrShape.DiamondSolid, ink, s.Id, s.X, s.Z, 0f, 0f, 0f, false);
                    if (Radius(s.Radius) > 0f) AddPrim(s.Offered ? StrShape.DashedRing : StrShape.Ring, ink, s.Id, s.X, s.Z, 0f, 0f, s.Radius, false);
                    AddTag(StrTagKind.Sortie, s.Id, s.X, s.Z, s.Tag, s.Title, ink, float.NaN, float.NaN, false, vm);
                }

                n = Limit(vm.PostCount, vm.Posts);
                for (int i = 0; i < n; i++)
                {
                    StrPostRow p = vm.Posts[i];
                    if (p == null || !Finite(p.X, p.Z)) continue;
                    AddPrim(StrShape.Hex, StrInkRole.Strike, p.Id, p.X, p.Z, 0f, 0f, 0f, false);
                    StrSortieRow ticket = p.Ticket.IsNone || vm.Sorties == null ? null : StrGate.Sortie(vm, p.Ticket);
                    int slot = (PostSlots + i) * 2;
                    AddTag(StrTagKind.Post, p.Id, p.X, p.Z,
                           ticket != null ? Join(slot, ticket.Tag, " ", "STRIKE") : p.Name,
                           ticket != null ? Join(slot + 1, p.Name, StrWords.Dot, p.BountyText) : p.BountyText,
                           StrInkRole.Strike, float.NaN, float.NaN, false, vm);
                }
            }

            StrItemId sel = vm.SelectedId;
            if (!sel.IsNone && (layers & LayerOf(sel.Kind)) != 0 && Resolve(vm, sel, out float hx, out float hz, out float hr))
                AddPrim(StrShape.Ring, StrInkRole.Effort, sel, hx, hz, 0f, 0f, HasArrow(sel) ? 0f : hr, false, true);

            BuildLegend();
        }

        private static bool AxisStart(StrEffortView e, StrStartFinder finder, out float sx, out float sz)
        {
            if (Finite(e.OriginX, e.OriginZ) && Dist2(e.OriginX - e.X, e.OriginZ - e.Z) >= MinimumAxisMetres * MinimumAxisMetres)
            { sx = e.OriginX; sz = e.OriginZ; return true; }
            if (finder != null && finder(e.X, e.Z, out float fx, out float fz) && Finite(fx, fz) && Dist2(fx - e.X, fz - e.Z) >= 1f) { sx = fx; sz = fz; return true; }
            return OwnStart(e, out sx, out sz);
        }

        private static float Dist2(float dx, float dz) => dx * dx + dz * dz;

        private bool HasArrow(StrItemId id)
        {
            for (int i = 0; i < PrimCount; i++) if (Prims[i].Shape == StrShape.Offensive && Prims[i].Id == id) return true;
            return false;
        }

        private static bool OwnStart(StrEffortView e, out float sx, out float sz)
        {
            sx = sz = 0f;
            float best = float.MaxValue, r = Radius(e.Radius);
            bool found = false;
            int marks = e.Marks == null ? 0 : Math.Min(e.MarkCount, e.Marks.Length);
            for (int k = 0; k < marks; k++)
            {
                if (!Finite(e.Marks[k].X, e.Marks[k].Z)) continue;
                float dx = e.Marks[k].X - e.X, dz = e.Marks[k].Z - e.Z, d2 = dx * dx + dz * dz;
                if (!(d2 > r * r) || !(d2 < best)) continue;
                best = d2; sx = e.Marks[k].X; sz = e.Marks[k].Z; found = true;
            }
            if (found) return true;
            if (!Finite(e.OriginX, e.OriginZ)) return false;
            float ox = e.OriginX - e.X, oz = e.OriginZ - e.Z;
            if (!(ox * ox + oz * oz >= 1f)) return false;
            sx = e.OriginX; sz = e.OriginZ;
            return true;
        }

        private static bool Resolve(StrViewModel vm, StrItemId id, out float x, out float z, out float radius)
        {
            x = z = radius = 0f;
            switch (id.Kind)
            {
                case StrItemKind.Effort:
                {
                    StrEffortView e = vm.Effort;
                    if (e == null || !e.Live || e.Id != id || !Finite(e.X, e.Z)) return false;
                    x = e.X; z = e.Z; radius = Radius(e.Radius);
                    return true;
                }
                case StrItemKind.Proposal:
                {
                    StrProposalRow p = vm.Proposals == null ? null : StrGate.Proposal(vm, id);
                    if (p == null || !Finite(p.X, p.Z)) return false;
                    x = p.X; z = p.Z; radius = Radius(p.Radius);
                    return true;
                }
                case StrItemKind.Front:
                    for (int i = 0; vm.Fronts != null && i < Limit(vm.FrontCount, vm.Fronts); i++)
                        if (vm.Fronts[i] != null && vm.Fronts[i].Id == id) { x = vm.Fronts[i].X; z = vm.Fronts[i].Z; return Finite(x, z); }
                    return false;
                case StrItemKind.Sortie:
                {
                    StrSortieRow s = vm.Sorties == null ? null : StrGate.Sortie(vm, id);
                    if (s == null || !s.SiteKnown || !Finite(s.X, s.Z) || (!s.Offered && !s.Active)) return false;
                    x = s.X; z = s.Z; radius = Radius(s.Radius);
                    return true;
                }
                case StrItemKind.Post:
                    for (int i = 0; vm.Posts != null && i < Limit(vm.PostCount, vm.Posts); i++)
                        if (vm.Posts[i] != null && vm.Posts[i].Id == id) { x = vm.Posts[i].X; z = vm.Posts[i].Z; return Finite(x, z); }
                    return false;
                default:
                    return false;
            }
        }

        private void AddPrim(StrShape shape, StrInkRole ink, StrItemId id, float x, float z, float x2, float z2, float radius, bool pulse, bool selected = false, bool hollow = false)
        {
            if (PrimCount >= MaxPrims) return;
            if ((shape == StrShape.DashedLine || shape == StrShape.DashedArrow || shape == StrShape.Arrow || shape == StrShape.Offensive) && x == x2 && z == z2) return;
            Prims[PrimCount++] = new StrPrim { Shape = shape, Ink = ink, Id = id, X = x, Z = z, X2 = x2, Z2 = z2, RadiusMetres = radius, Pulse = pulse, Selected = selected, Hollow = hollow };
        }

        private void AddTag(StrTagKind kind, StrItemId id, float x, float z, string text, string sub, StrInkRole ink, float value, float trend, bool ghost, StrViewModel vm, string note = "")
        {
            if (TagCount >= MaxTags) return;
            Tags[TagCount++] = new StrTagSpec
            {
                Id = id, Kind = kind, X = x, Z = z, Text = text ?? "", Sub = sub ?? "", Note = note ?? "", Ink = ink, Value = value, Trend = trend,
                Ghost = ghost, Hot = Is(vm.HoverId, id), Selected = Is(vm.SelectedId, id),
            };
        }

        private static readonly string HostileSep = " HOSTILE" + StrWords.Dot;

        private string Join(int slot, string a, string sep, string b)
        {
            if (string.IsNullOrEmpty(a)) return b ?? "";
            if (string.IsNullOrEmpty(b)) return a;
            if (slot >= joinOut.Length) return a + sep + b;
            if (ReferenceEquals(a, joinA[slot]) && ReferenceEquals(b, joinB[slot]) && ReferenceEquals(sep, joinSep[slot])) return joinOut[slot];
            joinA[slot] = a; joinB[slot] = b; joinSep[slot] = sep;
            return joinOut[slot] = a + sep + b;
        }

        private void BuildLegend()
        {
            Array.Clear(legendSeen, 0, legendSeen.Length);
            for (int i = 0; i < PrimCount; i++)
            {
                int at = LegendSlot(in Prims[i]);
                if (at < 0 || legendSeen[at]) continue;
                legendSeen[at] = true; legendInk[at] = Prims[i].Ink; legendShape[at] = Prims[i].Shape;
            }
            for (int i = 0; i < TagCount && !legendSeen[NotchEntry]; i++)
                if (float.IsFinite(Tags[i].Value)) { legendSeen[NotchEntry] = true; legendInk[NotchEntry] = StrInkRole.Hostile; legendShape[NotchEntry] = StrShape.Notch; }
            for (int i = 0; i < MaxLegend; i++)
                if (legendSeen[i]) Legend[LegendCount++] = new StrLegendEntry { Label = LegendLabels[i], Shape = legendShape[i], Ink = legendInk[i] };
        }

        private static int LegendSlot(in StrPrim p)
        {
            if (p.Selected) return -1;
            switch (p.Shape)
            {
                case StrShape.Cross: return 0;
                case StrShape.Arrow:
                case StrShape.DashedArrow: return 1;
                case StrShape.Offensive: return p.Id.Kind == StrItemKind.Proposal ? 5 : 1;
                case StrShape.DashedRing:
                case StrShape.Ring: return p.Id.Kind == StrItemKind.Effort ? 2 : p.Id.Kind == StrItemKind.Proposal ? 5 : -1;
                case StrShape.Box: return 3;
                case StrShape.DashedLine: return 4;
                case StrShape.Diamond: return 6;
                case StrShape.DiamondSolid: return 7;
                case StrShape.Hex: return 8;
                default: return -1;
            }
        }

        private static int Limit(int count, Array rows) => rows == null ? 0 : Math.Max(0, Math.Min(count, rows.Length));

        private static bool Is(StrItemId held, StrItemId id) => !id.IsNone && held == id;

        private static bool Finite(float x, float z) => float.IsFinite(x) && float.IsFinite(z);

        private static float Unit(float v) => float.IsFinite(v) ? v : float.NaN;

        private static float Radius(float r) => float.IsFinite(r) && r > 0f ? r : 0f;
    }

    internal static class StrArrowStart
    {
        public const int Rays = 16;
        public const float Reach = 30000f, MinimumDepth = 3000f, RearMinimum = 4000f, RearMaximum = 8000f;

        public static bool Find(Func<float, float, int> side, float fixX, float fixZ, float step, out float sx, out float sz)
        {
            sx = sz = 0f;
            if (side == null || !float.IsFinite(fixX) || !float.IsFinite(fixZ) || !(step > 1f)) return false;
            bool ours = side(fixX, fixZ) > 0;
            float best = float.MaxValue, bx = 0f, bz = 0f;
            for (int r = 0; r < Rays; r++)
            {
                double a = 2.0 * Math.PI * r / Rays;
                float ux = (float)Math.Cos(a), uz = (float)Math.Sin(a);
                for (float d = step; d <= Reach && d < best; d += step)
                {
                    int s = side(fixX + ux * d, fixZ + uz * d);
                    if (ours ? s >= 0 : s <= 0) continue;
                    best = d; bx = ux; bz = uz;
                    break;
                }
            }
            if (best == float.MaxValue) return false;
            if (ours)
            {
                float back = Math.Max(RearMinimum, Math.Min(best, RearMaximum));
                sx = fixX - bx * back; sz = fixZ - bz * back;
                return true;
            }
            float depth = best + Math.Max(MinimumDepth, best * 0.5f);
            for (float d = depth; d > best; d -= step)
                if (side(fixX + bx * d, fixZ + bz * d) > 0) { depth = d; break; }
            if (side(fixX + bx * depth, fixZ + bz * depth) <= 0) depth = best;
            sx = fixX + bx * depth; sz = fixZ + bz * depth;
            return true;
        }

        public const float GarrisonRadius = 1500f, GarrisonNearest = 2000f, GarrisonFalloff = 5000f;

        public static bool Garrison(float[] xs, float[] zs, int count, Func<float, float, int> side, float fixX, float fixZ, out float sx, out float sz)
        {
            sx = sz = 0f;
            if (xs == null || zs == null || !float.IsFinite(fixX) || !float.IsFinite(fixZ)) return false;
            count = Math.Min(count, Math.Min(xs.Length, zs.Length));
            float bestScore = 0f;
            int best = -1;

            for (int i = 0; i < count; i++)
            {
                float dx = xs[i] - fixX, dz = zs[i] - fixZ, d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (!(d >= GarrisonNearest && d <= Reach) || side != null && side(xs[i], zs[i]) < 0) continue;
                int near = 0;
                for (int j = 0; j < count; j++)
                {
                    float ex = xs[j] - xs[i], ez = zs[j] - zs[i];
                    if (ex * ex + ez * ez <= GarrisonRadius * GarrisonRadius) near++;
                }
                float score = near / (1f + d / GarrisonFalloff);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            if (best < 0) return false;
            double cx = 0, cz = 0;
            int n = 0;
            for (int j = 0; j < count; j++)
            {
                float ex = xs[j] - xs[best], ez = zs[j] - zs[best];
                if (ex * ex + ez * ez > GarrisonRadius * GarrisonRadius) continue;
                cx += xs[j]; cz += zs[j]; n++;
            }
            sx = (float)(cx / n); sz = (float)(cz / n);
            return true;
        }
    }
}
