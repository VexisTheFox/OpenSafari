// The settings, kept as "name=value" lines in profile\settings.txt, and Safari's Settings window for them.
// Only what differs from the default is stored. Choices for one website are named "site.<section>.<host>".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

static class Settings
{
    static readonly Dictionary<string, string> defaults = new Dictionary<string, string>
    {
        { "open", "new" }, { "window", "start" }, { "tab", "start" }, { "home", "https://www.apple.com/" }, { "history", "365" },
        { "download.folder", "" }, { "download.ask", "0" }, { "download.clear", "day" }, { "download.open", "0" },
        { "tab.close", "0" }, { "tab.click", "1" }, { "tab.front", "0" }, { "tab.keys", "1" }, { "search", "google" },
        { "http.warn", "0" }, { "javascript", "1" }, { "tracking", "1" }, { "cookies.block", "0" }, { "motion", "windows" }, { "images", "1" },
        { "address.full", "0" }, { "font", "0" }, { "tab.links", "0" }, { "css", "" }, { "encoding", "ISO-8859-1" }, { "developer", "0" },
        { "site.reader", "0" }, { "site.autoplay", "2" }, { "site.zoom", "100" }, { "site.popups", "notify" }, { "site.downloads", "ask" }, { "site.motion", "setting" }, { "site.engine", "auto" }
    };
    static readonly string file = Path.Combine(WebView.Profile, "settings.txt");
    static DateTime seen; // the file as this window last read or wrote it
    static Dictionary<string, string> values = Read();

    static Dictionary<string, string> Read()
    {
        seen = File.GetLastWriteTimeUtc(file);
        return File.Exists(file)
        ? File.ReadAllLines(file).Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).GroupBy(x => x[0]).ToDictionary(g => g.Key, g => g.Last()[1])
        : new Dictionary<string, string>();
    }

    public static event Action<string> Changed; // gets the name of the setting, or "" for all of them

    public static string Get(string name) { string v; return values.TryGetValue(name, out v) || defaults.TryGetValue(name, out v) ? v : ""; }
    public static bool On(string name) { return Get(name) == "1"; }
    public static int Number(string name) { int n; return int.TryParse(Get(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0; }

    // null goes back to the default.
    public static void Set(string name, string value)
    {
        string usual;
        Action change = () =>
        {
            if (value == null || defaults.TryGetValue(name, out usual) && value == usual) values.Remove(name);
            else values[name] = value.Replace("\r", "").Replace("\n", " ");
        };
        change();
        bool others = false;
        try
        {
            if (File.Exists(file) && File.GetLastWriteTimeUtc(file) != seen) { values = Read(); change(); others = true; } // another window changed something
            Library.Write(file, values.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value));
            seen = File.GetLastWriteTimeUtc(file);
        }
        catch (Exception e)
        {
            if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
            MessageBox.Show("This setting works until you close the browser, but it could not be saved: " + e.Message, "Settings");
        }
        if (Changed != null) Changed(name);
        if (Changed != null && others) Changed(""); // the engines need all of it
    }

    public static string Site(string section, string host) { var own = Get("site." + section + "." + host); return own != "" ? own : Get("site." + section); }
    public static Dictionary<string, string> Sites(string section)
    {
        var start = "site." + section + ".";
        return values.Where(x => x.Key.StartsWith(start)).ToDictionary(x => x.Key.Substring(start.Length), x => x.Value);
    }

    // Page zoom, remembered per website. factor 0 = back to the usual size.
    public static double ZoomOf(string host) { int percent; return host != "" && int.TryParse(Site("zoom", host), out percent) ? Math.Max(0.3, Math.Min(5, percent / 100.0)) : 1; }
    public static void Zoom(string host, double now, double factor)
    {
        int usual = Number("site.zoom"), percent = factor == 0 ? usual : (int)Math.Round(100 * Math.Max(0.3, Math.Min(5, now * factor)));
        Set("site.zoom." + host, percent == usual ? null : percent.ToString(CultureInfo.InvariantCulture));
    }

    public static bool ReduceMotion { get { var m = Get("motion"); return m == "on" || m == "windows" && !SystemParameters.ClientAreaAnimation; } }
}

sealed class SettingsWindow
{
    static SettingsWindow open;
    static readonly string[] sections = // name | what it does | values
    {
        "reader|Automatically use Reader on the websites below:|1=On|0=Off",
        "autoplay|Allow the websites below to automatically play media:|1=Allow All Auto-Play|2=Stop Media with Sound|3=Never Auto-Play",
        "zoom|Control the page zoom level on the websites below:|50=50%|75=75%|85=85%|100=100%|115=115%|125=125%|150=150%|175=175%|200=200%|250=250%|300=300%",
        "popups|Allow pop-up windows on the websites below:|notify=Block and Notify|block=Block|allow=Allow",
        "downloads|Allow downloads on websites with the settings below:|ask=Ask|deny=Deny|allow=Allow",
        "motion|Choose which websites always keep their animations:|setting=Follow Animations Settings|play=Always Play",
        "engine|Choose the engine that draws the websites below:|auto=Automatic|webkit=WebKit|edge=Edge"
    };
    static readonly string[] sectionNames = { "Reader", "Auto-Play", "Page Zoom", "Pop-up Windows", "Downloads", "Page Animations", "Engine" };

    readonly Browser browser;
    readonly Window window;
    readonly ScrollViewer view = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(26, 24, 26, 10), Focusable = false };
    readonly List<RadioButton> tabs = new List<RadioButton>();
    StackPanel pane; // the one being filled

    // section: one of the names within "Websites".
    public static Window Show(Browser browser, string name, string section = null)
    {
        if (open == null) open = new SettingsWindow(browser);
        foreach (var tab in open.tabs) if (name == null ? tab == open.tabs[0] && open.pane == null : (string)tab.Content == name) tab.IsChecked = true;
        if (section != null) ((RadioButton)((Panel)open.pane.Children[0]).Children[Array.IndexOf(sectionNames, section)]).IsChecked = true;
        open.window.Show();
        open.window.Activate();
        return open.window;
    }

    SettingsWindow(Browser browser)
    {
        this.browser = browser;
        window = new Window
        {
            Title = "Settings", Owner = browser.Window, Width = 950, Height = 600, MinWidth = 720, MinHeight = 380, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = browser.Window.FontFamily, FontSize = 13, UseLayoutRounding = true
        };
        window.Resources.MergedDictionaries.Add(browser.Window.Resources);
        window.SetResourceReference(Control.BackgroundProperty, "Bar");
        window.SetResourceReference(Control.ForegroundProperty, "Ink");
        window.Closed += delegate { open = null; };
        window.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && !(e.OriginalSource is ComboBoxItem)) window.Close(); };
        window.SourceInitialized += delegate { int on = browser.Dark ? 1 : 0; var h = new WindowInteropHelper(window).Handle; if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4); }; // a dark title bar; 19 before Windows 10 2004

        var names = new StackPanel { Margin = new Thickness(12, 16, 12, 12), Width = 150 };
        Action<string, Action> add = (name, fill) =>
        {
            var tab = new RadioButton { Content = name, GroupName = "settings", Height = 32, Margin = new Thickness(0, 0, 0, 2) };
            tab.SetResourceReference(FrameworkElement.StyleProperty, "Section");
            tab.Checked += delegate { view.Content = pane = new StackPanel(); fill(); view.ScrollToTop(); };
            tabs.Add(tab);
            names.Children.Add(tab);
        };
        add("General", General); add("Tabs", Tabs); add("Search", Search); add("Security", Security); add("Privacy", Privacy); add("Websites", Websites);
        add("Animations", Animations); add("Extensions", ShowExtensions); add("Advanced", Advanced); add("Feature Flags", Flags); add("About", About);
        var root = new DockPanel();
        DockPanel.SetDock(names, Dock.Left);
        root.Children.Add(names);
        root.Children.Add(view);
        window.Content = root;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    // ---- panes

    void General()
    {
        Row("Browser opens with:", Choice("open", "new=A new window", "last=All tabs from last session"));
        Row("New windows open with:", Choice("window", "start=Start Page", "home=Homepage", "empty=Empty Page"));
        Row("New tabs open with:", Choice("tab", "start=Start Page", "home=Homepage", "empty=Empty Page", "same=Same Page"));
        var home = new TextBox { Text = Settings.Get("home"), Width = 330, Padding = new Thickness(4, 5, 4, 5), HorizontalAlignment = HorizontalAlignment.Left };
        home.LostFocus += delegate { Settings.Set("home", home.Text.Trim() == "" ? null : home.Text.Trim()); home.Text = Settings.Get("home"); };
        window.Closing += delegate { if (home.IsVisible && home.Text != Settings.Get("home")) Settings.Set("home", home.Text.Trim() == "" ? null : home.Text.Trim()); };
        Row("Homepage:", home, Button("Set to Current Page", () => { if (browser.Current.Url != "") { Settings.Set("home", browser.Current.Url); home.Text = Settings.Get("home"); } }));
        Row("Remove history items:", Choice("history", days =>
        {
            int gone = Library.Older(int.Parse(days));
            return gone == 0 ? null : "Are you sure you want to remove history items this soon?\n\n" + gone + " history items will be immediately removed. You cannot undo this action.";
        }, "1=After one day", "7=After one week", "14=After two weeks", "30=After one month", "365=After one year", "0=Manually"));
        var folder = Note(Downloads.Folder);
        Row("File download location:", folder, Button("Other…", () =>
        {
            var chosen = Downloads.PickFolder(window);
            if (chosen != null) { Settings.Set("download.folder", chosen); folder.Text = Downloads.Folder; }
        }), Check("download.ask", "Ask for each download"));
        Row("Remove download list items:", Choice("download.clear", "day=After one day", "quit=When the browser quits", "done=Upon successful download", "never=Manually"));
        Row("", Check("download.open", "Open “safe” files after downloading"), Note("“Safe” files include movies, pictures, sounds, PDF and text documents."));
    }

    void Tabs()
    {
        Row("Automatically close tabs:", Choice("tab.close", "0=Manually", "1=After one day", "7=After one week", "30=After one month"));
        Row("Tabs:", Check("tab.click", "Ctrl-click or middle-click opens a link in a new tab"), Check("tab.front", "When a link opens in a new tab, make it active"), Check("tab.keys", "Use Ctrl-1 through Ctrl-9 to switch tabs"));
    }

    void Search() { Row("Search engine:", Choice("search", "google=Google", "yahoo=Yahoo", "bing=Bing", "duckduckgo=DuckDuckGo", "ecosia=Ecosia")); }

    void Security()
    {
        Row("Non-secure site connections:", Check("http.warn", "Warn before connecting to a website over HTTP"));
        Row("Web content:", Check("javascript", "Enable JavaScript"), Note("Applies to pages you open or reload from now on."));
    }

    void Privacy()
    {
        Row("Website tracking:", Check("tracking", "Prevent cross-site tracking"), Note("Websites cannot use cookies while they are embedded in another website."));
        Row("Cookies:", Check("cookies.block", "Block all cookies", "Websites may not work if you do this. Are you sure you want to block all cookies?"));
        var done = Note("");
        Row("Website data:", Button("Remove All Website Data…", async () =>
        {
            if (!Agreed("Remove all cookies, caches and other data that websites have stored? You will be signed out everywhere. You cannot undo this action.")) return;
            done.Text = "Removing…";
            done.Text = await browser.RemoveData();
        }), done);
        Row("", Note("YouTube, Netflix and other streaming sites, and the ones you choose under Websites, Engine, run in the Edge engine. It keeps its own cookies, so of the settings on this page only “Remove All Website Data” reaches it."));
    }

    void Websites()
    {
        var names = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
        var table = new StackPanel();
        for (int i = 0; i < sections.Length; i++)
        {
            var parts = sections[i].Split('|');
            var tab = new RadioButton { Content = sectionNames[i], GroupName = "websites", MinWidth = 100 };
            tab.SetResourceReference(FrameworkElement.StyleProperty, "Section");
            tab.Checked += delegate { FillSites(table, parts[0], parts[1], parts.Skip(2).ToArray()); };
            names.Children.Add(tab);
        }
        pane.Children.Add(names);
        pane.Children.Add(table);
        ((RadioButton)names.Children[0]).IsChecked = true;
    }

    void FillSites(StackPanel table, string section, string text, string[] options)
    {
        table.Children.Clear();
        table.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 12) });
        var configured = Settings.Sites(section);
        var current = browser.HostsFor(section).Except(configured.Keys).OrderBy(x => x).ToList();
        Action<string, IEnumerable<string>> part = (title, hosts) =>
        {
            table.Children.Add(Dim(new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(0, 6, 0, 6) }));
            foreach (var host in hosts)
            {
                var site = host;
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var remove = Button("Remove", () => { Settings.Set("site." + section + "." + site, null); FillSites(table, section, text, options); });
                remove.Visibility = configured.ContainsKey(site) ? Visibility.Visible : Visibility.Hidden;
                remove.Margin = new Thickness(8, 0, 0, 0);
                AutomationProperties.SetName(remove, "Remove " + site);
                var choice = Choice("site." + section + "." + site, options);
                choice.SelectionChanged += delegate { remove.Visibility = Visibility.Visible; };
                AutomationProperties.SetName(choice, site);
                DockPanel.SetDock(remove, Dock.Right);
                DockPanel.SetDock(choice, Dock.Right);
                line.Children.Add(remove);
                line.Children.Add(choice);
                line.Children.Add(new TextBlock { Text = site, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                table.Children.Add(line);
            }
        };
        if (current.Count > 0) part("Currently Open Websites", current);
        part(configured.Count > 0 ? "Configured Websites" : "No Configured Websites", configured.Keys.OrderBy(x => x));
        if (section == "reader" || section == "autoplay") table.Children.Add(Note("Does not apply to websites that run in the Edge engine, such as Netflix."));
        if (section == "engine") table.Children.Add(Note("Automatic uses Edge for YouTube and for websites with copy-protected films, such as Netflix, and WebKit for all others. Edge scrolls more smoothly on heavy pages, such as news sites with moving adverts, but it keeps its own cookies: you sign in there separately. Changes apply to pages you open from now on."));
        if (section == "motion") return; // the Animations page is the setting for all other websites
        var other = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        other.Children.Add(new TextBlock { Text = "When visiting other websites:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        var usual = Choice("site." + section, options);
        AutomationProperties.SetName(usual, "When visiting other websites");
        other.Children.Add(usual);
        table.Children.Add(other);
    }

    void Animations()
    {
        Row("Reduce motion:", Choice("motion", "windows=Same as Windows", "on=On", "off=Off"), Note("On shortens page animations to an instant, stops smooth scrolling that pages start themselves, and tells websites that you prefer less motion."));
        Row("Animated images:", Check("images", "Auto-play animated images"), Note("Off shows the first frame of GIF pictures and stops animated SVG drawings."));
        Button now = null;
        now = Button(browser.Current.Paused ? "Play All Animations" : "Pause All Animations", () => { var page = browser.Current; page.Pause(!page.Paused); now.Content = page.Paused ? "Play All Animations" : "Pause All Animations"; });
        Row("Current page:", now, Note("Also in the menu at the top right. Stops moving elements, animated images and videos without sound until you play them again or leave the page."));
        Row("", Button("Exceptions for Websites…", () => Show(browser, "Websites", "Page Animations")), Note("Changes apply to pages you open or reload from now on. Animations that a page draws by itself on a canvas, such as games, are not affected."));
    }

    void ShowExtensions()
    {
        WebView.Apply(); // reads the folder again
        foreach (var x in Extensions.Loaded)
        {
            var entry = x;
            var on = Check("extension." + entry.File, entry.Title);
            on.IsChecked = Extensions.Enabled(entry);
            on.IsEnabled = entry.Works;
            pane.Children.Add(on);
            pane.Children.Add(new Border { Child = Note(entry.Works ? entry.File : entry.Detail), Margin = new Thickness(24, 0, 0, 10) });
        }
        if (Extensions.Loaded.Count == 0) pane.Children.Add(new TextBlock { Text = "No Extensions", Margin = new Thickness(0, 0, 0, 12) });
        pane.Children.Add(Button("Open Extensions Folder", () => Process.Start("explorer.exe", "\"" + Extensions.Folder + "\"")));
        pane.Children.Add(Note("Put userscripts (.user.js) in this folder, then open this page again. Extensions from the App Store cannot run on Windows."));
    }

    void Advanced()
    {
        Row("Smart Search Field:", Check("address.full", "Show full website address"));
        Row("Never use font sizes smaller than:", Choice("font", "0=Off", "9=9", "10=10", "11=11", "12=12", "14=14", "18=18", "24=24"));
        Row("Accessibility:", Check("tab.links", "Press Tab to highlight each item on a webpage"));
        var css = Note("");
        Action name = () => css.Text = Settings.Get("css") == "" ? "None Selected" : Settings.Get("css");
        name();
        Row("Style sheet:", css, Button("Other…", () =>
        {
            var pick = new Microsoft.Win32.OpenFileDialog { Filter = "Style sheets (*.css)|*.css" };
            if (pick.ShowDialog(window) == true) { Settings.Set("css", pick.FileName); name(); }
        }), Button("None", () => { Settings.Set("css", null); name(); }));
        Row("Default encoding:", Choice("encoding", "ISO-8859-1=Western (ISO Latin 1)", "UTF-8=Unicode (UTF-8)", "windows-1250=Central European (Windows)", "ISO-8859-2=Central European (ISO Latin 2)", "windows-1251=Cyrillic (Windows)", "windows-1253=Greek (Windows)",
            "windows-1254=Turkish (Windows)", "windows-1255=Hebrew (Windows)", "windows-1256=Arabic (Windows)", "Shift_JIS=Japanese (Shift JIS)", "EUC-KR=Korean", "GB18030=Chinese (Simplified)", "Big5=Chinese (Traditional)"));
        Row("Proxies:", Button("Change Settings…", () => Process.Start("ms-settings:network-proxy")), Note("A change counts from the next start."));
        Row("", Check("developer", "Show features for web developers"), Note("Adds “Show Web Inspector” (F12) to the menu at the top right."));
    }

    void Flags()
    {
        pane.Children.Add(Note("These switch unfinished parts of WebKit on or off. A change can break websites; “Reset” puts everything back."));
        var search = new TextBox { Padding = new Thickness(4, 5, 4, 5), Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(search, "Search feature flags");
        var list = new StackPanel();
        Action fill = () =>
        {
            list.Children.Clear();
            foreach (var f in WebView.Features())
            {
                var on = Check("flag." + f.Key, f.Name);
                on.ToolTip = f.Details == "" ? null : f.Details;
                on.IsChecked = f.Default != (Settings.Get("flag." + f.Key) != "");
                on.Tag = f;
                list.Children.Add(on);
            }
        };
        fill();
        search.TextChanged += delegate { foreach (CheckBox x in list.Children) x.Visibility = ((string)x.Content).IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) >= 0 ? Visibility.Visible : Visibility.Collapsed; };
        pane.Children.Add(search);
        pane.Children.Add(Button("Reset Feature Flags", () => { foreach (var f in WebView.Features()) if (Settings.Get("flag." + f.Key) != "") Settings.Set("flag." + f.Key, null); search.Text = ""; fill(); }));
        pane.Children.Add(list);
    }

    void About()
    {
        pane.Children.Add(new Image { Source = Downloads.IconOf(Process.GetCurrentProcess().MainModule.FileName), Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) });
        pane.Children.Add(new TextBlock { Text = Program.Name, FontSize = 22, FontWeight = FontWeights.SemiBold });
        pane.Children.Add(new TextBlock { Text = "Maintained by " + Program.Maintainer, Margin = new Thickness(0, 4, 0, 14) });
        pane.Children.Add(Note("Version " + typeof(Program).Assembly.GetName().Version.ToString(2) + ", engine " + Path.GetFileName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')) + ", WebKit " + WebView.SafariVersion
            + "\n" + Engine.State.Replace("; ", "\n") + "\n\nNot made by Apple. Safari is a trademark of Apple Inc. The pages are drawn by WebKit; sites with copy-protected films and the ones you choose run in Microsoft Edge WebView2. Reader uses Mozilla's Readability."));
    }

    // ---- building blocks

    void Row(string label, params FrameworkElement[] controls)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(215) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = label, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 12, 0) });
        var right = new StackPanel();
        foreach (var c in controls)
        {
            if (label != "" && (c is ComboBox || c is TextBox)) AutomationProperties.SetName(c, label.TrimEnd(':'));
            right.Children.Add(c);
        }
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        pane.Children.Add(row);
    }

    ComboBox Choice(string name, params string[] options) { return Choice(name, null, options); }

    // confirm gets the new value and returns a question to ask first, or null.
    ComboBox Choice(string name, Func<string, string> confirm, params string[] options)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left };
        var parts = name.Split(new[] { '.' }, 3);
        Func<string> now = () => parts[0] == "site" && parts.Length == 3 ? Settings.Site(parts[1], parts[2]) : Settings.Get(name);
        Action select = () => box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(x => (string)x.Tag == now());
        foreach (var o in options) { var pair = o.Split(new[] { '=' }, 2); box.Items.Add(new ComboBoxItem { Tag = pair[0], Content = pair[1] }); }
        if (!box.Items.Cast<ComboBoxItem>().Any(x => (string)x.Tag == now())) box.Items.Add(new ComboBoxItem { Tag = now(), Content = now() + (name.StartsWith("site.zoom") ? "%" : "") });
        select();
        box.SelectionChanged += delegate
        {
            var value = (string)((ComboBoxItem)box.SelectedItem).Tag;
            if (value == now()) return;
            var question = confirm == null ? null : confirm(value);
            if (question == null || Agreed(question)) Settings.Set(name, value); else select();
        };
        return box;
    }

    CheckBox Check(string name, string text, string question = null)
    {
        var box = new CheckBox { Content = text, IsChecked = Settings.On(name), HorizontalAlignment = HorizontalAlignment.Left };
        box.Click += delegate
        {
            bool on = box.IsChecked == true;
            if (on && question != null && !Agreed(question)) { box.IsChecked = false; return; }
            var feature = box.Tag as WebView.Feature;
            Settings.Set(name, feature != null && on == feature.Default ? null : on ? "1" : "0");
        };
        return box;
    }

    Button Button(string text, Action click)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Height = 28, Margin = new Thickness(0, 2, 0, 8) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Text");
        button.Click += delegate { click(); };
        return button;
    }

    TextBlock Note(string text) { return Dim(new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 6) }); }
    static TextBlock Dim(TextBlock t) { t.SetResourceReference(TextBlock.ForegroundProperty, "Dim"); return t; }
    bool Agreed(string question) { return MessageBox.Show(window, question, "Settings", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK; }
}
