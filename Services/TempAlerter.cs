using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace HusnexaLiveGauge.Services;

/// <summary>
/// Soft heads-up beeps when a temperature climbs: the first alert at the start temperature (default 50°C),
/// then again at every further 5°C (55, 60, …). Never more than two short beeps per alert, never continuous.
/// </summary>
public sealed class TempAlerter
{
    private const int Step = 5;
    private readonly Dictionary<string, int> _level = new();
    private DateTime _lastBeep = DateTime.MinValue;

    /// <param name="notify">called with a short text such as "GPU 1 is 56°C" when an alert fires</param>
    public void Check(Snapshot s, AppSettings st, Action<string> notify)
    {
        if (!st.TempAlert) { _level.Clear(); return; }

        var sensors = new List<(string name, double t)>();
        if (s.CpuTempC is { } c) sensors.Add(("CPU", c));
        foreach (var g in s.Gpus)
            if (g.TempC is { } t) sensors.Add((g.Id, t));

        int start = Math.Clamp(st.TempAlertStart, 30, 95);
        foreach (var (name, t) in sensors)
        {
            int lvl = t >= start ? (int)Math.Floor((t - start) / Step) + 1 : 0;
            _level.TryGetValue(name, out int last);

            if (lvl > last)
            {
                _level[name] = lvl;
                if ((DateTime.UtcNow - _lastBeep).TotalSeconds >= 10)     // no machine-gun beeping when several sensors rise together
                {
                    _lastBeep = DateTime.UtcNow;
                    Play(lvl == 1 ? 1 : 2);
                    notify($"{name} is {t:0}°C");
                }
            }
            else if (lvl < last && t < start + Step * (last - 1) - 3)     // 3°C of slack so it doesn't re-alert while hovering at a limit
            {
                _level[name] = lvl;
            }
        }
    }

    // ───────────────────────── the sound ─────────────────────────
    private static byte[]? _one, _two;

    /// <summary>Plays one or two gentle beeps (also used by the "Test beep" button).</summary>
    public static void Play(int count)
    {
        try
        {
            byte[] data = count <= 1 ? (_one ??= Build(1)) : (_two ??= Build(2));
            var player = new SoundPlayer(new MemoryStream(data));
            player.Play();   // asynchronous
        }
        catch { /* no sound device: stay silent */ }
    }

    /// <summary>A short soft tone: 880 Hz with a quiet overtone, fast fade-in and a smooth fade-out, at low volume.</summary>
    private static byte[] Build(int beeps)
    {
        const int rate = 22050;
        const double toneSec = 0.16, gapSec = 0.14, amp = 0.22;
        int toneN = (int)(rate * toneSec), gapN = (int)(rate * gapSec);
        int total = beeps * toneN + (beeps - 1) * gapN + rate / 20;
        var pcm = new short[total];

        for (int b = 0; b < beeps; b++)
        {
            int off = b * (toneN + gapN);
            for (int i = 0; i < toneN; i++)
            {
                double t = i / (double)rate;
                double attack = Math.Min(1.0, i / (rate * 0.012));
                double decay = Math.Pow(1.0 - i / (double)toneN, 1.6);
                double v = Math.Sin(2 * Math.PI * 880 * t) + 0.25 * Math.Sin(2 * Math.PI * 1760 * t);
                pcm[off + i] = (short)(v / 1.25 * attack * decay * amp * short.MaxValue);
            }
        }

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int dataLen = pcm.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in pcm) w.Write(s);
        return ms.ToArray();
    }
}
