// The downloads list for both engines: what the toolbar button shows, kept in profile\downloads.txt.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

sealed class Download : INotifyPropertyChanged
{
    public enum Is { Running, Stopped, Failed, Finished }

    public string Url = "", Target = "", Partial = "", Error = ""; // Partial: where WebKit writes until the file is complete
    public long Received, Total; // Total 0 = unknown
    public Is State;
    public bool Choosing, Complete, Replace; // Replace: the user agreed to overwrite a file. "Ask for each download": the user is choosing its place; it is waiting for that
    public DateTime Ended;
    public Action Stop, Resume, Poll, Forget; // set by the engine: Resume continues a stopped file, Forget ends it for good
    long before;
    double speed;

    public event PropertyChangedEventHandler PropertyChanged;
    public void Tell() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); }

    public string Name { get { return Path.GetFileName(Target); } }
    public ImageSource Icon { get { return Downloads.IconOf(Target); } }
    public bool Running { get { return State == Is.Running; } }
    public bool Finished { get { return State == Is.Finished; } }
    public bool SizeKnown { get { return Total > 0 && Received <= Total; } } // websites may send a file packed, then it grows past its announced size
    public bool SizeUnknown { get { return !SizeKnown; } }
    public double Part { get { return SizeKnown ? (double)Received / Total : 0; } }
    public bool CanRestart { get { return !Running && !Finished && (Resume != null || Url.StartsWith("http")); } }
    public string RestartText { get { return Resume != null ? "Resume downloading" : "Reload"; } }

    public string Status
    {
        get
        {
            if (Finished) return Size(Received);
            var amount = Size(Received) + " of " + (SizeKnown ? Size(Total) : "?");
            if (State == Is.Stopped) return amount + " — stopped";
            if (State == Is.Failed) return Error;
            if (speed < 1) return amount;
            double seconds = (Total - Received) / speed;
            return amount + " (" + Size(speed) + "/sec)" + (!SizeKnown ? "" : seconds < 60 ? " — " + Count(seconds, "second") : seconds < 3600 ? " — " + Count(seconds / 60, "minute") : " — " + Count(seconds / 3600, "hour"));
        }
    }

    public void Measure(double seconds)
    {
        double now = Math.Max(0, Received - before) / seconds;
        speed = before == 0 ? now : speed * 0.8 + now * 0.2;
        before = Received;
    }

    static string Count(double n, string unit) { int i = Math.Max(1, (int)Math.Ceiling(n)); return i + " " + unit + (i == 1 ? "" : "s") + " left"; }

    public static string Size(double bytes)
    {
        var units = new[] { "bytes", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (bytes >= 1000 && i < units.Length - 1) { bytes /= 1000; i++; }
        return bytes.ToString(i < 2 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[i];
    }
}

static class Downloads
{
    static readonly string file = Path.Combine(WebView.Profile, "downloads.txt");
    static readonly string[] safe = "jpg jpeg png gif webp bmp heic avif tif tiff mp3 m4a aac wav flac ogg mp4 m4v mov mkv webm avi mpg txt pdf".Split(' ');
    static readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(0.4) };
    static readonly Stopwatch sinceTick = new Stopwatch();
    static System.Threading.Mutex only;
    public static bool Alone { get; private set; } // no other window had this profile open when this one started
    static readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>();
    public static readonly ObservableCollection<Download> List = new ObservableCollection<Download>(Load());
    public static event Action Changed;

    static Downloads()
    {
        timer.Tick += delegate
        {
            double seconds = Math.Max(0.01, sinceTick.Elapsed.TotalSeconds);
            sinceTick.Restart();
            foreach (var d in Running) { if (d.Poll != null) d.Poll(); d.Measure(seconds); d.Tell(); }
            if (Running.Length == 0) timer.Stop();
            Tell();
        };
        Prune();
    }

    public static Download[] Running { get { return List.Where(d => d.Running).ToArray(); } }
    static void Tell() { if (Changed != null) Changed(); }

    // ---- where files go

    static string KnownFolder()
    {
        string path;
        return SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out path) == 0 ? path : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
    public static string Folder { get { return Environment.GetEnvironmentVariable("OPENSAFARI_DOWNLOADS") ?? (Settings.Get("download.folder") != "" ? Settings.Get("download.folder") : KnownFolder()); } }

    // The name comes from the website: keep only a safe file name, and never one that exists or that another download is about to get.
    public static string Reserve(string suggested, string folder = null)
    {
        var name = Clean(suggested);
        folder = folder ?? Folder;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        for (int i = 2; File.Exists(path) || File.Exists(path + ".download") || List.Any(d => (d.Running || !d.Finished && d.Resume != null) && d.Target.Equals(path, StringComparison.OrdinalIgnoreCase)); i++)
            path = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " " + i + Path.GetExtension(name));
        return path;
    }

    static string Clean(string name)
    {
        name = Whole(name);
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim(' ', '.');
        if (name == "") name = "download";
        if (name.Length > 120) name = name.Substring(0, 60) + name.Substring(name.Length - 60);
        return Whole(name); // the cut may have split an emoji
    }
    static string Whole(string name) { return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(name)).Replace("\uFFFD", ""); }

    public static string PickFolder(Window owner)
    {
        // WPF has no folder dialog. In a save dialog the folder counts, not the name.
        var pick = new Microsoft.Win32.SaveFileDialog { Title = "Choose the folder for downloads, then press Save", InitialDirectory = Folder, FileName = "Save in this folder", CheckPathExists = true, OverwritePrompt = false };
        return pick.ShowDialog(owner) == true ? Path.GetDirectoryName(pick.FileName) : null;
    }

    // "Ask for each download": null if the user cancels.
    public static string PickFile(string path)
    {
        var pick = new Microsoft.Win32.SaveFileDialog { Title = "Save the Download As", InitialDirectory = Path.GetDirectoryName(path), FileName = Path.GetFileName(path), Filter = "All files|*.*" };
        return pick.ShowDialog(Application.Current.MainWindow) == true ? pick.FileName : null;
    }

    // ---- what happens to them

    public static void Start(Download d)
    {
        d.State = Download.Is.Running;
        if (!List.Contains(d)) List.Insert(0, d);
        sinceTick.Restart();
        timer.Start();
        Save();
        d.Tell();
        Tell();
    }

    public static void End(Download d, Download.Is state, string error = "")
    {
        d.State = state;
        d.Error = error;
        d.Ended = DateTime.Now;
        if (state == Download.Is.Finished)
        {
            Mark(d.Target);
            if (Settings.Get("download.clear") == "done") List.Remove(d);
            if (Settings.On("download.open") && safe.Contains(Path.GetExtension(d.Target).TrimStart('.').ToLowerInvariant())) Open(d);
        }
        Save();
        d.Tell();
        Tell();
    }

    // A download that never got as far as a file.
    public static void Fail(string name, string url, string error)
    {
        var d = new Download { Target = name == "" ? "Unknown" : Clean(name), Url = url };
        List.Insert(0, d);
        End(d, Download.Is.Failed, error);
    }

    // Moves a complete WebKit download to its real name. A virus scanner may still be reading it, so try for a while.
    public static async void Complete(Download d)
    {
        Mark(d.Partial);
        for (int i = 0; ; i++)
        {
            try
            {
                var folder = Path.GetDirectoryName(d.Target);
                if (!folder.Equals(Path.GetDirectoryName(d.Partial), StringComparison.OrdinalIgnoreCase))
                {
                    // Perhaps another drive, where this copies the whole file: first beside its place, so a failure does not cost the old file.
                    string from = d.Partial, near = Reserve(d.Name + ".download", folder);
                    d.Partial = near; // if the browser ends now, the next start removes the unfinished copy, not the complete file
                    Save();
                    try { await Task.Run(() => File.Move(from, near)); }
                    catch { d.Partial = from; throw; }
                }
                if (File.Exists(d.Target) && !d.Replace) d.Target = Reserve(d.Name, folder); // another program put a file there meanwhile
                if (File.Exists(d.Target)) File.Replace(d.Partial, d.Target, null, true); else File.Move(d.Partial, d.Target);
                break;
            }
            catch (Exception e)
            {
                if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                bool full = (e.HResult & 0xFFFF) == 112;
                if (full || i == 15) { End(d, Download.Is.Failed, "The file is complete, but could not be renamed from " + Path.GetFileName(d.Partial) + ": " + e.Message); return; }
            }
            await Task.Delay(200);
        }
        End(d, Download.Is.Finished);
    }

    // Tells Windows that the file came from the internet, so it warns before running a program.
    static void Mark(string path)
    {
        if (!File.Exists(path)) return;
        try { using (var f = new FileStream(CreateFile(path + ":Zone.Identifier", 0x40000000, 0, IntPtr.Zero, 1, 0, IntPtr.Zero), FileAccess.Write)) { var text = Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n"); f.Write(text, 0, text.Length); } }
        catch (ArgumentException) { } // already marked by the Edge engine, or a drive that cannot store marks
    }

    public static void Open(Download d)
    {
        if (!File.Exists(d.Target)) { Say(d, "The file “" + d.Name + "” can’t be opened because it has moved since you downloaded it."); return; }
        try { Process.Start(d.Target); }
        catch (Win32Exception e) { if (e.NativeErrorCode != 1223) Say(d, "The file “" + d.Name + "” can’t be opened: " + e.Message); } // 1223 = the user said no to Windows' own warning
    }

    public static void Reveal(Download d)
    {
        var path = File.Exists(d.Target) ? d.Target : File.Exists(d.Partial) ? d.Partial : null;
        if (path != null) Process.Start("explorer.exe", "/select,\"" + path + "\"");
        else Say(d, "The file “" + d.Name + "” can’t be shown because it has moved since you downloaded it.");
    }

    static void Say(Download d, string text) { MessageBox.Show(Application.Current.MainWindow, text, "Downloads"); }

    public static void Remove(Download d)
    {
        if (!d.Finished && d.Forget != null) d.Forget();
        List.Remove(d);
        Save();
        Tell();
    }

    public static void Clear() { foreach (var d in List.Where(d => !d.Running).ToArray()) Remove(d); }

    // ---- the saved list

    // Called at start, once in a while, and when the setting changes.
    public static void Prune()
    {
        if (Settings.Get("download.clear") != "day") return;
        foreach (var d in List.Where(d => !d.Running && DateTime.Now - d.Ended > TimeSpan.FromDays(1)).ToArray()) Remove(d);
    }

    public static void Quit() { if (Settings.Get("download.clear") == "quit") Clear(); else Save(); }

    static void Save()
    {
        Func<string, string> clean = s => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        try { Library.Write(file, List.Select(d => string.Join("\t", d.State, clean(d.Target), clean(d.Partial), clean(d.Url), d.Received, d.Total, d.Ended.ToString("s"), clean(d.Error)))); }
        catch (IOException) { } // the files themselves are safe
        catch (UnauthorizedAccessException) { }
    }

    static List<Download> Load()
    {
        var list = new List<Download>();
        bool alone;
        only = new System.Threading.Mutex(false, "OpenSafari " + WebView.Profile.ToLowerInvariant().Replace('\\', '/'), out alone); // exists while a window with this profile is open
        Alone = alone;
        if (!File.Exists(file)) return list;
        foreach (var x in File.ReadAllLines(file).Select(line => line.Split('\t')).Where(x => x.Length == 8))
        {
            var d = new Download { Target = x[1], Partial = x[2], Url = x[3], Error = x[7] };
            if (!Enum.TryParse(x[0], out d.State) || !long.TryParse(x[4], out d.Received) || !long.TryParse(x[5], out d.Total) || !DateTime.TryParse(x[6], CultureInfo.InvariantCulture, DateTimeStyles.None, out d.Ended)) continue;
            if (d.Running)
            {
                if (!alone) continue; // it may be running in the other window
                d.State = Download.Is.Stopped;
                d.Ended = DateTime.Now;
                try { if (d.Partial.EndsWith(".download")) File.Delete(d.Partial); } // WebKit cannot continue it
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            list.Add(d);
        }
        return list;
    }

    // ---- Windows

    public static ImageSource IconOf(string path)
    {
        ImageSource icon;
        var kind = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : Path.GetExtension(path); // programs have their own icon
        if (icons.TryGetValue(kind, out icon)) return icon;
        var info = new FileInfoW();
        const uint GetIcon = 0x100, ByName = 0x10;
        SHGetFileInfo(path, 0x80, ref info, (uint)Marshal.SizeOf(info), GetIcon | (File.Exists(path) ? 0 : ByName));
        if (info.Icon == IntPtr.Zero) return null;
        icon = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, null);
        DestroyIcon(info.Icon);
        return icons[kind] = icon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfoW
    {
        public IntPtr Icon; public int Index; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attributes, ref FileInfoW info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint create, uint flags, IntPtr template);
}
