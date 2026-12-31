namespace BoscaliSummer.Features.Theater.Domain;

internal enum WarPayloadVerdict : byte
{
    Allow = 0,
    Warn = 1,
    Refuse = 2,
}

/// <summary>
/// Checks serialized war packet sizes against Mirage's ~118 KB reliable message ceiling before sending.
/// </summary>
internal static class WarNetPayloadPolicy
{
    internal const int WarnBytes = 96 * 1024;
    internal const int MaxBytes = 112 * 1024;

    public static WarPayloadVerdict Evaluate(int byteLength)
    {
        if (byteLength < 0 || byteLength > MaxBytes) return WarPayloadVerdict.Refuse;
        if (byteLength > WarnBytes) return WarPayloadVerdict.Warn;
        return WarPayloadVerdict.Allow;
    }
}
