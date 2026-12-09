using System.Globalization;

namespace HorizonInstaller;

public static class InstallerLocalization
{
    public sealed record LanguageOption(string Code, string Name);

    private static readonly IReadOnlyList<LanguageOption> Languages = new[]
    {
        new LanguageOption("uk", "Українська"),
        new LanguageOption("en", "English"),
        new LanguageOption("es", "Español"),
        new LanguageOption("pt", "Português"),
        new LanguageOption("de", "Deutsch"),
        new LanguageOption("fr", "Français"),
        new LanguageOption("pl", "Polski"),
        new LanguageOption("tr", "Türkçe"),
        new LanguageOption("zh", "简体中文"),
        new LanguageOption("ja", "日本語")
    };

    private static readonly Dictionary<string, Dictionary<string, string>> Tables =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["uk"] = new Dictionary<string, string>
            {
                ["title"] = "HorizonLoader",
                ["subtitle"] = "Фірмовий інсталятор",
                ["welcome"] = "Налаштування встановлення",
                ["welcomeHint"] = "Встановіть HorizonLoader у безпечну папку без прав адміністратора.",
                ["language"] = "Мова",
                ["installPath"] = "Папка встановлення",
                ["change"] = "Змінити папку…",
                ["desktop"] = "Створити ярлик на Робочому столі",
                ["startMenu"] = "Додати в меню Пуск",
                ["install"] = "Встановити HorizonLoader",
                ["installing"] = "Встановлення HorizonLoader…",
                ["progress"] = "Розпаковуємо свіже зібране ядро лаунчера",
                ["readyTitle"] = "HorizonLoader готовий",
                ["readyText"] = "Встановлення завершено. Можна одразу запустити лаунчер.",
                ["launch"] = "Запустити HorizonLoader зараз",
                ["close"] = "Закрити",
                ["uninstallTitle"] = "Видалення HorizonLoader",
                ["uninstallText"] = "Оберіть, що саме прибрати з цього ПК.",
                ["removeUserData"] = "Також видалити кеш завантажених модів та конфіг лаунчера",
                ["uninstall"] = "Видалити HorizonLoader",
                ["cancel"] = "Скасувати",
                ["features"] = "Можливості",
                ["feature1"] = "100+ модів в 1 клік",
                ["feature2"] = "Буст FPS та оптимізація",
                ["feature3"] = "Авто-фікс багів 2023",
                ["feature4"] = "Живий онлайн та Creator Studio",
                ["errorTitle"] = "Не вдалося виконати операцію",
                ["selectFolder"] = "Вибрати папку"
            },
            ["en"] = new Dictionary<string, string>
            {
                ["title"] = "HorizonLoader", ["subtitle"] = "Branded installer",
                ["welcome"] = "Installation setup", ["welcomeHint"] = "Install HorizonLoader into a user folder without administrator rights.",
                ["language"] = "Language", ["installPath"] = "Installation folder", ["change"] = "Change folder…",
                ["desktop"] = "Create a Desktop shortcut", ["startMenu"] = "Add to the Start menu",
                ["install"] = "Install HorizonLoader", ["installing"] = "Installing HorizonLoader…",
                ["progress"] = "Unpacking the fresh launcher build", ["readyTitle"] = "HorizonLoader is ready",
                ["readyText"] = "Installation is complete. You can launch the loader now.", ["launch"] = "Launch HorizonLoader now",
                ["close"] = "Close", ["uninstallTitle"] = "Remove HorizonLoader",
                ["uninstallText"] = "Choose what should be removed from this PC.",
                ["removeUserData"] = "Also remove downloaded mod cache and launcher config", ["uninstall"] = "Remove HorizonLoader",
                ["cancel"] = "Cancel", ["features"] = "Features",
                ["feature1"] = "100+ mods in 1 click", ["feature2"] = "FPS boost & optimization",
                ["feature3"] = "Automatic 2023 bug fixes", ["feature4"] = "Live Online & Creator Studio",
                ["errorTitle"] = "Operation failed", ["selectFolder"] = "Select folder"
            },
            ["es"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="Instalador oficial",["welcome"]="Configuración de instalación",
                ["welcomeHint"]="Instala HorizonLoader en una carpeta de usuario sin permisos de administrador.",
                ["language"]="Idioma",["installPath"]="Carpeta de instalación",["change"]="Cambiar carpeta…",
                ["desktop"]="Crear acceso directo en el escritorio",["startMenu"]="Añadir al menú Inicio",["install"]="Instalar HorizonLoader",
                ["installing"]="Instalando HorizonLoader…",["progress"]="Descomprimiendo la versión nueva del launcher",["readyTitle"]="HorizonLoader está listo",
                ["readyText"]="La instalación terminó. Puedes iniciar el launcher.",["launch"]="Iniciar HorizonLoader ahora",["close"]="Cerrar",
                ["uninstallTitle"]="Desinstalar HorizonLoader",["uninstallText"]="Elige qué quieres eliminar de este PC.",
                ["removeUserData"]="Eliminar también la caché de mods descargados y la configuración",["uninstall"]="Eliminar HorizonLoader",
                ["cancel"]="Cancelar",["features"]="Funciones",["feature1"]="Más de 100 mods en 1 clic",["feature2"]="Aumento de FPS y optimización",
                ["feature3"]="Correcciones automáticas de errores de 2023",["feature4"]="Online en vivo y Creator Studio",["errorTitle"]="La operación ha fallado",
                ["selectFolder"]="Seleccionar carpeta"
            },
            ["pt"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="Instalador oficial",["welcome"]="Configuração da instalação",
                ["welcomeHint"]="Instale o HorizonLoader numa pasta do utilizador sem direitos de administrador.",
                ["language"]="Idioma",["installPath"]="Pasta de instalação",["change"]="Alterar pasta…",
                ["desktop"]="Criar atalho no Ambiente de Trabalho",["startMenu"]="Adicionar ao menu Iniciar",["install"]="Instalar HorizonLoader",
                ["installing"]="A instalar o HorizonLoader…",["progress"]="A extrair a versão atual do launcher",["readyTitle"]="HorizonLoader está pronto",
                ["readyText"]="A instalação terminou. Já pode iniciar o launcher.",["launch"]="Iniciar HorizonLoader agora",["close"]="Fechar",
                ["uninstallTitle"]="Desinstalar HorizonLoader",["uninstallText"]="Escolha o que pretende remover deste PC.",
                ["removeUserData"]="Remover também a cache de mods descarregados e a configuração",["uninstall"]="Remover HorizonLoader",
                ["cancel"]="Cancelar",["features"]="Funcionalidades",["feature1"]="Mais de 100 mods com 1 clique",["feature2"]="Boost de FPS e otimização",
                ["feature3"]="Correções automáticas de bugs de 2023",["feature4"]="Online ao vivo e Creator Studio",["errorTitle"]="A operação falhou",
                ["selectFolder"]="Selecionar pasta"
            },
            ["de"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="Marken-Installer",["welcome"]="Installation einrichten",
                ["welcomeHint"]="Installieren Sie HorizonLoader ohne Administratorrechte in einem Benutzerordner.",
                ["language"]="Sprache",["installPath"]="Installationsordner",["change"]="Ordner ändern…",
                ["desktop"]="Desktop-Verknüpfung erstellen",["startMenu"]="Zum Startmenü hinzufügen",["install"]="HorizonLoader installieren",
                ["installing"]="HorizonLoader wird installiert…",["progress"]="Der aktuelle Launcher-Build wird entpackt",["readyTitle"]="HorizonLoader ist bereit",
                ["readyText"]="Die Installation ist abgeschlossen. Sie können den Launcher jetzt starten.",["launch"]="HorizonLoader jetzt starten",["close"]="Schließen",
                ["uninstallTitle"]="HorizonLoader entfernen",["uninstallText"]="Wählen Sie, was von diesem PC entfernt werden soll.",
                ["removeUserData"]="Auch heruntergeladenen Mod-Cache und Launcher-Konfiguration entfernen",["uninstall"]="HorizonLoader entfernen",
                ["cancel"]="Abbrechen",["features"]="Funktionen",["feature1"]="100+ Mods mit 1 Klick",["feature2"]="FPS-Boost & Optimierung",
                ["feature3"]="Automatische Fehlerbehebungen für 2023",["feature4"]="Live Online & Creator Studio",["errorTitle"]="Vorgang fehlgeschlagen",
                ["selectFolder"]="Ordner auswählen"
            },
            ["fr"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="Installateur officiel",["welcome"]="Configuration de l’installation",
                ["welcomeHint"]="Installez HorizonLoader dans un dossier utilisateur sans droits administrateur.",
                ["language"]="Langue",["installPath"]="Dossier d’installation",["change"]="Changer de dossier…",
                ["desktop"]="Créer un raccourci sur le Bureau",["startMenu"]="Ajouter au menu Démarrer",["install"]="Installer HorizonLoader",
                ["installing"]="Installation de HorizonLoader…",["progress"]="Décompression de la version actuelle du launcher",["readyTitle"]="HorizonLoader est prêt",
                ["readyText"]="L’installation est terminée. Vous pouvez lancer le launcher maintenant.",["launch"]="Lancer HorizonLoader maintenant",["close"]="Fermer",
                ["uninstallTitle"]="Désinstaller HorizonLoader",["uninstallText"]="Choisissez ce qui doit être supprimé de ce PC.",
                ["removeUserData"]="Supprimer aussi le cache des mods téléchargés et la configuration",["uninstall"]="Supprimer HorizonLoader",
                ["cancel"]="Annuler",["features"]="Fonctionnalités",["feature1"]="Plus de 100 mods en 1 clic",["feature2"]="Boost FPS et optimisation",
                ["feature3"]="Correctifs automatiques des bugs 2023",["feature4"]="Online en direct et Creator Studio",["errorTitle"]="Échec de l’opération",
                ["selectFolder"]="Choisir un dossier"
            },
            ["pl"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="Instalator firmowy",["welcome"]="Konfiguracja instalacji",
                ["welcomeHint"]="Zainstaluj HorizonLoader w folderze użytkownika bez uprawnień administratora.",
                ["language"]="Język",["installPath"]="Folder instalacji",["change"]="Zmień folder…",
                ["desktop"]="Utwórz skrót na pulpicie",["startMenu"]="Dodaj do menu Start",["install"]="Zainstaluj HorizonLoader",
                ["installing"]="Instalowanie HorizonLoader…",["progress"]="Rozpakowywanie aktualnej wersji launchera",["readyTitle"]="HorizonLoader jest gotowy",
                ["readyText"]="Instalacja została zakończona. Możesz teraz uruchomić launcher.",["launch"]="Uruchom HorizonLoader teraz",["close"]="Zamknij",
                ["uninstallTitle"]="Usuń HorizonLoader",["uninstallText"]="Wybierz, co ma zostać usunięte z tego komputera.",
                ["removeUserData"]="Usuń również pamięć podręczną pobranych modów i konfigurację",["uninstall"]="Usuń HorizonLoader",
                ["cancel"]="Anuluj",["features"]="Funkcje",["feature1"]="Ponad 100 modów jednym kliknięciem",["feature2"]="Boost FPS i optymalizacja",
                ["feature3"]="Automatyczne poprawki błędów z 2023 roku",["feature4"]="Live Online i Creator Studio",["errorTitle"]="Operacja nie powiodła się",
                ["selectFolder"]="Wybierz folder"
            },
            ["tr"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="Markalı yükleyici",["welcome"]="Kurulum ayarları",
                ["welcomeHint"]="HorizonLoader'ı yönetici izni gerektirmeden kullanıcı klasörüne kurun.",
                ["language"]="Dil",["installPath"]="Kurulum klasörü",["change"]="Klasörü değiştir…",
                ["desktop"]="Masaüstü kısayolu oluştur",["startMenu"]="Başlat menüsüne ekle",["install"]="HorizonLoader'ı yükle",
                ["installing"]="HorizonLoader yükleniyor…",["progress"]="Güncel launcher derlemesi açılıyor",["readyTitle"]="HorizonLoader hazır",
                ["readyText"]="Kurulum tamamlandı. Launcher'ı şimdi açabilirsiniz.",["launch"]="HorizonLoader'ı şimdi başlat",["close"]="Kapat",
                ["uninstallTitle"]="HorizonLoader'ı kaldır",["uninstallText"]="Bu bilgisayardan neyin kaldırılacağını seçin.",
                ["removeUserData"]="İndirilen mod önbelleğini ve launcher yapılandırmasını da sil",["uninstall"]="HorizonLoader'ı kaldır",
                ["cancel"]="İptal",["features"]="Özellikler",["feature1"]="Tek tıklamayla 100+ mod",["feature2"]="FPS artışı ve optimizasyon",
                ["feature3"]="2023 hataları için otomatik düzeltmeler",["feature4"]="Canlı Online ve Creator Studio",["errorTitle"]="İşlem başarısız",
                ["selectFolder"]="Klasör seç"
            },
            ["zh"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="品牌安装程序",["welcome"]="安装设置",
                ["welcomeHint"]="无需管理员权限，将 HorizonLoader 安装到用户文件夹。",
                ["language"]="语言",["installPath"]="安装文件夹",["change"]="更改文件夹…",
                ["desktop"]="创建桌面快捷方式",["startMenu"]="添加到开始菜单",["install"]="安装 HorizonLoader",
                ["installing"]="正在安装 HorizonLoader…",["progress"]="正在解压最新启动器版本",["readyTitle"]="HorizonLoader 已准备就绪",
                ["readyText"]="安装完成，现在可以启动启动器。",["launch"]="立即启动 HorizonLoader",["close"]="关闭",
                ["uninstallTitle"]="卸载 HorizonLoader",["uninstallText"]="选择要从此电脑删除的内容。",
                ["removeUserData"]="同时删除已下载模组缓存和启动器配置",["uninstall"]="卸载 HorizonLoader",
                ["cancel"]="取消",["features"]="功能",["feature1"]="一键安装 100+ 模组",["feature2"]="FPS 提升与优化",
                ["feature3"]="2023 版本自动修复",["feature4"]="实时在线与 Creator Studio",["errorTitle"]="操作失败",
                ["selectFolder"]="选择文件夹"
            },
            ["ja"] = new Dictionary<string, string>
            {
                ["title"]="HorizonLoader",["subtitle"]="公式インストーラー",["welcome"]="インストール設定",
                ["welcomeHint"]="管理者権限を必要とせず、ユーザーフォルダーに HorizonLoader をインストールします。",
                ["language"]="言語",["installPath"]="インストール先",["change"]="フォルダーを変更…",
                ["desktop"]="デスクトップにショートカットを作成",["startMenu"]="スタートメニューに追加",["install"]="HorizonLoader をインストール",
                ["installing"]="HorizonLoader をインストール中…",["progress"]="最新ランチャービルドを展開しています",["readyTitle"]="HorizonLoader の準備完了",
                ["readyText"]="インストールが完了しました。すぐにランチャーを起動できます。",["launch"]="今すぐ HorizonLoader を起動",["close"]="閉じる",
                ["uninstallTitle"]="HorizonLoader をアンインストール",["uninstallText"]="この PC から削除する内容を選択してください。",
                ["removeUserData"]="ダウンロードした MOD キャッシュとランチャー設定も削除",["uninstall"]="HorizonLoader を削除",
                ["cancel"]="キャンセル",["features"]="機能",["feature1"]="100 個以上の MOD をワンクリック",["feature2"]="FPS ブーストと最適化",
                ["feature3"]="2023 バグの自動修正",["feature4"]="ライブオンラインと Creator Studio",["errorTitle"]="操作に失敗しました",
                ["selectFolder"]="フォルダーを選択"
            }
        };

    public static IReadOnlyList<LanguageOption> GetLanguages() => Languages;

    public static string DetectSystemLanguage()
    {
        var code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        return Tables.ContainsKey(code) ? code : "en";
    }

    public static string Get(string code, string key) =>
        Tables.TryGetValue(code, out var table) && table.TryGetValue(key, out var value)
            ? value
            : Tables["en"].GetValueOrDefault(key, key);
}