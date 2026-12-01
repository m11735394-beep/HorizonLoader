using BepInEx;
using UnityEngine;

namespace HorizonInGameMenu;

[BepInPlugin("m11735394-beep.horizonloader.ingame", "HorizonLoader In-Game Menu", "1.0.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private bool _visible;
    private Rect _window = new Rect(40, 40, 520, 420);
    private Vector2 _scroll;
    private readonly List<string> _mods = new();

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
            _visible = !_visible;
            if (_visible) RefreshMods();
        }
    }

    private void RefreshMods()
    {
        _mods.Clear();
        var plugins = System.IO.Path.Combine(Paths.PluginPath);
        if (!System.IO.Directory.Exists(plugins))
            return;

        foreach (var file in System.IO.Directory.EnumerateFiles(plugins, "*.dll", System.IO.SearchOption.AllDirectories))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(file);
            if (!name.Equals("HorizonInGameMenu", System.StringComparison.OrdinalIgnoreCase))
                _mods.Add(name);
        }
        _mods.Sort(System.StringComparer.OrdinalIgnoreCase);
    }

    private void OnGUI()
    {
        if (!_visible)
            return;

        GUI.color = new Color(0.96f, 0.62f, 0.05f, 1f);
        _window = GUI.Window(73194, _window, DrawWindow, "HORIZON LOADER");
        GUI.color = Color.white;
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
                GUILayout.Label(mod, GUILayout.Width(330));
                GUILayout.FlexibleSpace();
                GUILayout.Label("Installed");
                GUILayout.EndHorizontal();
            }
        }
        GUILayout.EndScrollView();

        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Close", GUILayout.Width(100)))
            _visible = false;
        GUILayout.EndHorizontal();

        GUI.DragWindow(new Rect(0, 0, 10000, 24));
    }
}
