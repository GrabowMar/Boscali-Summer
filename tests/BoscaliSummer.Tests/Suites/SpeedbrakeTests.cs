using System;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class SpeedbrakeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Speedbrake domain rules");

        TestRunner.Run("Managed requires every flag", () =>
        {
            TestRunner.Assert(SpeedbrakeRules.Managed(true, true, true, true, true), "all four flags managed");
            TestRunner.Assert(!SpeedbrakeRules.Managed(false, true, true, true, true), "feature disabled");
            TestRunner.Assert(!SpeedbrakeRules.Managed(true, false, true, true, true), "qol disabled");
            TestRunner.Assert(!SpeedbrakeRules.Managed(true, true, false, true, true), "module disallowed");
            TestRunner.Assert(!SpeedbrakeRules.Managed(true, true, true, false, true), "not local aircraft");
            TestRunner.Assert(!SpeedbrakeRules.Managed(true, true, true, true, false), "nothing bound keeps the stock airbrake");
        });

        TestRunner.Run("Deployed follows input/autopilot when managed and throttle when stock", () =>
        {
            TestRunner.Assert(SpeedbrakeRules.Deployed(true, true, false, false), "managed input held, throttle non-zero");
            TestRunner.Assert(SpeedbrakeRules.Deployed(true, false, true, false), "managed autopilot request, throttle non-zero");
            TestRunner.Assert(SpeedbrakeRules.Deployed(true, true, true, false), "managed input and autopilot");
            TestRunner.Assert(!SpeedbrakeRules.Deployed(true, false, false, true), "managed ignores stock throttle zero");

            TestRunner.Assert(SpeedbrakeRules.Deployed(false, false, false, true), "stock throttle zero deploys");
            TestRunner.Assert(!SpeedbrakeRules.Deployed(false, true, true, false), "stock ignores input and autopilot");
            TestRunner.Assert(!SpeedbrakeRules.Deployed(false, false, false, false), "stock throttle non-zero retracts");

            TestRunner.Assert(SpeedbrakeRules.Deployed(true, true, false, false, landed: true), "parked manual input still deploys for testing");
            TestRunner.Assert(!SpeedbrakeRules.Deployed(true, false, true, false, landed: true), "parked suppresses autopilot request");
        });

        TestRunner.Run("ThrottleOverride forces zero when deployed and nonzero when retracted", () =>
        {
            TestRunner.Assert(!SpeedbrakeRules.ThrottleOverride(false, true, 0.75f, out float unmanaged), "unmanaged no override");
            TestRunner.AssertEqual(0.75f, unmanaged, "unmanaged keeps throttle");

            TestRunner.Assert(SpeedbrakeRules.ThrottleOverride(true, true, 0.75f, out float deployedHigh), "managed deployed high throttle overrides");
            TestRunner.AssertEqual(0f, deployedHigh, "deployed forces zero");

            TestRunner.Assert(!SpeedbrakeRules.ThrottleOverride(true, true, 0f, out float deployedZero), "deployed at zero is no-op");
            TestRunner.AssertEqual(0f, deployedZero, "deployed zero stays zero");

            TestRunner.Assert(SpeedbrakeRules.ThrottleOverride(true, false, 0f, out float retractedZero), "managed retracted at zero overrides");
            TestRunner.AssertEqual(1f, retractedZero, "retracted at zero forces nonzero");

            TestRunner.Assert(!SpeedbrakeRules.ThrottleOverride(true, false, 0.5f, out float retractedPartial), "retracted partial throttle is no-op");
            TestRunner.AssertEqual(0.5f, retractedPartial, "retracted partial keeps throttle");

            TestRunner.Assert(!SpeedbrakeRules.ThrottleOverride(true, false, 1f, out float retractedFull), "retracted full throttle is no-op");
            TestRunner.AssertEqual(1f, retractedFull, "retracted full keeps throttle");
        });

        TestRunner.Run("TriggerOf maps left and right element identifiers", () =>
        {
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("Left Trigger"), "Left Trigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("left_trigger"), "left_trigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("LT"), "LT");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("L2"), "L2");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("joystick_left_trigger_axis"), "embedded left_trigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("LeftTrigger"), "LeftTrigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("lefttrigger"), "lefttrigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, SpeedbrakeRules.TriggerOf("  LeftTrigger  "), "padded LeftTrigger");

            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("Right Trigger"), "Right Trigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("right_trigger"), "right_trigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("rt"), "rt");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("R2"), "R2");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("Gamepad Right Trigger"), "embedded right trigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("RightTrigger"), "RightTrigger");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, SpeedbrakeRules.TriggerOf("RIGHTTRIGGER"), "RIGHTTRIGGER");

            TestRunner.AssertEqual(SpeedbrakeTrigger.None, SpeedbrakeRules.TriggerOf("Fire"), "unknown name");
            TestRunner.AssertEqual(SpeedbrakeTrigger.None, SpeedbrakeRules.TriggerOf(""), "empty name");
            TestRunner.AssertEqual(SpeedbrakeTrigger.None, SpeedbrakeRules.TriggerOf("   "), "whitespace name");
            TestRunner.AssertEqual(SpeedbrakeTrigger.None, SpeedbrakeRules.TriggerOf(null), "null name");

            SpeedbrakeRules.ClassifyTriggerElement("Left Trigger", "", "", out SpeedbrakeTrigger pos, out SpeedbrakeTrigger neg);
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, pos, "whole name maps to positive pole");
            TestRunner.AssertEqual(SpeedbrakeTrigger.None, neg, "whole name does not map to negative pole");

            SpeedbrakeRules.ClassifyTriggerElement("Left Trigger", "Left Trigger +", "Left Trigger -", out pos, out neg);
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, pos, "same-side +/- keeps positive pole");
            TestRunner.AssertEqual(SpeedbrakeTrigger.None, neg, "same-side +/- suppresses negative pole");

            SpeedbrakeRules.ClassifyTriggerElement("Triggers", "Left Trigger", "Right Trigger", out pos, out neg);
            TestRunner.AssertEqual(SpeedbrakeTrigger.Left, pos, "shared axis maps positive to left");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, neg, "shared axis maps negative to right");

            SpeedbrakeRules.ClassifyTriggerElement("Axis 5", "", "Right Trigger", out pos, out neg);
            TestRunner.AssertEqual(SpeedbrakeTrigger.None, pos, "negative-only axis positive is none");
            TestRunner.AssertEqual(SpeedbrakeTrigger.Right, neg, "negative-only axis maps negative to right");
        });

        TestRunner.Run("HotasButtonBinding parses, matches, supports any, and rejects malformed text", () =>
        {
            TestRunner.Assert(HotasButtonBinding.TryParse(" Throttle - HOTAS Warthog:12 ", out HotasButtonBinding stick), "parses device:button");
            TestRunner.AssertEqual("Throttle - HOTAS Warthog", stick.Device, "device name");
            TestRunner.AssertEqual(12, stick.Button, "button number");
            TestRunner.Assert(stick.Matches("Throttle - HOTAS Warthog"), "exact device match");
            TestRunner.Assert(stick.Matches("throttle - hotas warthog throttleneck"), "case-insensitive substring match");
            TestRunner.Assert(!stick.Matches("Joystick"), "unrelated device");
            TestRunner.Assert(!stick.Matches(null), "null device does not match named binding");

            TestRunner.Assert(HotasButtonBinding.TryParse("any:3", out HotasButtonBinding any), "parses any wildcard");
            TestRunner.AssertEqual(null, any.Device, "any device is wildcard null");
            TestRunner.AssertEqual(3, any.Button, "any button number");
            TestRunner.Assert(any.Matches("Joystick"), "wildcard matches joystick");
            TestRunner.Assert(any.Matches(""), "wildcard matches empty device");
            TestRunner.Assert(any.Matches(null), "wildcard matches null device");

            TestRunner.Assert(HotasButtonBinding.TryParse("ANY:1", out HotasButtonBinding anyUpper), "any is case-insensitive");
            TestRunner.AssertEqual(null, anyUpper.Device, "uppercase ANY is wildcard");

            TestRunner.Assert(HotasButtonBinding.TryParse("stick:3:4", out HotasButtonBinding lastColon), "uses last colon");
            TestRunner.AssertEqual("stick:3", lastColon.Device, "last colon keeps earlier colon in device");
            TestRunner.AssertEqual(4, lastColon.Button, "last colon button number");

            TestRunner.Assert(!HotasButtonBinding.TryParse(null, out HotasButtonBinding bad), "null rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("", out bad), "empty rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("   ", out bad), "whitespace rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("stick", out bad), "missing colon rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("stick:", out bad), "empty button rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse(":1", out bad), "empty device rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("   :1", out bad), "whitespace device rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("stick:0", out bad), "zero button rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("stick:-1", out bad), "negative button rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("stick:abc", out bad), "non-numeric button rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("stick:1.5", out bad), "decimal button rejected");
            TestRunner.Assert(HotasButtonBinding.TryParse("stick: 1", out HotasButtonBinding spacedButton), "whitespace before button trimmed");
            TestRunner.AssertEqual("stick", spacedButton.Device, "spaced button device");
            TestRunner.AssertEqual(1, spacedButton.Button, "spaced button number");
            TestRunner.Assert(HotasButtonBinding.TryParse(" stick:1 ", out HotasButtonBinding trimmed), "outer whitespace trimmed");
            TestRunner.AssertEqual(1, trimmed.Button, "trimmed button number");
            TestRunner.Assert(HotasButtonBinding.TryParse(" Joystick :3", out HotasButtonBinding trimmedDevice), "space before colon trimmed");
            TestRunner.AssertEqual("Joystick", trimmedDevice.Device, "trimmed device name");
            TestRunner.AssertEqual(3, trimmedDevice.Button, "trimmed device button");
            TestRunner.Assert(HotasButtonBinding.TryParse(" any :2 ", out HotasButtonBinding trimmedAny), "space before colon wildcard trimmed");
            TestRunner.AssertEqual(null, trimmedAny.Device, "trimmed any is wildcard");
            TestRunner.AssertEqual(2, trimmedAny.Button, "trimmed any button");
        });

        TestRunner.EndSuite();
    }
}
