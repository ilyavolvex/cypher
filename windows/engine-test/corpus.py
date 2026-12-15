"""The English/Russian spoken corpus, copied from the Mac app's engine tests.

Source: dictation-own/Tests/EngineTests/LanguageCorpus.swift (sentences, voices, rates, groups).
Audio is made with the macOS `say` command exactly as EngineTests.speak does it:
`say -v <voice> -r <rate> -o <file> --data-format=LEF32@16000 <text>` (16 kHz mono float WAV).
"""

import hashlib
import subprocess
from dataclasses import dataclass
from pathlib import Path

english = [
    "Can you send me the final version of the script before lunch?",
    "I recorded the intro twice because the sound was not clean.",
    "Let's move the meeting to Thursday afternoon if that works for you.",
    "The new build is running and the permissions stayed after the update.",
    "Damn, that sounds kind of cool, let me try it again.",
    "Please check the invoice and tell me if the numbers look right.",
    "I think we should cut the first minute and start with the demo.",
    "Open the terminal and run the tests one more time.",
    "Bro, do you get it? Post it on the app, then send me the link.",
    "My plan for today is to finish the edit and upload the video.",
]

russian = [
    "Привет, скинь мне, пожалуйста, финальную версию сценария до обеда.",
    "Я записал вступление два раза, потому что звук был грязный.",
    "Давай перенесём встречу на четверг, если тебе удобно.",
    "Новая сборка работает, и разрешения сохранились после обновления.",
    "Слушай, это звучит довольно круто, давай попробуем ещё раз.",
    "Проверь, пожалуйста, счёт и скажи, правильные ли там цифры.",
    "Мне кажется, нужно вырезать первую минуту и начать сразу с демо.",
    "Открой терминал и запусти тесты ещё один раз.",
    "Так, окей, давай разберёмся, что здесь вообще происходит.",
    "Мой план на сегодня закончить монтаж и загрузить видео.",
]

# Each mixed sentence with the English terms that should stay in Latin letters.
russian_mixed = [
    ("Отправь мне IP адрес сервера до пяти часов.", ["IP"]),
    ("Скинь клиенту e-mail, там двадцать пять позиций.", ["email"]),
    ("Заказы FBS пришли на триста сорок тысяч рублей.", ["FBS"]),
    ("Открой VS Code и запусти билд номер семь.", ["VS", "Code"]),
    ("Я загрузил видео на YouTube в 17:00.", ["YouTube"]),
    ("Поставь Claude Code на новый MacBook сегодня вечером.", ["Claude", "Code", "MacBook"]),
    ("У нас API ключ истёк, нужно сделать новый.", ["API"]),
    ("Проверь логи на сервере Hetzner, там что-то упало.", ["Hetzner"]),
    ("Купи iPhone 16 Pro, он стоит 1200 евро.", ["iPhone", "Pro"]),
    ("Скачай модель Parakeet и запусти её на Mac.", ["Parakeet", "Mac"]),
]

english_short = [
    "Yes.", "Okay.", "Thanks.", "Hello.", "Done.",
    "Sounds good.", "Thank you.", "Send it.", "Good morning.", "Not now.",
    "Send me that.", "I'll call you.", "See you tomorrow.", "That works fine.", "Let's do it.",
]

russian_short = [
    "Да.", "Привет.", "Спасибо.", "Хорошо.", "Отлично.",
    "Всё понятно.", "Давай завтра.", "Спасибо большое.", "Не сейчас.", "Доброе утро.",
    "Я тебе перезвоню.", "Скинь мне ссылку.", "Давай так сделаем.", "Всё уже готово.", "Увидимся завтра утром.",
]

english_voices = ["Samantha", "Daniel (English (UK))", "Karen", "Moira", "Rishi", "Tessa", "Reed (English (US))", "Flo (English (US))"]
accent_voices = ["Milena (Russian (Russia))", "Lesya (Ukrainian (Ukraine))", "Daria (Bulgarian (Bulgaria))", "Aru"]
MILENA = "Milena (Russian (Russia))"
LESYA = "Lesya (Ukrainian (Ukraine))"
DARIA = "Daria (Bulgarian (Bulgaria))"

english_holdout = [
    "Remind me to call the bank on Monday morning.",
    "The thumbnail looks better with a darker background.",
    "We need more coffee and a faster laptop.",
    "Did you see the comments under the last video?",
    "Write a short reply and keep it friendly.",
    "The battery died halfway through the recording.",
    "Honestly, I like the second version a lot more.",
    "Copy the folder to the external drive tonight.",
]

russian_holdout = [
    "Напомни мне позвонить в банк в понедельник утром.",
    "Обложка смотрится лучше на тёмном фоне.",
    "Нам нужно больше кофе и ноутбук побыстрее.",
    "Ты видел комментарии под последним видео?",
    "Напиши короткий ответ и сделай его дружелюбным.",
    "Батарея села посреди записи, представляешь.",
    "Честно говоря, вторая версия мне нравится гораздо больше.",
    "Скопируй папку на внешний диск сегодня вечером.",
]

russian_mixed_holdout = [
    ("Залей билд на TestFlight и скинь мне ссылку.", ["TestFlight"]),
    ("Сделай мне PDF отчёт за ноябрь, пожалуйста.", ["PDF"]),
    ("Пароль от Wi-Fi лежит у меня в Notion.", ["WiFi", "Notion"]),
    ("Подключи Stripe и проверь, что webhook работает.", ["Stripe", "webhook"]),
    ("Обнови Xcode до версии 26 сегодня.", ["Xcode"]),
    ("Запиши Short на 60 секунд для TikTok.", ["Short", "TikTok"]),
]

english_short_holdout = ["Great.", "No.", "Right now.", "Why not?", "Call me later."]
russian_short_holdout = ["Нет.", "Конечно.", "Прямо сейчас.", "Почему нет?", "Позвони мне позже."]

G_EN = "English, native voices"
G_EN_ACC = "English, Russian-accent voices"
G_RU = "Russian, Milena"
G_RU_MIX = "Russian with English terms, Milena"
G_RU_OTHER = "Russian, other Cyrillic voices"
G_EN_SHORT = "English short (1-3 words)"
G_RU_SHORT = "Russian short (1-3 words)"


@dataclass
class Take:
    set: str
    group: str
    voice: str
    rate: int
    text: str
    truth: str  # "en" or "ru"
    terms: tuple = ()

    @property
    def words(self):
        return len(self.text.split())


def takes():
    """Tuning set, same order as LanguageCorpus.takes."""
    s = "tuning"
    out = []
    for v in english_voices:
        out += [Take(s, G_EN, v, 180, t, "en") for t in english]
    for v in accent_voices:
        out += [Take(s, G_EN_ACC, v, 170, t, "en") for t in english]
    for rate in [170, 200]:
        out += [Take(s, G_RU, MILENA, rate, t, "ru") for t in russian]
        out += [Take(s, G_RU_MIX, MILENA, rate, t, "ru", tuple(terms)) for t, terms in russian_mixed]
    for v in [LESYA, DARIA, "Aru"]:
        out += [Take(s, G_RU_OTHER, v, 170, t, "ru") for t in russian]
    for v in ["Samantha", "Daniel (English (UK))", MILENA, LESYA]:
        out += [Take(s, G_EN_SHORT, v, 170, t, "en") for t in english_short]
    for v in [MILENA, LESYA]:
        out += [Take(s, G_RU_SHORT, v, 170, t, "ru") for t in russian_short]
    return out


def holdout():
    """Held-out set, same order as LanguageCorpus.holdout."""
    s = "holdout"
    out = []
    for v in ["Samantha", "Karen", "Daniel (English (UK))", "Rishi"]:
        out += [Take(s, G_EN, v, 180, t, "en") for t in english_holdout]
    for v in accent_voices:
        out += [Take(s, G_EN_ACC, v, 170, t, "en") for t in english_holdout]
    out += [Take(s, G_RU, MILENA, 185, t, "ru") for t in russian_holdout]
    out += [Take(s, G_RU_MIX, MILENA, 185, t, "ru", tuple(terms)) for t, terms in russian_mixed_holdout]
    for v in [LESYA, DARIA]:
        out += [Take(s, G_RU_OTHER, v, 170, t, "ru") for t in russian_holdout]
    for v in ["Samantha", MILENA]:
        out += [Take(s, G_EN_SHORT, v, 170, t, "en") for t in english_short_holdout]
    for v in [MILENA, LESYA]:
        out += [Take(s, G_RU_SHORT, v, 170, t, "ru") for t in russian_short_holdout]
    return out


def installed_voices():
    """Voice names as `say -v ?` lists them (the part before the locale column)."""
    lines = subprocess.run(["say", "-v", "?"], capture_output=True, text=True, check=True).stdout.splitlines()
    names = set()
    for line in lines:
        head = line.split("#")[0].rstrip()
        # Names may contain spaces and parentheses; the locale is the last token.
        name = head.rsplit(None, 1)[0].strip()
        names.add(name)
        # "Samantha (English (US))" is also reachable as plain "Samantha", and "Aru ((null))" as "Aru".
        names.add(name.split(" (")[0])
    return names


def wav_for(take, audio_dir: Path) -> Path:
    """Synthesizes the take once and caches it by voice, rate and text."""
    key = hashlib.sha1(f"{take.voice}|{take.rate}|{take.text}".encode()).hexdigest()[:16]
    path = audio_dir / f"{key}.wav"
    if not path.exists():
        audio_dir.mkdir(parents=True, exist_ok=True)
        tmp = path.with_suffix(".tmp.wav")
        subprocess.run(["say", "-v", take.voice, "-r", str(take.rate), "-o", str(tmp),
                        "--data-format=LEF32@16000", take.text], check=True)
        tmp.rename(path)
    return path
