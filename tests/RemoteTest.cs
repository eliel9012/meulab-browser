using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Navegador;

static class RemoteTest
{
    static int bad;
    static void Is(string what, object got, object want) { if (!Equals(got, want)) { bad++; Console.WriteLine("FAIL " + what + ": " + got + " != " + want); } }

    static string Server(string s) { var a = ServerAddress.Parse(s); return a == null ? null : a.Key; }

    static Stream Bytes(string s) { return new MemoryStream(Encoding.UTF8.GetBytes(s)); }

    static string Body(string response, long max)
    {
        var s = Bytes(response);
        var h = Http.ReadHead(s).GetAwaiter().GetResult();
        var to = new MemoryStream();
        Http.ReadBody(s, h, to, max).GetAwaiter().GetResult();
        return h.Status + " " + Encoding.UTF8.GetString(to.ToArray());
    }

    static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }

    static int Main()
    {
        Is("ip", Server("192.168.1.10"), "192.168.1.10:8640");
        Is("url", Server(" https://Casa.Exemplo:9000/ "), "casa.exemplo:9000");
        Is("ipv6", Server("[fe80::1]:1"), "[fe80::1]:1");
        Is("ipv6 bare", Server("fe80::1"), "[fe80::1]:8640");
        foreach (string s in new[] { "", "http://a.com", "a.com/x", "a b", "u@a.com", "a.com:0", "a.com:99999", "a.com:x", "[::1", "a.com?x", "wss://a" })
            Is("refused " + s, Server(s), null);

        Is("code", PairCode.Normalize(" abcde-fgh23 "), "ABCDEFGH23");
        Is("code letter", PairCode.Normalize("ABCDE-FGH2O"), null);
        Is("code short", PairCode.Normalize("ABC"), null);
        Is("proof text", PairCode.ClientText("ab") + " " + PairCode.ServerText("ab"), "client:ab server:ab");
        Is("same", PairCode.Same("abc", "abc"), true);
        Is("not same", PairCode.Same("abc", "abd") || PairCode.Same("abc", "ab") || PairCode.Same(null, null), false);
        Is("hex", PairCode.IsHex64(new string('a', 64)), true);
        Is("not hex", PairCode.IsHex64(new string('g', 64)) || PairCode.IsHex64(new string('a', 63)), false);

        Is("write", Json.Message("text", "value", "a\"\\\n\u00e7", "enter", true, "tab", 3, "x", 1.5),
            "{\"t\":\"text\",\"value\":\"a\\\"\\\\\\u000a\u00e7\",\"enter\":true,\"tab\":3,\"x\":1.5}");
        Is("list", Json.Message("choose", "on", new List<object> { 0, 2 }), "{\"t\":\"choose\",\"on\":[0,2]}");
        var d = Json.Object("{\"t\":\"hello\",\"tabs\":[1,2],\"a\":{\"b\":null},\"s\":\"x\\u00e7\\n\\/\",\"n\":-2.5e1,\"y\":false}");
        Is("str", Json.Str(d, "t"), "hello");
        Is("tabs", Json.List(d, "tabs").Count, 2);
        Is("escapes", Json.Str(d, "s"), "x\u00e7\n/");
        Is("num", Json.Int(d, "n"), -25);
        Is("bool", Json.Bool(d, "y"), false);
        Is("missing", Json.Str(d, "zz") + Json.Int(d, "t"), "0");
        foreach (string s in new[] { "", "[1]", "{\"a\":}", "{\"a\":1}x", "{\"a\":\"", new string('[', 100000) })
            Is("bad json", Json.Object(s), null);

        // Header and one rectangle, as browser-server/src/frames.js writes them.
        var frame = new byte[] { 1, 1, 7, 0, 0, 0, 4, 0, 6, 0, 0xfe, 0xff, 1, 0, 2, 0, 3, 0, 4, 0, 2, 0, 0, 0, 9, 9 };
        var f = RemoteFrame.Parse(frame);
        Is("seq", f.Seq, 7u); Is("size", f.W + "x" + f.H, "4x6"); Is("dy", f.Dy, -2);
        Is("rect", f.Rects[0].X + "," + f.Rects[0].Y + "," + f.Rects[0].W + "," + f.Rects[0].H + "," + f.Rects[0].Offset + "," + f.Rects[0].Length, "1,2,3,4,24,2");
        frame[20] = 3; Is("cut", RemoteFrame.Parse(frame), null); frame[20] = 2;
        frame[12] = 2; Is("outside", RemoteFrame.Parse(frame), null);
        Is("short", RemoteFrame.Parse(new byte[5]), null);

        var px = new byte[12]; for (int i = 0; i < 12; i++) px[i] = (byte)i;       // 1 x 3
        var up = (byte[])px.Clone(); RemoteFrame.Shift(up, 1, 3, 1);
        Is("up", string.Join(",", up), "4,5,6,7,8,9,10,11,8,9,10,11");
        var down = (byte[])px.Clone(); RemoteFrame.Shift(down, 1, 3, -1);
        Is("down", string.Join(",", down), "0,1,2,3,0,1,2,3,4,5,6,7");
        var canvas = new byte[16]; RemoteFrame.Blit(canvas, 2, new byte[] { 1, 2, 3, 4 }, new FrameRect { X = 1, Y = 1, W = 1, H = 1 });
        Is("blit", string.Join(",", canvas), "0,0,0,0,0,0,0,0,0,0,0,0,1,2,3,4");

        var map = new ViewMap { AreaW = 360, AreaH = 566, FrameW = 720, FrameH = 1132, ViewW = 360, ViewH = 566 };
        double x, y;
        Is("point", map.Point(10, 20, out x, out y) && x == 10 && y == 20, true);
        map.AreaH = 283;     // drawn at half size
        Is("half", map.Point(90, 100, out x, out y) && x == 180 && y == 200, true);
        Is("beside", map.Point(200, 100, out x, out y), false);
        Is("delta", map.DeltaX(10), 20.0);
        Is("no picture", new ViewMap().Point(0, 0, out x, out y), false);

        Is("request", Encoding.UTF8.GetString(Http.Request("POST", "/pair", "h:1", "tk", 2, "A: b")),
            "POST /pair HTTP/1.1\r\nHost: h:1\r\nAuthorization: Bearer tk\r\nContent-Length: 2\r\nA: b\r\n\r\n");
        Is("length", Body("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nabXX", 10), "200 ab");
        Is("chunked", Body("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n2\r\nab\r\n1\r\nc\r\n0\r\n\r\n", 10), "200 abc");
        Is("to the end", Body("HTTP/1.1 403 No\r\n\r\nxy", 10), "403 xy");
        Is("too big", Throws(() => Body("HTTP/1.1 200 OK\r\nContent-Length: 20\r\n\r\nab", 10)), true);
        Is("big chunk", Throws(() => Body("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n7fffffffffffffff\r\n", 10)), true);
        Is("cut body", Throws(() => Body("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nab", 10)), true);
        Is("not http", Throws(() => Body("SSH-2.0\r\n\r\n", 10)), true);

        var mask = new byte[] { 1, 2, 3, 4 };
        var sent = WsReader.Encode(1, new byte[] { 65, 66 }, mask);
        Is("masked", string.Join(",", sent), "129,130,1,2,3,4,64,64");
        Is("medium", WsReader.Encode(2, new byte[300], mask).Length, 2 + 2 + 4 + 300);
        Is("large", WsReader.Encode(2, new byte[70000], mask).Length, 2 + 8 + 4 + 70000);

        // "ab" in two pieces with a ping between them, then a close.
        var r = new WsReader(new MemoryStream(new byte[] { 0x01, 1, 97, 0x89, 0, 0x80, 1, 98, 0x88, 2, 0x0f, 0xa0 }), 100);
        var m = r.Read().GetAwaiter().GetResult(); Is("ping", m.Op, 9);
        m = r.Read().GetAwaiter().GetResult(); Is("joined", m.Op + " " + Encoding.UTF8.GetString(m.Data), "1 ab");
        m = r.Read().GetAwaiter().GetResult(); Is("close", m.Op + " " + (m.Data[0] << 8 | m.Data[1]), "8 4000");
        Is("end", Throws(() => r.Read().GetAwaiter().GetResult()), true);
        Is("too long", Throws(() => new WsReader(new MemoryStream(new byte[] { 0x82, 127, 0, 0, 0, 1, 0, 0, 0, 0 }), 100).Read().GetAwaiter().GetResult()), true);
        Is("server masked", Throws(() => new WsReader(new MemoryStream(sent), 100).Read().GetAwaiter().GetResult()), true);

        Console.WriteLine(bad == 0 ? "RemoteTest ok" : bad + " failures");
        return bad;
    }
}
