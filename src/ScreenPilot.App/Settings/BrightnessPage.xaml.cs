using System.Windows.Controls;

namespace ScreenPilot.App.Settings;

public partial class BrightnessPage : Page
{
    internal BrightnessPage(BrightnessSettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
