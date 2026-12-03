using System.Windows.Controls;

namespace ScreenPilot.App.Settings;

public partial class MonitorsPage : Page
{
    internal MonitorsPage(MonitorsSettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
