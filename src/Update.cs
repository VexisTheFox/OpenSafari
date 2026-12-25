// OpenSafari.exe --update: fetches the newest WebKit build that Playwright publishes, builds this app against it, runs the
// self-test on a hidden desktop, and only then makes it the version OpenSafari.cmd starts. The previous version stays on disk.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

static class Update
{
    static readonly string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\"));
    static readonly string pointer = Path.Combine(root, "current.txt"), log = Path.Combine(root, "update.log");

    // Once a day, in its own process so that closing the browser does not interrupt it.
    public static void StartIfDue()
    {
        if (Environment.GetEnvironmentVariable("OPENSAFARI_PROFILE") != null || !File.Exists(pointer)) return;
        if (File.Exists(log) && DateTime.UtcNow - File.GetLastWriteTimeUtc(log) < TimeSpan.FromDays(1)) return;
        Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--update") { UseShellExecute = false });
    }

    public static int Run()
    {
        StreamWriter report;
        try { report = new StreamWriter(new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true }; }
        catch (IOException) { return 1; } // another update is running
        using (report)
        {
            try { return Run(text => report.WriteLine(DateTime.Now.ToString("s") + " " + text)); }
            catch (Exception e) { report.WriteLine("failed, still using the old version: " + e); return 1; }
        }
    }

    static int Run(Action<string> say)
    {
        var current = File.ReadAllText(pointer).Trim();
        int newest;
        using (var web = new WebClient())
        {
            var version = (string)Json(web.DownloadString("https://registry.npmjs.org/playwright-core/latest"))["version"];
            var browsers = (IEnumerable)Json(web.DownloadString("https://raw.githubusercontent.com/microsoft/playwright/v" + version + "/packages/playwright-core/browsers.json"))["browsers"];
            newest = int.Parse((string)browsers.Cast<Dictionary<string, object>>().First(b => (string)b["name"] == "webkit")["revision"]);
            say("installed " + current + ", newest webkit-" + newest);
            if (newest <= int.Parse(current.Substring("webkit-".Length))) return 0;

            var folder = Path.Combine(root, "browser", "webkit-" + newest);
            if (!Directory.Exists(folder))
            {
                string zip = folder + ".zip", partial = folder + ".partial";
                web.DownloadFile("https://cdn.playwright.dev/dbazure/download/playwright/builds/webkit/" + newest + "/webkit-win64.zip", zip);
                if (Directory.Exists(partial)) Directory.Delete(partial, true);
                ZipFile.ExtractToDirectory(zip, partial);
                File.Delete(zip);
                Directory.Move(partial, folder);
            }
        }
        var name = "webkit-" + newest;
        say("building against " + name);
        if (OnHiddenDesktop("cmd.exe /c \"\"" + Path.Combine(root, "build.cmd") + "\" " + name + "\"", 120) != 0) { say("build failed, still using " + current); return 1; }

        var scratch = Path.Combine(Path.GetTempPath(), "opensafari-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(scratch, "downloads"));
        Environment.SetEnvironmentVariable("OPENSAFARI_PROFILE", Path.Combine(scratch, "profile"));
        Environment.SetEnvironmentVariable("OPENSAFARI_DOWNLOADS", Path.Combine(scratch, "downloads"));
        Environment.SetEnvironmentVariable("OPENSAFARI_LOG", Path.Combine(scratch, "test.log"));
        int failures = OnHiddenDesktop("\"" + Path.Combine(root, "browser", name, "OpenSafari.exe") + "\" --selftest", 600);
        if (File.Exists(Path.Combine(scratch, "test.log"))) say("self-test:\r\n" + File.ReadAllText(Path.Combine(scratch, "test.log")));
        try { Directory.Delete(scratch, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        if (failures != 0) { say("self-test failed (" + failures + "), still using " + current); return 1; }

        File.WriteAllText(pointer + ".new", name);
        File.Replace(pointer + ".new", pointer, null);
        say("done, the next start uses " + name);
        return 0;
    }

    static Dictionary<string, object> Json(string text) { return (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(text); }

    // The self-test opens windows and dialogs; on a desktop of its own they never appear in front of the user.
    static int OnHiddenDesktop(string command, int seconds)
    {
        const uint AllAccess = 0x10000000, NoWindow = 0x08000000;
        var desktop = CreateDesktop("OpenSafariUpdate", null, IntPtr.Zero, 0, AllAccess, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        var start = new StartupInfo { Desktop = "OpenSafariUpdate" };
        start.Size = Marshal.SizeOf(start);
        ProcessInfo info;
        try
        {
            if (!CreateProcess(null, new System.Text.StringBuilder(command), IntPtr.Zero, IntPtr.Zero, false, NoWindow, IntPtr.Zero, root, ref start, out info)) throw new System.ComponentModel.Win32Exception();
            int code;
            if (WaitForSingleObject(info.Process, seconds * 1000) != 0) { TerminateProcess(info.Process, 99); code = 99; }
            else GetExitCodeProcess(info.Process, out code);
            CloseHandle(info.Process);
            CloseHandle(info.Thread);
            return code;
        }
        finally { CloseDesktop(desktop); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo { public int Size; public string Reserved, Desktop, Title; public int X, Y, XSize, YSize, XChars, YChars, Fill, Flags; public short Show, Reserved2; public IntPtr Reserved3, Input, Output, Error; }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string app, System.Text.StringBuilder command, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfo start, out ProcessInfo info);
    [DllImport("kernel32.dll")] static extern int WaitForSingleObject(IntPtr h, int milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
