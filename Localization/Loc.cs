using System.Collections.Generic;
using System.Windows;

namespace HorizonLoader.Localization;

public static class Loc
{
    private static readonly IReadOnlyDictionary<string, (string Uk, string En)> Strings =
        new Dictionary<string, (string Uk, string En)>
        {
            ["Catalog"] = ("КАТАЛОГ", "CATALOG"),
            ["Installed"] = ("ВСТАНОВЛЕНІ", "INSTALLED"),
            ["GameLogs"] = ("ЛОГИ ГРИ", "GAME LOGS"),
            ["LogViewer"] = ("Перегляд логу", "Log viewer"),
            ["DeleteMod"] = ("Видалити", "Delete"),
            ["EnableAll"] = ("Увімкнути всі", "Enable all"),
            ["DisableAll"] = ("Вимкнути всі", "Disable all"),
            ["CopyLog"] = ("Скопіювати лог", "Copy log"),
            ["ClearLogView"] = ("Очистити вигляд", "Clear view"),
            ["OpenLogsFolder"] = ("Відкрити папку логів", "Open log folder"),
            ["Working"] = ("Робочий", "Working"),
            ["InstalledBadge"] = ("✓ Встановлено", "✓ Installed"),
            ["BuildProfile"] = ("Профіль збірки", "Build profile"),
            ["ShareModPack"] = ("Поділитися збіркою (Скопіювати код)", "Share mod pack (Copy code)"),
            ["DeleteConfirm"] = ("Видалити мод «{0}»? Файли мода буде видалено.", "Delete mod “{0}”? The mod files will be deleted."),
            ["AutoTranslateDescriptions"] = ("Автопереклад описів (надсилає текст README стороннім сервісом)", "Auto-translate descriptions (sends README text to a third-party service)")
        };

    public static string T(string key, string? language = null)
    {
        var currentLanguage = language ?? ResolveLanguage();
        if (!Strings.TryGetValue(key, out var value))
            return key;

        return string.Equals(currentLanguage, "EN", System.StringComparison.OrdinalIgnoreCase)
            ? value.En
            : value.Uk;
    }

    private static string ResolveLanguage()
    {
        if (Application.Current?.MainWindow?.DataContext is ViewModels.MainViewModel vm)
            return vm.Language;

        return "UA";
    }
}
