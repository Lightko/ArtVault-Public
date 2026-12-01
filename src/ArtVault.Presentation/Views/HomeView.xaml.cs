using System.Windows.Controls;
using System.Windows.Input;
using ArtVault.Presentation.ViewModels;

namespace ArtVault.Presentation.Views;

public partial class HomeView : UserControl
{
    public HomeView() => InitializeComponent();

    private void Favorites_OnClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is HomeViewModel vm)
            vm.OpenFavoritesCommand.Execute(null);
    }
}
