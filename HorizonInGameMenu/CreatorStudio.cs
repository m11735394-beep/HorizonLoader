        EnsureStyles();
        EnsureCreatorStyles();

        if (!IsCreatorStudioAvailable)
        {
            GUILayout.Label(
                "Creator Studio недоступна. Потрібна успішна серверна активація ключа.",
                _mutedStyle!);
            return;
        }

        GUILayout.BeginVertical(GUILayout.Width(width - 8f));
        GUILayout.Label("Creator Studio", _titleStyle!);
        var identity = string.IsNullOrWhiteSpace(_creatorDisplayName)
            ? "Creator"
            : _creatorDisplayName;
        GUILayout.Label(
            "★ " + identity + " • " + _creatorBadgeTitle + " • інструменти зйомки активні.",
            _mutedStyle!);
        GUILayout.Space(8f);

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.MinHeight(45f));