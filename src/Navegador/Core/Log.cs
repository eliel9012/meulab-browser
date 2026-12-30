using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;

namespace Navegador
{
    // What happened in this run, for finding faults. Addresses are taken out: the log never says what was visited.
    static class Log
    {
        static readonly object gate = new object();
        static readonly StringBuilder pending = new StringBuilder();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly Regex url = new Regex(@"\b[a-z][a-z0-9+.\-]*:(//)?[^\s""']+", RegexOptions.IgnoreCase);
        static readonly Regex host = new Regex(@"\b[a-z0-9\-]+(\.[a-z0-9\-]+)*\.[a-z]{2,}\b(?!\()", RegexOptions.IgnoreCase);
        static StorageFile file;
        static bool writing;
        static int total;

        public static long Now { get { return clock.ElapsedMilliseconds; } }

        public static string Scrub(string s)
        {
            return s.Contains("://") || s.Contains("download") ? host.Replace(url.Replace(s, "<url>"), "<nome>") : s;
        }

        public static void Write(string line)
        {
            lock (gate)
            {
                if (total > 400000) return;
                string s = Now.ToString().PadLeft(7) + "  " + Scrub(line) + "\r\n";
                total += s.Length;
                pending.Append(s);
            }
            Flush();
        }

        // The last run's log goes to Pictures, which the phone shows over USB; this run starts a new one.
        public static async Task Open()
        {
            try
            {
                var local = ApplicationData.Current.LocalFolder;
                var old = await local.TryGetItemAsync("registro.txt") as StorageFile;
                if (old != null) await Export(old, "registro-anterior.txt");
                file = await local.CreateFileAsync("registro.txt", CreationCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
            Flush();
        }

        static async Task Export(StorageFile f, string name)
        {
            try
            {
                var dir = await KnownFolders.PicturesLibrary.CreateFolderAsync("MeuLab Browser", CreationCollisionOption.OpenIfExists);
                await f.CopyAsync(dir, name, NameCollisionOption.ReplaceExisting);
            }
            catch (Exception) { }
        }

        public static async Task ExportNow() { if (file != null) await Export(file, "registro.txt"); }

        static async void Flush()
        {
            lock (gate)
            {
                if (writing || file == null || pending.Length == 0) return;
                writing = true;
            }
            try
            {
                while (true)
                {
                    string s;
                    lock (gate) { s = pending.ToString(); pending.Clear(); if (s.Length == 0) { writing = false; return; } }
                    await FileIO.AppendTextAsync(file, s);
                }
            }
            catch (Exception) { lock (gate) writing = false; }
        }
    }
}
