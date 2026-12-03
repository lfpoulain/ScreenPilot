using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ScreenPilot.App.Input;

namespace ScreenPilot.App.Settings;

public partial class ShortcutsPage : Page
{
    private readonly ShortcutsSettingsViewModel _vm;

    internal ShortcutsPage(ShortcutsSettingsViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    /// <summary>Capture de la combinaison : touche + modificateurs enfoncés. Les modificateurs seuls sont ignorés.</summary>
    private void Combo_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShortcutRowViewModel row }) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HotkeyCombo.IsModifierKey(key) || key is Key.ImeProcessed or Key.DeadCharProcessed) return;

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.Back or Key.Delete:
                    row.Combo = "";
                    return;
                case Key.Escape or Key.Tab:
                    Keyboard.ClearFocus();
                    return;
            }
        }

        var combo = new HotkeyCombo(modifiers, key);
        if (combo.IsValid) row.Combo = combo.ToString();
    }

    private void Combo_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => _vm.BeginCapture();

    private void Combo_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => _vm.EndCapture();
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
