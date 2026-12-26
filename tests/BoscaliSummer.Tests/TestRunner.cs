using System;
using System.Collections.Generic;

namespace BoscaliSummer.Tests;

internal static class TestRunner
{
    private static int suitePass, suiteFail, totalPass, totalFail;
    private static string currentSuite = "";
    private static readonly List<string> failures = new();

    public static bool Quiet { get; set; }

    public static void Reset()
    {
        suitePass = 0;
        suiteFail = 0;
        totalPass = 0;
        totalFail = 0;
        currentSuite = "";
        failures.Clear();
    }

    public static void BeginSuite(string name)
    {
        currentSuite = name;
        suitePass = 0;
        suiteFail = 0;
        if (!Quiet)
            Console.WriteLine($"=== {name} ===");
    }

    public static void Run(string name, Action test)
    {
        try
        {
            test();
            suitePass++;
            totalPass++;
            if (!Quiet)
                Console.WriteLine($"  [PASS] {name}");
        }
        catch (Exception ex)
        {
            suiteFail++;
            totalFail++;
            failures.Add($"{currentSuite} :: {name}: {ex.Message}");
            Console.WriteLine(Quiet
                ? $"  [FAIL] {currentSuite} :: {name}: {ex.Message}"
                : $"  [FAIL] {name}: {ex.Message}");
        }
    }

    public static void EndSuite()
    {
        if (!Quiet)
            Console.WriteLine($"--- {currentSuite}: {suitePass} passed, {suiteFail} failed ---\n");
    }

    public static int Summary()
    {
        if (failures.Count > 0)
        {
            Console.WriteLine($"FAILURES ({failures.Count}):");
            foreach (string f in failures)
                Console.WriteLine($"  - {f}");
        }
        Console.WriteLine($"TOTAL: {totalPass} passed, {totalFail} failed");
        return totalFail == 0 ? 0 : 1;
    }

    public static void Assert(bool condition, string message = "Assertion failed.")
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void AssertEqual<T>(T expected, T actual, string label = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{label} expected <{expected}>, got <{actual}>.");
    }

    public static void AssertNear(float expected, float actual, float tol, string label = "")
    {
        if (!float.IsFinite(actual) || Math.Abs(expected - actual) > tol)
            throw new InvalidOperationException($"{label} expected {expected} +/- {tol}, got {actual}.");
    }

    public static void AssertFinite(float value, string label = "")
    {
        if (!float.IsFinite(value))
            throw new InvalidOperationException($"{label} expected finite value, got {value}.");
    }

    public static T AssertThrows<T>(Action action, string label = "") where T : Exception
    {
        try { action(); }
        catch (T ex) { return ex; }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"{label} expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new InvalidOperationException($"{label} expected {typeof(T).Name}, but no exception was thrown.");
    }
}
