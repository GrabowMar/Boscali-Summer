using System;
using System.Threading;

namespace BoscaliSummer.Core.Game;

// The game's engine (Unity 6000.3.28f1) can crash while it waits for the jobs that sort a frame's draw calls, with or
// without mods. A job made in a batch is first registered on the job it depends on, that job is unlocked, and only then
// is the dependency written into the new job's own list (add_waiters_and_dependencies). In between, the new job can run,
// finish and leave its slot to another job, whose list then counts an entry nobody wrote. The render loop follows that
// entry into nowhere. This writes the list before the unlock.
internal static unsafe class EngineJobFix
{
    internal const int Hook = 0x56C788;  // 8 bytes, aligned: the end of a mov and a 6-byte nop, right before the unlock
    internal const int Room = 0x1C71100; // unused bytes behind the last function, in the same executable page
    internal const int Unlock = 0x56C790, Next = 0x56C7F4;

    internal static ReadOnlySpan<byte> Shipped => new byte[]
    {
        0x8B, 0x02, 0x66, 0x0F, 0x1F, 0x44, 0x00, 0x00,
        // 56C790: unlock the dependency
        0x48, 0x89, 0x44, 0x24, 0x70, 0xC6, 0x44, 0x24, 0x76, 0x00, 0x48, 0x8B, 0x4C, 0x24, 0x70, 0xF0, 0x49, 0x0F, 0xB1, 0x0A, 0x75, 0xEA,
        // 56C7A6: a job made in a batch goes straight to 56C7E6, a scheduled one starts its dependency first
        0x45, 0x84, 0xED, 0x75, 0x3B, 0xF6, 0x44, 0x24, 0x27, 0x06, 0x75, 0x34, 0x41, 0xB8, 0x03, 0x00, 0x00, 0x00, 0x48, 0x8B, 0xD3, 0x49, 0x8B, 0xCF, 0xE8, 0xED, 0x15, 0x00, 0x00, 0xEB, 0x21,
        // 56C7C5: the same unlock for a dependency that was already registered
        0x49, 0x8B, 0x02, 0x0F, 0x1F, 0x84, 0x00, 0x00, 0x00, 0x00, 0x00, 0x48, 0x89, 0x44, 0x24, 0x70, 0xC6, 0x44, 0x24, 0x76, 0x00, 0x48, 0x8B, 0x4C, 0x24, 0x70, 0xF0, 0x49, 0x0F, 0xB1, 0x0A, 0x75, 0xEA,
        // 56C7E6: write the list entry and count it, too late
        0x48, 0x63, 0x56, 0x08, 0x48, 0x8B, 0x0E, 0x48, 0x89, 0x1C, 0xD1, 0xFF, 0x46, 0x08,
    };

    internal static ReadOnlySpan<byte> Patch => new byte[]
    {
        0x45, 0x84, 0xED,                   // made in a batch?
        0x0F, 0x84, 0x87, 0xB6, 0x8F, 0xFE, // no: on to 56C790, a scheduled job cannot start before its creator is done
        0x48, 0x63, 0x56, 0x08, 0x48, 0x8B, 0x0E, 0x48, 0x89, 0x1C, 0xD1, 0xFF, 0x46, 0x08, // write the list entry and count it
        0x48, 0x89, 0x44, 0x24, 0x70, 0xC6, 0x44, 0x24, 0x76, 0x00, 0x48, 0x8B, 0x4C, 0x24, 0x70, 0xF0, 0x49, 0x0F, 0xB1, 0x0A, 0x75, 0xEA, // unlock
        0xE9, 0xC2, 0xB6, 0x8F, 0xFE,       // on to 56C7F4
    };

    internal const ulong Jump = 0x9001704971E9028B; // the same 8 bytes with the nop turned into a jump to the patch

    internal static bool IsKnownEngine(ReadOnlySpan<byte> image) =>
        image.Length >= Room + Patch.Length
        && image.Slice(Hook, Shipped.Length).SequenceEqual(Shipped)
        && image.Slice(Room, Patch.Length).SequenceEqual(new byte[Patch.Length]);

    internal static string Apply()
    {
        byte* engine = (byte*)EngineHeapFix.GetModuleHandle("UnityPlayer.dll");
        if (engine == null) return "Engine job fix off: UnityPlayer.dll is not loaded.";
        int imageSize = *(int*)(engine + *(int*)(engine + 0x3C) + 0x50); // PE header, SizeOfImage
        if (!IsKnownEngine(new ReadOnlySpan<byte>(engine, imageSize)))
            return "Engine job fix off: this is not the engine build it was written for.";

        byte* room = engine + Room, hook = engine + Hook;
        if (!EngineHeapFix.VirtualProtect(room, (UIntPtr)Patch.Length, EngineHeapFix.PageExecuteReadWrite, out uint before)
            || !EngineHeapFix.VirtualProtect(hook, (UIntPtr)8, EngineHeapFix.PageExecuteReadWrite, out before))
            return "Engine job fix off: Windows refused to unlock the code.";
        Patch.CopyTo(new Span<byte>(room, Patch.Length));
        Volatile.Write(ref *(ulong*)hook, Jump); // one aligned write, after the patch is there: no thread can run half a change
        EngineHeapFix.VirtualProtect(room, (UIntPtr)Patch.Length, before, out _);
        EngineHeapFix.VirtualProtect(hook, (UIntPtr)8, before, out _);
        return "Engine job fix on.";
    }
}
