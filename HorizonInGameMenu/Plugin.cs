using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Bootstrap;
using UnityEngine;

namespace HorizonInGameMenu;

[BepInPlugin("m11735394-beep.horizonloader.ingame", "HorizonLoader In-Game Overlay", "1.1.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private void Awake()
    {
        var host = new GameObject("HorizonInGameMenuHost");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        host.AddComponent<HorizonOverlayBehaviour>().Initialize(Logger);
        PersistVerifiedPlugins();
        Logger.LogInfo("HorizonLoader Steam-style in-game overlay loaded. Press M to toggle.");
    }

    private void PersistVerifiedPlugins()
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader");
            Directory.CreateDirectory(directory);

            var entries = Chainloader.PluginInfos.Values
                .Select(info => new VerifiedPlugin
                {
                    Guid = info.Metadata.GUID,
                    Name = info.Metadata.Name,
                    Version = info.Metadata.Version.ToString(),
                    VerifiedAtUtc = DateTimeOffset.UtcNow
                })
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var path = Path.Combine(directory, "verified_mods.json");
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            var serializer = new DataContractJsonSerializer(typeof(List<VerifiedPlugin>));
            serializer.WriteObject(stream, entries);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Could not persist verified mod list: " + ex.Message);
        }
    }

    [DataContract]
    private sealed class VerifiedPlugin
    {
        [DataMember(Name = "Guid")] public string Guid { get; set; } = string.Empty;
        [DataMember(Name = "Name")] public string Name { get; set; } = string.Empty;
        [DataMember(Name = "Version")] public string Version { get; set; } = string.Empty;
        [DataMember(Name = "VerifiedAtUtc")] public DateTimeOffset VerifiedAtUtc { get; set; }
    }
}

public sealed class HorizonOverlayBehaviour : MonoBehaviour
{
    private const int WindowId = 73194;
    private const float WindowWidth = 760f;
    private const float WindowHeight = 520f;
    private const long MaxDownloadBytes = 512L * 1024L * 1024L;
    private const string RemoteCatalogUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog.json";

    private static readonly Color OverlayColor = new Color(0.005f, 0.008f, 0.012f, 0.54f);
    private static readonly Color WindowColor = new Color(0.0588f, 0.0706f, 0.0980f, 1f);
    private static readonly Color CardColor = new Color(0.0863f, 0.1059f, 0.1490f, 1f);
    private static readonly Color AccentColor = new Color(0.9608f, 0.6157f, 0.0431f, 1f);
    private static readonly Color TextPrimary = new Color(0.94f, 0.96f, 0.99f, 1f);
    private static readonly Color TextSecondary = new Color(0.60f, 0.66f, 0.75f, 1f);
    private static readonly Color GreenColor = new Color(0.34f, 0.84f, 0.57f, 1f);
    private static readonly Color YellowColor = new Color(0.98f, 0.78f, 0.22f, 1f);
    private static readonly Color RedColor = new Color(0.96f, 0.30f, 0.27f, 1f);
    private static readonly Color BorderColor = new Color(0.16f, 0.19f, 0.25f, 1f);

    private readonly HttpClient _http = CreateHttpClient();
    private readonly List<ModEntry> _mods = new List<ModEntry>();
    private readonly List<CatalogItem> _catalog = new List<CatalogItem>();

    private ManualLogSource? _logger;
    private bool _isOpen;
    private bool _wasCursorVisible;
    private CursorLockMode _prevLockState;
    private bool _windowPositionInitialized;
    private int _lastToggleFrame = -1;

    private OverlayTab _tab = OverlayTab.MyMods;
    private Rect _window;
    private string _modSearch = string.Empty;
    private string _catalogSearch = string.Empty;
    private Vector2 _scrollPos;
    private Vector2 _catalogScrollPos;
    private string _notes = string.Empty;
    private string _lastPersistedNotes = string.Empty;
    private string _operationMessage = string.Empty;
    private string _catalogMessage = string.Empty;
    private bool _catalogLoading;
    private bool _operationBusy;
    private float _fps = 60f;
    private float _sessionSeconds;

    private Texture2D? _windowTexture;
    private Texture2D? _panelBgTex;
    private Texture2D? _cardTexture;
    private Texture2D? _buttonNormal;
    private Texture2D? _buttonHover;
    private Texture2D? _buttonActive;
    private Texture2D? _accentButton;
    private Texture2D? _accentHover;
    private Texture2D? _accentActive;
    private Texture2D? _dangerButton;
    private Texture2D? _dangerHover;
    private Texture2D? _dangerActive;
    private Texture2D? _inputTexture;
    private Texture2D? _tabSelectedTexture;

    private GUIStyle? _windowStyle;
    private GUIStyle? _logoStyle;
    private GUIStyle? _clockStyle;
    private GUIStyle? _sessionStyle;
    private GUIStyle? _fpsStyle;
    private GUIStyle? _tabStyle;
    private GUIStyle? _tabSelectedStyle;
    private GUIStyle? _buttonStyle;
    private GUIStyle? _accentButtonStyle;
    private GUIStyle? _dangerButtonStyle;
    private GUIStyle? _disabledButtonStyle;
    private GUIStyle? _inputStyle;
    private GUIStyle? _wideVerticalScrollbarStyle;
    private GUIStyle? _placeholderStyle;
    private GUIStyle? _footerStatusStyle;
    private GUIStyle? _notesStyle;
    private GUIStyle? _cardStyle;
    private GUIStyle? _titleStyle;
    private GUIStyle? _bodyStyle;
    private GUIStyle? _mutedStyle;
    private GUIStyle? _statusStyle;
    private GUIStyle? _closeStyle;

    private enum OverlayTab
    {
        MyMods,
        Catalog,
        Notes
    }

    internal void Initialize(ManualLogSource logger)
    {
        _logger = logger;
        _window = new Rect((Screen.width - WindowWidth) / 2f, (Screen.height - WindowHeight) / 2f, WindowWidth, WindowHeight);
        _windowPositionInitialized = true;
        RefreshMods();
        _notes = LoadNotes();
        _lastPersistedNotes = _notes;
        _ = LoadCatalogInBackground(false);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-InGameOverlay/1.1");
        return client;
    }

    private void Update()
    {
        var delta = Time.unscaledDeltaTime;
        if (delta > 0.0001f)
        {
            var instantFps = 1f / delta;
            _fps = Mathf.Lerp(_fps, instantFps, 1f - Mathf.Exp(-delta * 6f));
        }

        _sessionSeconds += Mathf.Max(0f, delta);

        if (Input.GetKeyDown(KeyCode.M))
            ToggleOverlay();

        if (_isOpen)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            if (Input.GetKeyDown(KeyCode.Escape))
                SetOverlayVisible(false);
        }
    }

    private void LateUpdate()
    {
        if (!_isOpen)
            return;

        // The player camera controller may relock the cursor during Update.
        // LateUpdate runs after regular gameplay scripts and reasserts UI input.
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    private void ToggleOverlay()
    {
        if (_lastToggleFrame == Time.frameCount)
            return;

        _lastToggleFrame = Time.frameCount;
        SetOverlayVisible(!_isOpen);

        if (_isOpen)
        {
            EnsureWindowPosition();
            RefreshMods();
            _ = LoadCatalogInBackground(false);
        }
    }

    private void SetOverlayVisible(bool visible)
    {
        if (_isOpen == visible)
            return;

        if (visible)
        {
            _wasCursorVisible = Cursor.visible;
            _prevLockState = Cursor.lockState;
            _isOpen = true;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
        else
        {
            _isOpen = false;
            Cursor.visible = _wasCursorVisible;
            Cursor.lockState = _prevLockState;
        }
    }

    private void EnsureWindowPosition()
    {
        if (!_windowPositionInitialized)
        {
            _window = new Rect((Screen.width - WindowWidth) / 2f, (Screen.height - WindowHeight) / 2f, WindowWidth, WindowHeight);
            _windowPositionInitialized = true;
        }

        _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width - WindowWidth));
        _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height - WindowHeight));
    }

    private void OnGUI()
    {
        if (!_isOpen)
            return;

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        EnsureStyles();
        EnsureWindowPosition();

        var oldDepth = GUI.depth;
        var oldColor = GUI.color;
        var oldBackground = GUI.backgroundColor;
        var oldContent = GUI.contentColor;

        try
        {
            GUI.depth = -1000;
            GUI.color = OverlayColor;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);

            GUI.color = Color.white;
            GUI.backgroundColor = Color.white;
            GUI.contentColor = Color.white;
            _window = GUI.Window(WindowId, _window, DrawWindow, GUIContent.none, _windowStyle!);

            var e = Event.current;
            if (e != null)
            {
                if (e.type != EventType.Used &&
                    (e.type == EventType.MouseDown || e.type == EventType.MouseUp ||
                     e.type == EventType.MouseDrag || e.type == EventType.ScrollWheel))
                {
                    // Consume unhandled clicks inside the panel too, so blank
                    // overlay space never leaks mouse input into the game.
                    e.Use();
                }

                if (e.type == EventType.KeyDown || e.type == EventType.KeyUp)
                    e.Use();
            }
        }
        finally
        {
            GUI.depth = oldDepth;
            GUI.color = oldColor;
            GUI.backgroundColor = oldBackground;
            GUI.contentColor = oldContent;
        }
    }

    private void DrawWindow(int id)
    {
        var panelRect = new Rect(0f, 0f, _window.width, _window.height);
        GUI.DrawTexture(panelRect, _panelBgTex!, ScaleMode.StretchToFill, false);

        GUILayout.BeginVertical();
        DrawStatusBar();
        GUILayout.Space(8f);
        DrawTabs();
        GUILayout.Space(8f);

        // Fixed coordinates keep the tab content directly below the tab buttons.
        var contentRect = new Rect(
            18f,
            88f,
            Mathf.Max(10f, _window.width - 36f),
            Mathf.Max(10f, _window.height - 126f));

        GUILayout.BeginArea(contentRect);
        try
        {
            switch (_tab)
            {
                case OverlayTab.MyMods:
                    try { DrawMyMods(contentRect.width, contentRect.height); }
                    catch (Exception ex) { GUILayout.Label("Error: " + ex.Message, _statusStyle); }
                    break;

                case OverlayTab.Catalog:
                    try { DrawCatalog(contentRect.width, contentRect.height); }
                    catch (Exception ex) { GUILayout.Label("Error: " + ex.Message, _statusStyle); }
                    break;

                case OverlayTab.Notes:
                    try { DrawNotes(contentRect.width, contentRect.height); }
                    catch (Exception ex) { GUILayout.Label("Error: " + ex.Message, _statusStyle); }
                    break;
            }
        }
        finally
        {
            GUILayout.EndArea();
        }

        GUILayout.EndVertical();
        DrawOverlayFooter(panelRect);

        GUI.DragWindow(new Rect(0f, 0f, WindowWidth, 48f));
    }

    private void DrawOverlayFooter(Rect panelRect)
    {
        const float sidePadding = 18f;
        const float buttonWidth = 235f;
        const float brandWidth = 110f;
        const float gap = 10f;

        var footerY = panelRect.yMax - 28f;
        var backupButtonRect = new Rect(
            panelRect.xMax - sidePadding - buttonWidth,
            footerY - 5f,
            buttonWidth,
            32f);
        var brandRect = new Rect(
            backupButtonRect.xMin - gap - brandWidth,
            footerY,
            brandWidth,
            22f);
        var statusWidth = Mathf.Max(80f, brandRect.xMin - sidePadding - gap);
        var statusRect = new Rect(sidePadding, footerY, statusWidth, 22f);

        var fullStatus = string.IsNullOrWhiteSpace(_operationMessage)
            ? "M — закрити оверлей"
            : _operationMessage;
        var visibleStatus = FitStatusMessage(fullStatus, statusWidth);

        GUI.Label(statusRect, new GUIContent(visibleStatus, fullStatus), _footerStatusStyle!);
        GUI.Label(brandRect, "HorizonLoader", _mutedStyle!);

        if (GUI.Button(
                backupButtonRect,
                _operationBusy ? "Створюю..." : "Зробити швидкий бекап сейву",
                _accentButtonStyle!) && !_operationBusy)
        {
            _ = BackupSavesAsync();
        }
    }

    private string FitStatusMessage(string message, float maxWidth)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;

        var style = _footerStatusStyle!;
        if (style.CalcSize(new GUIContent(message)).x <= maxWidth)
            return message;

        const string ellipsis = "...";
        var low = 0;
        var high = message.Length;

        while (low < high)
        {
            var keepCount = (low + high + 1) / 2;
            var keepLeft = (keepCount + 1) / 2;
            var keepRight = keepCount / 2;
            var candidate = message.Substring(0, keepLeft) + ellipsis +
                (keepRight > 0 ? message.Substring(message.Length - keepRight, keepRight) : string.Empty);

            if (style.CalcSize(new GUIContent(candidate)).x <= maxWidth)
                low = keepCount;
            else
                high = keepCount - 1;
        }

        if (low <= 0)
            return ellipsis;

        var leftCount = (low + 1) / 2;
        var rightCount = low / 2;
        return message.Substring(0, leftCount) + ellipsis +
            (rightCount > 0 ? message.Substring(message.Length - rightCount, rightCount) : string.Empty);
    }

    private void DrawStatusBar()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("HORIZON OVERLAY", _logoStyle, GUILayout.Width(235f));
        GUILayout.FlexibleSpace();
        GUILayout.Label(DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), _clockStyle, GUILayout.Width(58f));

        var session = TimeSpan.FromSeconds(_sessionSeconds);
        var sessionText = session.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}h {1:00}m", (int)session.TotalHours, session.Minutes)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}m", session.Minutes);

        GUILayout.Label("Сесія " + sessionText, _sessionStyle, GUILayout.Width(92f));

        var fpsStyle = new GUIStyle(_fpsStyle!);
        fpsStyle.normal.textColor = GetFpsColor(Mathf.RoundToInt(_fps));
        GUILayout.Label("FPS " + Mathf.RoundToInt(_fps).ToString(CultureInfo.InvariantCulture), fpsStyle, GUILayout.Width(78f));

        if (GUILayout.Button("✕", _closeStyle, GUILayout.Width(36f), GUILayout.Height(30f)))
            SetOverlayVisible(false);

        GUILayout.EndHorizontal();
    }

    private static Color GetFpsColor(int fps)
    {
        if (fps >= 60) return GreenColor;
        if (fps >= 30) return YellowColor;
        return RedColor;
    }

    private void DrawTabs()
    {
        GUILayout.BeginHorizontal(_cardStyle!);
        if (DrawTab("Мої моди", OverlayTab.MyMods))
            _tab = OverlayTab.MyMods;
        if (DrawTab("Каталог (Встановити в грі)", OverlayTab.Catalog))
        {
            _tab = OverlayTab.Catalog;
            _ = LoadCatalogInBackground(false);
        }
        if (DrawTab("Нотатки", OverlayTab.Notes))
            _tab = OverlayTab.Notes;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    private bool DrawTab(string title, OverlayTab tab)
    {
        return GUILayout.Button(title, _tab == tab ? _tabSelectedStyle : _tabStyle, GUILayout.Height(34f));
    }

    private void DrawMyMods(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        GUILayout.Label("Мої моди", _titleStyle);
        GUILayout.Label("BepInEx\\plugins • увімкнення/вимкнення без виходу з гри", _mutedStyle);
        GUILayout.Space(7f);
        GUI.SetNextControlName("HorizonModSearch");
        var searchRect = GUILayoutUtility.GetRect(0f, 34f, GUILayout.ExpandWidth(true));
        _modSearch = GUI.TextField(searchRect, _modSearch, _inputStyle!);
        if (string.IsNullOrEmpty(_modSearch) &&
            GUI.GetNameOfFocusedControl() != "HorizonModSearch")
        {
            GUI.Label(searchRect, "Пошук модів...", _placeholderStyle!);
        }
        GUILayout.Space(7f);

        var filtered = _mods.Where(m =>
            string.IsNullOrWhiteSpace(_modSearch) ||
            m.Name.IndexOf(_modSearch, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

        var scrollHeight = Mathf.Max(205f, height - 105f);
        var listRect = GUILayoutUtility.GetRect(0f, scrollHeight, GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.ScrollWheel && listRect.Contains(Event.current.mousePosition))
        {
            _scrollPos.y += Event.current.delta.y * 28f;
            Event.current.Use();
        }

        var contentWidth = Mathf.Max(10f, listRect.width - 20f);
        var cardHeight = 48f;
        var totalHeight = Mathf.Max(scrollHeight, filtered.Count * (cardHeight + 5f) + (filtered.Count == 0 ? 70f : 0f));

        _scrollPos = GUI.BeginScrollView(
            listRect,
            _scrollPos,
            new Rect(0f, 0f, contentWidth, totalHeight),
            false,
            true,
            GUI.skin.horizontalScrollbar,
            _wideVerticalScrollbarStyle!);

        var y = 0f;
        foreach (var mod in filtered)
        {
            var cardRect = new Rect(0f, y, contentWidth, cardHeight);
            GUI.DrawTexture(cardRect, _cardTexture!, ScaleMode.StretchToFill, false);

            var textWidth = Mathf.Max(40f, contentWidth - 220f);
            GUI.Label(
                new Rect(12f, y + 7f, textWidth, 34f),
                mod.Name,
                _bodyStyle!);

            GUI.Label(
                new Rect(contentWidth - 202f, y + 7f, 82f, 34f),
                mod.Enabled ? "Увімкнено" : "Вимкнено",
                mod.Enabled ? _fpsStyle! : _mutedStyle!);

            var buttonRect = new Rect(contentWidth - 112f, y + 8f, 102f, 31f);
            if (GUI.Button(
                    buttonRect,
                    mod.Enabled ? "Вимкнути" : "Увімкнути",
                    mod.Enabled ? _dangerButtonStyle! : _accentButtonStyle!))
            {
                ToggleMod(mod);
            }

            y += cardHeight + 5f;
        }

        if (filtered.Count == 0)
        {
            GUI.Label(
                new Rect(12f, 30f, Mathf.Max(10f, contentWidth - 24f), 34f),
                _mods.Count == 0 ? "У BepInEx\\plugins модів не знайдено." : "Нічого не знайдено.",
                _statusStyle!);
        }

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

        var contentWidth = Mathf.Max(10f, catalogListRect.width - 20f);
        var cardHeight = 110f;
        var totalHeight = Mathf.Max(
            catalogScrollHeight,
            filtered.Count * (cardHeight + 6f) + (filtered.Count == 0 ? 70f : 0f));

        _catalogScrollPos = GUI.BeginScrollView(
            catalogListRect,
            _catalogScrollPos,
            new Rect(0f, 0f, contentWidth, totalHeight),
            false,
            true,
            GUI.skin.horizontalScrollbar,
            _wideVerticalScrollbarStyle!);

        var y = 0f;
        foreach (var item in filtered)
        {
            var cardRect = new Rect(0f, y, contentWidth, cardHeight);
            GUI.DrawTexture(cardRect, _cardTexture!, ScaleMode.StretchToFill, false);

            var buttonWidth = 152f;
            var textWidth = Mathf.Max(40f, contentWidth - buttonWidth - 30f);
            var name = (item.Name ?? "Без назви") +
                (string.IsNullOrWhiteSpace(item.Version) ? string.Empty : "  v" + item.Version);
            var description = (item.Author ?? "TLDModLoader") + " • " + (item.Description ?? string.Empty);

            GUI.Label(
                new Rect(12f, y + 10f, textWidth, 32f),
                name,
                _bodyStyle!);
            GUI.Label(
                new Rect(12f, y + 43f, textWidth, 54f),
                description,
                _mutedStyle!);

            var canInstall = IsDirectDownloadUrl(item.DownloadUrl);
            var buttonRect = new Rect(contentWidth - buttonWidth - 10f, y + 37f, buttonWidth, 36f);
            if (GUI.Button(
                    buttonRect,
                    canInstall ? "Завантажити в гру" : "Немає файлу",
                    canInstall ? _accentButtonStyle! : _disabledButtonStyle!))
            {
                if (canInstall && !_operationBusy)
                    _ = DownloadCatalogItemAsync(item);
            }

            y += cardHeight + 6f;
        }

        if (filtered.Count == 0)
        {
            GUI.Label(
                new Rect(12f, 30f, Mathf.Max(10f, contentWidth - 24f), 34f),
                _catalogLoading ? "Завантаження..." : "Каталог порожній.",
                _statusStyle!);
        }

        GUI.EndScrollView();
        GUI.Label(new Rect(0f, catalogScrollHeight + 4f, contentWidth, 24f), _catalogMessage, _statusStyle!);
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
        var updated = GUI.TextArea(notesRect, _notes, _notesStyle!);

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

        var directories = new List<string>();
        try
        {
            var pluginDirectory = Paths.PluginPath;
            if (!string.IsNullOrWhiteSpace(pluginDirectory))
                directories.Add(pluginDirectory);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: BepInEx plugin path unavailable: " + ex.Message);
        }

        try
        {
            var documentsMods = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "TheLongDrive",
                "Mods");
            directories.Add(documentsMods);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: legacy Mods path unavailable: " + ex.Message);
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(directory))
                continue;

            try
            {
                var files = Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories)
                    .Select(path => new { Path = path, Enabled = true })
                    .Concat(Directory.EnumerateFiles(directory, "*.dll.disabled", SearchOption.AllDirectories)
                        .Select(path => new { Path = path, Enabled = false }));

                foreach (var file in files)
                {
                    var name = file.Enabled
                        ? Path.GetFileNameWithoutExtension(file.Path)
                        : Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file.Path));

                    if (name.Equals("HorizonInGameMenu", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string fullPath;
                    try { fullPath = Path.GetFullPath(file.Path); }
                    catch { continue; }

                    if (seenPaths.Add(fullPath))
                        _mods.Add(new ModEntry(name, fullPath, file.Enabled));
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("HorizonLoader: mod list refresh failed for " + directory + ": " + ex.Message);
            }
        }

        _mods.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
    }

    private void ToggleMod(ModEntry mod)
    {
        try
        {
            var enabledPath = mod.Enabled ? mod.Path : mod.Path.Substring(0, mod.Path.Length - ".disabled".Length);
            var disabledPath = enabledPath + ".disabled";

            if (mod.Enabled && File.Exists(enabledPath))
            {
                if (File.Exists(disabledPath)) File.Delete(disabledPath);
                File.Move(enabledPath, disabledPath);
            }
            else if (!mod.Enabled && File.Exists(disabledPath))
            {
                if (File.Exists(enabledPath)) File.Delete(enabledPath);
                File.Move(disabledPath, enabledPath);
            }

            RefreshMods();
            _operationMessage = (mod.Enabled ? "Вимкнено: " : "Увімкнено: ") + mod.Name;
        }
        catch (Exception ex)
        {
            _operationMessage = "Помилка: " + ex.Message;
            _logger?.LogWarning("HorizonLoader: mod toggle failed: " + ex);
        }
    }

    private async Task BackupSavesAsync()
    {
        if (_operationBusy) return;
        _operationBusy = true;
        _operationMessage = "Створюю бекап сейвів...";

        try
        {
            var result = await Task.Run(CreateSaveBackup);
            _operationMessage = "Бекап готовий: " + result;
        }
        catch (Exception ex)
        {
            _operationMessage = "Бекап не створено: " + ex.Message;
            _logger?.LogWarning("HorizonLoader: save backup failed: " + ex);
        }
        finally
        {
            _operationBusy = false;
        }
    }

    private string CreateSaveBackup()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var source = Path.Combine(documents, "TheLongDrive", "Saves");
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException("Папку Documents\\TheLongDrive\\Saves не знайдено.");

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var backupRoot = Path.Combine(localAppData, "HorizonLoader", "SaveBackups");
        Directory.CreateDirectory(backupRoot);

        var target = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
        if (Directory.Exists(target))
            target += "_" + Guid.NewGuid().ToString("N")[..6];

        try
        {
            CopyDirectory(source, target);
            return target;
        }
        catch
        {
            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, true);
            }
            catch { }

            throw;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = directory.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = file.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var target = Path.Combine(destination, relative);
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, target, true);
        }
    }

    private async Task LoadCatalogInBackground(bool forceRefresh)
    {
        if (_catalogLoading) return;

        _catalogLoading = true;
        try
        {
            var local = await ReadLocalCatalogAsync();
            if (local.Count > 0 && !forceRefresh)
            {
                ReplaceCatalog(local);
                _catalogMessage = "Каталог завантажено з локального кешу.";
                return;
            }

            if (local.Count > 0) ReplaceCatalog(local);

            var remote = await DownloadRemoteCatalogAsync();
            if (remote.Count > 0)
            {
                ReplaceCatalog(remote);
                _catalogMessage = "Каталог оновлено з GitHub.";
            }
            else
            {
                _catalogMessage = local.Count > 0 ? "Використовую локальний кеш." : "catalog.json недоступний.";
            }
        }
        catch (Exception ex)
        {
            _catalogMessage = "Каталог недоступний: " + ex.Message;
        }
        finally
        {
            _catalogLoading = false;
        }
    }

    private async Task<List<CatalogItem>> ReadLocalCatalogAsync()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var paths = new[]
        {
            Path.Combine(root, "HorizonLoader", "catalog_cache_v2.json"),
            Path.Combine(root, "HorizonLoader", "catalog.json"),
            Path.Combine(root, "HorizonLoader", "Cache", "catalog_cache_v2.json"),
            Path.Combine(root, "HorizonLoader", "Cache", "catalog.json")
        };

        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) continue;

            try
            {
                var json = await Task.Run(() => File.ReadAllText(path));
                var cache = Deserialize<CatalogCacheV2>(json);
                if (cache?.Items != null && cache.Items.Count > 0 &&
                    cache.FetchedAtUtc.ToUniversalTime() <= DateTime.UtcNow.AddMinutes(5) &&
                    DateTime.UtcNow - cache.FetchedAtUtc.ToUniversalTime() < TimeSpan.FromHours(1))
                    return Sanitize(cache.Items);

                var direct = Deserialize<List<CatalogItem>>(json);
                if (direct != null && direct.Count > 0)
                    return Sanitize(direct);
            }
            catch
            {
            }
        }

        return new List<CatalogItem>();
    }

    private async Task<List<CatalogItem>> DownloadRemoteCatalogAsync()
    {
        var urls = new[]
        {
            RemoteCatalogUrl,
            "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog_cache_v2.json"
        };

        foreach (var url in urls)
        {
            try
            {
                var response = await _http.GetAsync(url);
                if (!response.IsSuccessStatusCode) continue;

                var json = await response.Content.ReadAsStringAsync();
                var cache = Deserialize<CatalogCacheV2>(json);
                if (cache?.Items != null && cache.Items.Count > 0)
                    return Sanitize(cache.Items);

                var direct = Deserialize<List<CatalogItem>>(json);
                if (direct != null && direct.Count > 0)
                    return Sanitize(direct);
            }
            catch
            {
            }
        }

        return new List<CatalogItem>();
    }

    private void ReplaceCatalog(IEnumerable<CatalogItem> items)
    {
        _catalog.Clear();

        foreach (var item in Sanitize(items)
            .Where(i => !string.Equals(i.Name, "HorizonLoader", StringComparison.OrdinalIgnoreCase))
            .GroupBy(GetCatalogIdentity, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(600))
        {
            _catalog.Add(item);
        }

        _catalog.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
    }

    private static List<CatalogItem> Sanitize(IEnumerable<CatalogItem> items)
    {
        return items.Where(i => i != null && !string.IsNullOrWhiteSpace(i.Name)).ToList();
    }

    private static string GetCatalogIdentity(CatalogItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.SourceUrl)) return item.SourceUrl!.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(item.DownloadUrl)) return item.DownloadUrl!.Trim().TrimEnd('/');
        return (item.Name ?? string.Empty).Trim().ToLowerInvariant();
    }

    private async Task DownloadCatalogItemAsync(CatalogItem item)
    {
        if (_operationBusy || !IsDirectDownloadUrl(item.DownloadUrl))
            return;

        _operationBusy = true;
        _operationMessage = "Завантажую " + item.Name + "...";
        var tempRoot = Path.Combine(Path.GetTempPath(), "HorizonLoader");
        Directory.CreateDirectory(tempRoot);
        var extension = item.DownloadUrl!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ".zip" : ".dll";
        var temporary = Path.Combine(tempRoot, Guid.NewGuid().ToString("N") + extension);

        try
        {
            using var response = await _http.GetAsync(item.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength.HasValue &&
                response.Content.Headers.ContentLength.Value > MaxDownloadBytes)
                throw new InvalidOperationException("Файл перевищує ліміт 512 MB.");

            using (var input = await response.Content.ReadAsStreamAsync())
            using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MaxDownloadBytes) throw new InvalidOperationException("Файл перевищує ліміт 512 MB.");
                    await output.WriteAsync(buffer, 0, read);
                }
            }

            Directory.CreateDirectory(Paths.PluginPath);
            if (extension == ".zip")
                await Task.Run(() => ExtractZip(temporary, Paths.PluginPath));
            else
                await Task.Run(() => InstallDll(temporary, Paths.PluginPath, item));

            RefreshMods();
            _operationMessage = item.Name + " встановлено прямо в грі.";
        }
        catch (Exception ex)
        {
            _operationMessage = "Не вдалося встановити " + item.Name + ": " + ex.Message;
            _logger?.LogWarning("HorizonLoader: in-game download failed: " + ex);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            _operationBusy = false;
        }
    }

    private static void InstallDll(string source, string pluginDirectory, CatalogItem item)
    {
        var fileName = !string.IsNullOrWhiteSpace(item.FileName)
            ? SanitizeFileName(item.FileName!)
            : SanitizeFileName(Path.GetFileName(new Uri(item.DownloadUrl!).AbsolutePath));

        if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            fileName += ".dll";

        File.Copy(source, Path.Combine(pluginDirectory, fileName), true);
    }

    private static void ExtractZip(string archivePath, string pluginDirectory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var root = Path.GetFullPath(pluginDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.FullName) || entry.FullName.EndsWith("/", StringComparison.Ordinal))
                continue;

            var destination = Path.GetFullPath(Path.Combine(pluginDirectory, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP містить небезпечний шлях.");

            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

            using var input = entry.Open();
            using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
    }

    private static bool IsDirectDownloadUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.AbsolutePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
               uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    }

    private string LoadNotes()
    {
        try
        {
            var path = GetNotesPath();
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private async Task SaveNotesAsync(string text)
    {
        try
        {
            var path = GetNotesPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            await Task.Run(() => File.WriteAllText(path, text ?? string.Empty, Encoding.UTF8));
            _lastPersistedNotes = text ?? string.Empty;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: note save failed: " + ex.Message);
        }
    }

    private static string GetNotesPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "HorizonLoader", "ingame_notes.txt");
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var ch in name)
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        return string.IsNullOrWhiteSpace(sb.ToString()) ? "HorizonMod.dll" : sb.ToString();
    }

    private static T? Deserialize<T>(string json) where T : class
    {
        try
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return serializer.ReadObject(stream) as T;
        }
        catch
        {
            return null;
        }
    }

    private void EnsureStyles()
    {
        if (_windowStyle != null) return;

        _panelBgTex = CreatePanelTexture(
            Mathf.RoundToInt(WindowWidth),
            Mathf.RoundToInt(WindowHeight),
            new Color(0.06f, 0.08f, 0.11f, 0.98f),
            new Color(0.16f, 0.20f, 0.27f, 1f));
        _windowTexture = CreateNineSlice(WindowColor, BorderColor);
        _cardTexture = CreateNineSlice(CardColor, new Color(0.12f, 0.15f, 0.21f, 1f));

        _buttonNormal = CreateNineSlice(new Color(0.12f, 0.15f, 0.21f, 1f), new Color(0.20f, 0.24f, 0.31f, 1f));
        _buttonHover = CreateNineSlice(new Color(0.18f, 0.22f, 0.29f, 1f), new Color(0.31f, 0.37f, 0.46f, 1f));
        _buttonActive = CreateNineSlice(new Color(0.08f, 0.11f, 0.16f, 1f), new Color(0.23f, 0.28f, 0.36f, 1f));

        _accentButton = CreateNineSlice(new Color(0.68f, 0.32f, 0.015f, 1f), new Color(0.90f, 0.48f, 0.03f, 1f));
        _accentHover = CreateNineSlice(new Color(0.88f, 0.48f, 0.02f, 1f), new Color(1f, 0.66f, 0.07f, 1f));
        _accentActive = CreateNineSlice(new Color(0.55f, 0.24f, 0.01f, 1f), new Color(0.78f, 0.37f, 0.02f, 1f));

        _dangerButton = CreateNineSlice(new Color(0.30f, 0.12f, 0.12f, 1f), new Color(0.45f, 0.18f, 0.17f, 1f));
        _dangerHover = CreateNineSlice(new Color(0.42f, 0.16f, 0.15f, 1f), new Color(0.62f, 0.25f, 0.22f, 1f));
        _dangerActive = CreateNineSlice(new Color(0.20f, 0.08f, 0.08f, 1f), new Color(0.38f, 0.15f, 0.14f, 1f));

        _inputTexture = CreateNineSlice(new Color(0.045f, 0.058f, 0.085f, 1f), new Color(0.17f, 0.21f, 0.29f, 1f));
        _tabSelectedTexture = CreateNineSlice(new Color(0.19f, 0.14f, 0.06f, 1f), new Color(0.74f, 0.45f, 0.02f, 1f));

        _windowStyle = new GUIStyle(GUIStyle.none)
        {
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(0, 0, 0, 0)
        };
        _windowStyle.normal.background = null;
        _windowStyle.hover.background = null;
        _windowStyle.active.background = null;
        _windowStyle.focused.background = null;

        _logoStyle = LabelStyle(18, FontStyle.Bold, AccentColor, TextAnchor.MiddleLeft);
        _clockStyle = LabelStyle(18, FontStyle.Bold, TextPrimary, TextAnchor.MiddleCenter);
        _sessionStyle = LabelStyle(11, FontStyle.Bold, TextSecondary, TextAnchor.MiddleRight);
        _fpsStyle = LabelStyle(12, FontStyle.Bold, GreenColor, TextAnchor.MiddleCenter);

        _tabStyle = ButtonStyle(_buttonNormal!, _buttonHover!, _buttonActive!, TextSecondary, 12);
        _tabSelectedStyle = ButtonStyle(_tabSelectedTexture!, _tabSelectedTexture!, _tabSelectedTexture!, Color.white, 12);
        _buttonStyle = ButtonStyle(_buttonNormal!, _buttonHover!, _buttonActive!, TextPrimary, 12);
        _accentButtonStyle = ButtonStyle(_accentButton!, _accentHover!, _accentActive!, Color.white, 12);
        _dangerButtonStyle = ButtonStyle(_dangerButton!, _dangerHover!, _dangerActive!, Color.white, 12);
        _disabledButtonStyle = ButtonStyle(_buttonNormal!, _buttonNormal!, _buttonNormal!, new Color(0.42f, 0.47f, 0.54f, 1f), 12);

        _inputStyle = new GUIStyle(GUI.skin.textField)
        {
            fontSize = 13,
            padding = new RectOffset(12, 12, 7, 7),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1)
        };
        SetBackground(_inputStyle, _inputTexture!);
        _inputStyle.normal.textColor = TextPrimary;
        _inputStyle.focused.textColor = Color.white;

        _wideVerticalScrollbarStyle = new GUIStyle(GUI.skin.verticalScrollbar)
        {
            fixedWidth = 14f,
            stretchWidth = false
        };

        _placeholderStyle = new GUIStyle(_inputStyle)
        {
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false,
            clipping = TextClipping.Clip
        };
        _placeholderStyle.normal.background = null;
        _placeholderStyle.hover.background = null;
        _placeholderStyle.active.background = null;
        _placeholderStyle.focused.background = null;
        var placeholderColor = new Color(0.48f, 0.53f, 0.62f, 1f);
        _placeholderStyle.normal.textColor = placeholderColor;
        _placeholderStyle.hover.textColor = placeholderColor;
        _placeholderStyle.active.textColor = placeholderColor;
        _placeholderStyle.focused.textColor = placeholderColor;

        _notesStyle = new GUIStyle(_inputStyle)
        {
            alignment = TextAnchor.UpperLeft,
            wordWrap = true,
            padding = new RectOffset(14, 14, 12, 12)
        };

        _cardStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(10, 10, 7, 7),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1)
        };
        SetBackground(_cardStyle, _cardTexture!);

        _titleStyle = LabelStyle(17, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
        _bodyStyle = LabelStyle(13, FontStyle.Normal, TextPrimary, TextAnchor.MiddleLeft);
        _bodyStyle!.wordWrap = true;
        _mutedStyle = LabelStyle(11, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
        _mutedStyle!.wordWrap = true;
        _statusStyle = LabelStyle(11, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
        _statusStyle!.wordWrap = true;
        _footerStatusStyle = new GUIStyle(_statusStyle)
        {
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false,
            clipping = TextClipping.Clip
        };
        _closeStyle = ButtonStyle(_dangerButton!, _dangerHover!, _dangerActive!, TextPrimary, 16);
    }

    private static GUIStyle LabelStyle(int fontSize, FontStyle fontStyle, Color color, TextAnchor alignment)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = fontSize,
            fontStyle = fontStyle,
            alignment = alignment,
            margin = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        style.normal.textColor = color;
        return style;
    }

    private static GUIStyle ButtonStyle(Texture2D normal, Texture2D hover, Texture2D active, Color color, int fontSize)
    {
        var style = new GUIStyle(GUI.skin.button)
        {
            fontSize = fontSize,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            padding = new RectOffset(10, 10, 5, 5),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1),
            fixedHeight = 32f
        };
        style.normal.background = normal;
        style.hover.background = hover;
        style.active.background = active;
        style.focused.background = hover;
        style.normal.textColor = color;
        style.hover.textColor = Color.white;
        style.active.textColor = Color.white;
        style.focused.textColor = Color.white;
        return style;
    }

    private static void SetBackground(GUIStyle style, Texture2D texture)
    {
        style.normal.background = texture;
        style.hover.background = texture;
        style.active.background = texture;
        style.focused.background = texture;
    }

    private static Texture2D CreatePanelTexture(int width, int height, Color fill, Color border)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var edge = x == 0 || x == width - 1 || y == 0 || y == height - 1;
                texture.SetPixel(x, y, edge ? border : fill);
            }
        }

        texture.Apply(false, true);
        return texture;
    }

    private static Texture2D CreateNineSlice(Color fill, Color border)
    {
        var texture = new Texture2D(3, 3, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Point
        };

        for (var y = 0; y < 3; y++)
            for (var x = 0; x < 3; x++)
                texture.SetPixel(x, y, x == 0 || x == 2 || y == 0 || y == 2 ? border : fill);

        texture.Apply(false, true);
        return texture;
    }

    private static void DestroyTexture(Texture2D? texture)
    {
        if (texture != null)
            UnityEngine.Object.Destroy(texture);
    }

    private void OnDisable()
    {
        SetOverlayVisible(false);
    }

    private void OnDestroy()
    {
        SetOverlayVisible(false);
        DestroyTexture(_panelBgTex);
        DestroyTexture(_windowTexture);
        DestroyTexture(_cardTexture);
        DestroyTexture(_buttonNormal);
        DestroyTexture(_buttonHover);
        DestroyTexture(_buttonActive);
        DestroyTexture(_accentButton);
        DestroyTexture(_accentHover);
        DestroyTexture(_accentActive);
        DestroyTexture(_dangerButton);
        DestroyTexture(_dangerHover);
        DestroyTexture(_dangerActive);
        DestroyTexture(_inputTexture);
        DestroyTexture(_tabSelectedTexture);
        _http.Dispose();
    }

    private sealed record ModEntry(string Name, string Path, bool Enabled);

    [DataContract]
    private sealed class CatalogCacheV2
    {
        [DataMember(Name = "fetched_at_utc")]
        public DateTime FetchedAtUtc = default;

        [DataMember(Name = "items")]
        public List<CatalogItem> Items = new List<CatalogItem>();
    }

    [DataContract]
    private sealed class CatalogItem
    {
        [DataMember(Name = "id")] public string? Id = null;
        [DataMember(Name = "name")] public string? Name = null;
        [DataMember(Name = "version")] public string? Version = null;
        [DataMember(Name = "author")] public string? Author = null;
        [DataMember(Name = "description")] public string? Description = null;
        [DataMember(Name = "downloadUrl")] public string? DownloadUrl = null;
        [DataMember(Name = "sourceUrl")] public string? SourceUrl = null;
        [DataMember(Name = "fileName")] public string? FileName = null;
        [DataMember(Name = "supportedGameVersion")] public string? SupportedGameVersion = null;
    }
}