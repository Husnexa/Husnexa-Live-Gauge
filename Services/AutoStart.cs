using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace HusnexaLiveGauge.Services;

/// <summary>
/// "Start with Windows": a logon task with administrator rights. Such a task must only ever point at a file
/// that ordinary programs cannot replace, so the app first copies itself into Program Files.
/// </summary>
public static class AutoStart
{
    private const string TaskName = "HusnexaLiveGauge";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static readonly string InstallDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Husnexa Live Gauge");

    public static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private static (int code, string output) Schtasks(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Safe.SystemTool("schtasks.exe"), args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var err = p.StandardError.ReadToEndAsync();
            var outp = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(15000)) { p.Kill(); return (-1, ""); }
            _ = err.Result;
            return (p.ExitCode, outp.Result);
        }
        catch { return (-1, ""); }
    }

    /// <summary>The program the existing task starts, or null when there is no task.</summary>
    private static string? TaskTarget()
    {
        var (code, xml) = Schtasks($"/query /tn {TaskName} /xml");
        if (code != 0) return null;
        var m = Regex.Match(xml, "<Command>(.*?)</Command>", RegexOptions.Singleline);
        return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim().Trim('"')) : "";
    }

    public static bool IsEnabled() => TaskTarget() != null;

    private static bool IsProtected(string path) =>
        Path.GetFullPath(path).StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns the path the task should start: this exe if it is already protected, else its copy in Program Files.</summary>
    private static string? ProtectedExe()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return null;
        if (IsProtected(exe)) return exe;

        // only a published single-file build can be copied (a developer build has many loose files)
#pragma warning disable IL3000
        if (!string.IsNullOrEmpty(typeof(AutoStart).Assembly.Location)) return null;
#pragma warning restore IL3000

        string source = Path.GetDirectoryName(exe)!;
        Directory.CreateDirectory(InstallDir);
        string target = Path.Combine(InstallDir, Path.GetFileName(exe));
        File.Copy(exe, target, true);
        // only the files the release ships with, never "every DLL in the folder" (it may be a Downloads folder)
        var files = Directory.GetFiles(source, "*_cor3.dll").Select(f => Path.GetFileName(f)!)
            .Concat(new[] { "MonoPosixHelper.dll", "libMonoPosixHelper.dll", @"amd64\KernelTraceControl.dll", @"amd64\msdia140.dll",
                            "LICENSE.txt", "THIRD-PARTY-NOTICES.md", "README.txt" });
        foreach (var name in files)
        {
            var f = Path.Combine(source, name);
            if (!File.Exists(f)) continue;
            var to = Path.Combine(InstallDir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to, true);
        }
        return target;
    }

    /// <summary>Needs administrator. False (with a reason) if the task could not be created safely.</summary>
    public static bool Enable(out string error) => Enable(null, out error);

    /// <summary>Points the start-up task at a freshly installed copy.</summary>
    public static bool EnableFor(string exe) => Enable(exe, out _);

    private static bool Enable(string? installed, out string error)
    {
        error = "";
        try
        {
            if (!IsElevated()) { error = "Administrator rights are needed."; return false; }
            string? exe = installed != null && IsProtected(installed) ? installed : ProtectedExe();
            if (exe == null) { error = "Start-up can only be set up from the released app (or from a copy in Program Files)."; return false; }

            string user;
            using (var id = WindowsIdentity.GetCurrent()) user = id.Name;
            static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? s;
            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Starts Husnexa Live Gauge at sign-in (administrator mode, no prompt).</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(user)}</UserId><Delay>PT10S</Delay></LogonTrigger></Triggers>
  <Principals><Principal id=""A""><UserId>{Esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <StartWhenAvailable>true</StartWhenAvailable>
    <Enabled>true</Enabled>
  </Settings>
  <Actions Context=""A""><Exec><Command>{Esc(exe)}</Command><Arguments>--tray</Arguments><WorkingDirectory>{Esc(Path.GetDirectoryName(exe)!)}</WorkingDirectory></Exec></Actions>
</Task>";
            // the task file is written where only administrators can touch it, under a random name
            Directory.CreateDirectory(InstallDir);
            string tmp = Path.Combine(InstallDir, Path.GetRandomFileName() + ".xml");
            File.WriteAllText(tmp, xml, System.Text.Encoding.Unicode);
            int rc = Schtasks($"/create /tn {TaskName} /xml \"{tmp}\" /f").code;
            try { File.Delete(tmp); } catch { }
            if (rc != 0) { error = "Windows did not accept the start-up task."; return false; }
            RemoveRunKey();
            return true;
        }
        catch (Exception ex) { Safe.Log("autostart", ex); error = ex.Message; return false; }
    }

    public static void Disable()
    {
        RemoveRunKey();
        if (IsElevated()) Schtasks($"/delete /tn {TaskName} /f");
    }

    /// <summary>Moves a task made by an older version (pointing at an unprotected or missing file) to the safe copy.</summary>
    public static void Repair()
    {
        if (!IsElevated()) return;
        string? target = TaskTarget();
        if (target == null) return;
        if (target.Length > 0 && IsProtected(target) && File.Exists(target)) return;
        if (!Enable(out _)) Disable();          // never leave an unsafe administrator task behind
    }

    private static void RemoveRunKey()
    {
        try { using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath); k.DeleteValue(TaskName, false); } catch { }
    }
}
