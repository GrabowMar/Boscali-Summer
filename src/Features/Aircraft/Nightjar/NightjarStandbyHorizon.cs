using System;
using System.Globalization;
using UnityEngine;
using static BoscaliSummer.Features.Nightjar.NightjarInstrumentInk;

namespace BoscaliSummer.Features.Nightjar
{
    // This independent backup is powered separately from the native tactical render target.
    internal sealed class NightjarStandbyHorizon
    {
        private static readonly Color32 Sky = new Color32(40, 79, 134, 255);
        private static readonly Color32 Earth = new Color32(121, 80, 56, 255);
        private const int Width = 256;
        private const int Height = 192;
        private readonly Color32[] overlay, digits, pixels;
        private readonly Texture2D texture;
        private readonly Material glass;
        private float nextSample;
        private bool powered;
        private Vector3 previousUp = Vector3.zero;
        private int previousHeading = -1;

        internal NightjarStandbyHorizon(MeshRenderer face, Shader shader, Color32[] glyphs)
        {
            overlay = NightjarCockpitDisplays.ReadPlate("standby", Width, Height);
            pixels = new Color32[overlay.Length];
            digits = glyphs;
            NightjarCockpitDisplays.FitGlass(face, shader, "Standby attitude", out texture, out glass, Height, Width);
            glass.SetColor("_EmissionColor", Color.black);
        }

        internal void Tick(Aircraft aircraft, bool online)
        {
            if (online != powered)
            {
                powered = online;
                previousHeading = -1;
            }
            if (!online || Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + 1f/12f;
            Transform pose = aircraft.transform;
            Vector3 up = pose.InverseTransformDirection(Vector3.up);
            Vector3 forward = pose.forward;
            int heading = (360 + Mathf.RoundToInt(Mathf.Atan2(forward.x, forward.z)*Mathf.Rad2Deg)) % 360;
            if (heading == previousHeading && (up-previousUp).sqrMagnitude < .000008f) return;
            previousHeading = heading;
            previousUp = up;
            Array.Copy(overlay, pixels, pixels.Length);
            PaintAttitude(up);
            DrawBankPointer(up);
            Number(pixels, digits, 107, 1, heading.ToString("000", CultureInfo.InvariantCulture), 14, White);
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
        }

        internal void SetBrightness(Color ink) => glass.SetColor("_EmissionColor", ink);

        private void DrawBankPointer(Vector3 up)
        {
            float norm = Mathf.Sqrt(up.x * up.x + up.y * up.y);
            if (norm < .01f) return;
            float x = up.x / norm, y = up.y / norm;
            const int middle = 101;
            int tipX = 128 + Mathf.RoundToInt(61f * x), tipY = middle - Mathf.RoundToInt(61f * y);
            int baseX = 128 + Mathf.RoundToInt(54f * x), baseY = middle - Mathf.RoundToInt(54f * y);
            int dx = Mathf.RoundToInt(4f * y), dy = Mathf.RoundToInt(4f * x);
            Line(pixels, tipX, tipY, baseX - dx, baseY - dy, White);
            Line(pixels, tipX, tipY, baseX + dx, baseY + dy, White);
            Line(pixels, baseX - dx, baseY - dy, baseX + dx, baseY + dy, White);
        }

        private void PaintAttitude(Vector3 up)
        {
            const int left = 15, right = 240, top = 23, bottom = 175, centerY = 101;
            for (int y = top; y <= bottom; y++)
            {
                float vertical = (centerY-y)*up.y + 142f*up.z;
                int idx = (Height-1-y)*256 + left;
                for (int x = left; x <= right; x++,idx++)
                {
                    if (overlay[idx].a == 255) continue;
                    float level = (x-128)*up.x + vertical;
                    Color32 tint = Mathf.Abs(level) < .85f ? White : level > 0f ? Sky : Earth;
                    // Graduations occur at approximately five degrees near the datum.
                    float step = Mathf.Abs(level)/12.5f;
                    int rung = Mathf.RoundToInt(step);
                    if (rung > 0 && rung <= 6 && Mathf.Abs(step-rung) < .065f)
                    {
                        float lateral = Mathf.Abs((x-128)*up.y-(centerY-y)*up.x);
                        if (lateral > 4f && lateral < (rung%2 == 0 ? 24f : 13f)) tint = White;
                    }
                    pixels[idx] = overlay[idx].a == 0 ? tint : Color32.Lerp(tint, overlay[idx], overlay[idx].a / 255f);
                }
            }
        }

        internal void Release()
        {
            UnityEngine.Object.Destroy(glass);
            UnityEngine.Object.Destroy(texture);
        }
    }
}
