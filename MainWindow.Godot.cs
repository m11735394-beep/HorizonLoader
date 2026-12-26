using System.ComponentModel;

using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class MainWindow
{
    private void AttachGodotIntegration(MainViewModel viewModel)
    {
        viewModel.GodotOptimizationRequested += ViewModel_GodotOptimizationRequested;
        viewModel.GodotModsRequested += ViewModel_GodotModsRequested;
        viewModel.PropertyChanged += ViewModel_GodotPropertyChanged;
        UpdateGodotHeaderBadge(viewModel);
    }

    private void DetachGodotIntegration(MainViewModel viewModel)
    {
        viewModel.GodotOptimizationRequested -= ViewModel_GodotOptimizationRequested;
        viewModel.GodotModsRequested -= ViewModel_GodotModsRequested;
        viewModel.PropertyChanged -= ViewModel_GodotPropertyChanged;
    }

    private void ViewModel_GodotOptimizationRequested()
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        var window = new GodotOptimizationWindow(viewModel)
        {
            Owner = this
        };
        window.ShowDialog();
        Activate();
    }

    private void ViewModel_GodotModsRequested()
    {
        ViewModel_GodotOptimizationRequested();
    }

    private void ViewModel_GodotPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel viewModel)
            return;

        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName is nameof(MainViewModel.IsGodot2026Detected) or nameof(MainViewModel.EngineBadgeText))
        {
            UpdateGodotHeaderBadge(viewModel);
        }
    }

    private void UpdateGodotHeaderBadge(MainViewModel viewModel)
    {
        if (GodotEngineBadge is null)
            return;

        GodotEngineBadge.Visibility = viewModel.IsGodot2026Detected
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
        GodotEngineBadgeText.Text = viewModel.EngineBadgeText;
    }
}
