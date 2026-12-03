using System.Windows.Controls;

namespace ScreenPilot.App.Settings;

public partial class AdvancedPage : Page
{
    internal AdvancedPage(AdvancedSettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
