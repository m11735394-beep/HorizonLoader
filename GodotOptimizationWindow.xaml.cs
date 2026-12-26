using System.Windows;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class GodotOptimizationWindow : Window
{
    public GodotOptimizationWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
    }
}
