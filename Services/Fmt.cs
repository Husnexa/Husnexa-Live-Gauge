using System;

namespace HusnexaLiveGauge.Services;

public static class Fmt
{
    /// <summary>true = show speeds as bytes (KB/s, MB/s); false = as bits (Kbps, Mbps – how Wi-Fi speeds are normally quoted).</summary>
    public static bool UseBytes { get; set; }

    /// <summary>The same speed in the other unit family (shown as the small second line on the network card).</summary>
    public static string Alt(double bytesPerSec) => UseBytes ? BitsText(bytesPerSec, out var u) + " " + u : ByteRate(bytesPerSec);

    private static string BytesText(double bytesPerSec, out string unit)
    {
        double b = Math.Max(0, bytesPerSec);
        if (b >= 1073741824) { unit = "GB/s"; return (b / 1073741824).ToString("0.00"); }
        if (b >= 1048576) { unit = "MB/s"; return (b / 1048576).ToString(b >= 104857600 ? "0" : "0.0"); }
        if (b >= 1024) { unit = "KB/s"; return (b / 1024).ToString("0"); }
        unit = "B/s"; return b.ToString("0");
    }

    /// <summary>Formats a speed in the chosen unit family.</summary>
    public static string Speed(double bytesPerSec, out string unit) =>
        UseBytes ? BytesText(bytesPerSec, out unit) : BitsText(bytesPerSec, out unit);

    private static string BitsText(double bytesPerSec, out string unit)
    {
        double bits = Math.Max(0, bytesPerSec) * 8;
        if (bits >= 1e9) { unit = "Gbps"; return (bits / 1e9).ToString("0.00"); }
        if (bits >= 1e6) { unit = "Mbps"; return (bits / 1e6).ToString(bits >= 1e8 ? "0" : "0.0"); }
        if (bits >= 1e3) { unit = "Kbps"; return (bits / 1e3).ToString("0"); }
        unit = "bps"; return bits.ToString("0");
    }

    public static string SpeedShort(double bytesPerSec)
    {
        string v = Speed(bytesPerSec, out var u);
        return $"{v} {u}";
    }

    public static string Bytes(double bytes)
    {
        bytes = Math.Max(0, bytes);
        if (bytes >= 1073741824) return (bytes / 1073741824).ToString("0.00") + " GB";
        if (bytes >= 1048576) return (bytes / 1048576).ToString("0.0") + " MB";
        if (bytes >= 1024) return (bytes / 1024).ToString("0") + " KB";
        return bytes.ToString("0") + " B";
    }

    public static string ByteRate(double bytesPerSec) => Bytes(bytesPerSec) + "/s";

    public static string Uptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h {t.Minutes}m"
        : t.TotalHours >= 1 ? $"{t.Hours}h {t.Minutes}m"
        : $"{t.Minutes}m {t.Seconds}s";
}
