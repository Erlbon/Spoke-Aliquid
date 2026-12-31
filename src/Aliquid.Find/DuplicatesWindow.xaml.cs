// Spoke-Aliquid addition (16 Dec 2026, Roda cards 3290B-3296A): the "Find duplicates" window. Opened by Roda with
// RodaFind.exe --duplicates --czkawka <czkawka_cli.exe> --work <folder> [--drive X:\]; Roda fetches czkawka first
// (3291B). It looks as soon as it opens, and again on each tab.
using Aliquid.Engine;
using Roda.Common;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Aliquid.Find
{
    public partial class DuplicatesWindow : Window
    {
        private readonly string _czkawka;
        private readonly string _drive;
        private readonly string _work;
        private readonly ObservableCollection<DuplicateRow> _rows = new ObservableCollection<DuplicateRow>();
        private Finder _finder = Finder.Duplicates;
        private List<string> _folders;
        private CancellationTokenSource _looking;
        private bool _removing;

        public DuplicatesWindow(string czkawka, string drive, string work)
        {
            InitializeComponent();
            _czkawka = czkawka;
            _drive = drive;
            _work = work;
            if (drive != null) Title = $"Find duplicates on {drive.Substring(0, 2)}";
            _folders = (drive == null ? Remembered() : null) ?? DuplicateFolders.Default(drive).ToList();
            List.ItemsSource = _rows;
            ShowTabs();
            ShowFolders();
            UpdateCount();
            Loaded += async (s, e) =>
            {
                if (File.Exists(_czkawka)) await LookAsync();
                else
                {
                    LookButton.IsEnabled = false;
                    StatusLine.Text = "czkawka, which finds the duplicates, is not on this PC. Open Find duplicates from the Roda menu, and Roda gets it first.";
                }
            };
            Closed += (s, e) => _looking?.Cancel();
        }

        // ---- folders (3296A) ---------------------------------------------------------------------------------------------

        private string FoldersFile => Path.Combine(_work, "folders.txt");

        /// <summary>The folders picked with Change... last time (the Roda menu's window only); null when none.</summary>
        private List<string> Remembered()
        {
            try
            {
                if (!File.Exists(FoldersFile)) return null;
                var folders = File.ReadAllLines(FoldersFile).Where(Directory.Exists).ToList();
                return folders.Count > 0 ? folders : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        private void SetFolders(IEnumerable<string> folders)
        {
            _folders = folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            ShowFolders();
            if (_drive == null)
            {
                try
                {
                    Directory.CreateDirectory(_work);
                    File.WriteAllLines(FoldersFile, _folders);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    StatusLine.Text = $"These folders could not be remembered for next time: {ex.Message}";
                }
            }
        }

        private void ShowFolders()
        {
            FoldersLine.Text = _folders.Count == 0 ? "Search in: no folders yet. Add a folder with Change..." : "Search in: " + string.Join(", ", _folders.Select(Shown));
            FoldersLine.ToolTip = string.Join(Environment.NewLine, _folders);
            LookButton.IsEnabled = _folders.Count > 0 && File.Exists(_czkawka);
        }

        private static string Shown(string folder) => Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder;

        private void Change_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ChangeButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (string folder in _folders)
            {
                var item = new MenuItem { Header = $"Leave out {folder}" };
                item.Click += (s, a) => SetFolders(_folders.Where(f => f != folder));
                menu.Items.Add(item);
            }
            if (_folders.Count > 0) menu.Items.Add(new Separator());
            var add = new MenuItem { Header = "Add a folder or drive..." };
            add.Click += (s, a) =>
            {
                using var dialog = new System.Windows.Forms.FolderBrowserDialog { Multiselect = true, Description = RodaLanguage.Text("Folders and drives to search") };
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) SetFolders(_folders.Concat(dialog.SelectedPaths));
            };
            menu.Items.Add(add);
            var mine = new MenuItem { Header = "Your own folders" };
            mine.Click += (s, a) => SetFolders(DuplicateFolders.Default(_drive));
            menu.Items.Add(mine);
            menu.IsOpen = true;
        }

        // ---- looking -------------------------------------------------------------------------------------------------

        private void ShowTabs()
        {
            foreach (var tab in new[] { DuplicatesTab, EmptyTab, BrokenTab })
                tab.Tag = (string)tab.CommandParameter == _finder.ToString() ? "sel" : null;
            var groups = CollectionViewSource.GetDefaultView(_rows).GroupDescriptions;
            groups.Clear();
            if (_finder == Finder.Duplicates) groups.Add(new PropertyGroupDescription(nameof(DuplicateRow.Group)));
        }

        private async void Tab_Click(object sender, RoutedEventArgs e)
        {
            var picked = Enum.Parse<Finder>((string)((Button)sender).Tag);
            if (picked == _finder && _looking != null) return;
            _looking?.Cancel();
            _finder = picked;
            ShowTabs();
            if (LookButton.IsEnabled) await LookAsync();
        }

        private async void Look_Click(object sender, RoutedEventArgs e)
        {
            if (_looking != null) _looking.Cancel();
            else await LookAsync();
        }

        private string What => _finder switch { Finder.Duplicates => "duplicates", Finder.EmptyFolders => "empty folders", _ => "broken files" };

        private async Task LookAsync()
        {
            _rows.Clear();
            UpdateCount();
            using var looking = _looking = new CancellationTokenSource();
            LookText.Text = "Stop";
            ChangeButton.IsEnabled = false;
            StatusLine.Text = $"Searching for {What}... The search moves no files.";
            try
            {
                Fill(await Czkawka.RunAsync(_czkawka, _finder, _folders, DuplicateFolders.LeaveOut(_folders), _work, looking.Token));
            }
            catch (OperationCanceledException)
            {
                if (_looking == looking) StatusLine.Text = "Stopped."; // not when a tab click has already started the next look
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is JsonException || ex is Win32Exception
                                       || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                StatusLine.Text = $"The search for {What} failed: {ex.Message}";
            }
            finally
            {
                if (_looking == looking)   // not when a tab click has already started the next look
                {
                    _looking = null;
                    LookText.Text = "Search";
                    ChangeButton.IsEnabled = true;
                    UpdateCount();
                }
            }
        }

        private void Fill(CzkawkaResult result)
        {
            switch (_finder)
            {
                case Finder.Duplicates:
                    // Two paths to the same file (overlapping folders, a junction, a hard link) are not two copies: drop
                    // the repeats first so removing the ticked one can never take the "kept" copy's only file with it.
                    var groups = DuplicateGroups.MergeSameFile(result.Groups, FileIdentity.Of);
                    int n = 0;
                    foreach (var group in groups)
                    {
                        string key = RodaLanguage.Text($"{++n}. {Path.GetFileName(group[0].Path)} · {group.Count} copies · {SizeText.Format(group[0].Size)} each");
                        // 3295B: every copy but the oldest starts ticked; the groups come oldest first
                        for (int i = 0; i < group.Count; i++) _rows.Add(new DuplicateRow(group[i], key, i > 0));
                    }
                    long freed = groups.Sum(g => g[0].Size * (g.Count - 1));
                    StatusLine.Text = groups.Count == 0 ? "No duplicates found." : $"{groups.Count:N0} {(groups.Count == 1 ? "file has" : "files have")} copies; you can free {SizeText.Format(freed)}. Every copy except the oldest is ticked: check the list before you move the files.";
                    break;
                case Finder.EmptyFolders:
                    foreach (string folder in result.EmptyFolders) _rows.Add(new DuplicateRow(new FoundFile(folder, 0, DateTime.MinValue), null, false));
                    StatusLine.Text = result.EmptyFolders.Count == 0 ? "No empty folders found." : $"{result.EmptyFolders.Count:N0} empty {(result.EmptyFolders.Count == 1 ? "folder" : "folders")}.";
                    break;
                default:
                    foreach (var broken in result.Broken) _rows.Add(new DuplicateRow(broken.File, null, false) { Note = RodaLanguage.Text(broken.Reason) });
                    StatusLine.Text = result.Broken.Count == 0 ? "No broken files found." : $"{result.Broken.Count:N0} {(result.Broken.Count == 1 ? "file does" : "files do")} not open. The note says what is wrong.";
                    break;
            }
        }

        // ---- ticks and removing (3294A) --------------------------------------------------------------------------------

        private void Tick_Click(object sender, RoutedEventArgs e) => UpdateCount();

        private void AllBox_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows) row.Ticked = AllBox.IsChecked == true;
            UpdateCount();
        }

        private void UpdateCount()
        {
            var ticked = _rows.Where(r => r.Ticked).ToList();
            long size = ticked.Sum(r => r.File.Size);
            CountLine.Text = _rows.Count == 0 ? "" : $"{_rows.Count:N0} rows, {ticked.Count:N0} ticked";
            RemoveText.Text = ticked.Count == 0 ? "Move to the Recycle Bin" : $"Move {ticked.Count:N0} to the Recycle Bin{(size > 0 ? $" ({SizeText.Format(size)})" : "")}";
            RemoveButton.IsEnabled = ticked.Count > 0 && _looking == null && !_removing;
        }

        private async void Remove_Click(object sender, RoutedEventArgs e)
        {
            int kept = 0;
            if (_finder == Finder.Duplicates) kept = DuplicateGroups.KeepOldest(_rows.GroupBy(r => r.Group), r => r.Ticked, r => r.Ticked = false);
            var ticked = _rows.Where(r => r.Ticked).ToList();
            _removing = true;
            foreach (var button in new[] { DuplicatesTab, EmptyTab, BrokenTab, LookButton, RemoveButton }) button.IsEnabled = false;
            StatusLine.Text = $"Moving {ticked.Count:N0} to the Recycle Bin...";
            IReadOnlyList<RemoveOutcome> outcomes;
            try { outcomes = await Task.Run(() => RecycleBinMover.Remove(ticked.Select(r => r.File.Path))); }
            finally
            {
                _removing = false;
                foreach (var tab in new[] { DuplicatesTab, EmptyTab, BrokenTab }) tab.IsEnabled = true;
                ShowFolders(); // sets the Look button as it was
            }
            long moved = 0;
            int left = 0, permanent = 0;
            for (int i = 0; i < ticked.Count; i++)
            {
                ticked[i].Ticked = false;
                if (outcomes[i].LeftBecause == null)
                {
                    if (outcomes[i].DeletedPermanently) permanent++;
                    else moved += ticked[i].File.Size;
                    _rows.Remove(ticked[i]);
                }
                else
                {
                    ticked[i].Note = RodaLanguage.Text(outcomes[i].LeftBecause);
                    left++;
                }
            }
            if (_finder == Finder.Duplicates)
                foreach (var alone in _rows.GroupBy(r => r.Group).Where(g => g.Count() == 1).Select(g => g.First()).ToList()) _rows.Remove(alone);
            int gone = ticked.Count - left - permanent;
            StatusLine.Text = $"{gone:N0} moved to the Recycle Bin{(moved > 0 ? $" ({SizeText.Format(moved)})" : "")}."
                + (permanent > 0 ? $" Windows deleted {permanent:N0} permanently: {(permanent == 1 ? "it is" : "they are")} not in the Recycle Bin." : "")
                + (left > 0 ? $" {left:N0} left where they were; the note says why." : "")
                + (kept > 0 ? $" Every copy was ticked in {kept:N0} {(kept == 1 ? "group" : "groups")}, so the oldest copy stayed." : "");
            UpdateCount();
        }

        // ---- opening -------------------------------------------------------------------------------------------------

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => FolderButton.IsEnabled = List.SelectedItem != null;

        private void OpenFolder_Click(object sender, RoutedEventArgs e) => ShowInExplorer();

        private void List_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowInExplorer();

        private void ShowInExplorer()
        {
            if (List.SelectedItem is not DuplicateRow row) return;
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add("/select," + row.File.Path);
            Process.Start(psi)?.Dispose();
        }
    }

    internal sealed class DuplicateRow : INotifyPropertyChanged
    {
        private bool _ticked;
        private string _note;

        public DuplicateRow(FoundFile file, string group, bool ticked)
        {
            File = file;
            Group = group;
            _ticked = ticked;
        }

        public FoundFile File { get; }
        public string Group { get; }
        public string Name => Path.GetFileName(File.Path.TrimEnd('\\'));
        public string Folder => Path.GetDirectoryName(File.Path.TrimEnd('\\'));
        public string SizeText => File.Size > 0 ? Aliquid.Engine.SizeText.Format(File.Size) : "";
        public string ModifiedText => File.Modified == DateTime.MinValue ? "" : File.Modified.ToString("dd.MM.yyyy HH:mm");

        public bool Ticked
        {
            get => _ticked;
            set { _ticked = value; Changed(nameof(Ticked)); }
        }

        public string Note
        {
            get => _note;
            set { _note = value; Changed(nameof(Note)); }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
