// The Safari-style window: tabs, toolbar, address field, dialogs. The page itself is a WebView (WebKit.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")] // turns on per-monitor scaling
[assembly: AssemblyTitle(Program.Name)]
[assembly: AssemblyProduct(Program.Name)]
[assembly: AssemblyCompany(Program.Maintainer)]
[assembly: AssemblyDescription("A Safari-style browser for Windows. Maintained by " + Program.Maintainer)]
[assembly: AssemblyVersion("1.1.0.0")]

static class Program
{
    public const string Name = "OpenSafari", Maintainer = "Vexi (Dominik Pecka)";

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--update") return Update.Run();
        if (args.Length > 0 && args[0] == "--patch") { Engine.Patch(); return 0; }
        bool test = args.Length > 0 && args[0] == "--selftest";
        if (test && Environment.GetEnvironmentVariable("OPENSAFARI_PROFILE") == null) { Console.WriteLine("Set OPENSAFARI_PROFILE and OPENSAFARI_DOWNLOADS to empty folders first, so the test cannot touch your own data."); return 2; }
        try { Directory.CreateDirectory(WebView.Profile); }
        catch (UnauthorizedAccessException) { MessageBox.Show("The browser keeps your history and settings in its own folder, and Windows does not let it write there:\n\n" + WebView.Profile + "\n\nMove the whole browser folder to another place, for example Documents.", Program.Name); return 1; }
        Environment.SetEnvironmentVariable("WEBKIT_CURL_MAX_TOTAL_CONNECTIONS", "128"); // for all tabs together, normally 17: a few tabs with open streams kept every other page from loading
        var app = new Application();
        if (test) SelfTest.Prepare();
        var browser = new Browser();
        if (test) SelfTest.Start(browser, app);
        else
        {
            browser.Start(args.Length > 0 ? Pages.Resolve(args[0]) : null);
            Update.StartIfDue();
        }
        return app.Run(browser.Window);
    }
}

sealed class Browser : IBrowser
{
    sealed class Tab { public IPage View; public Grid Cell; public RadioButton Header; public string Visited; public DateTime Used; public int Number; }

    public readonly Window Window;
    readonly List<Tab> tabs = new List<Tab>();
    public readonly bool Dark = Equals(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 0);
    readonly TextBox address, findText;
    readonly TextBlock hint, findCount;
    readonly ContentControl security;
    readonly Button back, forward, reload, download, reader, star, stream, listAction, blocked;
    readonly Border findBar, sidebar;
    readonly ListBox list;
    readonly RadioButton bookmarks, history, extensions;
    readonly ScaleTransform progress, downloadPart;
    readonly Popup downloads;
    readonly ListBox downloadList;
    readonly DispatcherTimer minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
    readonly HashSet<string> insecure = new HashSet<string>(); // websites without encryption that the user wants to see anyway
    readonly Panel content;
    readonly UniformGrid strip;
    Tab active;
    int opened; // tabs opened behind the active one since it was chosen
    DateTime downloadsClosed;

    public Browser()
    {
        string xaml = Pages.Resource("Window.xaml"), icons = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "art", "icons.txt"); // other icons, a "Name=path data" on each line
        if (File.Exists(icons)) foreach (var line in File.ReadAllLines(icons).Select(l => l.Split('=')).Where(l => l.Length == 2)) xaml = Regex.Replace(xaml, "(<Geometry x:Key=\"" + Regex.Escape(line[0]) + "\">)[^<]*", m => m.Groups[1].Value + line[1]);
        Window = (Window)XamlReader.Parse(xaml);
        SetColors();
        address = Find<TextBox>("Address"); security = Find<ContentControl>("Security"); hint = Find<TextBlock>("Hint");
        back = Find<Button>("Back"); forward = Find<Button>("Forward"); reload = Find<Button>("Reload"); download = Find<Button>("Download");
        progress = Find<ScaleTransform>("Progress"); content = Find<Panel>("Content"); strip = Find<UniformGrid>("Tabs");

        findText = Find<TextBox>("FindText"); findCount = Find<TextBlock>("FindCount"); findBar = Find<Border>("FindBar");
        reader = Find<Button>("Reader"); star = Find<Button>("Star"); stream = Find<Button>("Stream"); listAction = Find<Button>("ListAction"); blocked = Find<Button>("Blocked");
        downloads = Find<Popup>("Downloads"); downloadList = Find<ListBox>("DownloadList"); downloadPart = Find<ScaleTransform>("DownloadPart");
        sidebar = Find<Border>("Sidebar"); list = Find<ListBox>("List");
        bookmarks = Find<RadioButton>("Bookmarks"); history = Find<RadioButton>("History"); extensions = Find<RadioButton>("Extensions");

        reader.Click += delegate { ToggleReader(); };
        star.Click += delegate { ToggleBookmark(); };
        stream.Click += delegate { OpenStream(active.View.Url); };
        Find<Button>("ToggleSidebar").Click += delegate { ToggleSidebar(); };
        Find<Button>("FindNext").Click += delegate { FindAgain(false); };
        Find<Button>("FindPrevious").Click += delegate { FindAgain(true); };
        Find<Button>("FindDone").Click += delegate { HideFind(); };
        findText.TextChanged += delegate
        {
            var page = active.View as WebView;
            if (page == null) return;
            if (findText.Text == "") { page.EndFind(); findCount.Text = ""; return; }
            page.Run("getSelection().removeAllRanges()"); // search from the top, not from the match of the previous letter
            FindAgain(false);
        };
        findText.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter) FindAgain(Keyboard.Modifiers == ModifierKeys.Shift);
            else if (e.Key == Key.Escape) HideFind();
            else return;
            e.Handled = true;
        };
        foreach (var section in new[] { bookmarks, history, extensions }) section.Checked += delegate { FillSidebar(); };
        list.MouseLeftButtonUp += delegate { OpenSelected(); };
        list.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter) OpenSelected();
            else if (e.Key == Key.Delete) RemoveSelected();
        };
        listAction.Click += delegate
        {
            if (extensions.IsChecked == true) Process.Start("explorer.exe", "\"" + Extensions.Folder + "\"");
            else if (history.IsChecked == true) Library.ClearHistory();
            else ToggleBookmark();
            FillSidebar();
        };
        // Keys pressed in a streaming tab arrive here, because its page runs in another process.
        Window.PreviewKeyDown += (s, e) =>
        {
            if (active.View is EdgeView && Shortcut(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
        };

        back.Click += delegate { active.View.Back(); };
        forward.Click += delegate { active.View.Forward(); };
        reload.Click += delegate { ReloadOrStop(); };
        download.Click += delegate { if (DateTime.UtcNow - downloadsClosed > TimeSpan.FromSeconds(0.3)) ShowDownloads(); }; // the press on the button already closed it
        Find<Button>("Menu").Click += delegate { ShowMenu(); };
        blocked.Click += delegate { var url = active.View.Blocked; if (!Pages.IsSite(url)) { SettingsWindow.Show(this, "Websites", "Pop-up Windows"); return; } active.View.Blocked = null; Refresh(); OpenLink(url); };
        PrepareDownloads();
        Find<Button>("NewTab").Click += delegate { NewTab(null); };
        Find<Button>("Close").Click += delegate { Window.Close(); };
        Find<Button>("Minimize").Click += delegate { Window.WindowState = WindowState.Minimized; };
        Find<Button>("Zoom").Click += delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };

        address.GotKeyboardFocus += delegate { address.Text = Shown(active.View.Url); address.SelectAll(); Refresh(); };
        address.LostKeyboardFocus += delegate { Refresh(); };
        address.TextChanged += delegate { hint.Visibility = address.Text == "" ? Visibility.Visible : Visibility.Hidden; };
        address.PreviewMouseLeftButtonDown += (s, e) => { if (!address.IsKeyboardFocused) { address.Focus(); e.Handled = true; } };
        address.PreviewKeyDown += (s, e) =>
        {
            var url = e.Key == Key.Enter ? Pages.Resolve(address.Text) : null;
            if (url != null) Go(url);
            if (url != null || e.Key == Key.Escape) { FocusPage(); e.Handled = true; }
        };

        // A maximized window hangs over the screen edge by its resize border.
        Window.StateChanged += delegate
        {
            Find<Grid>("Root").Margin = new Thickness(Window.WindowState == WindowState.Maximized && !fullscreen ? 8 : 0);
            foreach (var t in tabs) FreeEdges(t.View);
            // WebKit draws at full speed until it is told that nobody sees it.
            if (active != null && active.View is WebView && Engine.KeepsDrawing) active.View.Element.Visibility = Window.WindowState == WindowState.Minimized ? Visibility.Hidden : Visibility.Visible;
            Redraw();
        };
        Window.Activated += delegate { Redraw(); };
        Window.LocationChanged += delegate { RedrawPage(); };
        bool ending = false; // Windows is shutting down and does not wait for an answer
        Application.Current.SessionEnding += delegate { ending = true; };
        Window.Closing += (s, e) =>
        {
            var running = Downloads.Running;
            if (!ending && running.Length > 0 && MessageBox.Show(Window, "Are you sure you want to quit? The browser is currently downloading " + (running.Length == 1 ? "“" + running[0].Name + "”. If you quit now, it won’t finish downloading this file." : running.Length + " files. If you quit now, it won’t finish downloading these files."),
                running.Length == 1 ? "A download is in progress." : "Downloads are in progress.", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) { e.Cancel = true; return; }
            SaveSession();
            Downloads.Quit();
        };
        Window.Closed += delegate { foreach (var t in tabs) t.View.Dispose(); };
        Window.Deactivated += delegate { downloads.IsOpen = false; };
        Settings.Changed += SettingChanged;
        minute.Tick += delegate { CloseOldTabs(); SaveSession(); Downloads.Prune(); };
        minute.Start();
        ComponentDispatcher.ThreadFilterMessage += Keys;
        new WindowInteropHelper(Window).EnsureHandle();
        HwndSource.FromHwnd(Handle).AddHook(Messages);
        Redraw();
    }

    // ---- drawing again what Windows lost of the window's picture: a part that was off the screen, or all of it after a screen saver

    IntPtr Messages(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        const int Paint = 0x0F, MoveEnded = 0x232;
        if (message == Paint) RedrawPage();
        if (message == MoveEnded) Redraw();
        return IntPtr.Zero;
    }

    void RedrawPage() { var page = active == null ? null : active.View as WebView; if (page != null) page.Repaint(); }
    void Redraw()
    {
        // WindowChrome makes everything not drawn yet transparent, and Windows' own title bar shows through in the accent colour.
        HwndSource.FromHwnd(Handle).CompositionTarget.BackgroundColor = ((SolidColorBrush)Window.Resources["Bar"]).Color;
        InvalidateRect(Handle, IntPtr.Zero, false);
        RedrawPage();
    }
    [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr h, IntPtr area, bool erase);

    T Find<T>(string name) { return (T)Window.FindName(name); }
    IntPtr Handle { get { return new WindowInteropHelper(Window).Handle; } }

    void SetColors()
    {
        var names = new[] { "Bar", "Raised", "Well", "Hover", "Edge", "Ink", "Dim" };
        var colors = Dark ? new[] { "#FF262628", "#FF3A3A3D", "#FF1D1D1F", "#22FFFFFF", "#18FFFFFF", "#FFF5F5F7", "#FFA1A1A6" }
                          : new[] { "#FFF5F5F7", "#FFFFFFFF", "#FFE6E6EA", "#14000000", "#16000000", "#FF1D1D1F", "#FF6E6E73" };
        for (int i = 0; i < names.Length; i++) Window.Resources[names[i]] = new BrushConverter().ConvertFromString(colors[i]);
    }

    // ---- tabs

    public void Start(string url)
    {
        Library.Prune();
        bool restored = Settings.Get("open") == "last" && Downloads.Alone && Restore(); // also with an address, or the old tabs would be lost
        if (url != null) NewTab(url);
        else if (!restored) NewTab(null, Settings.Get("window"));
    }

    // Without an address the tab opens with what the settings say: start, home, empty or same.
    public WebView NewTab(string url, string kind = null)
    {
        kind = url != null ? "" : kind ?? Settings.Get("tab");
        if (kind == "home") url = Pages.Resolve(Settings.Get("home"));
        if (kind == "same" && active != null && Pages.IsSite(active.View.Url)) url = active.View.Url;
        var view = OpenTab(IntPtr.Zero);
        if (url != null) { view.Load(url); FocusPage(); return view; }
        if (kind != "empty") view.LoadHtml(Pages.Start(Dark), WebView.Content.Start);
        Window.Dispatcher.BeginInvoke(new Action(() => address.Focus()));
        return view;
    }

    public WebView OpenTab(IntPtr configuration) { return OpenTab(configuration, true); }

    WebView OpenTab(IntPtr configuration, bool front)
    {
        var view = new WebView(this, Handle, configuration);
        AddTab(view, front);
        return view;
    }

    public EdgeView OpenStream(string url, bool front = true)
    {
        var view = new EdgeView(this);
        AddTab(view, front);
        view.Load(url);
        return view;
    }

    // Opens an address in the current tab, or in a new one if this tab runs the other engine.
    public void Go(string url)
    {
        var old = active.View;
        if (old is WebView || EdgeView.Wants(url)) { old.Load(url); return; }
        NewTab(url);
        CloseTab(old);
    }

    public void OpenLink(string url, bool front = true)
    {
        if (EdgeView.Wants(url)) OpenStream(url, front);
        else if (front) NewTab(url);
        else OpenTab(IntPtr.Zero, false).Load(url);
    }

    // ---- tabs from last time

    static readonly string session = Path.Combine(WebView.Profile, "session.txt");

    // shortcut: a second window with this profile neither opens nor saves the list, keep one list per window if people miss its tabs.
    public void SaveSession()
    {
        if (!Downloads.Alone) return;
        try
        {
            if (Settings.Get("open") == "last") Library.Write(session, tabs.Where(t => Pages.IsSite(t.View.Url)).Select(t => t.View.Url + "\t" + (t == active ? DateTime.UtcNow : t.Used).Ticks));
            else File.Delete(session);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public bool Restore()
    {
        long ticks;
        int days = Settings.Number("tab.close");
        var saved = (File.Exists(session) ? File.ReadAllLines(session) : new string[0]).Select(x => x.Split('\t'))
            .Where(x => x.Length == 2 && Pages.IsSite(x[0]) && long.TryParse(x[1], out ticks) && ticks > 0 && ticks <= DateTime.MaxValue.Ticks).Select(x => new { Url = x[0], Used = new DateTime(long.Parse(x[1])) }).ToList();
        if (saved.Count == 0) return false;
        var last = saved.Max(x => x.Used);
        Tab front = null;
        foreach (var x in saved.Where(x => x.Used == last || days == 0 || DateTime.UtcNow - x.Used < TimeSpan.FromDays(days)))
        {
            if (EdgeView.Wants(x.Url)) OpenStream(x.Url, false); else OpenTab(IntPtr.Zero, false).LoadLater(x.Url);
            var tab = tabs.OrderByDescending(t => t.Number).First();
            tab.Used = x.Used;
            TabChanged(tab.View);
            if (x.Used == last) front = tab;
        }
        front.Header.IsChecked = true;
        if (Active != null) Active.LoadNow(); // the first tab was in front already
        return true;
    }

    void CloseOldTabs()
    {
        int days = Settings.Number("tab.close");
        if (days > 0) foreach (var t in tabs.Where(t => t != active && DateTime.UtcNow - t.Used > TimeSpan.FromDays(days)).ToArray()) CloseTab(t.View);
    }

    // Called before a WebKit tab goes to a site; true if a streaming tab takes over, or if the link was a start page background.
    public bool Divert(WebView from, string url)
    {
        if (url.StartsWith(Backgrounds.Link))
        {
            if (from.Shows == WebView.Content.Start && Backgrounds.Choose(url.Substring(Backgrounds.Link.Length))) from.Run(Backgrounds.Script);
            return true;
        }
        if (url.StartsWith(Pages.Anyway))
        {
            var to = url.Substring(Pages.Anyway.Length);
            if (from.Shows == WebView.Content.Error && Pages.IsSite(to) && from.Warned != null && Pages.Host(to) == Pages.Host(from.Warned)) { insecure.Add(Pages.Host(to)); Window.Dispatcher.BeginInvoke(new Action(() => from.Load(to))); }
            return true;
        }
        if (Settings.On("http.warn") && url.StartsWith("http:") && !Pages.IsLocal(url) && !insecure.Contains(Pages.Host(url)))
        {
            Window.Dispatcher.BeginInvoke(new Action(() => { from.Warned = url; from.Replace(url, Pages.Insecure(url), WebView.Content.Error); }));
            return true;
        }
        if (!EdgeView.Wants(url)) return false;
        Window.Dispatcher.BeginInvoke(new Action(() =>
        {
            OpenStream(url);
            var tab = tabs.FirstOrDefault(t => t.View == from);
            if (tab != null && tab.Visited == null) CloseTab(from); // nothing was open there yet
        }));
        return true;
    }

    int numbered;

    void AddTab(IPage view, bool front)
    {
        var tab = new Tab { View = view, Used = DateTime.UtcNow, Number = ++numbered };
        var close = new Button { Style = (Style)Window.Resources["TabClose"], Content = Window.Resources["Cross"] };
        AutomationProperties.SetName(close, "Close tab");
        close.Click += delegate { CloseTab(tab.View); };
        tab.Header = new RadioButton { Style = (Style)Window.Resources["Tab"], GroupName = "tabs", Content = "New Tab" };
        tab.Header.Checked += delegate { Select(tab); };
        tab.Cell = new Grid { Children = { tab.Header, close } };
        tab.Cell.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(tab.View); };
        tabs.Insert(active == null ? 0 : Math.Min(tabs.Count, tabs.IndexOf(active) + 1 + (front ? 0 : opened++)), tab);
        strip.Children.Insert(tabs.IndexOf(tab), tab.Cell);
        view.Element.Visibility = Visibility.Hidden;
        content.Children.Add(view.Element);
        FreeEdges(view);
        if (front || active == null) tab.Header.IsChecked = true;
        else ShowTabBar();
    }

    void ShowTabBar() { Find<Border>("TabBar").Visibility = tabs.Count > 1 && !fullscreen ? Visibility.Visible : Visibility.Collapsed; }

    void Select(Tab tab)
    {
        if (tab != active) Fullscreen(false); // a closed streaming tab does not end it itself
        if (active != null) active.Used = DateTime.UtcNow;
        active = tab;
        tab.Used = DateTime.UtcNow;
        opened = 0;
        foreach (var t in tabs) t.View.Element.Visibility = t == tab ? Visibility.Visible : Visibility.Hidden;
        if (Active != null) Active.LoadNow();
        ShowTabBar();
        if (findBar.Visibility == Visibility.Visible) HideFind();
        FocusPage();
        Refresh();
    }

    public void CloseTab(IPage view)
    {
        var tab = tabs.FirstOrDefault(t => t.View == view);
        if (tab == null) return;
        if (tabs.Count == 1) { Window.Close(); return; }
        int i = tabs.IndexOf(tab);
        tabs.RemoveAt(i);
        strip.Children.Remove(tab.Cell);
        if (tab == active) tabs[Math.Min(i, tabs.Count - 1)].Header.IsChecked = true;
        else { opened = 0; ShowTabBar(); }
        content.Children.Remove(view.Element);
        view.Dispose();
    }

    public void TabChanged(IPage view)
    {
        var tab = tabs.FirstOrDefault(t => t.View == view);
        if (tab == null) return;
        var title = view.Title;
        tab.Header.Content = title != "" ? title : Pages.Host(view.Url);
        var web = view as WebView;
        if (!view.Loading && view.Url != tab.Visited && Pages.IsSite(view.Url) && (web == null || web.Shows == WebView.Content.Site && web.Next == WebView.Content.Site))
        {
            tab.Visited = view.Url;
            Library.Visit(view.Url, title);
            if (sidebar.Visibility == Visibility.Visible && history.IsChecked == true) FillSidebar();
        }
        if (tab == active) Refresh();
    }

    public int Count { get { return tabs.Count; } }
    public IPage Current { get { return active.View; } }
    public WebView Active { get { return active.View as WebView; } }
    // The open websites for a list in the settings, without those whose engine does not know the setting.
    public IEnumerable<string> HostsFor(string section) { return tabs.Where(t => t.View is WebView || section != "reader" && section != "autoplay").Select(t => t.View.Url).Where(Pages.IsSite).Select(Pages.Host).Distinct(); }
    static string Shown(string url) { return url == "about:blank" ? "" : url; }

    // Copies the active page's state into the toolbar.
    void Refresh()
    {
        if (active == null) return;
        var view = active.View;
        var url = Shown(view.Url);
        bool editing = address.IsKeyboardFocused, insecure = url.StartsWith("http:", StringComparison.OrdinalIgnoreCase);
        Window.Title = (view.Title != "" ? view.Title : "New Tab") + " - OpenSafari";
        if (!editing) address.Text = Settings.On("address.full") ? url : Pages.Host(url);
        blocked.Visibility = view.Blocked != null ? Visibility.Visible : Visibility.Collapsed;
        address.TextAlignment = editing ? TextAlignment.Left : TextAlignment.Center;
        var web = view as WebView;
        security.Content = editing || url == "" ? Window.Resources["Search"] : web == null ? "Edge engine" : insecure ? "Not Secure" : url.StartsWith("https:") ? Window.Resources["Lock"] : null;
        bool site = Pages.IsSite(url), marked = site && Library.IsBookmarked(url), reading = web != null && web.Shows == WebView.Content.Reader;
        star.IsEnabled = site;
        star.Content = Window.Resources[marked ? "StarFill" : "StarOutline"];
        AutomationProperties.SetName(star, marked ? "Remove bookmark" : "Add bookmark");
        stream.IsEnabled = site && web != null;
        reader.IsEnabled = site && web != null && web.Shows != WebView.Content.Error;
        reader.Foreground = (Brush)(reading ? new BrushConverter().ConvertFromString("#FF0A84FF") : Window.Resources["Ink"]);
        AutomationProperties.SetName(reader, reading ? "Hide Reader" : "Show Reader");
        back.IsEnabled = view.CanGoBack;
        forward.IsEnabled = view.CanGoForward;
        reload.Content = Window.Resources[view.Loading ? "Cross" : "Reload"];
        AutomationProperties.SetName(reload, view.Loading ? "Stop" : "Reload");
        progress.ScaleX = view.Loading ? view.Progress : 0;
    }

    void ReloadOrStop() { if (active.View.Loading) active.View.Stop(); else Reload(); }

    void Reload()
    {
        if (Active != null && Active.Shows == WebView.Content.Start) Active.LoadHtml(Pages.Start(Dark), WebView.Content.Start); // WebKit would load an empty about:blank
        else active.View.Reload();
    }

    // The Edge engine's page takes every click on it, so it leaves the window's resize border free.
    void FreeEdges(IPage view)
    {
        if (view is EdgeView) ((FrameworkElement)view.Element).Margin = Window.WindowState == WindowState.Normal ? new Thickness(6, 0, 6, 6) : new Thickness(0);
    }

    // ---- find, Reader, sidebar, fullscreen

    void ShowFind()
    {
        if (Active == null) return;
        findBar.Visibility = Visibility.Visible;
        findText.Focus();
        findText.SelectAll();
    }

    void HideFind()
    {
        findBar.Visibility = Visibility.Collapsed;
        foreach (var t in tabs) { var page = t.View as WebView; if (page != null) page.EndFind(); }
        FocusPage();
    }

    void FindAgain(bool backwards) { if (Active != null && findText.Text != "") Active.Find(findText.Text, backwards); }

    public void Found(WebView view, int count)
    {
        if (view == active.View) findCount.Text = count < 0 ? "Over 1000 matches" : count == 0 ? "Not found" : count == 1 ? "1 match" : count + " matches";
    }

    public void ToggleReader()
    {
        var view = Active;
        if (view == null || !reader.IsEnabled) return;
        if (view.Shows == WebView.Content.Reader) { view.LeftReader = view.Url; view.Load(view.Url); return; }
        view.LeftReader = null;
        Read(view, false);
    }

    void Read(WebView view, bool automatic)
    {
        var url = view.Url;
        view.Run(Pages.ReaderScript, article =>
        {
            if (view.Url != url || view.Shows != WebView.Content.Site) return; // moved on meanwhile
            if (string.IsNullOrEmpty(article)) { if (!automatic) MessageBox.Show(Window, "Reader could not find an article on this page.", "Reader"); return; }
            var parts = article.Split('\u0001');
            view.Replace(url, Pages.Reader(parts[0], parts[1], parts[2], Dark), WebView.Content.Reader);
        }, automatic);
    }

    // A page is complete: opens Reader on websites that are set to use it, except on their front page.
    public void Loaded(WebView view)
    {
        Uri u;
        if (view.Shows == WebView.Content.Site && view.Url != view.LeftReader && Pages.IsSite(view.Url) && Settings.Site("reader", Pages.Host(view.Url)) == "1"
            && Uri.TryCreate(view.Url, UriKind.Absolute, out u) && u.PathAndQuery != "/") Read(view, true);
    }

    // An address that is no website (an empty window that the page wanted to fill itself) cannot be opened later, only allowed.
    public void Block(IPage view, string url) { view.Blocked = url; if (view == active.View) Refresh(); }

    public void ToggleBookmark()
    {
        var url = active.View.Url;
        if (!Pages.IsSite(url)) return;
        try { Library.ToggleBookmark(url, active.View.Title); }
        catch (IOException e) { MessageBox.Show(Window, "The bookmark could not be saved: " + e.Message, "Bookmarks"); }
        if (sidebar.Visibility == Visibility.Visible) FillSidebar();
        Refresh();
    }

    public void ToggleSidebar()
    {
        sidebar.Visibility = sidebar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        FillSidebar();
    }

    void FillSidebar()
    {
        if (extensions.IsChecked == true) WebView.Apply(); // reads the folder again
        list.ItemsSource = (extensions.IsChecked == true ? Extensions.Loaded : Enumerable.Reverse(history.IsChecked == true ? Library.History : Library.Bookmarks)).Take(500).ToList();
        listAction.Content = extensions.IsChecked == true ? "Open extensions folder" : history.IsChecked == true ? "Clear history" : "Add or remove this page";
        Find<TextBlock>("ListEmpty").Text = list.Items.Count > 0 ? "" : extensions.IsChecked == true ? "Put userscripts (.user.js) in the extensions folder, then open this list again."
            : history.IsChecked == true ? "Pages you visit appear here." : "Press Ctrl+D to bookmark a page.";
    }

    void OpenSelected()
    {
        var entry = list.SelectedItem as Entry;
        list.SelectedItem = null;
        if (entry != null && entry.Url != null) { Go(entry.Url); FocusPage(); }
    }

    void RemoveSelected()
    {
        var entry = list.SelectedItem as Entry;
        if (entry == null || entry.Url == null) return;
        if (history.IsChecked == true) Library.Forget(entry); else Library.ToggleBookmark(entry.Url, "");
        FillSidebar();
        Refresh();
    }

    bool fullscreen;
    WindowState before;

    // For video: hides everything but the page and covers the taskbar.
    public void Fullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        if (on) before = Window.WindowState;
        Find<Grid>("Toolbar").Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Find<RowDefinition>("ToolbarRow").Height = new GridLength(on ? 0 : 52);
        ShowTabBar();
        if (on) sidebar.Visibility = Visibility.Collapsed;
        Window.WindowState = WindowState.Normal; // a window that is already maximized keeps clear of the taskbar
        Window.WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        Window.ResizeMode = on ? ResizeMode.NoResize : ResizeMode.CanResize;
        Window.WindowState = on ? WindowState.Maximized : before;
    }

    // ---- keyboard

    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);

    public void FocusPage() { if (active != null) active.View.TakeFocus(); }

    void Keys(ref MSG m, ref bool handled)
    {
        if (handled || m.message < 0x100 || m.message > 0x109 || GetAncestor(m.hwnd, 2) != Handle) return;
        if ((m.message == 0x100 || m.message == 0x104) && Shortcut(KeyInterop.KeyFromVirtualKey((int)m.wParam), Keyboard.Modifiers)) { handled = true; return; }
        // Page keys go straight to WebKit; otherwise WPF would use Tab and the arrows for its own focus.
        if (m.hwnd != Handle) { TranslateMessage(ref m); DispatchMessage(ref m); handled = true; }
    }

    public bool Shortcut(Key key, ModifierKeys mods)
    {
        var view = active.View;
        if (mods == ModifierKeys.Alt && key == Key.Left) { view.Back(); return true; }
        if (mods == ModifierKeys.Alt && key == Key.Right) { view.Forward(); return true; }
        if (mods == ModifierKeys.None && key == Key.F5) { Reload(); return true; }
        if (mods == ModifierKeys.None && key == Key.F12 && Settings.On("developer") && Active != null) { Active.Inspect(); return true; } // the Edge engine has its own
        if ((mods & ~ModifierKeys.Shift) == 0 && key == Key.F3 && Active != null) { FindAgain(mods == ModifierKeys.Shift); return true; }
        if ((mods & ModifierKeys.Control) == 0 || (mods & ModifierKeys.Alt) != 0) return false;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        if (key == Key.Tab) { Step(shift ? -1 : 1); return true; }
        if (key == Key.OemPlus || key == Key.Add) { view.Zoom(1.1); return true; }
        if (shift && key == Key.H) { Go(Pages.Resolve(Settings.Get("home"))); FocusPage(); return true; }
        if (key == Key.G && Active != null) { FindAgain(shift); return true; }
        if (shift && key == Key.L) { ToggleSidebar(); return true; }
        if (shift && key == Key.R) { ToggleReader(); return true; }
        if (shift) return false;
        if (key >= Key.D1 && key <= Key.D9 && Settings.On("tab.keys")) { tabs[Math.Min(key - Key.D1, tabs.Count - 1)].Header.IsChecked = true; return true; }
        switch (key)
        {
            case Key.T: NewTab(null); return true;
            case Key.W: CloseTab(view); return true;
            case Key.L: address.Focus(); address.SelectAll(); return true;
            case Key.R: Reload(); return true;
            case Key.D: ToggleBookmark(); return true;
            case Key.J: ShowDownloads(); return true;
            case Key.OemComma: SettingsWindow.Show(this, null); return true;
            case Key.F: ShowFind(); return Active != null; // the Edge engine has its own find bar
            case Key.OemMinus: case Key.Subtract: view.Zoom(1 / 1.1); return true;
            case Key.D0: case Key.NumPad0: view.Zoom(0); return true;
        }
        return false;
    }

    void Step(int by) { tabs[(tabs.IndexOf(active) + by + tabs.Count) % tabs.Count].Header.IsChecked = true; }

    // ---- page dialogs, files and downloads

    void Show(IPage view) { var tab = tabs.FirstOrDefault(t => t.View == view); if (tab != null) tab.Header.IsChecked = true; }

    public void Alert(IPage view, string host, string text) { Show(view); MessageBox.Show(Window, text, view is WebView ? host + " says" : host); }

    public bool Confirm(WebView view, string host, string text)
    {
        Show(view);
        return MessageBox.Show(Window, text, host + " says", MessageBoxButton.OKCancel) == MessageBoxResult.OK;
    }

    public string Prompt(WebView view, string host, string text, string initial)
    {
        Show(view);
        var input = new TextBox { Text = initial, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(4) };
        input.SelectAll();
        return Dialog(host + " says", input, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, input) ? input.Text : null;
    }

    public NetworkCredential Login(WebView view, string host, string realm, bool encrypted, bool wrong)
    {
        Show(view);
        var name = new TextBox { Margin = new Thickness(0, 3, 0, 0), Padding = new Thickness(4) };
        var password = new PasswordBox { Margin = new Thickness(0, 3, 0, 0), Padding = new Thickness(4) };
        AutomationProperties.SetName(name, "Name");
        AutomationProperties.SetName(password, "Password");
        var text = (wrong ? "That name or password was not accepted.\n" : "") + host + " asks you to sign in."
            + (realm == "" ? "" : "\nThe site calls this area: \"" + realm + "\"")
            + (encrypted ? "" : "\nWarning: this connection is not encrypted, so others could read your password.");
        return Dialog("Sign in to " + host, name, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) },
            new TextBlock { Text = "Name" }, name, new TextBlock { Text = "Password", Margin = new Thickness(0, 8, 0, 0) }, password)
            ? new NetworkCredential(name.Text, password.Password) : null;
    }

    bool Dialog(string title, UIElement first, params UIElement[] body)
    {
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(4) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Padding = new Thickness(4) };
        var dialog = new Window
        {
            Title = title, Owner = Window, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        foreach (var part in body) panel.Children.Add(part);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, cancel } });
        dialog.Content = panel;
        ok.Click += delegate { dialog.DialogResult = true; };
        first.Focus();
        return dialog.ShowDialog() == true;
    }

    public string[] PickFiles(bool multiple)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a File", Multiselect = multiple };
        return dialog.ShowDialog(Window) == true ? dialog.FileNames : null;
    }

    // ---- downloads, menu and settings

    sealed class Question { public IPage View; public string Host; public Action<bool> Answer; }
    readonly List<Question> questions = new List<Question>();
    bool asking;
    IPage refused; // the tab whose files the user refused last
    DateTime refusedAt;

    // Asks once per website, as Safari does, unless the settings already say. Only one question is open at a time, and
    // the files that a page starts meanwhile wait for it, so that no page can bury the window in questions.
    public void AllowDownload(IPage view, string host, Action<bool> answer)
    {
        var choice = Settings.Site("downloads", host);
        bool nagging = view == refused && DateTime.UtcNow - refusedAt < TimeSpan.FromSeconds(2);
        if (nagging) refusedAt = DateTime.UtcNow;
        if (choice != "ask" || nagging) { answer(choice == "allow"); return; }
        questions.Add(new Question { View = view, Host = host, Answer = answer });
        if (asking) return;
        asking = true;
        Window.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { while (questions.Count > 0) Ask(questions[0]); }
            finally { asking = false; }
        }));
    }

    void Ask(Question q)
    {
        Func<bool> open = () => tabs.Any(t => t.View == q.View);
        var choice = Settings.Site("downloads", q.Host);
        bool yes = choice == "allow", no = false;
        if (choice == "ask" && open())
        {
            Show(q.View);
            yes = MessageBox.Show(Window, "Do you want to allow downloads on " + (q.Host == "" ? "this page" : "“" + q.Host + "”") + "?\n\nYou can change which websites can download files in the Websites section of Settings.", "Downloads", MessageBoxButton.OKCancel) == MessageBoxResult.OK;
            no = !yes;
            if (yes && q.Host != "") Settings.Set("site.downloads." + q.Host, "allow");
            if (no) { refused = q.View; refusedAt = DateTime.UtcNow; }
        }
        foreach (var x in questions.Where(x => x.View == q.View && (no || x.Host == q.Host)).ToArray()) { questions.Remove(x); x.Answer(yes && open()); }
    }

    // A streaming tab whose engine ended cannot be used again, so another one takes its place.
    public void Reopen(IPage view, string url) { OpenStream(url); CloseTab(view); }

    // Closes a tab that a link opened only to download a file.
    public void OnlyDownloaded(WebView view)
    {
        var tab = tabs.FirstOrDefault(t => t.View == view);
        if (tab != null && tab.Visited == null && view.Empty && tabs.Count > 1) CloseTab(view);
        else if (tab == active) Refresh();
    }

    void PrepareDownloads()
    {
        downloadList.ItemsSource = Downloads.List;
        bool keysOwed = false;
        Action giveKeysBack = () =>
        {
            var at = Keyboard.FocusedElement;
            if (at == null || at == Window || at == download || downloadList.IsKeyboardFocusWithin) FocusPage();
        };
        downloads.Closed += delegate
        {
            downloadsClosed = DateTime.UtcNow;
            DownloadsChanged();
            if (Window.IsActive) giveKeysBack(); else keysOwed = true; // not now: it would bring the window to the front
        };
        Window.Activated += delegate { if (keysOwed) Window.Dispatcher.BeginInvoke(giveKeysBack); keysOwed = false; };
        Downloads.Changed += DownloadsChanged;
        Find<Button>("ClearDownloads").Click += delegate { Downloads.Clear(); };
        downloadList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            var button = (FrameworkElement)e.OriginalSource;
            var d = (Download)button.DataContext;
            if ((string)button.Tag == "stop") { if (d.Stop != null) d.Stop(); }
            else if ((string)button.Tag == "again") Again(d);
            else Downloads.Reveal(d);
        }));
        Action open = () => { var d = downloadList.SelectedItem as Download; if (d != null && d.Finished) Downloads.Open(d); };
        downloadList.MouseDoubleClick += (s, e) =>
        {
            var at = e.OriginalSource as DependencyObject;
            while (at != null && !(at is ButtonBase) && !(at is ListBoxItem)) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            if (at is ListBoxItem) { downloadList.SelectedItem = ((ListBoxItem)at).DataContext; open(); }
        };
        downloadList.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter) open();
            else if (e.Key == Key.Delete && downloadList.SelectedItem != null) Downloads.Remove((Download)downloadList.SelectedItem);
        };
        downloads.Child.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { downloads.IsOpen = false; FocusPage(); e.Handled = true; } };
        var menu = downloadList.ContextMenu = new ContextMenu();
        downloadList.ContextMenuOpening += (s, e) =>
        {
            var d = downloadList.SelectedItem as Download;
            menu.Items.Clear();
            if (d == null) { e.Handled = true; return; }
            if (d.Finished) Add(menu, "Open", "", () => Downloads.Open(d));
            Add(menu, "Show in Explorer", "", () => Downloads.Reveal(d));
            if (d.CanRestart) Add(menu, d.Resume != null ? "Resume" : "Reload", "", () => Again(d));
            if (d.Running) Add(menu, "Stop", "", () => { if (d.Stop != null) d.Stop(); });
            Add(menu, "Copy Address", "", () => { try { Clipboard.SetText(d.Url); } catch (COMException) { } }); // another program has the clipboard open
            Add(menu, "Remove from List", "Del", () => Downloads.Remove(d));
        };
        DownloadsChanged();
    }

    static void Add(ContextMenu menu, string text, string keys, Action click)
    {
        var item = new MenuItem { Header = text, InputGestureText = keys };
        item.Click += delegate { click(); };
        menu.Items.Add(item);
    }

    void DownloadsChanged()
    {
        var running = Downloads.Running;
        Find<Grid>("DownloadCell").Visibility = Downloads.List.Count > 0 || downloads.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        Find<Border>("DownloadBar").Visibility = running.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        var known = running.Where(d => d.SizeKnown).ToArray();
        downloadPart.ScaleX = known.Length > 0 ? (double)known.Sum(d => d.Received) / known.Sum(d => d.Total) : 0.1;
        AutomationProperties.SetName(download, running.Length == 0 ? "Show downloads" : "Show downloads, " + running.Length + " in progress");
        Find<TextBlock>("DownloadsEmpty").Visibility = Downloads.List.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowDownloads()
    {
        if (downloads.IsOpen) { downloads.IsOpen = false; return; }
        Find<Grid>("DownloadCell").Visibility = Visibility.Visible;
        Window.UpdateLayout(); // the list opens below the button
        download.Focus(); // takes the keys from the page; the list alone cannot
        downloads.IsOpen = true;
        downloadList.Focus();
    }

    // Continues a stopped download, or starts it from the beginning.
    void Again(Download d)
    {
        if (d.Resume != null) { d.Resume(); return; }
        Downloads.Remove(d);
        OpenTab(IntPtr.Zero, false).Save(d.Url); // closes itself when the download starts
    }

    void ShowMenu()
    {
        var page = active.View;
        var menu = new ContextMenu { PlacementTarget = Find<Button>("Menu"), Placement = PlacementMode.Bottom };
        Add(menu, "Show Downloads", "Ctrl+J", ShowDownloads);
        Add(menu, page.Paused ? "Play All Animations" : "Pause All Animations", "", () => page.Pause(!page.Paused));
        if (Settings.On("developer") && page is WebView) Add(menu, "Show Web Inspector", "F12", ((WebView)page).Inspect);
        menu.Items.Add(new Separator());
        Add(menu, "Settings…", "Ctrl+,", () => SettingsWindow.Show(this, null));
        menu.IsOpen = true;
    }

    void SettingChanged(string name)
    {
        if (name == "history") Library.Prune();
        else if (name == "download.clear") Downloads.Prune();
        else if (name.StartsWith("site.zoom")) foreach (var t in tabs) t.View.ApplyZoom();
        else if (!name.StartsWith("site.") || name.StartsWith("site.motion"))
        {
            WebView.Apply();
            foreach (var edge in tabs.Select(t => t.View).OfType<EdgeView>()) { var later = edge.Apply(); }
        }
        if (name == "address.full") Refresh();
    }

    // Returns what to tell the user.
    public async Task<string> RemoveData()
    {
        await WebView.RemoveData();
        var edge = tabs.Select(t => t.View).OfType<EdgeView>().FirstOrDefault(v => v.Core != null);
        var folder = Path.Combine(WebView.Profile, "edge");
        try
        {
            if (edge != null) await edge.Core.Profile.ClearBrowsingDataAsync();
            else if (Directory.Exists(folder)) Directory.Delete(folder, true);
            return "All website data was removed.";
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return "Removed, except for streaming sites: the Edge engine is still closing. Try again in a moment.";
    }
}

static class Pages
{
    // Turns what was typed into a URL: an address if it looks like one, otherwise a search.
    public static string Resolve(string text)
    {
        text = text.Trim();
        if (text == "") return null;
        if (Regex.IsMatch(text, @"^(https?|file)://\S", RegexOptions.IgnoreCase) || text == "about:blank") return text;
        if (Regex.IsMatch(text, @"^(localhost|\d{1,3}(\.\d{1,3}){3})(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase)) return "http://" + text;
        if (Regex.IsMatch(text, @"^([\p{L}\p{N}_-]+\.)+(\p{L}{2,}|xn--[a-z0-9-]+)(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase)) return "https://" + text;
        string engine;
        if (!Engines.TryGetValue(Settings.Get("search"), out engine)) engine = Engines["google"];
        return engine + Uri.EscapeDataString(text);
    }

    static readonly Dictionary<string, string> Engines = new Dictionary<string, string>
    {
        { "google", "https://www.google.com/search?q=" }, { "yahoo", "https://search.yahoo.com/search?p=" }, { "bing", "https://www.bing.com/search?q=" },
        { "duckduckgo", "https://duckduckgo.com/?q=" }, { "ecosia", "https://www.ecosia.org/search?q=" }
    };

    public static bool IsSite(string url) { return url.StartsWith("http:") || url.StartsWith("https:"); }

    // This computer, or a device in the same network: a plain name, a .local name or a number.
    public static bool IsLocal(string url)
    {
        Uri u;
        return Uri.TryCreate(url, UriKind.Absolute, out u) && (u.IsLoopback || u.HostNameType == UriHostNameType.Dns && (!u.Host.Contains(".") || u.Host.EndsWith(".local")) || IsPrivate(u.DnsSafeHost));
    }

    // Numeric addresses that exist only in a home or company network.
    static bool IsPrivate(string host)
    {
        IPAddress ip;
        if (!IPAddress.TryParse(host, out ip)) return false;
        var b = ip.GetAddressBytes();
        return b.Length == 4 ? b[0] == 10 || b[0] == 172 && b[1] >> 4 == 1 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254
            : (b[0] & 0xFE) == 0xFC || b[0] == 0xFE && (b[1] & 0xC0) == 0x80;
    }

    public static string Host(string url)
    {
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Host == "") return url;
        var host = u.IsDefaultPort ? u.Host : u.Authority;
        return host.StartsWith("www.") ? host.Substring(4) : host;
    }

    const string Css = "<meta charset=utf-8><style>body{{font:15px 'Segoe UI Variable Text','Segoe UI',sans-serif;margin:0;padding:9vh 24px;background:{0};color:{1}}}main{{max-width:660px;margin:auto}}h1{{font-size:22px}}p{{color:{2};overflow-wrap:anywhere}}nav{{display:grid;grid-template-columns:repeat(auto-fill,minmax(96px,1fr));gap:22px}}a{{color:inherit;text-decoration:none;text-align:center;font-size:12px}}b{{display:grid;place-items:center;width:64px;height:64px;margin:0 auto 8px;border-radius:15px;font-size:26px;color:#fff}}a:focus-visible b,a:hover b{{outline:3px solid #0a84ff80}}</style>";
    static string Head(bool dark) { return dark ? string.Format(Css, "#1d1d1f", "#f5f5f7", "#a1a1a6") : string.Format(Css, "#fff", "#1d1d1f", "#6e6e73"); }

    public static string Start(bool dark)
    {
        var sites = new[] { "Apple|https://www.apple.com|#555", "Google|https://www.google.com|#4285f4", "Wikipedia|https://www.wikipedia.org|#777", "GitHub|https://github.com|#6e40c9", "Seznam|https://www.seznam.cz|#c00", "WebKit|https://webkit.org|#0a84ff" };
        return Head(dark) + "<title>Start Page</title><style>body{display:flex;flex-direction:column;min-height:100vh;box-sizing:border-box;padding-bottom:20px;background-size:cover;background-position:center;background-attachment:fixed}main{width:100%;box-sizing:border-box;margin:0 auto 24px;padding:22px 30px 30px;border-radius:24px;background:" + (dark ? "#1d1d1fc0" : "#ffffffc0")
            + "}footer{margin-top:auto;display:flex;flex-wrap:wrap;justify-content:center;gap:9px}footer a{width:36px;height:36px;border-radius:10px;border:1px solid #8888;background:" + (dark ? "#1d1d1f" : "#fff") + " center/cover}footer a:hover,footer a:focus-visible,footer a[aria-current]{outline:3px solid #0a84ff}</style><main><h1>Favourites</h1><nav>"
            + string.Concat(sites.Select(s => s.Split('|')).Select(s => "<a href='" + s[1] + "'><b style='background:" + s[2] + "'>" + s[0][0] + "</b>" + s[0] + "</a>")) + "</nav></main><footer>"
            + string.Concat(Backgrounds.Names.Where(n => Backgrounds.Names.Length > 1).Select(n => "<a href='" + Backgrounds.Link + n + "' title='" + n + "' aria-label='Background: " + n + "' style='background-image:" + Backgrounds.Picture(n + "-small") + "'></a>"))
            + "</footer><script>" + Backgrounds.Script + "</script>";
    }

    // Mozilla's Readability finds the article. Works on a copy, so the page itself is not changed.
    public static string ReaderScript
    {
        get
        {
            return "(function(){var module;" + Resource("Readability.js") + "\ntry{var a=new Readability(document.cloneNode(true)).parse();"
                    + "return a&&a.content?[a.title||document.title,[a.byline,a.siteName].filter(Boolean).join(' \u00b7 '),a.content].map(function(x){return x.split('\u0001').join('')}).join('\u0001'):''}catch(e){return ''}})()";
        }
    }


    public static byte[] Data(string name) { using (var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) using (var all = new MemoryStream()) { file.CopyTo(all); return all.ToArray(); } }
    public static string Resource(string name) { using (var file = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name))) return file.ReadToEnd(); }
    public static string MotionScript
    {
        get
        {
            var free = Settings.Sites("motion").Where(x => x.Value == "play").Select(x => HttpUtility.JavaScriptStringEncode(x.Key, true));
            var config = "{reduce:" + (Settings.ReduceMotion ? "true" : "false") + ",still:" + (Settings.On("images") ? "false" : "true") + ",except:[" + string.Join(",", free) + "]}";
            return Resource("Motion.js").Replace("__CFG__", config);
        }
    }
    public static string MotionMessage(bool pause) { return "postMessage('opensafari:" + (pause ? "pause" : "play") + "','*')"; }

    // The article is the site's own HTML, so the policy in the first tag blocks scripts and forms.
    public static string Reader(string title, string source, string content, bool dark)
    {
        var colors = dark ? "background:#1d1d1f;color:#e8e8ed" : "background:#fbfbfd;color:#1d1d1f";
        return "<!DOCTYPE html><meta http-equiv=Content-Security-Policy content=\"default-src 'none';img-src http: https: data:;media-src http: https:;style-src 'unsafe-inline';form-action 'none';base-uri 'none'\"><meta charset=utf-8><title>" + WebUtility.HtmlEncode(title)
            + "</title><style>body{" + colors + ";font:19px/1.65 Georgia,serif;margin:0;padding:7vh 24px}main{max-width:680px;margin:auto;overflow-wrap:anywhere}h1{font:700 34px/1.2 'Segoe UI Variable Display','Segoe UI',sans-serif}small{opacity:.65;font-family:'Segoe UI',sans-serif}img,video,svg{max-width:100%;height:auto}pre{overflow:auto;font-size:15px}a{color:#0a84ff}table{border-collapse:collapse;display:block;overflow:auto}td,th{border:1px solid #8885;padding:4px 8px}</style><main><h1>"
            + WebUtility.HtmlEncode(title) + "</h1><small>" + WebUtility.HtmlEncode(source) + "</small>" + content + "</main>";
    }

    public const string Anyway = "anyway:";
    public static string Insecure(string url)
    {
        return Head(false) + "<title>Not secure</title><main style='text-align:center'><h1>This connection is not secure</h1><p>" + WebUtility.HtmlEncode(Host(url)) + " does not support a secure connection. Others may see or change what you read and send there.</p><p><a href='" + WebUtility.HtmlEncode(Anyway + url) + "' style='color:#0a84ff;font-size:15px'>Continue anyway</a></p></main>";
    }

    public static string Error(string url, string reason)
    {
        return Head(false) + "<title>Failed to open page</title><main style='text-align:center'><h1>This page can't be opened</h1><p>" + WebUtility.HtmlEncode(url) + "</p><p>" + WebUtility.HtmlEncode(reason) + "</p></main>";
    }
}

// Start page pictures from the art folder next to the program: Name.jpg with a small one, Name-small.jpg.
static class Backgrounds
{
    public const string Link = "background:";
    static readonly string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "art"), choice = Path.Combine(WebView.Profile, "background.txt");
    public static readonly string[] Names = new[] { "None" }.Concat(Directory.Exists(folder) ? Directory.GetFiles(folder, "*-small.jpg").Select(f => Path.GetFileName(f).Replace("-small.jpg", "")) : new string[0]).ToArray();

    static string Current { get { var name = File.Exists(choice) ? File.ReadAllText(choice) : "Blue"; return Names.Contains(name) ? name : "None"; } }

    public static bool Choose(string name)
    {
        if (!Names.Contains(name)) return false;
        Directory.CreateDirectory(WebView.Profile);
        File.WriteAllText(choice, name);
        return true;
    }

    public static string Picture(string name)
    {
        var file = Path.Combine(folder, name + ".jpg");
        return File.Exists(file) ? "url(data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(file)) + ")" : "none";
    }

    // Shows the chosen picture on an open start page.
    public static string Script
    {
        get
        {
            return "document.body.style.backgroundImage='" + Picture(Current) + "';document.querySelectorAll('footer a').forEach(function(a){if(a.title=='" + Current + "')a.setAttribute('aria-current','true');else a.removeAttribute('aria-current')})";
        }
    }
}
