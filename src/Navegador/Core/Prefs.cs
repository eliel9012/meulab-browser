using System;
using Windows.Storage;
using Windows.System.UserProfile;

namespace Navegador
{
    static class Prefs
    {
        static ApplicationDataContainer box;
        public static int Search, Language;      // Language: 0 the phone's, 1 Portuguese, 2 English
        public static bool HideAds;              // off until asked for: it can hide something wanted
        public static bool Light, Desktop, Continue = true, Wipe;   // Wipe: the sites' data goes at the next start
        public static bool Private;              // this run keeps nothing: asked for in the run before, good for one start
        public static string Folder = "";        // access token of the folder downloads go to; empty: the phone's Downloads
        public static bool Portuguese { get; private set; } = true;

        public static void Load()
        {
            box = ApplicationData.Current.LocalSettings;
            Search = Get("busca", 0); Language = Get("idioma", 0);
            Light = Get("claro", 0) == 1; Desktop = Get("computador", 0) == 1; Continue = Get("continuar", 1) == 1;
            Wipe = Get("limpar", 0) == 1; HideAds = Get("anuncios", 0) == 1;
            Private = Get("privada", 0) == 1; box.Values["privada"] = 0;
            Folder = box.Values["pasta"] as string ?? "";
            SetLanguage();
        }

        static int Get(string k, int d) { object v = box.Values[k]; return v is int ? (int)v : d; }

        static void SetLanguage()
        {
            Portuguese = Language == 1 || Language == 0 && GlobalizationPreferences.Languages.Count > 0 && GlobalizationPreferences.Languages[0].StartsWith("pt", StringComparison.OrdinalIgnoreCase);
        }

        public static void PrivateNext(bool on) { box.Values["privada"] = on ? 1 : 0; }
        public static void Save()
        {
            box.Values["busca"] = Search; box.Values["idioma"] = Language;
            box.Values["claro"] = Light ? 1 : 0; box.Values["computador"] = Desktop ? 1 : 0; box.Values["continuar"] = Continue ? 1 : 0;
            box.Values["anuncios"] = HideAds ? 1 : 0;
            box.Values["limpar"] = Wipe ? 1 : 0; box.Values["pasta"] = Folder;
            SetLanguage();
        }

        public static string T(string pt, string en) { return Portuguese ? pt : en; }
    }
}
