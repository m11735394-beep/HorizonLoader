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

    private static readonly object CloudTranslationsLock = new();
    private static readonly Dictionary<string, Dictionary<string, string>> CloudTranslations =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string Language, string Key), string> TranslationCache = new();
    private static string _currentLanguage = "uk";

    public static string CurrentLanguage
    {
        get
        {
            lock (CloudTranslationsLock)
                return _currentLanguage;
        }
    }

    public static void SetCurrentLanguage(string? language)
    {
        var code = Normalize(language);
        lock (CloudTranslationsLock)
        {
            _currentLanguage = code;
            TranslationCache.Clear();
        }
    }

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
            ["BepInEx\\LogOutput.log • оновлення в реальному часі"] = new[] { "BepInEx\\LogOutput.log • оновлення в реальному часі", "BepInEx\\LogOutput.log • live updates", "BepInEx\\LogOutput.log • actualización en tiempo real", "BepInEx\\LogOutput.log • atualização em tempo real", "BepInEx\\LogOutput.log • Live-Aktualisierung", "BepInEx\\LogOutput.log • mise à jour en direct", "BepInEx\\LogOutput.log • aktualizacja na żywo", "BepInEx\\LogOutput.log • canlı güncelleme", "BepInEx\\LogOutput.log • 实时更新", "BepInEx\\LogOutput.log • ライブ更新" },
            ["Ключ перевіряється тільки сервером через POST /creator/verify; локальної перевірки формату або офлайн-ключів немає."] = new[] { "Ключ перевіряється тільки сервером через POST /creator/verify; локальної перевірки формату або офлайн-ключів немає.", "The key is verified only by POST /creator/verify; there is no local format validation or offline key.", "La clave se verifica solo mediante POST /creator/verify; no hay validación local ni claves sin conexión.", "A chave é verificada apenas por POST /creator/verify; não há validação local nem chaves offline.", "Der Schlüssel wird ausschließlich über POST /creator/verify geprüft; es gibt keine lokale Formatprüfung oder Offline-Schlüssel.", "La clé est vérifiée uniquement via POST /creator/verify ; aucune validation locale ni clé hors ligne.", "Klucz jest sprawdzany wyłącznie przez POST /creator/verify; brak lokalnej walidacji formatu i kluczy offline.", "Anahtar yalnızca POST /creator/verify ile doğrulanır; yerel biçim doğrulaması veya çevrimdışı anahtar yoktur.", "密钥仅通过 POST /creator/verify 验证；客户端不进行本地格式检查，也没有离线密钥。", "キーはPOST /creator/verify経由でのみ検証され、ローカル形式検証やオフラインキーはありません。" },
            ["Натисніть на фото, щоб відкрити на весь екран"] = new[] { "Натисніть на фото, щоб відкрити на весь екран", "Click a photo to view it full screen", "Haz clic en una foto para verla a pantalla completa", "Clique em uma foto para vê-la em tela cheia", "Klicken Sie auf ein Foto, um es im Vollbild anzuzeigen", "Cliquez sur une photo pour l’afficher en plein écran", "Kliknij zdjęcie, aby wyświetlić je na pełnym ekranie", "Tam ekran görüntülemek için fotoğrafa tıklayın", "点击照片可全屏查看", "写真をクリックして全画面表示" },
        };

    private static readonly IReadOnlyDictionary<string, string[]> AdditionalLiteralTranslations =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["System"] = new[] { "Система", "System", "Sistema", "Sistema", "System", "Système", "System", "Sistem", "系统", "システム" },
            ["Light"] = new[] { "Світла", "Light", "Claro", "Claro", "Hell", "Clair", "Jasny", "Açık", "浅色", "ライト" },
            ["Dark"] = new[] { "Темна", "Dark", "Oscuro", "Escuro", "Dunkel", "Sombre", "Ciemny", "Koyu", "深色", "ダーク" },
            ["Standard"] = new[] { "Стандартний", "Standard", "Estándar", "Padrão", "Standard", "Standard", "Standardowy", "Standart", "标准", "標準" },
            ["Balanced"] = new[] { "Збалансований", "Balanced", "Equilibrado", "Equilibrado", "Ausgewogen", "Équilibré", "Zrównoważony", "Dengeli", "均衡", "バランス" },
            ["Stable"] = new[] { "Стабільний", "Stable", "Estable", "Estável", "Stabil", "Stable", "Stabilny", "Kararlı", "稳定", "安定" },
            ["Max FPS"] = new[] { "Максимум FPS", "Max FPS", "FPS máximo", "FPS máximo", "Max. FPS", "FPS max.", "Maks. FPS", "Maks. FPS", "最高帧率", "最大FPS" },
            ["Unlimited"] = new[] { "Без обмежень", "Unlimited", "Ilimitado", "Ilimitado", "Unbegrenzt", "Illimité", "Bez limitu", "Sınırsız", "不限", "無制限" },
            ["Cosmic Background"] = new[] { "Космічне тло", "Cosmic Background", "Fondo cósmico", "Fundo cósmico", "Kosmischer Hintergrund", "Fond cosmique", "Kosmiczne tło", "Kozmik arka plan", "宇宙背景", "宇宙背景" },
            ["Game & Engine"] = new[] { "Гра та рушій", "Game & Engine", "Juego y motor", "Jogo e motor", "Spiel & Engine", "Jeu et moteur", "Gra i silnik", "Oyun ve motor", "游戏与引擎", "ゲームとエンジン" },
            ["Privacy & Security"] = new[] { "Приватність і безпека", "Privacy & Security", "Privacidad y seguridad", "Privacidade e segurança", "Datenschutz & Sicherheit", "Confidentialité et sécurité", "Prywatność i bezpieczeństwo", "Gizlilik ve güvenlik", "隐私与安全", "プライバシーとセキュリティ" },
            ["Storage & Mods"] = new[] { "Сховище та моди", "Storage & Mods", "Almacenamiento y mods", "Armazenamento e mods", "Speicher & Mods", "Stockage et mods", "Pamięć i mody", "Depolama ve modlar", "存储与模组", "ストレージとMOD" },
            ["Storage usage"] = new[] { "Використання сховища", "Storage usage", "Uso del almacenamiento", "Uso do armazenamento", "Speichernutzung", "Utilisation du stockage", "Użycie pamięci", "Depolama kullanımı", "存储用量", "ストレージ使用量" },
            ["ADVANCED DIAGNOSTICS"] = new[] { "РОЗШИРЕНА ДІАГНОСТИКА", "ADVANCED DIAGNOSTICS", "DIAGNÓSTICO AVANZADO", "DIAGNÓSTICO AVANÇADO", "ERWEITERTE DIAGNOSE", "DIAGNOSTIC AVANCÉ", "ZAAWANSOWANA DIAGNOSTYKA", "GELİŞMİŞ TANILAMA", "高级诊断", "高度な诊断" },
            ["LOGS & DIAGNOSTICS"] = new[] { "ЖУРНАЛИ ТА ДІАГНОСТИКА", "LOGS & DIAGNOSTICS", "REGISTROS Y DIAGNÓSTICO", "LOGS E DIAGNÓSTICO", "PROTOKOLLE & DIAGNOSE", "JOURNAUX & DIAGNOSTIC", "LOGI I DIAGNOSTYKA", "GÜNLÜKLER VE TANILAMA", "日志与诊断", "ログと診断" },
            ["SECURITY SCAN"] = new[] { "ПЕРЕВІРКА БЕЗПЕКИ", "SECURITY SCAN", "ANÁLISIS DE SEGURIDAD", "VERIFICAÇÃO DE SEGURANÇA", "SICHERHEITSPRÜFUNG", "ANALYSE DE SÉCURITÉ", "SKANOWANIE BEZPIECZEŃSTWA", "GÜVENLİK TARAMASI", "安全扫描", "セキュリティスキャン" },
            ["LIVE PREVIEW"] = new[] { "ПОПЕРЕДНІЙ ПЕРЕГЛЯД", "LIVE PREVIEW", "VISTA PREVIA", "PRÉ-VISUALIZAÇÃO", "LIVE-VORSCHAU", "APERÇU EN DIRECT", "PODGLĄD NA ŻYWO", "CANLI ÖNİZLEME", "实时预览", "ライブプレビュー" },
            ["Edit first accent color"] = new[] { "Змінити перший колір акценту", "Edit first accent color", "Editar el primer color de acento", "Editar a primeira cor de destaque", "Erste Akzentfarbe bearbeiten", "Modifier la première couleur d’accent", "Edytuj pierwszy kolor akcentu", "İlk vurgu rengini düzenle", "编辑第一种强调色", "最初のアクセント色を編集" },
            ["Edit second accent color"] = new[] { "Змінити другий колір акценту", "Edit second accent color", "Editar el segundo color de acento", "Editar a segunda cor de destaque", "Zweite Akzentfarbe bearbeiten", "Modifier la deuxième couleur d’accent", "Edytuj drugi kolor akcentu", "İkinci vurgu rengini düzenle", "编辑第二种强调色", "2番目のアクセント色を編集" },
            ["Refresh language list"] = new[] { "Оновити список мов", "Refresh language list", "Actualizar lista de idiomas", "Atualizar lista de idiomas", "Sprachenliste aktualisieren", "Actualiser la liste des langues", "Odśwież listę języków", "Dil listesini yenile", "刷新语言列表", "言語リストを更新" },
            ["Refresh storage data"] = new[] { "Оновити дані сховища", "Refresh storage data", "Actualizar datos de almacenamiento", "Atualizar dados de armazenamento", "Speicherdaten aktualisieren", "Actualiser les données de stockage", "Odśwież dane pamięci", "Depolama verilerini yenile", "刷新存储数据", "ストレージデータを更新" },
            ["ВІДЕО-ОГЛЯД / ГЕЙМПЛЕЙ"] = new[] { "ВІДЕО-ОГЛЯД / ГЕЙМПЛЕЙ", "VIDEO REVIEW / GAMEPLAY", "RESEÑA EN VÍDEO / JUEGO", "ANÁLISE EM VÍDEO / JOGABILIDADE", "VIDEOREZENSION / GAMEPLAY", "APERÇU VIDÉO / JEU", "RECENZJA WIDEO / ROZGRYWKA", "VİDEO İNCELEME / OYNANIŞ", "视频介绍 / 实机演示", "動画レビュー / ゲームプレイ" },
            ["ВЕРСІЇ МОДА"] = new[] { "ВЕРСІЇ МОДА", "MOD VERSIONS", "VERSIONES DEL MOD", "VERSÕES DO MOD", "MOD-VERSIONEN", "VERSIONS DU MOD", "WERSJE MODU", "MOD SÜRÜMLERİ", "模组版本", "MODのバージョン" },
            ["ЩО РОБИТЬ ЦЕЙ МОД"] = new[] { "ЩО РОБИТЬ ЦЕЙ МОД", "WHAT THIS MOD DOES", "QUÉ HACE ESTE MOD", "O QUE ESTE MOD FAZ", "WAS DIESE MOD MACHT", "CE QUE FAIT CE MOD", "CO ROBI TEN MOD", "BU MOD NE YAPAR", "此模组的功能", "このMODの機能" },
            ["3D-ОГЛЯД МОДЕЛІ"] = new[] { "3D-ОГЛЯД МОДЕЛІ", "3D MODEL VIEWER", "VISOR 3D DEL MODELO", "VISUALIZADOR 3D DO MODELO", "3D-MODELLANSICHT", "APERÇU 3D DU MODÈLE", "PODGLĄD MODELU 3D", "3B MODEL GÖRÜNTÜLEYİCİ", "3D模型预览", "3Dモデルビューアー" },
            ["ФОТО / ПЕРЕГЛЯД"] = new[] { "ФОТО / ПЕРЕГЛЯД", "PHOTOS / VIEWER", "FOTOS / VISOR", "FOTOS / VISUALIZADOR", "FOTOS / ANSICHT", "PHOTOS / VISIONNEUSE", "ZDJĘCIA / PODGLĄD", "FOTOĞRAFLAR / GÖRÜNTÜLEYİCİ", "照片 / 查看器", "写真 / ビューアー" },
            ["Відтінок"] = new[] { "Відтінок", "Hue", "Tono", "Matiz", "Farbton", "Teinte", "Odcień", "Ton", "色相", "色相" },
            ["Візуальний вибір кольору"] = new[] { "Візуальний вибір кольору", "Visual color picker", "Selector visual de color", "Seletor visual de cores", "Visuelle Farbauswahl", "Sélecteur de couleur visuel", "Wizualny wybór koloru", "Görsel renk seçici", "可视化颜色选择器", "ビジュアルカラーピッカー" },
            ["Дивитись відео-огляд на YouTube"] = new[] { "Дивитись відео-огляд на YouTube", "Watch video review on YouTube", "Ver reseña en YouTube", "Ver análise em vídeo no YouTube", "Videorezension auf YouTube ansehen", "Voir la présentation vidéo sur YouTube", "Obejrzyj recenzję na YouTube", "YouTube video incelemesini izle", "在 YouTube 观看视频介绍", "YouTubeで動画レビューを見る" },
            ["Завантаження README…"] = new[] { "Завантаження README…", "Loading README…", "Cargando README…", "Carregando README…", "README wird geladen…", "Chargement du README…", "Ładowanie README…", "README yükleniyor…", "正在加载 README…", "READMEを読み込み中…" },
            ["Пошук відео в README…"] = new[] { "Пошук відео в README…", "Searching README for video…", "Buscando vídeo en README…", "Procurando vídeo no README…", "Suche im README nach Video…", "Recherche de vidéo dans le README…", "Wyszukiwanie wideo w README…", "README içinde video aranıyor…", "正在 README 中查找视频…", "READMEで動画を検索中…" },
            ["Доступна новіша версія"] = new[] { "Доступна новіша версія", "A newer version is available", "Hay una versión más reciente", "Há uma versão mais recente", "Eine neuere Version ist verfügbar", "Une version plus récente est disponible", "Dostępna jest nowsza wersja", "Daha yeni bir sürüm mevcut", "有更新版本可用", "新しいバージョンがあります" },
            ["Показати / приховати токен"] = new[] { "Показати / приховати токен", "Show / hide token", "Mostrar / ocultar token", "Mostrar / ocultar token", "Token anzeigen / ausblenden", "Afficher / masquer le jeton", "Pokaż / ukryj token", "Belirteci göster / gizle", "显示 / 隐藏令牌", "トークンを表示 / 非表示" },
            ["Фон не вибрано"] = new[] { "Фон не вибрано", "No background selected", "No se ha seleccionado ningún fondo", "Nenhum fundo selecionado", "Kein Hintergrund ausgewählt", "Aucun arrière-plan sélectionné", "Nie wybrano tła", "Arka plan seçilmedi", "未选择背景", "背景が選択されていません" },
            ["Затемнення панелей"] = new[] { "Затемнення панелей", "Panel dimming", "Atenuación de paneles", "Escurecimento dos painéis", "Panelabdunklung", "Assombrissement des panneaux", "Przyciemnienie paneli", "Panel karartma", "面板变暗", "パネルの暗転" },
            ["Оптимізація дзеркал"] = new[] { "Оптимізація дзеркал", "Mirror optimization", "Optimización de espejos", "Otimização de espelhos", "Spiegeloptimierung", "Optimisation des miroirs", "Optymalizacja luster", "Ayna optimizasyonu", "镜面优化", "ミラー最適化" },
            ["Оптимізація рослинності"] = new[] { "Оптимізація рослинності", "Vegetation optimization", "Optimización de vegetación", "Otimização da vegetação", "Vegetationsoptimierung", "Optimisation de la végétation", "Optymalizacja roślinności", "Bitki örtüsü optimizasyonu", "植被优化", "植生の最適化" },
            ["Спереду"] = new[] { "Спереду", "Front", "Frente", "Frente", "Vorne", "Avant", "Przód", "Ön", "前方", "正面" },
            ["Збоку"] = new[] { "Збоку", "Side", "Lado", "Lado", "Seite", "Côté", "Bok", "Yan", "侧面", "側面" },
            ["Ззаду"] = new[] { "Ззаду", "Back", "Atrás", "Traseira", "Hinten", "Arrière", "Tył", "Arka", "后方", "背面" },
            ["Зверху"] = new[] { "Зверху", "Top", "Arriba", "Topo", "Oben", "Dessus", "Góra", "Üst", "顶部", "上面" },
            ["Скинути"] = new[] { "Скинути", "Reset", "Restablecer", "Redefinir", "Zurücksetzen", "Réinitialiser", "Resetuj", "Sıfırla", "重置", "リセット" },
            ["Потрібен AMT"] = new[] { "Потрібен AMT", "AMT required", "Se requiere AMT", "AMT necessário", "AMT erforderlich", "AMT requis", "Wymagany AMT", "AMT gerekli", "需要 AMT", "AMTが必要" },
            ["Ручні параметри запуску"] = new[] { "Ручні параметри запуску", "Manual launch options", "Opciones de inicio manuales", "Opções manuais de inicialização", "Manuelle Startoptionen", "Options de lancement manuelles", "Ręczne opcje uruchamiania", "Manuel başlatma seçenekleri", "手动启动参数", "手動起動オプション" },
            ["Вимкнути Physics Auto Sync"] = new[] { "Вимкнути Physics Auto Sync", "Disable Physics Auto Sync", "Desactivar Physics Auto Sync", "Desativar Physics Auto Sync", "Physics Auto Sync deaktivieren", "Désactiver Physics Auto Sync", "Wyłącz Physics Auto Sync", "Physics Auto Sync'i devre dışı bırak", "禁用 Physics Auto Sync", "Physics Auto Syncを無効化" },
            ["Вимкнути Post Processing"] = new[] { "Вимкнути Post Processing", "Disable Post Processing", "Desactivar Post Processing", "Desativar Post Processing", "Post Processing deaktivieren", "Désactiver le post-traitement", "Wyłącz Post Processing", "Post Processing'i devre dışı bırak", "禁用后期处理", "ポストプロセスを無効化" },
            ["GitHub Token потрібен лише для розширеної діагностики; звичайним гравцям його не потрібно вводити."] = new[] { "GitHub Token потрібен лише для розширеної діагностики; звичайним гравцям його не потрібно вводити.", "A GitHub token is only needed for advanced diagnostics; regular players do not need to enter one.", "El token de GitHub solo se necesita para diagnósticos avanzados; los jugadores normales no tienen que introducirlo.", "O token do GitHub só é necessário para diagnósticos avançados; jogadores comuns não precisam informá-lo.", "Ein GitHub-Token wird nur für erweiterte Diagnosen benötigt; normale Spieler müssen keines eingeben.", "Un jeton GitHub est nécessaire uniquement pour les diagnostics avancés ; les joueurs n’ont pas besoin d’en saisir un.", "Token GitHub jest potrzebny tylko do zaawansowanej diagnostyki; zwykli gracze nie muszą go podawać.", "GitHub belirteci yalnızca gelişmiş tanılama için gerekir; normal oyuncuların girmesi gerekmez.", "GitHub 令牌仅用于高级诊断；普通玩家无需输入。", "GitHubトークンは高度な診断にのみ必要です。通常のプレイヤーは入力する必要はありません。" },
            ["Автопідбір під мій ПК"] = new[] { "Автопідбір під мій ПК", "Auto-detect for my PC", "Ajustar automáticamente a mi PC", "Ajustar automaticamente ao meu PC", "Automatisch an meinen PC anpassen", "Adapter automatiquement à mon PC", "Automatycznie dopasuj do mojego komputera", "Bilgisayarıma göre otomatik ayarla", "自动适配我的电脑", "PCに合わせて自動調整" },
            ["Видалення з бібліотеки виконується без діалогового підтвердження."] = new[] { "Видалення з бібліотеки виконується без діалогового підтвердження.", "Removing an item from the library does not show a confirmation dialog.", "La eliminación de la biblioteca no pide confirmación.", "A remoção da biblioteca não pede confirmação.", "Das Entfernen aus der Bibliothek erfordert keine Bestätigung.", "La suppression de la bibliothèque ne demande aucune confirmation.", "Usunięcie z biblioteki nie wymaga potwierdzenia.", "Kitaplıktan kaldırma işlemi onay istemez.", "从库中删除项目时不会显示确认对话框。", "ライブラリから削除する際に確認ダイアログは表示されません。" },
            ["Видимість фону"] = new[] { "Видимість фону", "Background visibility", "Visibilidad del fondo", "Visibilidade do fundo", "Hintergrundsichtbarkeit", "Visibilité de l’arrière-plan", "Widoczność tła", "Arka plan görünürlüğü", "背景可见性", "背景の表示" },
            ["Встав сюди HLD-PACK-... або залиш порожнім — код буде взято з буфера обміну."] = new[] { "Встав сюди HLD-PACK-... або залиш порожнім — код буде взято з буфера обміну.", "Paste HLD-PACK-... here or leave it empty to use the clipboard code.", "Pega aquí HLD-PACK-... o déjalo vacío para usar el código del portapapeles.", "Cole HLD-PACK-... aqui ou deixe vazio para usar o código da área de transferência.", "Füge HLD-PACK-... hier ein oder lasse das Feld leer, um den Code aus der Zwischenablage zu verwenden.", "Collez HLD-PACK-... ici ou laissez vide pour utiliser le code du presse-papiers.", "Wklej tutaj HLD-PACK-... lub pozostaw puste, aby użyć kodu ze schowka.", "HLD-PACK-... kodunu buraya yapıştırın veya panodakini kullanmak için boş bırakın.", "在此粘贴 HLD-PACK-...，或留空以使用剪贴板中的代码。", "HLD-PACK-...を貼り付けるか、空欄にしてクリップボードのコードを使います。" },
            ["Дозволяє HorizonCore перетворювати сумісні класичні 2023 моди для запуску на гілці 2024+."] = new[] { "Дозволяє HorizonCore перетворювати сумісні класичні моди 2023 року для запуску на гілці 2024+.", "Allows HorizonCore to adapt compatible classic 2023 mods for use on the 2024+ branch.", "Permite a HorizonCore adaptar mods clásicos compatibles de 2023 para la rama 2024+.", "Permite que o HorizonCore adapte mods clássicos compatíveis de 2023 para a versão 2024+.", "Ermöglicht HorizonCore, kompatible klassische Mods von 2023 für den 2024+-Zweig anzupassen.", "Permet à HorizonCore d’adapter les mods classiques compatibles de 2023 pour la branche 2024+.", "Umożliwia HorizonCore dostosowanie zgodnych klasycznych modów z 2023 roku do gałęzi 2024+.", "HorizonCore'un uyumlu 2023 klasik modlarını 2024+ dalında çalışacak şekilde uyarlamasını sağlar.", "允许 HorizonCore 调整兼容的 2023 经典模组，使其能在 2024+ 分支运行。", "HorizonCoreが互換性のある2023年のクラシックMODを2024以降のブランチで動作するように調整します。" },
            ["Доступне оновлення • Оновити"] = new[] { "Доступне оновлення • Оновити", "Update available • Update", "Actualización disponible • Actualizar", "Atualização disponível • Atualizar", "Update verfügbar • Aktualisieren", "Mise à jour disponible • Mettre à jour", "Dostępna aktualizacja • Aktualizuj", "Güncelleme var • Güncelle", "有可用更新 • 更新", "更新があります • 更新" },
            ["Діагностичні події HorizonCore записуються до журналу BepInEx; переглянути їх можна у вкладці «Журнали»."] = new[] { "Діагностичні події HorizonCore записуються до журналу BepInEx; переглянути їх можна у вкладці «Журнали».", "HorizonCore diagnostic events are written to the BepInEx log and can be viewed in the Logs tab.", "Los eventos de diagnóstico de HorizonCore se guardan en el registro de BepInEx y se pueden ver en la pestaña Registros.", "Os eventos de diagnóstico do HorizonCore são gravados no log do BepInEx e podem ser vistos na guia Logs.", "HorizonCore-Diagnoseereignisse werden im BepInEx-Protokoll gespeichert und können im Protokoll-Tab angezeigt werden.", "Les événements de diagnostic HorizonCore sont enregistrés dans le journal BepInEx et consultables dans l’onglet Journaux.", "Zdarzenia diagnostyczne HorizonCore są zapisywane w logu BepInEx i dostępne na karcie Logi.", "HorizonCore tanılama olayları BepInEx günlüğüne yazılır ve Günlükler sekmesinde görüntülenebilir.", "HorizonCore 诊断事件会写入 BepInEx 日志，可在“日志”选项卡中查看。", "HorizonCoreの診断イベントはBepInExログに記録され、「ログ」タブで確認できます。" },
            ["ЛКМ — обертання • ПКМ — переміщення • колесо — масштаб"] = new[] { "ЛКМ — обертання • ПКМ — переміщення • колесо — масштаб", "LMB — rotate • RMB — pan • wheel — zoom", "Clic izquierdo — girar • derecho — mover • rueda — zoom", "Botão esquerdo — girar • direito — mover • roda — zoom", "Linke Maustaste — drehen • rechte — verschieben • Rad — zoomen", "Clic gauche — tourner • clic droit — déplacer • molette — zoom", "LPM — obrót • PPM — przesuwanie • kółko — powiększenie", "Sol tık — döndür • sağ tık — kaydır • tekerlek — yakınlaştır", "左键—旋转 • 右键—平移 • 滚轮—缩放", "左クリック—回転 • 右クリック—移動 • ホイール—ズーム" },
            ["ОБМІН ЗБІРКАМИ МОДІВ"] = new[] { "ОБМІН ЗБІРКАМИ МОДІВ", "MOD PACK SHARING", "COMPARTIR PAQUETES DE MODS", "COMPARTILHAMENTO DE PACOTES DE MODS", "MOD-PAKETE TEILEN", "PARTAGE DE PACKS DE MODS", "UDOSTĘPNIANIE PACZEK MODÓW", "MOD PAKETİ PAYLAŞIMI", "模组包共享", "MODパックの共有" },
            ["Повне дискове логування HorizonCore Engine"] = new[] { "Повне дискове журналювання HorizonCore Engine", "Full disk logging for HorizonCore Engine", "Registro completo en disco de HorizonCore Engine", "Registro completo em disco do HorizonCore Engine", "Vollständige Festplattenprotokollierung für HorizonCore Engine", "Journalisation complète sur disque de HorizonCore Engine", "Pełne logowanie HorizonCore Engine na dysku", "HorizonCore Engine için tam disk günlüğü", "HorizonCore Engine 完整磁盘日志记录", "HorizonCore Engineの完全ディスクログ" },
            ["Подвійний клік по картці каталогу одразу встановлює мод."] = new[] { "Подвійний клік по картці каталогу одразу встановлює мод.", "Double-click a catalog card to install the mod immediately.", "Haz doble clic en una tarjeta del catálogo para instalar el mod.", "Clique duas vezes em um cartão do catálogo para instalar o mod.", "Doppelklick auf eine Katalogkarte installiert den Mod sofort.", "Double-cliquez sur une carte du catalogue pour installer le mod.", "Kliknij dwukrotnie kartę katalogu, aby natychmiast zainstalować mod.", "Modu hemen yüklemek için katalog kartına çift tıklayın.", "双击目录卡片即可立即安装模组。", "カタログカードをダブルクリックするとMODをすぐに導入します。" },
            ["Поділись однаковим набором модів для мультиплеєра."] = new[] { "Поділись однаковим набором модів для мультиплеєра.", "Share the same mod set for multiplayer.", "Comparte el mismo conjunto de mods para jugar en multijugador.", "Compartilhe o mesmo conjunto de mods no multijogador.", "Teile dasselbe Mod-Set für Multiplayer.", "Partagez le même ensemble de mods en multijoueur.", "Udostępnij ten sam zestaw modów do gry wieloosobowej.", "Çok oyunculu için aynı mod paketini paylaş.", "分享相同的模组组合以进行多人游戏。", "マルチプレイ用に同じMODセットを共有します。" },
            ["Показувати живий онлайн у шапці лаунчера"] = new[] { "Показувати живий онлайн у шапці лаунчера", "Show live online count in launcher header", "Mostrar usuarios en línea en el encabezado", "Mostrar usuários online no cabeçalho", "Live-Onlinezahl im Launcher-Kopf anzeigen", "Afficher le nombre de joueurs en ligne dans l’en-tête", "Pokazuj liczbę online w nagłówku", "Canlı çevrimiçi sayısını başlıkta göster", "在启动器标题栏显示实时在线人数", "ランチャーのヘッダーにオンライン人数を表示" },
            ["При натисканні хрестика лаунчер продовжує працювати у фоні."] = new[] { "При натисканні хрестика лаунчер продовжує працювати у фоні.", "Clicking the close button keeps the launcher running in the background.", "Al pulsar cerrar, el lanzador sigue ejecutándose en segundo plano.", "Ao clicar em fechar, o launcher continua em execução em segundo plano.", "Beim Schließen läuft der Launcher im Hintergrund weiter.", "En cliquant sur fermer, le lanceur continue de fonctionner en arrière-plan.", "Po kliknięciu zamknięcia launcher nadal działa w tle.", "Kapat düğmesine basıldığında başlatıcı arka planda çalışmaya devam eder.", "点击关闭后，启动器仍会在后台运行。", "閉じるボタンを押してもランチャーはバックグラウンドで動作し続けます。" },
            ["Після виходу з гри аналізує логи та відновлює конфігурації; максимум дві спроби на мод."] = new[] { "Після виходу з гри аналізує журнали та відновлює конфігурації; максимум дві спроби на мод.", "After the game closes, analyzes logs and restores configurations; up to two attempts per mod.", "Al salir del juego, analiza los registros y restaura configuraciones; máximo dos intentos por mod.", "Após sair do jogo, analisa os logs e restaura configurações; no máximo duas tentativas por mod.", "Analysiert nach Spielende Protokolle und stellt Konfigurationen wieder her; höchstens zwei Versuche pro Mod.", "Après le jeu, analyse les journaux et restaure les configurations ; deux tentatives maximum par mod.", "Po wyjściu z gry analizuje logi i przywraca konfiguracje; maksymalnie dwie próby na mod.", "Oyun kapandıktan sonra günlükleri analiz eder ve yapılandırmaları geri yükler; mod başına en fazla iki deneme.", "游戏退出后分析日志并恢复配置；每个模组最多尝试两次。", "ゲーム終了後にログを分析して設定を復元します。MODごとに最大2回まで試行します。" },
            ["Підключення до каталогу мов GitHub..."] = new[] { "Підключення до каталогу мов GitHub...", "Connecting to the GitHub language catalog...", "Conectando al catálogo de idiomas de GitHub...", "Conectando ao catálogo de idiomas do GitHub...", "Verbindung zum GitHub-Sprachkatalog wird hergestellt...", "Connexion au catalogue de langues GitHub...", "Łączenie z katalogiem języków GitHub...", "GitHub dil kataloğuna bağlanılıyor...", "正在连接 GitHub 语言目录...", "GitHub言語カタログに接続しています..." },
            ["Каталог мов недоступний. Перевір інтернет або спробуй пізніше. "] = new[] { "Каталог мов недоступний. Перевір інтернет або спробуй пізніше. ", "The language catalog is unavailable. Check your connection and try again later. ", "El catálogo de idiomas no está disponible. Comprueba tu conexión e inténtalo más tarde. ", "O catálogo de idiomas está indisponível. Verifique a conexão e tente novamente mais tarde. ", "Der Sprachkatalog ist nicht verfügbar. Prüfe deine Verbindung und versuche es später erneut. ", "Le catalogue de langues est indisponible. Vérifiez votre connexion et réessayez plus tard. ", "Katalog języków jest niedostępny. Sprawdź połączenie i spróbuj ponownie później. ", "Dil kataloğu kullanılamıyor. Bağlantınızı kontrol edip daha sonra tekrar deneyin. ", "语言目录不可用。请检查网络连接后重试。 ", "言語カタログを利用できません。接続を確認して、後でもう一度お試しください。 " },
            ["Не вдалося завантажити мовний пакет: "] = new[] { "Не вдалося завантажити мовний пакет: ", "Could not download language pack: ", "No se pudo descargar el paquete de idioma: ", "Não foi possível baixar o pacote de idioma: ", "Sprachpaket konnte nicht heruntergeladen werden: ", "Impossible de télécharger le pack de langue : ", "Nie udało się pobrać pakietu językowego: ", "Dil paketi indirilemedi: ", "无法下载语言包：", "言語パックをダウンロードできませんでした: " },
            ["Файл фону не знайдено. Виберіть його повторно."] = new[] { "Файл фону не знайдено. Виберіть його повторно.", "Background file not found. Please select it again.", "No se encontró el archivo de fondo. Selecciónalo de nuevo.", "Arquivo de fundo não encontrado. Selecione-o novamente.", "Hintergrunddatei nicht gefunden. Bitte erneut auswählen.", "Fichier d’arrière-plan introuvable. Veuillez le sélectionner à nouveau.", "Nie znaleziono pliku tła. Wybierz go ponownie.", "Arka plan dosyası bulunamadı. Lütfen yeniden seçin.", "未找到背景文件。请重新选择。", "背景ファイルが見つかりません。もう一度選択してください。" },
            ["Цей формат фону не підтримується."] = new[] { "Цей формат фону не підтримується.", "This background format is not supported.", "Este formato de fondo no es compatible.", "Este formato de plano de fundo não é compatível.", "Dieses Hintergrundformat wird nicht unterstützt.", "Ce format d’arrière-plan n’est pas pris en charge.", "Ten format tła nie jest obsługiwany.", "Bu arka plan biçimi desteklenmiyor.", "不支持此背景格式。", "この背景形式はサポートされていません。" },
            ["Сканування структури папки модів..."] = new[] { "Сканування структури папки модів...", "Scanning the mod folder structure...", "Analizando la estructura de la carpeta de mods...", "Verificando a estrutura da pasta de mods...", "Mod-Ordnerstruktur wird überprüft...", "Analyse de la structure du dossier des mods...", "Skanowanie struktury folderu modów...", "Mod klasörü yapısı taranıyor...", "正在扫描模组文件夹结构...", "MODフォルダー構造をスキャンしています..." },
            ["Перевірка завершилась помилкою: "] = new[] { "Перевірка завершилась помилкою: ", "The check failed: ", "La comprobación falló: ", "A verificação falhou: ", "Die Prüfung ist fehlgeschlagen: ", "La vérification a échoué : ", "Kontrola nie powiodła się: ", "Denetim başarısız oldu: ", "检查失败：", "確認に失敗しました: " },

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
            ["SettingsNavTitle"] = new[] { "Налаштування", "Settings", "Ajustes", "Configurações", "Einstellungen", "Paramètres", "Ustawienia", "Ayarlar", "设置", "設定" },
            ["SettingsNavDescription"] = new[] { "Налаштуй HorizonLoader під себе та The Long Drive.", "Customize HorizonLoader for you and The Long Drive.", "Personaliza HorizonLoader y The Long Drive.", "Personalize o HorizonLoader para The Long Drive.", "Passe HorizonLoader an The Long Drive an.", "Personnalisez HorizonLoader pour The Long Drive.", "Dostosuj HorizonLoader do The Long Drive.", "HorizonLoader'ı The Long Drive için özelleştir.", "为 The Long Drive 自定义 HorizonLoader。", "The Long Drive向けにHorizonLoaderをカスタマイズ。" },
            ["SettingsTabGeneral"] = new[] { "Загальні", "General", "General", "Geral", "Allgemein", "Général", "Ogólne", "Genel", "常规", "一般" },
            ["SettingsTabAppearance"] = new[] { "Зовнішній вигляд", "Appearance", "Apariencia", "Aparência", "Darstellung", "Apparence", "Wygląd", "Görünüm", "外观", "外観" },
            ["SettingsTabGame"] = new[] { "Гра та Версія", "Game & Engine", "Juego y motor", "Jogo e motor", "Spiel & Engine", "Jeu et moteur", "Gra i silnik", "Oyun ve motor", "游戏与引擎", "ゲームとエンジン" },
            ["SettingsTabStorage"] = new[] { "Моди та Сховище", "Storage & Mods", "Almacenamiento y mods", "Armazenamento e mods", "Speicher & Mods", "Stockage et mods", "Pamięć i mody", "Depolama ve modlar", "存储与模组", "ストレージとMOD" },
            ["SettingsTabPrivacy"] = new[] { "Конфіденційність та Безпека", "Privacy & Security", "Privacidad y seguridad", "Privacidade e segurança", "Datenschutz & Sicherheit", "Confidentialité et sécurité", "Prywatność i bezpieczeństwo", "Gizlilik ve güvenlik", "隐私与安全", "プライバシーとセキュリティ" },
            ["SettingsTabNotifications"] = new[] { "Сповіщення", "Notifications", "Notificaciones", "Notificações", "Benachrichtigungen", "Notifications", "Powiadomienia", "Bildirimler", "通知", "通知" },
            ["SettingsTabAbout"] = new[] { "Про програму", "About", "Acerca de", "Sobre", "Über", "À propos", "O programie", "Hakkında", "关于", "このアプリについて" },
            ["SettingsSave"] = new[] { "✓ Зберегти зміни", "✓ Save changes", "✓ Guardar cambios", "✓ Salvar alterações", "✓ Änderungen speichern", "✓ Enregistrer", "✓ Zapisz zmiany", "✓ Değişiklikleri kaydet", "✓ 保存更改", "✓ 変更を保存" },
            ["SettingsSaved"] = new[] { "Зміни збережено", "Changes saved", "Cambios guardados", "Alterações salvas", "Änderungen gespeichert", "Modifications enregistrées", "Zmiany zapisane", "Değişiklikler kaydedildi", "更改已保存", "変更を保存しました" },
            ["SettingsSaveHint"] = new[] { "Параметри автоматично синхронізуються з config.json.", "Settings are automatically synchronized with config.json.", "La configuración se sincroniza automáticamente con config.json.", "As opções são sincronizadas automaticamente com config.json.", "Einstellungen werden automatisch mit config.json synchronisiert.", "Les paramètres sont synchronisés avec config.json.", "Ustawienia są automatycznie synchronizowane z config.json.", "Ayarlar config.json ile otomatik eşitlenir.", "设置会自动同步到 config.json。", "設定は config.json に自動同期されます。" },
            ["SettingsDescGeneral"] = new[] { "Мова, поведінка та запуск лаунчера.", "Language, launcher behavior and startup.", "Idioma, comportamiento e inicio del launcher.", "Idioma, comportamento e inicialização.", "Sprache, Verhalten und Start.", "Langue, comportement et démarrage.", "Język, zachowanie i uruchamianie.", "Dil, başlatıcı davranışı ve başlangıç.", "语言、启动器行为与启动选项。", "言語、動作、起動設定。" },
            ["SettingsDescAppearance"] = new[] { "Теми, кольори та вигляд каталогу модів.", "Themes, colors and mod catalog layout.", "Temas, colores y diseño del catálogo.", "Temas, cores e layout do catálogo.", "Design, Farben und Kataloglayout.", "Thèmes, couleurs et présentation du catalogue.", "Motywy, kolory i układ katalogu.", "Temalar, renkler ve katalog düzeni.", "主题、颜色和模组目录布局。", "テーマ、色、カタログ表示。" },
            ["SettingsDescGame"] = new[] { "Шляхи гри, гілка рушія та параметри запуску.", "Game paths, engine branch and launch options.", "Rutas del juego, rama del motor y opciones de inicio.", "Caminhos do jogo, ramo do motor e opções de início.", "Spielpfade, Engine-Zweig und Startoptionen.", "Chemins du jeu, branche moteur et options de lancement.", "Ścieżki gry, gałąź silnika i opcje uruchamiania.", "Oyun yolları, motor dalı ve başlatma seçenekleri.", "游戏路径、引擎分支与启动参数。", "ゲームパス、エンジンブランチ、起動オプション。" },
            ["SettingsDescStorage"] = new[] { "Місце на диску, встановлені моди та відновлення.", "Disk usage, installed mods and repair.", "Uso del disco, mods instalados y reparación.", "Uso do disco, mods instalados e reparo.", "Speicherplatz, installierte Mods und Reparatur.", "Espace disque, mods installés et réparation.", "Miejsce na dysku, zainstalowane mody i naprawa.", "Disk kullanımı, yüklü modlar ve onarım.", "磁盘空间、已安装模组与修复。", "ディスク使用量、導入済みMOD、修復。" },
            ["SettingsDescPrivacy"] = new[] { "Контроль даних, перевірка файлів і Creator Studio.", "Data controls, file scanning and Creator Studio.", "Control de datos, análisis de archivos y Creator Studio.", "Controlo de dados, verificação de ficheiros e Creator Studio.", "Datenschutz, Dateiprüfung und Creator Studio.", "Contrôle des données, analyse des fichiers et Creator Studio.", "Kontrola danych, skanowanie plików i Creator Studio.", "Veri kontrolleri, dosya taraması ve Creator Studio.", "数据控制、文件扫描与 Creator Studio。", "データ管理、ファイル検査、Creator Studio。" },
            ["SettingsDescNotifications"] = new[] { "Керуй сповіщеннями та звуком лаунчера.", "Control launcher alerts and sounds.", "Controla alertas y sonidos del launcher.", "Controle alertas e sons do launcher.", "Launcher-Hinweise und Töne steuern.", "Gérez les alertes et sons du launcher.", "Zarządzaj alertami i dźwiękami launchera.", "Başlatıcı bildirimlerini ve seslerini yönet.", "管理启动器通知与声音。", "ランチャーの通知とサウンドを管理。" },
            ["SettingsDescAbout"] = new[] { "Версія, оновлення та діагностичні журнали.", "Version, updates and diagnostic logs.", "Versión, actualizaciones y registros.", "Versão, atualizações e logs de diagnóstico.", "Version, Updates und Diagnoseprotokolle.", "Version, mises à jour et journaux de diagnostic.", "Wersja, aktualizacje i logi diagnostyczne.", "Sürüm, güncellemeler ve tanılama günlükleri.", "版本、更新与诊断日志。", "バージョン、更新、診断ログ。" },
            ["SettingsBehavior"] = new[] { "Поведінка програми", "Application behavior", "Comportamiento de la aplicación", "Comportamento do aplicativo", "App-Verhalten", "Comportement de l’application", "Zachowanie aplikacji", "Uygulama davranışı", "应用行为", "アプリの動作" },
            ["SettingsLanguageCatalog"] = new[] { "Мови світу", "World languages", "Idiomas del mundo", "Idiomas do mundo", "Weltsprachen", "Langues du monde", "Języki świata", "Dünya dilleri", "全球语言", "世界の言語" },
            ["SettingsLanguageSearch"] = new[] { "Пошук за назвою мови...", "Search by language name...", "Buscar idioma...", "Pesquisar idioma...", "Sprache suchen...", "Rechercher une langue...", "Szukaj języka...", "Dil ara...", "搜索语言...", "言語を検索..." },
            ["SettingsDownload"] = new[] { "⬇ Завантажити", "⬇ Download", "⬇ Descargar", "⬇ Baixar", "⬇ Herunterladen", "⬇ Télécharger", "⬇ Pobierz", "⬇ İndir", "⬇ 下载", "⬇ ダウンロード" },
            ["SettingsBuiltIn"] = new[] { "Вбудовано", "Built in", "Integrado", "Embutido", "Integriert", "Intégré", "Wbudowany", "Yerleşik", "内置", "内蔵" },
            ["SettingsDownloaded"] = new[] { "Завантажено", "Downloaded", "Descargado", "Baixado", "Heruntergeladen", "Téléchargé", "Pobrano", "İndirildi", "已下载", "ダウンロード済み" },
            ["SettingsCloudStatus"] = new[] { "Мови кешуються для роботи офлайн.", "Language packs are cached for offline use.", "Los paquetes se guardan para uso sin conexión.", "Os pacotes ficam em cache para uso offline.", "Sprachpakete werden offline zwischengespeichert.", "Les packs sont mis en cache hors ligne.", "Pakiety językowe są buforowane offline.", "Dil paketleri çevrimdışı kullanım için önbelleğe alınır.", "语言包会缓存以供离线使用。", "言語パックはオフライン用にキャッシュされます。" },
            ["SettingsAutoStart"] = new[] { "Запускати разом із Windows", "Start with Windows", "Iniciar con Windows", "Iniciar com o Windows", "Mit Windows starten", "Démarrer avec Windows", "Uruchamiaj z Windowsem", "Windows ile başlat", "随 Windows 启动", "Windowsと同時に起動" },
            ["SettingsAutoStartDesc"] = new[] { "Автоматично відкривати HorizonLoader під час входу в систему.", "Open HorizonLoader automatically when you sign in.", "Abrir HorizonLoader al iniciar sesión.", "Abrir HorizonLoader ao entrar.", "HorizonLoader bei der Anmeldung automatisch öffnen.", "Ouvrir HorizonLoader à la connexion.", "Uruchamiaj HorizonLoader po zalogowaniu.", "Oturum açınca HorizonLoader'ı otomatik aç.", "登录 Windows 时自动打开 HorizonLoader。", "サインイン時にHorizonLoaderを自動起動。" },
            ["SettingsStartTray"] = new[] { "Запускати згорнутим у трей", "Start minimized to tray", "Iniciar minimizado en bandeja", "Iniciar minimizado na bandeja", "Minimiert im Infobereich starten", "Démarrer dans la zone de notification", "Uruchamiaj w zasobniku", "Tepsiye küçültülmüş başlat", "启动时最小化到托盘", "トレイに最小化して起動" },
            ["SettingsCloseTray"] = new[] { "Згортати в трей при закритті ×", "Minimize to tray on close", "Minimizar a bandeja al cerrar", "Minimizar para bandeja ao fechar", "Beim Schließen minimieren", "Réduire dans la zone de notification à la fermeture", "Minimalizuj do zasobnika po zamknięciu", "Kapatınca sistem tepsisine küçült", "关闭时最小化到托盘", "閉じるときにトレイへ最小化" },
            ["SettingsGameTray"] = new[] { "Згортати в трей при запуску гри", "Minimize to tray when game starts", "Minimizar al iniciar el juego", "Minimizar ao iniciar o jogo", "Beim Spielstart minimieren", "Réduire au lancement du jeu", "Minimalizuj po uruchomieniu gry", "Oyun başladığında tepsiye küçült", "游戏启动时最小化到托盘", "ゲーム起動時にトレイへ最小化" },
            ["SettingsDoubleClick"] = new[] { "Подвійний клік для запуску", "Double-click to install or launch", "Doble clic para instalar o iniciar", "Duplo clique para instalar ou iniciar", "Doppelklick zum Installieren/Starten", "Double-clic pour installer ou lancer", "Dwuklik, aby instalować lub uruchomić", "Yüklemek veya başlatmak için çift tıkla", "双击安装或启动", "ダブルクリックで導入・起動" },
            ["SettingsStreamer"] = new[] { "Режим стрімера — приховувати особисті шляхи", "Streamer mode — hide personal paths", "Modo streamer: ocultar rutas personales", "Modo streamer: ocultar caminhos pessoais", "Streamermodus: persönliche Pfade verbergen", "Mode streamer : masquer les chemins personnels", "Tryb streamera — ukryj ścieżki osobiste", "Yayıncı modu — kişisel yolları gizle", "主播模式：隐藏个人路径", "配信者モード：個人パスを隠す" },
            ["SettingsTheme"] = new[] { "Тема інтерфейсу", "Interface theme", "Tema de interfaz", "Tema da interface", "Oberflächendesign", "Thème de l’interface", "Motyw interfejsu", "Arayüz teması", "界面主题", "インターフェーステーマ" },
            ["CatalogSearchPlaceholder"] = new[] { "Пошук модів за назвою, автором або описом…", "Search mods by name, author, or description…", "Buscar mods por nombre, autor o descripción…", "Pesquisar mods por nome, autor ou descrição…", "Mods nach Name, Autor oder Beschreibung suchen…", "Rechercher des mods par nom, auteur ou description…", "Szukaj modów według nazwy, autora lub opisu…", "Modları ada, yazara veya açıklamaya göre ara…", "按名称、作者或描述搜索模组…", "名前、作者、説明でMODを検索…" },
            ["CatalogUrlPlaceholder"] = new[] { "Посилання на GitHub-реліз, репозиторій або файл DLL/ZIP", "Link to a GitHub release, repository, or DLL/ZIP file", "Enlace a una versión de GitHub, repositorio o archivo DLL/ZIP", "Link para uma versão do GitHub, repositório ou arquivo DLL/ZIP", "Link zu GitHub-Release, Repository oder DLL-/ZIP-Datei", "Lien vers une release GitHub, un dépôt ou un fichier DLL/ZIP", "Link do wydania GitHub, repozytorium lub pliku DLL/ZIP", "GitHub sürümü, deposu veya DLL/ZIP dosyası bağlantısı", "GitHub 发布、仓库或 DLL/ZIP 文件链接", "GitHubリリース、リポジトリ、DLL/ZIPファイルへのリンク" },
            ["LightboxClose"] = new[] { "Закрити", "Close", "Cerrar", "Fechar", "Schließen", "Fermer", "Zamknij", "Kapat", "关闭", "閉じる" },
            ["SettingsThemeHint"] = new[] { "Вибрана тема застосовується до всього інтерфейсу та живого попереднього перегляду.", "The selected theme is applied throughout the interface and live preview.", "El tema elegido se aplica a toda la interfaz y a la vista previa.", "O tema selecionado é aplicado a toda a interface e à prévia.", "Das gewählte Design gilt für die gesamte Oberfläche und die Live-Vorschau.", "Le thème choisi s’applique à toute l’interface et à l’aperçu en direct.", "Wybrany motyw obejmuje cały interfejs i podgląd na żywo.", "Seçilen tema tüm arayüze ve canlı önizlemeye uygulanır.", "所选主题将应用于整个界面和实时预览。", "選択したテーマはインターフェイス全体とライブプレビューに適用されます。" },
            ["SettingsAccentPickerTitle"] = new[] { "Візуальний вибір кольору", "Visual color picker", "Selector visual de color", "Seletor visual de cores", "Visuelle Farbauswahl", "Sélecteur visuel de couleur", "Wizualny wybór koloru", "Görsel renk seçici", "可视化颜色选择器", "ビジュアルカラーピッカー" },
            ["SettingsAccentHue"] = new[] { "Відтінок", "Hue", "Tono", "Matiz", "Farbton", "Teinte", "Odcień", "Ton", "色相", "色相" },
            ["SettingsAccentPickerHint"] = new[] { "Перетягуй у квадраті, щоб змінити насиченість і яскравість. Перетягуй спектр нижче, щоб змінити відтінок.", "Drag inside the square to change saturation and brightness. Drag the spectrum below to change hue.", "Arrastra dentro del cuadrado para cambiar la saturación y el brillo. Arrastra el espectro inferior para cambiar el tono.", "Arraste dentro do quadrado para alterar a saturação e o brilho. Arraste o espectro abaixo para alterar a matiz.", "Ziehe im Quadrat, um Sättigung und Helligkeit zu ändern. Ziehe das Spektrum darunter, um den Farbton zu ändern.", "Faites glisser dans le carré pour modifier la saturation et la luminosité. Faites glisser le spectre pour modifier la teinte.", "Przeciągaj w kwadracie, aby zmienić nasycenie i jasność. Przeciągaj poniższe spektrum, aby zmienić odcień.", "Doygunluğu ve parlaklığı değiştirmek için kare içinde sürükleyin. Tonu değiştirmek için alttaki spektrumu sürükleyin.", "在方块内拖动以调整饱和度和亮度；拖动下方色谱以更改色相。", "四角の中をドラッグして彩度と明るさを調整し、下のスペクトルをドラッグして色相を変更します。" },
            ["SettingsEffectsHint"] = new[] { "Візуальні ефекти використовують додаткові ресурси GPU; анімація фону призупиняється під час гри.", "Visual effects use additional GPU resources; background animation pauses while the game is running.", "Los efectos visuales usan más recursos de GPU; la animación de fondo se pausa mientras juegas.", "Os efeitos visuais usam mais recursos da GPU; a animação de fundo é pausada durante o jogo.", "Visuelle Effekte benötigen zusätzliche GPU-Ressourcen; die Hintergrundanimation pausiert während des Spiels.", "Les effets visuels utilisent davantage de ressources GPU ; l’animation de fond s’arrête pendant le jeu.", "Efekty wizualne zużywają dodatkowe zasoby GPU; animacja tła zatrzymuje się podczas gry.", "Görsel efektler ek GPU kaynakları kullanır; oyun çalışırken arka plan animasyonu duraklatılır.", "视觉效果会占用更多 GPU 资源；游戏运行时背景动画会暂停。", "視覚効果はGPUリソースを追加で使用します。ゲーム中は背景アニメーションが一時停止します。" },
            ["SettingsWallpaperTitle"] = new[] { "Живі шпалери (відео / фото на фоні)", "Live wallpapers (video / photo background)", "Fondos animados (vídeo / foto)", "Papéis de parede dinâmicos (vídeo / foto)", "Live-Hintergründe (Video / Foto)", "Fonds d’écran animés (vidéo / photo)", "Tapety na żywo (wideo / zdjęcie)", "Canlı duvar kâğıtları (video / fotoğraf)", "动态壁纸（视频 / 照片背景）", "ライブ壁紙（動画 / 写真）" },
            ["SettingsWallpaperDescription"] = new[] { "Вибери власне відео або зображення. Фон автоматично зупиняється під час гри, згортання або приховування лаунчера.", "Choose a video or image. Playback pauses while the game is running or the launcher is minimized or hidden.", "Elige un vídeo o una imagen. La reproducción se pausa al jugar o al minimizar u ocultar el launcher.", "Escolha um vídeo ou imagem. A reprodução pausa durante o jogo ou quando o launcher é minimizado ou ocultado.", "Wähle ein Video oder Bild. Die Wiedergabe pausiert während des Spiels oder wenn der Launcher minimiert bzw. ausgeblendet ist.", "Choisissez une vidéo ou une image. La lecture s’arrête pendant le jeu ou lorsque le launcher est réduit ou masqué.", "Wybierz wideo lub obraz. Odtwarzanie zatrzymuje się podczas gry oraz po zminimalizowaniu lub ukryciu launchera.", "Bir video veya görüntü seçin. Oyun sırasında ya da başlatıcı küçültüldüğünde veya gizlendiğinde oynatma duraklar.", "选择视频或图片。游戏运行、启动器最小化或隐藏时，背景播放会暂停。", "動画または画像を選択します。ゲーム中やランチャーを最小化・非表示にすると再生を一時停止します。" },
            ["SettingsChooseWallpaper"] = new[] { "🎬 Обрати відео або фото…", "🎬 Choose video or photo…", "🎬 Elegir vídeo o foto…", "🎬 Escolher vídeo ou foto…", "🎬 Video oder Foto auswählen…", "🎬 Choisir une vidéo ou une photo…", "🎬 Wybierz wideo lub zdjęcie…", "🎬 Video veya fotoğraf seç…", "🎬 选择视频或照片…", "🎬 動画または写真を選択…" },
            ["SettingsResetWallpaper"] = new[] { "✕ Скинути фон", "✕ Reset background", "✕ Restablecer fondo", "✕ Redefinir fundo", "✕ Hintergrund zurücksetzen", "✕ Réinitialiser le fond", "✕ Resetuj tło", "✕ Arka planı sıfırla", "✕ 重置背景", "✕ 背景をリセット" },
            ["SettingsBackgroundVisibility"] = new[] { "Видимість фону", "Background visibility", "Visibilidad del fondo", "Visibilidade do fundo", "Hintergrundsichtbarkeit", "Visibilité de l’arrière-plan", "Widoczność tła", "Arka plan görünürlüğü", "背景可见度", "背景の表示" },
            ["SettingsPanelDarkening"] = new[] { "Затемнення панелей", "Panel opacity", "Opacidad de los paneles", "Opacidade dos painéis", "Paneldeckkraft", "Opacité des panneaux", "Nieprzezroczystość paneli", "Panel opaklığı", "面板不透明度", "パネルの不透明度" },
            ["SettingsAccentEditFirst"] = new[] { "Редагувати перший колір акценту", "Edit first accent color", "Editar el primer color de acento", "Editar a primeira cor de destaque", "Erste Akzentfarbe bearbeiten", "Modifier la première couleur d’accent", "Edytuj pierwszy kolor akcentu", "İlk vurgu rengini düzenle", "编辑第一种强调色", "最初のアクセントカラーを編集" },
            ["SettingsAccentEditSecond"] = new[] { "Редагувати другий колір акценту", "Edit second accent color", "Editar el segundo color de acento", "Editar a segunda cor de destaque", "Zweite Akzentfarbe bearbeiten", "Modifier la deuxième couleur d’accent", "Edytuj drugi kolor akcentu", "İkinci vurgu rengini düzenle", "编辑第二种强调色", "2番目のアクセントカラーを編集" },
            ["SettingsWallpaperNone"] = new[] { "Фон не вибрано", "No background selected", "No se ha seleccionado ningún fondo", "Nenhum fundo selecionado", "Kein Hintergrund ausgewählt", "Aucun arrière-plan sélectionné", "Nie wybrano tła", "Arka plan seçilmedi", "未选择背景", "背景が選択されていません" },
            ["SettingsWallpaperFileMissing"] = new[] { "Файл фону не знайдено. Вибери його повторно.", "Background file not found. Please select it again.", "No se encontró el archivo de fondo. Selecciónalo de nuevo.", "Arquivo de fundo não encontrado. Selecione-o novamente.", "Hintergrunddatei nicht gefunden. Bitte erneut auswählen.", "Fichier d’arrière-plan introuvable. Veuillez le sélectionner à nouveau.", "Nie znaleziono pliku tła. Wybierz go ponownie.", "Arka plan dosyası bulunamadı. Lütfen yeniden seçin.", "未找到背景文件，请重新选择。", "背景ファイルが見つかりません。もう一度選択してください。" },
            ["SettingsWallpaperPhoto"] = new[] { "Фото-фон: {0}", "Photo background: {0}", "Fondo de foto: {0}", "Fundo de foto: {0}", "Fotohintergrund: {0}", "Arrière-plan photo : {0}", "Tło zdjęciowe: {0}", "Fotoğraf arka planı: {0}", "照片背景：{0}", "写真の背景：{0}" },
            ["SettingsWallpaperVideo"] = new[] { "Відео-фон: {0}", "Video background: {0}", "Fondo de vídeo: {0}", "Fundo de vídeo: {0}", "Videohintergrund: {0}", "Arrière-plan vidéo : {0}", "Tło wideo: {0}", "Video arka planı: {0}", "视频背景：{0}", "動画の背景：{0}" },
            ["SettingsWallpaperUnsupported"] = new[] { "Цей формат фону не підтримується.", "This background format is not supported.", "Este formato de fondo no es compatible.", "Este formato de plano de fundo não é compatível.", "Dieses Hintergrundformat wird nicht unterstützt.", "Ce format d’arrière-plan n’est pas pris en charge.", "Ten format tła nie jest obsługiwany.", "Bu arka plan biçimi desteklenmiyor.", "不支持此背景格式。", "この背景形式はサポートされていません。" },
            ["SettingsWallpaperLoadError"] = new[] { "Не вдалося відкрити фон: {0}", "Could not open background: {0}", "No se pudo abrir el fondo: {0}", "Não foi possível abrir o fundo: {0}", "Hintergrund konnte nicht geöffnet werden: {0}", "Impossible d’ouvrir l’arrière-plan : {0}", "Nie można otworzyć tła: {0}", "Arka plan açılamadı: {0}", "无法打开背景：{0}", "背景を開けませんでした：{0}" },
            ["SettingsWallpaperCodecError"] = new[] { "Windows не зміг відкрити відео (формат або кодек не підтримується).", "Windows could not open the video (unsupported format or codec).", "Windows no pudo abrir el vídeo (formato o códec no compatible).", "O Windows não conseguiu abrir o vídeo (formato ou codec não compatível).", "Windows konnte das Video nicht öffnen (Format oder Codec nicht unterstützt).", "Windows n’a pas pu ouvrir la vidéo (format ou codec non pris en charge).", "System Windows nie mógł otworzyć wideo (nieobsługiwany format lub kodek).", "Windows videoyu açamadı (biçim veya codec desteklenmiyor).", "Windows 无法打开视频（不支持的格式或编解码器）。", "Windowsで動画を開けませんでした（形式またはコーデックが非対応）。" },
            ["SettingsThemeSystem"] = new[] { "Система Windows", "Windows system", "Sistema Windows", "Sistema Windows", "Windows-System", "Système Windows", "System Windows", "Windows sistemi", "Windows 系统", "Windowsシステム" },
            ["SettingsThemeLight"] = new[] { "Світла", "Light", "Claro", "Claro", "Hell", "Clair", "Jasny", "Açık", "浅色", "ライト" },
            ["SettingsThemeDark"] = new[] { "Темна космічна", "Dark space", "Oscura espacial", "Escura espacial", "Dunkel", "Sombre", "Ciemny", "Koyu", "深色", "ダーク" },
            ["SettingsThemeOled"] = new[] { "OLED — чорна", "OLED black", "Negro OLED", "Preto OLED", "OLED-Schwarz", "Noir OLED", "Czarny OLED", "OLED siyah", "OLED 黑色", "OLEDブラック" },
            ["SettingsAccent"] = new[] { "Колір акценту", "Accent color", "Color de acento", "Cor de destaque", "Akzentfarbe", "Couleur d’accent", "Kolor akcentu", "Vurgu rengi", "强调色", "アクセントカラー" },
            ["SettingsAccentMode"] = new[] { "Режим акценту", "Accent mode", "Modo de acento", "Modo de destaque", "Akzentmodus", "Mode d’accent", "Tryb akcentu", "Vurgu modu", "强调模式", "アクセントモード" },
            ["SettingsGradient"] = new[] { "Градієнт", "Gradient", "Degradado", "Gradiente", "Verlauf", "Dégradé", "Gradient", "Gradyan", "渐变", "グラデーション" },
            ["SettingsFlat"] = new[] { "Однотонний", "Flat", "Plano", "Sólido", "Einfarbig", "Uni", "Jednolity", "Düz", "纯色", "単色" },
            ["SettingsCustomColor"] = new[] { "Власний колір…", "Custom color…", "Color personalizado…", "Cor personalizada…", "Eigene Farbe…", "Couleur personnalisée…", "Własny kolor…", "Özel renk…", "自定义颜色…", "カスタムカラー…" },
            ["SettingsCatalogLayout"] = new[] { "Макет каталогу модів", "Mod catalog layout", "Diseño del catálogo de mods", "Layout do catálogo de mods", "Mod-Kataloglayout", "Disposition du catalogue", "Układ katalogu modów", "Mod kataloğu düzeni", "模组目录布局", "MODカタログのレイアウト" },
            ["SettingsGrid"] = new[] { "Плитка / Сітка", "Grid", "Cuadrícula", "Grelha", "Raster", "Grille", "Siatka", "Izgara", "网格", "グリッド" },
            ["SettingsList"] = new[] { "Компактний список", "Compact list", "Lista compacta", "Lista compacta", "Kompakte Liste", "Liste compacte", "Lista kompaktowa", "Kompakt liste", "紧凑列表", "コンパクトリスト" },
            ["SettingsCosmic"] = new[] { "Космічне підсвічування фону", "Cosmic background glow", "Brillo cósmico de fondo", "Brilho cósmico de fundo", "Kosmisches Hintergrundlicht", "Lueur cosmique", "Kosmiczna poświata", "Kozmik arka plan parıltısı", "宇宙背景光效", "宇宙背景の光彩" },
            ["SettingsTransparent"] = new[] { "Напівпрозорі панелі", "Transparent panels", "Paneles transparentes", "Painéis transparentes", "Transparente Bedienfelder", "Panneaux transparents", "Przezroczyste panele", "Şeffaf paneller", "半透明面板", "半透明パネル" },
            ["SettingsGamePath"] = new[] { "Шлях до The Long Drive", "The Long Drive folder", "Carpeta de The Long Drive", "Pasta do The Long Drive", "The Long Drive-Ordner", "Dossier The Long Drive", "Folder The Long Drive", "The Long Drive klasörü", "The Long Drive 文件夹", "The Long Driveフォルダー" },
            ["SettingsAutoSearchSteam"] = new[] { "Автопошук у Steam", "Auto-detect in Steam", "Buscar automáticamente en Steam", "Detetar automaticamente no Steam", "Steam automatisch suchen", "Détection automatique Steam", "Wykryj w Steam", "Steam'de otomatik bul", "在 Steam 中自动查找", "Steamで自動検出" },
            ["SettingsOverlay"] = new[] { "Вбудований оверлей у грі (M)", "In-game overlay (M)", "Superposición en el juego (M)", "Overlay no jogo (M)", "Ingame-Overlay (M)", "Overlay en jeu (M)", "Nakładka w grze (M)", "Oyun içi katman (M)", "游戏内覆盖层 (M)", "ゲーム内オーバーレイ (M)" },
            ["SettingsFastDelete"] = new[] { "Без підтвердження при видаленні модів", "Delete mods without confirmation", "Eliminar mods sin confirmar", "Excluir mods sem confirmação", "Mods ohne Bestätigung löschen", "Supprimer les mods sans confirmation", "Usuwaj mody bez potwierdzenia", "Onaysız mod sil", "删除模组时不再确认", "MOD削除時に確認しない" },
            ["SettingsLaunchArgs"] = new[] { "Параметри запуску (необов’язково)", "Launch arguments (optional)", "Argumentos de inicio (opcional)", "Argumentos de inicialização (opcional)", "Startargumente (optional)", "Arguments de lancement (facultatif)", "Argumenty uruchamiania (opcjonalnie)", "Başlatma bağımsız değişkenleri", "启动参数（可选）", "起動引数（任意）" },
            ["SettingsStoragePath"] = new[] { "Папка модів", "Mods folder", "Carpeta de mods", "Pasta de mods", "Mod-Ordner", "Dossier des mods", "Folder modów", "Mod klasörü", "模组文件夹", "MODフォルダー" },
            ["SettingsOpenFolder"] = new[] { "Відкрити папку", "Open folder", "Abrir carpeta", "Abrir pasta", "Ordner öffnen", "Ouvrir le dossier", "Otwórz folder", "Klasörü aç", "打开文件夹", "フォルダーを開く" },
            ["SettingsDiskUsage"] = new[] { "Використання диска", "Disk usage", "Uso del disco", "Uso do disco", "Speicherplatz", "Utilisation du disque", "Użycie dysku", "Disk kullanımı", "磁盘使用情况", "ディスク使用量" },
            ["SettingsFreeSpace"] = new[] { "Вільно на диску", "Free on disk", "Espacio libre", "Espaço livre", "Freier Speicher", "Espace libre", "Wolne miejsce", "Boş alan", "磁盘可用空间", "空き容量" },
            ["SettingsInstalledMods"] = new[] { "Встановлені моди", "Installed mods", "Mods instalados", "Mods instalados", "Installierte Mods", "Mods installés", "Zainstalowane mody", "Yüklü modlar", "已安装模组", "導入済みMOD" },
            ["SettingsScanNow"] = new[] { "Сканувати зараз", "Scan now", "Analizar ahora", "Verificar agora", "Jetzt scannen", "Analyser maintenant", "Skanuj teraz", "Şimdi tara", "立即扫描", "今すぐスキャン" },
            ["SettingsCreatorProgram"] = new[] { "Партнерська програма / Ключ креатора", "Creator program / Key", "Programa de creadores / Clave", "Programa de criadores / Chave", "Creator-Programm / Schlüssel", "Programme créateur / Clé", "Program twórców / Klucz", "İçerik üretici programı / Anahtar", "创作者计划 / 密钥", "クリエイタープログラム / キー" },
            ["SettingsFlexibleLayout"] = new[] { "Гнучкий макет інтерфейсу", "Flexible interface layout", "Diseño flexible de la interfaz", "Layout flexível da interface", "Flexibles Oberflächenlayout", "Disposition flexible de l’interface", "Elastyczny układ interfejsu", "Esnek arayüz düzeni", "灵活界面布局", "柔軟なインターフェイスレイアウト" },
            ["SettingsNavPosition"] = new[] { "Розташування панелі", "Navigation position", "Posición de navegación", "Posição da navegação", "Navigationsposition", "Position de navigation", "Położenie nawigacji", "Gezinme konumu", "导航位置", "ナビゲーション位置" },
            ["SettingsNavPositionHint"] = new[] { "Перетягни ручку ⋮⋮ до потрібного краю вікна.", "Drag the ⋮⋮ handle to any window edge.", "Arrastra el control ⋮⋮ hasta cualquier borde.", "Arraste a alça ⋮⋮ para qualquer borda.", "Ziehe den ⋮⋮-Griff an einen Fensterrand.", "Faites glisser la poignée ⋮⋮ vers un bord.", "Przeciągnij uchwyt ⋮⋮ do krawędzi okna.", "⋮⋮ tutamacını pencere kenarına sürükleyin.", "将 ⋮⋮ 手柄拖到窗口边缘。", "⋮⋮ ハンドルをウィンドウ端へドラッグします。" },
            ["SettingsNavLeft"] = new[] { "Зліва", "Left", "Izquierda", "Esquerda", "Links", "À gauche", "Lewa", "Sol", "左侧", "左" },
            ["SettingsNavRight"] = new[] { "Справа", "Right", "Derecha", "Direita", "Rechts", "À droite", "Prawa", "Sağ", "右侧", "右" },
            ["SettingsNavBottom"] = new[] { "Знизу", "Bottom Dock", "Abajo", "Inferior", "Unten", "En bas", "Dół", "Alt", "底部", "下" },
            ["SettingsNavTop"] = new[] { "Зверху", "Top Bar", "Arriba", "Superior", "Oben", "En haut", "Góra", "Üst", "顶部", "上" },
            ["SettingsNavDisplay"] = new[] { "Вигляд панелі", "Navigation display", "Vista de navegación", "Exibição da navegação", "Navigationsanzeige", "Affichage de navigation", "Wygląd nawigacji", "Gezinme görünümü", "导航显示", "ナビゲーション表示" },
            ["SettingsNavCompact"] = new[] { "Компактний (тільки іконки)", "Compact (icons only)", "Compacto (solo iconos)", "Compacto (somente ícones)", "Kompakt (nur Symbole)", "Compact (icônes uniquement)", "Kompaktowy (tylko ikony)", "Kompakt (yalnızca simgeler)", "紧凑（仅图标）", "コンパクト（アイコンのみ）" },
            ["SettingsNavExpanded"] = new[] { "Розгорнутий (іконки + підписи)", "Expanded (icons + labels)", "Expandido (iconos + etiquetas)", "Expandido (ícones + rótulos)", "Erweitert (Symbole + Beschriftungen)", "Étendu (icônes + libellés)", "Rozszerzony (ikony + etykiety)", "Genişletilmiş (simgeler + etiketler)", "展开（图标 + 标签）", "展開（アイコン + ラベル）" },
            ["SettingsNavStyle"] = new[] { "Стиль панелі", "Navigation style", "Estilo de navegación", "Estilo da navegação", "Navigationsstil", "Style de navigation", "Styl nawigacji", "Gezinme stili", "导航样式", "ナビゲーションスタイル" },
            ["SettingsNavOrderTitle"] = new[] { "Порядок кнопок навігації", "Navigation button order", "Orden de los botones de navegación", "Ordem dos botões de navegação", "Reihenfolge der Navigation", "Ordre des boutons de navigation", "Kolejność przycisków nawigacji", "Gezinme düğmelerinin sırası", "导航按钮顺序", "ナビゲーションボタンの順序" },
            ["SettingsNavOrderHint"] = new[] { "Змінюй порядок вкладок стрілками. Зміни зберігаються автоматично.", "Use the arrows to reorder tabs. Your order is saved automatically.", "Usa las flechas para reordenar las pestañas. Se guarda automáticamente.", "Use as setas para reordenar as abas. A ordem é salva automaticamente.", "Ändere die Reihenfolge mit den Pfeilen. Sie wird automatisch gespeichert.", "Utilisez les flèches pour réorganiser les onglets. L’ordre est enregistré automatiquement.", "Użyj strzałek, aby zmienić kolejność kart. Zapisuje się automatycznie.", "Sekmeleri sıralamak için okları kullanın. Sıra otomatik kaydedilir.", "使用箭头调整标签顺序。更改会自动保存。", "矢印でタブの順序を変更します。自動的に保存されます。" },
            ["SettingsMoveUp"] = new[] { "Перемістити вище", "Move up", "Mover arriba", "Mover para cima", "Nach oben", "Déplacer vers le haut", "Przenieś w górę", "Yukarı taşı", "上移", "上へ移動" },
            ["SettingsMoveDown"] = new[] { "Перемістити нижче", "Move down", "Mover abajo", "Mover para baixo", "Nach unten", "Déplacer vers le bas", "Przenieś w dół", "Aşağı taşı", "下移", "下へ移動" },
            ["SettingsNavFloating"] = new[] { "Парячий острівець (Floating Island)", "Floating Island", "Isla flotante", "Ilha flutuante", "Schwebende Insel", "Îlot flottant", "Pływająca wyspa", "Yüzen ada", "悬浮岛", "フローティングアイランド" },
            ["SettingsNavDocked"] = new[] { "Прикріплена до краю (Docked Edge)", "Docked Edge", "Anclada al borde", "Ancorada à borda", "Am Rand angedockt", "Ancré au bord", "Przypięta do krawędzi", "Kenar bağlantılı", "贴边停靠", "端にドッキング" },
            ["SettingsInterfaceCornerRadius"] = new[] { "Заокруглення кутів інтерфейсу", "Interface corner radius", "Radio de las esquinas", "Arredondamento dos cantos", "Eckenradius der Oberfläche", "Rayon des coins de l’interface", "Zaokrąglenie narożników", "Arayüz köşe yarıçapı", "界面圆角", "インターフェイスの角丸" },
            ["SettingsResetLayout"] = new[] { "↺ Скинути макет за замовчуванням", "↺ Reset layout to default", "↺ Restablecer diseño", "↺ Restaurar layout padrão", "↺ Standardlayout wiederherstellen", "↺ Réinitialiser la disposition", "↺ Przywróć domyślny układ", "↺ Varsayılan düzene sıfırla", "↺ 重置为默认布局", "↺ レイアウトを初期設定に戻す" },
            ["SettingsLivePreview"] = new[] { "ОБ’ЄМНЕ ПОПЕРЕДНЄ ПЕРЕГЛЯДАННЯ", "3D LIVE PREVIEW", "VISTA PREVIA 3D", "PRÉVIA 3D", "3D-LIVE-VORSCHAU", "APERÇU 3D", "PODGLĄD 3D", "3B CANLI ÖNİZLEME", "3D 实时预览", "3Dライブプレビュー" },
            ["SettingsPreviewPlay"] = new[] { "▶ Грати", "▶ Play", "▶ Jugar", "▶ Jogar", "▶ Spielen", "▶ Jouer", "▶ Graj", "▶ Oyna", "▶ 开始游戏", "▶ プレイ" },
            ["SettingsPreviewModOne"] = new[] { "Пак транспорту", "Vehicle pack", "Paquete de vehículos", "Pacote de veículos", "Fahrzeugpaket", "Pack de véhicules", "Pakiet pojazdów", "Araç paketi", "载具包", "車両パック" },
            ["SettingsPreviewModTwo"] = new[] { "Виживання", "Survival", "Supervivencia", "Sobrevivência", "Überleben", "Survie", "Przetrwanie", "Hayatta kalma", "生存", "サバイバル" },
            ["SettingsPreviewModThree"] = new[] { "Візуальні ефекти", "Visuals", "Gráficos", "Visuais", "Grafik", "Visuels", "Grafika", "Görseller", "视觉效果", "ビジュアル" },
            ["SettingsQuietSettingsChanges"] = new[] { "Тихий режим під час зміни налаштувань", "Quiet mode while changing settings", "Modo silencioso al cambiar ajustes", "Modo silencioso ao alterar configurações", "Ruhemodus beim Ändern von Einstellungen", "Mode silencieux pendant les réglages", "Cisza podczas zmiany ustawień", "Ayarları değiştirirken sessiz mod", "更改设置时静音", "設定変更中はサイレントモード" },
            ["SettingsQuietSettingsChangesHint"] = new[] { "Не відтворювати звук для подій, що збігаються зі зміною параметрів.", "Suppress event sounds while settings are being changed.", "Silencia los eventos mientras cambias ajustes.", "Silencia eventos durante alterações nas configurações.", "Ereignistöne beim Ändern von Einstellungen unterdrücken.", "Coupe les sons d’événement pendant les réglages.", "Wycisz dźwięki zdarzeń podczas zmiany ustawień.", "Ayar değiştirirken olay seslerini susturur.", "更改设置时抑制事件声音。", "設定変更中のイベント音を抑制します。" },
            ["SettingsChooseSound"] = new[] { "🎵 Обрати свій звук (.wav / .mp3)…", "🎵 Choose custom sound (.wav / .mp3)…", "🎵 Elegir sonido (.wav / .mp3)…", "🎵 Escolher som (.wav / .mp3)…", "🎵 Eigenen Ton wählen (.wav / .mp3)…", "🎵 Choisir un son (.wav / .mp3)…", "🎵 Wybierz dźwięk (.wav / .mp3)…", "🎵 Özel ses seç (.wav / .mp3)…", "🎵 选择自定义声音（.wav / .mp3）…", "🎵 カスタムサウンドを選択（.wav / .mp3）…" },
            ["SettingsPreviewSound"] = new[] { "▶ Прослухати", "▶ Preview", "▶ Escuchar", "▶ Ouvir", "▶ Vorschau", "▶ Écouter", "▶ Odsłuchaj", "▶ Önizle", "▶ 试听", "▶ 試聴" },
            ["SettingsDefaultSound"] = new[] { "↺ Стандартний звук", "↺ Default sound", "↺ Sonido predeterminado", "↺ Som padrão", "↺ Standardton", "↺ Son par défaut", "↺ Domyślny dźwięk", "↺ Varsayılan ses", "↺ 默认声音", "↺ デフォルト音" },
            ["SettingsSoundDefault"] = new[] { "Використовується вбудований м’який chime.", "Using the built-in soft chime.", "Se usa el sonido suave integrado.", "Usando o chime suave integrado.", "Der integrierte sanfte Klang wird verwendet.", "Le carillon doux intégré est utilisé.", "Używany jest wbudowany delikatny dźwięk.", "Yerleşik yumuşak ses kullanılıyor.", "正在使用内置柔和提示音。", "内蔵の柔らかいチャイムを使用中です。" },
            ["SettingsSoundCustom"] = new[] { "Власний звук: {0}", "Custom sound: {0}", "Sonido personalizado: {0}", "Som personalizado: {0}", "Eigener Ton: {0}", "Son personnalisé : {0}", "Własny dźwięk: {0}", "Özel ses: {0}", "自定义声音：{0}", "カスタム音：{0}" },
            ["NavHome"] = new[] { "Головна", "Home", "Inicio", "Início", "Start", "Accueil", "Strona główna", "Ana sayfa", "主页", "ホーム" },
            ["NavCatalog"] = new[] { "Каталог", "Catalog", "Catálogo", "Catálogo", "Katalog", "Catalogue", "Katalog", "Katalog", "目录", "カタログ" },
            ["NavInstalled"] = new[] { "Встановлені", "Installed", "Instalados", "Instalados", "Installiert", "Installés", "Zainstalowane", "Yüklü", "已安装", "インストール済み" },
            ["NavLogs"] = new[] { "Журнали", "Logs", "Registros", "Logs", "Protokolle", "Journaux", "Logi", "Günlükler", "日志", "ログ" },
            ["NavSettings"] = new[] { "Налаштування", "Settings", "Ajustes", "Configurações", "Einstellungen", "Paramètres", "Ustawienia", "Ayarlar", "设置", "設定" },
            ["SettingsSoundMissing"] = new[] { "Файл звуку не знайдено — використовується стандартний.", "Sound file not found — using the default.", "No se encontró el archivo; se usa el sonido predeterminado.", "Arquivo não encontrado; usando o som padrão.", "Datei nicht gefunden – Standardton wird verwendet.", "Fichier introuvable — son par défaut utilisé.", "Nie znaleziono pliku — używany jest dźwięk domyślny.", "Ses dosyası bulunamadı — varsayılan kullanılıyor.", "未找到声音文件，正在使用默认声音。", "サウンドファイルが見つからないため、デフォルトを使用します。" },
            ["SettingsSystemNotifications"] = new[] { "Увімкнути системні сповіщення", "Enable notifications", "Activar notificaciones", "Ativar notificações", "Benachrichtigungen aktivieren", "Activer les notifications", "Włącz powiadomienia", "Bildirimleri etkinleştir", "启用通知", "通知を有効化" },
            ["SettingsNotificationSound"] = new[] { "Звук сповіщень", "Notification sound", "Sonido de notificaciones", "Som de notificação", "Benachrichtigungston", "Son de notification", "Dźwięk powiadomień", "Bildirim sesi", "通知声音", "通知音" },
            ["SettingsNotifyNewVersion"] = new[] { "Сповіщати про нову версію лаунчера", "Notify about launcher updates", "Avisar sobre nuevas versiones", "Notificar novas versões", "Über neue Launcher-Versionen informieren", "Signaler les nouvelles versions", "Powiadamiaj o nowych wersjach", "Yeni sürüm bildirimi", "通知启动器新版本", "新しいランチャー版を通知" },
            ["SettingsNotifyModInstall"] = new[] { "Сповіщати про завершення встановлення модів", "Notify when mod installation completes", "Avisar al terminar la instalación", "Notificar ao concluir a instalação", "Nach Mod-Installation informieren", "Signaler la fin d’installation", "Powiadamiaj po instalacji moda", "Mod kurulumu tamamlandığında bildir", "模组安装完成时通知", "MOD導入完了を通知" },
            ["SettingsNotifyModErrors"] = new[] { "Сповіщати про помилки модів після виходу з гри", "Notify about mod errors after gameplay", "Avisar de errores de mods al salir", "Notificar erros após sair do jogo", "Nach dem Spiel über Mod-Fehler informieren", "Signaler les erreurs après le jeu", "Powiadamiaj o błędach modów po grze", "Oyun sonrası mod hatalarını bildir", "退出游戏后通知模组错误", "ゲーム終了後にMODエラーを通知" },
            ["SettingsOs"] = new[] { "Операційна система", "Operating system", "Sistema operativo", "Sistema operativo", "Betriebssystem", "Système d’exploitation", "System operacyjny", "İşletim sistemi", "操作系统", "OS" },
            ["SettingsArchitecture"] = new[] { "Архітектура", "Architecture", "Arquitectura", "Arquitetura", "Architektur", "Architecture", "Architektura", "Mimari", "架构", "アーキテクチャ" },
            ["SettingsChannel"] = new[] { "Канал оновлень", "Release channel", "Canal de versión", "Canal de lançamento", "Release-Kanal", "Canal de publication", "Kanał wydań", "Sürüm kanalı", "发布通道", "リリースチャンネル" },
            ["SettingsOpenLogs"] = new[] { "Відкрити папку логів", "Open logs folder", "Abrir carpeta de registros", "Abrir pasta de logs", "Protokollordner öffnen", "Ouvrir le dossier des journaux", "Otwórz folder logów", "Günlük klasörünü aç", "打开日志文件夹", "ログフォルダーを開く" },
            ["SettingsCopyLogs"] = new[] { "Скопіювати діагностику", "Copy diagnostics", "Copiar diagnóstico", "Copiar diagnóstico", "Diagnose kopieren", "Copier le diagnostic", "Kopiuj diagnostykę", "Tanılamayı kopyala", "复制诊断信息", "診断情報をコピー" },
            ["SettingsScanDescription"] = new[] { "Перевіряє DLL, дублікати та підозрілі виконувані файли. Це базова перевірка структури, не антивірус.", "Checks DLLs, duplicates and unexpected executables. This is a structural check, not antivirus.", "Comprueba DLL, duplicados y ejecutables inesperados. No sustituye a un antivirus.", "Verifica DLLs, duplicados e executáveis inesperados. Não substitui um antivírus.", "Prüft DLLs, Duplikate und unerwartete ausführbare Dateien. Kein Virenscanner.", "Vérifie les DLL, doublons et exécutables inattendus. Ce n’est pas un antivirus.", "Sprawdza DLL, duplikaty i nieoczekiwane pliki wykonywalne. To nie antywirus.", "DLL'leri, yinelenen ve beklenmeyen çalıştırılabilirleri denetler. Antivirüs değildir.", "检查 DLL、重复文件和异常可执行文件。这是结构检查，不是杀毒软件。", "DLL、重複、想定外の実行ファイルを検査します。ウイルス対策ソフトではありません。" },
            ["SettingsSearchMods"] = new[] { "Пошук мов за назвою", "Search languages by name", "Buscar idiomas", "Pesquisar idiomas", "Sprachen suchen", "Rechercher des langues", "Szukaj języków", "Dil ara", "搜索语言", "言語を検索" },
            ["SettingsModsNone"] = new[] { "У папці модів не знайдено DLL.", "No DLL mods found in the selected folder.", "No se encontraron DLL en la carpeta de mods.", "Nenhuma DLL encontrada na pasta de mods.", "Keine DLL-Mods im Ordner gefunden.", "Aucune DLL trouvée dans le dossier des mods.", "Nie znaleziono DLL w folderze modów.", "Mod klasöründe DLL bulunamadı.", "所选模组目录中未找到 DLL。", "選択したMODフォルダーにDLLがありません。" },
            ["TrayOpen"] = new[] { "Відкрити HorizonLoader", "Open HorizonLoader", "Abrir HorizonLoader", "Abrir HorizonLoader", "HorizonLoader öffnen", "Ouvrir HorizonLoader", "Otwórz HorizonLoader", "HorizonLoader'ı aç", "打开 HorizonLoader", "HorizonLoaderを開く" },
            ["TrayLaunch"] = new[] { "Запустити гру", "Launch game", "Iniciar juego", "Iniciar jogo", "Spiel starten", "Lancer le jeu", "Uruchom grę", "Oyunu başlat", "启动游戏", "ゲームを起動" },
            ["TrayExit"] = new[] { "Вийти повністю", "Exit completely", "Salir por completo", "Sair completamente", "Vollständig beenden", "Quitter complètement", "Zakończ całkowicie", "Tamamen çık", "完全退出", "完全終了" },
            ["TrayTooltip"] = new[] { "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader", "HorizonLoader" },
            ["CatalogFilterAll"] = new[] { "Усі", "All", "Todos", "Todos", "Alle", "Tous", "Wszystkie", "Tümü", "全部", "すべて" },
            ["CatalogFilterGameplay"] = new[] { "Ігровий процес", "Gameplay", "Jugabilidad", "Jogabilidade", "Gameplay", "Jeu", "Rozgrywka", "Oynanış", "游戏玩法", "ゲームプレイ" },
            ["CatalogFilterVehicles"] = new[] { "Транспорт", "Vehicles", "Vehículos", "Veículos", "Fahrzeuge", "Véhicules", "Pojazdy", "Araçlar", "载具", "乗り物" },
            ["CatalogFilterGraphics"] = new[] { "Графіка", "Graphics", "Gráficos", "Gráficos", "Grafik", "Graphismes", "Grafika", "Grafikler", "图形", "グラフィック" },
            ["CatalogFilterOptimization"] = new[] { "Оптимізація", "Optimization", "Optimización", "Otimização", "Optimierung", "Optimisation", "Optymalizacja", "Optimizasyon", "优化", "最適化" },
            ["CatalogFilterWeapons"] = new[] { "Зброя", "Weapons", "Armas", "Armas", "Waffen", "Armes", "Broń", "Silahlar", "武器", "武器" },
            ["CatalogFilterCoreLoader"] = new[] { "Завантажувач", "Core Loader", "Cargador principal", "Carregador principal", "Core-Loader", "Chargeur principal", "Główny loader", "Çekirdek yükleyici", "核心加载器", "コアローダー" },
            ["CatalogAllVersions"] = new[] { "Усі версії", "All versions", "Todas las versiones", "Todas as versões", "Alle Versionen", "Toutes les versions", "Wszystkie wersje", "Tüm sürümler", "所有版本", "すべてのバージョン" },
            ["CatalogInstalledVersion"] = new[] { "Встановлена версія", "Installed version", "Versión instalada", "Versão instalada", "Installierte Version", "Version installée", "Zainstalowana wersja", "Yüklü sürüm", "已安装版本", "インストール済みバージョン" },
            ["CatalogLegacyVersion"] = new[] { "Застаріла версія 2023", "2023 Legacy", "Versión heredada 2023", "Versão legada 2023", "Legacy-Version 2023", "Version héritée 2023", "Wersja Legacy 2023", "2023 Eski sürüm", "2023 旧版", "2023 レガシー" },
            ["CatalogStatusTitle"] = new[] { "Статус", "Status", "Estado", "Status", "Status", "Statut", "Status", "Durum", "状态", "ステータス" },
            ["CatalogStatusInstalled"] = new[] { "Встановлені", "Installed", "Instalados", "Instalados", "Installiert", "Installés", "Zainstalowane", "Yüklü", "已安装", "インストール済み" },
            ["CatalogStatusNotInstalled"] = new[] { "Не встановлені", "Not installed", "No instalados", "Não instalados", "Nicht installiert", "Non installés", "Niezainstalowane", "Yüklü değil", "未安装", "未インストール" },
            ["CatalogSortTitle"] = new[] { "Сортування", "Sorting", "Ordenar", "Ordenação", "Sortierung", "Tri", "Sortowanie", "Sıralama", "排序", "並べ替え" },
            ["CatalogViewTitle"] = new[] { "Вигляд", "Layout", "Diseño", "Visualização", "Ansicht", "Affichage", "Widok", "Görünüm", "布局", "表示" },
            ["LibraryEnabled"] = new[] { "Увімкнені", "Enabled", "Activados", "Ativados", "Aktiviert", "Activés", "Włączone", "Etkin", "已启用", "有効" },
            ["LibraryDisabled"] = new[] { "Вимкнені", "Disabled", "Desactivados", "Desativados", "Deaktiviert", "Désactivés", "Wyłączone", "Devre dışı", "已禁用", "無効" },
            ["LibraryLegacyVersion"] = new[] { "2023 Legacy", "2023 Legacy", "Legacy 2023", "Legacy 2023", "Legacy 2023", "Legacy 2023", "Legacy 2023", "2023 Eski", "2023 旧版", "2023 レガシー" },
            ["LibraryTestVersion"] = new[] { "2024 Test", "2024 Test", "Prueba 2024", "Teste 2024", "Test 2024", "Test 2024", "Test 2024", "2024 Test", "2024 测试版", "2024 テスト" },
            ["CatalogViewGrid"] = new[] { "Сітка", "Grid", "Cuadrícula", "Grade", "Raster", "Grille", "Siatka", "Izgara", "网格", "グリッド" },
            ["CatalogViewCompactList"] = new[] { "Компактний список", "Compact list", "Lista compacta", "Lista compacta", "Kompaktliste", "Liste compacte", "Kompaktowa lista", "Kompakt liste", "紧凑列表", "コンパクトリスト" },
            ["CatalogSortNameAz"] = new[] { "За назвою А–Я", "Name A–Z", "Nombre A–Z", "Nome A–Z", "Name A–Z", "Nom A–Z", "Nazwa A–Z", "Ada göre A–Z", "名称 A–Z", "名前 A–Z" },
            ["CatalogSortInstalledFirst"] = new[] { "Спочатку встановлені", "Installed first", "Instalados primero", "Instalados primeiro", "Installierte zuerst", "Installés en premier", "Najpierw zainstalowane", "Önce yüklüler", "已安装优先", "インストール済みを先に" },

        };

    public static string Normalize(string? language)
    {
        var normalized = (language ?? string.Empty).Trim().Replace('_', '-').ToLowerInvariant();
        if (normalized is "ua" or "uk")
            return "uk";

        if (Array.IndexOf(SupportedLanguages.ToArray(), normalized) >= 0)
            return normalized;

        return System.Text.RegularExpressions.Regex.IsMatch(
            normalized,
            @"^[a-z]{2,3}(-[a-z0-9]{2,8})*$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant) &&
            normalized.Length <= 35
                ? normalized
                : "uk";
    }

    public static void RegisterCloudTranslations(string language, IReadOnlyDictionary<string, string> translations)
    {
        var code = Normalize(language);
        if (Array.IndexOf(SupportedLanguages.ToArray(), code) >= 0)
            return;

        var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in translations)
        {
            if (!string.IsNullOrWhiteSpace(entry.Key) && entry.Value is not null)
                copy[entry.Key] = entry.Value;
        }

        lock (CloudTranslationsLock)
        {
            CloudTranslations[code] = copy;
            TranslationCache.Clear();
        }
    }

    public static IReadOnlyDictionary<string, string> ExportTranslations(string? language)
    {
        var code = Normalize(language);
        var exported = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var languageIndex = Array.IndexOf(SupportedLanguages.ToArray(), code);

        if (languageIndex >= 0)
        {
            foreach (var entry in Strings)
                exported[entry.Key] = entry.Value[languageIndex];

            foreach (var entry in LiteralTranslations)
                exported["literal:" + entry.Key] = entry.Value[languageIndex];
            foreach (var entry in AdditionalLiteralTranslations)
                exported["literal:" + entry.Key] = entry.Value[languageIndex];

            return exported;
        }

        lock (CloudTranslationsLock)
        {
            if (CloudTranslations.TryGetValue(code, out var cloud))
            {
                foreach (var entry in cloud)
                    exported[entry.Key] = entry.Value;
            }
        }

        foreach (var entry in Strings)
            if (!exported.ContainsKey(entry.Key))
                exported[entry.Key] = entry.Value[1];

        return exported;
    }

    public static bool IsCloudLanguageLoaded(string? language)
    {
        var code = Normalize(language);
        lock (CloudTranslationsLock)
            return CloudTranslations.ContainsKey(code);
    }

    public static string T(string key, string? language = null)
    {
        var lang = Normalize(language ?? CurrentLanguage);
        lock (CloudTranslationsLock)
        {
            var cacheKey = (lang, key);
            if (TranslationCache.TryGetValue(cacheKey, out var cached))
                return cached;

            string translated;
            var languageIndex = Array.IndexOf(SupportedLanguages.ToArray(), lang);
            if (languageIndex >= 0)
            {
                translated = Strings.TryGetValue(key, out var values)
                    ? values[languageIndex]
                    : key;
            }
            else if (CloudTranslations.TryGetValue(lang, out var cloud) &&
                     cloud.TryGetValue(key, out var cloudValue))
            {
                translated = cloudValue;
            }
            else if (Strings.TryGetValue(key, out var englishValues))
            {
                translated = englishValues[1];
            }
            else
            {
                translated = key;
            }

            TranslationCache[cacheKey] = translated;
            return translated;
        }
    }

    private sealed class OriginalText
    {
        public string Value { get; set; }
        public string LastTranslated { get; set; }

        public OriginalText(string value)
        {
            Value = value;
            LastTranslated = value;
        }
    }

    private static readonly ConditionalWeakTable<DependencyObject, OriginalText> OriginalTexts = new();
    private static readonly ConditionalWeakTable<DependencyObject, OriginalText> OriginalHeaders = new();
    private static readonly ConditionalWeakTable<DependencyObject, OriginalText> OriginalToolTips = new();

    public static void ApplyToVisualTree(DependencyObject root, string? language)
    {
        if (root is null)
            return;

        ApplyToVisualTreeCore(root, Normalize(language), new HashSet<DependencyObject>());
    }

    private static void ApplyToVisualTreeCore(
        DependencyObject root,
        string language,
        HashSet<DependencyObject> visited)
    {
        if (!visited.Add(root))
            return;
        ApplyElement(root, language);
        foreach (var child in EnumerateChildren(root))
            ApplyToVisualTreeCore(child, language, visited);
    }

    private static void ApplyElement(DependencyObject element, string language)
    {
        var localizationKey = element is FrameworkElement taggedElement &&
                              taggedElement.Tag is string tag &&
                              tag.StartsWith("loc:", StringComparison.OrdinalIgnoreCase)
            ? tag[4..]
            : null;

        if (element is TextBlock localizedTextBlock &&
            !string.IsNullOrWhiteSpace(localizationKey) &&
            BindingOperations.GetBindingBase(localizedTextBlock, TextBlock.TextProperty) is null)
        {
            localizedTextBlock.Text = T(localizationKey, language);
        }

        if (element is ContentControl localizedContentControl &&
            !string.IsNullOrWhiteSpace(localizationKey) &&
            BindingOperations.GetBindingBase(localizedContentControl, ContentControl.ContentProperty) is null)
        {
            localizedContentControl.Content = T(localizationKey, language);
        }

        if (!string.IsNullOrWhiteSpace(localizationKey) && element is TextBox taggedTextBox)
        {
            var placeholderType = typeof(LocalizationService).Assembly.GetType("HorizonLoader.TextBoxHelper", false);
            var setter = placeholderType?.GetMethod(
                "SetPlaceholder",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (setter is not null)
                setter.Invoke(null, new object[] { taggedTextBox, T(localizationKey, language) });
        }

        if (element is HeaderedContentControl headeredContent &&
            headeredContent.Header is string headerText &&
            BindingOperations.GetBindingBase(headeredContent, HeaderedContentControl.HeaderProperty) is null)
        {
            headeredContent.Header = TranslateAndRemember(
                OriginalHeaders, headeredContent, headerText, language);
        }

        if (element is HeaderedItemsControl headeredItems &&
            headeredItems.Header is string itemsHeader &&
            BindingOperations.GetBindingBase(headeredItems, HeaderedItemsControl.HeaderProperty) is null)
        {
            headeredItems.Header = TranslateAndRemember(
                OriginalHeaders, headeredItems, itemsHeader, language);
        }

        if (element is FrameworkElement tooltipOwner &&
            BindingOperations.GetBindingBase(element, FrameworkElement.ToolTipProperty) is null &&
            tooltipOwner.ToolTip is string tooltipText &&
            !string.IsNullOrWhiteSpace(tooltipText))
        {
            tooltipOwner.ToolTip = TranslateAndRemember(
                OriginalToolTips, element, tooltipText, language);
        }

        if (!string.IsNullOrWhiteSpace(localizationKey))
            return;

        if (element is TextBlock textBlock &&
            BindingOperations.GetBindingBase(textBlock, TextBlock.TextProperty) is null &&
            !string.IsNullOrWhiteSpace(textBlock.Text))
        {
            textBlock.Text = TranslateAndRemember(
                OriginalTexts, textBlock, textBlock.Text, language);
        }

        if (element is ContentControl contentControl &&
            BindingOperations.GetBindingBase(contentControl, ContentControl.ContentProperty) is null &&
            contentControl.Content is string text)
        {
            contentControl.Content = TranslateAndRemember(
                OriginalTexts, contentControl, text, language);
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
                    var translatedPlaceholder = TranslateAndRemember(
                        OriginalTexts, textBox, placeholder, language);
                    setter.Invoke(null, new object[] { textBox, translatedPlaceholder });
                }
            }
        }
    }

    private static string GetOriginal(DependencyObject element, string value) =>
        GetOriginal(OriginalTexts, element, value);

    private static string GetOriginal(
        ConditionalWeakTable<DependencyObject, OriginalText> table,
        DependencyObject element,
        string value)
    {
        if (table.TryGetValue(element, out var existing))
        {
            if (!string.Equals(value, existing.LastTranslated, StringComparison.Ordinal))
                existing.Value = value;
            return existing.Value;
        }

        table.Add(element, new OriginalText(value));
        return value;
    }

    private static string TranslateAndRemember(
        ConditionalWeakTable<DependencyObject, OriginalText> table,
        DependencyObject element,
        string value,
        string language)
    {
        var original = GetOriginal(table, element, value);
        var translated = TranslateLiteral(original, language);
        if (table.TryGetValue(element, out var cached))
            cached.LastTranslated = translated;
        return translated;
    }

    private static bool TryGetLiteralValues(string value, out string[] values)
    {
        if (LiteralTranslations.TryGetValue(value, out values!))
            return true;
        return AdditionalLiteralTranslations.TryGetValue(value, out values!);
    }

    private static string TranslateLiteral(string value, string language)
    {
        var languageIndex = Array.IndexOf(SupportedLanguages.ToArray(), language);

        if (TryGetLiteralValues(value, out var literalValues))
        {
            if (languageIndex >= 0)
                return literalValues[languageIndex];

            var cloudLiteral = T("literal:" + value, language);
            return string.Equals(cloudLiteral, "literal:" + value, StringComparison.Ordinal)
                ? literalValues[1]
                : cloudLiteral;
        }

        foreach (var entry in Strings)
        {
            var values = entry.Value;
            if (string.Equals(values[0], value, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(values[1], value, StringComparison.OrdinalIgnoreCase))
            {
                if (languageIndex >= 0)
                    return values[languageIndex];

                var cloudValue = T(entry.Key, language);
                return string.Equals(cloudValue, entry.Key, StringComparison.Ordinal)
                    ? values[1]
                    : cloudValue;
            }
        }

        foreach (var entry in LiteralTranslations.Concat(AdditionalLiteralTranslations))
        {
            var values = entry.Value;
            if (string.Equals(values[0], value, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(values[1], value, StringComparison.OrdinalIgnoreCase))
            {
                if (languageIndex >= 0)
                    return values[languageIndex];

                var cloudLiteral = T("literal:" + entry.Key, language);
                return string.Equals(cloudLiteral, "literal:" + entry.Key, StringComparison.Ordinal)
                    ? values[1]
                    : cloudLiteral;
            }
        }

        return value;
    }

    private static IEnumerable<DependencyObject> EnumerateChildren(DependencyObject parent)
    {
        if (parent is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
                if (System.Windows.Media.VisualTreeHelper.GetChild(parent, i) is DependencyObject child)
                    yield return child;
        }

        if (parent is ContentControl { Content: DependencyObject content })
            yield return content;
        if (parent is ItemsControl itemsControl)
        {
            foreach (var item in itemsControl.Items)
                if (itemsControl.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject itemContainer)
                    yield return itemContainer;
        }
        if (parent is FrameworkElement fe)
        {
            if (fe.ContextMenu is DependencyObject contextMenu)
                yield return contextMenu;
            if (fe.ToolTip is DependencyObject toolTip)
                yield return toolTip;
        }
        foreach (var logicalChild in LogicalTreeHelper.GetChildren(parent))
            if (logicalChild is DependencyObject dependencyChild)
                yield return dependencyChild;
    }
}
