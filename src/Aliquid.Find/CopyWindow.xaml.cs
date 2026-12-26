// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Find/CopyWindow.xaml.cs); the dates and cards below are Roda's.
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

namespace Aliquid.Find
{
    /// <summary>
    /// The copy box. RodaPE (830A): pick the stick, files go to "Found files\date time\C\path..." at its root.
    /// Desktop (826A): into the folder chosen before, flat (folders keep their tree). Unreadable files are skipped and
    /// listed in copy-log.txt; Stop ends it after the current piece.
    /// </summary>
    public partial class CopyWindow : Window
    {
        private readonly List<SearchHit> _hits;
        private readonly bool _toStick;
        private readonly string _fixedFolder;
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private CopyPlan _plan;
        private string _runFolder;
        private string _planText;
        private bool _running;

        internal CopyWindow(List<SearchHit> hits, bool toStick, string folder)
        {
            InitializeComponent();
            FindTheme.MatchTitleBar(this);
            _hits = hits;
            _toStick = toStick;
            _fixedFolder = folder;

            if (_toStick)
            {
                var sticks = DriveCatalog.CopyTargets()
                    .Where(d => _hits.All(h => char.ToUpperInvariant(h.Drive) != d.Letter)) // never onto the disk being rescued
                    .Select(d => new Choice<DriveStatus>($"{d.Letter}: {d.Label} ({SizeText.Format(d.TotalBytes)} free) {d.Format}", d))
                    .ToList();
                StickBox.ItemsSource = sticks;
                if (sticks.Count > 0) StickBox.SelectedIndex = 0;
                else IntoText.Text = "No stick found. Put in a USB stick and open this box again.";
            }
            else
            {
                TargetRow.Visibility = Visibility.Collapsed;
                IntoText.Text = _fixedFolder;
            }

            Loaded += async (s, e) => await PlanAsync();
            Closing += (s, e) =>
            {
                _cancel.Cancel();                 // also ends a plan that is still being counted
                if (_running) e.Cancel = true;
            };
        }

        private async Task PlanAsync()
        {
            try
            {
                _plan = await Task.Run(() => CopyService.Plan(_hits, keepPath: _toStick, _cancel.Token));
            }
            catch (OperationCanceledException) { return; }
            string unlisted = _plan.Unlistable.Count > 0 ? $" {_plan.Unlistable.Count} folder(s) below could not be opened." : "";
            _planText = $"{_plan.Items.Count:N0} {Files(_plan.Items.Count)}, {SizeText.Format(_plan.TotalBytes)}.{unlisted}";
            PlanText.Text = _planText;
            GoText.Text = $"Copy {_plan.Items.Count:N0} {Files(_plan.Items.Count)} ({SizeText.Format(_plan.TotalBytes)})";
            UpdateInto();
        }

        private void StickBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateInto();

        private string TargetRoot()
        {
            if (!_toStick) return _fixedFolder;
            return StickBox.SelectedItem is Choice<DriveStatus> c ? c.Value.Letter + @":\" : null;
        }

        private void UpdateInto()
        {
            string root = TargetRoot();
            if (root == null) { GoButton.IsEnabled = false; return; }
            if (_toStick)
            {
                _runFolder = CopyService.NewRunFolder(root, DateTime.Now);
                string first = _plan?.Items.FirstOrDefault()?.Relative;
                IntoText.Text = first == null ? _runFolder + @"\" : Path.Combine(_runFolder, Path.GetDirectoryName(first) ?? "") + @"\";
                if (StickBox.SelectedItem is Choice<DriveStatus> c && _plan != null && _plan.TotalBytes > c.Value.TotalBytes)
                {
                    PlanText.Text = _planText + "  Not enough free space on this stick.";
                    GoButton.IsEnabled = false;
                    return;
                }
                if (_plan != null) PlanText.Text = _planText;
            }
            else
            {
                _runFolder = _fixedFolder;
            }
            GoButton.IsEnabled = _plan != null && _plan.Items.Count > 0;
        }

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_plan == null || _runFolder == null) return;
            _running = true;
            GoButton.IsEnabled = false;
            StickBox.IsEnabled = false;
            CancelText.Text = "Stop";
            CancelIcon.Data = (System.Windows.Media.Geometry)FindResource("IconStop");
            Bar.Visibility = Visibility.Visible;
            long total = Math.Max(1, _plan.TotalBytes);
            var progress = new Progress<(long Done, string File)>(p =>
            {
                Bar.Value = (double)p.Done / total;
                NowText.Text = p.File;
            });
            IProgress<(long, string)> report = progress;
            CopyReport result;
            try
            {
                result = await Task.Run(() => CopyService.Copy(_plan, _runFolder, (d, f) => report.Report((d, f)), _cancel.Token));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _running = false;
                PlanText.Text = "The copy could not start: " + ex.Message;
                CancelText.Text = "Close";
                return;
            }
            _running = false;
            Bar.Value = 1;
            NowText.Text = "";
            string failed = result.Failed.Count > 0 ? $" {result.Failed.Count:N0} not copied (listed in copy-log.txt)." : "";
            string stopped = result.Cancelled ? " Stopped before the end." : "";
            PlanText.Text = $"Copied {result.Copied:N0} {Files(result.Copied)} ({SizeText.Format(result.CopiedBytes)}).{failed}{stopped}";
            CancelText.Text = "Close";
            CancelIcon.Data = (System.Windows.Media.Geometry)FindResource("IconClose");
            OpenButton.Visibility = Visibility.Visible;
        }

        private static string Files(int count) => count == 1 ? "file" : "files";

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (_running) { _cancel.Cancel(); return; }
            _cancel.Cancel();
            Close();
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(_runFolder) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                MessageBox.Show(this, "No file manager could open the folder. It is:\n" + _runFolder, "Copy files");
            }
        }
    }
}
