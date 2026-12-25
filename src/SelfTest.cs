// OpenSafari.exe --selftest: drives the real window against a local web server. Prints one line per check; exit code = failures.
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

static class SelfTest
{
    // OPENSAFARI_PART = 1, 2 or 3 runs only that part, each with a port of its own so that they can run at the same time.
    static readonly int part = int.Parse(Environment.GetEnvironmentVariable("OPENSAFARI_PART") ?? "0");
    static readonly string Here = "localhost:" + (18734 + part), Site = "http://" + Here + "/";
    static int failures;
    static string upload = "";
    static int seen; // how often /a was asked for

    static void Check(string name, bool ok, object detail = null) { if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + name + (ok || detail == null ? "" : "  -> " + detail)); Console.Out.Flush(); }

    static bool MatchAll(string pattern, params string[] urls) { return urls.All(u => System.Text.RegularExpressions.Regex.IsMatch(u, UserScript.Match(pattern))); }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out WK.Rect r);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetFileAttributes(string path);

    static async Task<bool> Until(Func<bool> done, int seconds = 15)
    {
        for (int i = 0; i < seconds * 20; i++) { if (done()) return true; await Task.Delay(50); }
        return false;
    }

    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);

    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out WK.Rect r);

    static bool ClearsToBar(Browser b)
    {
        var target = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(b.Window)).CompositionTarget;
        return target.BackgroundColor == ((System.Windows.Media.SolidColorBrush)b.Window.Resources["Bar"]).Color;
    }

    static void Click(WebView v, int x, int y, int button = 0, int keys = 0) // page coordinates; button 0 = left, 6 = middle; keys 8 = Ctrl
    {
        double scale = PresentationSource.FromVisual(v).CompositionTarget.TransformToDevice.M11;
        var at = (IntPtr)((int)(y * scale) << 16 | (int)(x * scale));
        PostMessage(v.Window, 0x200, IntPtr.Zero, at); PostMessage(v.Window, (uint)(0x201 + button), (IntPtr)((button == 0 ? 1 : 16) | keys), at); PostMessage(v.Window, (uint)(0x202 + button), (IntPtr)keys, at);
    }
    static async Task Press(WebView v, params int[] keys)
    {
        foreach (int k in keys) { PostMessage(v.Window, 0x100, (IntPtr)k, (IntPtr)1); PostMessage(v.Window, 0x101, (IntPtr)k, unchecked((IntPtr)(int)0xC0000001)); await Task.Delay(60); }
    }
    // Presses OK in a native dialog and waits for it to go away. A file dialog gets the file name first.
    static Task<bool> Answer(string file, params string[] titles) { return Answer(true, file, titles); }
    static async Task<bool> Answer(bool yes, string file, params string[] titles)
    {
        IntPtr h = IntPtr.Zero;
        if (!await Until(() => { foreach (var t in titles) if ((h = FindWindow("#32770", t)) != IntPtr.Zero) return true; return false; }, 8)) return false;
        await Task.Delay(700);
        if (file != null) SendMessage(GetDlgItem(h, 1148), 0x0C, IntPtr.Zero, file);
        var ok = yes ? GetDlgItem(h, 1) : IntPtr.Zero;
        PostMessage(ok != IntPtr.Zero ? ok : GetDlgItem(h, 2), 0xF5, IntPtr.Zero, IntPtr.Zero); // a lone OK button has id 2
        return await Until(() => !IsWindow(h), 5);
    }
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);

    static async Task<bool> Dismiss(Browser b, bool ok)
    {
        Window prompt = null;
        if (!await Until(() => { foreach (Window w in Application.Current.Windows) if (w.Owner == b.Window) prompt = w; return prompt != null; }, 8)) return false;
        prompt.DialogResult = ok;
        return true;
    }

    // Fills in the sign-in window; returns the text it showed, or null if none came up.
    static async Task<string> SignIn(Browser b, string name, string password)
    {
        Window dialog = null;
        if (!await Until(() => { foreach (Window w in Application.Current.Windows) if (w.Owner == b.Window) dialog = w; return dialog != null; }, 8)) return null;
        await Task.Delay(200);
        var parts = ((StackPanel)dialog.Content).Children;
        parts.OfType<TextBox>().First().Text = name;
        parts.OfType<PasswordBox>().First().Password = password;
        var text = parts.OfType<TextBlock>().First().Text;
        dialog.DialogResult = name != null;
        await Until(() => !dialog.IsVisible, 5);
        return text;
    }

    static async Task<string> Read(WebView v, string script)
    {
        string result = null; bool done = false;
        v.Run(script, x => { result = x; done = true; });
        await Until(() => done, 5);
        return result;
    }

    const string Article = "<title>Kůň &amp; <b>co</title><nav>menu menu</nav><article><h1>Horse</h1>{0}<img src=x onerror=\"document.documentElement.dataset.ran=1\"></article>";

    // Four seconds of "Big Buck Bunny", (c) copyright 2008, Blender Foundation / www.bigbuckbunny.org, CC BY 3.0.
    const string Film = @"<title>film</title><video id=v muted></video><script>(async()=>{
const until=async f=>{for(let i=0;i<160&&!f();i++)await new Promise(r=>setTimeout(r,50))},on=(o,t)=>new Promise(f=>o.addEventListener(t,f,{once:true}));
try{const m=new MediaSource;v.src=URL.createObjectURL(m);await on(m,'sourceopen');
for(const [n,t] of [['film.m4v','video/mp4; codecs=""avc1.64000d""'],['film.m4a','audio/mp4; codecs=""mp4a.40.2""']]){const b=m.addSourceBuffer(t);b.appendBuffer(await(await fetch(n)).arrayBuffer());await on(b,'updateend')}
m.endOfStream();await v.play();await until(()=>v.currentTime>.5);const a=v.currentTime;v.currentTime=2.5;await until(()=>!v.seeking&&v.currentTime>2.7);
const z=v.currentTime;await until(()=>v.ended);const end=v.ended;
v.loop=true;await v.play();let round=0;v.addEventListener('seeked',()=>round++);v.currentTime=3;await until(()=>round>1&&v.currentTime>.3&&v.currentTime<2);const loops=round>1&&!v.paused;v.pause();
// a plain file, shown at another size after its end
const p=document.body.appendChild(document.createElement('video'));p.muted=true;p.src='film.m4v';await p.play();p.currentTime=3.5;await until(()=>p.ended);
await new Promise(r=>setTimeout(r,2500));p.style.width='200px';await new Promise(r=>setTimeout(r,500));const whole=!p.error;p.currentTime=1;await p.play();await until(()=>!p.seeking&&p.currentTime>1.2);
document.title=['film',a>.5&&a<2,z>2.7&&z<4,v.videoWidth,end,loops,whole&&p.currentTime>1.2&&p.currentTime<4,document.createElement('video').canPlayType('video/webm')].join(' ')}catch(e){document.title='film '+e}})()</script>";

    static string Page(HttpListenerContext c)
    {
        var r = c.Response;
        switch (c.Request.Url.AbsolutePath)
        {
            case "/a": seen++; return "<title>a</title>a";
            case "/draw": return "<title>draw</title><style>@keyframes m{to{transform:translateX(300px)}}div{animation:m 1s infinite;width:9px;height:9px;background:red}</style><div></div><script>n=0;(function f(){n++;requestAnimationFrame(f)})()</script>";
            case "/film": return Film;
            case "/b": return "<title>Příliš žluťoučký kůň</title>b";
            case "/form": return "<title>form</title><form action=/sent><input name=x autofocus><input name=y><button>go</button></form>";
            case "/sent": return "<title>" + c.Request.Url.Query + "</title>";
            case "/mouse": return "<title>mouse</title><body style='margin:0;height:100vh' onclick=\"document.title=event.clientX+','+event.clientY\">";
            case "/open": return "<title>opener</title><body style='margin:0;height:100vh' onclick=\"window.open('/popup')\">";
            case "/popup": return "<title>popup</title><script>opener.document.title='talked to opener'</script>";
            case "/alert": return "<title>x</title><script>alert('A');document.title='confirm '+confirm('B')+' '+prompt('C','kůň')</script>";
            case "/upload": return "<title>pick</title><body style='margin:0'><input type=file style='position:fixed;inset:0;font-size:200px' onchange=\"fetch('/up',{method:'POST',body:this.files[0]}).then(()=>document.title='sent '+this.files[0].name)\">";
            case "/ext": return "<title>ext</title><script>onload=()=>document.title='script '+(window.mine||'none')</script>";
            case "/find": return "<title>find</title><p>Horse one<p>horse two<p>HORSE three<p>cow";
            case "/article": return string.Format(Article, string.Concat(Enumerable.Repeat("<p>The horse is a domesticated animal, and it belongs to the family of odd-toed mammals, which has a long, long history. ", 12)));
            case "/link": return "<title>link</title><a download='saved by link.txt' href='/a' style='position:fixed;inset:0'>x</a>";
            case "/frame": return "<title>frame</title><img src='" + Site.Replace("localhost", "127.0.0.1") + "auth'>";
            case "/scroll": return "<title>scroll</title><body style='margin:0;height:5000px'><div id=stuck style='position:sticky;top:0;height:50px'></div><script>steps=0;onscroll=()=>steps++</script>";
            case "/edge": return "<title>edge</title><body>";
            case "/js": return "<title>off</title><script>document.title='on'</script>";
            case "/small": return "<title>small</title><span id=s style='font-size:8px'>text</span>";
            case "/go": return "<title>go</title><a href='/a' style='position:fixed;inset:0'>x</a>";
            case "/autopopup": return "<title>autopopup</title><script>window.open('/popup')</script>";
            case "/sound": return "<title>sound</title><script>var b=new Uint8Array(44+8000).fill(200,44);b.set([82,73,70,70,100,31,0,0,87,65,86,69,102,109,116,32,16,0,0,0,1,0,1,0,64,31,0,0,64,31,0,0,1,0,8,0,100,97,116,97,64,31,0,0]);new Audio(URL.createObjectURL(new Blob([b],{type:'audio/wav'}))).play().then(()=>document.title='played',e=>document.title=e.name)</script>";
            case "/thirdparty": return "<title>third</title><script>onmessage=e=>document.title='third '+e.data</script><iframe src='" + Site.Replace("localhost", "127.0.0.1") + "embedded'></iframe>";
            case "/embedded": r.AddHeader("Set-Cookie", "inner=1; Max-Age=86400; Path=/"); return "<title>embedded</title><script>if(parent!=window)parent.postMessage('" + ((c.Request.Headers["Cookie"] ?? "").Contains("inner=1") ? "sent" : "none") + "','*')</script>";
            case "/attach": r.AddHeader("Content-Disposition", "attachment; filename=page.html"); return "<title>must not be shown</title>";
            case "/many": return "<title>many</title>" + string.Concat(Enumerable.Repeat("<iframe src=/attach></iframe>", 3));
            case "/foreign": return "<title>foreign</title><iframe src='" + Site.Replace("localhost", "127.0.0.1") + "inner'></iframe>";
            case "/inner": return "<script>setTimeout(()=>location='/attach',300)</script>";
            case "/opaque": return "<title>opaque</title><iframe src=\"data:text/html,<script>setTimeout(()=>location='" + Site + "attach',300)</script>\"></iframe>";
            case "/emptypopup": return "<title>emptypopup</title><script>window.open('','_blank')</script>";
            case "/oddname": return "<title>oddname</title><a download href='/go|ne' style='position:fixed;inset:0'>x</a>";
            case "/broken": return "<title>broken</title><a download href='/gone' style='position:fixed;inset:0'>x</a>";
            case "/motion": return "<title>motion</title><style>@keyframes m{to{transform:translateX(300px)}}@keyframes f{from{opacity:0}}#e{animation:m 2s linear infinite}.f{animation:f 9s}</style><div id=e>x</div><svg id=v width=50 height=50><rect width=9 height=9><animate attributeName=x to=40 dur=2s repeatCount=indefinite /></rect></svg><img id=g width=64 height=64 src='data:image/gif;base64,R0lGODlhAQABAIAAAP8AAAAA/yH/C05FVFNDQVBFMi4wAwEAAAAh+QQACgAAACwAAAAAAQABAAACAkQBACH5BAAKAAAALAAAAAABAAEAAAICTAEAOw=='><iframe srcdoc=\"<style>@keyframes m{to{margin:9px}}p{animation:m 2s infinite}</style><p>x\"></iframe>";
            case "/auth":
            case "/auth2":
                if (c.Request.Headers["Authorization"] == "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("me:right"))) return "<title>signed in</title>";
                r.StatusCode = 401; r.AddHeader("WWW-Authenticate", "Basic realm=\"Test " + c.Request.Url.AbsolutePath + "\""); return "<title>denied</title>";
            case "/up": upload = new StreamReader(c.Request.InputStream).ReadToEnd(); return "";
            case "/file": r.AddHeader("Content-Disposition", "attachment; filename=\"..\\\\..\\\\evil name.bin\""); r.ContentType = "application/octet-stream"; return "PAYLOAD";
            case "/cookie":
                var had = c.Request.Headers["Cookie"] ?? "";
                r.AddHeader("Set-Cookie", "stay=1; Max-Age=86400; Path=/");
                return "<title>cookie " + (had.Contains("stay=1") ? "seen" : "new") + "</title><script>document.title+=' storage '+(localStorage.k||'new');localStorage.k='seen'</script>";
        }
        r.StatusCode = 404; return "<title>404</title>";
    }

    static async void Serve(HttpListener server)
    {
        while (server.IsListening)
        {
            HttpListenerContext c;
            try { c = await server.GetContextAsync(); } catch (Exception) { return; }
            if (c.Request.Url.AbsolutePath == "/slow") { Slow(c); continue; }
            c.Response.ContentType = "text/html; charset=utf-8";
            var name = c.Request.Url.AbsolutePath.Substring(1);
            var body = name.StartsWith("film.") ? Pages.Data(name) : Encoding.UTF8.GetBytes(Page(c));
            try { c.Response.OutputStream.Write(body, 0, body.Length); c.Response.Close(); } catch (HttpListenerException) { }
        }
    }

    // About 3 seconds for a file of 300,000 bytes.
    static async void Slow(HttpListenerContext c)
    {
        c.Response.ContentType = "application/octet-stream";
        c.Response.AddHeader("Content-Disposition", "attachment; filename=" + (c.Request.QueryString["n"] ?? "slow.bin"));
        c.Response.ContentLength64 = 300000;
        try
        {
            for (int i = 0; i < 30; i++) { await c.Response.OutputStream.WriteAsync(new byte[10000], 0, 10000); await Task.Delay(100); }
            c.Response.Close();
        }
        catch (HttpListenerException) { } // stopped by the test
        catch (InvalidOperationException) { }
    }

    // Before the browser reads its files.
    public static void Prepare()
    {
        Directory.CreateDirectory(WebView.Profile);
        // As if the browser had been closed during a download.
        var folder = Environment.GetEnvironmentVariable("OPENSAFARI_DOWNLOADS");
        File.WriteAllText(Path.Combine(folder, "cut.bin.download"), "half");
        File.AppendAllText(Path.Combine(WebView.Profile, "downloads.txt"), "Running\t" + Path.Combine(folder, "cut.bin") + "\t" + Path.Combine(folder, "cut.bin.download") + "\t" + Site + "slow\t4\t8\t" + DateTime.Now.ToString("s") + "\t\r\n");
    }

    public static void Start(Browser b, Application app)
    {
        var log = Environment.GetEnvironmentVariable("OPENSAFARI_LOG");
        if (log != null) Console.SetOut(new StreamWriter(log));
        b.Window.ShowActivated = false;
        Directory.CreateDirectory(Extensions.Folder);
        File.WriteAllText(Path.Combine(Extensions.Folder, "here.user.js"), "// ==UserScript==\n// @name Here\n// @match http://localhost/ext*\n// @run-at document-start\n// ==/UserScript==\nGM_setValue('v', 'ran'); window.mine = GM_getValue('v'); // end");
        File.WriteAllText(Path.Combine(Extensions.Folder, "other.user.js"), "// ==UserScript==\n// @name Other\n// @match https://example.org/*\n// ==/UserScript==\nwindow.mine = 'wrong site';");
        File.WriteAllText(Path.Combine(Extensions.Folder, "needs.user.js"), "// ==UserScript==\n// @name Needs\n// @match *://*/*\n// @grant GM_xmlhttpRequest\n// ==/UserScript==\nwindow.mine = 'unsupported';");
        b.Window.Loaded += async delegate
        {
            var server = new HttpListener();
            server.Prefixes.Add(Site); server.Prefixes.Add(Site.Replace("localhost", "127.0.0.1")); server.Start(); Serve(server);
            try { if (part < 2) await Run(b); if (part == 0 || part == 2) await RunSettings(b); if (part == 0 || part == 3) { await RunDrawing(b); await RunDownloads(b); } } catch (Exception e) { Check("no exception", false, e); }
            foreach (var d in Downloads.Running) if (d.Forget != null) d.Forget(); // or the window would ask before it closes
            await Task.Delay(300);
            server.Stop();
            Console.WriteLine(failures + " failed");
            app.Shutdown(failures);
        };
        b.Start(null);
    }

    static async Task Run(Browser b)
    {
        Check("address: host", Pages.Resolve("apple.com/mac") == "https://apple.com/mac");
        Check("address: scheme kept", Pages.Resolve(" http://a.b/c ") == "http://a.b/c");
        Check("address: local", Pages.Resolve("localhost:3000") == "http://localhost:3000" && Pages.Resolve("127.0.0.1/x") == "http://127.0.0.1/x");
        Check("address: search", Pages.Resolve("žlutý kůň 3.14") == "https://www.google.com/search?q=%C5%BElut%C3%BD%20k%C5%AF%C5%88%203.14" && Pages.Resolve("3.14").Contains("/search?") && Pages.Resolve("javascript:alert(1)").Contains("/search?"));
        Check("address: empty", Pages.Resolve("  ") == null);
        Check("error page escapes", !Pages.Error("<script>", "<img>").Contains("<script>") && !Pages.Error("", "<img>").Contains("<img>"));

        Check("userscript addresses", MatchAll("*://*.example.com/a*", "https://example.com/abc", "http://www.example.com/a") && !MatchAll("*://*.example.com/a*", "https://notexample.com/a") && !MatchAll("https://example.com/*", "https://example.com.evil.org/") && UserScript.Match("example.com") == null);
        Check("streaming sites", EdgeView.Wants("https://www.youtube.com/watch?v=1") && EdgeView.Wants("https://youtu.be/1") && EdgeView.Wants("https://www.twitch.tv/a") != Engine.PlaysVideo && EdgeView.Wants("https://www.netflix.com/") && !EdgeView.Wants("https://notyoutube.com/") && !EdgeView.Wants("https://youtube.com.evil.org/") && !EdgeView.Wants("file:///youtube.com"));
        Settings.Set("site.engine.example.com", "edge"); Settings.Set("site.engine.youtube.com", "webkit");
        Check("engine chosen for a website", EdgeView.Wants("https://www.example.com/a") && !EdgeView.Wants("https://sub.example.com/") && !EdgeView.Wants("file://example.com/a") && !EdgeView.Wants("https://www.youtube.com/") && EdgeView.Wants("https://vimeo.com/"));
        Settings.Set("site.engine.example.com", null); Settings.Set("site.engine.youtube.com", null);

        var one = b.Active;
        Check("start page", await Until(() => one.Title == "Start Page"), one.Title);
        var chosen = Path.Combine(WebView.Profile, "background.txt");
        var pick = "document.body.insertAdjacentHTML('beforeend','<a id=pick href=background:Pink>x</a>');document.getElementById('pick').click()";
        bool pictures = Backgrounds.Names.Contains("Quail"); // they are not part of the source code
        if (pictures)
        {
            one.Run("document.querySelector('footer a[title=Quail]').click()");
            await Until(() => File.Exists(chosen), 5); await Task.Delay(300);
            var picture = await Read(one, "document.body.style.backgroundImage.slice(0,4)+document.querySelector('[aria-current]').title");
            Check("start page background can be changed", picture == "url(Quail" && File.ReadAllText(chosen) == "Quail", picture);
            b.Shortcut(Key.F5, ModifierKeys.None); picture = null;
            for (int i = 0; i < 30 && picture != "url(Quail"; i++) { await Task.Delay(100); picture = await Read(one, "document.body.style.backgroundImage.slice(0,4)+(document.querySelector('[aria-current]')||'').title"); }
            Check("reload keeps the start page", picture == "url(Quail", picture);
        }
        one.Load(Site + "a"); await Until(() => one.Title == "a");
        one.Run(pick); await Task.Delay(500);
        Check("a site cannot change the background", (pictures ? File.ReadAllText(chosen) == "Quail" : !File.Exists(chosen)) && one.Title == "a", one.Url);
        one.Load(Site + "b"); Check("Czech title", await Until(() => one.Title == "Příliš žluťoučký kůň"), one.Title);
        var two = b.NewTab(Site + "form"); await Until(() => two.Title == "form");
        Check("tabs keep own history", b.Count == 2 && one.CanGoBack && !two.CanGoBack);
        one.Back(); Check("back", await Until(() => one.Title == "a" && one.CanGoForward), one.Title);

        b.FocusPage(); await Task.Delay(500);
        await Press(two, 'A', 'B', 9, 'C', 0x25, 'D', 13); // a b Tab c Left d Enter
        if (!await Until(() => two.Title == "?x=ab&y=dc", 5)) { two.Run("document.title='focus '+document.hasFocus()+' el '+document.activeElement.name+' x='+document.forms[0]?.x.value+' y='+document.forms[0]?.y.value+' vis '+document.visibilityState"); await Task.Delay(500); }
        Check("typing, Tab, arrows, Enter", two.Title == "?x=ab&y=dc", two.Title + " win focus " + (GetFocus() == two.Window) + " active " + b.Window.IsActive);

        WK.Rect size; GetClientRect(two.Window, out size);
        double scale = PresentationSource.FromVisual(b.Window).CompositionTarget.TransformToDevice.M11;
        two.Load(Site + "mouse"); await Until(() => two.Title == "mouse"); await Task.Delay(500);
        two.Run("document.title='width '+innerWidth"); Check("page fits the window", await Until(() => two.Title == "width " + (int)(size.Right / scale), 5), two.Title + " for " + size.Right + " at " + scale);
        Click(two, 300, 150); Check("mouse lands where it points", await Until(() => two.Title == "300,150", 5), two.Title);

        int drawn = two.Repaints; b.Window.Left += 1;
        Check("a moved window draws its page again", await Until(() => two.Repaints > drawn, 5));
        b.Window.WindowState = WindowState.Maximized; await Task.Delay(300); b.Window.WindowState = WindowState.Normal; await Task.Delay(300);
        Check("what is not drawn yet has the toolbar's colour", ClearsToBar(b));

        two.Load(Site + "open"); await Until(() => two.Title == "opener"); await Task.Delay(500);
        Click(two, 200, 200);
        Check("popup opens as a tab", await Until(() => b.Count == 3 && b.Active.Title == "popup", 8), b.Count);
        Check("popup reaches its opener", await Until(() => two.Title == "talked to opener", 5), two.Title);
        if (b.Count == 3) { b.Active.Run("window.close()"); Check("window.close closes the tab", await Until(() => b.Count == 2, 5), b.Count); }

        two.Load(Site + "alert");
        Check("alert", await Answer(null, "localhost says"));
        Check("confirm", await Answer(null, "localhost says"));
        Check("prompt", await Dismiss(b, true) && await Until(() => two.Title == "confirm true kůň", 5), two.Title);
        two.Run("setTimeout(()=>document.title='got '+prompt('D'))");
        Check("prompt cancel", await Dismiss(b, false) && await Until(() => two.Title == "got null", 5), two.Title);

        var folder = Environment.GetEnvironmentVariable("OPENSAFARI_DOWNLOADS");
        two.Load(Site + "file");
        if (Settings.Get("site.downloads." + Here) == "") Check("a website's first download asks", await Answer(null, "Downloads") && Settings.Get("site.downloads." + Here) == "allow");
        var saved = "";
        Check("download saved safely", await Until(() => { var f = Directory.GetFiles(folder, "*.bin"); if (f.Length == 0) return false; saved = f[0]; return new FileInfo(saved).Length == 7; }, 8), saved);
        Console.WriteLine("     saved as " + Path.GetFileName(saved));

        var source = Path.Combine(folder, "nahrát.txt"); File.WriteAllText(source, "hello");
        two.Load(Site + "upload"); await Until(() => two.Title == "pick"); await Task.Delay(500);
        Click(two, 200, 100);
        bool picked = await Answer(source, "Choose a File");
        Check("file upload", await Until(() => two.Title == "sent nahrát.txt" && upload == "hello", 8), two.Title + " picked " + picked);

        two.Load(Site + "link"); await Until(() => two.Title == "link"); await Task.Delay(500);
        File.Delete(Path.Combine(folder, "saved by link.txt")); // left by the run before a restart
        Click(two, 200, 100);
        Check("download link", await Until(() => File.Exists(Path.Combine(folder, "saved by link.txt")), 8), two.Title);

        two.Load(Site + "auth2"); await SignIn(b, null, "");
        Check("sign-in: cancel", await Until(() => two.Title == "denied", 8), two.Title);
        two.Load(Site + "auth");
        var asked = await SignIn(b, "me", "wrong");
        Check("sign-in asks, says who and warns", asked != null && asked.Contains("localhost") && asked.Contains("Test /auth") && asked.Contains("not encrypted"), asked);
        asked = await SignIn(b, "me", "right");
        Check("sign-in: wrong, then right", asked != null && asked.Contains("not accepted") && await Until(() => two.Title == "signed in", 8), two.Title + " " + asked);
        two.Load(Site + "frame"); await Until(() => two.Title == "frame"); await Task.Delay(1500);
        Check("embedded content cannot ask for passwords", Application.Current.Windows.Cast<Window>().All(w => w.Owner == null));

        two.Load(Site + "ext");
        Check("userscript runs only on its site", await Until(() => two.Title == "script ran", 8), two.Title);
        Check("extension problems are shown", Extensions.Loaded.Count == 3 && Extensions.Loaded.Count(x => x.Detail.StartsWith("Not loaded")) == 1, string.Join("; ", Extensions.Loaded.Select(x => x.Title + ": " + x.Detail)));

        two.Load(Site + "find"); await Until(() => two.Title == "find"); await Task.Delay(300);
        b.Shortcut(Key.F, ModifierKeys.Control);
        var box = (TextBox)b.Window.FindName("FindText"); var count = (TextBlock)b.Window.FindName("FindCount");
        box.Text = "horse"; Check("find counts matches", await Until(() => count.Text == "3 matches", 5), count.Text);
        Check("find selects the first", await Read(two, "getSelection().toString()") == "Horse");
        b.Shortcut(Key.F3, ModifierKeys.None); await Task.Delay(300); Check("find next", await Read(two, "getSelection().toString()") == "horse");
        b.Shortcut(Key.F3, ModifierKeys.Shift); await Task.Delay(300); Check("find previous", await Read(two, "getSelection().toString()") == "Horse");
        box.Text = "zebra"; Check("find: no match", await Until(() => count.Text == "Not found", 5), count.Text);

        two.Load(Site + "article"); await Until(() => two.Title.StartsWith("Kůň")); await Task.Delay(500);
        b.ToggleReader(); Check("Reader opens", await Until(() => two.Shows == WebView.Content.Reader && !two.Loading, 8)); await Task.Delay(800);
        var shown = await Read(two, "[document.title,document.documentElement.dataset.ran,document.querySelectorAll('main p').length>5,document.body.innerText.includes('menu'),location.href].join('|')");
        Check("Reader shows only the article, runs no scripts", shown == "Kůň & <b>co||true|false|" + Site + "article", shown);
        Check("Reader keeps the address", two.Url == Site + "article", two.Url);
        two.Reload(); Check("reload leaves Reader", await Until(() => two.Shows == WebView.Content.Site && !two.Loading, 8), two.Shows);

        b.ToggleBookmark(); Check("bookmark saved", File.ReadAllText(Path.Combine(WebView.Profile, "bookmarks.txt")).StartsWith(Site + "article\t"));
        b.ToggleBookmark(); Check("bookmark removed", !Library.IsBookmarked(Site + "article"));

        if (!EdgeView.Installed)
        {
            Console.WriteLine("     no WebView2 Runtime here: nothing else about Edge tabs is checked");
            var empty = b.OpenStream(Site + "edge"); Check("a streaming tab without the runtime offers help", await Answer(false, null, "Streaming tab")); b.CloseTab(empty);
        }
        else {
        Settings.Set("site.engine." + Pages.Host(Site), "edge"); int all = b.Count; b.OpenLink(Site + "edge");
        Check("a website set to Edge opens there", await Until(() => b.Count == all + 1 && b.Current is EdgeView && b.Current.Title == "edge" && !b.Current.Loading, 20), b.Current.Title);
        Settings.Set("site.engine." + Pages.Host(Site), null); b.CloseTab(b.Current);

        int before = b.Count;
        var edge = b.OpenStream(Site + "edge");
        Check("Edge tab opens", await Until(() => edge.Title == "edge" && !edge.Loading, 20), edge.Title);
        if (edge.Core != null)
        {
            Check("Edge tab profile is in ours", Directory.Exists(Path.Combine(WebView.Profile, "edge")) && edge.Core.Environment.UserDataFolder.StartsWith(WebView.Profile, StringComparison.OrdinalIgnoreCase));
            await edge.Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"userGesture\":true,\"expression\":\"document.documentElement.requestFullscreen()\"}");
            WK.Rect whole = new WK.Rect(); var handle = new System.Windows.Interop.WindowInteropHelper(b.Window).Handle;
            Check("Edge fullscreen covers the screen", await Until(() => GetWindowRect(handle, out whole) && whole.Left <= 0 && whole.Top <= 0 && whole.Right >= GetSystemMetrics(0) && whole.Bottom >= GetSystemMetrics(1), 5), whole.Left + "," + whole.Top + "," + whole.Right + "," + whole.Bottom);
            await edge.Core.ExecuteScriptAsync("document.exitFullscreen()");
            Check("Edge fullscreen ends", await Until(() => b.Window.WindowStyle != WindowStyle.None && b.Window.WindowState == WindowState.Normal, 5));
            await edge.Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"userGesture\":true,\"expression\":\"window.open('/a')\"}");
            Check("Edge popup opens as a WebKit tab", await Until(() => b.Count == before + 2 && b.Active != null && b.Active.Title == "a", 8), b.Count);
            if (b.Count == before + 2) b.CloseTab(b.Current);
            b.Shortcut(Key.D9, ModifierKeys.Control); while (b.Current != edge) b.Shortcut(Key.Tab, ModifierKeys.Control);
            b.Go(Site + "b"); Check("leaving a streaming site returns to WebKit", await Until(() => b.Active != null && b.Active.Title.StartsWith("Příliš") && b.Count == before + 1, 8), b.Count);
            b.CloseTab(b.Current);
        }
        }
        while (b.Active != two) b.Shortcut(Key.Tab, ModifierKeys.Control);

        two.Load("https://expired.badssl.com/");
        Check("bad certificate refused", await Until(() => two.Title == "Failed to open page", 20), two.Title);
        Check("error keeps the address", two.Url.StartsWith("https://expired.badssl.com"), two.Url);
        Check("history has pages but not errors", Library.History.Any(x => x.Url == Site + "article") && !Library.History.Any(x => x.Url.Contains("badssl")));

        two.Load(Site + "scroll"); await Until(() => two.Title == "scroll" && !two.Loading); await Task.Delay(300);
        WK.Rect area; GetWindowRect(two.Window, out area);
        Action<int, int> turn = (times, by) => { for (int i = 0; i < times; i++) PostMessage(two.Window, 0x20A, (IntPtr)(by << 16), (IntPtr)((area.Top + area.Bottom) / 2 << 16 | (area.Left + area.Right) / 2 & 0xffff)); };
        turn(2, -120);
        await Task.Delay(1200);
        var scrolled = (await Read(two, "[Math.round(scrollY),steps,(document.elementFromPoint(9,9)||{}).id].join()") ?? "").Trim('"').Split(',');
        Check("mouse wheel scrolls in small steps", scrolled.Length == 3 && Math.Abs(double.Parse(scrolled[0], System.Globalization.CultureInfo.InvariantCulture) - SystemParameters.WheelScrollLines * 200 / 3) <= 2 /* a busy WebKit merges steps and rounds once less */ && int.Parse(scrolled[1]) >= 10, string.Join(",", scrolled));
        Check("sticky element is where it is drawn after scrolling", scrolled.Last() == "stuck", string.Join(",", scrolled));
        Func<Task<int>> top = async () => { int y; return int.TryParse((await Read(two, "''+Math.round(scrollY)") ?? "").Trim('"'), out y) ? y : -1; };
        int start = await top(), expected = SystemParameters.WheelScrollLines * 25 / 3;
        for (int i = 0; i < 30; i++) { turn(1, -1); await Task.Delay(10); } await Task.Delay(300); int down = await top() - start;
        for (int i = 0; i < 30; i++) { turn(1, 1); await Task.Delay(10); } await Task.Delay(300); int back = await top() - start;
        Check("slow touchpad scrolling is as far down as up", Math.Abs(down - expected) <= 3 && Math.Abs(back) <= 3, down + " " + back);
        Console.WriteLine("     smooth scrolling: " + Engine.Fix(false));

        two.Load(Site + "cookie"); await Until(() => two.Title.StartsWith("cookie") && two.Title.Contains("storage"));
        Console.WriteLine("     " + two.Title);
        if (Environment.GetEnvironmentVariable("OPENSAFARI_SECOND_RUN") != null) Check("cookie and storage survive restart", two.Title == "cookie seen storage seen", two.Title);

        b.Shortcut(Key.T, ModifierKeys.Control); Check("Ctrl+T", b.Count == 3);
        b.Shortcut(Key.D1, ModifierKeys.Control); Check("Ctrl+1", b.Active == one);
        b.Shortcut(Key.Tab, ModifierKeys.Control); Check("Ctrl+Tab", b.Active != one);
        b.Shortcut(Key.W, ModifierKeys.Control); Check("Ctrl+W", b.Count == 2);
    }

    static WebView New(Browser b, string page) { return b.NewTab(Site + page); }
    static async Task Reload(WebView v, string title) { v.Run("document.title='old'"); await Until(() => v.Title == "old", 5); v.Reload(); await Until(() => v.Title == title && !v.Loading, 8); await Task.Delay(200); }

    static async Task RunSettings(Browser b)
    {
        bool second = Environment.GetEnvironmentVariable("OPENSAFARI_SECOND_RUN") != null;
        if (second) Check("settings survive restart", Settings.Get("home") == "https://example.org/kůň=1", Settings.Get("home"));
        Settings.Set("home", "https://example.org/kůň=1");
        Check("setting back to the default is not stored", !File.ReadAllText(Path.Combine(WebView.Profile, "settings.txt")).Contains("search="));

        File.AppendAllText(Path.Combine(WebView.Profile, "settings.txt"), "address.full=1\r\n"); File.SetLastWriteTimeUtc(Path.Combine(WebView.Profile, "settings.txt"), DateTime.UtcNow.AddSeconds(2)); Settings.Set("tab.links", "1");
        Check("settings of another window are kept", Settings.On("address.full") && Settings.On("tab.links") && Settings.Get("home") == "https://example.org/kůň=1"); Settings.Set("address.full", null); Settings.Set("tab.links", null);

        Settings.Set("search", "duckduckgo"); Check("search engine", Pages.Resolve("a b") == "https://duckduckgo.com/?q=a%20b"); Settings.Set("search", null);
        Check("local addresses", Pages.IsLocal("http://localhost/") && Pages.IsLocal("http://192.168.1.1/") && Pages.IsLocal("http://nas/") && Pages.IsLocal("http://172.20.0.1/") && Pages.IsLocal("http://[fd00::1]/") && !Pages.IsLocal("http://93.184.216.34/") && !Pages.IsLocal("http://172.32.0.1/") && !Pages.IsLocal("http://[2001:db8::1]/") && !Pages.IsLocal("http://example.com/") && !Pages.IsLocal("http://localhost.example.com/"));

        var v = New(b, "small"); await Until(() => v.Title == "small" && !v.Loading);
        var size = "document.getElementById('s').offsetHeight+''";
        int before = int.Parse(await Read(v, size)); Settings.Set("font", "24"); await Task.Delay(300);
        int after = int.Parse(await Read(v, size)); Settings.Set("font", null);
        Check("smallest font size", before < 14 && after >= 24, before + " -> " + after);

        Settings.Set("javascript", "0"); v.Load(Site + "js"); await Until(() => v.Title == "off" && !v.Loading, 5); await Task.Delay(300);
        Check("JavaScript off, own scripts still work", v.Title == "off" && await Read(v, "'yes'") == "yes", v.Title);
        Settings.Set("javascript", null); v.Reload(); Check("JavaScript on again", await Until(() => v.Title == "on", 5), v.Title);

        var css = Path.Combine(WebView.Profile, "my.css"); File.WriteAllText(css, "#s{color:rgb(1, 2, 3)!important}");
        Settings.Set("css", css); v.Load(Site + "small"); await Until(() => v.Title == "small" && !v.Loading, 5);
        Check("own style sheet", await Read(v, "getComputedStyle(document.getElementById('s')).color") == "rgb(1, 2, 3)"); Settings.Set("css", null);

        Settings.Set("http.warn", "1"); v.Load(Site + "a"); bool local = await Until(() => v.Title == "a", 5);
        v.Load("http://example.com/"); bool warned = await Until(() => v.Title == "Not secure", 5); v.Load(Site + "b"); await Until(() => v.Shows == WebView.Content.Site && v.Title.StartsWith("Příliš") && !v.Loading, 5);
        v.Run("location='anyway:http://example.com/'"); await Task.Delay(500); bool stayed = v.Url == Site + "b";
        v.Load("http://example.com/"); Check("warns about HTTP, but not on this computer", local && warned && stayed && await Until(() => v.Title == "Not secure", 5), v.Title);
        v.Run("document.querySelector('a').click()"); Check("continue anyway", await Until(() => v.Title != "Not secure" && v.Title != "" && !v.Loading, 15), v.Title);
        Settings.Set("http.warn", null);

        // cookies: first the other website by itself, so that it has one, then embedded
        v.Load(Site.Replace("localhost", "127.0.0.1") + "embedded"); await Until(() => v.Title == "embedded" && !v.Loading, 5); await Task.Delay(300);
        v.Load(Site + "thirdparty"); Check("embedded websites get no cookies", await Until(() => v.Title == "third none", 5), v.Title);
        Settings.Set("tracking", "0"); await Task.Delay(300); v.Load(Site + "a"); await Until(() => v.Title == "a", 5);
        v.Load(Site + "thirdparty"); Check("cross-site tracking can be allowed", await Until(() => v.Title == "third sent", 5), v.Title); Settings.Set("tracking", null);
        v.Load(Site + "cookie"); await Until(() => v.Title.StartsWith("cookie"), 5);
        Settings.Set("cookies.block", "1"); await Task.Delay(300); v.Load(Site + "cookie"); bool blocked = await Until(() => v.Title.StartsWith("cookie new"), 5);
        Settings.Set("cookies.block", null); await Task.Delay(300); v.Load(Site + "a"); await Until(() => v.Title == "a", 5);
        v.Load(Site + "cookie"); Check("all cookies can be blocked, and come back after", blocked && await Until(() => v.Title.StartsWith("cookie seen"), 5), blocked + " " + v.Title);

        v.Load(Site + "autopopup"); await Until(() => v.Title == "autopopup" && !v.Loading, 5); await Task.Delay(500); int count = b.Count;
        Check("a pop-up nobody clicked for is blocked and shown", b.Active == v && v.Blocked == Site + "popup" && ((Button)b.Window.FindName("Blocked")).IsVisible, v.Blocked);
        Settings.Set("site.popups." + Here, "allow"); v.Reload();
        Check("pop-ups can be allowed", await Until(() => b.Count == count + 1 && b.Active != v, 5), b.Count); if (b.Active != v) b.CloseTab(b.Current); Settings.Set("site.popups." + Here, null);

        v.Load(Site + "emptypopup"); await Until(() => v.Title == "emptypopup" && !v.Loading, 5); await Task.Delay(500);
        Check("so is one without an address", v.Blocked != null && b.Active == v && ((Button)b.Window.FindName("Blocked")).IsVisible, v.Blocked);

        v.Load(Site + "sound"); Check("sound does not start by itself", await Until(() => v.Title == "NotAllowedError", 5), v.Title);
        Settings.Set("site.autoplay." + Here, "1"); v.Load(Site + "a"); await Until(() => v.Title == "a", 5); v.Load(Site + "sound");
        Check("auto-play can be allowed", await Until(() => v.Title != "sound" && v.Title != "a", 5) && v.Title != "NotAllowedError", v.Title); Settings.Set("site.autoplay." + Here, null);

        v.Load(Site + "go"); await Until(() => v.Title == "go" && !v.Loading, 5); await Task.Delay(400); count = b.Count;
        Click(v, 200, 200, 0, 8); bool ctrl = await Until(() => b.Count == count + 1, 5); await Task.Delay(300); ctrl &= b.Active == v && v.Title == "go";
        Click(v, 200, 200, 6); bool middle = await Until(() => b.Count == count + 2, 5) && b.Active == v;
        Check("Ctrl-click and middle click open a tab behind", ctrl && middle, ctrl + " " + middle);
        b.Shortcut(Key.F, ModifierKeys.Control); b.OpenLink(Site + "a", false); await Task.Delay(500); int open = b.Count;
        var cells = ((Panel)b.Window.FindName("Tabs")).Children.Cast<Grid>().ToList(); var click = new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent);
        cells[cells.FindIndex(g => g.Children.OfType<RadioButton>().First().IsChecked == true) + 1].Children.OfType<Button>().First().RaiseEvent(click);
        Check("a tab that closes behind leaves the find bar open", ((UIElement)b.Window.FindName("FindBar")).IsVisible && b.Active == v && b.Count == open - 1); ((Button)b.Window.FindName("FindDone")).RaiseEvent(new RoutedEventArgs(click.RoutedEvent));
        Settings.Set("tab.front", "1"); Click(v, 200, 200, 6); Check("or in front", await Until(() => b.Count == count + 3 && b.Active != v && b.Active.Title == "a", 5), b.Count); Settings.Set("tab.front", null);
        while (b.Active != v) { if (b.Count <= count) { b.Shortcut(Key.Tab, ModifierKeys.Control); continue; } b.CloseTab(b.Current); }
        b.Shortcut(Key.D9, ModifierKeys.Control); while (b.Count > count && b.Active != v) b.CloseTab(b.Current);

        v.Load(Site + "small"); await Until(() => v.Title == "small" && !v.Loading, 5); int wide = int.Parse(await Read(v, "innerWidth+''"));
        b.Shortcut(Key.OemPlus, ModifierKeys.Control); await Task.Delay(300); int zoomed = int.Parse(await Read(v, "innerWidth+''"));
        v.Load(Site.Replace("localhost", "127.0.0.1") + "small"); await Until(() => v.Url.Contains("127") && !v.Loading, 5); await Task.Delay(300); int other = int.Parse(await Read(v, "innerWidth+''"));
        v.Load(Site + "small"); await Until(() => v.Url.Contains("localhost") && !v.Loading, 5); await Task.Delay(300); int again = int.Parse(await Read(v, "innerWidth+''"));
        b.Shortcut(Key.D0, ModifierKeys.Control); await Task.Delay(300); int back = int.Parse(await Read(v, "innerWidth+''"));
        Check("zoom is remembered per website", zoomed < wide && other == wide && again == zoomed && back == wide && Settings.Sites("zoom").Count == 0, string.Join(",", wide, zoomed, other, again, back));

        Settings.Set("site.reader." + Here, "1"); v.Load(Site + "article");
        bool read = await Until(() => v.Shows == WebView.Content.Reader && !v.Loading, 8); await Task.Delay(300);
        b.ToggleReader(); await Until(() => v.Shows == WebView.Content.Site && !v.Loading, 8); await Task.Delay(1500);
        Check("Reader opens by itself, but not after the user left it", read && v.Shows == WebView.Content.Site, read + " " + v.Shows); Settings.Set("site.reader." + Here, null);

        await RunMotion(b, v);

        Settings.Set("open", "last"); b.SaveSession(); var tabs = File.ReadAllLines(Path.Combine(WebView.Profile, "session.txt"));
        File.WriteAllLines(Path.Combine(WebView.Profile, "session.txt"), new[] { Site + "a?last\t" + DateTime.UtcNow.AddDays(-3).Ticks, Site + "b\t" + DateTime.UtcNow.Ticks, Site + "form\t" + DateTime.UtcNow.AddDays(-20).Ticks });
        Settings.Set("tab.close", "7"); count = b.Count; int asked = seen; b.Restore(); var recent = b.Active;
        Check("tabs of the last session, without old ones", tabs.Any(x => x.StartsWith(v.Url)) && b.Count == count + 2 && await Until(() => b.Active.Title.StartsWith("Příliš"), 5), b.Count - count + " " + b.Active.Title);
        await Task.Delay(300); bool waits = seen == asked; int visits = Library.History.Count;
        for (int i = 0; i < b.Count && (b.Active == recent || b.Active.Url != Site + "a?last"); i++) b.Shortcut(Key.Tab, ModifierKeys.Control);
        var older = b.Active; Check("a tab from last time loads when it is looked at", waits && await Until(() => seen == asked + 1 && older.Title == "a", 5), waits + " " + (seen - asked) + " " + older.Url);
        b.CloseTab(older); b.CloseTab(recent);
        Settings.Set("tab.close", null); Settings.Set("open", null); b.SaveSession(); Check("no list of tabs is kept when not wanted", !File.Exists(Path.Combine(WebView.Profile, "session.txt")));

        Library.History.Insert(0, new Entry { Url = "https://old.example/", Title = "old", Detail = "", Day = DateTime.Today.AddDays(-40) }); int kept = Library.History.Count;
        bool asks = Library.Older(30) == 1 && Library.Older(0) == 0; Settings.Set("history", "30");
        Check("old history is removed, the rest stays", asks && Library.History.Count == kept - 1 && File.ReadLines(Path.Combine(WebView.Profile, "history.txt")).All(x => x.EndsWith("\t" + DateTime.Today.ToString("yyyy-MM-dd"))), Library.History.Count + " of " + kept); Settings.Set("history", null);

        Settings.Set("extension.here.user.js", "0"); v.Load(Site + "ext"); Check("a userscript can be switched off", await Until(() => v.Title == "script none", 5), v.Title);
        Settings.Set("extension.here.user.js", "1"); v.Load(Site + "a"); await Until(() => v.Title == "a", 5); v.Load(Site + "ext"); Check("and on again", await Until(() => v.Title == "script ran", 5), v.Title);

        Check("feature flags", WebView.Features().Count > 50, WebView.Features().Count);
        foreach (var section in new[] { "Reader", "Pop-up Windows", "Page Animations", "Engine" }) SettingsWindow.Show(b, "Websites", section); // throws if one is missing
        foreach (var pane in new[] { "General", "Tabs", "Search", "Security", "Privacy", "Websites", "Animations", "Extensions", "Advanced", "Feature Flags", "About" })
        {
            var window = SettingsWindow.Show(b, pane); window.UpdateLayout();
            if (((StackPanel)((ScrollViewer)((DockPanel)window.Content).Children[1]).Content).ActualHeight < 60) Check("settings page " + pane, false);
            if (pane == "About") { Check("Settings window opens", window.IsVisible); window.Close(); }
        }
        await b.RemoveData(); v.Load(Site + "cookie"); Check("website data can be removed", await Until(() => v.Title == "cookie new storage new", 8), v.Title);
        b.CloseTab(v);
    }

    static async Task RunMotion(Browser b, WebView v)
    {
        const string Where = "getComputedStyle(document.getElementById('e')).transform";
        v.Load(Site + "motion"); await Until(() => v.Title == "motion" && !v.Loading, 5); await Task.Delay(300);
        string one = await Read(v, Where); await Task.Delay(200); string two = await Read(v, Where);
        v.Pause(true); await Task.Delay(400);
        string three = await Read(v, Where); await Task.Delay(300); string four = await Read(v, Where);
        var state = await Read(v, "[document.getAnimations().every(a=>a.playState=='paused'),document.getElementById('v').animationsPaused(),document.querySelectorAll('canvas').length,frames[0].document.getAnimations()[0].playState].join()");
        v.Run("document.body.insertAdjacentHTML('beforeend','<p id=late class=f>x')"); await Task.Delay(300); var late = await Read(v, "getComputedStyle(document.getElementById('late')).opacity");
        Check("Pause All Animations", one != two && three == four && state == "true,true,1,paused" && late == "1" && v.Paused, string.Join(" ", one != two, three == four, state, late));
        v.Pause(false); await Task.Delay(300); one = await Read(v, Where); await Task.Delay(200); two = await Read(v, Where);
        state = await Read(v, "[document.getElementById('v').animationsPaused(),document.querySelectorAll('canvas').length,frames[0].document.getAnimations()[0].playState].join()");
        Check("Play All Animations", one != two && state == "false,0,running", (one != two) + " " + state);

        Settings.Set("images", "0"); await Reload(v, "motion"); await Task.Delay(300);
        state = await Read(v, "[document.getElementById('v').animationsPaused(),document.querySelectorAll('canvas').length].join()"); one = await Read(v, Where); await Task.Delay(200); two = await Read(v, Where);
        Check("animated images can be stopped alone", state == "true,1" && one != two, state + " " + (one != two)); Settings.Set("images", null);

        const string Asks = "matchMedia('(prefers-reduced-motion: reduce)').matches+' '+document.getAnimations().filter(a=>a.playState=='running'&&a.effect.getComputedTiming().duration>1).length";
        Settings.Set("motion", "off"); await Reload(v, "motion"); string off = await Read(v, Asks);
        Settings.Set("motion", "on"); await Reload(v, "motion"); string on = await Read(v, Asks);
        Settings.Set("site.motion." + Here, "play"); await Reload(v, "motion"); string free = await Read(v, Asks);
        Settings.Set("site.motion." + Here, null); Settings.Set("motion", null);
        Check("reduced motion, with exceptions", off.StartsWith("false") && !off.EndsWith(" 0") && on == "true 0" && free == off, off + " / " + on + " / " + free);
    }

    static async Task RunDrawing(Browser b)
    {
        var v = New(b, "draw"); await Until(() => v.Title == "draw" && !v.Loading, 5);
        Func<Task<int>> frames = async () => { int from = int.Parse(await Read(v, "n+''")); await Task.Delay(500); return int.Parse(await Read(v, "n+''")) - from; };
        Check("the system's own font", await Read(v, "(()=>{const w=f=>{const s=document.body.appendChild(document.createElement('span'));s.textContent='Hamburg Hamburg';s.style.cssText='position:absolute;white-space:nowrap;font:700 40px '+f;return s.offsetWidth};return [w('system-ui'),w('-apple-system')].every(x=>x==w('\"Segoe UI\"'))+''})()") == "true");
        if (Engine.KeepsDrawing)
        {
            var after = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 6; i++) { b.Shortcut(Key.Tab, ModifierKeys.Control); await Task.Delay(150 + 40 * i); while (b.Active != v) b.Shortcut(Key.Tab, ModifierKeys.Control); after.Add(await frames()); }
            Check("a page goes on drawing after a change of tabs", after.All(x => x > 5), string.Join(" ", after));
            b.Window.WindowState = WindowState.Minimized; await Task.Delay(400); int away = await frames(); var hidden = await Read(v, "document.hidden+''");
            b.Window.WindowState = WindowState.Normal; await Task.Delay(300); int again = await frames();
            Check("a minimized window rests", away < 3 && hidden == "true" && again > 5, away + " " + hidden + " " + again);
        }
        if (Engine.PlaysVideo) { v.Load(Site + "film"); Check("streaming film in WebKit", await Until(() => v.Title.StartsWith("film "), 30) && v.Title == "film true true 320 true true true", v.Title); }
        b.CloseTab(v);
    }

    static async Task RunDownloads(Browser b)
    {
        var folder = Environment.GetEnvironmentVariable("OPENSAFARI_DOWNLOADS");
        Func<string, string> at = name => Path.Combine(folder, name);
        Func<string, Download> row = name => Downloads.List.FirstOrDefault(d => d.Name == name);
        var cut = row("cut.bin");
        Check("a download cut off by closing is stopped", cut != null && cut.State == Download.Is.Stopped && cut.CanRestart && !File.Exists(at("cut.bin.download")), cut == null ? "missing" : cut.State.ToString());
        Downloads.Clear(); Check("clear", Downloads.List.Count == 0);
        foreach (var old in Directory.GetFiles(folder, "slow*").Concat(Directory.GetFiles(folder, "page*"))) File.Delete(old);
        var start = b.NewTab(null, "start"); await Until(() => start.Shows == WebView.Content.Start && !start.Loading, 5);
        Settings.Set("site.downloads." + Here, "deny"); start.Load(Site + "attach"); await Task.Delay(800); Check("a refused download leaves the start page", start.Shows == WebView.Content.Start && !File.Exists(at("page.html")), start.Shows);
        Settings.Set("site.downloads." + Here, null); start.Load(Site + "many"); bool asked = await Answer(null, "Downloads");
        Check("one question for three files", asked && await Until(() => Downloads.List.Count(d => d.Finished) == 3, 8) && FindWindow("#32770", "Downloads") == IntPtr.Zero && Settings.Site("downloads", Here) == "allow", asked + " " + Downloads.List.Count);
        var there = Here.Replace("localhost", "127.0.0.1"); Settings.Set("site.downloads." + there, null);
        start.Load("http://" + there + "/many"); asked = await Answer(false, null, "Downloads"); await Task.Delay(800);
        Check("Cancel counts for all of them", asked && Downloads.List.Count == 3 && FindWindow("#32770", "Downloads") == IntPtr.Zero && Settings.Site("downloads", there) == "ask", asked + " " + Downloads.List.Count);
        await Task.Delay(1500); start.Load(Site + "foreign"); asked = await Answer(null, "Downloads");
        Check("an embedded page needs its own permission", asked && await Until(() => Downloads.List.Count(d => d.Finished) == 4, 5) && Settings.Site("downloads", there) == "allow" && start.Shows == WebView.Content.Site, asked + " " + Downloads.List.Count); Settings.Set("site.downloads." + there, null);
        start.Load(Site + "opaque"); asked = await Answer(null, "Downloads");
        Check("a page without an origin does not borrow a permission", asked && await Until(() => Downloads.List.Count(d => d.Finished) == 5, 5) && !Settings.Sites("downloads").ContainsKey(""), asked + " " + Downloads.List.Count);
        string odd = Path.GetFileName(Downloads.Reserve("\uFFFD")), cutName = Path.GetFileName(Downloads.Reserve(new string('a', 59) + "\U0001F600" + new string('b', 80)));
        Check("names with broken characters", odd.StartsWith("download") && cutName.StartsWith("aaa") && cutName.All(c => c < 128), odd + " " + cutName);
        b.CloseTab(start); Downloads.Clear(); foreach (var old in Directory.GetFiles(folder, "page*").Concat(Directory.GetFiles(folder, "mine*"))) File.Delete(old);
        Settings.Set("site.downloads." + Here, "allow");

        var v = New(b, "a"); await Until(() => v.Title == "a"); int count = b.Count;
        v.Load(Site + "attach"); Check("an attached page is saved, not shown", await Until(() => File.Exists(at("page.html")) && row("page.html").Finished, 8) && v.Title == "a", v.Title);
        Check("downloads are marked as from the internet", GetFileAttributes(at("page.html") + ":Zone.Identifier") != -1);
        v.Load(Site + "broken"); await Until(() => v.Title == "broken" && !v.Loading, 5); await Task.Delay(400); Click(v, 200, 200);
        Check("an error page is not saved as a file", await Until(() => Downloads.List[0].State == Download.Is.Failed, 5) && Downloads.List[0].Status.Contains("404") && !File.Exists(at("gone")), Downloads.List[0].Status);

        v.Load(Site + "oddname"); await Until(() => v.Title == "oddname" && !v.Loading, 5); await Task.Delay(400); int rows = Downloads.List.Count; Click(v, 200, 200);
        Check("a failed download with an odd name", await Until(() => Downloads.List.Count == rows + 1 && Downloads.List[0].State == Download.Is.Failed, 5) && Downloads.List[0].Name.Length > 0, Downloads.List.Count);

        v.Load(Site + "slow?n=mine.bin"); await Until(() => row("mine.bin") != null, 5); File.WriteAllText(at("mine.bin"), "other"); var mine = row("mine.bin");
        Check("a file that appears meanwhile is not replaced", mine != null && await Until(() => mine.Finished, 8) && mine.Name == "mine 2.bin" && new FileInfo(mine.Target).Length == 300000 && File.ReadAllText(at("mine.bin")) == "other", mine == null ? "missing" : mine.Name + " " + mine.Status);
        Directory.CreateDirectory(at("other place")); File.WriteAllText(at("moving.download"), "new"); File.WriteAllText(at("other place\\moved.txt"), "old");
        var moved = new Download { Url = Site, Partial = at("moving.download"), Target = at("other place\\moved.txt"), Replace = true }; Downloads.Start(moved); Downloads.Complete(moved);
        Check("a file goes to another folder and replaces the old one there", await Until(() => moved.Finished, 5) && File.ReadAllText(moved.Target) == "new" && Directory.GetFiles(at("other place")).Length == 1 && !File.Exists(at("moving.download")) && GetFileAttributes(moved.Target + ":Zone.Identifier") != -1, moved.Status);

        v.Load(Site + "slow"); await Until(() => row("slow.bin") != null, 5); v.Load(Site + "slow"); await Until(() => row("slow 2.bin") != null, 5); await Task.Delay(1200);
        var first = row("slow.bin"); var next = row("slow 2.bin");
        Check("two files of one name, with progress", first != null && next != null && first.Running && first.Part > 0.1 && first.Part < 1 && first.Status.Contains(" of 300 KB (") && ((Grid)b.Window.FindName("DownloadCell")).IsVisible, first == null ? "missing" : first.Status);
        next.Stop(); Check("stop leaves nothing behind", await Until(() => next.State == Download.Is.Stopped && !File.Exists(at("slow 2.bin.download")) && !File.Exists(at("slow 2.bin")), 5), next.State);
        b.CloseTab(v); Check("a download outlives its tab", await Until(() => first.Finished, 8) && new FileInfo(at("slow.bin")).Length == 300000, first.State + " " + first.Error);

        b.FocusPage(); await Task.Delay(100); b.ShowDownloads(); var list = (ListBox)b.Window.FindName("DownloadList"); await Task.Delay(300);
        var popup = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(list)).Handle; var keys = GetFocus();
        Check("the downloads list gets the keys", (keys == popup || keys == new System.Windows.Interop.WindowInteropHelper(b.Window).Handle) && list.IsKeyboardFocusWithin, b.Active != null && keys == b.Active.Window ? "page" : keys.ToString());
        b.ShowDownloads(); await Task.Delay(300); Check("and the page has them again after", b.Active != null && (GetFocus() == b.Active.Window || !b.Window.IsActive), GetFocus() + " " + b.Window.IsActive); b.ShowDownloads(); await Task.Delay(300);
        Check("downloads list opens", ((System.Windows.Controls.Primitives.Popup)b.Window.FindName("Downloads")).IsOpen && list.Items.Count == Downloads.List.Count);
        var again = ((Button)Part(list.ItemContainerGenerator.ContainerFromItem(next), x => x is Button && (string)((Button)x).Tag == "again"));
        again.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check("reload downloads it again", await Until(() => row("slow 2.bin") != null && row("slow 2.bin").Finished, 10), row("slow 2.bin") == null ? "missing" : row("slow 2.bin").Status); b.ShowDownloads();

        Settings.Set("download.ask", "1"); v = New(b, "a"); await Until(() => v.Title == "a"); v.Load(Site + "slow");
        Check("ask for each download", await Answer(null, "Save the Download As") && await Until(() => row("slow 3.bin") != null && row("slow 3.bin").Finished && File.Exists(at("slow 3.bin")), 8), row("slow 3.bin") == null ? "missing" : row("slow 3.bin").Status);
        Settings.Set("download.ask", null); Settings.Set("download.clear", "done"); v.Load(Site + "attach");
        Check("list items can go after success", await Until(() => File.Exists(at("page 2.html")), 5) && row("page 2.html") == null); Settings.Set("download.clear", null);
        Settings.Set("site.downloads." + Here, "deny"); v.Load(Site + "attach"); await Task.Delay(800);
        Check("downloads can be denied", !File.Exists(at("page 3.html")) && v.Title == "a"); Settings.Set("site.downloads." + Here, "allow");

        if (!EdgeView.Installed) { b.CloseTab(v); return; }
        var edge = b.OpenStream(Site + "edge"); await Until(() => edge.Title == "edge" && !edge.Loading, 20);
        edge.Core.Navigate(Site + "slow"); await Until(() => row("slow 4.bin") != null, 8); var four = row("slow 4.bin");
        Check("Edge tab uses the same list", four != null && await Until(() => four.Part > 0 || !four.Running, 5) && four.Running, four == null ? "missing" : four.Status);
        b.CloseTab(edge); Check("and its download outlives it", await Until(() => four.Finished, 10) && new FileInfo(at("slow 4.bin")).Length == 300000 && GetFileAttributes(at("slow 4.bin") + ":Zone.Identifier") != -1, four.State + " " + four.Status);

        edge = b.OpenStream(Site + "edge"); await Until(() => edge.Title == "edge" && !edge.Loading, 20); int tabs = b.Count;
        edge.Core.Navigate(Site + "slow?n=mine%203.bin"); await Until(() => row("mine 3.bin") != null, 8); var lost = row("mine 3.bin");
        b.Fullscreen(true); bool full = !((UIElement)b.Window.FindName("Toolbar")).IsVisible;
        System.Diagnostics.Process.GetProcessById((int)edge.Core.BrowserProcessId).Kill();
        bool noticed = await Until(() => edge.Core == null, 8); edge.Zoom(1.1); edge.TakeFocus(); b.CloseTab(b.OpenTab(IntPtr.Zero));
        Check("the browser survives the end of the Edge engine", noticed && full && ((UIElement)b.Window.FindName("Toolbar")).IsVisible && edge.Url == Site + "edge" && b.Count == tabs && lost != null && lost.State == Download.Is.Failed && lost.Resume == null, noticed + " " + edge.Url + " " + (lost == null ? "missing" : lost.Status)); Check("and after fullscreen too", ClearsToBar(b));
        edge.Reload(); var fresh = b.Current as EdgeView; Check("and its tab can be loaded again", fresh != null && fresh != edge && b.Count == tabs && await Until(() => fresh.Title == "edge", 20), b.Count + " " + b.Current.Title);
        b.CloseTab(b.Current); b.CloseTab(v);
    }

    static DependencyObject Part(DependencyObject root, Func<DependencyObject, bool> wanted)
    {
        if (root == null || wanted(root)) return root;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) { var hit = Part(System.Windows.Media.VisualTreeHelper.GetChild(root, i), wanted); if (hit != null) return hit; }
        return null;
    }
}
