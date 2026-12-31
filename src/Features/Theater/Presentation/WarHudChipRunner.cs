using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// 1-line cockpit HUD Objective Chip rendered directly via <see cref="GlassPen"/> on <see cref="HudLayer.Data"/>
/// (top-right safe corner, with flat screen-canvas fallback when 3D PhysicalHUD is unavailable).
/// Never uses HudBus.Acquire / HudBoard, which are inactive in 0.35 3D HUD mode.
/// </summary>
internal sealed class WarHudChipRunner : ISceneService
{
    internal const float IntervalSeconds = 0.50f;
    private const int MaxChars = 34;
    private const float MarginRight = 24f;
    private const float MarginTop = 24f;
    private const float ChipHeight = 30f;
    private const float PadX = 10f;

    private readonly char[] buffer = new char[48];
    private int bufferLen;

    private GlassPen visorPen;
    private AvHudHost flatHost;
    private GlassPen flatPen;

    private float nextSampleAt;
    private bool hasContent;
    private ScopeTone chipTone = ScopeTone.Hi;
    private int drawnHash;
    private ScopeTone drawnTone;
    private float drawnViewW = -1f;
    private float drawnScale = -1f;
    private bool drawnFlat;

    internal void Tick()
    {
        if (Application.isBatchMode)
        {
            HideAll();
            return;
        }

        Aircraft ac = null;
        bool allowed = !ForeignMods.HudOverlaysYielded &&
                       CockpitOverlayGate.NotSuppressed() &&
                       WarState.Available &&
                       GameAccess.TryGetLiveLocalAircraft(out ac) &&
                       ac != null;

        if (!allowed)
        {
            HideAll();
            return;
        }

        float now = Time.unscaledTime;
        if (now >= nextSampleAt)
        {
            nextSampleAt = now + IntervalSeconds;
            SampleChip(ac);
        }

        if (!hasContent || bufferLen <= 0)
        {
            HideAll();
            return;
        }

        bool visorOk = HudLayer.Ensure() && GlassPen.Ready(ref visorPen, HudLayer.Data, "WarObjChip");
        GlassPen activePen;
        bool flatMode;
        if (visorOk)
        {
            if (flatPen != null && flatPen.Alive) flatPen.Show(0f);
            activePen = visorPen;
            flatMode = false;
        }
        else
        {
            EnsureFlatFallback();
            if (visorPen != null && visorPen.Alive) visorPen.Show(0f);
            activePen = flatPen;
            flatMode = true;
        }

        if (activePen == null || !activePen.Alive) return;

        Vector2 view = flatMode ? new Vector2(Screen.width, Screen.height) : HudGlass.View;
        float k = flatMode ? Mathf.Clamp(Screen.height / 1080f, 0.75f, 2f) : HudGlass.K;
        if (view.x <= 1f || k <= 0.01f) return;

        int hash = HashBuffer();
        bool dirty = hash != drawnHash ||
                     chipTone != drawnTone ||
                     Mathf.Abs(view.x - drawnViewW) > 0.5f ||
                     Mathf.Abs(k - drawnScale) > 0.005f ||
                     flatMode != drawnFlat;

        activePen.Show(1f);
        if (!dirty) return;

        drawnHash = hash;
        drawnTone = chipTone;
        drawnViewW = view.x;
        drawnScale = k;
        drawnFlat = flatMode;

        var textSpan = new ReadOnlySpan<char>(buffer, 0, bufferLen);
        float textW = activePen.Width(bufferLen, GlassType.Label);
        float chipW = textW + PadX * 2f + 4f;
        float x = view.x - MarginRight * k - chipW * k;
        float y = MarginTop * k;

        if (flatMode)
        {
            RectTransform rt = activePen.Root;
            rt.anchoredPosition = new Vector2(x - view.x * 0.5f, view.y * 0.5f - y);
            rt.localScale = new Vector3(k, k, 1f);
        }
        else
        {
            activePen.Place(x, y, k);
        }

        activePen.Begin();
        activePen.Halo = false;
        activePen.Strip(0f, 0f, chipW, ChipHeight, 0.86f);
        activePen.Fill(0f, 0f, 3f, ChipHeight, chipTone, 1f);
        activePen.Text(textSpan, PadX + 2f, ChipHeight * 0.5f, GlassType.Label, chipTone, HudAlign.Left, 1f);
        activePen.End();
    }

    public void ResetForScene()
    {
        nextSampleAt = 0f;
        hasContent = false;
        bufferLen = 0;
        drawnHash = 0;
        drawnViewW = -1f;
        drawnScale = -1f;
        if (visorPen != null) { visorPen.Destroy(); visorPen = null; }
        if (flatPen != null) { flatPen.Destroy(); flatPen = null; }
        if (flatHost != null && flatHost.Root != null) UnityEngine.Object.Destroy(flatHost.Root);
        flatHost = null;
    }

    private void EnsureFlatFallback()
    {
        if (flatHost == null || flatHost.Root == null)
        {
            flatHost = AvHudHost.Create("BoscaliWarChipFlat", null, 50, tmpChannels: true);
        }
        if (flatHost != null && flatHost.Data != null)
        {
            GlassPen.Ready(ref flatPen, flatHost.Data, "WarObjChipFlat", default, flat: true);
        }
    }

    private void HideAll()
    {
        if (visorPen != null && visorPen.Alive) visorPen.Show(0f);
        if (flatPen != null && flatPen.Alive) flatPen.Show(0f);
    }

    private void SampleChip(Aircraft ac)
    {
        hasContent = false;
        bufferLen = 0;

        byte localSide = WarState.LocalSide;
        if (localSide == 0) return;

        WarSnapshotView snap = WarState.ViewerSnapshot;
        GlobalPosition pos = ac.GlobalPosition();
        bool airborne = ac.radarAlt > 5f;

        // Priority 1: Active accepted pilot contract.
        IReadOnlyList<WarContractView> contracts = snap.Contracts;
        if (contracts != null)
        {
            int activeIdx = -1;
            for (int i = 0; i < contracts.Count; i++)
            {
                WarContractView c = contracts[i];
                if (c.Side == localSide && c.Status == WarContractStatus.Active)
                {
                    activeIdx = i;
                    break;
                }
            }

            if (activeIdx >= 0)
            {
                WarContractView c = contracts[activeIdx];
                string secName = ResolveSectorName(in snap, c.SectorId, c.TargetZoneId, c.TargetName);
                string tag = ContractShortTag(c.Kind);

                WriteReset();
                WriteAscii("OBJ: ");
                WriteAscii(tag);
                WriteAscii(" ");
                WriteUpperClipped(secName, airborne ? 11 : 16);
                if (airborne)
                {
                    float distKm = Scalar.Distance2D(pos.x, pos.z, c.X, c.Z) * 0.001f;
                    WriteAscii(" - ");
                    WriteFixed1(distKm);
                    WriteAscii(" KM");
                }
                else
                {
                    WriteAscii(" - ACT");
                }
                chipTone = ScopeTone.Hi;
                hasContent = true;
                return;
            }
        }

        // Priority 2: Hottest contested Sector.
        IReadOnlyList<WarSectorView> sectors = snap.Sectors;
        if (sectors != null)
        {
            int hotIdx = -1;
            float hotScore = -1f;
            for (int i = 0; i < sectors.Count; i++)
            {
                WarSectorView s = sectors[i];
                if (!s.IsContested) continue;
                float score = s.CaptureProgress01 + (s.Owner == localSide ? 1.5f : 0f);
                if (score > hotScore)
                {
                    hotScore = score;
                    hotIdx = i;
                }
            }

            if (hotIdx >= 0)
            {
                WarSectorView s = sectors[hotIdx];
                int pct = Mathf.Clamp(Mathf.RoundToInt(s.CaptureProgress01 * 100f), 0, 100);
                bool losingOwned = s.Owner == localSide && s.ContenderOwner != 0 && s.ContenderOwner != localSide;
                byte tagSide = s.ContenderOwner != 0 ? s.ContenderOwner : s.Owner;
                string sideTag = tagSide == 0 ? "NEU" : tagSide == localSide ? "BLU" : "RED";

                WriteReset();
                WriteAscii("CONT: ");
                if (pct <= 0)
                {
                    WriteUpperClipped(s.Name, 24);
                }
                else
                {
                    WriteUpperClipped(s.Name, 14);
                    WriteAscii(" - ");
                    WriteInt(pct);
                    WriteAscii("% ");
                    WriteAscii(sideTag);
                }
                chipTone = losingOwned ? ScopeTone.Foe : ScopeTone.Amber;
                hasContent = true;
            }
        }
    }

    private static string ResolveSectorName(in WarSnapshotView snap, int sectorId, int zoneId, string fallback)
    {
        if (sectorId > 0 && snap.TryGetSector(sectorId, out WarSectorView s) && !string.IsNullOrEmpty(s.Name))
            return s.Name;
        if (zoneId > 0 && snap.TryGetSectorOfZone(zoneId, out WarSectorView sz) && !string.IsNullOrEmpty(sz.Name))
            return sz.Name;
        return string.IsNullOrEmpty(fallback) ? "SECTOR" : fallback;
    }

    private static string ContractShortTag(WarContractKind kind) => kind switch
    {
        WarContractKind.Sead => "SEAD",
        WarContractKind.Cas => "CAS",
        WarContractKind.ConvoyEscort => "ESC",
        WarContractKind.ConvoyInterdict => "INT",
        WarContractKind.PlantStrike => "PLNT",
        WarContractKind.SiegeSupport => "SIEG",
        WarContractKind.HuntOps => "OPS",
        WarContractKind.InterceptAsatSof => "SOF",
        WarContractKind.VipStrike => "VIP",
        _ => "MSN",
    };

    private void WriteReset() => bufferLen = 0;

    private void WriteChar(char c)
    {
        if (bufferLen >= MaxChars || bufferLen >= buffer.Length) return;
        buffer[bufferLen++] = c >= 32 && c <= 126 ? c : '-';
    }

    private void WriteAscii(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        for (int i = 0; i < s.Length && bufferLen < MaxChars; i++)
            WriteChar(s[i]);
    }

    private void WriteUpperClipped(string s, int maxLen)
    {
        if (string.IsNullOrEmpty(s) || maxLen <= 0) return;
        int written = 0;
        for (int i = 0; i < s.Length && written < maxLen && bufferLen < MaxChars; i++)
        {
            char c = s[i];
            if (c >= 'a' && c <= 'z') c = (char)(c - 32);
            else if (c < 32 || c > 126) c = ' ';
            buffer[bufferLen++] = c;
            written++;
        }
        while (written > 0 && bufferLen > 0 && buffer[bufferLen - 1] == ' ')
        {
            bufferLen--;
            written--;
        }
    }

    private void WriteInt(int v)
    {
        if (v < 0)
        {
            WriteChar('-');
            v = -v;
        }
        if (v == 0)
        {
            WriteChar('0');
            return;
        }
        int start = bufferLen;
        while (v > 0 && bufferLen < MaxChars)
        {
            buffer[bufferLen++] = (char)('0' + (v % 10));
            v /= 10;
        }
        for (int i = start, j = bufferLen - 1; i < j; i++, j--)
        {
            char tmp = buffer[i];
            buffer[i] = buffer[j];
            buffer[j] = tmp;
        }
    }

    private void WriteFixed1(float v)
    {
        if (!float.IsFinite(v) || v < 0f) v = 0f;
        int tenths = Mathf.RoundToInt(Mathf.Min(v, 999.9f) * 10f);
        WriteInt(tenths / 10);
        WriteChar('.');
        WriteChar((char)('0' + (tenths % 10)));
    }

    private int HashBuffer()
    {
        unchecked
        {
            int h = 17;
            for (int i = 0; i < bufferLen; i++)
                h = h * 31 + buffer[i];
            return h;
        }
    }
}
