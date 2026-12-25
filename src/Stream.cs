// The app's side of Stream.js: takes the growing mp4 files that the page scripts make and serves them to WebKit's own <video>
// elements, over a port that only this computer can reach.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static class Streams
{
    const int IdLength = 32;
    const long Most = 512 << 20; // bytes waiting to be played; pages that play never come near it

    sealed class Stream
    {
        public readonly Queue<byte[]> Parts = new Queue<byte[]>();
        public bool Ended, Dropped;
        public DateTime Used = DateTime.UtcNow;
    }

    static long waiting; // in all files together
    static readonly Dictionary<string, Stream> all = new Dictionary<string, Stream>();
    static readonly WK.Message received = Received; // WebKit keeps only a bare pointer to it
    static Task order = Task.FromResult(0);
    static int port;

    public static string Script { get { return port == 0 ? "" : Pages.Resource("Stream.js").Replace("})(0);", "})(" + port + ");"); } }

    public static void Start(IntPtr context, IntPtr controller)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(delegate() { for (;;) { TcpClient c; try { c = listener.AcceptTcpClient(); } catch (SocketException) { continue; } new Thread(Serve) { IsBackground = true }.Start(c); } }) { IsBackground = true }.Start();
        }
        catch (SocketException) { return; } // no port, no native streaming: sites say that the browser can't play the film
        // "httpd" is a name Windows knows for media over http. Of its own for WebKit, so a page's rules about http don't apply to it.
        WK.With("httpd", s => { WK.WKContextRegisterURLSchemeAsSecure(context, s); WK.WKContextRegisterURLSchemeAsBypassingContentSecurityPolicy(context, s); });
        WK.With("stream", s => WK.WKUserContentControllerAddScriptMessageHandler(controller, s, received, IntPtr.Zero));
    }

    // A message is one letter, the name of the file and, for "d", bytes as characters. The bytes are unpacked away from the window's thread, in order.
    static void Received(IntPtr message, IntPtr reply, IntPtr context)
    {
        var text = WK.Characters(WK.WKScriptMessageGetBody(message));
        WK.With("", s => WK.WKCompletionListenerComplete(reply, s)); // null is not an answer to it
        if (text == null || text.Length <= IdLength) return;
        order = order.ContinueWith(delegate { Take(text[0], new string(text, 1, IdLength), text); }, TaskScheduler.Default);
    }

    static void Take(char what, string id, char[] text)
    {
        lock (all)
        {
            Stream s;
            if (!all.TryGetValue(id, out s))
            {
                if (what != 'd') return;
                foreach (var old in new List<string>(all.Keys)) if (all[old].Parts.Count > 0 && DateTime.UtcNow - all[old].Used > TimeSpan.FromMinutes(10)) Forget(old); // never asked for
                all[id] = s = new Stream();
            }
            if (what == 'x') { s.Dropped = true; Forget(id); }
            else if (what == 'c') s.Ended = true;
            else if (what == 'd')
            {
                var bytes = new byte[text.Length - 1 - IdLength];
                for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)text[i + 1 + IdLength];
                s.Parts.Enqueue(bytes); waiting += bytes.Length;
                if (waiting > Most) { var most = all.OrderByDescending(x => x.Value.Parts.Sum(p => (long)p.Length)).First(); most.Value.Dropped = true; Forget(most.Key); } // the one that fills it, not the others
            }
            Monitor.PulseAll(all);
        }
    }

    static void Forget(string id)
    {
        foreach (var part in all[id].Parts) waiting -= part.Length;
        all.Remove(id);
    }

    static void Serve(object client)
    {
        using (var c = (TcpClient)client)
        {
            var id = "";
            try
            {
                c.NoDelay = true;
                c.ReceiveTimeout = 5000;
                var net = c.GetStream();
                var reader = new StreamReader(net, Encoding.ASCII);
                string first = reader.ReadLine() ?? "", line;
                id = first.StartsWith("GET /") ? first.Substring(5).Split(' ')[0] : "";
                bool again = false; // Windows asks for later parts as well; the file has none, it only grows
                while (!string.IsNullOrEmpty(line = reader.ReadLine())) again |= line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase) && !line.EndsWith("=0-");
                Stream s;
                if (again) return;
                lock (all)
                {
                    var until = DateTime.UtcNow.AddSeconds(3); // the page's first bytes may still be on their way
                    while (!all.TryGetValue(id, out s)) if (DateTime.UtcNow > until) return; else Monitor.Wait(all, 200);
                }
                var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nAccept-Ranges: none\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                net.Write(head, 0, head.Length);
                for (;;)
                {
                    byte[] part;
                    lock (all)
                    {
                        while (s.Parts.Count == 0 && !s.Ended && !s.Dropped) if (!Monitor.Wait(all, 5000) && c.Client.Poll(0, SelectMode.SelectRead) && c.Client.Available == 0) s.Dropped = true; // the tab was closed
                        if (s.Dropped || s.Parts.Count == 0) { all.Remove(id); return; }
                        part = s.Parts.Dequeue(); waiting -= part.Length; s.Used = DateTime.UtcNow;
                    }
                    net.Write(part, 0, part.Length);
                }
            }
            catch (IOException) { lock (all) if (all.ContainsKey(id)) Forget(id); } // the element went away
        }
    }
}
