            string.IsNullOrWhiteSpace(_modSearch) ||
            m.Name.IndexOf(_modSearch, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

        var scrollHeight = Mathf.Max(205f, height - 105f);
        var listRect = GUILayoutUtility.GetRect(0f, scrollHeight, GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.ScrollWheel && listRect.Contains(Event.current.mousePosition))
        {
            _scrollPos.y += Event.current.delta.y * 28f;
            Event.current.Use();
        }

        var contentHeight = Mathf.Max(scrollHeight, filtered.Count * 48f + (filtered.Count == 0 ? 70f : 12f));
        var viewRect = new Rect(0f, 0f, Mathf.Max(10f, listRect.width - 20f), contentHeight);
        _scrollPos = GUI.BeginScrollView(
            listRect, _scrollPos, viewRect, false, true,
            GUI.skin.horizontalScrollbar, _wideVerticalScrollbarStyle!);
        GUILayout.BeginArea(new Rect(0f, 0f, viewRect.width, viewRect.height));
        var cardWidth = Mathf.Max(10f, listRect.width - 28f);
        foreach (var mod in filtered)
        {
            GUILayout.BeginHorizontal(_cardStyle!, GUILayout.Width(cardWidth));
            GUILayout.Label(mod.Name, _bodyStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(mod.Enabled ? "Увімкнено" : "Вимкнено", mod.Enabled ? _fpsStyle : _mutedStyle, GUILayout.Width(90f));
            if (GUILayout.Button(mod.Enabled ? "Вимкнути" : "Увімкнути", mod.Enabled ? _dangerButtonStyle : _accentButtonStyle, GUILayout.Width(112f), GUILayout.Height(31f)))
                ToggleMod(mod);
            GUILayout.EndHorizontal();
            GUILayout.Space(5f);
        }

        if (filtered.Count == 0)
        {
            GUILayout.Space(30f);
            GUILayout.Label(_mods.Count == 0 ? "У BepInEx\\plugins модів не знайдено." : "Нічого не знайдено.", _statusStyle);
        }
        GUILayout.EndArea();
        GUI.EndScrollView();
        GUILayout.EndArea();
    }

    private void DrawCatalog(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        GUILayout.Label("Каталог", _titleStyle);
        GUILayout.Label("Локальний кеш лаунчера або GitHub catalog.json • встановлення прямо в гру", _mutedStyle);
        GUILayout.Space(7f);

        _catalogSearch = GUILayout.TextField(_catalogSearch, _inputStyle, GUILayout.Height(34f));
        GUILayout.Space(7f);

        GUILayout.BeginHorizontal(_cardStyle!);
        GUILayout.Label(_catalogLoading ? "Оновлюю каталог..." : _catalog.Count + " модів у базі", _bodyStyle, GUILayout.ExpandWidth(true));
        if (GUILayout.Button("Оновити", _buttonStyle, GUILayout.Width(105f), GUILayout.Height(30f)) && !_catalogLoading)
            _ = LoadCatalogInBackground(true);
        GUILayout.EndHorizontal();

        var filtered = _catalog.Where(m =>
            string.IsNullOrWhiteSpace(_catalogSearch) ||
            (m.Name ?? string.Empty).IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
            (m.Author ?? string.Empty).IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
            (m.Description ?? string.Empty).IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

        GUILayout.Space(6f);
        var catalogScrollHeight = Mathf.Max(230f, height - 145f);
        var catalogListRect = GUILayoutUtility.GetRect(0f, catalogScrollHeight, GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.ScrollWheel && catalogListRect.Contains(Event.current.mousePosition))
        {
            _catalogScrollPos.y += Event.current.delta.y * 28f;
            Event.current.Use();
        }

        var catalogContentHeight = Mathf.Max(
            catalogScrollHeight,
            filtered.Count * 116f + (filtered.Count == 0 ? 70f : 12f));
        var catalogViewRect = new Rect(
            0f, 0f, Mathf.Max(10f, catalogListRect.width - 20f), catalogContentHeight);
        _catalogScrollPos = GUI.BeginScrollView(
            catalogListRect, _catalogScrollPos, catalogViewRect, false, true,
            GUI.skin.horizontalScrollbar, _wideVerticalScrollbarStyle!);
        GUILayout.BeginArea(new Rect(0f, 0f, catalogViewRect.width, catalogViewRect.height));
        var catalogCardWidth = Mathf.Max(10f, catalogListRect.width - 28f);
        foreach (var item in filtered)
        {
            GUILayout.BeginHorizontal(_cardStyle!, GUILayout.Width(catalogCardWidth));
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Label((item.Name ?? "Без назви") + (string.IsNullOrWhiteSpace(item.Version) ? string.Empty : "  v" + item.Version), _bodyStyle);
            GUILayout.Label((item.Author ?? "TLDModLoader") + " • " + (item.Description ?? string.Empty), _mutedStyle);
            GUILayout.EndVertical();

            var canInstall = IsDirectDownloadUrl(item.DownloadUrl);
            if (GUILayout.Button(canInstall ? "Завантажити в гру" : "Немає файлу", canInstall ? _accentButtonStyle : _disabledButtonStyle, GUILayout.Width(152f), GUILayout.Height(36f)) && canInstall && !_operationBusy)
                _ = DownloadCatalogItemAsync(item);

            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
        }

        if (filtered.Count == 0)
        {
            GUILayout.Space(30f);
            GUILayout.Label(_catalogLoading ? "Завантаження..." : "Каталог порожній.", _statusStyle);
        }

        GUILayout.EndArea();
        GUI.EndScrollView();
        GUILayout.Label(_catalogMessage, _statusStyle);
        GUILayout.EndArea();
    }

    private void DrawNotes(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        GUILayout.Label("Нотатки", _titleStyle);
        GUILayout.Label("Гарячі клавіші, координати, деталі для пошуку — автозбереження у %LOCALAPPDATA%\\HorizonLoader.", _mutedStyle);
        GUILayout.Space(8f);

        GUI.SetNextControlName("HorizonNotes");
        var notesRect = new Rect(
            0f,
            54f,
            Mathf.Max(10f, width),
            Mathf.Max(120f, height - 105f));
        var rect = GUI.TextArea(notesRect, _notes, _notesStyle!);
        var updated = rect;

        if (!string.Equals(updated, _notes, StringComparison.Ordinal))
        {
            _notes = updated;
            if (Time.unscaledTime % 1f < Time.unscaledDeltaTime)
                _ = SaveNotesAsync(_notes);
        }

        GUILayout.Space(5f);
        GUILayout.BeginHorizontal();
        GUILayout.Label(string.Equals(_notes, _lastPersistedNotes, StringComparison.Ordinal) ? "Автозбережено" : "Зміни записуються...", _mutedStyle);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Зберегти зараз", _buttonStyle, GUILayout.Width(140f), GUILayout.Height(30f)))
            _ = SaveNotesAsync(_notes);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void RefreshMods()
    {
        _mods.Clear();

        try
        {
            var plugins = Paths.PluginPath;
            if (!Directory.Exists(plugins))
                return;

            foreach (var file in Directory.EnumerateFiles(plugins, "*.dll", SearchOption.AllDirectories))
            {