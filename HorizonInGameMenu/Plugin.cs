using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace HorizonInGameMenu;

[BepInPlugin("m11735394-beep.horizonloader.ingame", "HorizonLoader In-Game Menu", "1.0.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private void Awake()
    {
        var host = new GameObject("HorizonInGameMenuHost");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        host.AddComponent<HorizonOverlayBehaviour>().Initialize(Logger);

        Logger.LogInfo("HorizonLoader in-game companion loaded. Press M to toggle.");
    }
}

/// <summary>
/// Persistent in-game mod menu. The overlay takes temporary ownership of the
/// cursor while open and restores the exact game cursor state when it closes.
/// </summary>
public sealed class HorizonOverlayBehaviour : MonoBehaviour
{
    private const int WindowId = 73194;
    private const float WindowWidth = 540f;
    private const float WindowHeight = 420f;

    private static readonly Color WindowColor = new Color(0.06f, 0.08f, 0.11f, 0.96f);
    private static readonly Color BorderColor = new Color(0.17f, 0.21f, 0.27f, 1f);
    private static readonly Color AccentColor = new Color(0.96f, 0.62f, 0.04f, 1f);

    private ManualLogSource? _logger;
    private bool _isOpen;
    private bool _wasCursorVisible;
    private CursorLockMode _prevLockState;
    private bool _windowPositionInitialized;
    private int _lastToggleFrame = -1;

    private Rect _window = new Rect(0f, 0f, WindowWidth, WindowHeight);
    private Vector2 _scroll;
    private readonly List<ModEntry> _mods = new List<ModEntry>();

    private Texture2D? _windowTexture;
    private Texture2D? _rowTexture;
    private Texture2D? _accentLineTexture;
    private Texture2D? _buttonNormalTexture;
    private Texture2D? _buttonHoverTexture;
    private Texture2D? _buttonActiveTexture;
    private Texture2D? _accentNormalTexture;
    private Texture2D? _accentHoverTexture;
    private Texture2D? _accentActiveTexture;
    private Texture2D? _dangerNormalTexture;
    private Texture2D? _dangerHoverTexture;
    private Texture2D? _dangerActiveTexture;
    private Texture2D? _scrollTrackTexture;
    private Texture2D? _scrollThumbTexture;

    private GUIStyle? _windowStyle;
    private GUIStyle? _titleStyle;
    private GUIStyle? _gameLabelStyle;
    private GUIStyle? _subtitleStyle;
    private GUIStyle? _buttonStyle;
    private GUIStyle? _accentButtonStyle;
    private GUIStyle? _dangerButtonStyle;
    private GUIStyle? _rowStyle;
    private GUIStyle? _modNameStyle;
    private GUIStyle? _enabledStyle;
    private GUIStyle? _disabledStyle;
    private GUIStyle? _emptyStyle;
    private GUIStyle? _footerStyle;
    private GUIStyle? _scrollbarStyle;

    internal void Initialize(ManualLogSource logger)
    {
        _logger = logger;
        RefreshMods();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.M))
            ToggleOverlay();

        if (_isOpen && Input.GetKeyDown(KeyCode.Escape))
            SetOverlayVisible(false);

        if (_isOpen)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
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
            return;
        }

        _isOpen = false;
        Cursor.visible = _wasCursorVisible;
        Cursor.lockState = _prevLockState;
    }

    private void EnsureWindowPosition()
    {
        if (_windowPositionInitialized)
            return;

        _window = new Rect(
            (Screen.width - WindowWidth) / 2f,
            (Screen.height - WindowHeight) / 2f,
            WindowWidth,
            WindowHeight);
        _windowPositionInitialized = true;
    }

    private void RefreshMods()
    {
        _mods.Clear();

        try
        {
            var plugins = Paths.PluginPath;
            if (!System.IO.Directory.Exists(plugins))
                return;

            foreach (var file in System.IO.Directory.EnumerateFiles(
                         plugins, "*.dll", System.IO.SearchOption.AllDirectories))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(file);
                if (!name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
                    _mods.Add(new ModEntry(name, file, true));
            }

            foreach (var file in System.IO.Directory.EnumerateFiles(
                         plugins, "*.dll.disabled", System.IO.SearchOption.AllDirectories))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(
                    System.IO.Path.GetFileNameWithoutExtension(file));
                if (!name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
                    _mods.Add(new ModEntry(name, file, false));
            }

            _mods.Sort((a, b) =>
                System.StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        }
        catch (System.Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: unable to refresh plugin list: " + ex.Message);
        }
    }

    private void ToggleMod(ModEntry mod)
    {
        if (mod.Name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var target = mod.Enabled
                ? mod.Path
                : mod.Path.Substring(0, mod.Path.Length - ".disabled".Length);
            var disabled = target + ".disabled";

            if (mod.Enabled && System.IO.File.Exists(target))
            {
                if (System.IO.File.Exists(disabled))
                    System.IO.File.Delete(disabled);

                System.IO.File.Move(target, disabled);
            }
            else if (!mod.Enabled && System.IO.File.Exists(disabled))
            {
                if (System.IO.File.Exists(target))
                    System.IO.File.Delete(target);

                System.IO.File.Move(disabled, target);
            }

            RefreshMods();
            _logger?.LogInfo(
                "HorizonLoader: " + (mod.Enabled ? "disabled " : "enabled ") +
                mod.Name + " (restart the game to apply).");
        }
        catch (System.Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: unable to toggle " + mod.Name + ": " + ex.Message);
        }
    }

    private sealed record ModEntry(string Name, string Path, bool Enabled);

    private void OnDisable()
    {
        SetOverlayVisible(false);
    }

    private void OnDestroy()
    {
        SetOverlayVisible(false);
        DestroyUiResources();
    }

    private void OnGUI()
    {
        var currentEvent = Event.current;
        if (currentEvent != null &&
            currentEvent.type == EventType.KeyDown &&
            currentEvent.keyCode == KeyCode.M)
        {
            ToggleOverlay();
            currentEvent.Use();
        }

        if (!_isOpen)
            return;

        currentEvent = Event.current;
        if (currentEvent != null)
        {
            if (currentEvent.type == EventType.KeyDown &&
                currentEvent.keyCode == KeyCode.Escape)
            {
                SetOverlayVisible(false);
                currentEvent.Use();
                return;
            }

            if (IsMouseInput(currentEvent.type) && !_window.Contains(currentEvent.mousePosition))
                currentEvent.Use();

            if (currentEvent.type == EventType.KeyDown ||
                currentEvent.type == EventType.KeyUp)
            {
                currentEvent.Use();
            }
        }

        EnsureStyles();

        var previousBackground = GUI.backgroundColor;
        var previousContent = GUI.contentColor;
        var previousColor = GUI.color;

        try
        {
            GUI.backgroundColor = Color.white;
            GUI.contentColor = Color.white;
            GUI.color = Color.white;
            _window = GUI.Window(
                WindowId,
                _window,
                DrawWindow,
                GUIContent.none,
                _windowStyle!);
        }
        finally
        {
            GUI.backgroundColor = previousBackground;
            GUI.contentColor = previousContent;
            GUI.color = previousColor;
        }
    }

    private static bool IsMouseInput(EventType type)
    {
        return type == EventType.MouseDown ||
               type == EventType.MouseUp ||
               type == EventType.MouseDrag ||
               type == EventType.ScrollWheel;
    }

    private void EnsureStyles()
    {
        if (_windowStyle != null)
            return;

        _windowTexture = CreateNineSliceTexture(WindowColor, BorderColor);
        _rowTexture = CreateNineSliceTexture(
            new Color(0.085f, 0.105f, 0.14f, 1f),
            new Color(0.13f, 0.16f, 0.21f, 1f));
        _accentLineTexture = CreateSolidTexture(AccentColor);

        _buttonNormalTexture = CreateNineSliceTexture(
            new Color(0.13f, 0.16f, 0.21f, 1f),
            new Color(0.21f, 0.25f, 0.31f, 1f));
        _buttonHoverTexture = CreateNineSliceTexture(
            new Color(0.18f, 0.22f, 0.29f, 1f),
            new Color(0.31f, 0.37f, 0.45f, 1f));
        _buttonActiveTexture = CreateNineSliceTexture(
            new Color(0.10f, 0.13f, 0.18f, 1f),
            new Color(0.24f, 0.29f, 0.36f, 1f));

        _accentNormalTexture = CreateNineSliceTexture(
            new Color(0.72f, 0.34f, 0.02f, 1f),
            new Color(0.90f, 0.48f, 0.03f, 1f));
        _accentHoverTexture = CreateNineSliceTexture(
            new Color(0.88f, 0.48f, 0.02f, 1f),
            new Color(1f, 0.65f, 0.05f, 1f));
        _accentActiveTexture = CreateNineSliceTexture(
            new Color(0.60f, 0.27f, 0.01f, 1f),
            new Color(0.78f, 0.38f, 0.02f, 1f));

        _dangerNormalTexture = CreateNineSliceTexture(
            new Color(0.27f, 0.12f, 0.12f, 1f),
            new Color(0.43f, 0.20f, 0.18f, 1f));
        _dangerHoverTexture = CreateNineSliceTexture(
            new Color(0.38f, 0.16f, 0.15f, 1f),
            new Color(0.60f, 0.25f, 0.22f, 1f));
        _dangerActiveTexture = CreateNineSliceTexture(
            new Color(0.20f, 0.09f, 0.09f, 1f),
            new Color(0.38f, 0.16f, 0.15f, 1f));

        _scrollTrackTexture = CreateSolidTexture(new Color(0.05f, 0.07f, 0.10f, 1f));
        _scrollThumbTexture = CreateNineSliceTexture(
            new Color(0.26f, 0.31f, 0.39f, 1f),
            new Color(0.34f, 0.40f, 0.49f, 1f));

        _windowStyle = new GUIStyle(GUI.skin.window)
        {
            padding = new RectOffset(18, 18, 17, 14),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1),
            alignment = TextAnchor.UpperLeft
        };
        SetStyleBackground(_windowStyle, _windowTexture);

        _titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false
        };
        _titleStyle.normal.textColor = AccentColor;

        _gameLabelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleRight,
            wordWrap = false
        };
        _gameLabelStyle.normal.textColor = new Color(0.58f, 0.64f, 0.72f, 1f);

        _subtitleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false
        };
        _subtitleStyle.normal.textColor = new Color(0.78f, 0.82f, 0.88f, 1f);

        _buttonStyle = CreateButtonStyle(
            _buttonNormalTexture, _buttonHoverTexture, _buttonActiveTexture,
            Color.white, 14);
        _accentButtonStyle = CreateButtonStyle(
            _accentNormalTexture, _accentHoverTexture, _accentActiveTexture,
            Color.white, 14);
        _dangerButtonStyle = CreateButtonStyle(
            _dangerNormalTexture, _dangerHoverTexture, _dangerActiveTexture,
            new Color(1f, 0.86f, 0.84f, 1f), 14);

        _rowStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(10, 8, 4, 4),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1),
            alignment = TextAnchor.MiddleLeft
        };
        SetStyleBackground(_rowStyle, _rowTexture);

        _modNameStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            alignment = TextAnchor.MiddleLeft,
            clipping = TextClipping.Ellipsis,
            wordWrap = false
        };
        _modNameStyle.normal.textColor = new Color(0.93f, 0.95f, 0.98f, 1f);

        _enabledStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 13,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        _enabledStyle.normal.textColor = new Color(0.47f, 0.84f, 0.63f, 1f);

        _disabledStyle = new GUIStyle(_enabledStyle);
        _disabledStyle.normal.textColor = new Color(0.62f, 0.67f, 0.74f, 1f);

        _emptyStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = true
        };
        _emptyStyle.normal.textColor = new Color(0.62f, 0.67f, 0.74f, 1f);

        _footerStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            fontStyle = FontStyle.Italic,
            alignment = TextAnchor.MiddleLeft
        };
        _footerStyle.normal.textColor = new Color(0.56f, 0.62f, 0.70f, 1f);

        _scrollbarStyle = new GUIStyle(GUI.skin.verticalScrollbar);
        _scrollbarStyle.normal.background = _scrollTrackTexture;
        _scrollbarStyle.hover.background = _scrollTrackTexture;
        _scrollbarStyle.active.background = _scrollTrackTexture;
        _scrollbarStyle.fixedWidth = 8f;
    }

    private static GUIStyle CreateButtonStyle(
        Texture2D normal,
        Texture2D hover,
        Texture2D active,
        Color textColor,
        int fontSize)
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
        style.onNormal.background = normal;
        style.onHover.background = hover;
        style.onActive.background = active;
        style.normal.textColor = textColor;
        style.hover.textColor = Color.white;
        style.active.textColor = Color.white;
        style.focused.textColor = Color.white;
        return style;
    }

    private static void SetStyleBackground(GUIStyle style, Texture2D texture)
    {
        style.normal.background = texture;
        style.hover.background = texture;
        style.active.background = texture;
        style.focused.background = texture;
        style.onNormal.background = texture;
        style.onHover.background = texture;
        style.onActive.background = texture;
    }

    private static Texture2D CreateSolidTexture(Color color)
    {
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        texture.hideFlags = HideFlags.HideAndDontSave;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Point;
        texture.SetPixel(0, 0, color);
        texture.Apply(false, true);
        return texture;
    }

    private static Texture2D CreateNineSliceTexture(Color fill, Color border)
    {
        var texture = new Texture2D(3, 3, TextureFormat.RGBA32, false);
        texture.hideFlags = HideFlags.HideAndDontSave;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Point;

        for (var y = 0; y < 3; y++)
        {
            for (var x = 0; x < 3; x++)
            {
                var isBorder = x == 0 || x == 2 || y == 0 || y == 2;
                texture.SetPixel(x, y, isBorder ? border : fill);
            }
        }

        texture.Apply(false, true);
        return texture;
    }

    private void DrawWindow(int id)
    {
        if (_accentLineTexture != null)
            GUI.DrawTexture(new Rect(0f, 0f, WindowWidth, 3f), _accentLineTexture);

        GUILayout.BeginVertical();
        GUILayout.BeginHorizontal();
        GUILayout.Label("HORIZON LOADER", _titleStyle, GUILayout.ExpandWidth(true));
        GUILayout.Label("THE LONG DRIVE", _gameLabelStyle, GUILayout.Width(116f));
        GUILayout.EndHorizontal();

        GUILayout.Space(3f);
        GUILayout.Label("Керування встановленими модами", _subtitleStyle);
        GUILayout.Space(11f);

        if (GUILayout.Button("Оновити список", _buttonStyle, GUILayout.Height(34f)))
            RefreshMods();

        GUILayout.Space(8f);
        _scroll = GUILayout.BeginScrollView(
            _scroll,
            false,
            true,
            GUIStyle.none,
            _scrollbarStyle!,
            GUILayout.Height(226f));

        if (_mods.Count == 0)
        {
            GUILayout.Space(28f);
            GUILayout.Label("Встановлені BepInEx-плагіни не знайдено.", _emptyStyle, GUILayout.ExpandWidth(true));
        }
        else
        {
            var snapshot = new List<ModEntry>(_mods);
            foreach (var mod in snapshot)
            {
                GUILayout.BeginHorizontal(_rowStyle, GUILayout.Height(42f));
                GUILayout.Label(mod.Name, _modNameStyle, GUILayout.MinWidth(120f), GUILayout.ExpandWidth(true));
                GUILayout.Label(
                    mod.Enabled ? "Увімкнено" : "Вимкнено",
                    mod.Enabled ? _enabledStyle : _disabledStyle,
                    GUILayout.Width(94f));

                var toggleRequested = GUILayout.Button(
                    mod.Enabled ? "Вимкнути" : "Увімкнути",
                    mod.Enabled ? _dangerButtonStyle : _accentButtonStyle,
                    GUILayout.Width(118f),
                    GUILayout.Height(32f));

                GUILayout.EndHorizontal();
                if (toggleRequested)
                {
                    ToggleMod(mod);
                    break;
                }

                GUILayout.Space(5f);
            }
        }

        GUILayout.EndScrollView();
        GUILayout.Space(9f);

        GUILayout.BeginHorizontal();
        GUILayout.Label("Натисніть M, щоб закрити", _footerStyle);
        GUILayout.FlexibleSpace();
        GUILayout.Label("Зміни застосуються після перезапуску гри", _footerStyle);
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        GUI.DragWindow(new Rect(0f, 0f, WindowWidth, 42f));
    }

    private void DestroyUiResources()
    {
        DestroyTexture(_windowTexture);
        DestroyTexture(_rowTexture);
        DestroyTexture(_accentLineTexture);
        DestroyTexture(_buttonNormalTexture);
        DestroyTexture(_buttonHoverTexture);
        DestroyTexture(_buttonActiveTexture);
        DestroyTexture(_accentNormalTexture);
        DestroyTexture(_accentHoverTexture);
        DestroyTexture(_accentActiveTexture);
        DestroyTexture(_dangerNormalTexture);
        DestroyTexture(_dangerHoverTexture);
        DestroyTexture(_dangerActiveTexture);
        DestroyTexture(_scrollTrackTexture);
        DestroyTexture(_scrollThumbTexture);

        _windowTexture = null;
        _rowTexture = null;
        _accentLineTexture = null;
        _buttonNormalTexture = null;
        _buttonHoverTexture = null;
        _buttonActiveTexture = null;
        _accentNormalTexture = null;
        _accentHoverTexture = null;
        _accentActiveTexture = null;
        _dangerNormalTexture = null;
        _dangerHoverTexture = null;
        _dangerActiveTexture = null;
        _scrollTrackTexture = null;
        _scrollThumbTexture = null;
        _windowStyle = null;
    }

    private static void DestroyTexture(Texture2D? texture)
    {
        if (texture != null)
            UnityEngine.Object.Destroy(texture);
    }

    private sealed record ModEntry(string Name, string Path, bool Enabled);
}
