// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Find/FindTheme.cs); the dates and cards below are Roda's.
// Roda addition (3 Dec 2026, Erlend's 858B/859A). Licensed under the Apache License 2.0, like the rest of this tree.
// The windows follow the theme picked in Roda Settings, like Roda's own. Roda passes the theme's file (--theme-file, 22 Dec 2026).
// Started by anything else, the program reads the theme's name from Roda's settings and looks for that file itself
// (Themes\<name>.xaml beside RodaFind.exe, which sits beside Roda.exe, or %LOCALAPPDATA%\Roda\Themes). The colours are Roda-Look's
// Metal Light or Dark, and on top of them those of the theme's file. Without Roda, Windows decides between the two.
// Read once when the window opens (859A): no live repaint.
// In RodaPE the settings are on the stick, <stick>\ianitorpe\roda\settings.json, the copy that survives a reboot. The stick is
// a ready, non-network, non-CD drive holding \ianitorpe\stick.id or \w11ppi\stick.id, never X: or the system drive, C: last.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using Roda.Common;

namespace Aliquid.Find
{
    internal static class FindTheme
    {
        /// <param name="file">The theme file Roda named; null to look for Roda's theme here.</param>
        public static void Apply(ResourceDictionary target, string file)
        {
            string name = file == null ? ReadThemeName() : Path.GetFileNameWithoutExtension(file);
            target.MergedDictionaries.Add(RodaSettings.Colours(name == null ? RodaSettings.WindowsIsDark : !ThemeNames.IsLight(name)));
            if (name == null) return;
            try
            {
                file ??= FindThemeFile(ThemeNames.ToDisplay(name));
                if (file == null) return;
                foreach (var (key, brush) in BrushesFrom(File.ReadAllText(file))) target[key] = brush;
            }
            catch
            {
                // a theme that cannot be read leaves the window in Metal Light or Dark
            }
        }

        /// <summary>Windows draws the title bar, and white unless it is asked for a dark one.</summary>
        public static void MatchTitleBar(Window window) => window.SourceInitialized += (s, e) =>
            RodaTitleBar.Match(window, IsDark(((SolidColorBrush)window.Background).Color));

        internal static bool IsDark(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;

        /// <summary>What Roda-Look is drawn with, and what stands in where the theme has a picture (the wood themes).</summary>
        private static readonly (string Key, string InsteadOfPicture)[] LookKeys =
        {
            ("SettingsContentBackground", null),
            ("SettingsWindowBackground", null),
            ("RodaBarAttention", null),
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

        /// <summary>
        /// Read as XML, not loaded as a ResourceDictionary: Light and Metal Light also hold BitmapImages in Roda's own assembly
        /// (pack://application:,,,/Roda;component/...), which RodaFind cannot load, and one of those failed the whole file,
        /// so the light themes kept the dark colours.
        /// </summary>
        internal static List<(string Key, Brush Brush)> BrushesFrom(string xaml)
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

        /// <summary>The theme's name in Roda's settings; null without Roda.</summary>
        private static string ReadThemeName()
        {
            // test only: RODAFIND_THEME = a theme's name (renders of both themes without touching settings.json)
            string forced = Environment.GetEnvironmentVariable("RODAFIND_THEME");
            if (!string.IsNullOrEmpty(forced)) return forced;
#if ALIQUID_PE
            string stick = FindStickRoot();
            string onStick = stick == null ? null : Path.Combine(stick, "ianitorpe", "roda", "settings.json");
            if (File.Exists(onStick)) RodaSettings.SettingsFile = onStick;
            return RodaSettings.Saved("Theme") ?? ThemeNames.Dark;   // Ianitor's own look
#else
            return RodaSettings.Saved("Theme");
#endif
        }

#if ALIQUID_PE
        private static string FindStickRoot()        {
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
#endif
    }
}
