using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Data;
using HorizonLoader.ViewModels;

namespace HorizonLoader;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ((MainViewModel)DataContext).InitializeAsync();
        Closed += (_, _) => ((MainViewModel)DataContext).Dispose();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { Maximize_Click(sender, e); return; }
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

public static class ImageCache
{
    public static readonly DependencyProperty UrlProperty =
        DependencyProperty.RegisterAttached("Url", typeof(string), typeof(ImageCache),
            new PropertyMetadata(string.Empty, OnUrlChanged));

    public static void SetUrl(DependencyObject element, string value) => element.SetValue(UrlProperty, value);
    public static string GetUrl(DependencyObject element) => (string)element.GetValue(UrlProperty);

    private static async void OnUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image || e.NewValue is not string url || string.IsNullOrWhiteSpace(url)) return;
        if (image.DataContext is not Models.ModItem mod) return;

        try
        {
            var vm = ((MainWindow)Window.GetWindow(image)!).DataContext as MainViewModel;
            var bitmap = await vm!.GetImageAsync(url);
            if (bitmap is not null) image.Source = bitmap;
        }
        catch { }
    }
}
