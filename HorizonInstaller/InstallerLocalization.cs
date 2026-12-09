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

    static InstallerLocalization()
    {
        AddFeatures("uk",
            ("100+ модів та готових збірок в 1 клік", "Зручний каталог із картинками, пошуком і фільтрами. Жодних ручних розпакувань архівів — натиснув «Встановити» і граєш."),
            ("Підтримка 2023 Legacy та 2024+", "Миттєво перемикайся між класичною версією 2023 року з турбінами, рюкзаками, поліцією й Attach Everything та найновішою версією гри."),
            ("Ігровий оверлей на клавішу M", "Керуй модами, налаштуваннями й оптимізацією прямо під час поїздки, не виходячи з гри."),
            ("Реальний буст FPS та графічна оптимізація", "Налаштовуй тіні, текстури й дальність промальовки. Розумне очищення пам’яті допомагає грати плавніше навіть на слабких ПК."),
            ("7 критичних фіксів для версії 2023", "Захист авто від провалювання під карту, вибуху деталей на швидкості, склеювання машин і неконтрольованого розгойдування причепів."),
            ("Розумний Авто-лікар модів (Auto-Repair)", "Після виходу з гри аналізує логи, відновлює пошкоджені конфіги та автоматично докачує відсутні бібліотеки."),
            ("Живий онлайн та Creator Studio (F8 / F9)", "Переглядай онлайн гравців у реальному часі, знімай кіношні кадри вільною камерою дрона, вимикай HUD та керуй швидкістю часу."),
            ("10 мов та фоновий режим у треї", "Інтерфейс українською, англійською, польською, німецькою та іншими мовами. Лаунчер може тихо працювати біля годинника Windows."));

        AddFeatures("en",
            ("100+ mods and ready-made packs in one click", "Browse an illustrated catalog with search and filters. No manual archive extraction—press Install and start playing."),
            ("Support for 2023 Legacy and 2024+", "Switch instantly between the classic 2023 branch—with turbines, backpacks, police and Attach Everything—and the latest game version."),
            ("In-game overlay with the M key", "Manage mods, settings and performance options while driving, without leaving the game."),
            ("Real FPS boost and graphics tuning", "Adjust shadows, textures and draw distance. Smart memory cleanup helps keep gameplay smooth, even on low-end PCs."),
            ("7 critical fixes for the 2023 branch", "Protect vehicles from falling through the map, parts exploding at speed, cars sticking together and trailers swaying out of control."),
            ("Smart mod Auto-Repair", "After you exit the game, it scans logs, repairs damaged configurations and automatically downloads missing libraries."),
            ("Live player count and Creator Studio (F8 / F9)", "See player numbers in real time, capture cinematic shots with a free-flying drone camera, hide the HUD and control time."),
            ("10 languages and background tray mode", "Use Ukrainian, English, Polish, German and more. Keep the launcher running quietly beside the Windows clock."));

        AddFeatures("es",
            ("Más de 100 mods y paquetes listos en un clic", "Explora un catálogo visual con búsqueda y filtros. No extraigas archivos manualmente: pulsa Instalar y empieza a jugar."),
            ("Compatibilidad con 2023 Legacy y 2024+", "Cambia al instante entre la versión clásica de 2023 —turbinas, mochilas, policía y Attach Everything— y la versión más reciente."),
            ("Panel dentro del juego con la tecla M", "Gestiona mods, ajustes y optimización mientras conduces, sin salir de la partida."),
            ("Aumento real de FPS y ajustes gráficos", "Ajusta sombras, texturas y distancia de dibujado. La limpieza inteligente de memoria mejora la fluidez incluso en PC modestos."),
            ("7 correcciones críticas para la rama 2023", "Evita que los vehículos atraviesen el mapa, que las piezas exploten a velocidad, que los coches se fusionen y que los remolques se balanceen sin control."),
            ("Reparación automática e inteligente de mods", "Al salir del juego analiza los registros, restaura configuraciones dañadas y descarga automáticamente las bibliotecas que faltan."),
            ("Jugadores en vivo y Creator Studio (F8 / F9)", "Consulta jugadores en tiempo real, usa una cámara dron libre para tomas cinematográficas, oculta el HUD y controla el tiempo."),
            ("10 idiomas y modo en segundo plano", "Interfaz en ucraniano, inglés, polaco, alemán y más. El launcher puede permanecer discretamente junto al reloj de Windows."));

        AddFeatures("pt",
            ("Mais de 100 mods e pacotes prontos num clique", "Explore um catálogo visual com pesquisa e filtros. Sem extrair arquivos manualmente: clique em Instalar e comece a jogar."),
            ("Suporte a 2023 Legacy e 2024+", "Alterne instantaneamente entre a versão clássica de 2023 —turbinas, mochilas, polícia e Attach Everything— e a versão mais recente."),
            ("Overlay dentro do jogo pela tecla M", "Controle mods, definições e otimização durante a viagem, sem sair do jogo."),
            ("Aumento real de FPS e otimização gráfica", "Ajuste sombras, texturas e distância de renderização. A limpeza inteligente da memória melhora a fluidez até em PCs modestos."),
            ("7 correções críticas para a versão 2023", "Proteja veículos contra quedas no mapa, peças que explodem em alta velocidade, carros que se colam e reboques que oscilam sem controlo."),
            ("Reparação automática e inteligente de mods", "Depois de sair do jogo, analisa os registos, recupera configurações danificadas e transfere bibliotecas em falta."),
            ("Jogadores online e Creator Studio (F8 / F9)", "Veja jogadores em tempo real, use uma câmara-drone livre para imagens cinematográficas, esconda o HUD e controle o tempo."),
            ("10 idiomas e modo em segundo plano", "Interface em ucraniano, inglês, polaco, alemão e mais. O launcher pode ficar discretamente junto ao relógio do Windows."));

        AddFeatures("de",
            ("100+ Mods und fertige Pakete mit einem Klick", "Durchsuche einen Bildkatalog mit Suche und Filtern. Kein manuelles Entpacken: auf Installieren klicken und losspielen."),
            ("Unterstützung für 2023 Legacy und 2024+", "Wechsle sofort zwischen dem klassischen 2023-Zweig mit Turbinen, Rucksäcken, Polizei und Attach Everything und der neuesten Spielversion."),
            ("In-Game-Overlay über die Taste M", "Verwalte Mods, Einstellungen und Optimierung direkt während der Fahrt, ohne das Spiel zu verlassen."),
            ("Echter FPS-Boost und Grafikoptimierung", "Passe Schatten, Texturen und Sichtweite an. Intelligente Speicherbereinigung sorgt auch auf schwächeren PCs für flüssigeres Spielen."),
            ("7 wichtige Fehlerbehebungen für 2023", "Schütze Fahrzeuge vor Stürzen durch die Karte, explodierenden Teilen bei hohem Tempo, zusammenklebenden Autos und schlingernden Anhängern."),
            ("Intelligente automatische Mod-Reparatur", "Nach dem Spiel analysiert sie Protokolle, repariert beschädigte Konfigurationen und lädt fehlende Bibliotheken automatisch herunter."),
            ("Live-Spielerzahl und Creator Studio (F8 / F9)", "Sieh Live-Spielerzahlen, nutze eine frei fliegende Drohnenkamera, blende das HUD aus und steuere die Zeit."),
            ("10 Sprachen und Hintergrundmodus im Infobereich", "Nutze Ukrainisch, Englisch, Polnisch, Deutsch und weitere Sprachen. Der Launcher läuft unauffällig neben der Windows-Uhr."));

        AddFeatures("fr",
            ("Plus de 100 mods et packs prêts en un clic", "Parcourez un catalogue illustré avec recherche et filtres. Aucun décompactage manuel : cliquez sur Installer et jouez."),
            ("Compatibilité avec 2023 Legacy et 2024+", "Passez instantanément de la branche classique 2023 —turbines, sacs à dos, police et Attach Everything— à la dernière version du jeu."),
            ("Overlay en jeu avec la touche M", "Gérez les mods, les paramètres et l’optimisation pendant votre trajet, sans quitter le jeu."),
            ("Gain réel de FPS et réglages graphiques", "Ajustez ombres, textures et distance d’affichage. Le nettoyage intelligent de la mémoire fluidifie le jeu, même sur les PC modestes."),
            ("7 correctifs critiques pour la branche 2023", "Protégez les véhicules contre les chutes sous la carte, les pièces qui explosent à grande vitesse, les voitures fusionnées et les remorques instables."),
            ("Réparation automatique intelligente des mods", "Après le jeu, analyse les journaux, restaure les configurations endommagées et télécharge les bibliothèques manquantes."),
            ("Joueurs en direct et Creator Studio (F8 / F9)", "Consultez le nombre de joueurs en temps réel, filmez avec une caméra-drone libre, masquez le HUD et contrôlez le temps."),
            ("10 langues et mode discret dans la zone de notification", "Utilisez l’ukrainien, l’anglais, le polonais, l’allemand et plus. Le launcher reste discrètement près de l’horloge Windows."));

        AddFeatures("pl",
            ("Ponad 100 modów i gotowych zestawów jednym kliknięciem", "Przeglądaj katalog z grafikami, wyszukiwaniem i filtrami. Bez ręcznego rozpakowywania — kliknij Zainstaluj i graj."),
            ("Obsługa 2023 Legacy oraz 2024+", "Błyskawicznie przełączaj się między klasyczną gałęzią 2023 —turbiny, plecaki, policja i Attach Everything— a najnowszą wersją gry."),
            ("Nakładka w grze pod klawiszem M", "Zarządzaj modami, ustawieniami i optymalizacją podczas jazdy, bez wychodzenia z gry."),
            ("Rzeczywisty wzrost FPS i optymalizacja grafiki", "Dostosuj cienie, tekstury i zasięg rysowania. Inteligentne czyszczenie pamięci poprawia płynność także na słabszych komputerach."),
            ("7 krytycznych poprawek dla wersji 2023", "Chroń auta przed wpadaniem pod mapę, wybuchaniem części przy dużej prędkości, sklejaniem pojazdów i niekontrolowanym kołysaniem przyczep."),
            ("Inteligentna automatyczna naprawa modów", "Po wyjściu z gry analizuje logi, naprawia uszkodzone konfiguracje i automatycznie pobiera brakujące biblioteki."),
            ("Gracze na żywo i Creator Studio (F8 / F9)", "Sprawdzaj liczbę graczy na żywo, używaj swobodnej kamery drona, ukrywaj HUD i kontroluj upływ czasu."),
            ("10 języków i praca w tle w zasobniku", "Korzystaj z ukraińskiego, angielskiego, polskiego, niemieckiego i innych języków. Launcher działa dyskretnie obok zegara Windows."));

        AddFeatures("tr",
            ("Tek tıkla 100+ mod ve hazır paket", "Arama ve filtreler içeren görselli kataloğa göz atın. Arşivleri elle açmayın; Yükle'ye basın ve oynayın."),
            ("2023 Legacy ve 2024+ desteği", "Türbinler, sırt çantaları, polis ve Attach Everything içeren klasik 2023 dalı ile en yeni oyun sürümü arasında anında geçiş yapın."),
            ("M tuşuyla oyun içi katman", "Oyundan çıkmadan sürüş sırasında modları, ayarları ve performans seçeneklerini yönetin."),
            ("Gerçek FPS artışı ve grafik optimizasyonu", "Gölgeleri, dokuları ve çizim mesafesini ayarlayın. Akıllı bellek temizliği düşük donanımlı bilgisayarlarda bile akıcılığı artırır."),
            ("2023 sürümü için 7 kritik düzeltme", "Araçların haritanın altına düşmesini, parçaların hızda patlamasını, arabaların birleşmesini ve römorkların kontrolsüz sallanmasını önleyin."),
            ("Akıllı otomatik mod onarımı", "Oyundan çıktıktan sonra günlükleri tarar, bozuk yapılandırmaları onarır ve eksik kitaplıkları otomatik indirir."),
            ("Canlı oyuncu sayısı ve Creator Studio (F8 / F9)", "Oyuncu sayısını anlık görün, serbest drone kamerasıyla sinematik çekimler yapın, HUD'u gizleyin ve zamanı kontrol edin."),
            ("10 dil ve sistem tepsisinde arka plan modu", "Ukraynaca, İngilizce, Lehçe, Almanca ve diğer dilleri kullanın. Launcher Windows saatinin yanında sessizce çalışsın."));

        AddFeatures("zh",
            ("一键安装 100 多个模组和整合包", "浏览带图片、搜索和筛选功能的目录。无需手动解压，点击“安装”即可开始游戏。"),
            ("支持 2023 Legacy 和 2024+ 版本", "可在经典 2023 分支（涡轮、背包、警察和 Attach Everything）与最新游戏版本之间即时切换。"),
            ("按 M 键打开游戏内覆盖层", "驾驶过程中即可管理模组、设置和性能优化，无需退出游戏。"),
            ("真实 FPS 提升与画面优化", "调整阴影、纹理和绘制距离。智能清理内存，即使在配置较低的电脑上也能更流畅。"),
            ("针对 2023 分支的 7 项关键修复", "防止车辆掉出地图、零件高速爆炸、汽车粘连以及拖车失控摇摆。"),
            ("智能模组自动修复", "退出游戏后自动分析日志、修复损坏的配置，并下载缺失的运行库。"),
            ("实时在线人数与 Creator Studio（F8 / F9）", "查看实时玩家人数，使用自由飞行无人机镜头拍摄，隐藏 HUD 并控制时间。"),
            ("支持 10 种语言并可在系统托盘后台运行", "提供乌克兰语、英语、波兰语、德语等界面。启动器可安静地运行在 Windows 时钟旁。"));

        AddFeatures("ja",
            ("100以上のMODと完成済みパックをワンクリックで", "画像付きカタログを検索・フィルターで閲覧。手動で解凍する必要はありません。「インストール」を押してすぐ遊べます。"),
            ("2023 Legacy と 2024 以降をサポート", "タービン、バックパック、警察、Attach Everything を含む 2023 年版と最新ゲーム版をすぐに切り替えられます。"),
            ("M キーで開くゲーム内オーバーレイ", "ゲームを終了せず、走行中に MOD、設定、パフォーマンス調整を操作できます。"),
            ("実際の FPS 向上とグラフィック最適化", "影、テクスチャ、描画距離を調整。メモリを賢く整理し、低スペック PC でも滑らかなプレイを支援します。"),
            ("2023 ブランチ向けの 7 つの重要な修正", "車両の地面抜け、高速時の部品爆発、車同士の接着、トレーラーの異常な揺れを防ぎます。"),
            ("スマートな MOD 自動修復", "ゲーム終了後にログを調べ、壊れた設定を修復し、不足しているライブラリを自動で取得します。"),
            ("リアルタイム人数と Creator Studio（F8 / F9）", "オンライン人数を確認し、自由に飛ぶドローンカメラで撮影。HUD を消し、時間の流れも調整できます。"),
            ("10 言語対応とトレイでのバックグラウンド動作", "ウクライナ語、英語、ポーランド語、ドイツ語などに対応。Windows の時計横で静かに動作します。"));
        AddProgressStrings();
    }

    private static void AddProgressStrings()
    {
        AddStrings("uk",
            ("connecting", "Підключення до сервера GitHub..."),
            ("downloading", "Завантаження останньої версії {0}: {1:0.0} / {2:0.0} МБ..."),
            ("extracting", "Розпакування файлів та створення ярликів..."),
            ("finalizing", "Створення ярликів і завершення налаштування..."),
            ("installComplete", "Встановлення завершено."),
            ("downloadError", "Не вдалося завантажити або встановити останню збірку з GitHub. Перевірте інтернет-з’єднання та повторіть спробу."),
            ("retry", "Спробувати ще раз"));
        AddStrings("en",
            ("connecting", "Connecting to GitHub..."),
            ("downloading", "Downloading latest version {0}: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "Extracting files and creating shortcuts..."),
            ("finalizing", "Creating shortcuts and finishing setup..."),
            ("installComplete", "Installation completed."),
            ("downloadError", "The latest build could not be downloaded or installed from GitHub. Check your internet connection and try again."),
            ("retry", "Try again"));
        AddStrings("es",
            ("connecting", "Conectando con GitHub..."),
            ("downloading", "Descargando la última versión {0}: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "Extrayendo archivos y creando accesos directos..."),
            ("finalizing", "Creando accesos directos y terminando la instalación..."),
            ("installComplete", "Instalación completada."),
            ("downloadError", "No se pudo descargar o instalar la última versión desde GitHub. Comprueba tu conexión a Internet e inténtalo de nuevo."),
            ("retry", "Intentar de nuevo"));
        AddStrings("pt",
            ("connecting", "A ligar ao GitHub..."),
            ("downloading", "A transferir a versão mais recente {0}: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "A extrair ficheiros e criar atalhos..."),
            ("finalizing", "A criar atalhos e a concluir a instalação..."),
            ("installComplete", "Instalação concluída."),
            ("downloadError", "Não foi possível transferir ou instalar a versão mais recente do GitHub. Verifique a ligação à Internet e tente novamente."),
            ("retry", "Tentar novamente"));
        AddStrings("de",
            ("connecting", "Verbindung zu GitHub wird hergestellt..."),
            ("downloading", "Neueste Version {0} wird heruntergeladen: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "Dateien werden entpackt und Verknüpfungen erstellt..."),
            ("finalizing", "Verknüpfungen werden erstellt und Setup wird abgeschlossen..."),
            ("installComplete", "Installation abgeschlossen."),
            ("downloadError", "Der aktuelle Build konnte nicht von GitHub heruntergeladen oder installiert werden. Prüfen Sie die Internetverbindung und versuchen Sie es erneut."),
            ("retry", "Erneut versuchen"));
        AddStrings("fr",
            ("connecting", "Connexion à GitHub..."),
            ("downloading", "Téléchargement de la dernière version {0} : {1:0.0} / {2:0.0} Mo..."),
            ("extracting", "Extraction des fichiers et création des raccourcis..."),
            ("finalizing", "Création des raccourcis et finalisation de l’installation..."),
            ("installComplete", "Installation terminée."),
            ("downloadError", "Impossible de télécharger ou d’installer la dernière version depuis GitHub. Vérifiez votre connexion Internet et réessayez."),
            ("retry", "Réessayer"));
        AddStrings("pl",
            ("connecting", "Łączenie z GitHub..."),
            ("downloading", "Pobieranie najnowszej wersji {0}: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "Rozpakowywanie plików i tworzenie skrótów..."),
            ("finalizing", "Tworzenie skrótów i kończenie instalacji..."),
            ("installComplete", "Instalacja zakończona."),
            ("downloadError", "Nie udało się pobrać ani zainstalować najnowszej wersji z GitHub. Sprawdź połączenie z internetem i spróbuj ponownie."),
            ("retry", "Spróbuj ponownie"));
        AddStrings("tr",
            ("connecting", "GitHub sunucusuna bağlanılıyor..."),
            ("downloading", "En son sürüm {0} indiriliyor: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "Dosyalar çıkarılıyor ve kısayollar oluşturuluyor..."),
            ("finalizing", "Kısayollar oluşturuluyor ve kurulum tamamlanıyor..."),
            ("installComplete", "Kurulum tamamlandı."),
            ("downloadError", "En son derleme GitHub'dan indirilemedi veya kurulamadı. İnternet bağlantınızı kontrol edip tekrar deneyin."),
            ("retry", "Yeniden dene"));
        AddStrings("zh",
            ("connecting", "正在连接 GitHub..."),
            ("downloading", "正在下载最新版本 {0}：{1:0.0} / {2:0.0} MB..."),
            ("extracting", "正在解压文件并创建快捷方式..."),
            ("finalizing", "正在创建快捷方式并完成安装..."),
            ("installComplete", "安装完成。"),
            ("downloadError", "无法从 GitHub 下载或安装最新版本。请检查网络连接后重试。"),
            ("retry", "重试"));
        AddStrings("ja",
            ("connecting", "GitHub に接続しています..."),
            ("downloading", "最新バージョン {0} をダウンロード中: {1:0.0} / {2:0.0} MB..."),
            ("extracting", "ファイルを展開してショートカットを作成しています..."),
            ("finalizing", "ショートカットを作成してインストールを完了しています..."),
            ("installComplete", "インストールが完了しました。"),
            ("downloadError", "GitHub から最新ビルドをダウンロードまたはインストールできませんでした。インターネット接続を確認して再試行してください。"),
            ("retry", "再試行"));
    }

    private static void AddStrings(string code, params (string Key, string Value)[] entries)
    {
        if (!Tables.TryGetValue(code, out var table))
            return;

        foreach (var entry in entries)
            table[entry.Key] = entry.Value;
    }

    private static void AddFeatures(string code, params (string Title, string Description)[] features)
    {
        if (!Tables.TryGetValue(code, out var table) || features.Length != 8)
            return;

        for (var index = 0; index < features.Length; index++)
        {
            table[$"featureTitle{index + 1}"] = features[index].Title;
            table[$"featureDescription{index + 1}"] = features[index].Description;
        }
    }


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