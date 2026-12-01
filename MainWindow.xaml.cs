using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using HorizonLoader.Models;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        Loaded += async (_, _) =>
            await ((MainViewModel)DataContext).InitializeAsync();

        Closed += (_, _) =>
            ((MainViewModel)DataContext).Dispose();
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
        if (d is not Image image ||
            e.NewValue is not string url ||
            string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            var window = Window.GetWindow(image);

            if (window?.DataContext is MainViewModel vm)
            {
                var bitmap = await vm.GetImageAsync(url);

                if (bitmap is not null)
                    image.Source = bitmap;
            }
        }
        catch
        {
            // Vector artwork remains visible when an optional remote preview fails.
        }
    }
}
