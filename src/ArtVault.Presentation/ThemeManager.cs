using System.Windows;
using ArtVault.Application.Abstractions;
using ArtVault.Domain;
using ArtVault.Presentation.ViewModels;
using ArtVault.Presentation.Views;
using WpfApp = System.Windows.Application;

namespace ArtVault.Presentation;

public static class ThemeManager
{
    public static void Apply(WpfApp app, AppKind kind, CollectionProfile? profile)
    {
        _ = kind;
        var dict = new ResourceDictionary();
        if (profile == CollectionProfile.Mode16)
            dict.Source = new Uri("pack://application:,,,/ArtVault.Presentation;component/Themes/Mode16.xaml");
        else if (profile == CollectionProfile.Mode18)
            dict.Source = new Uri("pack://application:,,,/ArtVault.Presentation;component/Themes/Mode18.xaml");
        else
            dict.Source = new Uri("pack://application:,,,/ArtVault.Presentation;component/Themes/Classic.xaml");

        var existing = app.Resources.MergedDictionaries
            .Where(d => d.Source is not null && d.Source.OriginalString.Contains("/Themes/", StringComparison.Ordinal))
            .ToList();
        foreach (var e in existing)
            app.Resources.MergedDictionaries.Remove(e);
        app.Resources.MergedDictionaries.Insert(0, dict);
    }

    public static Window CreateMainWindow(
        AppKind kind,
        CollectionProfile initial = CollectionProfile.Classic,
        IProfileManager? profiles = null)
    {
        var vm = new ShellViewModel(kind, initial, profiles);
        var view = new ShellView { DataContext = vm };
        var window = new Window
        {
            Title = vm.Title,
            Content = view,
            Width = 1280,
            Height = 800,
            MinWidth = 1180,
            MinHeight = 700,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = System.Windows.Media.Brushes.Black
        };

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.Profile) or nameof(ShellViewModel.Title))
            {
                window.Title = vm.Title;
                if (WpfApp.Current is not null)
                    Apply(WpfApp.Current, kind, vm.Profile);
            }
        };

        window.Loaded += async (_, _) =>
        {
            await vm.InitializeAsync().ConfigureAwait(true);
        };

        window.Closed += async (_, _) =>
        {
            if (profiles is not null)
                await profiles.CloseAsync().ConfigureAwait(true);
            if (vm is IDisposable d)
                d.Dispose();
        };

        return window;
    }
}
