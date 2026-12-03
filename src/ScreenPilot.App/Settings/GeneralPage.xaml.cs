using System.Windows.Controls;

namespace ScreenPilot.App.Settings;

public partial class GeneralPage : Page
{
    internal GeneralPage(GeneralSettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
