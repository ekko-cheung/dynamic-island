using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Providers.Permissions;

namespace DynamicIsland.Views;

public partial class PermissionView : UserControl
{
    public PermissionView() => InitializeComponent();

    private void Decision_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PermissionActivity activity, Tag: string decision })
            activity.Decision.TrySetResult(decision);
    }
}
