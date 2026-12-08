using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Linq;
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
    // Static XAML literals that are intentionally not bindings. They are
    // translated by ApplyToVisualTree so language changes are immediate without
    // rebuilding the visual tree.
    private static readonly IReadOnlyDictionary<string, string[]> LiteralTranslations =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["HORIZON LOADER"] = new[] { "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER", "HORIZON LOADER" },
            ["ПЛИТКОВИЙ ДАШБОРД"] = new[] { "ПЛИТКОВИЙ ДАШБОРД", "TILE DASHBOARD", "PANEL DE TARJETAS", "PAINEL DE BLOCOS", "KACHEL-DASHBOARD", "TABLEAU EN TUILES", "PANEL KAFELKOWY", "KART PANOSU", "磁贴仪表板", "タイルダッシュボード" },
            ["+ Створити плитку"] = new[] { "+ Створити плитку", "+ Create tile", "+ Crear tarjeta", "+ Criar bloco", "+ Kachel erstellen", "+ Créer une tuile", "+ Utwórz kafel", "+ Kart oluştur", "+ 创建磁贴", "+ タイルを作成" },
            ["Пошук модів за назвою, автором, описом…"] = new[] { "Пошук модів за назвою, автором, описом…", "Search mods by name, author or description…", "Buscar mods por nombre, autor o descripción…", "Pesquisar mods por nome, autor ou descrição…", "Mods nach Name, Autor oder Beschreibung suchen…", "Rechercher des mods par nom, auteur ou description…", "Szukaj modów po nazwie, autorze lub opisie…", "Ad, yazar veya açıklamaya göre mod ara…", "按名称、作者或描述搜索模组…", "名前・作者・説明でMODを検索…" },
            ["Посилання на GitHub-реліз, репозиторій або .dll/.zip"] = new[] { "Посилання на GitHub-реліз, репозиторій або .dll/.zip", "GitHub release, repository, or direct .dll/.zip URL", "URL de lanzamiento, repositorio o .dll/.zip de GitHub", "URL de release, repositório ou .dll/.zip do GitHub", "GitHub-Release, Repository oder direkte .dll/.zip-URL", "URL de release GitHub, dépôt ou .dll/.zip direct", "Wydanie GitHub, repozytorium lub bezpośredni URL .dll/.zip", "GitHub sürümü, depo veya doğrudan .dll/.zip URL'si", "GitHub 发布页、仓库或直接 .dll/.zip URL", "GitHubリリース、リポジトリ、直接.dll/.zip URL" },
            ["Reload the bundled and online mod catalog"] = new[] { "Перезавантажити локальний та онлайн-каталог", "Reload the bundled and online mod catalog", "Recargar el catálogo local y online", "Recarregar o catálogo local e online", "Gebündelten und Online-Katalog neu laden", "Recharger le catalogue local et en ligne", "Przeładuj katalog lokalny i online", "Yerleşik ve çevrimiçi katalogu yenile", "重新加载本地和在线模组目录", "内蔵・オンラインカタログを再読み込み" },
            ["Пошук серед встановлених…"] = new[] { "Пошук серед встановлених…", "Search installed mods…", "Buscar entre los instalados…", "Pesquisar entre os instalados…", "Installierte Mods durchsuchen…", "Rechercher parmi les mods installés…", "Szukaj w zainstalowanych…", "Yüklü modlarda ara…", "搜索已安装模组…", "インストール済みMODを検索…" },
            ["Пошук за назвою, автором, описом або DLL"] = new[] { "Пошук за назвою, автором, описом або DLL", "Search by name, author, description or DLL", "Buscar por nombre, autor, descripción o DLL", "Pesquisar por nome, autor, descrição ou DLL", "Nach Name, Autor, Beschreibung oder DLL suchen", "Rechercher par nom, auteur, description ou DLL", "Szukaj po nazwie, autorze, opisie lub DLL", "Ad, yazar, açıklama veya DLL ile ara", "按名称、作者、描述或 DLL 搜索", "名前・作者・説明・DLLで検索" },
            ["Перевірити та полагодити моди"] = new[] { "Перевірити та полагодити моди", "Verify and repair mods", "Verificar y reparar mods", "Verificar e reparar mods", "Mods prüfen und reparieren", "Vérifier et réparer les mods", "Sprawdź i napraw mody", "Modları doğrula ve onar", "验证并修复模组", "MODを検証・修復" },
            ["Відкрити сторінку"] = new[] { "Відкрити сторінку", "Open page", "Abrir página", "Abrir página", "Seite öffnen", "Ouvrir la page", "Otwórz stronę", "Sayfayı aç", "打开页面", "ページを開く" },
            ["Закрити"] = new[] { "Закрити", "Close", "Cerrar", "Fechar", "Schließen", "Fermer", "Zamknij", "Kapat", "关闭", "閉じる" },
            ["Встановити"] = new[] { "Встановити", "Install", "Instalar", "Instalar", "Installieren", "Installer", "Zainstaluj", "Yükle", "安装", "インストール" },
            ["Видалити"] = new[] { "Видалити", "Delete", "Eliminar", "Excluir", "Löschen", "Supprimer", "Usuń", "Sil", "删除", "削除" },
            ["Активний"] = new[] { "Активний", "Active", "Activo", "Ativo", "Aktiv", "Actif", "Aktywny", "Etkin", "已启用", "有効" },
            ["Вимкнений"] = new[] { "Вимкнений", "Disabled", "Desactivado", "Desativado", "Deaktiviert", "Désactivé", "Wyłączony", "Devre dışı", "已禁用", "無効" },
            ["Скинути лічильник"] = new[] { "Скинути лічильник", "Reset counter", "Restablecer contador", "Redefinir contador", "Zähler zurücksetzen", "Réinitialiser le compteur", "Zresetuj licznik", "Sayacı sıfırla", "重置计数器", "カウンターをリセット" },
            ["ОЧИСТИТИ КЕШ"] = new[] { "ОЧИСТИТИ КЕШ", "CLEAR CACHE", "LIMPIAR CACHÉ", "LIMPAR CACHE", "CACHE LEEREN", "VIDER LE CACHE", "WYCZYŚĆ PAMIĘĆ", "ÖNBELLEĞİ TEMİZLE", "清除缓存", "キャッシュを消去" },
            ["1. Гра та версія рушія"] = new[] { "1. Гра та версія рушія", "1. Game & engine version", "1. Juego y versión del motor", "1. Jogo e versão do motor", "1. Spiel & Engine-Version", "1. Jeu et version du moteur", "1. Gra i wersja silnika", "1. Oyun ve motor sürümü", "1. 游戏与引擎版本", "1. ゲームとエンジンバージョン" },
            ["2. Авто-лікар модів (Auto-Repair)"] = new[] { "2. Авто-лікар модів (Auto-Repair)", "2. Mod auto-repair", "2. Reparación automática de mods", "2. Reparo automático de mods", "2. Mod-Autoreparatur", "2. Réparation automatique des mods", "2. Automatyczna naprawa modów", "2. Mod otomatik onarımı", "2. 模组自动修复", "2. MOD自動修復" },
            ["3. Інтерфейс та онлайн"] = new[] { "3. Інтерфейс та онлайн", "3. Interface & online", "3. Interfaz y online", "3. Interface e online", "3. Oberfläche & Online", "3. Interface et online", "3. Interfejs i online", "3. Arayüz ve çevrimiçi", "3. 界面与在线", "3. インターフェースとオンライン" },
            ["4. Партнерська програма (Контент-креатор)"] = new[] { "4. Партнерська програма (Контент-креатор)", "4. Partner program (Content creator)", "4. Programa de socios (Creador de contenido)", "4. Programa de parceiros (Criador de conteúdo)", "4. Partnerprogramm (Content Creator)", "4. Programme partenaire (Créateur de contenu)", "4. Program partnerski (Twórca treści)", "4. İş ortağı programı (İçerik üreticisi)", "4. 合作伙伴计划（内容创作者）", "4. パートナープログラム（コンテンツクリエイター）" },
            ["5. Додатково / Для розробників"] = new[] { "5. Додатково / Для розробників", "5. Advanced / Developer", "5. Avanzado / Desarrolladores", "5. Avançado / Desenvolvedores", "5. Erweitert / Entwickler", "5. Avancé / Développeurs", "5. Zaawansowane / Deweloperzy", "5. Gelişmiş / Geliştiriciler", "5. 高级 / 开发者", "5. 詳細設定 / 開発者" },
            ["Відкрити папку бекапів"] = new[] { "Відкрити папку бекапів", "Open backup folder", "Abrir carpeta de copias", "Abrir pasta de backups", "Sicherungsordner öffnen", "Ouvrir le dossier des sauvegardes", "Otwórz folder kopii zapasowych", "Yedek klasörünü aç", "打开备份文件夹", "バックアップフォルダーを開く" },
            ["Активувати"] = new[] { "Активувати", "Activate", "Activar", "Ativar", "Aktivieren", "Activer", "Aktywuj", "Etkinleştir", "激活", "有効化" },
            ["Показати"] = new[] { "Показати", "Show", "Mostrar", "Mostrar", "Anzeigen", "Afficher", "Pokaż", "Göster", "显示", "表示" },
            ["Очистити"] = new[] { "Очистити", "Clear", "Limpiar", "Limpar", "Löschen", "Effacer", "Wyczyść", "Temizle", "清除", "クリア" },
            ["Оптимізація / FPS"] = new[] { "Оптимізація / FPS", "Optimization / FPS", "Optimización / FPS", "Otimização / FPS", "Optimierung / FPS", "Optimisation / FPS", "Optymalizacja / FPS", "Optimizasyon / FPS", "优化 / FPS", "最適化 / FPS" },
            ["Фікси багів 2023"] = new[] { "Фікси багів 2023", "2023 bug fixes", "Correcciones de errores 2023", "Correções de bugs de 2023", "2023-Bugfixes", "Correctifs 2023", "Poprawki błędów 2023", "2023 hata düzeltmeleri", "2023 错误修复", "2023 バグ修正" },
            ["HorizonOnline"] = new[] { "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline", "HorizonOnline" },
            ["Нотатки"] = new[] { "Нотатки", "Notes", "Notas", "Notas", "Notizen", "Notes", "Notatki", "Notlar", "备注", "メモ" },
            ["Мої моди"] = new[] { "Мої моди", "My mods", "Mis mods", "Meus mods", "Meine Mods", "Mes mods", "Moje mody", "Modlarım", "我的模组", "マイMOD" },
            ["Каталог"] = new[] { "Каталог", "Catalog", "Catálogo", "Catálogo", "Katalog", "Catalogue", "Katalog", "Katalog", "目录", "カタログ" },
            ["НАЛАШТУВАННЯ"] = new[] { "НАЛАШТУВАННЯ", "SETTINGS", "AJUSTES", "CONFIGURAÇÕES", "EINSTELLUNGEN", "PARAMÈTRES", "USTAWIENIA", "AYARLAR", "设置", "設定" },
            ["Готовий до наступного заїзду?"] = new[] { "Готовий до наступного заїзду?", "Ready for the next drive?", "¿Listo para el próximo viaje?", "Pronto para a próxima viagem?", "Bereit für die nächste Fahrt?", "Prêt pour le prochain trajet ?", "Gotowy na kolejną jazdę?", "Sonraki sürüşe hazır mısın?", "准备好下一次旅程了吗？", "次のドライブの準備はできましたか？" },
            ["Запустити гру"] = new[] { "Запустити гру", "Launch game", "Iniciar juego", "Iniciar jogo", "Spiel starten", "Lancer le jeu", "Uruchom grę", "Oyunu başlat", "启动游戏", "ゲームを起動" },
            ["Відкрити папку модів"] = new[] { "Відкрити папку модів", "Open mods folder", "Abrir carpeta de mods", "Abrir pasta de mods", "Mod-Ordner öffnen", "Ouvrir le dossier des mods", "Otwórz folder modów", "Mod klasörünü aç", "打开模组文件夹", "Modフォルダーを開く" },
            ["При натисканні × лаунчер ховається біля годинника Windows і продовжує працювати у фоні"] = new[] { "При натисканні × лаунчер ховається біля годинника Windows і продовжує працювати у фоні", "Clicking × hides HorizonLoader in the Windows tray and keeps it running in the background", "Al pulsar × HorizonLoader se oculta en la bandeja de Windows y sigue funcionando en segundo plano", "Ao clicar em ×, o HorizonLoader fica oculto na bandeja do Windows e continua em execução", "Beim Klick auf × wird HorizonLoader in den Windows-Infobereich ausgeblendet und läuft im Hintergrund weiter", "Cliquer sur × masque HorizonLoader dans la zone de notification Windows tout en le laissant actif en arrière-plan", "Kliknięcie × ukrywa HorizonLoader w zasobniku systemowym Windows i pozostawia go uruchomionego w tle", "×'e tıklandığında HorizonLoader Windows sistem tepsisinde gizlenir ve arka planda çalışmaya devam eder", "点击 × 后，HorizonLoader 会隐藏到 Windows 系统托盘并在后台继续运行", "×をクリックするとHorizonLoaderはWindowsの通知領域に隠れ、バックグラウンドで動作を続けます" },
            ["Подвійний клік по іконці HorizonLoader у треї відкриває лаунчер назад."] = new[] { "Подвійний клік по іконці HorizonLoader у треї відкриває лаунчер назад.", "Double-click the HorizonLoader tray icon to reopen the launcher.", "Haz doble clic en el icono de HorizonLoader para volver a abrir el lanzador.", "Clique duas vezes no ícone do HorizonLoader na bandeja para reabrir o launcher.", "Doppelklick auf das HorizonLoader-Symbol im Infobereich öffnet den Launcher wieder.", "Double-cliquez sur l’icône HorizonLoader dans la zone de notification pour rouvrir le lanceur.", "Kliknij dwukrotnie ikonę HorizonLoader w zasobniku, aby ponownie otworzyć launcher.", "HorizonLoader simgesine çift tıklayarak başlatıcıyı yeniden açın.", "双击 HorizonLoader 托盘图标即可重新打开启动器。", "HorizonLoaderのトレイアイコンをダブルクリックするとランチャーが再表示されます。" },
            ["Creator Studio відкривається виключно після успішної серверної активації ключа."] = new[] { "Creator Studio відкривається виключно після успішної серверної активації ключа.", "Creator Studio opens only after successful server-side key activation.", "Creator Studio solo se abre tras una activación correcta del servidor.", "O Creator Studio só abre após a ativação bem-sucedida do servidor.", "Creator Studio wird nur nach erfolgreicher serverseitiger Schlüsselaktivierung geöffnet.", "Creator Studio ne s’ouvre qu’après une activation réussie du clé côté serveur.", "Creator Studio otwiera się wyłącznie po pomyślnej aktywacji klucza na serwerze.", "Creator Studio yalnızca anahtar sunucu tarafından başarıyla etkinleştirildikten sonra açılır.", "Creator Studio 仅在服务器成功激活密钥后打开。", "Creator Studioはサーバー側でキーの有効化に成功した場合のみ開きます。" },
            ["Формат ключа не перевіряється локально — підтвердження виконує сервер."] = new[] { "Формат ключа не перевіряється локально — підтвердження виконує сервер.", "The key format is not checked locally — the server performs verification.", "El formato de la clave no se comprueba localmente: el servidor la verifica.", "O formato da chave não é verificado localmente — o servidor faz a validação.", "Das Schlüsselformat wird lokal nicht geprüft – der Server übernimmt die Verifizierung.", "Le format de la clé n’est pas vérifié localement : le serveur effectue la vérification.", "Format klucza nie jest sprawdzany lokalnie — weryfikację wykonuje serwer.", "Anahtar biçimi yerel olarak doğrulanmaz; doğrulamayı sunucu yapar.", "客户端不会本地检查密钥格式，由服务器完成验证。", "キー形式はローカルでは検証せず、サーバーが確認します。" },
            ["Ключ перевіряється тільки сервером через POST /creator/verify; локальної перевірки формату або офлайн-ключів немає."] = new[] { "Ключ перевіряється тільки сервером через POST /creator/verify; локальної перевірки формату або офлайн-ключів немає.", "The key is verified only by POST /creator/verify; there is no local format validation or offline key.", "La clave se verifica solo mediante POST /creator/verify; no hay validación local ni claves sin conexión.", "A chave é verificada apenas por POST /creator/verify; não há validação local nem chaves offline.", "Der Schlüssel wird ausschließlich über POST /creator/verify geprüft; es gibt keine lokale Formatprüfung oder Offline-Schlüssel.", "La clé est vérifiée uniquement via POST /creator/verify ; aucune validation locale ni clé hors ligne.", "Klucz jest sprawdzany wyłącznie przez POST /creator/verify; brak lokalnej walidacji formatu i kluczy offline.", "Anahtar yalnızca POST /creator/verify ile doğrulanır; yerel biçim doğrulaması veya çevrimdışı anahtar yoktur.", "密钥仅通过 POST /creator/verify 验证；客户端不进行本地格式检查，也没有离线密钥。", "キーはPOST /creator/verify経由でのみ検証され、ローカル形式検証やオフラインキーはありません。" },
        };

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
            ["PerformanceDesc"] = new[] { "Керуй онлайн-каталогом і легким кешем зображень.", "Keep the catalog online and control the lightweight image cache.", "Controla el catálogo online y la caché ligera.", "Controle o catálogo online e o cache leve.", "Online-Katalog und leichten Bildcache steuern.", "Gérez le catalogue en ligne et le cache d’images.", "Zarządzaj katalogiem online i lekkim cache obrazów.", "Çevrimiçi kataloğu ve hafif görsel önbelleğini yönet.", "管理在线目录和轻量图片缓存。", "オンラインカタログと軽量画像キャッシュを管理。" },
            ["Updates"] = new[] { "Перевіряти оновлення модів після оновлення каталогу", "Check installed mod updates after catalog refresh", "Comprobar actualizaciones de mods tras refrescar el catálogo", "Verificar atualizações dos mods após atualizar o catálogo", "Mod-Updates nach dem Katalog-Refresh prüfen", "Vérifier les mises à jour des mods après le catalogue", "Sprawdzaj aktualizacje modów po odświeżeniu katalogu", "Katalog yenilendikten sonra mod güncellemelerini denetle", "刷新目录后检查已安装模组更新", "カタログ更新後にMOD更新を確認" },
            ["Companion"] = new[] { "Встановити внутрішньоігрове меню M", "Install in-game M companion menu", "Instalar el menú M dentro del juego", "Instalar o menu M dentro do jogo", "Ingame-M-Menü installieren", "Installer le menu M en jeu", "Zainstaluj menu M w grze", "Oyun içi M menüsünü yükle", "安装游戏内 M 菜单", "ゲーム内Mメニューを導入" },
            ["CompanionDesc"] = new[] { "Якщо ввімкнено, HorizonLoader розгортає HorizonInGameMenu.dll у runtime HorizonCore під час запуску.", "When enabled, HorizonLoader deploys HorizonInGameMenu.dll into the HorizonCore runtime at startup.", "Si está activo, HorizonLoader despliega HorizonInGameMenu.dll en HorizonCore al iniciar.", "Quando ativo, o HorizonLoader instala HorizonInGameMenu.dll no runtime HorizonCore.", "Bei Aktivierung wird HorizonInGameMenu.dll beim Start in die HorizonCore-Laufzeit kopiert.", "Lorsqu’il est activé, HorizonLoader déploie HorizonInGameMenu.dll dans HorizonCore au démarrage.", "Po włączeniu HorizonLoader wdraża HorizonInGameMenu.dll do runtime HorizonCore.", "Etkinleştirildiğinde HorizonLoader, başlangıçta HorizonCore runtime'a HorizonInGameMenu.dll yerleştirir.", "启用后，HorizonLoader 会在启动时将 HorizonInGameMenu.dll 部署到 HorizonCore 运行时。", "有効にすると起動時にHorizonCoreへHorizonInGameMenu.dllを配置します。" },
            ["CatalogUrl"] = new[] { "URL каталогу", "Catalog URL", "URL del catálogo", "URL do catálogo", "Katalog-URL", "URL du catalogue", "URL katalogu", "Katalog URL'si", "目录 URL", "カタログURL" },
            ["RefreshCatalog"] = new[] { "Оновити", "Refresh", "Actualizar", "Atualizar", "Aktualisieren", "Actualiser", "Odśwież", "Yenile", "刷新", "更新" },
            ["ClearCache"] = new[] { "Очистити кеш", "Clear cache", "Limpiar caché", "Limpar cache", "Cache leeren", "Vider le cache", "Wyczyść pamięć podręczną", "Önbelleği temizle", "清除缓存", "キャッシュを消去" },
            ["Backup"] = new[] { "Відкрити папку бекапів", "Open save backups folder", "Abrir carpeta de copias de seguridad", "Abrir pasta de backups", "Sicherungsordner öffnen", "Ouvrir le dossier des sauvegardes", "Otwórz folder kopii zapasowych", "Yedek klasörünü aç", "打开存档备份文件夹", "セーブバックアップフォルダーを開く" },
            ["AboutTitle"] = new[] { "Про HorizonLoader", "About HorizonLoader", "Acerca de HorizonLoader", "Sobre o HorizonLoader", "Über HorizonLoader", "À propos de HorizonLoader", "O HorizonLoader", "HorizonLoader hakkında", "关于 HorizonLoader", "HorizonLoaderについて" },
            ["AboutDesc"] = new[] { "HorizonLoader • керування модами TLD для поточної тестової гілки.", "HorizonLoader • TLD mod management for the current test branch.", "HorizonLoader • gestión de mods TLD para la rama de pruebas actual.", "HorizonLoader • gestão de mods TLD para a versão de testes atual.", "HorizonLoader • TLD-Modverwaltung für den aktuellen Testzweig.", "HorizonLoader • gestion des mods TLD pour la branche de test actuelle.", "HorizonLoader • zarządzanie modami TLD dla bieżącej gałęzi testowej.", "HorizonLoader • mevcut test dalı için TLD mod yönetimi.", "HorizonLoader • 当前测试分支的 TLD 模组管理。", "HorizonLoader • 現在のテスト版向けTLD MOD管理。" },
            ["GitHub"] = new[] { "Відкрити репозиторій GitHub", "Open GitHub repository", "Abrir repositorio de GitHub", "Abrir repositório GitHub", "GitHub-Repository öffnen", "Ouvrir le dépôt GitHub", "Otwórz repozytorium GitHub", "GitHub deposunu aç", "打开 GitHub 仓库", "GitHubリポジトリを開く" },
            ["CheckLauncherUpdate"] = new[] { "Перевірити оновлення", "Check for updates", "Buscar actualizaciones", "Verificar atualizações", "Nach Updates suchen", "Rechercher des mises à jour", "Sprawdź aktualizacje", "Güncellemeleri denetle", "检查更新", "更新を確認" },
            ["UpdateLauncherNow"] = new[] { "Оновити зараз", "Update now", "Actualizar ahora", "Atualizar agora", "Jetzt aktualisieren", "Mettre à jour", "Aktualizuj teraz", "Şimdi güncelle", "立即更新", "今すぐ更新" },
            ["OpenLauncherUpdateFolder"] = new[] { "Відкрити папку оновлення", "Open update folder", "Abrir carpeta de actualización", "Abrir pasta de atualização", "Update-Ordner öffnen", "Ouvrir le dossier de mise à jour", "Otwórz folder aktualizacji", "Güncelleme klasörünü aç", "打开更新文件夹", "更新フォルダーを開く" },
            ["TargetCompatibility"] = new[] { "ЦІЛЬОВА СУМІСНІСТЬ", "TARGET COMPATIBILITY", "COMPATIBILIDAD OBJETIVO", "COMPATIBILIDADE ALVO", "ZIEL-KOMPATIBILITÄT", "COMPATIBILITÉ CIBLE", "ZGODNOŚĆ DOCELOWA", "HEDEF UYUMLULUK", "目标兼容性", "対象互換性" },
            ["Filters"] = new[] { "ФІЛЬТРИ", "FILTERS", "FILTROS", "FILTROS", "FILTER", "FILTRES", "FILTRY", "FİLTRELER", "筛选器", "フィルター" },
            ["Categories"] = new[] { "Категорії", "Categories", "Categorías", "Categorias", "Kategorien", "Catégories", "Kategorie", "Kategoriler", "分类", "カテゴリ" },
            ["GameBuild"] = new[] { "Версія гри", "Game build", "Versión del juego", "Versão do jogo", "Spielversion", "Version du jeu", "Wersja gry", "Oyun sürümü", "游戏版本", "ゲームビルド" },
            ["Loader"] = new[] { "ЗАВАНТАЖУВАЧ", "LOADER", "CARGADOR", "CARREGADOR", "LOADER", "CHARGEUR", "LOADER", "YÜKLEYİCİ", "加载器", "ローダー" },
            ["CurrentTarget"] = new[] { "Поточна ціль", "Current target", "Objetivo actual", "Alvo atual", "Aktuelles Ziel", "Cible actuelle", "Bieżący cel", "Mevcut hedef", "当前目标", "現在の対象" },
            ["LegacyWarning"] = new[] { "Моди Legacy навмисно відокремлені. Встановлення мода 2023 року на тестову гілку 2024 може спричинити збій під час запуску.", "Legacy mods are intentionally separated. Installing a 2023 mod on the 2024 test branch can cause a startup crash.", "Los mods Legacy están separados. Instalar un mod de 2023 en la rama 2024 puede provocar un fallo al iniciar.", "Mods Legacy são separados. Instalar um mod de 2023 na versão de testes 2024 pode causar falha no arranque.", "Legacy-Mods sind absichtlich getrennt. Ein 2023-Mod auf dem 2024-Testzweig kann beim Start abstürzen.", "Les mods Legacy sont séparés. Installer un mod 2023 sur la branche 2024 peut provoquer un crash au démarrage.", "Mody Legacy są oddzielone. Mod z 2023 na gałęzi 2024 może spowodować awarię startu.", "Legacy modlar ayrı tutulur. 2024 test dalına 2023 modu kurmak başlangıç çökmesine yol açabilir.", "Legacy 模组已单独处理。在 2024 测试分支安装 2023 模组可能导致启动崩溃。", "Legacy MODは分離されています。2024テスト版に2023 MODを入れると起動時にクラッシュする可能性があります。" },
            ["HorizonCoreInstall"] = new[] { "Встановити HorizonCore Engine", "Install HorizonCore Engine", "Instalar HorizonCore Engine", "Instalar HorizonCore Engine", "HorizonCore Engine installieren", "Installer HorizonCore Engine", "Zainstaluj HorizonCore Engine", "HorizonCore Engine'i yükle", "安装 HorizonCore Engine", "HorizonCore Engineを導入" },
            ["HorizonCoreInstallDescription"] = new[] { "Автоматично встановлює системний рушій. Сумісні runtime-файли тихо розгортаються у папці HorizonCore.", "Install the system engine automatically. Runtime compatibility files are deployed silently in the HorizonCore folder.", "Instala automáticamente el motor. Los archivos de compatibilidad se despliegan en HorizonCore.", "Instala o motor automaticamente. Os arquivos de compatibilidade são implantados em HorizonCore.", "Installiert die System-Engine automatisch und legt Runtime-Dateien in HorizonCore ab.", "Installe automatiquement le moteur système et déploie les fichiers runtime dans HorizonCore.", "Automatycznie instaluje silnik i pliki zgodności w HorizonCore.", "Sistem motorunu otomatik kurar ve uyumluluk dosyalarını HorizonCore'a yerleştirir.", "自动安装系统引擎，并将兼容运行时文件部署到 HorizonCore。", "システムエンジンを自動導入し、互換ランタイムをHorizonCoreへ配置します。" },
            ["IntegrityCheckTitle"] = new[] { "Перевірка цілісності ядра та модів", "Verify & Repair Core/Mods", "Verificar y reparar núcleo/mods", "Verificar e reparar núcleo/mods", "Core/Mods prüfen und reparieren", "Vérifier et réparer le cœur/les mods", "Sprawdź i napraw Core/Mody", "Çekirdek/Modları doğrula ve onar", "验证并修复核心/模组", "コア/MODを検証・修復" },
            ["VerifyIntegrity"] = new[] { "Перевірити цілісність файлів", "Verify & Repair files", "Verificar y reparar archivos", "Verificar e reparar arquivos", "Dateien prüfen und reparieren", "Vérifier et réparer les fichiers", "Sprawdź i napraw pliki", "Dosyaları doğrula ve onar", "验证并修复文件", "ファイルを検証・修復" },
            ["IntegrityCheckDescription"] = new[] { "Перевіряє ядро, runtime та встановлені компоненти.", "Checks the engine, runtime and installed components.", "Comprueba el motor, el runtime y los componentes instalados.", "Verifica o motor, runtime e componentes instalados.", "Prüft Engine, Runtime und installierte Komponenten.", "Vérifie le moteur, le runtime et les composants installés.", "Sprawdza silnik, runtime i zainstalowane komponenty.", "Motoru, runtime'ı ve kurulu bileşenleri denetler.", "检查引擎、运行时和已安装组件。", "エンジン、ランタイム、導入済みコンポーネントを確認します。" },
            ["LoaderStatusTitle"] = new[] { "СТАН ЗАВАНТАЖУВАЧА МОДІВ", "MOD LOADER STATUS", "ESTADO DEL CARGADOR DE MODS", "STATUS DO CARREGADOR DE MODS", "MOD-LOADER-STATUS", "ÉTAT DU CHARGEUR DE MODS", "STAN LOADERA MODÓW", "MOD YÜKLEYİCİ DURUMU", "模组加载器状态", "MODローダーの状態" },
            ["InstalledModsLabel"] = new[] { "ВСТАНОВЛЕНІ МОДИ", "INSTALLED MODS", "MODS INSTALADOS", "MODS INSTALADOS", "INSTALLIERTE MODS", "MODS INSTALLÉS", "ZAINSTALOWANE MODY", "YÜKLÜ MODLAR", "已安装模组", "インストール済みMOD" },
            ["ImageCache"] = new[] { "Кеш зображень: ", "Image cache: ", "Caché de imágenes: ", "Cache de imagens: ", "Bildcache: ", "Cache d’images : ", "Pamięć podręczna obrazów: ", "Görsel önbelleği: ", "图片缓存：", "画像キャッシュ: " },
            ["CurrentLauncherVersion"] = new[] { "Поточна версія: {0}", "Current version: {0}", "Versión actual: {0}", "Versão atual: {0}", "Aktuelle Version: {0}", "Version actuelle : {0}", "Bieżąca wersja: {0}", "Mevcut sürüm: {0}", "当前版本：{0}", "現在のバージョン: {0}" },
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

        if (element is TextBox textBox)
        {
            var placeholderType = typeof(LocalizationService).Assembly.GetType("HorizonLoader.TextBoxHelper", false);
            var getter = placeholderType?.GetMethod(
                "GetPlaceholder",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            var setter = placeholderType?.GetMethod(
                "SetPlaceholder",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

            if (getter is not null && setter is not null)
            {
                var placeholder = getter.Invoke(null, new object[] { textBox }) as string;
                if (!string.IsNullOrWhiteSpace(placeholder))
                {
                    var originalPlaceholder = GetOriginal(textBox, placeholder);
                    setter.Invoke(null, new object[] { textBox, TranslateLiteral(originalPlaceholder, language) });
                }
            }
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
        if (LiteralTranslations.TryGetValue(value, out var literalValues))
            return literalValues[Array.IndexOf(SupportedLanguages.ToArray(), language)];

        foreach (var entry in Strings)
        {
            var values = entry.Value;
            if (string.Equals(values[0], value, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(values[1], value, StringComparison.OrdinalIgnoreCase))
                return values[Array.IndexOf(SupportedLanguages.ToArray(), language)];
        }

        foreach (var entry in LiteralTranslations)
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
