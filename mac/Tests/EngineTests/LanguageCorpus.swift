import DictationCore

/// Spoken test takes for choosing between English and Russian. The audio is made on the fly with
/// the macOS `say` voices, so nothing is stored in the repository. Voices that are not installed
/// are skipped by the tests.
enum LanguageCorpus {
    struct Take: Sendable {
        let group: String
        let voice: String
        let rate: Int
        let text: String
        let truth: DictationLanguage
        var words: Int { text.split(separator: " ").count }
    }

    static let english = [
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

    static let russian = [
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

    /// His real speech mixes in English terms, abbreviations and numbers.
    static let russianMixed = [
        "Отправь мне IP адрес сервера до пяти часов.",
        "Скинь клиенту e-mail, там двадцать пять позиций.",
        "Заказы FBS пришли на триста сорок тысяч рублей.",
        "Открой VS Code и запусти билд номер семь.",
        "Я загрузил видео на YouTube в 17:00.",
        "Поставь Claude Code на новый MacBook сегодня вечером.",
        "У нас API ключ истёк, нужно сделать новый.",
        "Проверь логи на сервере Hetzner, там что-то упало.",
        "Купи iPhone 16 Pro, он стоит 1200 евро.",
        "Скачай модель Parakeet и запусти её на Mac.",
    ]

    static let englishShort = [
        "Yes.", "Okay.", "Thanks.", "Hello.", "Done.",
        "Sounds good.", "Thank you.", "Send it.", "Good morning.", "Not now.",
        "Send me that.", "I'll call you.", "See you tomorrow.", "That works fine.", "Let's do it.",
    ]

    static let russianShort = [
        "Да.", "Привет.", "Спасибо.", "Хорошо.", "Отлично.",
        "Всё понятно.", "Давай завтра.", "Спасибо большое.", "Не сейчас.", "Доброе утро.",
        "Я тебе перезвоню.", "Скинь мне ссылку.", "Давай так сделаем.", "Всё уже готово.", "Увидимся завтра утром.",
    ]

    static let englishVoices = ["Samantha", "Daniel (English (UK))", "Karen", "Moira", "Rishi", "Tessa", "Reed (English (US))", "Flo (English (US))"]
    /// Voices of Russian or neighbouring native speakers: English read by them has the accent of his
    /// English, which the unhinted model wrote in Cyrillic.
    static let accentVoices = ["Milena (Russian (Russia))", "Lesya (Ukrainian (Ukraine))", "Daria (Bulgarian (Bulgaria))", "Aru"]

    // Held out: written after the rule was set from `takes`, and only measured with the finished rule.
    static let englishHoldout = [
        "Remind me to call the bank on Monday morning.",
        "The thumbnail looks better with a darker background.",
        "We need more coffee and a faster laptop.",
        "Did you see the comments under the last video?",
        "Write a short reply and keep it friendly.",
        "The battery died halfway through the recording.",
        "Honestly, I like the second version a lot more.",
        "Copy the folder to the external drive tonight.",
    ]

    static let russianHoldout = [
        "Напомни мне позвонить в банк в понедельник утром.",
        "Обложка смотрится лучше на тёмном фоне.",
        "Нам нужно больше кофе и ноутбук побыстрее.",
        "Ты видел комментарии под последним видео?",
        "Напиши короткий ответ и сделай его дружелюбным.",
        "Батарея села посреди записи, представляешь.",
        "Честно говоря, вторая версия мне нравится гораздо больше.",
        "Скопируй папку на внешний диск сегодня вечером.",
    ]

    static let russianMixedHoldout = [
        "Залей билд на TestFlight и скинь мне ссылку.",
        "Сделай мне PDF отчёт за ноябрь, пожалуйста.",
        "Пароль от Wi-Fi лежит у меня в Notion.",
        "Подключи Stripe и проверь, что webhook работает.",
        "Обнови Xcode до версии 26 сегодня.",
        "Запиши Short на 60 секунд для TikTok.",
    ]

    static let englishShortHoldout = ["Great.", "No.", "Right now.", "Why not?", "Call me later."]
    static let russianShortHoldout = ["Нет.", "Конечно.", "Прямо сейчас.", "Почему нет?", "Позвони мне позже."]

    static var holdout: [Take] {
        var all: [Take] = []
        for voice in ["Samantha", "Karen", "Daniel (English (UK))", "Rishi"] {
            all += englishHoldout.map { Take(group: "English, native voices", voice: voice, rate: 180, text: $0, truth: .english) }
        }
        for voice in accentVoices {
            all += englishHoldout.map { Take(group: "English, Russian-accent voices", voice: voice, rate: 170, text: $0, truth: .english) }
        }
        all += russianHoldout.map { Take(group: "Russian, Milena", voice: "Milena (Russian (Russia))", rate: 185, text: $0, truth: .russian) }
        all += russianMixedHoldout.map { Take(group: "Russian with English terms, Milena", voice: "Milena (Russian (Russia))", rate: 185, text: $0, truth: .russian) }
        for voice in ["Lesya (Ukrainian (Ukraine))", "Daria (Bulgarian (Bulgaria))"] {
            all += russianHoldout.map { Take(group: "Russian, other Cyrillic voices", voice: voice, rate: 170, text: $0, truth: .russian) }
        }
        for voice in ["Samantha", "Milena (Russian (Russia))"] {
            all += englishShortHoldout.map { Take(group: "English short (1-3 words)", voice: voice, rate: 170, text: $0, truth: .english) }
        }
        for voice in ["Milena (Russian (Russia))", "Lesya (Ukrainian (Ukraine))"] {
            all += russianShortHoldout.map { Take(group: "Russian short (1-3 words)", voice: voice, rate: 170, text: $0, truth: .russian) }
        }
        return all
    }

    static var takes: [Take] {
        var all: [Take] = []
        for voice in englishVoices {
            all += english.map { Take(group: "English, native voices", voice: voice, rate: 180, text: $0, truth: .english) }
        }
        for voice in accentVoices {
            all += english.map { Take(group: "English, Russian-accent voices", voice: voice, rate: 170, text: $0, truth: .english) }
        }
        for rate in [170, 200] {
            all += russian.map { Take(group: "Russian, Milena", voice: "Milena (Russian (Russia))", rate: rate, text: $0, truth: .russian) }
            all += russianMixed.map { Take(group: "Russian with English terms, Milena", voice: "Milena (Russian (Russia))", rate: rate, text: $0, truth: .russian) }
        }
        // Non-native readers of Russian text: a rougher test of the Russian side.
        for voice in ["Lesya (Ukrainian (Ukraine))", "Daria (Bulgarian (Bulgaria))", "Aru"] {
            all += russian.map { Take(group: "Russian, other Cyrillic voices", voice: voice, rate: 170, text: $0, truth: .russian) }
        }
        for voice in ["Samantha", "Daniel (English (UK))", "Milena (Russian (Russia))", "Lesya (Ukrainian (Ukraine))"] {
            all += englishShort.map { Take(group: "English short (1-3 words)", voice: voice, rate: 170, text: $0, truth: .english) }
        }
        for voice in ["Milena (Russian (Russia))", "Lesya (Ukrainian (Ukraine))"] {
            all += russianShort.map { Take(group: "Russian short (1-3 words)", voice: voice, rate: 170, text: $0, truth: .russian) }
        }
        return all
    }
}
