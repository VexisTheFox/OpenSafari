// OpenSafari.exe --patch, run by build.cmd: makes WebKit scroll and play video as smoothly on Windows as it does on a Mac, by
// changing a few bytes of its libraries. Each group below is applied whole or not at all; an engine whose code looks different stays as it is:
// slower, but correct.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

static class Engine
{
    const string Core = "WebKit2.dll", Script = "JavaScriptCore.dll";

    // File and machine code to find; "?" is any byte and "old>new" is a byte to change.
    // Sticky and fixed elements were laid out and repainted again on every scroll step. Scrolling no longer asks for that layout,
    // and the two places that position those elements read the live scroll position.
    static readonly string[] Scrolling =
    {
        Core, "48 8B 54 24 ? 48 8B 4C 24 ? 41 B0 01>00 E8 ? ? ? ? E9 ? ? 00 00", // LocalFrameView::updateLayoutViewport
        Core, "80 BA ? ? ? ? 00 78>90 ?>90 48 8D 41 ? 48 8D 54 24 ? 48 89 CF 48 89 C1 45 31 C0 E8", // rectForFixedPositionLayout
        Core, "80 B8 ? ? ? ? 00 0F>90 88>90 ?>90 ?>90 00>90 00>90 4D 8D 77 ? 4C 89 F1 E8 ? ? ? ? 89 C7 4C 89 F1 E8", // scrollPositionForFixedPosition
    };

    // A "run this now" timer set during a frame waited for the 15.6 ms Windows clock, and the next frame waited behind it. It now
    // runs at once; the main loop looks at its other timers after every message, so a page full of such timers cannot stop drawing.
    // shortcut: frames start every 8 ms instead of 16, for a 120 Hz screen; read the screen's rate if slower screens matter.
    static readonly string[] Frames =
    {
        Script, "48 89 F1 E8 ? ? ? ? C7 44 24 20 01 00 00 00 48 89 F9 31 D2 45 31 C0 45 31 C9 FF D3 FF C8 83 F8 FD 76 ? 48 89 F1 E8 ? ? ? ? 85 C0 74 D0 C7 44 24 20 04 00 00 00 31 C9 31 D2 41 89 C0 41 B9 FF 1C 00 00 41 FF D4 EB B6 90 48 89 F9 41 FF D6 48 89 F9 41 FF D7 C7>EB 44>A7 24 20 01 00 00 00", // RunLoop::run
        Core, "83 FE 09>00 77 ? F6 05 ? ? ? ? 01 75>90 ?>90 B8 01 00 00 00 F0 0F C1 05", // MainThreadSharedTimer::setFireInterval
        Core, "48 BA FC A9 F1 D2 4D 62 90>80 3F 48 89 F1 41 B0 01 FF 15", // DisplayRefreshMonitorWin::startNotificationMechanism
    };

    // A hidden tab asks for half the frames. A frame it had already asked for could be skipped as the wrong half, and then WebKit waited
    // for it for ever: a page with an animation stood still after a change of tabs until it was loaded again. No frame is skipped now.
    static readonly string[] Tabs =
    {
        Core, "31 D2 41 F7 F0 85 D2 74>EB 10 0F 28 74 24 20", // DisplayRefreshMonitorClient::fireDisplayRefreshIfNeeded
        Core, "31 D2 F7 F1 85 D2 74>EB 1D 66 66 66 66 2E 0F 1F 84 00 00 00 00 00 4C 39 77 18", // the same inside DisplayRefreshMonitor::displayDidRefresh
    };

    // Simple pages were copied to the window by the processor, and sticky elements were repainted at each step. Both now use the
    // graphics card's layers, as on a Mac.
    static readonly string[] Layers =
    {
        Core, "0F B6 8F ? ? ? ? C0>B0 E0>04 02>90 80 E1 FB 08 C1 88 8F ? ? ? ? 48 83 C4 28 5F 5E C3", // DrawingAreaWC::updatePreferences
        Core, "48 83 C4 28 C3 48 83 C4 28 E9>B0 ?>01 ?>C3 ?>90 ?>90 31 C0 41 FF C9", // RenderLayerCompositor::isAsyncScrollableStickyLayer
    };

    // Pages are painted in tiles of 512 x 512, and a whole row of them, 25 to 60 ms of work, fell into one frame each time a new row
    // came into view. Tiles are now 2048 wide and 128 high, so each row is a quarter of that.
    static readonly string[] Tiles =
    {
        Core, "66 0F 6F D0 66 0F 72 E2>D2 1F>07 66 0F 72>6F D2>D8 17>66 66>0F 0F>72 FE>D3 D0>0B 66>F3 0F 72>10 E2>D3 09>90 66 0F FE>76 0D>DB ?>66 ?>0F ?>FE ?>CB 66 0F 6F C1 66 0F 72 E0>D0 1F>07 66 0F 72 D0>D1 17>0B 66>F3 0F FE>10 C1 66 0F 72>FA E0>C3 09>90 66 0F FA C2", // WCTileGrid::tileRectFromPixelRect
        Core, "C1 E3 09>0B 41 C1 E4 09>07 44 8D B3 00 02>08 00 00 44 39 F0 44 0F 4C F0 41 8D B4 24 00>80 02>00 00 00", // WCTileGrid::ensureTile
    };

    // Machine code before and after, in pairs; "" = only to find something. "*5" = any five bytes (after: they stay), ":name" = a place,
    // "=name" and "@name" = the distance to it. The new code is written out in Video.asm.
    // Each tile of the window (about 22) copied the whole frame of a film, scaled up by the processor. The graphics card now scales it to
    // the size on the screen, and each tile takes its own part of it. The film's own size is no longer mistaken for the size it is shown at.
    static readonly string[] Video =
    {
        // MediaPlayerPrivateMediaFoundation::onSessionStarted and deviceScaleFactorForWindow: only to find the functions called below
        "48 83 C1 48 48 8D 94 24 88 00 00 00 E8 =weak 48 83 BC 24 88 00 00 00 00 0F 84 ? ? ? ? C6 86 98 00 00 00 00 *213 48 8B BE F0 00 00 00 *59 48 8B 84 24 88 00 00 00 48 8B 80 D0 00 00 00 *55 48 C7 84 24 88 00 00 00 00 00 00 00 48 "
            + "85 C9 74 05 E8 =release",
        "",
        // ControlPart::draw: only to see that clipBounds() has its usual place, the new code calls it too
        "48 8B 07 4C 8D 7C 24 30 48 89 F9 4C 89 FA FF 90 F0 01 00 00 4C 8D 64 24 40 4C 89 E1 4C 89 FA E8 ? ? ? ? 48 8B 03 48 89 D9 4C 89 E2 FF 50 08",
        "",
        ":scale 56 57 48 83 EC 38 0F 29 74 24 20 48 89 CE 48 85 C9 74 23 E8 ? ? ? ? 48 89 F1 48 85 C0 74 18 E8 ? ? ? ? 48 89 F1 FF D0 89 C0 0F 57 F6 F3 48 0F "
            + "2A F0 EB 31 31 C9 FF 15 ? ? ? ? 48 89 C7 48 89 C1 BA 58 00 00 00 FF 15 ? ? ? ?",
        "",
        // Direct3DPresenter::paintCurrentFrame
        ":paint 41 57 41 56 41 55 41 54 56 57 55 53 48 81 EC 08 01 00 00 48 89 CF 48 8B 05 ? ? ? ? 48 31 E0 48 89 84 24 00 01 00 00 *168 0F 85 8D 03 00 00 BE "
            + "05 00 00 00 EB 05 BE 04 00 00 00 48 8B 4F 58 48 8B 01 48 8D 94 24 D0 00 00 00 45 31 C0 41 B9 10 00 00 00 FF 50 68 85 C0 0F 88 5E 03 00 00 89 74 24 38 "
            + "48 8B 84 24 D8 00 00 00 48 89 44 24 40 44 8B A4 24 D0 00 00 00 45 8D 6C 24 03 45 85 E4 44 89 E6 41 0F 48 F5 C1 FE 02 89 F0 41 0F AF C6 4C 63 F8 4A 8D "
            + "0C BD 00 00 00 00 45 85 FF 89 44 24 3C 74 1A 48 89 C8 48 C1 E8 1F 0F 85 ? ? ? ? FF 15 ? ? ? ? 48 89 44 24 28 EB 09 48 C7 44 24 28 00 00 00 00 89 6C 24 "
            + "34 41 8D 44 24 07 45 89 F3 83 F8 04 48 89 5C 24 48 73 76 31 C9 31 D2 45 31 C0 EB 15 0F 1F 40 00 48 FF C1 45 01 E0 01 F2 4C 39 D9 0F 84 2F 01 00 00 89 "
            + "F0 0F AF C1 4C 39 F8 74 E5 44 89 C3 48 03 5C 24 28 89 D0 4C 8B 4C 24 40 4D 8D 0C 81 48 C1 E0 02 4E 8D 14 BD 00 00 00 00 49 29 C2 31 ED 90 41 8B 04 29 "
            + "41 89 C5 41 C1 ED 10 44 88 2C 2B 88 64 2B 01 88 44 2B 02 C1 E8 18 88 44 2B 03 48 83 C5 04 49 39 EA 75 D9 EB 97 48 63 C6 4C 8D 3C 85 FC FF FF FF 48 C1 "
            + "E0 02 45 31 C0 EB 0F 0F 1F 00 49 FF C0 4D 39 D8 0F 84 B4 00 00 00 41 83 FD 07 72 EE 89 F1 41 0F AF C8 48 8B 54 24 40 4C 8D 0C 8A 44 89 E3 41 0F AF D8 "
            + "48 03 5C 24 28 41 F6 C7 04 75 2D 41 8B 09 89 CA C1 EA 10 88 13 88 6B 01 88 4B 02 C1 E9 18 88 4B 03 48 83 C3 04 4D 8D 51 04 4D 85 FF 75 12 EB A8 0F 1F "
            + "84 00 00 00 00 00 4D 89 CA 4D 85 FF 74 98 49 01 C1 31 C9 0F 1F 00 41 8B 14 0A 89 D5 C1 ED 10 40 88 2C 0B 88 74 0B 01 88 54 0B 02 C1 EA 18 88 54 0B 03 "
            + "41 8B 54 0A 04 89 D5 C1 ED 10 40 88 6C 0B 04 88 74 0B 05 88 54 0B 06 C1 EA 18 88 54 0B 07 49 8D 14 0A 48 83 C2 08 48 83 C1 08 4C 39 CA 75 B5 E9 40 FF "
            + "FF FF C7 44 24 20 03 00 00 00 *221 FF 90 60 01 00 00 *143 48 8B 5C 24 48 0F 85 97 00 00 00 4D 85 FF 74 09 4C 89 F9 FF 15 ? ? ? ? C6 84 24 90 00 00 00 01 B9 03 00 00 00",
        "*215 06 *6 06 *105 48 8B 44 24 40 48 89 44 24 28 48 89 5C 24 48 48 8B 4C 24 50 48 8B 01 48 8D 54 24 70 FF 90 F0 01 00 00 0F 10 4C 24 70 0F 5B C9 48 8B "
            + "44 24 58 0F 10 00 F3 0F 7E 9C 24 F8 00 00 00 0F 5B DB 66 0F 70 E0 EE 0F 28 D3 0F 5E D4 66 0F 70 E9 EE 0F 5C C8 0F 58 E9 0F 59 CA 0F 59 EA B8 00 00 00 "
            + "40 66 0F 6E E0 66 0F 70 E4 00 0F 5C CC 0F 58 EC 0F 57 E4 0F 5F CC 0F 5D EB F3 0F 5B C9 F3 0F 5B ED 66 48 0F 7E C8 66 0F FA E9 66 48 0F 7E EA 85 D2 7E "
            + "4E 49 89 D6 49 C1 FE 20 7E 45 89 54 24 34 48 89 C1 48 C1 E9 20 41 0F AF CC 89 C0 48 8D 04 81 48 01 44 24 28 0F 5B C9 0F 5B ED 0F 16 CD 0F 16 D2 0F 5E "
            + "CA F3 0F 7E C0 0F 58 C8 48 8D 84 24 E0 00 00 00 0F 11 08 48 89 44 24 58 E9 A9 00 00 00 48 8B 4F 58 48 8B 01 FF 50 70 E9 2D 02 00 00 :size 53 48 83 EC "
            + "40 48 89 CB 48 8D 4B 48 48 8D 54 24 38 E8 @weak 48 8B 4C 24 38 E3 6B F3 0F 7E 81 D0 00 00 00 66 0F D6 44 24 30 E8 @release 31 C9 E8 @scale 0F "
            + "C6 C0 00 0F 5B 4C 24 30 0F 59 C8 66 0F 5B C9 66 48 0F 7E C8 85 C0 7E 38 48 8B 93 F8 00 00 00 48 8B 4A 78 48 39 41 18 74 27 83 7A 50 02 74 21 48 89 44 24 28 48 83 64 24 "
            + "20 00 48 8B 8B F0 00 00 00 E3 0D 48 8B 01 31 D2 4C 8D 44 24 20 FF 50 28 48 8B 83 F8 00 00 00 48 8B 48 78 48 83 C4 40 5B C3 *5 01 *387 EB 09",
        // setNaturalSize
        "56 57 55 53 48 83 EC 38 48 89 D3 48 89 CF 48 8B 05 ? ? ? ? 48 31 E0 48 89 44 24 30 48 8D B1 CC 00 00 00 C6 44 24 2E 00 C7 44 24 20 02 00 00 00 48 8D "
            + "54 24 2E 48 89 F1 41 B0 01 41 B9 02 00 00 00 E8 ? ? ? ? 89 C5 B9 02 00 00 00 E8 ? ? ? ? B9 02 00 00 00 E8 ? ? ? ? 40 84 ED 74 58 48 8B 03 48 89 87 C4 "
            + "00 00 00",
        "48 83 B9 C4 00 00 00 00 75 0A 48 8B 02 48 89 81 C4 00 00 00 C3",
        // MediaPlayerPrivateMediaFoundation::paint
        "56 57 53 48 83 EC 20 4C 89 C6 48 89 D7 48 89 CB 48 8B 02 48 89 D1 FF 50 20 84 C0 75 2D 80 7B 58 01 75 27 48 8B 83 F8 00 00 00 48 85 C0 74 1B 48 8B 48 "
            + "78 48 85 C9 74 12 48 89 FA 49 89 F0 48 83 C4 20 5B 5F 5E E9 =paint 48 83 C4 20 5B 5F 5E C3",
        "*48 89 D9 E8 @size E3 11 57 5A 56 41 58 *8 @paint",
    };

    // WebKit sets "muted" and then the volume, and on Windows the second undid the first: muted films could be heard.
    static readonly string[] Sound =
    {
        // setVolume and setMuted
        "56 48 83 EC 30 0F 29 74 24 20 0F 28 F1 48 89 CE E8 =channels 84 C0 74 08 F3 0F 11 B6 9C 00 00 00 0F 28 74 24 20 48 83 C4 30 5E C3 CC CC CC CC 0F 57 C9 "
            + "84 D2 0F 85 =channels F3 0F 10 89 9C 00 00 00 E9 =channels CC CC CC CC CC CC CC CC",
        "66 0F 7E C8 8B 91 9C 00 00 00 81 E2 00 00 00 80 09 D0 89 81 9C 00 00 00 66 0F 6E C8 0F 57 C0 F3 0F 5F C8 E9 @channels CC CC CC CC *5 B6 D2 C1 E2 1F 8B "
            + "81 9C 00 00 00 0F BA F0 1F 09 D0 89 81 9C 00 00 00 EB CE",
    };

    // What --patch wrote. Looking at the libraries themselves takes seconds.
    public static readonly string State = File.Exists(PathOf("patched.txt")) ? File.ReadAllText(PathOf("patched.txt")) : "not patched";
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern int waveOutGetNumDevs(); // without a sound device Windows plays no film that has sound
    public static readonly bool PlaysVideo = State.Contains("video applied") && waveOutGetNumDevs() > 0 && File.Exists(Path.Combine(Environment.SystemDirectory, "mfplat.dll")), /* missing in the N editions */ KeepsDrawing = State.Contains("tabs applied");

    public static void Patch()
    {
        var state = Fix(true);
        File.WriteAllText(PathOf("patched.txt"), state);
        Console.WriteLine("engine: " + state);
    }

    public static string Fix(bool write)
    {
        var files = new Dictionary<string, byte[]>();
        return "scrolling " + Fix(Scrolling, files, write) + "; frames " + Fix(Frames, files, write) + "; tabs " + Fix(Tabs, files, write) + "; layers " + Fix(Layers, files, write) + "; tiles " + Fix(Tiles, files, write) + "; video " + FixCode(Video, files, write) + "; sound " + FixCode(Sound, files, write);
    }

    sealed class Code
    {
        public readonly List<int> Bytes = new List<int>(); // -1 = any
        public readonly Dictionary<int, string> Places = new Dictionary<int, string>(), Links = new Dictionary<int, string>();
        public Code(string text)
        {
            foreach (var x in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (x[0] == ':') Places[Bytes.Count] = x.Substring(1);
                else if (x[0] == '=' || x[0] == '@') { Links[Bytes.Count] = x.Substring(1); Bytes.AddRange(Enumerable.Repeat(-1, 4)); }
                else if (x[0] == '*') Bytes.AddRange(Enumerable.Repeat(-1, int.Parse(x.Substring(1))));
                else Bytes.Add(x == "?" ? -1 : Convert.ToInt32(x, 16));
        }
    }

    static string FixCode(string[] group, Dictionary<string, byte[]> files, bool write)
    {
        const string Different = "not applied, this WebKit build looks different";
        try
        {
            var data = Read(files, Core);
            var code = group.Select(x => new Code(x)).ToArray();
            var at = new int[code.Length];
            var places = new Dictionary<string, int>();
            int old = 0, done = 0;
            for (int i = 0; i < code.Length; i += 2)
            {
                bool change = code[i + 1].Bytes.Count > 0;
                var hits = Find(data, code[i].Bytes.ToArray());
                if (hits.Count == 0 && change) { if (Find(data, code[i + 1].Bytes.ToArray()).Count != 1) return Different; done++; continue; }
                if (hits.Count != 1) return Different;
                if (change) old++;
                at[i] = hits[0];
                foreach (var place in code[i].Places.Select(x => new KeyValuePair<string, int>(x.Value, hits[0] + x.Key)).Concat(code[i].Links.Select(x => new KeyValuePair<string, int>(x.Value, hits[0] + x.Key + 4 + BitConverter.ToInt32(data, hits[0] + x.Key)))))
                {
                    int known;
                    if (places.TryGetValue(place.Key, out known) && known != place.Value) return Different;
                    places[place.Key] = place.Value;
                }
                foreach (var place in code[i + 1].Places) places[place.Value] = hits[0] + place.Key;
            }
            if (old == 0) return "applied";
            if (done > 0) return "not applied, the engine was changed only in part";
            if (!write) return "not applied";
            using (var file = new FileStream(PathOf(Core), FileMode.Open, FileAccess.Write))
                for (int i = 0; i < code.Length; i += 2)
                {
                    var bytes = code[i + 1].Bytes;
                    for (int k = 0; k < bytes.Count; k++) if (bytes[k] >= 0) { file.Position = at[i] + k; file.WriteByte((byte)bytes[k]); }
                    foreach (var link in code[i + 1].Links) { file.Position = at[i] + link.Key; file.Write(BitConverter.GetBytes(places[link.Value] - at[i] - link.Key - 4), 0, 4); }
                }
            return "applied";
        }
        catch (IOException e) { return "not applied, " + e.Message; }
        catch (UnauthorizedAccessException e) { return "not applied, " + e.Message; }
    }

    static string Fix(string[] group, Dictionary<string, byte[]> files, bool write)
    {
        try
        {
            var at = new int[group.Length];
            bool done = true;
            for (int i = 0; i < group.Length; i += 2)
            {
                var data = Read(files, group[i]);
                List<int> old = Find(data, Bytes(group[i + 1], 0)), changed = Find(data, Bytes(group[i + 1], 1));
                if (old.Count + changed.Count != 1) return "not applied, this WebKit build looks different";
                at[i] = old.Concat(changed).Single();
                done &= changed.Count == 1;
            }
            // The last two read the same page setting, and all three come from the same part of WebKit.
            if (group == Scrolling && (BitConverter.ToInt32(files[Core], at[2] + 2) != BitConverter.ToInt32(files[Core], at[4] + 2) || Math.Abs(at[0] - at[2]) > 0x10000 || Math.Abs(at[2] - at[4]) > 0x10000)) return "not applied, this WebKit build looks different";
            if (done) return "applied";
            if (!write) return "not applied";
            for (int i = 0; i < group.Length; i += 2)
                using (var file = new FileStream(PathOf(group[i]), FileMode.Open, FileAccess.Write))
                {
                    int[] old = Bytes(group[i + 1], 0), changed = Bytes(group[i + 1], 1);
                    for (int k = 0; k < old.Length; k++)
                        if (old[k] != changed[k]) { file.Position = at[i] + k; file.WriteByte((byte)changed[k]); }
                }
            return "applied";
        }
        catch (IOException e) { return "not applied, " + e.Message; }
        catch (UnauthorizedAccessException e) { return "not applied, " + e.Message; }
    }

    static byte[] Read(Dictionary<string, byte[]> files, string name)
    {
        byte[] data;
        if (!files.TryGetValue(name, out data)) files[name] = data = File.ReadAllBytes(PathOf(name));
        return data;
    }

    static string PathOf(string file) { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, file); }

    static int[] Bytes(string place, int side) // side 0 = before, 1 = after; -1 = any byte
    {
        return place.Split(' ').Select(x => x.Split('>')).Select(x => x[Math.Min(side, x.Length - 1)]).Select(x => x == "?" ? -1 : Convert.ToInt32(x, 16)).ToArray();
    }

    static List<int> Find(byte[] data, int[] bytes)
    {
        var hits = new List<int>();
        int first = Array.FindIndex(bytes, x => x >= 0);
        for (int i = 0; i <= data.Length - bytes.Length; i++)
        {
            int k = first;
            while (k < bytes.Length && (bytes[k] < 0 || data[i + k] == bytes[k])) k++;
            if (k == bytes.Length) hits.Add(i);
        }
        return hits;
    }
}
