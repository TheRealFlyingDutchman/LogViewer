using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LogViewer.Views;

/// <summary>Spaltenfilter-Popup. Code-Behind nur für den Fokus ins Suchfeld beim Öffnen.</summary>
public partial class ColumnFilterPanel : UserControl
{
    public ColumnFilterPanel() => InitializeComponent();

    private void Panel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Dispatcher.BeginInvoke(() => Keyboard.Focus(ColumnFilterSearch), DispatcherPriority.Input);
    }
}
