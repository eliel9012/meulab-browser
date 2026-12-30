using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

// The parts of the remote mode that need nothing from Windows, so that tests/RemoteTest.cs can check them with csc:
// the server's address, the messages, the pictures' header, finger positions, and just enough HTTP and WebSocket.
namespace Navegador
{
    class ServerAddress
    {
        public const int DefaultPort = 8640;
        public string Host;      // without brackets
        public int Port;
        public string Key { get { return (Host.IndexOf(':') >= 0 ? "[" + Host + "]" : Host) + ":" + Port; } }

        // "192.168.1.10", "host:8640", "https://host/", "[::1]:8640". Anything else, plain http included, is refused.
        public static ServerAddress Parse(string text)
        {
            string s = (text ?? "").Trim();
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(8);
            else if (s.Contains("://")) return null;
            s = s.TrimEnd('/');
            if (s.Length == 0 || s.IndexOfAny(new[] { '/', '?', '#', '@', ' ', '\\', '%', '\r', '\n', '\t' }) >= 0) return null;
            string host = s, port = null;
            if (s[0] == '[')
            {
                int end = s.IndexOf(']');
                if (end < 0) return null;
                host = s.Substring(1, end - 1);
                string rest = s.Substring(end + 1);
                if (rest.Length > 0) { if (rest[0] != ':') return null; port = rest.Substring(1); }
                if (host.IndexOf(':') < 0) return null;
            }
            else
            {
                int colon = s.IndexOf(':');
                if (colon >= 0 && colon == s.LastIndexOf(':')) { host = s.Substring(0, colon); port = s.Substring(colon + 1); }
            }
            int p = DefaultPort;
            if (port != null && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535)) return null;
            if (host.Length == 0 || host.Length > 253) return null;
            foreach (char c in host)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '-' || c == ':' || c == '_')) return null;
            return new ServerAddress { Host = host.ToLowerInvariant(), Port = p };
        }
    }

    static class PairCode
    {
        const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        // The ten characters as the server made them, or null.
        public static string Normalize(string typed)
        {
            var sb = new StringBuilder();
            foreach (char raw in typed ?? "")
            {
                if (raw == '-' || char.IsWhiteSpace(raw)) continue;
                char c = char.ToUpperInvariant(raw);
                if (Letters.IndexOf(c) < 0) return null;
                sb.Append(c);
            }
            return sb.Length == 10 ? sb.ToString() : null;
        }

        // What each side signs with the code: its own role and the certificate it sees.
        public static string ClientText(string print) { return "client:" + print; }
        public static string ServerText(string print) { return "server:" + print; }

        public static bool Same(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static bool IsHex64(string s)
        {
            if (s == null || s.Length != 64) return false;
            foreach (char c in s) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }
    }

    // A small JSON reader and writer: objects are Dictionary<string, object>, arrays List<object>, numbers double.
    static class Json
    {
        public static string Write(object o) { var sb = new StringBuilder(); Put(sb, o); return sb.ToString(); }

        // {"t": type, name, value, name, value...}
        public static string Message(string type, params object[] pairs)
        {
            var d = new Dictionary<string, object> { { "t", type } };
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return Write(d);
        }

        static void Put(StringBuilder sb, object o)
        {
            if (o == null) sb.Append("null");
            else if (o is bool) sb.Append((bool)o ? "true" : "false");
            else if (o is string) Quote(sb, (string)o);
            else if (o is int) sb.Append(((int)o).ToString(CultureInfo.InvariantCulture));
            else if (o is uint) sb.Append(((uint)o).ToString(CultureInfo.InvariantCulture));
            else if (o is long) sb.Append(((long)o).ToString(CultureInfo.InvariantCulture));
            else if (o is double)
            {
                double d = (double)o;
                sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "0" : d.ToString("R", CultureInfo.InvariantCulture));
            }
            else if (o is IDictionary<string, object>)
            {
                sb.Append('{'); bool first = true;
                foreach (var kv in (IDictionary<string, object>)o)
                {
                    if (!first) sb.Append(',');
                    first = false; Quote(sb, kv.Key); sb.Append(':'); Put(sb, kv.Value);
                }
                sb.Append('}');
            }
            else if (o is IEnumerable)
            {
                sb.Append('['); bool first = true;
                foreach (object x in (IEnumerable)o) { if (!first) sb.Append(','); first = false; Put(sb, x); }
                sb.Append(']');
            }
            else throw new FormatException("json type");
        }

        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        // Null when the text is not a JSON object.
        public static Dictionary<string, object> Object(string text)
        {
            try
            {
                int i = 0;
                object o = Value(text ?? "", ref i, 0);
                Space(text, ref i);
                return i == text.Length ? o as Dictionary<string, object> : null;
            }
            catch (Exception) { return null; }
        }

        static void Space(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i, int depth)
        {
            if (depth > 32) throw new FormatException("deep");
            Space(s, ref i);
            char c = s[i];
            if (c == '"') return Text(s, ref i);
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++; Space(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Space(s, ref i);
                    string k = Text(s, ref i);
                    Space(s, ref i);
                    if (s[i++] != ':') throw new FormatException(":");
                    d[k] = Value(s, ref i, depth + 1);
                    Space(s, ref i);
                    char n = s[i++];
                    if (n == '}') return d;
                    if (n != ',') throw new FormatException(",");
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; Space(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i, depth + 1));
                    Space(s, ref i);
                    char n = s[i++];
                    if (n == ']') return l;
                    if (n != ',') throw new FormatException(",");
                }
            }
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-.eE0123456789".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Text(string s, ref int i)
        {
            if (s[i++] != '"') throw new FormatException("\"");
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
        }

        public static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o is string ? (string)o : ""; }
        public static bool Bool(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o is bool && (bool)o; }
        public static int Int(Dictionary<string, object> d, string k)
        {
            object o;
            return d.TryGetValue(k, out o) && o is double && (double)o >= int.MinValue && (double)o <= int.MaxValue ? (int)(double)o : 0;
        }
        public static List<object> List(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o is List<object> ? (List<object>)o : new List<object>(); }
    }

    class FrameRect { public int X, Y, W, H, Offset, Length; }

    // A binary message: a move of the whole picture up or down, then JPEG rectangles.
    class RemoteFrame
    {
        public uint Seq;
        public int W, H, Dy;
        public readonly List<FrameRect> Rects = new List<FrameRect>();

        static int U16(byte[] b, int o) { return b[o] | b[o + 1] << 8; }
        static uint U32(byte[] b, int o) { return (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24); }

        public static RemoteFrame Parse(byte[] b)
        {
            if (b == null || b.Length < 12 || b[0] != 1) return null;
            var f = new RemoteFrame { Seq = U32(b, 2), W = U16(b, 6), H = U16(b, 8), Dy = (short)U16(b, 10) };
            if (f.W < 1 || f.H < 1 || f.W > 4200 || f.H > 4200 || (long)f.W * f.H > 8000000 || Math.Abs(f.Dy) >= f.H) return null;
            int o = 12;
            for (int i = 0; i < b[1]; i++)
            {
                if (o + 12 > b.Length) return null;
                var r = new FrameRect { X = U16(b, o), Y = U16(b, o + 2), W = U16(b, o + 4), H = U16(b, o + 6), Offset = o + 12 };
                uint len = U32(b, o + 8);
                if (len > (uint)(b.Length - r.Offset) || r.W < 1 || r.H < 1 || r.X + r.W > f.W || r.Y + r.H > f.H) return null;
                r.Length = (int)len;
                o = r.Offset + r.Length;
                f.Rects.Add(r);
            }
            return f;
        }

        // Four bytes a pixel. dy > 0: the content goes up.
        public static void Shift(byte[] pixels, int w, int h, int dy)
        {
            int row = w * 4;
            if (dy > 0 && dy < h) Buffer.BlockCopy(pixels, dy * row, pixels, 0, (h - dy) * row);
            else if (dy < 0 && -dy < h) Buffer.BlockCopy(pixels, 0, pixels, -dy * row, (h + dy) * row);
        }

        public static void Blit(byte[] pixels, int w, byte[] piece, FrameRect r)
        {
            for (int y = 0; y < r.H; y++) Buffer.BlockCopy(piece, y * r.W * 4, pixels, ((r.Y + y) * w + r.X) * 4, r.W * 4);
        }
    }

    // The picture is drawn as large as fits the area, from its top left corner. The server counts positions in the
    // size it was told (viewW x viewH), whatever the picture's own pixels are.
    struct ViewMap
    {
        public double AreaW, AreaH, FrameW, FrameH, ViewW, ViewH;

        public double Scale { get { return FrameW > 0 && FrameH > 0 ? Math.Min(AreaW / FrameW, AreaH / FrameH) : 0; } }

        public bool Point(double x, double y, out double sx, out double sy)
        {
            sx = sy = 0;
            double s = Scale;
            if (s <= 0 || x < 0 || y < 0 || x > FrameW * s || y > FrameH * s) return false;
            sx = Math.Round(x / (FrameW * s) * ViewW, 1); sy = Math.Round(y / (FrameH * s) * ViewH, 1);
            return true;
        }

        public double DeltaX(double d) { double s = Scale; return s <= 0 ? 0 : d / (FrameW * s) * ViewW; }
        public double DeltaY(double d) { double s = Scale; return s <= 0 ? 0 : d / (FrameH * s) * ViewH; }
    }

    class HttpHead
    {
        public int Status;
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string this[string name] { get { string v; return Headers.TryGetValue(name, out v) ? v : ""; } }
    }

    static class Http
    {
        public static byte[] Request(string method, string path, string host, string token, long length, params string[] headers)
        {
            var sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\nHost: ").Append(host).Append("\r\n");
            if (token != null) sb.Append("Authorization: Bearer ").Append(token).Append("\r\n");
            if (length >= 0) sb.Append("Content-Length: ").Append(length).Append("\r\n");
            foreach (string h in headers) sb.Append(h).Append("\r\n");
            sb.Append("\r\n");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        static async Task<string> Line(Stream s)
        {
            var sb = new StringBuilder();
            var one = new byte[1];
            while (true)
            {
                if (await s.ReadAsync(one, 0, 1) != 1) throw new EndOfStreamException();
                if (one[0] == '\n') return sb.ToString().TrimEnd('\r');
                if (sb.Length > 8000) throw new InvalidDataException("line");
                sb.Append((char)one[0]);
            }
        }

        public static async Task<HttpHead> ReadHead(Stream s)
        {
            string first = await Line(s);
            var h = new HttpHead();
            string[] p = first.Split(' ');
            if (p.Length < 2 || !p[0].StartsWith("HTTP/1.") || !int.TryParse(p[1], out h.Status)) throw new InvalidDataException("status");
            for (int i = 0; i < 100; i++)
            {
                string line = await Line(s);
                if (line.Length == 0) return h;
                int colon = line.IndexOf(':');
                if (colon > 0) h.Headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
            }
            throw new InvalidDataException("headers");
        }

        static async Task Copy(Stream from, Stream to, long count, byte[] buffer)
        {
            while (count > 0)
            {
                int n = await from.ReadAsync(buffer, 0, (int)Math.Min(buffer.Length, count));
                if (n <= 0) throw new EndOfStreamException();
                await to.WriteAsync(buffer, 0, n);
                count -= n;
            }
        }

        public static async Task ReadBody(Stream s, HttpHead h, Stream to, long max)
        {
            var buffer = new byte[32768];
            long total = 0, length;
            if (h["Transfer-Encoding"].IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                while (true)
                {
                    string size = (await Line(s)).Split(';')[0].Trim();
                    if (!long.TryParse(size, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out length) || length < 0 || length > max - total) throw new InvalidDataException("chunk");
                    if (length == 0) { while ((await Line(s)).Length > 0) { } return; }
                    total += length;
                    await Copy(s, to, length, buffer);
                    await Line(s);
                }
            }
            if (long.TryParse(h["Content-Length"], out length))
            {
                if (length < 0 || length > max) throw new InvalidDataException("length");
                await Copy(s, to, length, buffer);
                return;
            }
            while (true)
            {
                int n = await s.ReadAsync(buffer, 0, buffer.Length);
                if (n <= 0) return;
                if ((total += n) > max) throw new InvalidDataException("length");
                await to.WriteAsync(buffer, 0, n);
            }
        }
    }

    class WsMessage { public int Op; public byte[] Data; }

    // RFC 6455, the little of it the server uses. Opcodes: 1 text, 2 binary, 8 close, 9 ping, 10 pong.
    class WsReader
    {
        readonly Stream s;
        readonly int max;
        MemoryStream parts;
        int partsOp;

        public WsReader(Stream stream, int maxMessage) { s = stream; max = maxMessage; }

        // What the phone sends is always one masked piece.
        public static byte[] Encode(int op, byte[] data, byte[] mask)
        {
            int n = data.Length, head = n < 126 ? 2 : n < 65536 ? 4 : 10;
            var f = new byte[head + 4 + n];
            f[0] = (byte)(0x80 | op);
            if (n < 126) f[1] = (byte)(0x80 | n);
            else if (n < 65536) { f[1] = 0x80 | 126; f[2] = (byte)(n >> 8); f[3] = (byte)n; }
            else { f[1] = 0x80 | 127; for (int i = 0; i < 8; i++) f[2 + i] = (byte)((long)n >> 8 * (7 - i)); }
            Buffer.BlockCopy(mask, 0, f, head, 4);
            for (int i = 0; i < n; i++) f[head + 4 + i] = (byte)(data[i] ^ mask[i & 3]);
            return f;
        }

        async Task<byte[]> Exactly(int n)
        {
            var b = new byte[n];
            for (int got = 0; got < n;)
            {
                int r = await s.ReadAsync(b, got, n - got);
                if (r <= 0) throw new EndOfStreamException();
                got += r;
            }
            return b;
        }

        public async Task<WsMessage> Read()
        {
            while (true)
            {
                var h = await Exactly(2);
                bool fin = (h[0] & 0x80) != 0, masked = (h[1] & 0x80) != 0;
                int op = h[0] & 15;
                long n = h[1] & 127;
                if ((h[0] & 0x70) != 0 || masked) throw new InvalidDataException("frame");
                if (n == 126) { var e = await Exactly(2); n = e[0] << 8 | e[1]; }
                else if (n == 127) { var e = await Exactly(8); n = 0; for (int i = 0; i < 8; i++) n = n << 8 | e[i]; }
                if (n < 0 || n > max) throw new InvalidDataException("size");
                var data = await Exactly((int)n);
                if (op >= 8)
                {
                    if (!fin || n > 125) throw new InvalidDataException("control");
                    return new WsMessage { Op = op, Data = data };
                }
                if (op != 0)
                {
                    if (parts != null) throw new InvalidDataException("order");
                    if (fin) return new WsMessage { Op = op, Data = data };
                    parts = new MemoryStream(); partsOp = op;
                }
                else if (parts == null) throw new InvalidDataException("order");
                if (parts.Length + data.Length > max) throw new InvalidDataException("size");
                parts.Write(data, 0, data.Length);
                if (!fin) continue;
                var whole = new WsMessage { Op = partsOp, Data = parts.ToArray() };
                parts = null;
                return whole;
            }
        }
    }
}
