using BepInEx;
using UnityEngine;

namespace HorizonInGameMenu;

[BepInPlugin("m11735394-beep.horizonloader.ingame", "HorizonLoader In-Game Menu", "1.0.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private bool _visible;
    private Rect _window = new Rect(40, 40, 520, 420);
    private Vector2 _scroll;
    private readonly List<ModEntry> _mods = new();

    private void Awake()
    {
        DontDestroyOnLoad(gameObject);
        RefreshMods();
        Logger.LogInfo("HorizonLoader in-game companion loaded. Press M to toggle.");
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.M))
        {
            SetOverlayVisible(!_visible);
            if (_visible) RefreshMods();
        }

        if (_visible && Input.GetKeyDown(KeyCode.Escape))
            SetOverlayVisible(false);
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
            Logger.LogInfo($"HorizonLoader: {(mod.Enabled ? "disabled" : "enabled")} {mod.Name} (restart the game to apply).");
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning($"HorizonLoader: unable to toggle {mod.Name}: {ex.Message}");
        }
    }

    private sealed record ModEntry(string Name, string Path, bool Enabled);

    private void OnDisable()
    {
        SetOverlayVisible(false);
    }

    private void SetOverlayVisible(bool visible)
    {
        _visible = visible;
        Cursor.visible = visible;
        Cursor.lockState = visible ? CursorLockMode.None : CursorLockMode.Locked;
        if (!visible)
            Cursor.lockState = CursorLockMode.None;
    }

    private void OnGUI()
    {
        if (!_visible)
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
