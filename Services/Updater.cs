using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace HusnexaLiveGauge.Services;

/// <summary>
/// Looks for a newer release on GitHub and installs it into Program Files. The app is elevated, so the download is
/// only accepted over HTTPS from this project's releases, its SHA-256 must match the one GitHub publishes, and it is
/// unpacked in a folder that ordinary programs cannot write to.
/// </summary>
public static class Updater
{
    private const string LatestUrl = "https://api.github.com/repos/Husnexa/Husnexa-Live-Gauge/releases/latest";
    private const string DownloadPrefix = "https://github.com/Husnexa/Husnexa-Live-Gauge/releases/download/";
    private const string AssetName = "HusnexaLiveGauge.zip";
    private const string ExeName = "HusnexaLiveGauge.exe";

    public sealed record Release(Version Version, string Url, string Sha256);

    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static HttpClient Client()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("HusnexaLiveGauge");
        return c;
    }

    /// <summary>The newest release if it is newer than this app, else null. Throws if GitHub can't be reached.</summary>
    public static async Task<Release?> CheckAsync()
    {
        using var http = Client();
        using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestUrl).ConfigureAwait(false));
        var release = Parse(doc.RootElement);
        return release != null && release.Version > Current ? release : null;
    }

    private static Release? Parse(JsonElement root)
    {
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V'), out var v)) return null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != AssetName) continue;
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            string digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal) || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return null;
            return new Release(new Version(v.Major, v.Minor, Math.Max(0, v.Build)), url, digest[7..]);
        }
        return null;
    }

    /// <summary>Downloads, verifies and installs a release into <paramref name="targetDir"/>. Returns the new exe.</summary>
    public static async Task<string> InstallAsync(Release release, string targetDir)
    {
        string work = Path.Combine(targetDir, "update");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        try
        {
            string zip = Path.Combine(work, AssetName);
            using (var http = Client())
            using (var source = await http.GetStreamAsync(release.Url).ConfigureAwait(false))
            using (var file = File.Create(zip))
                await source.CopyToAsync(file).ConfigureAwait(false);

            using (var fs = File.OpenRead(zip))
                if (!Convert.ToHexString(SHA256.HashData(fs)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download is damaged or was changed (checksum mismatch).");

            string unpacked = Path.Combine(work, "files");
            Unpack(zip, unpacked);
            if (!File.Exists(Path.Combine(unpacked, ExeName))) throw new InvalidDataException("The download does not contain the app.");
            Replace(unpacked, targetDir);
            return Path.Combine(targetDir, ExeName);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    private static void Unpack(string zip, string to)
    {
        string root = Path.GetFullPath(to) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zip);
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/')) continue;
            if (name.StartsWith("HusnexaLiveGauge/", StringComparison.Ordinal)) name = name["HusnexaLiveGauge/".Length..];
            string path = Path.GetFullPath(Path.Combine(to, name));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe path in the download.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, true);
        }
    }

    /// <summary>Moves the new files into place. Files in use are renamed aside; on any error the old ones come back.</summary>
    private static void Replace(string from, string to)
    {
        var done = new List<(string dest, string? old)>();
        try
        {
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories).ToList())
            {
                string dest = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                string? old = null;
                if (File.Exists(dest))
                {
                    old = dest + "." + Guid.NewGuid().ToString("N")[..8] + ".old";
                    File.Move(dest, old);
                }
                done.Add((dest, old));
                File.Move(file, dest);
            }
        }
        catch
        {
            foreach (var (dest, old) in done)
            {
                try
                {
                    if (File.Exists(dest)) File.Delete(dest);
                    if (old != null) File.Move(old, dest);
                }
                catch (Exception ex) { Safe.Log("update rollback", ex); }
            }
            throw;
        }
    }

    /// <summary>Removes files the previous version left behind.</summary>
    public static void CleanUp(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*.old", SearchOption.AllDirectories))
                try { File.Delete(f); } catch { /* still in use: next start */ }
        }
        catch { }
    }
}
