namespace BoscaliSummer.Core.Ui.Pure;

public enum AvFace { Cond, CondStrong, Mono, MonoStrong, Icons }

public enum AvTextRole { Display, Title, Head, Label, Micro, Prose, ProseSmall, Data, DataSmall, DataStrong, Headline }

public readonly struct AvTypeSpec
{
    public readonly AvFace Face;
    public readonly float Size;
    public readonly bool Upper;
    public readonly float Tracking;

    public AvTypeSpec(AvFace face, float size, bool upper, float tracking)
    { Face = face; Size = size; Upper = upper; Tracking = tracking; }
}

/// <summary>
/// The one table of font face, size, capitals and letter spacing for each text role on panels, plus the smallest size that
/// text may shrink to and the font asset names.
/// </summary>
public static class AvTypeScale
{
    public const float Floor = 12f;

    public static AvTypeSpec Of(AvTextRole role)
    {
        switch (role)
        {
            case AvTextRole.Display: return new AvTypeSpec(AvFace.MonoStrong, 26f, false, 0f);
            case AvTextRole.Title: return new AvTypeSpec(AvFace.CondStrong, 19f, false, 0f);
            case AvTextRole.Headline: return new AvTypeSpec(AvFace.CondStrong, 29f, false, 0.3f);
            case AvTextRole.Head: return new AvTypeSpec(AvFace.CondStrong, 18f, false, 0.35f);
            case AvTextRole.Label: return new AvTypeSpec(AvFace.CondStrong, 15f, false, 0.55f);
            case AvTextRole.Micro: return new AvTypeSpec(AvFace.CondStrong, 14f, false, 0.3f);
            case AvTextRole.Prose: return new AvTypeSpec(AvFace.Cond, 16f, false, 0f);
            case AvTextRole.ProseSmall: return new AvTypeSpec(AvFace.Cond, 15f, false, 0f);
            case AvTextRole.DataSmall: return new AvTypeSpec(AvFace.Mono, 13f, false, 0f);
            case AvTextRole.DataStrong: return new AvTypeSpec(AvFace.MonoStrong, 15f, false, 0f);
            default: return new AvTypeSpec(AvFace.Mono, 14f, false, 0f);
        }
    }

    public static string AssetName(AvFace face)
    {
        switch (face)
        {
            case AvFace.CondStrong: return "NOA Rajdhani SemiBold SDF";
            case AvFace.Mono: return "NOA JetBrains Mono Regular SDF";
            case AvFace.MonoStrong: return "NOA JetBrains Mono Bold SDF";
            case AvFace.Icons: return "NOA Icons SDF";
            default: return "NOA Rajdhani Medium SDF";
        }
    }
}
