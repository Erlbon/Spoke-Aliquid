// 25 Dec 2026, Roda's card 4256A: asks for the name of a search to keep.
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Aliquid.Find
{
    public partial class KeepWindow : Window
    {
        private readonly List<KeptSearch> _kept;

        internal KeepWindow(List<KeptSearch> kept)
        {
            _kept = kept;
            InitializeComponent();
            FindTheme.MatchTitleBar(this);
            NameBox_TextChanged(null, null);
            Loaded += (s, e) => NameBox.Focus();
        }

        internal string ChosenName => NameBox.Text.Trim();

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            bool taken = KeptSearches.Find(_kept, ChosenName) != null;
            KeepButton.IsEnabled = ChosenName.Length > 0;
            KeepButton.Content = taken ? "Replace" : "Keep";
            Note.Text = taken ? "You have kept a search with this name. This one takes its place." : "It becomes a line in Roda's Files menu, and looks again each time you open it.";
        }

        private void Keep_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
