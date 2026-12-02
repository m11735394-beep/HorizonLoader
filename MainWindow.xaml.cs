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
    private ModItem? _selectedMod;
    private CancellationTokenSource? _detailsCts;
    public MainWindow()
    {
        InitializeComponent();

        Loaded += async (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged += ViewModel_PropertyChanged;
                vm.ModDetailsRequested += Vm_ModDetailsRequested;
                await vm.InitializeAsync();
                AnimatePageEnter(vm.SelectedSection);
            }
        };

        Closed += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged -= ViewModel_PropertyChanged;
                vm.ModDetailsRequested -= Vm_ModDetailsRequested;
                vm.Dispose();
            }
        };
    }

    private async void ModCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null)
            return;

        if (sender is FrameworkElement element && element.DataContext is ModItem mod)
        {
            e.Handled = true;
            await OpenModDetailsAsync(mod);
        }
    }

    private async void Vm_ModDetailsRequested(ModItem mod)
    {
        await OpenModDetailsAsync(mod);
    }

    private async void ModDetails_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ModItem mod })
            await OpenModDetailsAsync(mod);
    }

    private async Task OpenModDetailsAsync(ModItem mod)
    {
        if (DataContext is not MainViewModel vm)
            return;

        _detailsCts?.Cancel();
        _detailsCts?.Dispose();
        _detailsCts = new CancellationTokenSource();
        var ct = _detailsCts.Token;
        _selectedMod = mod;

        ModDetailsTitle.Text = mod.Name;
        ModDetailsAuthor.Text = $"{mod.Author}  •  {mod.FileName}";
        ModDetailsCategory.Text = mod.Category;
        ModDetailsCompatibility.Text = mod.CompatibilityText;
        ModDetailsStars.Text = mod.StarsText;
        ModDetailsUpdated.Text = $"Оновлено: {mod.LastUpdatedText}";
        ModDetailsStatus.Text = mod.CompatibilityStatus;
        ModDetailsStatusBadge.Background = mod.CompatibilityStatusKind switch
        {
            "Current" => new SolidColorBrush(Color.FromArgb(0xCC, 0x16, 0x80, 0x3C)),
            "Legacy" => new SolidColorBrush(Color.FromArgb(0xCC, 0xA6, 0x6A, 0x00)),
            _ => new SolidColorBrush(Color.FromArgb(0xCC, 0x4B, 0x55, 0x63))
        };
        ModDetailsInstallButton.IsEnabled = mod.CanInstall;
        ModDetailsInstallButton.Content = mod.IsInstalled ? "Оновити" : "Встановити";
        ModDetailsRemoveButton.IsEnabled = mod.IsInstalled;
        ModDetailsDescription.Text = string.IsNullOrWhiteSpace(mod.Description)
            ? "Опис README завантажується…"
            : mod.Description;
        ModDetailsLoading.Visibility = Visibility.Visible;
        ModDetailsInstallButton.Content = mod.IsInstalled ? "Оновити" : "Встановити";
        ModDetailsBanner.Source = null;
        ModDetailsVideoPreview.Source = null;
        ModDetailsVideoStatus.Text = "Пошук відео в README…";
        ModDetailsVideoButton.IsEnabled = false;
        ModDetailsOverlay.Visibility = Visibility.Visible;

        try
        {
            var readmeTask = vm.GetModReadmeTextAsync(mod, ct, vm.Language != "EN");
            var bannerTask = vm.ResolveModBannerUrlAsync(mod, ct);
            var videoTask = vm.GetModYouTubeUrlAsync(mod, ct);
            await Task.WhenAll(readmeTask, bannerTask, videoTask);

            var readme = await readmeTask;
            var bannerUrl = await bannerTask;
            var videoUrl = await videoTask;
            if (!string.IsNullOrWhiteSpace(bannerUrl))
                mod.ImageUrl = bannerUrl;

            if (!string.IsNullOrWhiteSpace(readme))
                ModDetailsDescription.Text = readme;
            else if (string.IsNullOrWhiteSpace(mod.Description))
                ModDetailsDescription.Text = "Для цього репозиторію немає доступного README.";

            if (!string.IsNullOrWhiteSpace(mod.ImageUrl))
                ModDetailsBanner.Source = await vm.GetImageAsync(mod.ImageUrl);

            if (!string.IsNullOrWhiteSpace(videoUrl))
            {
                ModDetailsVideoButton.IsEnabled = true;
                var isSearch = videoUrl.Contains("/results?search_query=", StringComparison.OrdinalIgnoreCase);
                ModDetailsVideoStatus.Text = isSearch
                    ? "Автор не додав відео в README — відкриється точний пошук на YouTube."
                    : "Знайдено відео в README моду.";

                var videoId = ExtractYouTubeVideoId(videoUrl);
                if (!string.IsNullOrWhiteSpace(videoId))
                {
                    var thumbnail = await vm.GetImageAsync($"https://img.youtube.com/vi/{videoId}/hqdefault.jpg");
                    if (thumbnail is not null)
                        ModDetailsVideoPreview.Source = thumbnail;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            ModDetailsDescription.Text = string.IsNullOrWhiteSpace(mod.Description)
                ? "Не вдалося завантажити README цього репозиторію."
                : mod.Description;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                ModDetailsLoading.Visibility = Visibility.Collapsed;
        }
    }

    private async void ModDetailsVideo_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod is null || DataContext is not MainViewModel vm)
            return;

        try
        {
            var url = await vm.GetModYouTubeUrlAsync(
                _selectedMod, _detailsCts?.Token ?? CancellationToken.None);

            if (!string.IsNullOrWhiteSpace(url))
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static string? ExtractYouTubeVideoId(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        if (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Trim('/').Split('/')[0];

        if (uri.AbsolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pieces = part.Split('=', 2);
                if (pieces.Length == 2 && pieces[0].Equals("v", StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(pieces[1]);
            }
        }

        if (uri.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault();

        return null;
    }

    private void DismissUpdateToast_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.IsUpdateToastVisible = false;
            vm.ToastUpdateMod = null;
        }
    }

    private void CloseModDetails_Click(object sender, RoutedEventArgs e) => CloseModDetails();

    private void ModDetailsOverlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ModDetailsOverlay))
            CloseModDetails();
    }

    private void ModDetailsPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        e.Handled = true;

    private async void ModDetailsInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod is null || DataContext is not MainViewModel vm)
            return;

        if (!_selectedMod.CanInstall)
            return;

        await vm.DownloadCommand.ExecuteAsync(_selectedMod);
        ModDetailsInstallButton.Content = _selectedMod.IsInstalled ? "Оновити" : "Встановити";
        ModDetailsRemoveButton.IsEnabled = _selectedMod.IsInstalled;
    }

    private async void ModDetailsRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod is null || DataContext is not MainViewModel vm)
            return;

        await vm.RemoveCommand.ExecuteAsync(_selectedMod);
        ModDetailsRemoveButton.IsEnabled = _selectedMod.IsInstalled;
        ModDetailsInstallButton.Content = _selectedMod.IsInstalled ? "Оновити" : "Встановити";
    }

    private void ModDetailsGitHub_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMod is null || string.IsNullOrWhiteSpace(_selectedMod.SourceUrl))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(_selectedMod.SourceUrl) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void CloseModDetails()
    {
        _detailsCts?.Cancel();
        ModDetailsOverlay.Visibility = Visibility.Collapsed;
        _selectedMod = null;
    }

    private static T? FindVisualParent<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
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
