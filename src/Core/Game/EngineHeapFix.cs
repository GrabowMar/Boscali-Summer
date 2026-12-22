using System;
using System.Runtime.InteropServices;

namespace BoscaliSummer.Core.Game;

// The game's engine (Unity 6000.3.28f1) can crash while a map loads, with or without mods. Its shared heap
// (DynamicHeapAllocator) unlocks before it counts the block it has just handed out, so a thread that frees memory in that
// instant can take the block's 16 MB pool for empty and give it back to Windows. This stops the heap from giving empty
// pools back: it keeps them and fills them again.
internal static unsafe class EngineHeapFix
{
    // In DynamicHeapAllocator::Deallocate: test rsi, rsi / je +E7h, taken when there is no older empty pool to give back.
    internal const int Offset = 0x12BB6E7;
    private static ReadOnlySpan<byte> Shipped => new byte[] { 0x48, 0x85, 0xF6, 0x0F, 0x84, 0xE7, 0x00, 0x00, 0x00 };

    internal static bool IsKnownEngine(ReadOnlySpan<byte> image) =>
        image.Length >= Offset + Shipped.Length && image.Slice(Offset, Shipped.Length).SequenceEqual(Shipped);

    internal static string Apply()
    {
        byte* engine = (byte*)GetModuleHandle("UnityPlayer.dll");
        if (engine == null) return "Engine heap fix off: UnityPlayer.dll is not loaded.";
        int imageSize = *(int*)(engine + *(int*)(engine + 0x3C) + 0x50); // PE header, SizeOfImage
        if (!IsKnownEngine(new ReadOnlySpan<byte>(engine, imageSize)))
            return "Engine heap fix off: this is not the engine build it was written for.";

        byte* opcode = engine + Offset + 1;
        if (!VirtualProtect(opcode, (UIntPtr)1, PageExecuteReadWrite, out uint before))
            return "Engine heap fix off: Windows refused to unlock the code.";
        *opcode = 0x31; // test -> xor rsi, rsi: never an older empty pool. One byte, so no thread can run half a change.
        VirtualProtect(opcode, (UIntPtr)1, before, out _);
        return "Engine heap fix on.";
    }

    internal const uint PageExecuteReadWrite = 0x40;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandle(string name);

    [DllImport("kernel32.dll")]
    internal static extern bool VirtualProtect(byte* address, UIntPtr size, uint protection, out uint before);
}
