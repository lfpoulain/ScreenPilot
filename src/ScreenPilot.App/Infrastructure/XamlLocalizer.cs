using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenPilot.Core;

namespace ScreenPilot.App.Infrastructure;

/// <summary>
/// Traduit les textes littéraux du XAML (écrits en français). WPF ne diffuse <c>Loaded</c> qu'aux éléments qui l'écoutent :
/// on parcourt donc l'arbre visuel de chaque fenêtre après ses mises en page (pages, modèles et listes générés plus tard
/// compris), au plus une fois par passe, en priorité basse. Un texte traduit n'est plus une clé : le travail n'est fait
/// qu'une fois. Au repos, pas de mise en page, donc aucun coût. Inactif en français.
/// </summary>
internal static class XamlLocalizer
{
    private static readonly DependencyProperty[] Properties =
    {
        TextBlock.TextProperty,
        ContentControl.ContentProperty,
        HeaderedContentControl.HeaderProperty,
        HeaderedItemsControl.HeaderProperty,
        Window.TitleProperty,
        FrameworkElement.ToolTipProperty,
        Wpf.Ui.Controls.TextBox.PlaceholderTextProperty,
        Wpf.Ui.Controls.InfoBar.TitleProperty,
        Wpf.Ui.Controls.InfoBar.MessageProperty,
        Wpf.Ui.Controls.TitleBar.TitleProperty,
    };

    private static readonly ConditionalWeakTable<Window, object> Attached = new();
    private static readonly HashSet<Window> Pending = new();

    public static void Install()
    {
        if (!L.IsEnglish) return;
        // Les fenêtres, elles, reçoivent toujours Loaded.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w) Attach(w);
        }), handledEventsToo: true);
    }

    private static void Attach(Window window)
    {
        if (Attached.TryGetValue(window, out _)) return;
        Attached.Add(window, new object());
        window.LayoutUpdated += (_, _) => Schedule(window);
        Schedule(window);
    }

    private static void Schedule(Window window)
    {
        if (!Pending.Add(window)) return;
        window.Dispatcher.BeginInvoke(() =>
        {
            Pending.Remove(window);
            Translate(window);
        }, DispatcherPriority.Loaded);
    }

    private static void Translate(DependencyObject root)
    {
        // Arbres visuel et logique : le contenu d'un Expander (CardExpander) n'est pas toujours atteignable par le seul arbre visuel.
        var visited = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node)) continue;
            TranslateElement(node);
            if (node is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                var count = VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
            }
            foreach (var child in LogicalTreeHelper.GetChildren(node))
            {
                if (child is DependencyObject d) stack.Push(d);
            }
        }
    }

    private static void TranslateElement(DependencyObject element)
    {
        foreach (var property in Properties)
        {
            if (!property.OwnerType.IsInstanceOfType(element)) continue;
            if (BindingOperations.IsDataBound(element, property)) continue;
            // Valeur écrite dans le XAML : locale, ou posée par un DataTemplate (valeur « ParentTemplate », pas locale).
            var source = DependencyPropertyHelper.GetValueSource(element, property).BaseValueSource;
            if (source is not (BaseValueSource.Local or BaseValueSource.ParentTemplate)) continue;
            if (element.GetValue(property) is not string text) continue;
            if (L.TryTranslate(text, out var translated)) element.SetValue(property, translated);
        }
    }
}
