using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using BepInEx.Logging;

namespace HorizonInGameMenu;

internal sealed class CharacterCustomizationService
{
    private sealed class State
    {
        public Color Top = Color.white;
        public Color Bottom = Color.white;
        public Color Headwear = Color.white;
        public Color Hair = Color.white;
        public Color Skin = new Color(0.76f, 0.58f, 0.44f, 1f);
        public bool Hat = true;
        public bool Glasses = true;
        public bool Beard = true;
        public float Height = 1f;
    }

    private readonly ManualLogSource? _logger;
    private State _state = new State();
    private readonly Dictionary<Transform, Vector3> _baseScales = new Dictionary<Transform, Vector3>();
    private string _status = "Модель гравця ще не знайдена.";
    private bool _discovered;

    public CharacterCustomizationService(ManualLogSource? logger) => _logger = logger;

    public void Draw()
    {
        var player = FindPlayer();
        if (player is null)
        {
            GUILayout.Label("Персонаж", Style(17, FontStyle.Bold, Color.white));
            GUILayout.Space(8);
            GUILayout.Label(_status, Style(12, FontStyle.Normal, new Color(0.65f,0.70f,0.78f,1f)));
            if (GUILayout.Button("Повторити пошук", GUILayout.Height(34)))
            {
                _discovered = false;
                player = FindPlayer();
            }
            return;
        }

        GUILayout.Label("Персонаж", Style(17, FontStyle.Bold, Color.white));
        GUILayout.Label("fpscontroller • налаштування застосовуються одразу та зберігаються у HorizonCore/character.json.",
            Style(11, FontStyle.Normal, new Color(0.60f,0.66f,0.75f,1f)));
        GUILayout.Space(10);

        GUILayout.Label("Пресети", Style(12, FontStyle.Bold, new Color(0.75f,0.90f,0.92f,1f)));
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Класичний", GUILayout.Height(30))) ApplyPreset("classic");
        if (GUILayout.Button("Пустеля", GUILayout.Height(30))) ApplyPreset("desert");
        if (GUILayout.Button("Нічний", GUILayout.Height(30))) ApplyPreset("night");
        GUILayout.EndHorizontal();
        GUILayout.Space(10);

        DrawColor("Верх", ref _state.Top, player);
        DrawColor("Низ", ref _state.Bottom, player);
        DrawColor("Головний убір", ref _state.Headwear, player);
        DrawColor("Волосся / борода", ref _state.Hair, player);
        DrawColor("Шкіра", ref _state.Skin, player);

        GUILayout.Space(6);
        GUILayout.Label("Аксесуари", Style(12, FontStyle.Bold, new Color(0.75f,0.90f,0.92f,1f)));
        DrawToggle("Капелюх", ref _state.Hat, player, "hat|cap");
        DrawToggle("Окуляри", ref _state.Glasses, player, "glass|spectacle");
        DrawToggle("Борода / вуса", ref _state.Beard, player, "beard|mustache|moustache");

        GUILayout.Space(6);
        GUILayout.Label("Зріст", Style(12, FontStyle.Bold, new Color(0.75f,0.90f,0.92f,1f)));
        var height = GUILayout.HorizontalSlider(_state.Height, 0.7f, 1.4f);
        if (Math.Abs(height - _state.Height) > 0.001f)
        {
            _state.Height = height;
            ApplyHeight(player);
            Save();
        }
        GUILayout.Label($"{_state.Height:0.00}x", Style(11, FontStyle.Bold, Color.white));

        if (GUILayout.Button("Зберегти налаштування", GUILayout.Height(34)))
            Save();

        GUILayout.Space(5);
        GUILayout.Label(_status, Style(10, FontStyle.Normal, new Color(0.55f,0.90f,0.70f,1f)));
    }

    private void DrawColor(string label, ref Color color, GameObject player)
    {
        GUILayout.Label(label, Style(11, FontStyle.Bold, Color.white));
        GUILayout.BeginHorizontal();
        color.r = GUILayout.HorizontalSlider(color.r, 0f, 1f);
        color.g = GUILayout.HorizontalSlider(color.g, 0f, 1f);
        color.b = GUILayout.HorizontalSlider(color.b, 0f, 1f);
        GUILayout.EndHorizontal();
        ApplyColor(player, label, color);
    }

    private void DrawToggle(string label, ref bool enabled, GameObject player, string aliases)
    {
        var next = GUILayout.Toggle(enabled, label);
        if (next != enabled)
        {
            enabled = next;
            SetAccessory(player, aliases, enabled);
            Save();
        }
    }

    private void ApplyPreset(string preset)
    {
        switch (preset)
        {
            case "desert":
                _state.Top = new Color(0.48f,0.38f,0.24f); _state.Bottom = new Color(0.22f,0.20f,0.16f);
                _state.Headwear = new Color(0.70f,0.55f,0.30f); _state.Hair = new Color(0.18f,0.12f,0.07f); break;
            case "night":
                _state.Top = new Color(0.10f,0.14f,0.20f); _state.Bottom = new Color(0.06f,0.07f,0.10f);
                _state.Headwear = new Color(0.12f,0.18f,0.22f); _state.Hair = new Color(0.04f,0.04f,0.05f); break;
            default:
                _state.Top = Color.white; _state.Bottom = new Color(0.20f,0.22f,0.25f);
                _state.Headwear = new Color(0.16f,0.18f,0.20f); _state.Hair = new Color(0.18f,0.12f,0.07f); break;
        }
        var player = FindPlayer();
        if (player is not null)
        {
            ApplyAllColors(player);
            Save();
        }
    }

    private void ApplyAllColors(GameObject player)
    {
        ApplyColor(player, "Верх", _state.Top);
        ApplyColor(player, "Низ", _state.Bottom);
        ApplyColor(player, "Головний убір", _state.Headwear);
        ApplyColor(player, "Волосся / борода", _state.Hair);
        ApplyColor(player, "Шкіра", _state.Skin);
        ApplyHeight(player);
        SetAccessory(player, "hat|cap", _state.Hat);
        SetAccessory(player, "glass|spectacle", _state.Glasses);
        SetAccessory(player, "beard|mustache|moustache", _state.Beard);
    }

    private void ApplyColor(GameObject player, string semantic, Color color)
    {
        var aliases = semantic switch
        {
            "Верх" => "shirt|top|jacket|coat|hoodie|torso",
            "Низ" => "pants|trouser|bottom|jeans|leg",
            "Головний убір" => "hat|cap|helmet",
            "Волосся / борода" => "hair|beard|mustache|moustache",
            _ => "skin|body|face|head"
        };
        foreach (var renderer in player.GetComponentsInChildren<Renderer>(true))
        {
            var n = renderer.gameObject.name.ToLowerInvariant();
            if (!Matches(n, aliases)) continue;
            try
            {
                var material = renderer.material;
                if (material is not null && material.HasProperty("_Color"))
                    material.color = color;
            }
            catch { }
        }
    }

    private void SetAccessory(GameObject player, string aliases, bool enabled)
    {
        foreach (var transform in player.GetComponentsInChildren<Transform>(true))
        {
            var n = transform.gameObject.name.ToLowerInvariant();
            if (Matches(n, aliases) && transform != player.transform)
                transform.gameObject.SetActive(enabled);
        }
    }

    private void ApplyHeight(GameObject player)
    {
        if (_baseScales.Count == 0)
        {
            foreach (var t in player.GetComponentsInChildren<Transform>(true))
                if (t != player.transform) _baseScales[t] = t.localScale;
        }
        player.transform.localScale = Vector3.one * _state.Height;
    }

    private GameObject? FindPlayer()
    {
        var direct = GameObject.Find("fpscontroller");
        if (direct is not null)
        {
            if (!_discovered) { Load(); _discovered = true; ApplyAllColors(direct); }
            _status = "fpscontroller знайдено.";
            return direct;
        }

        try
        {
            var all = Resources.FindObjectsOfTypeAll<GameObject>();
            var player = all.FirstOrDefault(x => x.name.Equals("fpscontroller", StringComparison.OrdinalIgnoreCase) && x.scene.IsValid());
            if (player is not null)
            {
                if (!_discovered) { Load(); _discovered = true; ApplyAllColors(player); }
                _status = "fpscontroller знайдено.";
                return player;
            }
        }
        catch (Exception ex) { _logger?.LogDebug("Character search failed: " + ex.Message); }
        _status = "fpscontroller не знайдено у поточній сцені.";
        return null;
    }

    private static bool Matches(string value, string aliases) =>
        aliases.Split('|').Any(alias => value.IndexOf(alias, StringComparison.OrdinalIgnoreCase) >= 0);

    private static GUIStyle Style(int size, FontStyle font, Color color) =>
        new GUIStyle(GUI.skin.label) { fontSize=size, fontStyle=font, wordWrap=true, normal={ textColor=color } };

    private string ConfigPath
    {
        get
        {
            var root = Directory.GetParent(Application.dataPath)?.FullName ?? AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(root, "HorizonCore", "character.json");
        }
    }

    private void Save()
    {
        try
        {
            var json = JsonUtility.ToJson(_state, true);
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath, json);
            _status = "Налаштування персонажа збережено.";
        }
        catch (Exception ex) { _logger?.LogWarning("Character customization save failed: " + ex.Message); }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return;
            var json = File.ReadAllText(ConfigPath);
            var state = JsonUtility.FromJson<State>(json);
            if (state is not null) _state = state;
        }
        catch (Exception ex) { _logger?.LogDebug("Character customization load failed: " + ex.Message); }
    }
}
