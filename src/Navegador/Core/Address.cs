using System;
using System.Text;

namespace Navegador
{
    // What was typed in the address field, as a full URL. No UI and no engine here, so it can be tested.
    static class Address
    {
        public static readonly string[] EngineNames = { "Google", "Bing", "DuckDuckGo", "Brave", "Startpage" };
        static readonly string[] Templates =
        {
            "https://www.google.com/search?q=", "https://www.bing.com/search?q=", "https://duckduckgo.com/?q=",
            "https://search.brave.com/search?q=", "https://www.startpage.com/sp/search?query="
        };

        public static string Resolve(string text, int engine)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            if (text == "about:blank") return text;
            string lower = text.ToLowerInvariant();
            if (lower.StartsWith("http://") || lower.StartsWith("https://"))
            {
                Uri ok;
                if (text.IndexOf(' ') < 0 && Uri.TryCreate(text, UriKind.Absolute, out ok) && ok.Host.Length > 0) return ok.AbsoluteUri;
            }
            else if (LooksLikeHost(lower))
            {
                Uri ok;
                string scheme = IsLocal(HostOf(lower)) ? "http://" : "https://";
                if (Uri.TryCreate(scheme + text, UriKind.Absolute, out ok)) return ok.AbsoluteUri;
            }
            return Search(text, engine);
        }

        public static string Search(string text, int engine)
        {
            if (engine < 0 || engine >= Templates.Length) engine = 0;
            return Templates[engine] + Uri.EscapeDataString(text);
        }

        static string HostOf(string s)
        {
            int end = s.IndexOfAny(new[] { '/', '?', '#' });
            if (end >= 0) s = s.Substring(0, end);
            int port = s.LastIndexOf(':');
            return port > 0 ? s.Substring(0, port) : s;
        }

        static bool LooksLikeHost(string s)
        {
            if (s.IndexOf(' ') >= 0 || s.IndexOf('@') >= 0) return false;
            string rest = s;
            int end = rest.IndexOfAny(new[] { '/', '?', '#' });
            if (end >= 0) rest = rest.Substring(0, end);
            int port = rest.LastIndexOf(':');
            if (port > 0)
            {
                int n;
                if (!int.TryParse(rest.Substring(port + 1), out n) || n < 1 || n > 65535) return false;
                rest = rest.Substring(0, port);
            }
            if (rest == "localhost") return true;
            int dot = rest.LastIndexOf('.');
            if (dot <= 0 || dot == rest.Length - 1) return false;
            foreach (string label in rest.Split('.'))
            {
                if (label.Length == 0 || label[0] == '-' || label[label.Length - 1] == '-') return false;
                foreach (char c in label) if (!char.IsLetterOrDigit(c) && c != '-') return false;
            }
            int number;
            if (int.TryParse(rest.Substring(dot + 1), out number)) return IsIp(rest);
            return rest.Length - dot > 2;
        }

        static bool IsIp(string s)
        {
            string[] p = s.Split('.');
            if (p.Length != 4) return false;
            foreach (string x in p) { int n; if (!int.TryParse(x, out n) || n < 0 || n > 255) return false; }
            return true;
        }

        static bool IsLocal(string host) { return host == "localhost" || host.EndsWith(".local") || IsIp(host); }

        // What the bar shows while it is not being edited.
        public static string Short(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || url == "about:blank") return "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Host.Length == 0) return url;
            return u.Host.StartsWith("www.") ? u.Host.Substring(4) : u.Host;
        }
    }

    // Script handed to the page on screen. The engine's shell interface has no call for it, but it puts text that
    // is not an address into the search template: with "javascript:%s" there, the text runs in the page, as a
    // javascript: address typed by the user does in Chrome. Addresses never go through the template: Address.Resolve
    // always gives a full one. The engine writes spaces as '+', so the only space is inside the leading comment.
    static class Script
    {
        public const string Template = "javascript:%s";

        public static string Wrap(string code)
        {
            var sb = new StringBuilder("/* */");
            foreach (char c in code) sb.Append(c == ' ' || c == '\r' || c == '\n' ? '\t' : c);
            return sb.Append(";void\t0").ToString();
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
                if (char.IsLetterOrDigit(c) && c < 128) sb.Append(c);
                else sb.Append("\\u").Append(((int)c).ToString("x4"));
            return sb.Append('"').ToString();
        }

        public static string Find(string text, bool back)
        {
            return Wrap("window.find(" + Quote(text) + ",false," + (back ? "true" : "false") + ",true)");
        }
    }
}
