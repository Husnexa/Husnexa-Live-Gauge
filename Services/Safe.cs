using System;
using System.IO;
using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace HusnexaLiveGauge.Services;

/// <summary>Small safety helpers. The app runs as administrator, so it must be careful about what it starts and where it writes.</summary>
public static class Safe
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HusnexaLiveGauge");

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetDefaultDllDirectories(uint flags);

    /// <summary>Stops DLLs being picked up from the current folder or PATH (only the app folder and System32).</summary>
    public static void HardenDllSearch()
    {
        try { SetDefaultDllDirectories(0x1000 /* LOAD_LIBRARY_SEARCH_DEFAULT_DIRS */); } catch { }
    }

    /// <summary>Full path of a Windows tool, so a look-alike next to the app is never started instead.</summary>
    public static string SystemTool(string name) => Path.Combine(Environment.SystemDirectory, name);

    /// <summary>True if the path, or any folder above it inside our data folder, is a junction / symbolic link.</summary>
    private static bool IsLinked(string path)
    {
        for (string? p = path; p != null && p.StartsWith(DataDir, StringComparison.OrdinalIgnoreCase); p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                return true;
        return false;
    }

    private static void Check(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (IsLinked(path)) throw new IOException("Refusing to write through a link: " + path);
    }

    /// <summary>Writes a whole file so that a crash or power cut leaves either the old or the new version, plus a .bak.</summary>
    public static void WriteAtomic(string path, string text)
    {
        Check(path);
        var tmp = path + ".tmp";
        Check(tmp);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var w = new StreamWriter(fs))
        {
            w.Write(text);
            w.Flush();
            fs.Flush(true);
        }
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true);
        else File.Move(tmp, path);
    }

    public static void Append(string path, string text)
    {
        Check(path);
        File.AppendAllText(path, text, System.Text.Encoding.UTF8);
    }

    private static int _errors;

    /// <summary>Notes an unexpected error in error.log (at most 50 per run), so problems are not silent.</summary>
    public static void Log(string where, Exception ex)
    {
        if (System.Threading.Interlocked.Increment(ref _errors) > 50) return;
        try
        {
            var path = Path.Combine(DataDir, "error.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
            Append(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}");
        }
        catch { }
    }
}
