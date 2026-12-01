using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.ComponentModel;
using HorizonLoader.Models;
using HorizonLoader.Services;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        Loaded += async (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged += ViewModel_PropertyChanged;
                await vm.InitializeAsync();
                AnimatePageEnter(vm.SelectedSection);
            }
        };

        Closed += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged -= ViewModel_PropertyChanged;
                vm.Dispose();
            }
        };
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Maximize_Click(sender, e);
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) =>
        Close();

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedSection) &&
            sender is MainViewModel vm)
        {
            Dispatcher.BeginInvoke(new Action(() => AnimatePageEnter(vm.SelectedSection)));
        }
    }

    private void AnimatePageEnter(string section)
    {
        var target = section switch
        {
            "Catalog" => CatalogPage,
            "Installed" => InstalledPage,
            "Settings" => SettingsPage,
            _ => HomePage
        };

        var storyboard = (Storyboard)FindResource("PageEnterAnimation");
        var animation = storyboard.Clone();
        target.Opacity = 0;
        if (target.RenderTransform is TranslateTransform translate)
            translate.Y = 10;
        animation.Begin(target, true);
    }

    private void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Оберіть папку гри The Long Drive",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            vm.Config.GamePath = dialog.FolderName;
            vm.Config.ModsPath = ModService.ResolveModsPath(dialog.FolderName);
            vm.SaveSettingsCommand.Execute(null);
        }
    }

    private void BrowseMods_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Оберіть папку модів",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            vm.Config.ModsPath = dialog.FolderName;
            vm.SaveSettingsCommand.Execute(null);
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.OpenBackupFolderCommand.Execute(null);
    }

    private void CategoryChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton selected ||
            DataContext is not MainViewModel vm)
            return;

        var category = selected.Content?.ToString() ?? "All";
        vm.SelectedCategory = category;

        if (selected.Parent is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is ToggleButton chip &&
                    vm.Categories.Contains(chip.Content?.ToString() ?? string.Empty))
                {
                    chip.IsChecked = ReferenceEquals(chip, selected);
                }
            }
        }
    }

    private void GameVersionChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton selected ||
            DataContext is not MainViewModel vm)
            return;

        var version = selected.Content?.ToString() ?? "All versions";
        vm.SelectedGameVersion = version;

        if (selected.Parent is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is ToggleButton chip &&
                    vm.GameVersions.Contains(chip.Content?.ToString() ?? string.Empty))
                {
                    chip.IsChecked = ReferenceEquals(chip, selected);
                }
            }
        }
    }

    private void DismissCompatibilityWarning_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.DismissCompatibilityWarningCommand.Execute(null);
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppConfig.GitHubUrl)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Do not let an unavailable shell/browser take down the launcher.
        }
    }

    private void Toggle_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: ModItem mod } &&
            DataContext is MainViewModel vm &&
            mod.IsInstalled &&
            !mod.IsEnabled)
        {
            vm.ToggleModCommand.Execute(mod);
        }
    }

    private void Toggle_Unchecked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: ModItem mod } &&
            DataContext is MainViewModel vm &&
            mod.IsInstalled &&
            mod.IsEnabled)
        {
            vm.ToggleModCommand.Execute(mod);
        }
    }
}

public static class ImageCache
{
    public static readonly DependencyProperty UrlProperty =
        DependencyProperty.RegisterAttached(
            "Url",
            typeof(string),
            typeof(ImageCache),
            new PropertyMetadata(string.Empty, OnUrlChanged));

    public static void SetUrl(DependencyObject element, string value) =>
        element.SetValue(UrlProperty, value);

    public static string GetUrl(DependencyObject element) =>
        (string)element.GetValue(UrlProperty);

    private static async void OnUrlChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;

        if (e.NewValue is not string url || string.IsNullOrWhiteSpace(url))
        {
            image.BeginAnimation(UIElement.OpacityProperty, null);
            image.Source = null;
            image.Opacity = 0;
            return;
        }

        try
        {
            if (Window.GetWindow(image) is null)
            {
                RoutedEventHandler? loaded = null;
                loaded = async (_, _) =>
                {
                    image.Loaded -= loaded;
                    await LoadRemoteImageAsync(image, url);
                };
                image.Loaded += loaded;
                return;
            }

            await LoadRemoteImageAsync(image, url);
        }
        catch
        {
            // Vector artwork remains visible when an optional remote preview fails.
        }
    }

    private static async Task LoadRemoteImageAsync(Image image, string url)
    {
        try
        {
            var window = Window.GetWindow(image);
            if (window?.DataContext is not MainViewModel vm)
                return;

            var bitmap = await vm.GetImageAsync(url);
            if (bitmap is null)
                return;

            image.Opacity = 0;
            image.Source = bitmap;
            image.BeginAnimation(
                UIElement.OpacityProperty,
                new DoubleAnimation
                {
                    From = 0,
                    To = 1,
                    Duration = TimeSpan.FromSeconds(0.30),
                    FillBehavior = FillBehavior.HoldEnd
                });
        }
        catch
        {
            // Optional preview failures never hide the vector fallback.
        }
    }
}
