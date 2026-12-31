using Aliquid.Find;
using System.Linq;
using System.Windows.Media;
using Xunit;

namespace Aliquid.Tests
{
    public class FindThemeTests
    {
        // Cut down from Roda's Themes\Metal Light.xaml: the BitmapImage into Roda's assembly made the whole file fail
        // to load in RodaFind, so the window stayed dark under the light themes.
        private const string MetalLight = @"<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <SolidColorBrush Color=""#FFF0F1F3"" x:Key=""SettingsContentBackground"" />
    <SolidColorBrush Color=""#FF1D2330"" x:Key=""SettingsText"" />
    <SolidColorBrush Color=""#40FFFFFF"" x:Key=""MenuItemHoverGradient"" />
    <SolidColorBrush Color=""{StaticResource Elsewhere}"" x:Key=""SettingsMutedText"" />
    <SolidColorBrush Color=""#FF123456"" x:Key=""NotOneOfFinds"" />
    <BitmapImage x:Key=""SearchIcon"" UriSource=""pack://application:,,,/Roda;component/Resources/searchBlack.png"" />
</ResourceDictionary>";

        [Fact]
        public void LightThemeGivesItsColoursDespiteRodaOnlyImages()
        {
            var colours = FindTheme.ColoursFrom(MetalLight).ToDictionary(c => c.Mine, c => c.Colour);

            Assert.Equal(3, colours.Count);
            Assert.Equal(Color.FromArgb(0xFF, 0xF0, 0xF1, 0xF3), colours["Slate"]);
            Assert.Equal(Color.FromArgb(0xFF, 0x1D, 0x23, 0x30), colours["Text"]);
            Assert.Equal(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), colours["RowSelected"]);
            Assert.False(FindTheme.IsDark(colours["Slate"]));   // the title bar stays light
            Assert.True(FindTheme.IsDark(Color.FromRgb(0x17, 0x1C, 0x27)));
        }

        // Cut down from Roda's Themes/Wood Light.xaml: its buttons are pictures in Roda's assembly.
        private const string WoodLight = @"<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <ImageBrush x:Key=""MenuHeaderButtonSunken"" ImageSource=""pack://application:,,,/Roda;component/Resources/woodLightButtonDown.jpg"" />
    <LinearGradientBrush x:Key=""RodaBarActive"" StartPoint=""0,0"" EndPoint=""0,1"">
        <GradientStop Color=""#FFE1D7C7"" Offset=""0"" />
        <GradientStop Color=""#FFD6C8B4"" Offset=""1"" />
    </LinearGradientBrush>
    <SolidColorBrush Color=""#FF32291B"" x:Key=""RodaBarText"" />
</ResourceDictionary>";

        [Fact]
        public void WoodThemeGivesButtonsPlainColoursInsteadOfRodaOnlyPictures()
        {
            var brushes = FindTheme.ButtonBrushesFrom(WoodLight).ToDictionary(b => b.Key, b => b.Brush);

            Assert.Equal(2, brushes.Count);
            Assert.Equal(Color.FromRgb(0x32, 0x29, 0x1B), Assert.IsType<SolidColorBrush>(brushes["RodaBarText"]).Color);
            Assert.Equal(Color.FromRgb(0xE1, 0xD7, 0xC7), Assert.IsType<LinearGradientBrush>(brushes["MenuHeaderButtonSunken"]).GradientStops[0].Color);
        }
    }
}
