using System;
using System.Globalization;

namespace BoscaliSummer.Core.Ui.Pure;

public enum AvUnits
{
    Metric = 0,
    Imperial = 1,
}

public static class AvNum
{
    [ThreadStatic] private static char[] buf;
    private static char[] Buf => buf ??= new char[48];

    internal static string CountLabel(int count, string singular, string plural) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? singular : plural);

    public static string Fixed(double v, int decimals)
    {
        char[] b = Buf;
        int n = AvNumFormat.Write(b, 0, v, decimals);
        return new string(b, 0, n);
    }

    public static string Thousands(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "--";
        long whole = (long)System.Math.Round(System.Math.Abs(v), MidpointRounding.AwayFromZero);
        string digits = Fixed(whole, 0);
        var sb = new System.Text.StringBuilder(digits.Length + digits.Length / 3 + 1);
        if (whole != 0 && v < 0) sb.Append('-');
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0) sb.Append(',');
            sb.Append(digits[i]);
        }
        return sb.ToString();
    }

    public static string Compact(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "--";
        double a = System.Math.Abs(v);
        string sign = v < 0 && a >= 0.5 ? "-" : "";
        if (a < 10000) return a < 1000 ? Fixed(v, 0) : Thousands(v);
        if (a < 1e6) return sign + Fixed(a / 1e3, a % 1000 == 0 ? 0 : 1) + "K";
        if (a < 1e9) return sign + Fixed(a / 1e6, 2) + "M";
        return sign + Fixed(a / 1e9, 2) + "B";
    }

    public static string Money(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "--";
        string body = Compact(System.Math.Abs(v));
        if (System.Math.Abs(v) >= 1e3 && System.Math.Abs(v) < 1e4) body = Fixed(System.Math.Abs(v) / 1e3, 1) + "K";
        return (v < 0 ? "-$" : "$") + body;
    }

    public static string Percent(double fraction, int decimals = 0) =>
        double.IsNaN(fraction) ? "--%" : Fixed(fraction * 100.0, decimals) + "%";

    public static string Signed(double v, int decimals)
    {
        char[] b = Buf;
        int n = AvNumFormat.Write(b, 0, v, decimals, true);
        return new string(b, 0, n);
    }

    public static string Clock(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "--:--";
        long s = (long)System.Math.Floor(seconds);
        long h = s / 3600, m = (s / 60) % 60, sec = s % 60;
        return h > 0
            ? h + ":" + Two(m) + ":" + Two(sec)
            : m + ":" + Two(sec);
    }

    public static string PercentWhole(float ratio)
    {
        if (float.IsNaN(ratio) || float.IsInfinity(ratio)) return "\u2014";
        float clamped = ratio < 0f ? 0f : ratio > 1f ? 1f : ratio;
        return ((int)System.Math.Round(clamped * 100f, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + "%";
    }

    public static string TMinus(float seconds)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f) return "";
        int total = (int)System.Math.Ceiling(seconds);
        if (total < 60) return "T-" + total.ToString(CultureInfo.InvariantCulture) + "s";
        return "T-" + (total / 60).ToString(CultureInfo.InvariantCulture) + ":" +
            (total % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string Seconds(double s, int decimals = 1) => Fixed(s, decimals) + " s";

    private static string Two(long v) => v < 10 ? "0" + v : v.ToString(CultureInfo.InvariantCulture);
}

public static class AvNumFormat
{
    public static int Append(char[] buf, int at, string s)
    {
        if (buf == null || s == null) return at;
        int i = 0;
        while (i < s.Length && at < buf.Length)
        {
            buf[at] = s[i];
            at++;
            i++;
        }
        return at;
    }

    public static int Unknown(char[] buf, int at) => Append(buf, at, "--");

    public static int Write(char[] buf, int at, double value, int decimals, bool plusSign = false)
    {
        if (buf == null) return at;
        if (double.IsNaN(value) || double.IsInfinity(value)) return Unknown(buf, at);

        int d = decimals < 0 ? 0 : decimals > 3 ? 3 : decimals;

        double scale = 1.0;
        for (int i = 0; i < d; i++) scale *= 10.0;

        double scaled = System.Math.Round(System.Math.Abs(value) * scale, MidpointRounding.AwayFromZero);
        if (scaled > 9e14) scaled = 9e14;
        long total = (long)scaled;
        bool nonZero = total != 0;

        if (nonZero && value < 0.0) at = Put(buf, at, '-');
        else if (nonZero && plusSign) at = Put(buf, at, '+');

        long divisor = 1;
        for (int i = 0; i < d; i++) divisor *= 10;
        long whole = total / divisor;
        long frac = total % divisor;

        at = Digits(buf, at, whole, 1);
        if (d > 0)
        {
            at = Put(buf, at, '.');
            at = Digits(buf, at, frac, d);
        }
        return at;
    }

    private static int Put(char[] buf, int at, char c)
    {
        if (at < buf.Length)
        {
            buf[at] = c;
            return at + 1;
        }
        return buf.Length;
    }

    private static int Digits(char[] buf, int at, long v, int minDigits)
    {
        int count = 1;
        long t = v;
        while (t >= 10) { t /= 10; count++; }
        if (count < minDigits) count = minDigits;

        long divisor = 1;
        for (int i = 1; i < count; i++) divisor *= 10;

        for (int i = 0; i < count; i++)
        {
            long digit = (v / divisor) % 10;
            at = Put(buf, at, (char)('0' + digit));
            divisor /= 10;
        }
        return at;
    }
}

public static class AvUnitTable
{
    public static float Speed(float mps, AvUnits u) => u == AvUnits.Imperial ? mps * 1.94384f : mps * 3.6f;
    public static string SpeedUnit(AvUnits u) => u == AvUnits.Imperial ? "kt" : "km/h";

    public static float Altitude(float m, AvUnits u) => u == AvUnits.Imperial ? m * 3.28084f : m;
    public static string AltitudeUnit(AvUnits u) => u == AvUnits.Imperial ? "ft" : "m";

    public static float Climb(float mps, AvUnits u) => u == AvUnits.Imperial ? mps * 60f * 3.28084f : mps;
    public static string ClimbUnit(AvUnits u) => u == AvUnits.Imperial ? "fpm" : "m/s";

    public static int SpeedReading(char[] b, int at, float mps, AvUnits u)
    {
        at = AvNumFormat.Write(b, at, Speed(mps, u), 0);
        return AvNumFormat.Append(b, at, SpeedUnit(u));
    }

    public static int AltitudeReading(char[] b, int at, float m, AvUnits u)
    {
        int decimals = u == AvUnits.Metric && System.Math.Abs(m) < 10f ? 1 : 0;
        at = AvNumFormat.Write(b, at, Altitude(m, u), decimals);
        return AvNumFormat.Append(b, at, AltitudeUnit(u));
    }

    public static int DistanceReading(char[] b, int at, float metres, AvUnits u)
    {
        double value;
        int decimals;
        string unit;

        if (u == AvUnits.Metric)
        {
            if (System.Math.Abs(metres) > 10000f) { value = metres * 0.001; decimals = 0; unit = "km"; }
            else if (System.Math.Abs(metres) > 1000f) { value = metres * 0.001; decimals = 1; unit = "km"; }
            else { value = metres; decimals = 0; unit = "m"; }
        }
        else
        {
            float yd = metres * 1.09361f;
            if (System.Math.Abs(yd) < 1000f) { value = yd; decimals = 0; unit = "yd"; }
            else { value = metres * 0.000539957; decimals = 1; unit = "nm"; }
        }

        at = AvNumFormat.Write(b, at, value, decimals);
        return AvNumFormat.Append(b, at, unit);
    }

    public static int ClimbRateReading(char[] b, int at, float mps, AvUnits u)
    {
        bool plus = mps > 0.5f;
        int decimals = u == AvUnits.Metric && System.Math.Abs(mps) < 10f ? 1 : 0;
        at = AvNumFormat.Write(b, at, Climb(mps, u), decimals, plus);
        return AvNumFormat.Append(b, at, ClimbUnit(u));
    }
}
