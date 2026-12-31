// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Find/FindTheme.cs); the dates and cards below are Roda's.
// Roda addition (3 Dec 2026, Erlend's 858B/859A). Licensed under the Apache License 2.0, like the rest of this tree.
// The Find files window follows the theme picked in Roda Settings, like Roda's own windows. Roda passes the theme's file
// (--theme-file, 22 Dec 2026). Started by anything else, such as Ianitor's panel on the stick, the window reads the
// theme's name from Roda's settings.json and loads that theme's file (Themes\<name>.xaml beside RodaFind.exe, which sits
// beside Roda.exe, or %LOCALAPPDATA%\Roda\Themes), then copies the colours it needs from it onto the window's own
// keys in App.xaml. The keys are used as DynamicResource, so the copy takes. Read once when the window opens (859A):
// no live repaint. Dark (saved "Default" or "Ianitor"), a missing file or a file that does not load keep App.xaml's
// own colours, which are Dark's.
// Where settings.json is read (the same files as Roda, Roda.Common Settings.cs + RodaStick.cs):
//   1. RodaPE only: <stick>\ianitorpe\roda\settings.json (the copy that survives a reboot)
//   2. %LOCALAPPDATA%\Roda\settings.json
// RodaFind does not reference Roda.Common (it brings ManagedShell with it), so the stick rule is repeated here:
// a ready, non-network, non-CD drive holding \ianitorpe\stick.id or \w11ppi\stick.id, never X: or the system drive,
// C: last.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;

namespace Aliquid.Find
{
    internal static class FindTheme
    {
        /// <summary>RodaFind's key = the Roda theme key it is copied from (Roda's Settings window and menus).</summary>
        internal static readonly (string Mine, string Roda)[] Map =
        {
            ("Slate", "SettingsContentBackground"),
            ("SlateDark", "SettingsWindowBackground"),
            ("SlateRise", "SettingsButtonBackground"),
            ("Line", "SettingsButtonBorder"),
            ("Amber", "SettingsTabSelectedMarker"),
            ("Text", "SettingsText"),
            ("TextOff", "SettingsMutedText"),
            ("RowSelected", "MenuItemHoverGradient"),
            ("DeletedBack", "RodaBarAttention"),
        };

        /// <param name="file">The theme file Roda named; null to look for Roda's theme here.</param>
        public static void Apply(ResourceDictionary target, string file)
        {
            try
            {
                // Roda change (6 Dec 2026, 1883B): old saved names map to the new files (Ianitor Light is Light.xaml);
                // Dark is the base colours, which App.xaml already has
                if (file == null)
                {
                    string name = ThemeNames.ToDisplay(ReadThemeName());
                    if (name == ThemeNames.Dark) return;
                    file = FindThemeFile(name);
                    if (file == null) return;
                }
                foreach (var (mine, colour) in ColoursFrom(File.ReadAllText(file))) target[mine] = new SolidColorBrush(colour);
                foreach (var (key, brush) in LookBrushesFrom(File.ReadAllText(file))) target[key] = brush;
            }
            catch
            {
                // a theme that cannot be read leaves the window in Ianitor's colours
            }
        }

        /// <summary>Windows draws the title bar, and white unless it is asked for a dark one.</summary>
        public static void MatchTitleBar(Window window) => window.SourceInitialized += (s, e) =>
        {
            int dark = IsDark(((SolidColorBrush)window.Background).Color) ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
        };

        internal static bool IsDark(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>
        /// RodaFind's keys and their colours, from the text of a theme file: the top-level SolidColorBrush entries that
        /// Map names. Read as XML, not loaded as a ResourceDictionary: Light and Metal Light also hold BitmapImages in
        /// Roda's own assembly (pack://application:,,,/Roda;component/...), which RodaFind cannot load, and one of those
        /// failed the whole file, so the light themes kept the dark colours.
        /// </summary>
        internal static List<(string Mine, Color Colour)> ColoursFrom(string xaml)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var colours = new Dictionary<string, string>();
            foreach (var e in XDocument.Parse(xaml).Root.Elements().Where(e => e.Name.LocalName == "SolidColorBrush"))
            {
                string key = (string)e.Attribute(x + "Key");
                string colour = (string)e.Attribute("Color");
                if (key != null && colour != null && !colour.StartsWith("{")) colours.TryAdd(key, colour);
            }
            return Map.Where(m => colours.ContainsKey(m.Roda))
                .Select(m => (m.Mine, (Color)ColorConverter.ConvertFromString(colours[m.Roda])))
                .ToList();
        }

        /// <summary>What Roda-Look is drawn with, and what stands in where the theme has a picture (the wood themes).</summary>
        private static readonly (string Key, string InsteadOfPicture)[] LookKeys =
        {
            ("RodaBarText", null),
            ("RodaBarLine", null),
            ("RodaBarAmber", null),
            ("RodaAccent", null),
            ("SettingsTextBoxBackground", null),
            ("RodaBarMuted", null),
            ("RodaBarHoverLine", null),
            ("RodaBarPanel", null),
            ("RodaListHover", null),
            ("RodaListChosen", null),
            ("RodaBarRise", "SettingsButtonBackground"),
            ("MenuHeaderButtonRaised", "MenuItemHoverGradient"),
            ("MenuHeaderButtonSunken", "RodaBarActive"),
        };

        internal static List<(string Key, Brush Brush)> LookBrushesFrom(string xaml)
        {
            XName key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
            var entries = XDocument.Parse(xaml).Root.Elements().ToLookup(e => (string)e.Attribute(key));
            var brushes = new List<(string, Brush)>();
            foreach (var (name, insteadOfPicture) in LookKeys)
            {
                var entry = entries[name].FirstOrDefault();
                if (entry?.Name.LocalName == "ImageBrush") entry = entries[insteadOfPicture].FirstOrDefault();
                if (entry == null) continue;
                var brush = new XElement(entry);
                brush.Attribute(key).Remove();
                brushes.Add((name, (Brush)XamlReader.Parse(brush.ToString())));
            }
            return brushes;
        }

        private static string FindThemeFile(string name)
        {
            foreach (string dir in new[] { AppDomain.CurrentDomain.BaseDirectory, Path.Combine(LocalAppData, "Roda") })
            {
                try
                {
                    string p = Path.Combine(dir, "Themes", name + ".xaml");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        /// <summary>The Theme value of the first settings.json that has one, or null.</summary>
        public static string ReadThemeName()
        {
            // test only: RODAFIND_THEME = a theme's name (renders of both themes without touching settings.json)
            string forced = Environment.GetEnvironmentVariable("RODAFIND_THEME");
            if (!string.IsNullOrEmpty(forced)) return forced;
            foreach (string f in SettingsFiles())
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    string value = ThemeFromJson(File.ReadAllText(f));
                    if (value != null) return value;
                }
                catch { }
            }
            return null;
        }

        /// <summary>The "Theme" value in a settings.json text, or null.</summary>
        public static string ThemeFromJson(string json)
        {
            var m = Regex.Match(json ?? "", "\"Theme\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static IEnumerable<string> SettingsFiles()
        {
#if ALIQUID_PE
            string stick = FindStickRoot();
            if (stick != null) yield return Path.Combine(stick, "ianitorpe", "roda", "settings.json");
#endif
            yield return Path.Combine(LocalAppData, "Roda", "settings.json");
        }

        private static string FindStickRoot()
        {
            try
            {
                string sys = Environment.SystemDirectory;
                string sysLetter = string.IsNullOrEmpty(sys) ? "" : sys.Substring(0, 1).ToUpperInvariant();
                var drives = DriveInfo.GetDrives();
                var ordered = drives.Where(d => !d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                    .Concat(drives.Where(d => d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase)));
                foreach (var d in ordered)
                {
                    try
                    {
                        string letter = d.Name.Substring(0, 1).ToUpperInvariant();
                        if (letter == sysLetter || letter == "X") continue;
                        if (d.DriveType == DriveType.Network || d.DriveType == DriveType.CDRom || !d.IsReady) continue;
                        if (File.Exists(Path.Combine(d.Name, "ianitorpe", "stick.id")) || File.Exists(Path.Combine(d.Name, "w11ppi", "stick.id")))
                            return d.Name;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }
    }
}
