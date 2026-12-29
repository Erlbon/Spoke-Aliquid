// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Find/MainWindow.xaml.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Aliquid.Find
{
    public partial class MainWindow : Window
    {
#if ALIQUID_PE
        private static readonly bool IsPE = true;
#else
        private static readonly bool IsPE = false;
#endif
        /// <summary>Trial switch "--walk folder": search one folder by walking it (no administrator rights needed).</summary>
        internal static string WalkFolder;
        private const int WindowMaxResults = 5000;

        private ISearchSource _source;
        private readonly DispatcherTimer _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        private readonly DispatcherTimer _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private List<Row> _rows = new List<Row>();
        private readonly DispatcherTimer _wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private int _waited;
        private int _searchVersion;
        private string _driveLetters = "";
        private bool _wasSettled;
        private Task _asking = Task.CompletedTask;
        private bool _refreshing;
        private string _sortColumn;
        private bool _sortDescending;
        private GridViewColumnHeader _sortHeader;
        private SearchResult _lastResult;
        private readonly string _keptFile;
        private readonly string _editing;     // the kept search being changed: the button writes it back under its name
        private readonly string _keptDrive;   // stays chosen while it is not there, or the search would ask all drives

        /// <param name="keptFile">Where the kept searches are; null when the window was not started by Roda's desktop.</param>
        /// <param name="search">The kept search to open with.</param>
        public MainWindow(string query, string keptFile, string search, bool edit)
        {
            InitializeComponent();
            FindTheme.MatchTitleBar(this);
            _keptFile = keptFile;

            SizeBox.ItemsSource = Filters.Sizes();
            SizeBox.SelectedIndex = 0;
            AgeBox.ItemsSource = Filters.Ages();
            AgeBox.SelectedIndex = 0;
            DriveBox.ItemsSource = new List<Choice<string>> { new Choice<string>("All drives", "") };
            DriveBox.SelectedIndex = 0;

            KeptSearch asked = search == null ? null : KeptSearches.Find(ReadKept(), search);
            if (asked != null)
            {
                Title = asked.Name + " - Find files";
                query = asked.Text;
                SizeBox.SelectedIndex = Math.Max(0, Filters.Sizes().FindIndex(c => c.Value == (asked.MinSize, asked.MaxSize)));
                AgeBox.SelectedIndex = Math.Max(0, Filters.Ages().FindIndex(c => c.Value == asked.Days));
                if (asked.Drive.Length > 0)
                {
                    _keptDrive = asked.Drive;
                    DriveBox.ItemsSource = new List<Choice<string>> { new Choice<string>("All drives", ""), new Choice<string>(_keptDrive + ":", _keptDrive) };
                    DriveBox.SelectedIndex = 1;
                }
                if (edit)
                {
                    _editing = asked.Name;
                    KeepButton.Content = "Save this search";
                }
            }
            if (_keptFile != null) KeepButton.Visibility = Visibility.Visible;

            if (IsPE)
            {
                DeletedBox.Visibility = Visibility.Visible;   // 829B
                CopyText.Text = "Copy to stick";              // 830A
            }
            else
            {
                CopyText.Text = "Copy to...";                 // 826A
            }

            _debounce.Tick += (s, e) => { _debounce.Stop(); RunSearch(); };
            _poll.Tick += async (s, e) => await RefreshDrivesAsync();
            _wait.Tick += (s, e) => ShowWait(_waited + 1);

            Loaded += async (s, e) =>
            {
                _wait.Start();
                if (!string.IsNullOrWhiteSpace(query))
                {
                    QueryBox.Text = query;
                    QueryBox.CaretIndex = query.Length;
                }
                QueryBox.Focus();
                await ConnectSourceAsync();
                _debounce.Start();   // a kept search may have no words, only a size or an age
                await RefreshDrivesAsync();
                _poll.Start();
            };
            Closed += (s, e) => _source?.Dispose();
        }

        private async Task ConnectSourceAsync()
        {
            if (WalkFolder != null)
            {
                _source = new WalkSource(WalkFolder);
                return;
            }
            if (IsPE)
            {
                _source = new LocalSource(keepDeleted: true);
                return;
            }
            if (await Task.Run(SearchPipe.HostRunning))
            {
                _source = new PipeSource();
                TurnOffButton.Visibility = Visibility.Visible;
            }
            else if (HostControl.CanReadVolumes)
            {
                _source = new LocalSource(keepDeleted: false); // an elevated window can read the drives itself
            }
            else
            {
                _source = new PipeSource();
                OffPanel.Visibility = Visibility.Visible;
            }
        }

        // ------------------------------------------------------------------ drives

        private async Task RefreshDrivesAsync()
        {
            if (_source == null || _refreshing) return;
            _refreshing = true;
            var source = _source;
            List<DriveStatus> drives;
            try { drives = await Task.Run(source.Drives); } // the pipe connect can take 400 ms: not on the UI thread
            finally { _refreshing = false; }
            if (source != _source) return;
            if (source is PipeSource && !source.Available)
            {
                OffPanel.Visibility = Visibility.Visible;
                TurnOffButton.Visibility = Visibility.Collapsed;
                DriveLine.Text = "";
                _poll.Interval = TimeSpan.FromMilliseconds(3000);
                return;
            }
            if (source is PipeSource)
            {
                OffPanel.Visibility = Visibility.Collapsed;
                TurnOffButton.Visibility = Visibility.Visible;
            }

            string letters = string.Concat(drives.Select(d => d.Letter));
            if (letters != _driveLetters)
            {
                _driveLetters = letters;
                _wasSettled = false;   // a drive came or went: search again
                string chosen = (DriveBox.SelectedItem as Choice<string>)?.Value ?? "";
                var items = new List<Choice<string>> { new Choice<string>("All drives", "") };
                items.AddRange(drives.Where(d => d.State != DriveState.Locked).Select(d => new Choice<string>(d.Display, d.Letter.ToString())));
                if (chosen.Length > 0 && chosen == _keptDrive && !items.Exists(i => i.Value == chosen)) items.Add(new Choice<string>(chosen + ": (not here now)", chosen));
                DriveBox.ItemsSource = items;
                DriveBox.SelectedItem = items.FirstOrDefault(i => i.Value == chosen) ?? items[0];
            }

            DriveLine.Text = string.Join("     ", drives.Select(DriveText));
            bool settled = drives.All(d => d.State != DriveState.Waiting && d.State != DriveState.Loading);
            if (settled && !_wasSettled) RunSearch(); // drives finished loading: search again with everything
            _wasSettled = settled;
            _poll.Interval = TimeSpan.FromMilliseconds(settled ? 3000 : 500);
        }

        private static string DriveText(DriveStatus d)
        {
            switch (d.State)
            {
                case DriveState.Loading:
                    return d.Method == "walk" || d.Progress <= 0
                        ? $"{d.Letter}: reading..."
                        : $"{d.Letter}: reading {(int)(d.Progress * 100)}%";
                case DriveState.Ready:
                    string how = d.Method == "walk" ? " (read folder by folder)" : "";
                    string note = string.IsNullOrEmpty(d.Message) ? "" : " - " + d.Message;
                    return $"{d.Letter}: {d.Entries:N0} files and folders{how}{note}";
                case DriveState.Locked:
                    return $"{d.Letter}: locked (BitLocker) or unreadable";
                case DriveState.Failed:
                    return $"{d.Letter}: could not be read ({d.Message})";
                default:
                    return $"{d.Letter}: waiting";
            }
        }

        // ------------------------------------------------------------------ searching

        private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            KeepNote.Text = "";
            _debounce.Stop();
            _debounce.Start();
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            KeepNote.Text = "";
            _debounce.Stop();
            _debounce.Start();
        }

        private SearchQuery BuildQuery()
        {
            var q = new SearchQuery
            {
                Text = QueryBox.Text ?? "",
                Drives = (DriveBox.SelectedItem as Choice<string>)?.Value,
                IncludeDeleted = IsPE && DeletedBox.IsChecked == true,
                MaxResults = WindowMaxResults
            };
            if (SizeBox.SelectedItem is Choice<(long? Min, long? Max)> size)
            {
                q.MinSize = size.Value.Min;
                q.MaxSize = size.Value.Max;
            }
            if (AgeBox.SelectedItem is Choice<int> age) Filters.ApplyAge(q, age.Value);
            return q;
        }

        private void RunSearch()
        {
            if (_source == null) return;
            var q = BuildQuery();
            int version = Interlocked.Increment(ref _searchVersion);
            var source = _source;
            _wait.Start();
            // one at a time: the helper has three places, and a slow answer to each letter would fill them
            var asked = _asking.ContinueWith(_ => version == Volatile.Read(ref _searchVersion) ? source.Search(q) : null, TaskScheduler.Default);
            _asking = asked;
            asked.ContinueWith(t =>
            {
                if (version != _searchVersion) return;
                _wait.Stop();
                ShowWait(0);
                if (t.IsFaulted)
                {
                    CountLine.Text = "Search failed: " + t.Exception?.GetBaseException().Message;
                    return;
                }
                _lastResult = t.Result;
                _rows = t.Result?.Hits.Select(h => new Row(h)).ToList() ?? new List<Row>();
                foreach (var r in _rows) r.PropertyChanged += Row_PropertyChanged;
                ApplySort();
                AllBox.IsChecked = false;
                UpdateCount();
                if (_lastResult == null && OffPanel.Visibility != Visibility.Visible)
                {
                    CountLine.Text = "The file search did not answer. This window tries again by itself.";
                    _wasSettled = false;   // the next look at the drives searches again
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void QueryBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if ((e.Key == Key.Down || e.Key == Key.Enter) && List.Items.Count > 0)
            {
                List.SelectedIndex = 0;
                (List.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                QueryBox.Clear();
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ kept searches (Roda's 4256A)

        private List<KeptSearch> ReadKept()
        {
            try { return KeptSearches.Read(_keptFile); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException)
            {
                KeepNote.Text = "Your kept searches could not be read.";
                return new List<KeptSearch>();
            }
        }

        private void Keep_Click(object sender, RoutedEventArgs e)
        {
            string name = _editing;
            if (name == null)
            {
                var ask = new KeepWindow(ReadKept()) { Owner = this };
                if (ask.ShowDialog() != true) return;
                name = ask.ChosenName;
            }
            var size = (Choice<(long? Min, long? Max)>)SizeBox.SelectedItem;
            try
            {
                KeptSearches.Keep(_keptFile, new KeptSearch
                {
                    Name = name, Text = QueryBox.Text, Drive = ((Choice<string>)DriveBox.SelectedItem).Value,
                    MinSize = size.Value.Min, MaxSize = size.Value.Max, Days = ((Choice<int>)AgeBox.SelectedItem).Value,
                });
                KeepNote.Text = _editing == null ? "Kept. It is in the Files menu." : "Saved.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException)
            {
                Message("The search was not kept: " + ex.Message);   // a damaged file is left as it is, not written over
            }
        }

        // ------------------------------------------------------------------ list

        private void Header_Click(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is GridViewColumnHeader header) || !(header.Column?.Header is string name)) return;
            if (header.Role == GridViewColumnHeaderRole.Padding) return;
            if (_sortColumn == name) _sortDescending = !_sortDescending;
            else
            {
                _sortColumn = name;
                _sortDescending = name == "Size" || name == "Changed"; // biggest and newest first
            }
            // the arrow on the sorted column only (App.xaml's header template reads Tag)
            if (_sortHeader != null && _sortHeader != header) _sortHeader.Tag = null;
            _sortHeader = header;
            header.Tag = _sortDescending ? "desc" : "asc";
            ApplySort();
        }

        private void ApplySort()
        {
            IEnumerable<Row> rows = _rows;
            Func<Row, object> key = _sortColumn switch
            {
                "Name" => r => r.Name,
                "Folder" => r => r.Folder,
                "Size" => r => r.Size,
                "Changed" => r => r.Modified,
                _ => null
            };
            if (key != null)
            {
                rows = _sortDescending
                    ? rows.OrderByDescending(key, Comparer<object>.Create(CompareKeys))
                    : rows.OrderBy(key, Comparer<object>.Create(CompareKeys));
            }
            List.ItemsSource = rows.ToList();
        }

        private static int CompareKeys(object a, object b) => a is string sa && b is string sb
            ? string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase)
            : Comparer<object>.Default.Compare(a, b);

        private void Row_PropertyChanged(object sender, PropertyChangedEventArgs e) => UpdateCount();

        private IEnumerable<Row> Chosen() => _rows.Where(r => r.Chosen);

        /// <summary>The rows a button acts on: the ticked ones, or else the selected ones.</summary>
        private List<Row> Targets()
        {
            var chosen = Chosen().ToList();
            return chosen.Count > 0 ? chosen : List.SelectedItems.Cast<Row>().Where(r => r.CanChoose).ToList();
        }

        /// <summary>From the first second on: a wheel and the time over the empty list. 0 takes them away.</summary>
        private void ShowWait(int seconds)
        {
            _waited = seconds;
            bool on = seconds > 0;
            WaitTime.Text = $"{seconds / 60}:{seconds % 60:00}";   // as in Roda's own search
            WaitTurn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, on ? new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) : null);
            WaitPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            List.Visibility = on ? Visibility.Hidden : Visibility.Visible;
            if (on) CountLine.Text = "Searching...";
        }

        private void UpdateCount()
        {
            var r = _lastResult;
            var asked = BuildQuery();
            bool asks = !string.IsNullOrWhiteSpace(asked.Text) || asked.MinSize.HasValue || asked.MaxSize.HasValue || asked.ChangedAfterUtc.HasValue || asked.ChangedBeforeUtc.HasValue;
            KeepButton.IsEnabled = asks;
            if (r == null || !asks && r.TotalMatches == 0)
            {
                CountLine.Text = "Type part of a name. Words can come in any order.";
            }
            else if (_keptDrive != null && asked.Drives == _keptDrive && !_driveLetters.Contains(_keptDrive))
            {
                CountLine.Text = $"{_keptDrive}: is not here now, so its files are not shown.";
            }
            else
            {
                string shown = r.TotalMatches > r.Hits.Count ? $"{r.Hits.Count:N0} shown of {r.TotalMatches:N0} found" : $"{r.TotalMatches:N0} found";
                var chosen = Chosen().ToList();
                string pick = chosen.Count > 0
                    ? $", {chosen.Count:N0} ticked ({SizeText.Format(chosen.Where(c => !c.IsDirectory).Sum(c => c.Hit.Size))}{(chosen.Any(c => c.IsDirectory) ? " + folders" : "")})"
                    : "";
                // the helper still counts the files of a drive that was taken out after it started
                string gone = asked.Drives == "" && _driveLetters != ""
                    ? string.Join(", ", r.Drives.Where(d => d.State == DriveState.Ready && !_driveLetters.Contains(d.Letter)).Select(d => d.Letter + ":"))
                    : "";
                CountLine.Text = $"{shown} in {r.ElapsedMs / 1000:0.00} s{pick}" + (gone == "" ? "" : $". Not here now: {gone}");
            }
            var targets = Targets();
            CopyButton.IsEnabled = targets.Count > 0;
            OpenButton.IsEnabled = targets.Count == 1;
            FolderButton.IsEnabled = targets.Count >= 1 || List.SelectedItems.Count == 1;
        }

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCount();

        private void AllBox_Click(object sender, RoutedEventArgs e)
        {
            bool on = AllBox.IsChecked == true;
            foreach (var r in _rows) r.Chosen = on;
        }

        private void List_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space)
            {
                var selected = List.SelectedItems.Cast<Row>().ToList();
                bool on = selected.Any(r => !r.Chosen);
                foreach (var r in selected) r.Chosen = on;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && List.SelectedItem is Row row)
            {
                OpenRow(row);
                e.Handled = true;
            }
        }

        private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (List.SelectedItem is Row row) OpenRow(row);
        }

        // ------------------------------------------------------------------ buttons

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            var t = Targets();
            if (t.Count == 1) OpenRow(t[0]);
        }

        private void OpenRow(Row row)
        {
            if (row.IsDeleted) return;
            try
            {
                Process.Start(new ProcessStartInfo(row.Hit.FullPath) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Message("This file cannot be opened here: " + ex.Message);
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            var row = Targets().FirstOrDefault() ?? List.SelectedItem as Row;
            if (row == null) return;
            string folder = row.Hit.Folder;
            try
            {
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (File.Exists(explorer) && !row.IsDeleted)
                {
                    var psi = new ProcessStartInfo(explorer) { UseShellExecute = false };
                    psi.ArgumentList.Add("/select," + row.Hit.FullPath);
                    Process.Start(psi)?.Dispose();
                }
                else
                {
                    Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
                }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                Message("No file manager could open the folder. It is:\n" + folder);
            }
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            var hits = Targets().Select(r => r.Hit).ToList();
            if (hits.Count == 0) return;
            string folder = null;
            if (!IsPE)
            {
                using var dialog = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = "Copy the chosen files to this folder",
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = true
                };
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                folder = dialog.SelectedPath;
            }
            var window = new CopyWindow(hits, IsPE, folder) { Owner = this };
            window.ShowDialog();
        }

        private async void TurnOn_Click(object sender, RoutedEventArgs e)
        {
            if (HostControl.Roda == null)
            {
                Message("Type a file's name in Roda's search box, then choose \"Fast file search is off - Turn on\". This Roda is too old for this button.");
                return;
            }
            var button = (Button)sender;
            button.IsEnabled = false;
            Cursor = Cursors.Wait;
            var (on, problem) = await Task.Run(HostControl.TurnOn);
            Cursor = null;
            button.IsEnabled = true;
            if (!on)
            {
                Message(problem.Length == 0 ? "Fast file search is still off. The helper needs administrator rights." : "Fast file search is still off: " + problem);
                return;
            }
            _source?.Dispose();
            _source = new PipeSource();
            OffPanel.Visibility = Visibility.Collapsed;
            TurnOffButton.Visibility = Visibility.Visible;
            _wasSettled = false;
            _poll.Interval = TimeSpan.FromMilliseconds(500);
            await RefreshDrivesAsync();
        }

        private async void TurnOff_Click(object sender, RoutedEventArgs e)
        {
            var answer = MessageBox.Show(this, "Turn fast file search off? The helper stops now and no longer starts when you sign in. Roda's search box then finds programs only.",
                "Find files", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            TurnOffButton.IsEnabled = false;
            Cursor = Cursors.Wait;
            bool ok = await Task.Run(HostControl.TurnOff);
            Cursor = null;
            TurnOffButton.IsEnabled = true;
            if (!ok)
            {
                Message("Fast file search is still on. Try again, and allow administrator rights when Windows asks.");
                return;
            }
            TurnOffButton.Visibility = Visibility.Collapsed;
            OffPanel.Visibility = Visibility.Visible;
            _rows = new List<Row>();
            List.ItemsSource = null;
        }

        private void Message(string text) => MessageBox.Show(this, text, "Find files", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
