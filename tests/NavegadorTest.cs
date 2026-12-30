using System;
using Navegador;

static class NavegadorTest
{
    static int bad;
    static void Is(string what, object got, object want) { if (!Equals(got, want)) { bad++; Console.WriteLine("FAIL " + what + ": " + got + " != " + want); } }

    static int Main()
    {
        Func<string, string> r = s => Address.Resolve(s, 2);
        const string q = "https://duckduckgo.com/?q=";
        Is("host", r("apkmirror.com"), "https://apkmirror.com/");
        Is("path", r(" apkpure.com/br/search?q=vlc "), "https://apkpure.com/br/search?q=vlc");
        Is("http kept", r("http://neverssl.com"), "http://neverssl.com/");
        Is("words", r("lumia 640"), q + "lumia%20640");
        Is("dot and space", r("o que e node.js"), q + "o%20que%20e%20node.js");
        Is("ip", r("192.168.0.1:8640/a"), "http://192.168.0.1:8640/a");
        Is("number", r("3.14"), q + "3.14");
        Is("localhost", r("localhost:80"), "http://localhost/");
        Is("one word", r("receitas"), q + "receitas");
        Is("empty", r("  "), null);
        Is("mail", r("a@b.com"), q + "a%40b.com");
        // Nothing typed may reach the engine as anything but a web address: its search template runs scripts.
        foreach (string s in new[] { "javascript:alert(1)", "data:text/html,x", "file:///c:/", "about:blank#x", "http://", "https://a b", "venetium:x", "x://y", "\u00e7\u00e3o.com" })
            Is("safe " + s, r(s).StartsWith("https://"), true);
        Is("short", Address.Short("https://www.apkmirror.com/apk/"), "apkmirror.com");

        string f = Script.Find("caf\u00e9 \"x\" \\ </script>", false);
        Is("one space only", f.Split(' ').Length, 2);
        Is("quoted", f.Contains("caf\\u00e9\\u0020\\u0022x\\u0022\\u0020\\u005c"), true);

        var l = new EntryList(3);
        l.Visit("https://a.com/x", "A\tx", 1); l.Visit("https://b.com/", "B", 2); l.Visit("https://a.com/", "A", 3); l.Visit("https://b.com/", "", 4);
        Is("order", l.Items[0].Url, "https://b.com/"); Is("count", l.Items[0].Count, 2); Is("title kept", l.Items[0].Title, "B");
        l.Visit("https://c.com/", "C", 5);
        Is("limit", l.Items.Count, 3);
        var m = new EntryList(10); m.Load(l.Save() + "torn line\t");
        Is("reload", m.Items.Count, 3); Is("reload url", m.Items[1].Url, l.Items[1].Url);
        Is("top", m.Top(1)[0].Url, "https://b.com/");
        Is("match", m.Match("c.CO", 5).Count, 1);
        Console.WriteLine(bad == 0 ? "NavegadorTest ok" : bad + " failures");
        return bad;
    }
}
