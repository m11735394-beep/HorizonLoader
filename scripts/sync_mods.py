#!/usr/bin/env python3
"""Daily first-party mirror builder for The Long Drive mods (stdlib only)."""
from __future__ import annotations

import hashlib
import io
import json

# Mirror payloads are authoritative only when referenced by catalog.json; orphan files are pruned after each sync.
import os
import re
import shutil
import subprocess
import time
import zipfile
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import quote, urlencode, unquote, urlparse
from urllib.request import HTTPRedirectHandler, Request, build_opener

ROOT = Path(__file__).resolve().parents[1]
OWNER = "m11735394-beep"
REPO = "HorizonLoader"
BRANCH = "main"
API = "https://api.github.com"
RAW = f"https://raw.githubusercontent.com/{OWNER}/{REPO}/{BRANCH}"
TOKEN = os.environ.get("GITHUB_TOKEN", "").strip()
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) HorizonLoader-ModMirror/1.0"
MAX_BYTES = 25 * 1024 * 1024
MAX_JSON = 20 * 1024 * 1024
MAX_REPOS = 140
MAX_MIRRORS = 400
MAX_ASSETS_PER_REPOSITORY = 20
RETRIES = 2
HTTP_TIMEOUT_SECONDS = 15
FILE_TIMEOUT_SECONDS = 15
GITLAB_REQUEST_INTERVAL_SECONDS = 1.2
GITLAB_RETRY_DELAY_SECONDS = 1.2
EXTENSIONS = {".dll", ".zip"}

_last_gitlab_request_at = 0.0
REGISTRIES = [
    "https://raw.githubusercontent.com/Gsjsjzhznsz/htmlTheLongDrivemodsChinesepatch/main/en-modlist_3.json",
    "https://raw.githubusercontent.com/Jods-Its/ModList-JSON/main/Jods-Its.JSON",
]
SEARCH_QUERIES = [
    '"The Long Drive"',
    '"TheLongDrive"',
    "topic:the-long-drive",
    '"TLD" mod OR plugin OR loader',
]
MIRROR_DIR = ROOT / "mods_mirror"
CATALOG_FILE = ROOT / "catalog.json"
TLD_LOADER_DIR = ROOT / "tools" / "tldmodloader"
TLD_LOADER_UPSTREAM_BRANCH = "WorkshopDatabase8.6"
CURRENT_GAME_VERSION = "V2024.11.26b_test"
LEGACY_M_ULTITOOL_ID = "m-ultitool-2023-legacy"
CURRENT_M_ULTITOOL_ID = "m-ultitool-2024-test"
CURRENT_VERIFIED_2024_IDS = {
    CURRENT_M_ULTITOOL_ID,
}
HIDDEN_SYSTEM_CATALOG_IDS = {"bepinex5"}
HIDDEN_SYSTEM_CATALOG_NAMES = {"bepinex 5 base loader"}
PRESERVED_RUNTIME_MIRROR_FILES = {
    # Curated legacy SpawnerTLD is an intentionally referenced static payload.
    "mods_mirror/bepinex5/BepInEx_win_x64_5.4.23.2.zip",
    "mods_mirror/m-ultitool-2023-legacy/SpawnerTLD.dll",
    "mods_mirror/m-ultitool-v3-0-2/M-ultiTool_v4.0.1.zip",
    "mods_mirror/amt/__AMT.dll",
    "mods_mirror/ai-traffic/RUNDEN_AI.dll",
    # Curated v4.0.1 remains pinned even when upstream removes its release page.
}
CURRENT_POPULAR_MOD_NAMES = {
    "multitool",
    "shattered",
    "attachanything",
    "attacheverything",
    "tldmp",
    "tldrevamp",
}
CURRENT_REPOSITORY_OVERRIDES = {
    "multitool": "OfficiallyM/M-ultiTool",
    "tldmp": "TLD-RevaMP/TLD-RevaMP",
    "tldrevamp": "TLD-RevaMP/TLD-RevaMP",
    "tldrevampcore": "TLD-RevaMP/TLD-RevaMP",
}

CURATED_LEGACY_M_ULTITOOL = {
    "id": LEGACY_M_ULTITOOL_ID,
    "name": "M-ultiTool (2023 Legacy)",
    "version": "SpawnerTLD 2.5.0",
    "author": "M-",
    "description": (
        "Класичний M-/SpawnerTLD для TLDLoader 2023: відкриває меню спавну автомобілів і предметів. "
        "За замовчуванням меню відкривається клавішею F1; прив'язку можна змінити в меню паузи."
    ),
    "category": "LEGACY",
    "imageUrl": "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/WorkshopDatabase8.6/picture/spawneresc.png",
    "downloadUrl": RAW + "/mods_mirror/m-ultitool-2023-legacy/SpawnerTLD.dll",
    "fallbackUrl": "",
    "sourceUrl": "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/tree/WorkshopDatabase8.6/Workshop",
    "fileName": "SpawnerTLD.dll",
    "installPath": "",
    "installMode": "ModsFolder",
    "supportedGameVersion": "2023 Legacy",
    "compatibility": "2023 Legacy",
    "tags": ["2023 Legacy", "Спавнер", "Утиліти"],
    "fileSize": 39424,
    "isVerifiedCompatibility": False,
    "isLiveDiscovery": False,
}

CURATED_CURRENT_M_ULTITOOL = {
    "id": CURRENT_M_ULTITOOL_ID,
    "name": "M-ultiTool (2024 Test)",
    "version": "v4.0.1",
    "author": "M-",
    "description": (
        "Current M-ultiTool v4 test asset retained as an explicit curated release "
        "because the upstream repository no longer exposes the historical release tree used by the mirror."
    ),
    "category": "Cheats",
    "imageUrl": "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/WorkshopDatabase8.6/picture/M-ultiTool.png",
    "downloadUrl": RAW + "/mods_mirror/m-ultitool-v3-0-2/M-ultiTool_v4.0.1.zip",
    "fallbackUrl": "https://github.com/OfficiallyM/M-ultiTool/releases/download/v4.0.1/M-ultiTool_v4.0.1.zip",
    "sourceUrl": "https://github.com/OfficiallyM/M-ultiTool",
    "fileName": "M-ultiTool_v4.0.1.zip",
    "installPath": "",
    "installMode": "GameRoot",
    "supportedGameVersion": CURRENT_GAME_VERSION,
    "fileSize": 597844,
    "isVerifiedCompatibility": True,
    "isLiveDiscovery": False,
}

LEGACY_WORKSHOP_CATALOG_COMMIT = "049202582f70e82fad72cfa44f1123b093c1ca1c"
LEGACY_CURATED_PAYLOAD_DIR = Path("/tmp/tld_workshop_legacy_curated")

# A dated public WorkshopDatabase8.6 snapshot is used for these additions.
# Each file must pass the same PE/ZIP validation as the ordinary mirror queue.
CURATED_LEGACY_MODS = [
    {"fileName":"Kuri_AttachEverything.dll","id":"attach-everything","name":"Attach EVERYTHING","version":"2.11","author":"Kuri","category":"Gameplay","tags":["Кріплення","Будівництво"],"description":"Дозволяє прикріплювати до транспорту й інших об'єктів предмети, які зазвичай не мають точки кріплення. Використовується стандартна дія прикріплення гри (G); якщо предмет не прикріпився, автор радить перезавантажити збереження. На великих конструкціях можливе зниження FPS."},
    {"fileName":"RundenMountAnywhere.dll","id":"rundenmountanywhere","name":"Mount Anywhere (Runden Legacy)","version":"1.3","author":"RUNDEN","category":"Gameplay","tags":["Кріплення","Будівництво"],"description":"Дозволяє монтувати предмети в альтернативні слоти. Утримуйте F, дочекайтеся повного заповнення індикатора та його повного спорожнення, після чого відпустіть F. Це класична версія для TLDLoader 2023."},
    {"fileName":"RUNDEN_ShowPlaceLocation.dll","id":"attach-preview","name":"Attach Preview","version":"1.0","author":"RUNDEN","category":"Gameplay","tags":["Кріплення","Точне розміщення"],"description":"Показує напівпрозорий контур місця, куди стане предмет під час прикріплення. Використовуйте стандартне прикріплення G; утримуйте праву кнопку миші та рухайте мишу ліворуч або праворуч, щоб точніше вибрати позицію."},
    {"fileName":"RundensWheelPositionEditor.dll","id":"rundenswheelpositioneditor","name":"WheelPositionEditor","version":"1.0","author":"RUNDEN","category":"Vehicles","tags":["Підвіска","Точне налаштування"],"description":"Дозволяє змінювати положення коліс і параметри підвіски автомобіля. Натисніть SCROLL LOCK, щоб відкрити редактор; для керування використовуйте клавіші зі стрілками. Мод записує значення у файл збереження."},
    {"fileName":"RundenPhysicsGun.zip","id":"rundenphysicsgun","name":"Runden Physics Gun","version":"1.7dt","author":"RUNDEN","category":"Gameplay","tags":["Фізика","Будівництво"],"description":"Додає фізичну гармату для маніпулювання об'єктами у світі; предмет може з'являтися як знахідка. Окрема клавіша активації в архівному описі не зазначена — використовуйте призначену в грі дію предмета."},
    {"fileName":"RundenToolGun.dll","id":"rundentoolgun","name":"Runden Tool Gun","version":"1.3cdti beta backport","author":"RUNDEN","category":"Gameplay","tags":["Інструменти","Будівництво"],"description":"Інструментальна зброя для операцій з об'єктами. Page Up / Page Down перемикають пункт меню; перше натискання лівої кнопки миші вибирає дію, друге застосовує її до об'єкта; Z скасовує останню дію."},
    {"fileName":"Turbo.zip","id":"runden-turbo","name":"Runden Turbo Mod","version":"1.6ta","author":"RUNDEN","category":"Vehicles","tags":["Двигуни","Тюнінг"],"description":"Додає турбокомпресори як знахідки в будівлях. Турбіну можна встановити на двигун, щоб збільшити потужність. Автор радить механічну коробку: автоматична може не розкручувати двигун до потрібних обертів. Окрема клавіша не потрібна."},
    {"fileName":"Weather.zip","id":"weather","name":"Simple Weather","version":"1","author":"WorkshopTLDMods","category":"Graphics","tags":["Погода"],"description":"Додає декоративні дощ, сніг і туман із невеликою випадковою ймовірністю протягом ігрового дня. Погода змінюється автоматично; окремої клавіші керування немає."},
    {"fileName":"daycycle.dll","id":"eternal-day-time","name":"Eternal Day Time","version":"1.0","author":"WorkshopTLDMods","category":"Gameplay","tags":["Час","День"],"description":"Фіксує денний час і прибирає звичайний перехід до ночі. Окремої клавіші керування немає; якщо зміна не застосувалася, автор радить перезавантажити збереження."},
    {"fileName":"DropCamTweak.dll","id":"dropcamtweak","name":"DropCamTweak","version":"1.0","author":"WorkshopTLDMods","category":"Gameplay","tags":["Камера","Фото"],"description":"Налаштовує поведінку прихованої DropCam: камера спочатку з'являється в точці поточного ігрового огляду, а її поведінка залежить від клавіш, затиснутих перед активацією. Точну комбінацію клавіш архівний запис не документує."},
    {"fileName":"EngineTuner.dll","id":"engine-tuner-legacy","name":"Engine Tuner (2023 Legacy)","version":"Workshop legacy","author":"WorkshopTLDMods","category":"Vehicles","tags":["Двигуни","Тюнінг"],"description":"Класичний плагін Engine Tuner для налаштування параметрів двигуна у збірці TLDLoader. Доступні регулятори залежать від цієї версії DLL; окрему гарячу клавішу архівний запис не документує."},
    {"fileName":"Ikarus 260.zip","id":"ikarus-260-legacy","name":"Ikarus 260 (2023 Legacy)","version":"Workshop legacy","author":"WorkshopTLDMods","category":"Vehicles","tags":["Автобуси","Транспорт"],"description":"Класичний пакет автобуса Ikarus 260 для старої гілки The Long Drive. Це транспортний мод: окрема клавіша запуску не потрібна, автобус з'являється у світі за правилами спавну мода."},
    {"fileName":"2107.zip","id":"2107","name":"LADA VAZ 2107","version":"0.999","author":"WorkshopTLDMods","category":"Vehicles","tags":["Lada","Автомобілі"],"description":"Додає до гри класичний седан LADA VAZ 2107. Автомобіль з'являється як транспортна знахідка; окремої клавіші керування модом немає."},
    {"fileName":"Kuri_Ares_GAZ24Volga.zip","id":"kuri-ares-gaz24volga","name":"GAZ-24 Volga","version":"1.0","author":"Kuri / Ares","category":"Vehicles","tags":["Волга","Автомобілі"],"description":"Додає ГАЗ-24 «Волга»; у цій версії мод повністю замінює ВАЗ-2101. Автор попереджає про недоліки моделі та можливі несумісності з окремими модами трафіку. Окрема клавіша не потрібна."},
    {"fileName":"Jeep.zip","id":"jeep","name":"Soviet Jeep (GAZ-67)","version":"2","author":"WorkshopTLDMods","category":"Vehicles","tags":["Позашляховики","Автомобілі"],"description":"Замінює Dacia на радянський позашляховик ГАЗ-67. Двигуну потрібна суміш із 3% оливи в паливному баку; кришка бака розташована спереду біля лобового скла. Окрема клавіша не потрібна."},
    {"fileName":"VAZ 2104 (Riva Estate).zip","id":"vaz-2104-riva-estate","name":"VAZ 2104 (Riva Estate)","version":"1.08","author":"WorkshopTLDMods","category":"Vehicles","tags":["Lada","Універсали"],"description":"Додає універсал ВАЗ-2104 із великим багажним простором. Автомобіль з'являється як транспортна знахідка; окремої клавіші керування модом немає."},
    {"fileName":"daciabreak.dll","id":"dacia-1300-break","name":"Dacia 1300 Break","version":"1.0","author":"Tumpy_Noodles / RUNDEN","category":"Vehicles","tags":["Dacia","Універсали"],"description":"Додає універсал Dacia 1300 Break зі знімним заднім сидінням, механічною або автоматичною коробкою та правим кермом. Якщо після спавну багажник виглядає неправильно, автор радить зберегтися й завантажити гру знову. Окрема клавіша не потрібна."},
    {"fileName":"KuriAndMilk_Luxury_golf_engines_1124.zip","id":"luxury-golf-engines-legacy","name":"Luxury Golf Engines","version":"1.1.24","author":"Kuri and Milk","category":"Vehicles","tags":["Двигуни","Golf","Тюнінг"],"description":"Пакет класичних модифікованих двигунів для VW Golf. Це контентний мод зі спавном двигунів; окрема клавіша не потрібна. Перед встановленням перевірте сумісність з іншими дизельними модами."},
    {"fileName":"Industrial_Diesel_V8.zip","id":"industrial-diesel-v8","name":"Industrial Diesel V8","version":"1.1","author":"WorkshopTLDMods","category":"Vehicles","tags":["Двигуни","Дизель"],"description":"Додає промисловий дизельний V8 як варіант двигуна. Мод змінює доступний транспортний контент і не має окремої клавіші керування."},
    {"fileName":"Tumpy_Diesel_i6_v0.5.zip","id":"tumpy-diesel-i6-v0-5","name":"Tumpy Diesel I6","version":"0.5","author":"Tumpy","category":"Vehicles","tags":["Двигуни","Дизель"],"description":"Додає рядний шестициліндровий дизель Caterpillar у п'яти варіантах об'єму. Більший двигун має вищу потужність, але споживає більше пального й оливи. Окрема клавіша не потрібна."},
    {"fileName":"V8_V1.2.zip","id":"v8-v1-2","name":"V8 Engine Pack","version":"1.2","author":"WorkshopTLDMods","category":"Vehicles","tags":["Двигуни","V8"],"description":"Додає бензинові V8 різного об'єму від 4,6 до 7,2 л. Більший варіант має більше потужності, але споживає більше пального. Окрема клавіша не потрібна."},
    {"fileName":"__AMT.dll","id":"amt","name":"Advanced Modding Toolkit [AMT]","version":"0.14","author":"Rundens / Advanced Mod Tools","category":"Modding Library / Dependency","tags":["2023 Legacy","Бібліотека","Залежність","AMT"],"description":"Бібліотека-залежність для класичних модів 2023 Legacy, які посилаються на assembly #!AMT. Поширюється як __AMT.dll."},
    {"fileName":"RUNDEN_AI.dll","id":"ai-traffic","name":"RUNDEN AI Traffic","version":"69.1","author":"RUNDEN","category":"Modding Library / Dependency","tags":["2023 Legacy","Бібліотека","Залежність","RUNDEN_AI"],"description":"Бібліотека-залежність RUNDEN_AI для класичних модів із трафіком та AI, зокрема PoliceMod."},
]

CURATED_LEGACY_METADATA = {
    "Weather2.dll": {
        "name": "Advanced Weather (2023 Legacy)",
        "description": "Додає шість типів динамічної погоди та двірники для автомобілів. Двірники вмикаються клавішею T; шанси появи погоди й негативні ефекти налаштовуються в Mod Settings."
    },
    "PerformanceBooster.dll": {
        "name": "Performance Booster (2023 Legacy)",
        "description": "Оптимізація для слабких ПК: дає змогу знижувати якість текстур і тіней, кількість джерел світла, якість відбиттів і диму, а також прибирає частину зайвих візуальних ефектів. Налаштування: M → Performance Booster → Settings."
    },
    "no_buns.dll": {
        "name": "No Bunny's (FPS Increase)",
        "description": "Вимикає появу нових кроликів і зменшує навантаження на гру. Уже наявні у світі кролики не видаляються. Окрема клавіша не потрібна."
    },
    "PaintableRims.dll": {
        "name": "Paintable Rims",
        "description": "Дозволяє фарбувати колісні диски та ковпаки. Використовується стандартна дія фарбування в грі; окрема клавіша мода не документована."
    },
    "Limited_Paint_Palette.dll": {
        "name": "Limited Paint Palette",
        "description": "Замінює необмежену палітру балончиків на набір із 30 підібраних кольорів: дев'ять базових із світлими й темними відтінками, а також білий, сірий і чорний. Окрема клавіша не потрібна."
    },
    "Dirtifier.dll": {
        "description": "Додає 25% шанс появи коричневої пляшки Jizz-On-It: замість очищення вона робить предмети бруднішими та іржавішими. Це не засіб для видалення іржі; окремої клавіші немає.",
        "tags": ["Бруд", "Іржа", "Косметика"]
    },
    "DropCamTweak.dll": {
        "name": "DropCamTweak (2023 Legacy)",
        "description": "Налаштовує штатну DropCam для скриншотів: камера з'являється в точці поточного огляду, а її поведінка залежить від клавіш, затиснутих перед активацією. Штатна DropCam викликається F4; окрема комбінація самого мода в архіві не документована.",
        "tags": ["Камера", "Фото"]
    },
    "AMT_PrintCamera.dll": {
        "name": "[AMT] Fauxlaroid PrintCam — фотоапарат (2023 Legacy)",
        "description": "Додає фотоапарати як знахідки у світі; кожен робить до 10 знімків, які зберігаються в Documents/TheLongDrive/Screenshots. Коли тримаєте камеру: L — спалах, ЛКМ — фото, ПКМ — видошукач. Коли тримаєте знімок: K — редагування підпису, Enter — підтвердити, Esc — скасувати. Формат і постобробку можна налаштувати в меню мода на M. Для старих Workshop-збірок нижче 8.6.3 потрібна Advanced Modding Toolkit."
    },
    "__AMT.dll": {
        "name": "Advanced Modding Toolkit [AMT]",
        "category": "Modding Library / Dependency",
        "description": "Бібліотека-залежність для класичних модів 2023 Legacy, які посилаються на assembly #!AMT. У дзеркалі зберігається як __AMT.dll.",
        "tags": ["2023 Legacy", "Бібліотека", "Залежність", "AMT"]
    },
    "RUNDEN_AI.dll": {
        "name": "RUNDEN AI Traffic",
        "category": "Modding Library / Dependency",
        "description": "Бібліотека-залежність RUNDEN_AI для класичних модів із трафіком та AI, зокрема PoliceMod.",
        "tags": ["2023 Legacy", "Бібліотека", "Залежність", "RUNDEN_AI"]
    },
}

def log(message):
    print(f"[mods-mirror] {message}", flush=True)


class RedirectPolicy(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        new = super().redirect_request(req, fp, code, msg, headers, newurl)
        if new is None:
            return None
        source = (urlparse(req.full_url).hostname or "").lower()
        target = (urlparse(newurl).hostname or "").lower()
        if source != "api.github.com" or target != "api.github.com":
            new.remove_header("Authorization")
        new.add_header("User-Agent", UA)
        if not new.has_header("Accept"):
            new.add_header("Accept", req.get_header("Accept") or "application/octet-stream,*/*")
        return new


OPENER = build_opener(RedirectPolicy())


def wait_before_retry(headers, attempt):
    # Ignore long Retry-After values: the mirror job retries briefly, then moves on.
    return GITLAB_RETRY_DELAY_SECONDS if attempt == 0 else 2.0


def _is_gitlab_host(host):
    host = (host or "").lower()
    return host == "gitlab.com" or host.endswith(".gitlab.com")


def _wait_for_gitlab_slot():
    global _last_gitlab_request_at
    elapsed = time.monotonic() - _last_gitlab_request_at
    remaining = GITLAB_REQUEST_INTERVAL_SECONDS - elapsed
    if remaining > 0:
        time.sleep(remaining)
    _last_gitlab_request_at = time.monotonic()


def open_url(url, accept="application/octet-stream,*/*", timeout=HTTP_TIMEOUT_SECONDS, deadline=None):
    parsed = urlparse(url)
    encoded_path = quote(parsed.path, safe="/%:@!*-._~")
    if encoded_path != parsed.path:
        url = parsed._replace(path=encoded_path).geturl()
        parsed = urlparse(url)

    if parsed.scheme not in ("https", "http"):
        raise ValueError(f"Unsupported URL scheme: {url}")

    host = (parsed.hostname or "").lower()
    is_gitlab = _is_gitlab_host(host)
    headers = {"User-Agent": UA, "Accept": accept}
    if TOKEN and host == "api.github.com":
        headers["Authorization"] = f"Bearer {TOKEN}"
        headers["X-GitHub-Api-Version"] = "2022-11-28"
    req = Request(url, headers=headers, method="GET")

    for attempt in range(RETRIES):
        if is_gitlab:
            _wait_for_gitlab_slot()

        request_timeout = timeout
        if deadline is not None:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                log(f"Request exceeded {FILE_TIMEOUT_SECONDS}s file deadline: {url}")
                return None
            request_timeout = min(timeout, remaining)

        try:
            return OPENER.open(req, timeout=request_timeout)
        except HTTPError as error:
            status = error.code
            retry_delay = wait_before_retry(error.headers, attempt) if status in (403, 429) else 0
            error.close()
            if status == 404:
                log(f"HTTP 404; source file is not present: {url}")
                return None

            if status in (403, 429):
                if attempt + 1 < RETRIES:
                    log(f"HTTP {status}; retry in {retry_delay:.1f}s (attempt {attempt + 1}/{RETRIES}): {url}")
                    if deadline is not None and deadline - time.monotonic() <= retry_delay:
                        return None
                    time.sleep(retry_delay)
                    continue

                if is_gitlab:
                    log(f"GitLab HTTP {status}; skipped this URL and continued the catalog queue: {url}")
                    return None
                raise

            raise
        except (URLError, TimeoutError, OSError):
            if attempt + 1 >= RETRIES:
                raise
            if deadline is not None and deadline - time.monotonic() <= 1:
                return None
            time.sleep(1)

    return None

def get_json(url):
    response = open_url(
        url,
        "application/vnd.github+json, application/json;q=0.9, */*;q=0.8",
        timeout=HTTP_TIMEOUT_SECONDS,
    )
    if response is None:
        return None
    with response:
        raw = response.read(MAX_JSON + 1)
    if len(raw) > MAX_JSON:
        raise ValueError(f"JSON response too large: {url}")
    return json.loads(raw.decode("utf-8-sig"))


def get_file(url):
    if not url:
        return None
    deadline = time.monotonic() + FILE_TIMEOUT_SECONDS
    response = open_url(
        url,
        "application/octet-stream,*/*",
        timeout=FILE_TIMEOUT_SECONDS,
        deadline=deadline,
    )
    if response is None:
        return None
    with response:
        length = response.headers.get("Content-Length")
        if length:
            try:
                if int(length) > MAX_BYTES:
                    log(f"Skip >25 MiB: {url}")
                    return None
            except ValueError:
                pass
        blocks, total = [], 0
        while True:
            if time.monotonic() >= deadline:
                log(f"File stream exceeded {FILE_TIMEOUT_SECONDS}s deadline: {url}")
                return None
            block = response.read(65536)
            if not block:
                break
            total += len(block)
            if total > MAX_BYTES:
                log(f"Skip streamed file >25 MiB: {url}")
                return None
            blocks.append(block)
    data = b"".join(blocks)
    return data or None


def first(record, *keys):
    lowered = {str(k).lower(): v for k, v in record.items()}
    for key in keys:
        value = lowered.get(key.lower())
        if isinstance(value, (str, int, float)) and str(value).strip():
            return str(value).strip()
    return ""


def safe_name(value):
    value = unquote(value or "").replace("\\", "/").split("/")[-1]
    value = re.sub(r"[^A-Za-z0-9._ -]+", "_", value).strip(" .")
    return value[:180] if Path(value).suffix.lower() in EXTENSIONS else ""


def slug(value):
    value = re.sub(r"[^a-z0-9]+", "-", (value or "").lower()).strip("-")
    return (value or "mod")[:72]


def repo_from_url(url):
    if not url:
        return ""
    parsed = urlparse(url)
    host = (parsed.hostname or "").lower()
    parts = [unquote(p) for p in parsed.path.strip("/").split("/") if p]
    if host == "api.github.com":
        return f"{parts[1]}/{parts[2]}" if len(parts) >= 3 and parts[0] == "repos" else ""
    if host in ("github.com", "www.github.com", "raw.githubusercontent.com") and len(parts) >= 2:
        return f"{parts[0]}/{parts[1]}"
    return ""


def is_own_mirror_url(url):
    return bool(url) and url.lower().startswith((RAW + "/mods_mirror/").lower())


def is_valid_mod_payload(filename, data):
    if not data:
        return False

    extension = Path(filename).suffix.lower()
    if extension == ".dll":
        if len(data) < 64 or data[:2] != b"MZ":
            return False
        pe_offset = int.from_bytes(data[0x3C:0x40], "little")
        return 0x40 <= pe_offset <= len(data) - 4 and data[pe_offset:pe_offset + 4] == b"PE\0\0"

    if extension == ".zip":
        try:
            return zipfile.is_zipfile(io.BytesIO(data))
        except (OSError, ValueError, zipfile.BadZipFile):
            return False

    return False


def category_for(name, description):
    text = f"{name} {description}".lower()
    if any(x in text for x in ("bepinex", "loader", "framework", "core")):
        return "Core Loader"
    if any(x in text for x in ("car", "bus", "truck", "vehicle")):
        return "Vehicles"
    if any(x in text for x in ("texture", "graphic", "shader", "terrain", "visual")):
        return "Graphics"
    if any(x in text for x in ("fps", "performance", "optimization", "optimisation")):
        return "Optimization"
    return "Gameplay"


def candidate_from(record, legacy=False):
    source_hint = " ".join([
        first(record, "repositoryUrl", "RepositoryUrl", "repository_url", "repoUrl", "repo_url", "repository"),
        first(record, "pageUrl", "PageUrl", "page_url", "modURL", "modUrl", "sourceUrl", "source"),
        first(record, "downloadUrl", "downloadURL", "download_url", "download", "url", "link", "Link", "href", "fileUrl"),
    ])
    is_workshop_source = "workshoptldmods" in source_hint.lower()
    legacy = legacy or is_workshop_source

    name = first(record, "name", "title", "displayName", "modName", "mod_name", "file")
    raw_download = first(record, "downloadUrl", "downloadURL", "download_url", "download", "url", "link", "Link", "href", "fileUrl")
    raw_fallback = first(record, "fallbackUrl", "FallbackUrl", "fallback_url")

    # Never treat our own generated mirror as an upstream source. If an old
    # catalog entry points at a wrong mirror filename, rebuild the filename
    # from the external fallback/repository source instead of perpetuating it.
    download = "" if is_own_mirror_url(raw_download) else raw_download
    fallback = (
        raw_fallback if raw_fallback and not is_own_mirror_url(raw_fallback)
        else (raw_download if raw_download and not is_own_mirror_url(raw_download) else download)
    )
    page = first(record, "pageUrl", "PageUrl", "page_url", "modURL", "modUrl", "sourceUrl", "source")
    repo_url = first(record, "repositoryUrl", "RepositoryUrl", "repository_url", "repoUrl", "repo_url", "repository")
    source = repo_url or page
    repository = repo_from_url(repo_url) or repo_from_url(fallback) or repo_from_url(page) or repo_from_url(source)
    if not repository and download and not is_own_mirror_url(download):
        repository = repo_from_url(download)
    if repository.lower() == f"{OWNER}/{REPO}".lower():
        repository = ""
    if not name and fallback:
        name = Path(urlparse(fallback).path).stem
    if not name and repository:
        name = repository.split("/")[-1]
    if not name:
        return None
    upstream_filename = ""
    if fallback and not is_own_mirror_url(fallback):
        upstream_filename = safe_name(Path(urlparse(fallback).path).name)
    filename = upstream_filename or first(record, "fileName", "FileName", "filename") or safe_name(Path(urlparse(fallback).path).name)
    supported = "2023 Legacy" if legacy else (
        first(record, "supportedGameVersion", "SupportedGameVersion") or "Unverified"
    )
    size = first(record, "fileSize", "FileSize")
    return {
        "id": first(record, "id", "Id"),
        "name": name,
        "version": first(record, "version", "Version") or "latest",
        "author": first(record, "author", "Author", "creator", "owner"),
        "description": first(record, "description", "Description", "desc", "text"),
        "category": first(record, "category", "Category"),
        "imageUrl": first(record, "imageUrl", "PictureLink", "image", "thumbnail", "icon", "avatar_url"),
        "download": download,
        "fallback": fallback,
        "source": source,
        "fileName": filename,
        "supportedGameVersion": supported,
        "compatibility": first(record, "compatibility", "Compatibility") or supported,
        "tags": record.get("tags", record.get("Tags", [])),
        "installMode": first(record, "installMode", "InstallMode"),
        "installPath": first(record, "installPath", "InstallPath"),
        "fileSize": int(size) if size.isdigit() else 0,
        "verified": bool(record.get("isVerifiedCompatibility", record.get("IsVerifiedCompatibility", False))),
        "repository": repository,
        "legacy": legacy,
        "repoSearch": False,
        "defaultBranch": "",
    }


def walk_registry(value):
    if isinstance(value, list):
        for entry in value:
            if isinstance(entry, dict):
                yield entry
    elif isinstance(value, dict):
        mods = value.get("Mods") or value.get("mods")
        if isinstance(mods, list):
            yield from (x for x in mods if isinstance(x, dict))
        else:
            for child in value.values():
                if isinstance(child, (list, dict)):
                    yield from walk_registry(child)


LEGACY_WORKSHOP_GIT_URL = "https://gitlab.com/KolbenLP/WorkshopTLDMods.git"
LEGACY_WORKSHOP_BRANCH = "WorkshopDatabase8.6"
LEGACY_WORKSHOP_DIR = Path("/tmp/tld_workshop")


def clone_legacy_workshop():
    """Clone the legacy workshop once so individual mod downloads never hit GitLab rate limits."""
    shutil.rmtree(LEGACY_WORKSHOP_DIR, ignore_errors=True)

    branch_command = [
        "git", "clone", "--depth", "1", "--branch", LEGACY_WORKSHOP_BRANCH,
        LEGACY_WORKSHOP_GIT_URL, str(LEGACY_WORKSHOP_DIR),
    ]
    try:
        result = subprocess.run(
            branch_command, cwd=ROOT, capture_output=True, text=True,
            timeout=300, check=False,
        )
    except (OSError, subprocess.TimeoutExpired) as error:
        log(f"Workshop branch clone failed: {error}")
        result = None

    if result is not None and result.returncode == 0:
        log(f"Cloned legacy Workshop branch {LEGACY_WORKSHOP_BRANCH} into {LEGACY_WORKSHOP_DIR}.")
        return LEGACY_WORKSHOP_DIR

    branch_error = (result.stderr or result.stdout).strip()[-1200:] if result else "git clone could not start"
    log(f"Branch {LEGACY_WORKSHOP_BRANCH} unavailable; trying repository default branch. {branch_error}")
    shutil.rmtree(LEGACY_WORKSHOP_DIR, ignore_errors=True)

    default_command = [
        "git", "clone", "--depth", "1",
        LEGACY_WORKSHOP_GIT_URL, str(LEGACY_WORKSHOP_DIR),
    ]
    try:
        result = subprocess.run(
            default_command, cwd=ROOT, capture_output=True, text=True,
            timeout=300, check=False,
        )
    except (OSError, subprocess.TimeoutExpired) as error:
        log(f"Default-branch Workshop clone failed: {error}")
        return None

    if result.returncode != 0:
        error_text = (result.stderr or result.stdout).strip()[-1600:]
        log(f"Unable to clone legacy Workshop repository: {error_text}")
        shutil.rmtree(LEGACY_WORKSHOP_DIR, ignore_errors=True)
        return None

    log(f"Cloned legacy Workshop default branch into {LEGACY_WORKSHOP_DIR}.")
    return LEGACY_WORKSHOP_DIR


def load_legacy_workshop_registry(workshop_root):
    if not workshop_root or not workshop_root.is_dir():
        return []

    registry_files = sorted(
        workshop_root.rglob("modlist_3.json"),
        key=lambda path: (len(path.parts), str(path).lower()),
    )
    for registry_path in registry_files:
        try:
            if registry_path.stat().st_size > MAX_JSON:
                log(f"Skipped oversized local Workshop registry: {registry_path}")
                continue
            document = json.loads(registry_path.read_text(encoding="utf-8-sig"))
            candidates = [
                candidate_from(record, legacy=True)
                for record in walk_registry(document)
            ]
            candidates = [candidate for candidate in candidates if candidate]
            log(f"Loaded {len(candidates)} entries from local registry: {registry_path.relative_to(workshop_root)}")
            if candidates:
                return candidates
        except Exception as error:
            log(f"Could not parse local Workshop registry {registry_path}: {error}")

    log("No usable modlist_3.json found in the cloned Workshop repository.")
    return []


def _is_ignored_workshop_binary(path):
    normalized = "/" + str(path).replace("\\", "/").lower().strip("/") + "/"
    ignored_segments = (
        "/workshop sourcecode/",
        "/bin/",
        "/obj/",
        "/packages/",
        "/.git/",
        "/tests/",
        "/test/",
        "/examples/",
        "/example/",
    )
    return any(segment in normalized for segment in ignored_segments)


def attach_local_workshop_files(candidates, workshop_root):
    """Match registry download filenames to already-cloned local DLL/ZIP files."""
    if not workshop_root or not workshop_root.is_dir():
        return 0

    index = {}
    scanned = 0
    for path in workshop_root.rglob("*"):
        if not path.is_file() or path.suffix.lower() not in EXTENSIONS:
            continue
        if _is_ignored_workshop_binary(path.relative_to(workshop_root)):
            continue
        try:
            size = path.stat().st_size
        except OSError:
            continue
        if size <= 0 or size > MAX_BYTES:
            continue
        key = safe_name(path.name).lower()
        if not key:
            continue
        index.setdefault(key, []).append(path)
        scanned += 1

    for paths in index.values():
        paths.sort(key=lambda path: (
            1 if "workshop/" in str(path.relative_to(workshop_root)).lower().replace("\\", "/") else 0,
            len(path.parts),
            str(path).lower(),
        ))

    matched = 0
    for candidate in candidates:
        candidate["_localWorkshopChecked"] = True
        expected_names = []
        for value in (candidate.get("fileName"), candidate.get("download"), candidate.get("fallback")):
            if not value:
                continue
            if "://" in value:
                value = Path(unquote(urlparse(value).path)).name
            name = safe_name(value)
            if name and name.lower() not in expected_names:
                expected_names.append(name.lower())

        local_path = next(
            (index[name][0] for name in expected_names if name in index),
            None,
        )
        if local_path:
            candidate["_localWorkshopPath"] = str(local_path)
            matched += 1

    log(f"Scanned {scanned} local Workshop DLL/ZIP files; matched {matched}/{len(candidates)} catalog candidates.")
    return matched


def _valid_pe_dll_bytes(data):
    if not data or len(data) < 64 or data[:2] != b"MZ":
        return False
    pe_offset = int.from_bytes(data[0x3C:0x40], "little")
    return 0x40 <= pe_offset <= len(data) - 24 and data[pe_offset:pe_offset + 4] == b"PE\0\0"


def _pe_machine(data):
    if not _valid_pe_dll_bytes(data):
        return None
    pe_offset = int.from_bytes(data[0x3C:0x40], "little")
    return int.from_bytes(data[pe_offset + 4:pe_offset + 6], "little")


def _write_verified_loader_asset(filename, data):
    if not _valid_pe_dll_bytes(data):
        raise ValueError(f"Official loader asset is not a valid PE DLL: {filename}")
    destination = TLD_LOADER_DIR / filename
    destination.parent.mkdir(parents=True, exist_ok=True)
    if not destination.exists() or destination.read_bytes() != data:
        temporary = destination.with_suffix(destination.suffix + ".tmp")
        temporary.write_bytes(data)
        temporary.replace(destination)
    digest = hashlib.sha256(data).hexdigest()
    log(f"Prepared official TLDModLoader asset: {destination.relative_to(ROOT)} ({len(data)} bytes, SHA256 {digest})")
    return digest


def _extract_loader_archive(archive_path, extract_root, archive_label):
    """Safely extract a small upstream loader package and return provenance records."""
    extracted = []
    extract_root.mkdir(parents=True, exist_ok=True)
    root_resolved = extract_root.resolve()

    with zipfile.ZipFile(archive_path, "r") as archive:
        for entry in archive.infolist():
            normalized = entry.filename.replace("\\", "/").strip("/")
            if not normalized or entry.is_dir():
                continue

            relative = Path(normalized)
            if relative.is_absolute() or any(part in ("", ".", "..") for part in relative.parts):
                log(f"Skipped unsafe path in {archive_label}: {entry.filename}")
                continue
            if entry.file_size <= 0 or entry.file_size > 100 * 1024 * 1024:
                log(f"Skipped empty/oversized upstream payload in {archive_label}: {entry.filename}")
                continue

            destination = extract_root.joinpath(*relative.parts)
            try:
                destination.resolve().relative_to(root_resolved)
            except ValueError:
                log(f"Skipped path escaping loader mirror in {archive_label}: {entry.filename}")
                continue

            data = archive.read(entry)
            if not data or len(data) > 100 * 1024 * 1024:
                log(f"Skipped invalid-sized upstream payload in {archive_label}: {entry.filename}")
                continue

            destination.parent.mkdir(parents=True, exist_ok=True)
            if not destination.exists() or destination.read_bytes() != data:
                temporary = destination.with_suffix(destination.suffix + ".tmp")
                temporary.write_bytes(data)
                temporary.replace(destination)

            extracted.append({
                "path": destination.relative_to(ROOT).as_posix(),
                "source": f"{archive_label}!/{entry.filename}",
                "size": len(data),
                "sha256": hashlib.sha256(data).hexdigest(),
            })

    return extracted


def sync_official_tld_loader_assets(workshop_root):
    """Vendor KolbenLP's real managed loader and resource payloads; no version.dll is expected."""
    if not workshop_root or not workshop_root.is_dir():
        raise RuntimeError("The official KolbenLP Workshop clone is unavailable; cannot vendor TLDModLoader.")

    # Start with a clean mirror to prevent obsolete or guessed bootstrap files
    # from being carried into the package.
    shutil.rmtree(TLD_LOADER_DIR, ignore_errors=True)
    TLD_LOADER_DIR.mkdir(parents=True, exist_ok=True)

    tld_candidates = [
        workshop_root / "Workshop" / "TLDLoader.dll",
        workshop_root / "Workshop" / "TLDLoaderNew.dll",
    ]
    tld_source = next((path for path in tld_candidates if path.is_file()), None)
    if tld_source is None:
        tld_source = next((path for path in workshop_root.rglob("TLDLoader.dll") if path.is_file()), None)
    if tld_source is None:
        raise RuntimeError("Official KolbenLP branch does not contain TLDLoader.dll.")

    tld_data = tld_source.read_bytes()
    if not _valid_pe_dll_bytes(tld_data):
        raise RuntimeError(f"Official managed loader is not a valid PE DLL: {tld_source}")

    tld_sha256 = _write_verified_loader_asset("TLDLoader.dll", tld_data)
    upstream_files = [{
        "path": "tools/tldmodloader/TLDLoader.dll",
        "source": tld_source.relative_to(workshop_root).as_posix(),
        "size": len(tld_data),
        "sha256": tld_sha256,
    }]

    workshop_folder = workshop_root / "Workshop"
    patcher_candidates = [
        workshop_folder / "TLDPatcherNew.zip",
        workshop_folder / "TLDPatcher.zip",
    ]
    patcher_archive = next((path for path in patcher_candidates if path.is_file()), None)
    if patcher_archive is not None:
        try:
            patcher_files = _extract_loader_archive(
                patcher_archive, TLD_LOADER_DIR, patcher_archive.name)
            upstream_files.extend(patcher_files)
            log(f"Extracted {len(patcher_files)} official TLD loader resource files from {patcher_archive.name}.")
        except (OSError, zipfile.BadZipFile) as error:
            log(f"Could not unpack optional TLD patcher resources ({patcher_archive.name}): {error}")
    else:
        log("Official Workshop branch has no TLDPatcherNew.zip/TLDPatcher.zip; TLDLoader.dll will still be mirrored.")

    # ModLoader.zip includes the upstream Workshop helper. Keep it in a
    # separate ModLoader subtree; only managed loader resources are deployed
    # into the game's Managed directory by HorizonLoader.
    modloader_archive = workshop_folder / "ModLoader.zip"
    if modloader_archive.is_file():
        try:
            modloader_files = _extract_loader_archive(
                modloader_archive, TLD_LOADER_DIR, modloader_archive.name)
            upstream_files.extend(modloader_files)
            log(f"Extracted {len(modloader_files)} official files from ModLoader.zip.")
        except (OSError, zipfile.BadZipFile) as error:
            log(f"Could not unpack optional ModLoader.zip payload: {error}")
    else:
        log("Official Workshop branch has no ModLoader.zip; skipping its optional helper payload.")

    upstream_commit = subprocess.run(
        ["git", "-C", str(workshop_root), "rev-parse", "HEAD"],
        capture_output=True, text=True, check=True,
    ).stdout.strip()

    upstream_license = workshop_root / "LICENSE"
    license_name = None
    if upstream_license.is_file():
        (TLD_LOADER_DIR / "LICENSE.upstream.txt").write_bytes(upstream_license.read_bytes())
        license_name = "LICENSE.upstream.txt"

    version_file = workshop_folder / "VERSION"
    upstream_version = version_file.read_text(encoding="utf-8-sig", errors="replace").strip() if version_file.is_file() else ""

    core_bundle = TLD_LOADER_DIR / "TLDLoader_Core" / "core.unity3d"
    if not core_bundle.is_file():
        log("Warning: TLDLoader_Core/core.unity3d was not present in the upstream patcher archive.")
    settings_bundle = TLD_LOADER_DIR / "TLDLoader_Settings" / "settingsui.unity3d"
    if not settings_bundle.is_file():
        log("Warning: TLDLoader_Settings/settingsui.unity3d was not present in the upstream patcher archive.")

    provenance = {
        "upstream": "https://gitlab.com/KolbenLP/WorkshopTLDMods",
        "upstream_branch": TLD_LOADER_UPSTREAM_BRANCH,
        "upstream_commit": upstream_commit,
        "upstream_version": upstream_version,
        "license_file": license_name,
        "runtime_model": "Managed TLDLoader.dll + Unity resource directories; this upstream branch does not publish version.dll.",
        "files": upstream_files,
    }
    (TLD_LOADER_DIR / "upstream.json").write_text(
        json.dumps(provenance, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )
    (TLD_LOADER_DIR / "README.md").write_text(
        "# Official TLDModLoader files\n\n"
        "Mirrored from KolbenLP's public WorkshopDatabase8.6 branch. "
        "See upstream.json for the exact source commit, paths and SHA-256 hashes.\n\n"
        "- TLDLoader.dll is the classic managed loader assembly.\n"
        "- TLDLoader_Core/ and TLDLoader_Settings/ contain Unity resource bundles extracted from the official patcher archive.\n"
        "- ModLoader/ contains the separately unpacked upstream Workshop helper package; it is not copied into the game installation.\n\n"
        "This upstream release does not publish version.dll. HorizonLoader installs the managed loader and resources under TheLongDrive_Data/Managed.\n\n"
        "Upstream: https://gitlab.com/KolbenLP/WorkshopTLDMods\n",
        encoding="utf-8",
    )

    log(
        "Verified and staged official TLDModLoader payload: "
        f"TLDLoader.dll ({len(tld_data)} bytes, SHA256 {tld_sha256}); "
        f"{len(upstream_files) - 1} unpacked upstream files; "
        f"upstream commit {upstream_commit}; VERSION={upstream_version or 'not published'}."
    )


def merge_candidates(primary, additional):
    seen = set()
    merged = []

    def add(candidate):
        if not candidate:
            return
        key = (candidate.get("fallback") or candidate.get("download") or "").strip().lower()
        if not key:
            key = (candidate.get("repository") or "").lower() + "|" + slug(candidate.get("name", ""))
        if key in seen:
            return
        seen.add(key)
        merged.append(candidate)

    for candidate in primary:
        add(candidate)
    for candidate in additional:
        add(candidate)
    return merged


def load_candidates():
    candidates, seen = [], set()

    def add(candidate):
        if not candidate:
            return
        key = (candidate.get("fallback") or "").lower()
        if not key:
            key = (candidate.get("repository") or "") .lower() + "|" + slug(candidate.get("name", ""))
        if key not in seen:
            seen.add(key)
            candidates.append(candidate)

    if CATALOG_FILE.exists():
        try:
            entries = json.loads(CATALOG_FILE.read_text(encoding="utf-8-sig"))
            for entry in entries if isinstance(entries, list) else []:
                if isinstance(entry, dict):
                    add(candidate_from(entry))
        except Exception as error:
            log(f"Current catalog could not be read: {error}")

    for url in REGISTRIES:
        try:
            document = get_json(url)
            if document is None:
                continue
            legacy = "KolbenLP/WorkshopTLDMods" in url
            for entry in walk_registry(document):
                add(candidate_from(entry, legacy))
            log(f"Imported registry: {url}")
        except Exception as error:
            log(f"Registry fetch failed: {url}: {error}")
    return candidates


def discover_repositories(candidates):
    known = {c["repository"].lower() for c in candidates if c.get("repository")}
    found = []
    for query in SEARCH_QUERIES:
        endpoint = f"{API}/search/repositories?" + urlencode({
            "q": query, "sort": "updated", "order": "desc", "per_page": 100, "page": 1
        })
        try:
            response = get_json(endpoint) or {}
        except Exception as error:
            log(f"Search failed ({query}): {error}")
            continue
        for repo in response.get("items", []):
            full = repo.get("full_name", "")
            if not full or full.lower() in known:
                continue
            haystack = " ".join([
                repo.get("name", ""),
                repo.get("description") or "",
                " ".join(repo.get("topics") or []),
            ]).lower()
            if not any(x in haystack for x in ("the long drive", "thelongdrive", "tld", "mod", "plugin", "loader")):
                continue
            known.add(full.lower())
            candidate = candidate_from({
                "id": "",
                "name": repo.get("name") or full.split("/")[-1],
                "author": (repo.get("owner") or {}).get("login", ""),
                "description": repo.get("description") or "",
                "imageUrl": (repo.get("owner") or {}).get("avatar_url", ""),
                "sourceUrl": "https://github.com/" + full,
            })
            candidate["repository"] = full
            candidate["repoSearch"] = True
            candidate["defaultBranch"] = repo.get("default_branch") or "main"
            found.append(candidate)
    candidates.extend(found[:max(0, MAX_REPOS - len(candidates))])
    log(f"Added {min(len(found), max(0, MAX_REPOS - len(candidates) + len(found[:max(0, MAX_REPOS - len(candidates))])))} search repositories")


def releases_for(repository):
    endpoint = f"{API}/repos/{quote(repository, safe='/')}/releases?per_page=100&page=1"
    data = get_json(endpoint)
    return data if isinstance(data, list) else []


def normalized_mod_name(name):
    return re.sub(r"[^a-z0-9]+", "", (name or "").lower())


def contains_current_build_marker(text):
    normalized = (text or "").lower()
    return (
        CURRENT_GAME_VERSION.lower() in normalized
        or "2024.11.26b" in normalized
        or "2024 beta" in normalized
        or "2024 test" in normalized
    )


def contains_legacy_release_marker(text):
    normalized = (text or "").lower()
    return "2023" in normalized or "legacy" in normalized


def select_current_release(releases):
    stable = [
        release for release in releases
        if isinstance(release, dict)
        and not release.get("draft")
        and not release.get("prerelease")
    ]
    if not stable:
        return None

    explicitly_current = [
        release for release in stable
        if contains_current_build_marker(
            " ".join([
                release.get("tag_name", ""),
                release.get("name", ""),
                release.get("body", ""),
            ])
        )
    ]
    candidates = explicitly_current or [
        release for release in stable
        if not contains_legacy_release_marker(
            " ".join([
                release.get("tag_name", ""),
                release.get("name", ""),
                release.get("body", ""),
            ])
        )
    ]
    if not candidates:
        return None

    return max(
        candidates,
        key=lambda release: (
            release.get("published_at") or release.get("created_at") or "",
            release.get("tag_name") or "",
        ),
    )


def find_current_github_repository(name):
    normalized = normalized_mod_name(name)
    if not normalized:
        return ""

    override = CURRENT_REPOSITORY_OVERRIDES.get(normalized)
    if override:
        return override

    if normalized not in CURRENT_POPULAR_MOD_NAMES:
        return ""

    query = urlencode({
        "q": f'"{name}" "The Long Drive"',
        "per_page": "10",
        "page": "1",
    })
    data = get_json(f"{API}/search/repositories?{query}")
    if not isinstance(data, dict):
        return ""

    ranked = []
    for repo in data.get("items", []) or []:
        if repo.get("archived"):
            continue
        full_name = repo.get("full_name", "")
        repo_name = repo.get("name", "")
        if not full_name or not repo_name:
            continue

        repo_norm = normalized_mod_name(repo_name)
        exact_name = repo_norm == normalized
        related_name = normalized in repo_norm or repo_norm in normalized
        evidence = " ".join([
            repo_name,
            repo.get("description", "") or "",
            " ".join(repo.get("topics", []) or []),
        ])
        if not exact_name and not related_name:
            continue

        ranked.append((
            1 if exact_name else 0,
            1 if "the long drive" in evidence.lower() or "thelongdrive" in evidence.lower() else 0,
            int(repo.get("stargazers_count", 0) or 0),
            full_name,
        ))

    if not ranked:
        return ""

    ranked.sort(reverse=True)
    return ranked[0][3]


def promote_current_github_candidate(candidate):
    name = normalized_mod_name(candidate.get("name", ""))
    if name not in CURRENT_POPULAR_MOD_NAMES:
        return False

    override_repository = CURRENT_REPOSITORY_OVERRIDES.get(name)
    repository = override_repository or candidate.get("repository") or ""

    if override_repository:
        # A curated official source must win over the legacy Workshop URL.
        repository = override_repository
    elif not repository or candidate.get("legacy") or _is_gitlab_host(
        urlparse(candidate.get("source", "")).hostname or ""
    ):
        repository = find_current_github_repository(candidate.get("name", ""))

    if not repository:
        return False

    candidate["repository"] = repository
    candidate["source"] = f"https://github.com/{repository}"
    candidate["download"] = ""
    candidate["fallback"] = ""
    candidate["fileName"] = ""
    candidate["legacy"] = False
    candidate["supportedGameVersion"] = CURRENT_GAME_VERSION
    candidate["verified"] = True
    candidate["repoSearch"] = False
    candidate["_preferCurrentRelease"] = True
    candidate.pop("_localWorkshopPath", None)
    candidate.pop("_localWorkshopChecked", None)

    # M-ultiTool is a classic TLDLoader.Mod package even on the 2024 test
    # client; keep it in Documents/Mods so HorizonInGameMenu's embedded
    # TLDLoader runtime can start it instead of treating it as a BepInEx plugin.
    if name == "m-ultitool":
        candidate["id"] = CURRENT_M_ULTITOOL_ID
        candidate["name"] = "M-ultiTool (2024 Test)"
        candidate["installMode"] = "ModsFolder"
        candidate["installPath"] = ""
        candidate["supportedGameVersion"] = CURRENT_GAME_VERSION
        candidate["verified"] = True

    return True


def tree_files(repository, branch):
    endpoint = f"{API}/repos/{quote(repository, safe='/')}/git/trees/{quote(branch, safe='')}?recursive=1"
    data = get_json(endpoint)
    if not isinstance(data, dict):
        return []
    return [
        item for item in data.get("tree", [])
        if item.get("type") == "blob"
        and Path(item.get("path", "")).suffix.lower() in EXTENSIONS
        and int(item.get("size", 0) or 0) <= MAX_BYTES
    ]


def asset_score(asset, candidate, repository):
    filename = asset.get("name", "")
    stem = Path(filename).stem.lower()
    expected = candidate.get("fileName") or Path(urlparse(candidate.get("fallback", "")).path).name
    score = 0
    if expected and filename.lower() == expected.lower():
        score += 2000
    elif expected and Path(filename).stem.lower() == Path(expected).stem.lower():
        score += 1200
    normalized_name = re.sub(r"[^a-z0-9]", "", candidate.get("name", "").lower())
    normalized_file = re.sub(r"[^a-z0-9]", "", stem)
    if len(normalized_name) > 2 and (normalized_name in normalized_file or normalized_file in normalized_name):
        score += 800
    if slug(repository.split("/")[-1]) in slug(stem):
        score += 150
    if any(x in stem for x in ("test", "example", "debug")):
        score -= 100
    return score


def build_curated_legacy_candidates(workshop_root):
    """Load exact historical assets from the pinned Workshop commit and validate their bytes."""
    if not workshop_root or not workshop_root.is_dir():
        log("Workshop source unavailable; curated legacy import skipped.")
        return []

    try:
        subprocess.run(
            ["git", "-C", str(workshop_root), "fetch", "--depth=1", "origin", LEGACY_WORKSHOP_CATALOG_COMMIT],
            capture_output=True, text=True, timeout=120, check=True,
        )
    except (OSError, subprocess.SubprocessError) as error:
        log(f"Could not fetch dated Workshop snapshot {LEGACY_WORKSHOP_CATALOG_COMMIT}: {error}")
        return []

    shutil.rmtree(LEGACY_CURATED_PAYLOAD_DIR, ignore_errors=True)
    LEGACY_CURATED_PAYLOAD_DIR.mkdir(parents=True, exist_ok=True)
    candidates = []

    for spec in CURATED_LEGACY_MODS:
        filename = safe_name(spec.get("fileName", ""))
        if not filename:
            continue

        payload = None
        selected_path = ""
        for relative_path in (filename, "Workshop/" + filename):
            result = subprocess.run(
                ["git", "-C", str(workshop_root), "show", f"{LEGACY_WORKSHOP_CATALOG_COMMIT}:{relative_path}"],
                capture_output=True, check=False,
            )
            if result.returncode == 0 and result.stdout:
                payload = result.stdout
                selected_path = relative_path
                break

        if not payload or not is_valid_mod_payload(filename, payload):
            log(f"Curated Legacy file absent/invalid in dated snapshot: {filename}")
            continue

        destination = LEGACY_CURATED_PAYLOAD_DIR / filename
        destination.parent.mkdir(parents=True, exist_ok=True)
        destination.write_bytes(payload)
        raw_url = (
            "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/"
            + LEGACY_WORKSHOP_CATALOG_COMMIT + "/"
            + quote(selected_path, safe="/")
        )

        candidates.append({
            **spec,
            "download": "",
            "fallback": raw_url,
            "source": "https://gitlab.com/KolbenLP/WorkshopTLDMods/-/tree/" + LEGACY_WORKSHOP_CATALOG_COMMIT,
            "fileName": filename,
            "supportedGameVersion": "2023 Legacy",
            "compatibility": "2023 Legacy",
            "installMode": "ModsFolder",
            "installPath": "",
            "fileSize": len(payload),
            "verified": False,
            "legacy": True,
            "repository": "",
            "repoSearch": False,
            "defaultBranch": "",
            "_localWorkshopPath": str(destination),
            "_localWorkshopChecked": True,
        })
        log(f"Validated Legacy payload: {spec['name']} ({filename}, {len(payload)} bytes).")

    return candidates


def apply_curated_legacy_metadata(candidates, workshop_root):
    """Enrich entries by exact filename and append new dated, byte-verified assets."""
    for candidate in candidates:
        filename = safe_name(candidate.get("fileName", ""))
        metadata = CURATED_LEGACY_METADATA.get(filename)
        if not filename or not metadata:
            continue

        candidate.update(metadata)
        candidate["legacy"] = True
        candidate["supportedGameVersion"] = "2023 Legacy"
        candidate["compatibility"] = "2023 Legacy"
        candidate["installMode"] = "ModsFolder"
        candidate["installPath"] = ""
        tags = candidate.get("tags") if isinstance(candidate.get("tags"), list) else []
        candidate["tags"] = ["2023 Legacy"] + [
            tag for tag in tags if str(tag).casefold() != "2023 legacy"
        ]

    for addition in build_curated_legacy_candidates(workshop_root):
        file_key = (addition.get("fileName") or "").casefold()
        matches = [
            index for index, candidate in enumerate(candidates)
            if (safe_name(candidate.get("fileName", "")) or "").casefold() == file_key
        ]
        if matches:
            candidates[matches[0]].update(addition)
            for duplicate_index in reversed(matches[1:]):
                del candidates[duplicate_index]
        else:
            candidates.append(addition)

    # The dated snapshot can overwrite enriched fields when its records are
    # merged after the first metadata pass. Re-apply curated descriptions last.
    for candidate in candidates:
        filename = safe_name(candidate.get("fileName", ""))
        metadata = CURATED_LEGACY_METADATA.get(filename)
        if not filename or not metadata:
            continue

        candidate.update(metadata)
        candidate["legacy"] = True
        candidate["supportedGameVersion"] = "2023 Legacy"
        candidate["compatibility"] = "2023 Legacy"
        candidate["installMode"] = "ModsFolder"
        candidate["installPath"] = ""
        tags = candidate.get("tags") if isinstance(candidate.get("tags"), list) else []
        candidate["tags"] = ["2023 Legacy"] + [
            tag for tag in tags if str(tag).casefold() != "2023 legacy"
        ]

    return candidates


def mirror_entry(candidate, filename, fallback, data, repository="", version="", used=None, release_date=None):
    used = used if used is not None else set()
    filename = safe_name(filename)
    if not filename:
        return None
    identity = f"{repository}|{filename}|{fallback}"
    mod_id = slug(candidate.get("id") or Path(filename).stem)
    if mod_id in used:
        mod_id = f"{slug(Path(filename).stem)}-{hashlib.sha1(identity.encode()).hexdigest()[:8]}"
    used.add(mod_id)

    relative = f"mods_mirror/{mod_id}/{filename}"
    destination = ROOT / relative
    destination.parent.mkdir(parents=True, exist_ok=True)

    # Each catalog ID owns one payload file. Remove stale DLL/ZIP siblings so
    # an old wrongly-mapped archive can never remain beside the corrected file.
    for sibling in destination.parent.iterdir():
        if sibling.is_file() and sibling.name != filename and sibling.suffix.lower() in EXTENSIONS:
            try:
                sibling.unlink()
            except OSError:
                pass

    if not destination.exists() or destination.stat().st_size != len(data):
        temporary = destination.with_suffix(destination.suffix + ".tmp")
        temporary.write_bytes(data)
        temporary.replace(destination)

    is_zip = filename.lower().endswith(".zip")
    model_urls = [url for url in candidate.get("modelUrls", []) if isinstance(url, str) and url]
    if is_zip:
        try:
            with zipfile.ZipFile(io.BytesIO(data), "r") as archive:
                extracted = 0
                total_model_bytes = 0
                for info in archive.infolist():
                    if info.is_dir() or info.file_size <= 0 or info.file_size > 8 * 1024 * 1024:
                        continue
                    suffix = Path(info.filename).suffix.lower()
                    if suffix not in {".obj", ".glb", ".fbx"}:
                        continue
                    # Prevent archive traversal and ignore nested model references with unsafe names.
                    basename = safe_name(Path(info.filename.replace("\\", "/")).name)
                    if not basename or basename in {".", ".."}:
                        continue
                    model_data = archive.read(info)
                    if not model_data or len(model_data) != info.file_size:
                        continue
                    if suffix == ".obj" and not (b"\nv " in model_data or model_data.lstrip().startswith(b"v ")):
                        continue
                    if suffix == ".glb" and not model_data.startswith(b"glTF"):
                        continue
                    if suffix == ".fbx" and b"FBX" not in model_data[:64]:
                        continue
                    if total_model_bytes + len(model_data) > 12 * 1024 * 1024:
                        break
                    model_name = f"{extracted + 1}-{basename}"
                    model_relative = f"mods_mirror/{mod_id}/models/{model_name}"
                    model_destination = ROOT / model_relative
                    model_destination.parent.mkdir(parents=True, exist_ok=True)
                    if not model_destination.exists() or model_destination.stat().st_size != len(model_data):
                        model_destination.write_bytes(model_data)
                    model_urls.append(f"{RAW}/{model_relative}")
                    extracted += 1
                    total_model_bytes += len(model_data)
                    if extracted >= 3:
                        break
        except (zipfile.BadZipFile, OSError, RuntimeError) as error:
            log(f"Model preview extraction skipped for {candidate.get('name', 'unknown')}: {error}")
    name = candidate.get("name") or Path(filename).stem
    compatibility = str(candidate.get("compatibility") or candidate.get("supportedGameVersion") or "")
    legacy = bool(candidate.get("legacy")) or (
        "2023" in compatibility.lower()
        or "legacy" in compatibility.lower()
        or str(candidate.get("installMode", "")).casefold() == "modsfolder"
    )
    source = "https://github.com/" + repository if repository else (candidate.get("source") or fallback)
    install_mode = "ModsFolder" if legacy else (
        candidate.get("installMode") or ("GameRoot" if is_zip else "Plugin")
    )
    tags = candidate.get("tags") if isinstance(candidate.get("tags"), list) else []
    if legacy and not any(str(tag).casefold() == "2023 legacy" for tag in tags):
        tags = ["2023 Legacy"] + tags
    return {
        "id": mod_id,
        "name": name,
        "version": version or candidate.get("version") or "latest",
        "releaseDate": release_date,
        "author": candidate.get("author") or (repository.split("/")[0] if repository else "Community"),
        "description": candidate.get("description") or f"Community mod mirrored by HorizonLoader. Upstream: {fallback}",
        "category": candidate.get("category") or category_for(name, candidate.get("description", "")),
        "imageUrl": candidate.get("imageUrl") or "",
        "downloadUrl": f"{RAW}/{relative}",
        "fallbackUrl": fallback,
        "sourceUrl": source,
        "fileName": filename,
        "installPath": "" if legacy else (candidate.get("installPath") or ("" if is_zip else f"BepInEx/plugins/{filename}")),
        "installMode": install_mode,
        "supportedGameVersion": "2023 Legacy" if legacy else candidate.get("supportedGameVersion", "Unverified"),
        "compatibility": "2023 Legacy" if legacy else candidate.get("compatibility", ""),
        "tags": tags,
        "fileSize": len(data),
        "isVerifiedCompatibility": bool(candidate.get("verified", False)),
        "isLiveDiscovery": True,
        "releases": [{
            "version": version or candidate.get("version") or "latest",
            "releaseDate": release_date,
            "fileSize": len(data),
            "supportedGameVersion": "2023 Legacy" if legacy else candidate.get("supportedGameVersion", "Unverified"),
            "compatibility": "2023 Legacy" if legacy else candidate.get("compatibility", ""),
            "downloadUrl": f"{RAW}/{relative}",
            "fallbackUrl": fallback,
            "fileName": filename,
            "installMode": install_mode,
            "sourceUrl": source,
            "imageUrl": candidate.get("imageUrl") or "",
        }],
        "screenshots": candidate.get("screenshots") if isinstance(candidate.get("screenshots"), list) else [],
        "modelUrls": list(dict.fromkeys(model_urls)),
    }


def normalize_mod_key(value):
    """Normalize names and DLL/ZIP paths while ignoring trailing version labels."""
    value = unquote(str(value or "")).replace("\\", "/").split("/")[-1].strip()
    if value.lower().endswith(".disabled"):
        value = value[:-9]
    if Path(value).suffix.lower() in (EXTENSIONS | {".exe", ".7z", ".rar"}):
        value = Path(value).stem
    value = re.sub(r"\s*[\(\[]\s*(?:20\d{2}\s*(?:legacy|test|beta)?|legacy|test|beta)\s*[\)\]]\s*$", "", value, flags=re.I)
    value = re.sub(r"\s*[\(\[]\s*v?(?:version[\s_-]*)?\d+(?:[._-]\d+){1,4}(?:[-+][a-z0-9.-]+)?\s*[\)\]]\s*$", "", value, flags=re.I)
    value = re.sub(r"(?:[\s_-]+)v?(?:version[\s_-]*)?\d+(?:[._-]\d+){1,4}(?:[-+][a-z0-9.-]+)?$", "", value, flags=re.I)
    return re.sub(r"[^a-z0-9]+", "", value.casefold())


def catalog_compatibility_key(entry):
    value = str(entry.get("compatibility") or entry.get("supportedGameVersion") or "unknown")
    return re.sub(r"[^a-z0-9]+", "", value.casefold())


def catalog_file_key(value):
    """Normalize a filename while retaining its payload type (.dll vs .zip)."""
    filename = unquote(str(value or "")).replace("\\", "/").split("/")[-1].strip()
    extension = ".dll" if filename.casefold().endswith(".dll.disabled") else Path(filename).suffix.lower()
    normalized = normalize_mod_key(filename)
    return f"{normalized}|{extension}" if normalized and extension else normalized


def catalog_quality_score(entry):
    url = str(entry.get("downloadUrl") or "")
    direct = Path(urlparse(url).path).suffix.lower() in EXTENSIONS
    verified = is_own_mirror_url(url) and direct and int(entry.get("fileSize") or 0) > 0
    is_curated_multitool_record = str(entry.get("id") or "").casefold() in {
        LEGACY_M_ULTITOOL_ID.casefold(),
        CURRENT_M_ULTITOOL_ID.casefold(),
    }
    score = (2_000_000 if is_curated_multitool_record else 0) + (1_000_000 if verified else 0)
    score += 10_000 if is_own_mirror_url(url) else 0
    score += 500 if direct else 0
    score += min(len(str(entry.get("description") or "").strip()), 5_000)
    score += 100 if str(entry.get("author") or "").strip() else 0
    score += 50 if int(entry.get("fileSize") or 0) > 0 else 0
    score += 25 if entry.get("isVerifiedCompatibility") else 0
    return score


def deduplicate_catalog_entries(entries):
    """Keep one best record per normalized name+compatibility, filename or URL."""
    items = [entry for entry in entries if isinstance(entry, dict)]
    if len(items) < 2:
        return items

    parents = list(range(len(items)))

    def find(index):
        if parents[index] != index:
            parents[index] = find(parents[index])
        return parents[index]

    def union(left, right):
        left_root, right_root = find(left), find(right)
        if left_root != right_root:
            parents[right_root] = left_root

    first_by_key = {}
    def link(key, index):
        if not key:
            return
        if key in first_by_key:
            union(index, first_by_key[key])
        else:
            first_by_key[key] = index

    for index, entry in enumerate(items):
        name = normalize_mod_key(entry.get("name"))
        if name:
            link("name:" + name + "|compat:" + catalog_compatibility_key(entry) + "|version:" + str(entry.get("version") or "").casefold(), index)
        filename = catalog_file_key(entry.get("fileName"))
        if filename:
            link("file:" + filename + "|version:" + str(entry.get("version") or "").casefold(), index)
        url = str(entry.get("downloadUrl") or "").strip().rstrip("/")
        if url:
            link("url:" + url.casefold(), index)

        entry_id = str(entry.get("id") or "").casefold()
        compatibility = str(
            entry.get("compatibility") or entry.get("supportedGameVersion") or ""
        ).casefold()
        is_legacy_spawner = (
            entry_id in {LEGACY_M_ULTITOOL_ID.casefold(), "spawnertld"}
            and ("2023" in compatibility or "legacy" in compatibility)
        )
        if is_legacy_spawner:
            # The 2023 SpawnerTLD DLL and ZIP describe the same F1 spawn menu.
            # Prefer the curated DLL entry, which has the dated historical source.
            link("family:legacy-spawnertld", index)

    groups = {}
    for index, entry in enumerate(items):
        groups.setdefault(find(index), []).append((index, entry))

    selected = []
    for group in groups.values():
        group.sort(key=lambda pair: (-catalog_quality_score(pair[1]), pair[0]))
        selected.append(group[0])
    selected.sort(key=lambda pair: pair[0])

    removed = len(items) - len(selected)
    if removed:
        log(f"Removed {removed} duplicate catalogue record(s) by normalized identity.")
    return [entry for _, entry in selected]


def release_sort_key(release):
    """Sort real semantic mod versions ahead of labels and use release date as a tie-breaker."""
    label = str(release.get("version") or "")
    match = re.search(r"v?(\d+(?:[._-]\d+){0,4})", label, re.I)
    numbers = tuple(int(value) for value in re.split(r"[._-]", match.group(1))) if match else ()
    numbers = numbers[:5] + (0,) * (5 - len(numbers))
    return numbers, str(release.get("releaseDate") or ""), label.casefold()


def attach_release_history(entries):
    """Collapse version-specific mirror records into one mod with a complete Releases list."""
    groups = {}
    for entry in entries:
        key = normalize_mod_key(entry.get("name", "")) or str(entry.get("id", "")).casefold()
        groups.setdefault(key, []).append(entry)

    result = []
    for group in groups.values():
        group.sort(key=lambda item: (
            item.get("releaseDate") or item.get("lastUpdated") or "",
            item.get("version") or "",
        ), reverse=True)
        primary = dict(group[0])
        releases = []
        seen = set()
        for item in group:
            release = item.get("releases")
            if isinstance(release, list) and release:
                release = release[0]
            else:
                release = {
                    "version": item.get("version") or "latest",
                    "releaseDate": item.get("releaseDate"),
                    "fileSize": item.get("fileSize", 0),
                    "supportedGameVersion": item.get("supportedGameVersion") or "Unverified",
                    "compatibility": item.get("compatibility") or "",
                    "downloadUrl": item.get("downloadUrl") or "",
                    "fallbackUrl": item.get("fallbackUrl") or "",
                    "fileName": item.get("fileName") or "",
                    "installMode": item.get("installMode") or "Plugin",
                    "sourceUrl": item.get("sourceUrl") or "",
                    "imageUrl": item.get("imageUrl") or "",
                }
            identity = (str(release.get("version") or "").casefold(), str(release.get("downloadUrl") or "").casefold())
            if identity in seen or not release.get("downloadUrl"):
                continue
            seen.add(identity)
            releases.append(release)

        if releases:
            releases.sort(key=release_sort_key, reverse=True)
            primary["releases"] = releases
        # Keep the two curated M-ultiTool compatibility records as separate
        # top-level cards (the build audit and install routing rely on their IDs),
        # but publish the complete shared version history on both detail views.
        if key == "multitool":
            legacy_record = next((item for item in group if str(item.get("id", "")).casefold() == LEGACY_M_ULTITOOL_ID.casefold()), None)
            current_record = next((item for item in group if str(item.get("id", "")).casefold() == CURRENT_M_ULTITOOL_ID.casefold()), None)
            if legacy_record is not None and current_record is not None:
                shared_models = list(dict.fromkeys(
                    url for item in group for url in (item.get("modelUrls") if isinstance(item.get("modelUrls"), list) else [])
                    if isinstance(url, str) and url
                ))
                shared_screenshots = list(dict.fromkeys(
                    url for item in group for url in (item.get("screenshots") if isinstance(item.get("screenshots"), list) else [])
                    if isinstance(url, str) and url
                ))
                for record in (legacy_record, current_record):
                    record["releases"] = releases
                    record["modelUrls"] = shared_models
                    record["screenshots"] = shared_screenshots
                result.extend([dict(legacy_record), dict(current_record)])
                continue

        # Preserve all distinct media/model references from the version records.
        primary["modelUrls"] = list(dict.fromkeys(
            url for item in group for url in (item.get("modelUrls") if isinstance(item.get("modelUrls"), list) else [])
            if isinstance(url, str) and url
        ))
        primary["screenshots"] = list(dict.fromkeys(
            url for item in group for url in (item.get("screenshots") if isinstance(item.get("screenshots"), list) else [])
            if isinstance(url, str) and url
        ))
        if releases:
            primary["version"] = releases[0].get("version") or primary.get("version") or "latest"
            primary["downloadUrl"] = releases[0].get("downloadUrl") or primary.get("downloadUrl")
            primary["fallbackUrl"] = releases[0].get("fallbackUrl") or primary.get("fallbackUrl")
            primary["fileName"] = releases[0].get("fileName") or primary.get("fileName")
            primary["fileSize"] = releases[0].get("fileSize") or primary.get("fileSize")
            primary["supportedGameVersion"] = releases[0].get("supportedGameVersion") or primary.get("supportedGameVersion")
            primary["compatibility"] = releases[0].get("compatibility") or primary.get("compatibility")
            primary["installMode"] = releases[0].get("installMode") or primary.get("installMode")
        primary.pop("releaseDate", None)
        result.append(primary)
    return result


def validate_catalog_entries(entries):
    seen_downloads = {}
    for entry in entries:
        name = entry.get("name", "")
        filename = safe_name(entry.get("fileName", ""))
        download = entry.get("downloadUrl", "")
        fallback = entry.get("fallbackUrl", "")

        if not filename or not is_own_mirror_url(download):
            raise ValueError(f"Catalog entry has an invalid mirror/file mapping: {name}")

        compatibility = str(entry.get("compatibility") or entry.get("supportedGameVersion") or "")
        if "2023" in compatibility.casefold() or "legacy" in compatibility.casefold():
            tags = entry.get("tags") if isinstance(entry.get("tags"), list) else []
            if str(entry.get("installMode") or "").casefold() != "modsfolder":
                raise ValueError(f"Legacy mod must install to Documents\\TheLongDrive\\Mods: {name}")
            if not any(str(tag).casefold() == "2023 legacy" for tag in tags):
                raise ValueError(f"Legacy mod is missing the 2023 Legacy tag: {name}")

        for model_url in entry.get("modelUrls", []) if isinstance(entry.get("modelUrls"), list) else []:
            if not isinstance(model_url, str) or not model_url.startswith(RAW.rstrip("/") + "/"):
                continue
            model_relative = unquote(model_url[len(RAW.rstrip("/") + "/"):]).replace("\\", "/").lstrip("/")
            model_path = ROOT / model_relative
            if not model_path.is_file() or model_path.stat().st_size <= 0:
                raise ValueError(f"Catalog model preview points to a missing/empty file: {name} ({model_relative})")

        mirror_name = safe_name(Path(urlparse(download).path).name)
        if mirror_name.lower() != filename.lower():
            raise ValueError(
                f"Catalog entry points to a different mirror filename: {name} "
                f"({filename} != {mirror_name})"
            )

        if download.lower() in seen_downloads:
            raise ValueError(
                f"Two catalog entries point to the same mirror payload: "
                f"{seen_downloads[download.lower()]} and {name} ({download})"
            )
        seen_downloads[download.lower()] = name

        if fallback and not is_own_mirror_url(fallback):
            upstream_name = safe_name(Path(urlparse(fallback).path).name)
            if upstream_name and upstream_name.lower() != filename.lower():
                raise ValueError(
                    f"Catalog entry upstream filename mismatch: {name} "
                    f"({filename} != {upstream_name})"
                )

        mirror_prefix = RAW.rstrip("/") + "/"
        if download.startswith(mirror_prefix):
            relative = unquote(download[len(mirror_prefix):])
            local_path = ROOT / relative
            if not local_path.is_file() or local_path.stat().st_size <= 0:
                raise ValueError(
                    f"Catalog entry points to a missing/empty mirror file: {name} ({relative})"
                )


def prune_orphan_mirror_files(entries):
    expected = set()
    mirror_prefix = RAW.rstrip("/") + "/"

    for entry in entries:
        download = entry.get("downloadUrl", "")
        if not download.startswith(mirror_prefix):
            continue
        relative = unquote(download[len(mirror_prefix):]).replace("\\", "/").lstrip("/")
        expected.add(relative)
        for model_url in entry.get("modelUrls", []) if isinstance(entry.get("modelUrls"), list) else []:
            if isinstance(model_url, str) and model_url.startswith(mirror_prefix):
                model_relative = unquote(model_url[len(mirror_prefix):]).replace("\\\\", "/").lstrip("/")
                expected.add(model_relative)

    removed = 0
    for path in sorted(MIRROR_DIR.rglob("*"), reverse=True):
        if path.is_file():
            relative = path.relative_to(ROOT).as_posix()
            if relative in PRESERVED_RUNTIME_MIRROR_FILES:
                continue
            if relative not in expected:
                path.unlink()
                removed += 1

    for path in sorted(MIRROR_DIR.rglob("*"), key=lambda value: len(value.parts), reverse=True):
        if path.is_dir():
            try:
                path.rmdir()
            except OSError:
                pass

    if removed:
        log(f"Removed {removed} orphan mirror payload(s) not referenced by catalog.json.")


def try_candidate(candidate, used_ids, processed_urls):
    results = []
    download = candidate.get("download") or ""
    fallback = candidate.get("fallback") or download
    if is_own_mirror_url(fallback):
        fallback = ""

    repository = candidate.get("repository") or repo_from_url(fallback) or repo_from_url(candidate.get("source", ""))
    if repository.lower() == f"{OWNER}/{REPO}".lower():
        repository = ""

    local_path = candidate.get("_localWorkshopPath")
    if local_path and not candidate.get("_preferCurrentRelease"):
        try:
            local_file = Path(local_path)
            filename = safe_name(local_file.name)
            data = local_file.read_bytes()
            if len(data) <= MAX_BYTES and is_valid_mod_payload(filename, data):
                upstream = candidate.get("fallback") or candidate.get("download") or ""
                if is_own_mirror_url(upstream):
                    upstream = ""
                entry = mirror_entry(candidate, filename, upstream, data, repository, used=used_ids)
                if entry:
                    log(f"Mirrored from local Workshop clone: {candidate.get('name')} ({filename})")
                    return [entry]
            else:
                log(f"Rejected invalid local Workshop payload: {candidate.get('name')} ({local_file})")
        except OSError as error:
            log(f"Could not read local Workshop file for {candidate.get('name')}: {error}")

    # Existing mirror first, then the original upstream URL. Keep only sources
    # that return a complete DLL/ZIP with the expected file signature.
    direct_urls = []
    for url in (download, fallback):
        if not url or url in direct_urls or url in processed_urls:
            continue
        host = (urlparse(url).hostname or "").lower()
        # Our own mirror is an output, never an input. Rebuild it from the
        # upstream URL/repository so stale or cross-linked archives disappear.
        if is_own_mirror_url(url):
            continue
        # A successful shallow clone is authoritative for this legacy source.
        # Do not fall back to one HTTP request per GitLab binary.
        if candidate.get("_localWorkshopChecked") and _is_gitlab_host(host):
            continue
        direct_urls.append(url)

    verified_direct = []
    for url in direct_urls:
        filename = safe_name(Path(urlparse(url).path).name) or safe_name(candidate.get("fileName", ""))
        if not filename:
            continue
        processed_urls.add(url)
        try:
            data = get_file(url)
            if data and is_valid_mod_payload(filename, data):
                verified_direct.append((url, filename, data))
            elif data:
                log(f"Rejected invalid {Path(filename).suffix.upper()} payload for {candidate.get('name')}: {url}")
        except Exception as error:
            log(f"Direct URL failed for {candidate.get('name')}: {error}")

    if verified_direct:
        source_url, filename, data = verified_direct[0]
        backup_url = verified_direct[1][0] if len(verified_direct) > 1 else (
            candidate.get("fallback") or candidate.get("download") or ""
        )
        if is_own_mirror_url(backup_url):
            backup_url = ""
        entry = mirror_entry(candidate, filename, backup_url, data, repository, used=used_ids)
        if entry:
            return [entry]

    if not repository:
        return results

    try:
        releases = releases_for(repository)
    except Exception as error:
        log(f"Releases failed for {repository}: {error}")
        releases = []

    assets = []
    for release in releases:
        for asset in release.get("assets", []) or []:
            filename = safe_name(asset.get("name", ""))
            size = int(asset.get("size", 0) or 0)
            url = asset.get("browser_download_url", "")
            if filename and size <= MAX_BYTES and url and url not in processed_urls:
                assets.append((release, asset))

    if assets:
        # Keep one verified downloadable asset for every valid upstream release.
        # The catalog groups these records into ModItem.Releases, while each
        # payload remains separately mirrored so an older build can be installed.
        release_pairs = {}
        for release, asset in assets:
            if release.get("draft"):
                continue
            tag = str(release.get("tag_name") or release.get("name") or "").strip()
            if not tag:
                continue
            current = release_pairs.get(tag)
            if current is None or asset_score(asset, candidate, repository) > asset_score(current[1], candidate, repository):
                release_pairs[tag] = (release, asset)

        if candidate.get("_preferCurrentRelease"):
            current_release = select_current_release(releases)
            if current_release is not None:
                tag = str(current_release.get("tag_name") or "").strip()
                selected = [release_pairs[tag]] if tag in release_pairs else []
                # Keep the complete release history as well; the current build is
                # only preferred for the top-level metadata, not as a filter.
                selected.extend(pair for key, pair in release_pairs.items() if key != tag)
            else:
                selected = list(release_pairs.values())
        else:
            selected = list(release_pairs.values())

        selected.sort(key=lambda pair: (
            pair[0].get("published_at") or pair[0].get("created_at") or "",
            pair[0].get("tag_name") or "",
        ), reverse=True)
        selected = selected[:MAX_ASSETS_PER_REPOSITORY * 20]

        for release, asset in selected:
            url = asset.get("browser_download_url", "")
            filename = safe_name(asset.get("name", ""))
            if not url or not filename or url in processed_urls:
                continue
            processed_urls.add(url)
            try:
                data = get_file(url)
                if not data:
                    continue
                if not is_valid_mod_payload(filename, data):
                    log(f"Rejected invalid release payload {repository}/{filename}")
                    continue
                item = dict(candidate)
                if candidate.get("repoSearch") and not fallback:
                    item["name"] = Path(filename).stem
                    item["id"] = ""
                entry = mirror_entry(item, filename, url, data, repository, release.get("tag_name", ""), used_ids, release.get("published_at") or release.get("created_at"))
                if entry:
                    results.append(entry)
            except Exception as error:
                log(f"Asset download failed for {repository}/{filename}: {error}")
        if results:
            return results

    branches = []
    if candidate.get("defaultBranch"):
        branches.append(candidate["defaultBranch"])
    branches.extend(["main", "master"])
    for branch in dict.fromkeys(branches):
        try:
            files = tree_files(repository, branch)
        except Exception as error:
            log(f"Tree lookup failed for {repository}/{branch}: {error}")
            continue
        files.sort(key=lambda item: asset_score({"name": Path(item["path"]).name}, candidate, repository), reverse=True)
        selected = files[:MAX_ASSETS_PER_REPOSITORY] if candidate.get("repoSearch") and not fallback else files[:1]
        for item in selected:
            path = item.get("path", "")
            filename = safe_name(Path(path).name)
            if not filename:
                continue
            raw_url = f"https://raw.githubusercontent.com/{repository}/{quote(branch, safe='')}/" + "/".join(
                quote(piece, safe="") for piece in path.split("/")
            )
            if raw_url in processed_urls:
                continue
            processed_urls.add(raw_url)
            try:
                data = get_file(raw_url)
                if not data:
                    continue
                if not is_valid_mod_payload(filename, data):
                    log(f"Rejected invalid repository payload ({repository}/{path})")
                    continue
                item_candidate = dict(candidate)
                if candidate.get("repoSearch") and not fallback:
                    item_candidate["name"] = Path(filename).stem
                    item_candidate["id"] = ""
                entry = mirror_entry(item_candidate, filename, raw_url, data, repository, used=used_ids)
                if entry:
                    results.append(entry)
            except Exception as error:
                log(f"Tree file download failed ({repository}/{path}): {error}")
        if results:
            return results
    return results

def commit_changes():
    subprocess.run(["git", "config", "user.name", "github-actions[bot]"], cwd=ROOT, check=True)
    subprocess.run(["git", "config", "user.email", "41898282+github-actions[bot]@users.noreply.github.com"], cwd=ROOT, check=True)
    subprocess.run(["git", "add", "catalog.json", "mods_mirror", "tools/tldmodloader"], cwd=ROOT, check=True)
    staged = subprocess.run(["git", "diff", "--cached", "--quiet"], cwd=ROOT)
    if staged.returncode == 0:
        log("No changes to commit.")
        return
    subprocess.run(["git", "commit", "-m", "chore: sync first-party mods mirror"], cwd=ROOT, check=True)
    # Code commits can land while the mirror job is downloading assets. Rebase
    # the generated catalog onto the newest main before publishing it.
    subprocess.run(["git", "fetch", "origin", "main"], cwd=ROOT, check=True)
    subprocess.run(["git", "rebase", "origin/main"], cwd=ROOT, check=True)
    subprocess.run(["git", "push", "origin", "HEAD:main"], cwd=ROOT, check=True)
    log("Pushed catalog.json and mods_mirror/ to main.")


def main():
    if not TOKEN:
        log("GITHUB_TOKEN absent; using unauthenticated public API access.")
    MIRROR_DIR.mkdir(parents=True, exist_ok=True)

    workshop_root = clone_legacy_workshop()
    sync_official_tld_loader_assets(workshop_root)
    candidates = load_candidates()
    if workshop_root:
        legacy_candidates = load_legacy_workshop_registry(workshop_root)
        candidates = merge_candidates(candidates, legacy_candidates)
        attach_local_workshop_files(candidates, workshop_root)
        candidates = apply_curated_legacy_metadata(candidates, workshop_root)

    promoted_names = set()
    for candidate in candidates:
        if promote_current_github_candidate(candidate):
            promoted_names.add(normalized_mod_name(candidate.get("name", "")))

    if promoted_names:
        candidates = [
            candidate for candidate in candidates
            if normalized_mod_name(candidate.get("name", "")) not in promoted_names
            or candidate.get("_preferCurrentRelease")
        ]

    log(f"Loaded {len(candidates)} seed/community entries.")
    discover_repositories(candidates)
    if workshop_root:
        candidates = apply_curated_legacy_metadata(candidates, workshop_root)

    # Repository discovery runs after the seed/legacy merge and can add a fresh
    # GitHub candidate for a name we already promoted. Re-apply the curated
    # current-release preference here so discovery can never re-introduce an
    # obsolete Workshop archive for a popular mod.
    promoted_names = set()
    for candidate in candidates:
        if promote_current_github_candidate(candidate):
            promoted_names.add(normalized_mod_name(candidate.get("name", "")))

    if promoted_names:
        candidates = [
            candidate for candidate in candidates
            if normalized_mod_name(candidate.get("name", "")) not in promoted_names
            or candidate.get("_preferCurrentRelease")
        ]

    log(f"Processing {len(candidates)} candidates.")

    catalog, used_ids, processed = [], set(), set()
    unavailable = 0
    for index, candidate in enumerate(candidates, start=1):
        if len(catalog) >= MAX_MIRRORS:
            log(f"Hit per-run mirror cap: {MAX_MIRRORS}")
            break
        try:
            mirrored = try_candidate(candidate, used_ids, processed)
            if mirrored:
                catalog.extend(mirrored)
            else:
                unavailable += 1
                log(f"Skipped unavailable mod (no verified DLL/ZIP source): {candidate.get('name', 'unknown')}")
        except Exception as error:
            unavailable += 1
            log(f"Candidate skipped ({candidate.get('name', 'unknown')}): {error}")
        if index % 10 == 0:
            log(f"Processed {index}/{len(candidates)}; verified catalog entries: {len(catalog)}")

    unique = {}
    for item in catalog:
        unique.setdefault(item["id"].lower(), item)

    # Keep the known historical legacy M-ultiTool asset on every sync run.
    unique[LEGACY_M_ULTITOOL_ID] = dict(CURATED_LEGACY_M_ULTITOOL)
    unique[CURRENT_M_ULTITOOL_ID] = dict(CURATED_CURRENT_M_ULTITOOL)

    # A version filter must never present a modern label without a concrete
    # current-release asset. Only the explicitly verified current set is allowed
    # to keep the V2024.11.26b_test tag.
    for item in unique.values():
        item_id = str(item.get("id", "")).lower()
        if item.get("supportedGameVersion") == CURRENT_GAME_VERSION and item_id not in {
            value.lower() for value in CURRENT_VERIFIED_2024_IDS
        }:
            item["supportedGameVersion"] = "Unverified"
            item["verified"] = False

    current_names = {
        normalized_mod_name(item.get("name", ""))
        for item in unique.values()
        if item.get("supportedGameVersion") == CURRENT_GAME_VERSION
    }

    filtered = {
        key: item
        for key, item in unique.items()
        if key == LEGACY_M_ULTITOOL_ID
        or normalized_mod_name(item.get("name", "")) not in current_names
        or item.get("supportedGameVersion") == CURRENT_GAME_VERSION
    }
    final_catalog = [
        item for item in filtered.values()
        if str(item.get("id", "")).strip().lower() not in HIDDEN_SYSTEM_CATALOG_IDS
        and normalized_mod_name(item.get("name", "")) not in HIDDEN_SYSTEM_CATALOG_NAMES
    ]

    for item in final_catalog:
        compatibility = str(item.get("compatibility") or item.get("supportedGameVersion") or "")
        is_legacy = (
            "2023" in compatibility.lower()
            or "legacy" in compatibility.lower()
            or str(item.get("installMode", "")).casefold() == "modsfolder"
        )
        if is_legacy:
            item["supportedGameVersion"] = "2023 Legacy"
            item["compatibility"] = "2023 Legacy"
            item["installMode"] = "ModsFolder"
            item["installPath"] = ""
            tags = item.get("tags") if isinstance(item.get("tags"), list) else []
            if not any(str(tag).casefold() == "2023 legacy" for tag in tags):
                tags = ["2023 Legacy"] + tags
            item["tags"] = tags

    final_catalog = deduplicate_catalog_entries(final_catalog)
    final_catalog = attach_release_history(final_catalog)
    final_catalog = sorted(final_catalog, key=lambda item: item["name"].casefold())
    prune_orphan_mirror_files(final_catalog)
    validate_catalog_entries(final_catalog)
    CATALOG_FILE.write_text(json.dumps(final_catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    log(f"Updated catalog.json: {len(final_catalog)} verified downloadable entries.")
    log(f"Skipped {unavailable} candidates without a verified downloadable file.")
    commit_changes()

if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        log(f"Fatal: {error}")
        raise
