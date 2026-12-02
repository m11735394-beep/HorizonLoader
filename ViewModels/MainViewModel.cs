        catch (Exception ex)
        {
            StatusText = $"Local mod scan failed • {ex.Message}";
        }
    }

    private async Task MergeLocalModsAsync()
    {
        var localMods = await _modService.ScanLocalModsAsync(Config.GamePath, _shutdown.Token);
        var localById = new HashSet<string>(
            Mods.Where(m => m.IsLocalOnly).Select(m => m.Id),
            StringComparer.OrdinalIgnoreCase);

        foreach (var mod in localMods)
        {
            mod.Language = Language;
            if (localById.Add(mod.Id))
                Mods.Add(mod);
        }
    }

    private void RebuildCatalogRows()
    {
        CatalogRows.Clear();
        var filtered = ModsView.Cast<ModItem>().ToList();
        for (var i = 0; i < filtered.Count; i += 3)
            CatalogRows.Add(new ObservableCollection<ModItem>(filtered.Skip(i).Take(3)));
    }

    private void RebuildDashboardTiles()
    {
        DashboardTiles.Clear();
        var latestInstalled = InstalledMods.FirstOrDefault();
        var recommended = PopularMods
            .Take(2)
            .Select(m => m.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();

        var source = new Dictionary<string, DashboardTile>(StringComparer.OrdinalIgnoreCase)
        {
            ["GameStatus"] = new(
                "GameStatus",
                Language == "EN" ? "Game Status" : "Статус гри",
                Config.ModLoaderStatus,
                string.IsNullOrWhiteSpace(Config.GamePath) ? "The Long Drive folder is not configured." : Config.GamePath,
                Language == "EN" ? "Launch game" : "Запустити гру",
                "LaunchGame",
                Language == "EN" ? "Open settings" : "Налаштування",
                "OpenSettings"),

            ["InstalledMods"] = new(
                "InstalledMods",
                Language == "EN" ? "Installed Mods" : "Встановлені моди",
                InstalledCount.ToString(),
                latestInstalled is null
                    ? (Language == "EN" ? "No installed mods yet." : "Встановлених модів поки немає.")
                    : (Language == "EN" ? $"Latest: {latestInstalled.Name}" : $"Останній: {latestInstalled.Name}"),
                Language == "EN" ? "Toggle latest" : "Перемкнути останній",
                "ToggleLatest",
                Language == "EN" ? "Backup saves" : "Бекап сейвів",
                "BackupSaves"),

            ["Catalog"] = new(
                "Catalog",
                Language == "EN" ? "Catalog" : "Каталог",
                Mods.Count.ToString(),
                recommended.Count == 0
                    ? (Language == "EN" ? "Recommended mods appear here." : "Тут з'являться рекомендовані моди.")
                    : (Language == "EN" ? "Recommended: " + string.Join(", ", recommended) : "Рекомендовані: " + string.Join(", ", recommended)),
                Language == "EN" ? "Open catalog" : "Відкрити каталог",
                "OpenCatalog",
                Language == "EN" ? "Recommended mods" : "Рекомендовані",
                "RecommendedMods"),

            ["BepInEx"] = new(
                "BepInEx",
                "BepInEx",
                Config.ModLoaderDetected
                    ? (Language == "EN" ? "Detected" : "Виявлено")
                    : (Language == "EN" ? "Not detected" : "Не знайдено"),
                string.IsNullOrWhiteSpace(Config.DetectedLoaderFile) ? "BepInEx/plugins" : Config.DetectedLoaderFile,
                Language == "EN" ? "Installed mods" : "Встановлені моди",
                "OpenInstalled",
                Language == "EN" ? "Open settings" : "Налаштування",
                "OpenSettings"),

            ["FpsBoost"] = new(
                "FpsBoost",
                "FPS Boost",
                Config.EnableUnityPerformanceMode ? "ON" : "OFF",
                Language == "EN" ? "Unity Performance Pack • high priority • D3D11" : "Unity Performance Pack • високий пріоритет • D3D11",
                Language == "EN" ? "Toggle FPS Boost" : "Перемкнути FPS Boost",
                "ToggleFps",
                Language == "EN" ? "Open settings" : "Налаштування",
                "OpenSettings"),

            ["Updates"] = new(
                "Updates",
                Language == "EN" ? "Updates" : "Оновлення",
                CurrentLauncherVersion,
                string.IsNullOrWhiteSpace(LauncherUpdateStatus)
                    ? (Language == "EN" ? "Launcher and catalog are up to date." : "Лаунчер і каталог актуальні.")
                    : LauncherUpdateStatus,
                Language == "EN" ? "Check updates" : "Перевірити оновлення",
                "CheckUpdates",
                Language == "EN" ? "Open settings" : "Налаштування",
                "OpenSettings")
        };,