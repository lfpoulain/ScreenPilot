using System.Windows.Controls;

namespace ScreenPilot.App.Settings;

public partial class ProfilesPage : Page
{
    internal ProfilesPage(ProfilesSettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
