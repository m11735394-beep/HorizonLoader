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
/// Lives on its own persistent GameObject so scene changes cannot remove the
/// overlay along with BepInEx's manager/plugin host object.
/// </summary>
public sealed class HorizonOverlayBehaviour : MonoBehaviour
{
    private ManualLogSource? _logger;
    private bool _isOpen;
    private int _lastToggleFrame = -1;
    private Rect _window = new Rect(40, 40, 520, 420);
    private Vector2 _scroll;
    private readonly List<ModEntry> _mods = new();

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

        // The game may re-lock or hide the cursor while the overlay is open.
        // Re-apply the desired state every frame until the menu is closed.
        if (_isOpen)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
    }

    private void ToggleOverlay()
    {
        // Update and OnGUI can both receive the same M key press in one frame.
        // Debounce them so one physical press only toggles the menu once.
        if (_lastToggleFrame == Time.frameCount)
            return;

        _lastToggleFrame = Time.frameCount;
        SetOverlayVisible(!_isOpen);

        if (_isOpen)
            RefreshMods();
    }

    private void RefreshMods()
    {
        _mods.Clear();
        var plugins = Paths.PluginPath;
        if (!System.IO.Directory.Exists(plugins))
            return;

        foreach (var file in System.IO.Directory.EnumerateFiles(plugins, "*.dll", System.IO.SearchOption.AllDirectories))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(file);
            if (!name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
                _mods.Add(new ModEntry(name, file, true));
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(plugins, "*.dll.disabled", System.IO.SearchOption.AllDirectories))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(System.IO.Path.GetFileNameWithoutExtension(file));
            if (!name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
                _mods.Add(new ModEntry(name, file, false));
        }

        _mods.Sort((a, b) => System.StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
    }

    private void ToggleMod(ModEntry mod)
    {
        if (mod.Name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var target = mod.Enabled ? mod.Path : mod.Path.Substring(0, mod.Path.Length - ".disabled".Length);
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
            _logger?.LogInfo($"HorizonLoader: {(mod.Enabled ? "disabled" : "enabled")} {mod.Name} (restart the game to apply).");
        }
        catch (System.Exception ex)
        {
            _logger?.LogWarning($"HorizonLoader: unable to toggle {mod.Name}: {ex.Message}");
        }
    }

    private sealed record ModEntry(string Name, string Path, bool Enabled);

    private void OnDisable()
    {
        SetOverlayVisible(false);
    }

    private void SetOverlayVisible(bool visible)
    {
        _isOpen = visible;
        Cursor.visible = visible;
        Cursor.lockState = CursorLockMode.None;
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

        var previousBackground = GUI.backgroundColor;
        var previousContent = GUI.contentColor;
        var previousColor = GUI.color;

        GUI.backgroundColor = new Color(0.07f, 0.09f, 0.12f, 0.98f);
        GUI.contentColor = Color.white;
        GUI.color = new Color(0.96f, 0.62f, 0.05f, 1f);
        _window = GUI.Window(73194, _window, DrawWindow, "HORIZON LOADER");

        GUI.backgroundColor = previousBackground;
        GUI.contentColor = previousContent;
        GUI.color = previousColor;
    }

    private void DrawWindow(int id)
    {
        GUILayout.Space(4);
        GUILayout.Label("The Long Drive • " + Application.version);
        GUILayout.Label("Target: V2024.11.26b_test");

        if (GUILayout.Button("Refresh installed mods", GUILayout.Height(30)))
            RefreshMods();

        GUILayout.Space(8);
        _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(280));
        if (_mods.Count == 0)
        {
            GUILayout.Label("No BepInEx plugins detected.");
        }
        else
        {
            foreach (var mod in _mods)
            {
                GUILayout.BeginHorizontal("box");
                GUILayout.Label(mod.Name, GUILayout.Width(290));
                GUILayout.Label(mod.Enabled ? "Enabled" : "Disabled", GUILayout.Width(70));
                if (GUILayout.Button(mod.Enabled ? "Disable" : "Enable", GUILayout.Width(80)))
                    ToggleMod(mod);
                GUILayout.EndHorizontal();
            }
        }
        GUILayout.EndScrollView();

        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Close", GUILayout.Width(100)))
            SetOverlayVisible(false);
        GUILayout.EndHorizontal();

        GUI.DragWindow(new Rect(0, 0, 10000, 24));
    }
}
