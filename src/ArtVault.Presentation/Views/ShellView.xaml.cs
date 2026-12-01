using System.Windows.Controls;
using System.Windows.Input;
using ArtVault.Presentation.ViewModels;

namespace ArtVault.Presentation.Views;

public partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
#if !DEBUG
        DebugRealizedBlock.Visibility = System.Windows.Visibility.Collapsed;
#endif
    }

    private void Logo_OnClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ShellViewModel vm)
            vm.NavigateHomeCommand.Execute(null);
    }
}
