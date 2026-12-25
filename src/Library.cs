// Bookmarks and history: one "address<tab>title" line each, in the profile folder. History lines end with the day.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// A row in the sidebar.
sealed class Entry
{
    public string Title { get; set; }
    public string Detail { get; set; }
    public string Url { get; set; }
    public DateTime Day;
    public string File; // of a userscript
    public bool Works;
}

static class Library
{
    const int Kept = 2000;
    static readonly string bookmarkFile = Path.Combine(WebView.Profile, "bookmarks.txt"), historyFile = Path.Combine(WebView.Profile, "history.txt");
    public static readonly List<Entry> Bookmarks = Read(bookmarkFile, DateTime.MinValue), History = Read(historyFile, DateTime.Today); // history from before days were kept counts from today

    static List<Entry> Read(string file, DateTime unknown)
    {
        if (!File.Exists(file)) return new List<Entry>();
        return File.ReadAllLines(file).Select(line => line.Split('\t')).Where(x => x.Length == 2 || x.Length == 3).Select(x =>
        {
            DateTime day;
            return New(x[0], x[1], x.Length == 3 && DateTime.TryParseExact(x[2], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) ? day : unknown);
        }).ToList();
    }

    static Entry New(string url, string title, DateTime day) { return new Entry { Url = url, Title = title == "" ? url : title, Detail = Pages.Host(url), Day = day }; }
    static string Line(Entry e) { return Clean(e.Url) + "\t" + Clean(e.Title) + (e.Day == DateTime.MinValue ? "" : "\t" + e.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); }
    static string Clean(string s) { return Regex.Replace(s, @"[\t\r\n]+", " "); }

    // Written beside the old file first, so a crash cannot leave half a list.
    // shortcut: two windows open at once each write their own list, merge them if people run several.
    public static void Write(string file, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(WebView.Profile);
        File.WriteAllLines(file + ".new", lines);
        if (File.Exists(file)) File.Replace(file + ".new", file, null); else File.Move(file + ".new", file);
    }

    public static bool IsBookmarked(string url) { return Bookmarks.Any(b => b.Url == url); }

    public static void ToggleBookmark(string url, string title)
    {
        if (Bookmarks.RemoveAll(b => b.Url == url) == 0) Bookmarks.Add(New(url, title, DateTime.MinValue));
        Write(bookmarkFile, Bookmarks.Select(Line));
    }

    public static void Visit(string url, string title)
    {
        var entry = New(url, title, DateTime.Today);
        History.Add(entry);
        try
        {
            if (History.Count > Kept * 2) { History.RemoveRange(0, History.Count - Kept); Write(historyFile, History.Select(Line)); }
            else File.AppendAllText(historyFile, Line(entry) + Environment.NewLine);
        }
        catch (IOException) { } // history is not worth interrupting browsing for
    }

    public static void Forget(Entry entry) { History.Remove(entry); Write(historyFile, History.Select(Line)); }
    public static void ClearHistory() { History.Clear(); Write(historyFile, History.Select(Line)); }

    public static int Older(int days) { return days == 0 ? 0 : History.Count(x => x.Day < DateTime.Today.AddDays(-days)); }

    // Also gives entries from before days were kept their day.
    public static void Prune()
    {
        int days = Math.Min(Settings.Number("history"), 36500); // the calendar does not reach back further than a wrong number might
        if (days > 0) History.RemoveAll(x => x.Day < DateTime.Today.AddDays(-days));
        try { if (History.Count > 0 || File.Exists(historyFile)) Write(historyFile, History.Select(Line)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
