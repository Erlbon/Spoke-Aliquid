// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Find/App.xaml.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
using Roda.Common;
using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Aliquid.Find
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            RodaLanguage.Start(Resources);
            RodaErrors.Catch(this, "Aliquid", RodaLanguage.Norwegian);
            string query = null, themeFile = null, czkawka = null, drive = null, work = null, kept = null, search = null;
            for (int i = 0; i < e.Args.Length - 1; i++)
            {
                if (string.Equals(e.Args[i], "--query", StringComparison.OrdinalIgnoreCase)) query = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--theme-file", StringComparison.OrdinalIgnoreCase)) themeFile = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--walk", StringComparison.OrdinalIgnoreCase)) Find.MainWindow.WalkFolder = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--czkawka", StringComparison.OrdinalIgnoreCase)) czkawka = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--drive", StringComparison.OrdinalIgnoreCase)) drive = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--work", StringComparison.OrdinalIgnoreCase)) work = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--kept", StringComparison.OrdinalIgnoreCase)) kept = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--search", StringComparison.OrdinalIgnoreCase)) search = e.Args[i + 1];
                if (string.Equals(e.Args[i], "--roda", StringComparison.OrdinalIgnoreCase)) HostControl.Roda = e.Args[i + 1];
            }
            FindTheme.Apply(Resources, themeFile);   // 858B/859A: Roda's theme, once, before the first window
            // 16 Dec 2026, Roda 3292A: the duplicates window, from the same program
            Window window = Array.Exists(e.Args, a => string.Equals(a, "--duplicates", StringComparison.OrdinalIgnoreCase))
                ? new DuplicatesWindow(czkawka ?? "", drive, work ?? Path.Combine(Path.GetTempPath(), "Aliquid-duplicates"))
                : new MainWindow(query, kept, search, Array.Exists(e.Args, a => string.Equals(a, "--edit", StringComparison.OrdinalIgnoreCase)));
            FitToWorkArea(window);
            WindowPlace.Remember(window, "Aliquid", window is DuplicatesWindow ? "duplicates" : "window");
#if !ALIQUID_PE   // no web browser there
            RodaAbout.AddTo(window, "Aliquid", "ali·quid", "pronoun, Latin: something", "something, anything.",
                "a program that finds files and folders by name as you type, and duplicate files, empty folders and broken files. Searching does not change your files. It copies only the files you choose, and moves only the ones you tick to the Recycle Bin. It does not go online itself. Roda downloads its extra parts when you turn on fast file search or look for duplicates.",
                BitmapFrame.Create(new Uri("pack://application:,,,/Find.ico")), RodaLanguage.Norwegian,
                ("Built with ", null), (".NET 10", "https://dotnet.microsoft.com/"), (" and ", null), ("WPF", "https://github.com/dotnet/wpf"), (". Duplicates are found by ", null), ("czkawka", "https://github.com/qarmin/czkawka"), (", an extra download.", null));
#endif
            MainWindow = window;
            window.Show();
        }

        /// <summary>
        /// Roda change (3 Dec 2026, Erlend in the PE at 1024 x 768): the window is 1100 wide, so centred on a small screen
        /// its left edge and title were off the screen. Shrink it to the free area (not below its minimum size), then centre.
        /// </summary>
        private static void FitToWorkArea(Window window)
        {
            var area = SystemParameters.WorkArea;
            window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, area.Width - 16));
            window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, area.Height - 16));
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = area.Left + Math.Max(0, (area.Width - window.Width) / 2);
            window.Top = area.Top + Math.Max(0, (area.Height - window.Height) / 2);
        }
    }
}
