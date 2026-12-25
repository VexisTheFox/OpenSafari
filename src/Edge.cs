// A tab for sites whose films WebKit on Windows cannot play, most of them because they are protected against copying. They run in the Edge engine that
// ships with Windows. Its cookies are separate from the WebKit tabs'.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

sealed class EdgeView : IPage
{
    static readonly string[] guarded = { "netflix.com", "disneyplus.com", "primevideo.com", "hbomax.com", "max.com", "open.spotify.com", "vimeo.com", "oneplay.cz", "voyo.cz",
        "youtube.com", "youtu.be" }; // YouTube plays in WebKit too, but its servers send this browser nothing more after about a minute
    static readonly string[] open = { "twitch.tv" }; // Stream.js plays them in WebKit, if the engine could be made fast enough
    static readonly string[] sites = Engine.PlaysVideo ? guarded : guarded.Concat(open).ToArray();

    readonly IBrowser browser;
    readonly WebView2 view;
    readonly List<Download> downloads = new List<Download>();
    string pending, script;
    bool closed, dead; // dead: the process of the Edge engine ended, and its control only throws from then on

    public static bool Wants(string url)
    {
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https" && u.Scheme != "http") return false;
        var choice = Settings.Site("engine", Pages.Host(url));
        return choice == "edge" || choice != "webkit" && sites.Any(s => u.Host.Equals(s, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));
    }

    public EdgeView(IBrowser browser)
    {
        this.browser = browser;
        view = new WebView2 { CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = Path.Combine(WebView.Profile, "edge") } };
        view.CoreWebView2InitializationCompleted += async (s, e) =>
        {
            if (e.InitializationException is WebView2RuntimeNotFoundException) { var later = view.Dispatcher.BeginInvoke(new Action(Missing)); return; } // the address is not known yet
            if (!e.IsSuccess) { browser.Alert(this, "Streaming tab", "This site needs the Edge engine (WebView2), which did not start: " + e.InitializationException.Message); return; }
            var core = view.CoreWebView2;
            core.DocumentTitleChanged += delegate { browser.TabChanged(this); };
            core.SourceChanged += delegate { if (core.Source != "about:blank") pending = core.Source; browser.TabChanged(this); };
            core.ProcessFailed += (o, f) =>
            {
                if (f.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
                dead = true;
                Loading = false;
                End();
                browser.Fullscreen(false);
                browser.TabChanged(this);
            };
            core.HistoryChanged += delegate { browser.TabChanged(this); };
            core.NavigationStarting += delegate { Loading = true; browser.TabChanged(this); };
            core.NavigationCompleted += delegate { Loading = false; browser.TabChanged(this); };
            core.ContentLoading += delegate { Paused = false; Blocked = null; ApplyZoom(); };
            core.NewWindowRequested += (o, n) =>
            {
                n.Handled = true;
                var policy = Settings.Site("popups", Pages.Host(Url));
                if (n.IsUserInitiated || policy == "allow") browser.OpenLink(n.Uri);
                else if (policy == "notify") browser.Block(this, n.Uri);
            };
            core.DownloadStarting += (o, d) => MaySave(d);
            core.WindowCloseRequested += delegate { browser.CloseTab(this); };
            core.ContainsFullScreenElementChanged += delegate { browser.Fullscreen(core.ContainsFullScreenElement); };
            await Apply();
            if (pending != null && !closed && !dead) core.Navigate(pending);
        };
        view.EnsureCoreWebView2Async();
    }

    // Part of Windows 11 and of most Windows 10 computers.
    public static bool Installed { get { try { return CoreWebView2Environment.GetAvailableBrowserVersionString() != null; } catch (WebView2RuntimeNotFoundException) { return false; } } }

    void Missing()
    {
        var url = pending;
        var answer = MessageBox.Show("This website needs Microsoft’s “WebView2 Runtime”, which is not installed on this computer.\n\nYes: open Microsoft’s download page\nNo: open the website in your usual browser", "Streaming tab", MessageBoxButton.YesNoCancel);
        if (answer == MessageBoxResult.Yes) browser.OpenLink("https://developer.microsoft.com/microsoft-edge/webview2/consumer/");
        if (answer == MessageBoxResult.No && url != null) System.Diagnostics.Process.Start(url);
    }

    public UIElement Element { get { return view; } }
    public CoreWebView2 Core { get { return dead ? null : view.CoreWebView2; } }
    public string Title { get { return dead ? "This tab stopped. Reload to continue." : Core == null ? "" : Core.DocumentTitle; } }
    public string Url { get { return Core == null || Core.Source == "about:blank" ? pending ?? "" : Core.Source; } }
    public bool Loading { get; private set; }
    public double Progress { get { return Loading ? 0.5 : 0; } }
    public bool CanGoBack { get { return !dead && view.CanGoBack; } }
    public bool CanGoForward { get { return !dead && view.CanGoForward; } }
    public void Back() { if (!dead) view.GoBack(); }
    public void Forward() { if (!dead) view.GoForward(); }
    public void Reload() { if (dead) browser.Reopen(this, pending); else if (Core != null) view.Reload(); }
    public void Stop() { if (Core != null) view.Stop(); }
    public void Load(string url) { if (dead) { browser.Reopen(this, url); return; } pending = url; if (Core != null) Core.Navigate(url); }
    public void Zoom(double factor) { if (!dead) Settings.Zoom(Pages.Host(Url), view.ZoomFactor, factor); }
    public void ApplyZoom() { if (!dead) view.ZoomFactor = Settings.ZoomOf(Pages.Host(Url)); }
    public string Blocked { get; set; }
    public bool Paused { get; private set; }
    public void Pause(bool on) { if (Core != null) { Paused = on; Core.ExecuteScriptAsync(Pages.MotionMessage(on)); } }
    public void TakeFocus() { if (!dead) view.Focus(); }

    // The downloads of a disposed or dead view can only be started again.
    void End()
    {
        foreach (var d in downloads)
        {
            d.Stop = d.Resume = d.Forget = d.Poll = null;
            if (d.Running) Downloads.End(d, Download.Is.Failed, "The Edge engine stopped."); else d.Tell();
        }
        if (closed) view.Dispose();
    }

    // A download would end with its tab, so a closed tab stays alive, silent and empty, until its files are complete.
    public void Dispose()
    {
        closed = true;
        if (!downloads.Any(d => d.Running)) { End(); return; }
        Core.IsMuted = true;
        Core.Navigate("about:blank");
    }

    // The settings that this engine has a counterpart for; they count for pages opened from now on.
    public async Task Apply()
    {
        if (Core == null) return;
        try
        {
            Core.Settings.IsScriptEnabled = Settings.On("javascript");
            if (script != null) Core.RemoveScriptToExecuteOnDocumentCreated(script);
            script = await Core.AddScriptToExecuteOnDocumentCreatedAsync(Pages.MotionScript);
            var motion = Settings.Get("motion");
            await Core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", "{\"features\":[{\"name\":\"prefers-reduced-motion\",\"value\":\"" + (motion == "on" ? "reduce" : motion == "off" ? "no-preference" : "") + "\"}]}");
        }
        catch (InvalidOperationException) { } // the tab was closed meanwhile
        catch (System.Runtime.InteropServices.COMException) { }
    }

    void MaySave(CoreWebView2DownloadStartingEventArgs d)
    {
        d.Handled = true; // no list of Edge's own
        var wait = d.GetDeferral();
        browser.AllowDownload(this, Pages.Host(Url), yes => view.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (closed || dead) return;
            try { if (yes) Save(d); else d.Cancel = true; wait.Complete(); }
            catch (InvalidOperationException) { } // the tab was closed while the user chose a place
        })));
    }

    void Save(CoreWebView2DownloadStartingEventArgs d)
    {
        var op = d.DownloadOperation;
        string path;
        try { path = Downloads.Reserve(Path.GetFileName(d.ResultFilePath)); }
        catch (Exception e)
        {
            if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
            d.Cancel = true;
            Downloads.Fail(Path.GetFileName(d.ResultFilePath), op.Uri, e.Message);
            return;
        }
        if (Settings.On("download.ask")) path = Downloads.PickFile(path);
        if (path == null) { d.Cancel = true; return; }
        d.ResultFilePath = path;
        var row = new Download { Url = op.Uri, Target = path };
        row.Poll = () => { row.Received = op.BytesReceived; row.Total = (long)(op.TotalBytesToReceive ?? 0); };
        row.Stop = op.Pause;
        row.Resume = op.Resume;
        row.Forget = op.Cancel;
        op.StateChanged += delegate
        {
            row.Poll();
            if (op.State == CoreWebView2DownloadState.InProgress) { Downloads.Start(row); return; }
            if (op.State == CoreWebView2DownloadState.Completed) Downloads.End(row, Download.Is.Finished);
            else if (Downloads.List.Contains(row))
            {
                bool stopped = op.InterruptReason == CoreWebView2DownloadInterruptReason.UserPaused || op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled;
                if (!op.CanResume) row.Resume = null;
                Downloads.End(row, stopped ? Download.Is.Stopped : Download.Is.Failed, op.InterruptReason == CoreWebView2DownloadInterruptReason.FileNoSpace ? "The disk doesn’t have enough free space." : "Interrupted (" + op.InterruptReason + ")");
            }
            if (closed && !downloads.Any(x => x.Running)) End();
        };
        downloads.Add(row);
        Downloads.Start(row);
    }
}
