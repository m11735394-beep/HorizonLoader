using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace HorizonLoader.Localization;

public static class LocalizationService
{
    public static readonly IReadOnlyList<string> SupportedLanguages =
        new[] { "uk", "en", "es", "pt", "de", "fr", "pl", "tr", "zh", "ja" };

    public static readonly IReadOnlyDictionary<string, string> LanguageNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["uk"] = "Українська",
            ["en"] = "English",
            ["es"] = "Español",
            ["pt"] = "Português",
            ["de"] = "Deutsch",
            ["fr"] = "Français",
            ["pl"] = "Polski",
            ["tr"] = "Türkçe",
            ["zh"] = "简体中文",
            ["ja"] = "日本語"
        };

    // Order: uk, en, es, pt, de, fr, pl, tr, zh, ja.
    private static readonly IReadOnlyDictionary<string, string[]> Strings =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["NavHome"] = new[] { "Головна", "Home", "Inicio", "Início", "Startseite", "Accueil", "Strona główna", "Ana Sayfa", "主页", "ホーム" },
            ["NavCatalog"] = new[] { "Каталог", "Catalog", "Catálogo", "Catálogo", "Katalog", "Catalogue", "Katalog", "Katalog", "目录", "カタログ" },
            ["NavInstalled"] = new[] { "Встановлені", "Installed", "Instalados", "Instalados", "Installiert", "Installés", "Zainstalowane", "Yüklü", "已安装", "インストール済み" },
            ["NavLogs"] = new[] { "Логи", "Logs", "Registros", "Logs", "Protokolle", "Journaux", "Logi", "Günlükler", "日志", "ログ" },
            ["NavSettings"] = new[] { "Налаштування", "Settings", "Ajustes", "Configurações", "Einstellungen", "Paramètres", "Ustawienia", "Ayarlar", "设置", "設定" },
            ["OpenMods"] = new[] { "Відкрити папку модів", "Open mods folder", "Abrir carpeta de mods", "Abrir pasta de mods", "Mod-Ordner öffnen", "Ouvrir le dossier des mods", "Otwórz folder modów", "Mod klasörünü aç", "打开模组文件夹", "Modフォルダーを開く" },
            ["HomeTitle"] = new[] { "Готовий до наступного заїзду?", "Ready for the next drive?", "¿Listo para el próximo viaje?", "Pronto para a próxima viagem?", "Bereit für die nächste Fahrt?", "Prêt pour le prochain trajet ?", "Gotowy na kolejną jazdę?", "Sonraki sürüşe hazır mısın?", "准备好下一次旅程了吗？", "次のドライブの準備はできましたか？" },
            ["HomeSubtitle"] = new[] { "Зручний центр модів для The Long Drive — створений для тестової гілки 2024 року.", "A polished mod hub for The Long Drive — built around the 2024 test branch.", "Un centro de mods para The Long Drive, creado para la rama de pruebas de 2024.", "Um hub de mods para The Long Drive, criado para a versão de testes de 2024.", "Ein übersichtliches Mod-Hub für The Long Drive – rund um den Testzweig 2024.", "Un hub de mods soigné pour The Long Drive, conçu pour la branche de test 2024.", "Dopracowane centrum modów do The Long Drive dla gałęzi testowej 2024.", "The Long Drive için 2024 test dalına yönelik düzenli bir mod merkezi.", "为 The Long Drive 打造的模组中心，面向 2024 测试分支。", "The Long Drive の 2024 テスト版向けモッドハブです。" },
            ["LaunchGame"] = new[] { "▶  Запустити The Long Drive", "▶  Launch The Long Drive", "▶  Iniciar The Long Drive", "▶  Iniciar The Long Drive", "▶  The Long Drive starten", "▶  Lancer The Long Drive", "▶  Uruchom The Long Drive", "▶  The Long Drive'ı başlat", "▶  启动 The Long Drive", "▶  The Long Driveを起動" },
            ["LoaderStatusTitle"] = new[] { "СТАН ЗАВАНТАЖУВАЧА МОДІВ", "MOD LOADER STATUS", "ESTADO DEL CARGADOR DE MODS", "STATUS DO CARREGADOR DE MODS", "MOD-LOADER-STATUS", "ÉTAT DU CHARGEUR DE MODS", "STAN LOADERA MODÓW", "MOD YÜKLEYİCİ DURUMU", "模组加载器状态", "MODローダーの状態" },
            ["InstalledModsLabel"] = new[] { "ВСТАНОВЛЕНІ МОДИ", "INSTALLED MODS", "MODS INSTALADOS", "MODS INSTALADOS", "INSTALLIERTE MODS", "MODS INSTALLÉS", "ZAINSTALOWANE MODY", "YÜKLÜ MODLAR", "已安装模组", "インストール済みMOD" },
            ["ActiveLibrary"] = new[] { "активних у твоїй бібліотеці", "active in your library", "activos en tu biblioteca", "ativos na sua biblioteca", "aktive in deiner Bibliothek", "actifs dans votre bibliothèque", "aktywnych w bibliotece", "kütüphanende etkin", "个已在库中启用", "ライブラリで有効" },
            ["CatalogLabel"] = new[] { "КАТАЛОГ", "CATALOG", "CATÁLOGO", "CATÁLOGO", "KATALOG", "CATALOGUE", "KATALOG", "KATALOG", "目录", "カタログ" },
            ["CuratedEntries"] = new[] { "модів у каталозі", "mods in the library", "mods en el catálogo", "mods no catálogo", "Mods im Katalog", "mods dans le catalogue", "modów w katalogu", "katalogdaki modlar", "个模组", "個のMOD" },
            ["DetailsButton"] = new[] { "Детальніше", "Details", "Detalles", "Detalhes", "Details", "Détails", "Szczegóły", "Ayrıntılar", "详情", "詳細" },
            ["TargetBuildLabel"] = new[] { "ЦІЛЬОВА ВЕРСІЯ", "TARGET BUILD", "VERSIÓN OBJETIVO", "VERSÃO ALVO", "ZIELVERSION", "VERSION CIBLE", "WERSJA DOCELOWA", "HEDEF SÜRÜM", "目标版本", "対象ビルド" },
            ["TargetBuildDesc"] = new[] { "майбутня тестова гілка Steam", "Steam upcoming test branch", "rama de pruebas próxima de Steam", "próxima versão de testes da Steam", "kommender Steam-Testzweig", "future branche de test Steam", "nadchodząca gałąź testowa Steam", "Steam yaklaşan test dalı", "Steam 即将推出的测试分支", "Steamの今後のテスト版" },
            ["FeaturedMods"] = new[] { "Рекомендовані моди", "Featured mods", "Mods destacados", "Mods em destaque", "Empfohlene Mods", "Mods à la une", "Polecane mody", "Öne çıkan modlar", "精选模组", "おすすめMOD" },
            ["CatalogTitle"] = new[] { "Обери наступне покращення", "Find your next upgrade", "Encuentra tu próxima mejora", "Encontre sua próxima melhoria", "Finde dein nächstes Upgrade", "Trouvez votre prochaine amélioration", "Znajdź swoje kolejne ulepszenie", "Sonraki yükseltmeni bul", "寻找你的下一个升级", "次のアップグレードを見つけよう" },
            ["CatalogSubtitle"] = new[] { "Живий пошук GitHub • встановлення в один клік • чітка сумісність із версією гри.", "Live GitHub discovery • one-click installs • explicit build compatibility.", "Descubrimiento en vivo de GitHub • instalación con un clic • compatibilidad clara.", "Descoberta ao vivo no GitHub • instalação com um clique • compatibilidade clara.", "Live-GitHub-Suche • Installation per Klick • klare Build-Kompatibilität.", "Découverte GitHub en direct • installation en un clic • compatibilité claire.", "Żywe wyszukiwanie GitHub • instalacja jednym kliknięciem • jasna zgodność.", "Canlı GitHub keşfi • tek tıkla kurulum • net sürüm uyumluluğu.", "实时 GitHub 发现 • 一键安装 • 明确版本兼容性。", "GitHub検索 • ワンクリック導入 • 明確なビルド互換性。" },
            ["AddByUrl"] = new[] { "+ Додати за URL", "+ Add by URL", "+ Añadir por URL", "+ Adicionar por URL", "+ Per URL hinzufügen", "+ Ajouter par URL", "+ Dodaj przez URL", "+ URL ile ekle", "+ 按 URL 添加", "+ URLから追加" },
            ["UrlHint"] = new[] { "GitHub-реліз, репозиторій або пряме посилання на .dll/.zip", "GitHub release, repository URL or direct .dll/.zip URL", "Lanzamiento de GitHub, repositorio o URL directa .dll/.zip", "Release do GitHub, repositório ou URL direta .dll/.zip", "GitHub-Release, Repository-URL oder direkte .dll/.zip-URL", "Release GitHub, URL du dépôt ou URL .dll/.zip directe", "Wydanie GitHub, URL repozytorium lub bezpośredni URL .dll/.zip", "GitHub sürümü, depo URL'si veya doğrudan .dll/.zip URL'si", "GitHub 发布页、仓库 URL 或直接 .dll/.zip 链接", "GitHubリリース、リポジトリURL、直接.dll/.zip URL" },
            ["CompatibilityWarningTitle"] = new[] { "ПОПЕРЕДЖЕННЯ ПРО СУМІСНІСТЬ", "COMPATIBILITY WARNING", "ADVERTENCIA DE COMPATIBILIDAD", "AVISO DE COMPATIBILIDADE", "KOMPATIBILITÄTSWARNUNG", "AVERTISSEMENT DE COMPATIBILITÉ", "OSTRZEŻENIE O ZGODNOŚCI", "UYUMLULUK UYARISI", "兼容性警告", "互換性に関する警告" },
            ["InstalledPageLabel"] = new[] { "ВСТАНОВЛЕНІ", "INSTALLED", "INSTALADOS", "INSTALADOS", "INSTALLIERT", "INSTALLÉS", "ZAINSTALOWANE", "YÜKLÜ", "已安装", "インストール済み" },
            ["GameLogsTitle"] = new[] { "ЛОГИ ГРИ", "GAME LOGS", "REGISTROS DEL JUEGO", "LOGS DO JOGO", "SPIELLOGS", "JOURNAUX DU JEU", "LOGI GRY", "OYUN GÜNLÜKLERİ", "游戏日志", "ゲームログ" },
            ["LogViewer"] = new[] { "Перегляд логу", "Log viewer", "Visor de registros", "Visualizador de logs", "Loganzeige", "Lecteur de journaux", "Przeglądarka logów", "Günlük görüntüleyici", "日志查看器", "ログビューア" },
            ["DeleteMod"] = new[] { "Видалити", "Delete", "Eliminar", "Excluir", "Löschen", "Supprimer", "Usuń", "Sil", "删除", "削除" },
            ["EnableAll"] = new[] { "Увімкнути всі", "Enable all", "Activar todos", "Ativar todos", "Alle aktivieren", "Tout activer", "Włącz wszystkie", "Tümünü etkinleştir", "全部启用", "すべて有効化" },
            ["DisableAll"] = new[] { "Вимкнути всі", "Disable all", "Desactivar todos", "Desativar todos", "Alle deaktivieren", "Tout désactiver", "Wyłącz wszystkie", "Tümünü devre dışı bırak", "全部禁用", "すべて無効化" },
            ["CopyLog"] = new[] { "Скопіювати лог", "Copy log", "Copiar registro", "Copiar log", "Log kopieren", "Copier le journal", "Kopiuj log", "Günlüğü kopyala", "复制日志", "ログをコピー" },
            ["ClearLogView"] = new[] { "Очистити вигляд", "Clear view", "Limpiar vista", "Limpar visualização", "Ansicht leeren", "Effacer l’affichage", "Wyczyść widok", "Görünümü temizle", "清空视图", "表示をクリア" },
            ["OpenLogsFolder"] = new[] { "Відкрити папку логів", "Open log folder", "Abrir carpeta de registros", "Abrir pasta de logs", "Logordner öffnen", "Ouvrir le dossier des journaux", "Otwórz folder logów", "Günlük klasörünü aç", "打开日志文件夹", "ログフォルダーを開く" },
            ["Working"] = new[] { "Робочий", "Working", "Funcionando", "Funcionando", "Funktioniert", "Fonctionnel", "Działa", "Çalışıyor", "正常", "動作中" },
            ["InstalledBadge"] = new[] { "✓ Встановлено", "✓ Installed", "✓ Instalado", "✓ Instalado", "✓ Installiert", "✓ Installé", "✓ Zainstalowano", "✓ Yüklü", "✓ 已安装", "✓ インストール済み" },
            ["BuildProfile"] = new[] { "Профіль збірки", "Build profile", "Perfil de compilación", "Perfil de build", "Build-Profil", "Profil de build", "Profil kompilacji", "Derleme profili", "构建配置", "ビルドプロファイル" },
            ["ShareModPack"] = new[] { "Поділитися збіркою (Скопіювати код)", "Share mod pack (Copy code)", "Compartir paquete (Copiar código)", "Compartilhar pacote (Copiar código)", "Mod-Paket teilen (Code kopieren)", "Partager le pack (copier le code)", "Udostępnij paczkę (kopiuj kod)", "Mod paketini paylaş (kodu kopyala)", "分享模组包（复制代码）", "Modパックを共有（コードをコピー）" },
            ["InstalledTitle"] = new[] { "Твоя бібліотека модів", "Your mod library", "Tu biblioteca de mods", "Sua biblioteca de mods", "Deine Mod-Bibliothek", "Votre bibliothèque de mods", "Twoja biblioteka modów", "Mod kütüphanen", "你的模组库", "あなたのMODライブラリ" },
            ["InstalledSubtitle"] = new[] { "Вмикай або вимикай окремі пакети, не змінюючи каталог.", "Enable or disable individual packages without touching the catalog.", "Activa o desactiva paquetes sin tocar el catálogo.", "Ative ou desative pacotes sem alterar o catálogo.", "Pakete aktivieren oder deaktivieren, ohne den Katalog zu ändern.", "Activez ou désactivez des paquets sans modifier le catalogue.", "Włączaj lub wyłączaj pakiety bez zmiany katalogu.", "Kataloğa dokunmadan paketleri etkinleştir.", "无需修改目录即可启用或禁用单个包。", "カタログを変更せずにパッケージを有効化・無効化。" },
            ["NoMods"] = new[] { "Модів ще немає. Відкрий Каталог і обери своє перше покращення.", "No mods installed yet. Open Catalog to pick your first upgrade.", "Aún no hay mods instalados. Abre el Catálogo.", "Nenhum mod instalado. Abra o Catálogo.", "Noch keine Mods installiert. Öffne den Katalog.", "Aucun mod installé. Ouvrez le catalogue.", "Brak zainstalowanych modów. Otwórz katalog.", "Henüz mod yok. Kataloğu aç.", "尚未安装模组，请打开目录。", "まだMODがありません。カタログを開いてください。" },
            ["SettingsTitle"] = new[] { "Налаштування лаунчера", "Launcher configuration", "Configuración del lanzador", "Configuração do launcher", "Launcher-Konfiguration", "Configuration du launcher", "Konfiguracja launchera", "Başlatıcı ayarları", "启动器配置", "ランチャー設定" },
            ["SettingsSubtitle"] = new[] { "Усе зберігається локально; шляхи потрібні лише для встановлення та запуску гри.", "Everything is kept local; paths are only used to install and launch your game.", "Todo se guarda localmente; las rutas solo sirven para instalar y ejecutar el juego.", "Tudo é salvo localmente; os caminhos só são usados para instalar e iniciar o jogo.", "Alles bleibt lokal; Pfade werden nur zur Installation und zum Starten verwendet.", "Tout reste local ; les chemins servent uniquement à installer et lancer le jeu.", "Wszystko jest lokalne; ścieżki służą tylko do instalacji i uruchamiania gry.", "Her şey yerelde tutulur; yollar yalnızca kurulum ve oyun başlatmak için kullanılır.", "所有数据均保存在本地；路径仅用于安装和启动游戏。", "データはローカル保存。パスはゲームの導入と起動にのみ使用します。" },
            ["PathsTitle"] = new[] { "Шляхи та гра", "Paths & game", "Rutas y juego", "Caminhos e jogo", "Pfade & Spiel", "Chemins et jeu", "Ścieżki i gra", "Yollar ve oyun", "路径与游戏", "パスとゲーム" },
            ["PathsDesc"] = new[] { "Вкажи HorizonLoader папку The Long Drive та каталог модів.", "Point HorizonLoader at the Steam installation and its mod directory.", "Indica la instalación de Steam y la carpeta de mods.", "Aponte para a instalação Steam e a pasta de mods.", "Zeige HorizonLoader auf die Steam-Installation und den Mod-Ordner.", "Indiquez l’installation Steam et le dossier des mods.", "Wskaż instalację Steam i katalog modów.", "Steam kurulumunu ve mod klasörünü seç.", "指定 Steam 安装目录和模组文件夹。", "Steamのインストール先とMODフォルダーを指定します。" },
            ["GameDirectory"] = new[] { "Папка гри", "Game Directory", "Carpeta del juego", "Pasta do jogo", "Spielordner", "Dossier du jeu", "Folder gry", "Oyun klasörü", "游戏目录", "ゲームフォルダー" },
            ["ModsDirectory"] = new[] { "Папка модів", "Mods Directory", "Carpeta de mods", "Pasta de mods", "Mod-Ordner", "Dossier des mods", "Folder modów", "Mod klasörü", "模组目录", "MODフォルダー" },
            ["Browse"] = new[] { "Огляд...", "Browse...", "Examinar...", "Procurar...", "Durchsuchen...", "Parcourir...", "Przeglądaj...", "Gözat...", "浏览...", "参照..." },
            ["AutoDetect"] = new[] { "Автовизначення", "Auto-detect", "Detección automática", "Detecção automática", "Automatisch erkennen", "Détection automatique", "Wykryj automatycznie", "Otomatik algıla", "自动检测", "自動検出" },
            ["PerformanceTitle"] = new[] { "Продуктивність і мережа", "Performance & network", "Rendimiento y red", "Desempenho e rede", "Leistung & Netzwerk", "Performance et réseau", "Wydajność i sieć", "Performans ve ağ", "性能与网络", "パフォーマンスとネットワーク" },
            ["UseOnlineCatalog"] = new[] { "Використовувати онлайн-каталог", "Use online catalog", "Usar catálogo en línea", "Usar catálogo online", "Online-Katalog verwenden", "Utiliser le catalogue en ligne", "Używaj katalogu online", "Çevrimiçi kataloğu kullan", "使用在线目录", "オンラインカタログを使用" },
            ["AutoTranslateDescriptions"] = new[] { "Автопереклад описів", "Auto-translate descriptions", "Traducir descripciones automáticamente", "Traduzir descrições automaticamente", "Beschreibungen automatisch übersetzen", "Traduire automatiquement les descriptions", "Automatycznie tłumacz opisy", "Açıklamaları otomatik çevir", "自动翻译描述", "説明を自動翻訳" },
            ["Language"] = new[] { "Мова", "Language", "Idioma", "Idioma", "Sprache", "Langue", "Język", "Dil", "语言", "言語" },
            ["SaveSettings"] = new[] { "Зберегти налаштування", "Save settings", "Guardar configuración", "Salvar configurações", "Einstellungen speichern", "Enregistrer les paramètres", "Zapisz ustawienia", "Ayarları kaydet", "保存设置", "設定を保存" },
            ["TrayOpen"] = new[] { "Відкрити HorizonLoader", "Open HorizonLoader", "Abrir HorizonLoader", "Abrir HorizonLoader", "HorizonLoader öffnen", "Ouvrir HorizonLoader", "Otwórz HorizonLoader", "HorizonLoader'ı aç", "打开 HorizonLoader", "HorizonLoaderを開く" },
            ["TrayLaunch"] = new[] { "Запустити гру", "Launch game", "Iniciar juego", "Iniciar jogo", "Spiel starten", "Lancer le jeu", "Uruchom grę", "Oyunu başlat", "启动游戏", "ゲームを起動" },
            ["TrayExit"] = new[] { "Вийти повністю", "Exit completely", "Salir por completo", "Sair completamente", "Vollständig beenden", "Quitter complètement", "Zakończ całkowicie", "Tamamen çık", "完全退出", "完全終了" },
            ["TrayTooltip"] = new[] { "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader" }
        };

    public static string Normalize(string? language)
    {
        return (language ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "uk" or "ua" => "uk",
            "en" => "en",
            "es" => "es",
            "pt" => "pt",
            "de" => "de",
            "fr" => "fr",
            "pl" => "pl",
            "tr" => "tr",
            "zh" => "zh",
            "ja" => "ja",
            _ => "uk"
        };
    }

    public static string T(string key, string? language = null)
    {
        var lang = Normalize(language);
        return Strings.TryGetValue(key, out var values)
            ? values[Array.IndexOf(SupportedLanguages.ToArray(), lang)]
            : key;
    }

    private sealed class OriginalText
    {
        public string Value { get; }
        public OriginalText(string value) => Value = value;
    }

    private static readonly ConditionalWeakTable<DependencyObject, OriginalText> OriginalTexts = new();

    public static void ApplyToVisualTree(DependencyObject root, string? language)
    {
        if (root is null)
            return;

        var lang = Normalize(language);
        ApplyElement(root, lang);

        foreach (var child in EnumerateChildren(root))
            ApplyToVisualTree(child, lang);
    }

    private static void ApplyElement(DependencyObject element, string language)
    {
        if (element is TextBlock textBlock &&
            BindingOperations.GetBindingBase(textBlock, TextBlock.TextProperty) is null &&
            !string.IsNullOrWhiteSpace(textBlock.Text))
        {
            var original = GetOriginal(textBlock, textBlock.Text);
            textBlock.Text = TranslateLiteral(original, language);
        }

        if (element is ContentControl contentControl &&
            BindingOperations.GetBindingBase(contentControl, ContentControl.ContentProperty) is null &&
            contentControl.Content is string text)
        {
            var original = GetOriginal(contentControl, text);
            contentControl.Content = TranslateLiteral(original, language);
        }

        if (BindingOperations.GetBindingBase(element, FrameworkElement.ToolTipProperty) is null &&
            element is FrameworkElement framework &&
            framework.ToolTip is string tooltip &&
            !string.IsNullOrWhiteSpace(tooltip))
        {
            var original = GetOriginal(element, tooltip);
            framework.ToolTip = TranslateLiteral(original, language);
        }
    }

    private static string GetOriginal(DependencyObject element, string value)
    {
        if (OriginalTexts.TryGetValue(element, out var existing))
            return existing.Value;

        OriginalTexts.Add(element, new OriginalText(value));
        return value;
    }

    private static string TranslateLiteral(string value, string language)
    {
        foreach (var entry in Strings)
        {
            var values = entry.Value;
            if (string.Equals(values[0], value, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(values[1], value, StringComparison.OrdinalIgnoreCase))
                return values[Array.IndexOf(SupportedLanguages.ToArray(), language)];
        }

        return value;
    }

    private static IEnumerable<DependencyObject> EnumerateChildren(DependencyObject parent)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
            if (System.Windows.Media.VisualTreeHelper.GetChild(parent, i) is DependencyObject child)
                yield return child;

        if (parent is ContentControl { Content: DependencyObject content })
            yield return content;

        if (parent is ItemsControl itemsControl)
        {
            foreach (var item in itemsControl.Items)
                if (itemsControl.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject itemContainer)
                    yield return itemContainer;
        }
    }
}
