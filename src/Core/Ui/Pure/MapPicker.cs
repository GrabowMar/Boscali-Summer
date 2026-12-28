using System;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>
/// Lock that lets only one tool at a time wait for a click on the map, such as a support strike, wing order or map mark,
/// and holds its prompt text; others are refused while it is busy.
/// </summary>
public static class MapPicker
{
    public const int GestureLeft = 0;
    public const int GestureRight = 1;

    public const string WingPoint = "wingcommand.point";
    public const string Support = "boscali.support";

    public static Func<string> DefaultPromptResolver { get; set; }

    private static readonly object Sync = new();
    private static string currentOwner;
    private static int currentGesture;
    private static string currentPrompt;

    public static bool IsBusy
    {
        get
        {
            lock (Sync) return currentOwner != null;
        }
    }

    public static int Gesture
    {
        get
        {
            lock (Sync) return currentOwner == null ? -1 : currentGesture;
        }
    }

    public static string Prompt
    {
        get
        {
            lock (Sync) return currentOwner == null ? null : currentPrompt;
        }
    }

    public static bool IsOwner(string owner)
    {
        if (string.IsNullOrEmpty(owner)) return false;
        lock (Sync) return string.Equals(currentOwner, owner, StringComparison.Ordinal);
    }

    public static bool TryArm(string owner, int gesture, string prompt)
    {
        if (string.IsNullOrEmpty(owner)) return false;
        if (gesture != GestureLeft && gesture != GestureRight) return false;
        if (string.IsNullOrEmpty(prompt))
            prompt = DefaultPromptResolver != null ? DefaultPromptResolver() : "Armed · click map";

        lock (Sync)
        {
            if (currentOwner != null && !string.Equals(currentOwner, owner, StringComparison.Ordinal))
                return false;

            currentOwner = owner;
            currentGesture = gesture;
            currentPrompt = prompt;
            return true;
        }
    }

    public static void Disarm(string owner)
    {
        if (string.IsNullOrEmpty(owner)) return;
        lock (Sync)
        {
            if (!string.Equals(currentOwner, owner, StringComparison.Ordinal)) return;
            currentOwner = null;
            currentGesture = 0;
            currentPrompt = null;
        }
    }

    public static void DisarmAll()
    {
        lock (Sync)
        {
            currentOwner = null;
            currentGesture = 0;
            currentPrompt = null;
        }
    }
}
