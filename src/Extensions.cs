// Loads the userscripts (*.user.js) that the user puts in profile\extensions.
// WebKit for Windows is built without WebExtensions and content blockers, so extensions from the App Store or Chrome store cannot run.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;

static class Extensions
{
    public static readonly string Folder = Path.Combine(WebView.Profile, "extensions");
    public static readonly List<Entry> Loaded = new List<Entry>();

    public static bool Enabled(Entry e) { return e.Works && Settings.Get("extension." + e.File) != "0"; }

    // Reads the folder and hands the scripts that are switched on to WebKit, for pages opened from now on.
    public static void Load(IntPtr controller)
    {
        Loaded.Clear();
        Directory.CreateDirectory(Folder);
        foreach (var file in Directory.GetFiles(Folder, "*.user.js"))
        {
            var entry = new Entry { Title = Path.GetFileName(file), File = Path.GetFileName(file) };
            Loaded.Add(entry);
            try
            {
                var script = new UserScript(File.ReadAllText(file));
                if (script.Name != "") entry.Title = script.Name;
                entry.Works = script.Problem == null;
                entry.Detail = script.Problem ?? (Enabled(entry) ? "Userscript, on" : "Userscript, off");
                if (!Enabled(entry)) continue;
                Add(controller, script.Wrapped, script.AtStart, script.MainFrameOnly);
            }
            catch (IOException e) { entry.Detail = "Not loaded: " + e.Message; }
        }
    }

    public static void Add(IntPtr controller, string source, bool atStart, bool mainFrameOnly)
    {
        WK.With(source, text =>
        {
            var s = WK.WKUserScriptCreateWithSource(text, atStart ? 0 : 1, mainFrameOnly);
            WK.WKUserContentControllerAddUserScript(controller, s);
            WK.WKRelease(s);
        });
    }
}

sealed class UserScript
{
    public readonly string Name, Problem, Wrapped;
    public readonly bool AtStart, MainFrameOnly;

    static readonly string[] Supported = { "none", "unsafeWindow", "GM_addStyle", "GM.addStyle", "GM_getValue", "GM_setValue", "GM_deleteValue", "GM_info", "GM_log", "window.close", "window.focus" };
    // Values are kept per site in the page's own storage, so sites can read them.
    const string Helpers = @"var unsafeWindow=window,GM_info={script:{name:N}},GM_log=console.log.bind(console),
GM_addStyle=function(c){var e=document.createElement('style');e.textContent=c;(document.head||document.documentElement).appendChild(e);return e},
GM_setValue=function(k,v){localStorage.setItem('gm:'+N+':'+k,JSON.stringify(v))},GM_deleteValue=function(k){localStorage.removeItem('gm:'+N+':'+k)},
GM_getValue=function(k,d){var v=localStorage.getItem('gm:'+N+':'+k);return v===null?d:JSON.parse(v)},GM={addStyle:GM_addStyle,info:GM_info};
";

    public UserScript(string source)
    {
        var header = Regex.Match(source, @"//\s*==UserScript==(.*?)//\s*==/UserScript==", RegexOptions.Singleline).Groups[1].Value;
        var fields = Regex.Matches(header, @"^\s*//\s*@([\w:-]+)[ \t]*(.*?)\s*$", RegexOptions.Multiline).Cast<Match>().ToLookup(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Name = fields["name"].FirstOrDefault() ?? "";
        AtStart = fields["run-at"].FirstOrDefault() == "document-start";
        MainFrameOnly = fields.Contains("noframes");
        var missing = fields["grant"].Where(g => !Supported.Contains(g)).Concat(fields["require"].Select(x => "@require")).Distinct().ToArray();
        var on = fields["match"].Select(Match).Concat(fields["include"].Select(Glob)).ToArray();
        var off = fields["exclude-match"].Select(Match).Concat(fields["exclude"].Select(Glob)).ToArray();
        Problem = missing.Length > 0 ? "Not loaded: needs " + string.Join(", ", missing)
                : on.Length == 0 || on.Concat(off).Contains(null) ? "Not loaded: it does not say which sites it is for" : null;
        if (Problem != null) return;
        Wrapped = "(function(){var N=" + Js(Name) + ",U=location.href.split('#')[0],T=function(l){return l.some(function(r){return new RegExp(r,'i').test(U)})};"
            + "if(!T([" + string.Join(",", on.Select(Js)) + "])||T([" + string.Join(",", off.Select(Js)) + "]))return;" + Helpers + source + "\n})();";
    }

    static string Js(string s) { return HttpUtility.JavaScriptStringEncode(s, true); }
    static string Stars(string s) { return Regex.Escape(s).Replace("\\*", ".*"); }

    // https://developer.chrome.com/docs/extensions/develop/concepts/match-patterns
    public static string Match(string pattern)
    {
        if (pattern == "<all_urls>") return "^https?://";
        var m = Regex.Match(pattern, @"^(\*|https?)://(\*|(?:\*\.)?[^/*]+)(/.*)$");
        if (!m.Success) return null;
        var host = m.Groups[2].Value;
        return "^" + (m.Groups[1].Value == "*" ? "https?" : m.Groups[1].Value) + "://"
            + (host == "*" ? "[^/]+" : host.StartsWith("*.") ? "([^/]+\\.)?" + Regex.Escape(host.Substring(2)) : Regex.Escape(host))
            + (host.Contains(":") ? "" : "(:\\d+)?") + Stars(m.Groups[3].Value) + "$";
    }

    static string Glob(string pattern)
    {
        bool regex = pattern.Length > 2 && pattern.StartsWith("/") && pattern.EndsWith("/");
        return regex ? pattern.Substring(1, pattern.Length - 2) : "^" + Stars(pattern) + "$";
    }
}
