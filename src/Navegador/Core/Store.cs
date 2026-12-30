using System;
using System.Collections.Generic;
using System.Text;

namespace Navegador
{
    class Entry
    {
        public string Url = "", Title = "", Extra = "";
        public long When;      // unix seconds
        public int Count = 1;
    }

    // Lists kept as one line per entry, fields split by tabs: small, quick to read, and a cut-off line costs one entry.
    class EntryList
    {
        public readonly List<Entry> Items = new List<Entry>();
        readonly int max;
        public EntryList(int max) { this.max = max; }

        public static string Clean(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        public string Save()
        {
            var sb = new StringBuilder();
            foreach (var e in Items)
                sb.Append(e.When).Append('\t').Append(e.Count).Append('\t').Append(Clean(e.Url)).Append('\t')
                  .Append(Clean(e.Title)).Append('\t').Append(Clean(e.Extra)).Append('\n');
            return sb.ToString();
        }

        public void Load(string text)
        {
            Items.Clear();
            foreach (string line in (text ?? "").Split('\n'))
            {
                string[] f = line.Split('\t');
                long when; int count;
                if (f.Length < 5 || f[2].Length == 0 || !long.TryParse(f[0], out when) || !int.TryParse(f[1], out count)) continue;
                Items.Add(new Entry { When = when, Count = count, Url = f[2], Title = f[3], Extra = f[4] });
                if (Items.Count >= max) break;
            }
        }

        public Entry Find(string url) { return Items.Find(e => e.Url == url); }

        // Newest first; a page seen again moves to the top and counts one more.
        public void Visit(string url, string title, long now)
        {
            Entry e = Find(url);
            if (e != null) { Items.Remove(e); e.Count++; }
            else e = new Entry { Url = url };
            if (!string.IsNullOrEmpty(title)) e.Title = title;
            e.When = now;
            Items.Insert(0, e);
            if (Items.Count > max) Items.RemoveAt(Items.Count - 1);
        }

        // The sites visited most, one per host.
        public List<Entry> Top(int n)
        {
            var byHost = new Dictionary<string, Entry>();
            var score = new Dictionary<string, int>();
            foreach (var e in Items)
            {
                string h = Address.Short(e.Url);
                if (h.Length == 0) continue;
                int s; score.TryGetValue(h, out s); score[h] = s + e.Count;
                Entry best;
                if (!byHost.TryGetValue(h, out best) || e.Url.Length < best.Url.Length) byHost[h] = e;
            }
            var hosts = new List<string>(byHost.Keys);
            hosts.Sort((a, b) => score[b] != score[a] ? score[b].CompareTo(score[a]) : string.CompareOrdinal(a, b));
            var r = new List<Entry>();
            foreach (string h in hosts) { if (r.Count == n) break; r.Add(byHost[h]); }
            return r;
        }

        public List<Entry> Match(string words, int n)
        {
            var r = new List<Entry>();
            string w = (words ?? "").Trim().ToLowerInvariant();
            if (w.Length == 0) return r;
            foreach (var e in Items)
            {
                if (r.Count == n) break;
                if (e.Url.ToLowerInvariant().Contains(w) || e.Title.ToLowerInvariant().Contains(w)) r.Add(e);
            }
            return r;
        }
    }
}
