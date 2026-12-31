using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Tests.Suites;

internal static class ControllerNavigationTests
{
    private static readonly AvRepeatGate KeptGate = new AvRepeatGate();

    public static void Run()
    {
        TestRunner.Run("AvNavMath radial deadzone zeros inside, rescales edge, clamps diagonal", () =>
        {
            AvNavMath.ApplyRadialDeadzone(0.15f, 0.15f, 0.30f, 1.5f, out float x0, out float y0);
            TestRunner.AssertEqual(0f, x0, "inside deadzone X must be 0");
            TestRunner.AssertEqual(0f, y0, "inside deadzone Y must be 0");

            AvNavMath.ApplyRadialDeadzone(0.65f, 0f, 0.30f, 1.0f, out float ex, out float ey);
            TestRunner.Assert(System.Math.Abs(ex - 0.5f) < 0.01f, $"expected linear rescale 0.5, got {ex}");
            TestRunner.AssertEqual(0f, ey, "on-axis Y stays 0");

            AvNavMath.ApplyRadialDeadzone(1f, 1f, 0.25f, 1.0f, out float dx, out float dy);
            float dMag = (float)System.Math.Sqrt(dx * dx + dy * dy);
            TestRunner.Assert(dMag <= 1.001f && dMag > 0.99f, $"diagonal magnitude must clamp to 1.0, got {dMag}");

            AvNavMath.ApplyRadialDeadzone(0.65f, 0f, 0.30f, 2.0f, out float cx, out _);
            TestRunner.Assert(System.Math.Abs(cx - 0.25f) < 0.01f, $"curve=2 at 0.5 must give 0.25, got {cx}");

            AvNavMath.ApplyRadialDeadzone(float.NaN, 0.5f, 0.2f, 1f, out float nx, out float ny);
            TestRunner.AssertEqual(0f, nx, "NaN X returns 0");
            TestRunner.AssertEqual(0f, ny, "NaN Y returns 0");
        });

        TestRunner.Run("AvNavMath classifies gamepad vs HOTAS devices", () =>
        {
            TestRunner.AssertEqual(AvInputDevice.Gamepad, AvNavMath.ClassifyDevice("Xbox One Controller", 14, 6), "Xbox");
            TestRunner.AssertEqual(AvInputDevice.Gamepad, AvNavMath.ClassifyDevice("Sony DualSense Wireless Controller", 16, 6), "DualSense");
            TestRunner.AssertEqual(AvInputDevice.Gamepad, AvNavMath.ClassifyDevice("Nintendo Switch Pro Controller", 15, 4), "Switch Pro");
            TestRunner.AssertEqual(AvInputDevice.Hotas, AvNavMath.ClassifyDevice("VKBsim Gladiator EVO R", 32, 6), "VKB");
            TestRunner.AssertEqual(AvInputDevice.Hotas, AvNavMath.ClassifyDevice("VPC MongoosT-50CM3 Throttle", 48, 8), "Virpil");
            TestRunner.AssertEqual(AvInputDevice.Hotas, AvNavMath.ClassifyDevice("Joystick - HOTAS Warthog", 26, 4), "Warthog");
            TestRunner.AssertEqual(AvInputDevice.Hotas, AvNavMath.ClassifyDevice("WINWING ORION2", 64, 8), "Winwing");
            TestRunner.AssertEqual(AvInputDevice.Hotas, AvNavMath.ClassifyDevice("T.16000M", 16, 4), "T16000M");
            TestRunner.AssertEqual(AvInputDevice.Hotas, AvNavMath.ClassifyDevice("Generic USB HID", 28, 4), "28-btn HID");
        });

        TestRunner.Run("AvRepeatGate fires edge, holds initial delay, repeats and accelerates", () =>
        {
            var gate = new AvRepeatGate();
            TestRunner.Assert(!gate.Step(false, 0f), "idle is false");
            TestRunner.Assert(gate.Step(true, 1.0f), "initial press fires immediately");
            TestRunner.Assert(!gate.Step(true, 1.20f), "silent before initial delay");
            TestRunner.Assert(gate.Step(true, 1.35f), "first repeat fires after initial delay");
            TestRunner.Assert(!gate.Step(true, 1.40f), "silent before repeat interval");
            TestRunner.Assert(gate.Step(true, 1.44f), "second repeat fires after 0.085s");

            float t = 1.44f;
            for (int i = 0; i < 6; i++)
            {
                t += 0.09f;
                gate.Step(true, t);
            }
            TestRunner.Assert(gate.Step(true, t + 0.06f), "accelerated repeat fires after 0.055s");
            TestRunner.Assert(!gate.Step(false, t + 0.1f), "release returns false");
            TestRunner.Assert(gate.Step(true, t + 0.11f), "fresh press after release fires immediately");
        });

        TestRunner.Run("A held direction steps once, not every frame, with the gate in a readonly field", () =>
        {
            TestRunner.Assert(KeptGate.Step(true, 5.0f), "the press steps");
            TestRunner.Assert(!KeptGate.Step(true, 5.016f), "the next frame must not step again");
        });

        TestRunner.Run("AvActionBuffer consumes once within window and expires cleanly", () =>
        {
            var buf = new AvActionBuffer();
            buf.Push(AvNavAction.Submit, 10.0f);
            TestRunner.Assert(!buf.Consume(AvNavAction.Cancel, 10.05f), "wrong action not consumed");
            TestRunner.Assert(buf.Consume(AvNavAction.Submit, 10.10f), "matching action consumed inside window");
            TestRunner.Assert(!buf.Consume(AvNavAction.Submit, 10.11f), "consumed press cannot fire twice");

            buf.Push(AvNavAction.Cancel, 20.0f);
            TestRunner.Assert(!buf.Consume(AvNavAction.Cancel, 20.20f), "expired press ignored");

            buf.Push(AvNavAction.PrimaryAction, 30.0f);
            buf.Clear();
            TestRunner.Assert(!buf.Consume(AvNavAction.PrimaryAction, 30.02f), "cleared buffer returns false");
        });

        TestRunner.Run("AvNavMath PickBestNeighbor navigates 3x3 grid accurately", () =>
        {
            var grid = new AvNavRect[9];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    grid[r * 3 + c] = new AvNavRect(c * 110f, -(r * 60f), 100f, 50f);

            int center = 4;
            TestRunner.AssertEqual(5, AvNavMath.PickBestNeighbor(grid[center], grid, center, 1, 0), "right from center");
            TestRunner.AssertEqual(3, AvNavMath.PickBestNeighbor(grid[center], grid, center, -1, 0), "left from center");
            TestRunner.AssertEqual(1, AvNavMath.PickBestNeighbor(grid[center], grid, center, 0, 1), "up from center");
            TestRunner.AssertEqual(7, AvNavMath.PickBestNeighbor(grid[center], grid, center, 0, -1), "down from center");
            TestRunner.AssertEqual(-1, AvNavMath.PickBestNeighbor(grid[0], grid, 0, -1, 0), "no neighbor left of top-left");
            TestRunner.AssertEqual(-1, AvNavMath.PickBestNeighbor(grid[8], grid, 8, 1, 0), "no neighbor right of bottom-right");
        });

        TestRunner.Run("AvIconTable contains 137 unique non-zero glyphs including all v3/v5 icons", () =>
        {
            var values = (AvIcon[])Enum.GetValues(typeof(AvIcon));
            TestRunner.AssertEqual(138, values.Length, "None + 137 icons");
            TestRunner.AssertEqual(137, AvIconTable.Count, "AvIconTable.Count matches 137 glyphs");

            var seen = new HashSet<char>();
            foreach (AvIcon icon in values)
            {
                if (icon == AvIcon.None) continue;
                char c = AvIconTable.Char(icon);
                TestRunner.Assert(c != '\0', $"icon {icon} mapped to null char");
                TestRunner.Assert(seen.Add(c), $"icon {icon} shares duplicate codepoint U+{(int)c:X4}");
            }

            AvIcon[] added =
            {
                AvIcon.Gamepad, AvIcon.Joystick, AvIcon.Keyboard, AvIcon.Dpad,
                AvIcon.Livery, AvIcon.Codex, AvIcon.Wrench, AvIcon.Modules,
                AvIcon.Fuel, AvIcon.Missile,
            };
            foreach (AvIcon icon in added)
                TestRunner.Assert(AvIconTable.Char(icon) >= '\uE026' && AvIconTable.Char(icon) <= '\uE02F',
                    $"v3 icon {icon} expected in U+E026..U+E02F, got U+{(int)AvIconTable.Char(icon):X4}");
            TestRunner.AssertEqual('\uE030', AvIconTable.Char(AvIcon.Search), "v5 Search icon expected at U+E030");
        });
    }
}
