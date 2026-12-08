using System.Windows;

namespace HorizonLoader.Localization;

public static class Loc
{
    public static string T(string key, string? language = null) =>
        LocalizationService.T(key, language ?? ResolveLanguage());

    private static string ResolveLanguage()
    {
        if (Application.Current?.MainWindow?.DataContext is ViewModels.MainViewModel vm)
            return vm.Language;

        return "uk";
    }
}
