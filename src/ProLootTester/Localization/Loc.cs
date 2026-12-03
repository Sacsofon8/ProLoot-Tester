using System.Globalization;
using Avalonia.Controls;

namespace ProLootTester.Localization;

/// <summary>Простая локализация: русский, английский, казахский.</summary>
public static class Loc
{
    public static readonly (string Code, string Label)[] Languages = [("ru", "RU"), ("en", "EN"), ("kk", "KZ")];

    public static string Lang { get; private set; } = "ru";

    public static event Action? Changed;

    private static string SettingsFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProLootTester", "lang.txt");

    public static void Init()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                var saved = File.ReadAllText(SettingsFile).Trim();
                if (Languages.Any(l => l.Code == saved)) { Lang = saved; return; }
            }
        }
        catch { /* настройки не критичны */ }

        Lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "ru" => "ru",
            "kk" => "kk",
            _ => "en",
        };
    }

    public static void Set(string lang)
    {
        if (lang == Lang) return;
        Lang = lang;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, lang);
        }
        catch { /* ignore */ }
        Changed?.Invoke();
    }

    public static string T(string key)
    {
        if (!Strings.TryGetValue(key, out var s)) return key;
        return Lang switch { "en" => s.En, "kk" => s.Kk, _ => s.Ru };
    }

    /// <summary>Привязать текст к ключу: обновится при смене языка.</summary>
    public static void Bind(TextBlock tb, string key)
    {
        tb.Text = T(key);
        Changed += () => tb.Text = T(key);
    }

    private static readonly Dictionary<string, (string Ru, string En, string Kk)> Strings = new()
    {
        // Общее
        ["AppTagline"] = ("ТЕСТИРОВАНИЕ УСТРОЙСТВ", "DEVICE DIAGNOSTICS", "ҚҰРЫЛҒЫЛАРДЫ ТЕКСЕРУ"),
        ["Language"] = ("Язык", "Language", "Тіл"),
        ["Version"] = ("Версия", "Version", "Нұсқа"),
        ["Refresh"] = ("Обновить", "Refresh", "Жаңарту"),
        ["CopyReport"] = ("Копировать отчёт", "Copy report", "Есепті көшіру"),
        ["Copied"] = ("Скопировано", "Copied", "Көшірілді"),
        ["Loading"] = ("Собираю сведения о системе…", "Collecting system information…", "Жүйе туралы мәліметтер жиналуда…"),
        ["Unknown"] = ("Неизвестно", "Unknown", "Белгісіз"),
        ["Yes"] = ("Да", "Yes", "Иә"),
        ["No"] = ("Нет", "No", "Жоқ"),
        ["ComingSoonTitle"] = ("Раздел в разработке", "Coming soon", "Бөлім әзірленуде"),
        ["ComingSoonText"] = ("Этот тест появится в одной из следующих версий ProLoot Tester.",
                              "This test will arrive in one of the next ProLoot Tester versions.",
                              "Бұл тест ProLoot Tester-дің келесі нұсқаларының бірінде пайда болады."),

        // Меню
        ["NavSystem"] = ("Система", "System", "Жүйе"),
        ["NavSensors"] = ("Датчики", "Sensors", "Датчиктер"),
        ["NavStorage"] = ("Накопители", "Storage", "Жинақтағыштар"),
        ["NavDisplay"] = ("Экран", "Display", "Экран"),
        ["NavKeyboard"] = ("Клавиатура", "Keyboard", "Пернетақта"),
        ["NavAudio"] = ("Звук и микрофон", "Sound & microphone", "Дыбыс және микрофон"),
        ["NavCameras"] = ("Камеры", "Cameras", "Камералар"),
        ["NavStress"] = ("Стресс-тесты", "Stress tests", "Стресс-тесттер"),
        ["NavReport"] = ("Отчёт", "Report", "Есеп"),

        // Раздел «Система»
        ["SystemSubtitle"] = ("Основные сведения о компьютере", "Basic information about this computer", "Компьютер туралы негізгі мәліметтер"),
        ["SecComputer"] = ("Компьютер", "Computer", "Компьютер"),
        ["SecOs"] = ("Операционная система", "Operating system", "Операциялық жүйе"),
        ["SecCpu"] = ("Процессор", "Processor", "Процессор"),
        ["SecRam"] = ("Оперативная память", "Memory", "Жедел жад"),
        ["SecGpu"] = ("Видеокарта", "Graphics", "Бейнекарта"),
        ["SecDisks"] = ("Накопители", "Storage", "Жинақтағыштар"),
        ["SecBattery"] = ("Батарея", "Battery", "Батарея"),
        ["SecDisplays"] = ("Экраны", "Displays", "Экрандар"),

        ["Manufacturer"] = ("Производитель", "Manufacturer", "Өндіруші"),
        ["Model"] = ("Модель", "Model", "Модель"),
        ["Motherboard"] = ("Материнская плата", "Motherboard", "Аналық плата"),
        ["SerialNumber"] = ("Серийный номер", "Serial number", "Сериялық нөмір"),
        ["BiosVersion"] = ("Версия BIOS", "BIOS version", "BIOS нұсқасы"),
        ["Edition"] = ("Выпуск", "Edition", "Шығарылым"),
        ["Build"] = ("Сборка", "Build", "Құрастыру"),
        ["Architecture"] = ("Разрядность", "Architecture", "Разрядтылық"),
        ["InstallDate"] = ("Дата установки", "Install date", "Орнатылған күні"),
        ["Name"] = ("Название", "Name", "Атауы"),
        ["Cores"] = ("Ядра / потоки", "Cores / threads", "Ядролар / ағындар"),
        ["MaxClock"] = ("Базовая частота", "Base clock", "Базалық жиілік"),
        ["Cache"] = ("Кэш L2 / L3", "Cache L2 / L3", "Кэш L2 / L3"),
        ["Socket"] = ("Сокет", "Socket", "Сокет"),
        ["Installed"] = ("Установлено", "Installed", "Орнатылған"),
        ["Available"] = ("Доступно системе", "Available to OS", "Жүйеге қолжетімді"),
        ["Slot"] = ("Слот", "Slot", "Слот"),
        ["Capacity"] = ("Объём", "Capacity", "Көлемі"),
        ["Type"] = ("Тип", "Type", "Түрі"),
        ["Speed"] = ("Частота", "Speed", "Жиілік"),
        ["PartNumber"] = ("Маркировка", "Part number", "Таңбалауы"),
        ["VideoMemory"] = ("Видеопамять", "Video memory", "Бейнежад"),
        ["Driver"] = ("Драйвер", "Driver", "Драйвер"),
        ["Resolution"] = ("Разрешение", "Resolution", "Ажыратымдылық"),
        ["RefreshRate"] = ("Частота обновления", "Refresh rate", "Жаңарту жиілігі"),
        ["Interface"] = ("Интерфейс", "Interface", "Интерфейс"),
        ["Health"] = ("Состояние", "Health", "Күйі"),
        ["Firmware"] = ("Прошивка", "Firmware", "Микробағдарлама"),
        ["DiskSsd"] = ("SSD", "SSD", "SSD"),
        ["DiskHdd"] = ("HDD", "HDD", "HDD"),
        ["HealthGood"] = ("Исправен", "Healthy", "Жақсы"),
        ["HealthWarn"] = ("Предупреждение", "Warning", "Ескерту"),
        ["HealthBad"] = ("Неисправен", "Unhealthy", "Ақаулы"),
        ["Charge"] = ("Заряд", "Charge", "Заряд"),
        ["DesignCapacity"] = ("Заводская ёмкость", "Design capacity", "Зауыттық сыйымдылық"),
        ["FullCapacity"] = ("Текущая полная ёмкость", "Full charge capacity", "Толық заряд сыйымдылығы"),
        ["Wear"] = ("Износ", "Wear level", "Тозуы"),
        ["Cycles"] = ("Циклы заряда", "Charge cycles", "Зарядтау циклдері"),
        ["NoBattery"] = ("Батарея не обнаружена", "No battery detected", "Батарея табылмады"),
        ["Scale"] = ("Масштаб", "Scale", "Масштаб"),
        ["Primary"] = ("Основной", "Primary", "Негізгі"),
        ["Display"] = ("Экран", "Display", "Экран"),
        ["NotWindows"] = ("Подробные сведения пока доступны только в Windows.",
                          "Detailed information is currently available on Windows only.",
                          "Толық мәліметтер әзірге тек Windows жүйесінде қолжетімді."),

        // Тест экрана
        ["DisplaySubtitle"] = ("Битые пиксели, засветы, градиенты и шлейфы", "Dead pixels, backlight bleed, gradients and ghosting", "Өлі пиксельдер, жарық ағуы, градиенттер және қозғалыс іздері"),
        ["TargetScreen"] = ("Монитор для теста", "Monitor to test", "Тексерілетін монитор"),
        ["Start"] = ("Запустить", "Start", "Бастау"),
        ["TestColors"] = ("Цвета и битые пиксели", "Colors & dead pixels", "Түстер және өлі пиксельдер"),
        ["TestColorsDesc"] = ("Экран по очереди заливается чистыми цветами. Ищите точки другого цвета, пятна и засветы по краям. Лучше проверять в тёмной комнате.",
                              "The screen is filled with solid colors one by one. Look for dots of a different color, blotches and light bleeding at the edges. Best done in a dark room.",
                              "Экран кезекпен таза түстермен боялады. Басқа түсті нүктелерді, дақтарды және шеттердегі жарық ағуын іздеңіз. Қараңғы бөлмеде тексерген дұрыс."),
        ["TestGradients"] = ("Градиенты и оттенки", "Gradients & shades", "Градиенттер және реңктер"),
        ["TestGradientsDesc"] = ("Плавные переходы и ступени яркости. Переходы должны быть ровными, без полос, а соседние тёмные и светлые ступени — различимыми.",
                                 "Smooth transitions and brightness steps. Transitions should be even, without banding, and neighbouring dark and light steps should be distinguishable.",
                                 "Бір қалыпты ауысулар мен жарықтық сатылары. Ауысулар жолақсыз біркелкі болуы керек, ал көршілес қараңғы және ашық сатылар ажыратылуы тиіс."),
        ["TestMotion"] = ("Шлейфы при движении", "Motion ghosting", "Қозғалыс іздері"),
        ["TestMotionDesc"] = ("Сундук летит с одной скоростью при разной частоте кадров. Сравните чёткость и след за ним: на хорошем экране верхний ряд самый чёткий.",
                              "The chest moves at the same speed at different frame rates. Compare sharpness and the trail behind it: on a good screen the top row is the sharpest.",
                              "Сандық әртүрлі кадр жиілігінде бірдей жылдамдықпен ұшады. Анықтығын және артындағы ізді салыстырыңыз: жақсы экранда жоғарғы қатар ең анық болады."),
        ["ScreenHint"] = ("→ или клик — дальше   ·   ← или правый клик — назад   ·   Esc — выход",
                          "→ or click — next   ·   ← or right-click — back   ·   Esc — exit",
                          "→ немесе басу — келесі   ·   ← немесе оң жақ батырма — артқа   ·   Esc — шығу"),
        ["FramesPerSec"] = ("кадр/с", "fps", "кадр/с"),
        ["MeasuredFps"] = ("Частота отрисовки", "Render rate", "Сурет салу жиілігі"),
        ["Gradient"] = ("Градиент", "Gradient", "Градиент"),
        ["SlideBlack"] = ("Чёрный", "Black", "Қара"),
        ["SlideWhite"] = ("Белый", "White", "Ақ"),
        ["SlideRed"] = ("Красный", "Red", "Қызыл"),
        ["SlideGreen"] = ("Зелёный", "Green", "Жасыл"),
        ["SlideBlue"] = ("Синий", "Blue", "Көк"),
        ["SlideGray"] = ("Серый 50 %", "Gray 50 %", "Сұр 50 %"),
        ["SlideCyan"] = ("Голубой", "Cyan", "Көгілдір"),
        ["SlideMagenta"] = ("Пурпурный", "Magenta", "Күлгін"),
        ["SlideYellow"] = ("Жёлтый", "Yellow", "Сары"),
        ["SlideSteps"] = ("Ступени серого (32)", "Gray steps (32)", "Сұр сатылары (32)"),
        ["SlideDarkSteps"] = ("Тёмные оттенки 0–16", "Dark shades 0–16", "Қараңғы реңктер 0–16"),
        ["SlideLightSteps"] = ("Светлые оттенки 239–255", "Light shades 239–255", "Ашық реңктер 239–255"),
        ["Result"] = ("Результат:", "Result:", "Нәтиже:"),
        ["ResultOk"] = ("Всё в порядке", "No issues", "Бәрі дұрыс"),
        ["ResultBad"] = ("Есть проблема", "Problem found", "Ақау бар"),

        // Тест клавиатуры
        ["KeyboardSubtitle"] = ("Нажмите каждую клавишу — проверенные подсветятся", "Press every key — tested keys light up", "Әр пернені басыңыз — тексерілгендері жарықтанады"),
        ["KeysTestedFmt"] = ("Проверено {0} из {1}", "Tested {0} of {1}", "{1} пернеден {0} тексерілді"),
        ["LastKey"] = ("Последняя клавиша", "Last key", "Соңғы перне"),
        ["ResetTest"] = ("Сбросить", "Reset", "Қайта бастау"),
        ["ExtraKeys"] = ("Другие клавиши (мультимедиа, Fn-сочетания и т. п.)", "Other keys (media, Fn combos, etc.)", "Басқа пернелер (мультимедиа, Fn тіркестері және т.б.)"),
        ["LegendIdle"] = ("Не нажата", "Not pressed", "Басылмаған"),
        ["LegendDown"] = ("Нажата сейчас", "Pressed now", "Қазір басулы"),
        ["LegendDone"] = ("Проверена", "Tested", "Тексерілген"),
        ["KeyboardNote"] = ("Клавишу Fn программа не видит: проверьте её в сочетаниях (Fn + F-клавиши должны менять громкость, яркость и т. д., такие нажатия появятся в «Других клавишах»). Win может открыть меню «Пуск», это нормально. Схема полноразмерная: на ноутбуке без цифрового блока он останется серым.",
                             "The Fn key is invisible to software: test it in combinations (Fn + F-keys should change volume, brightness, etc.; such presses appear under “Other keys”). Win may open the Start menu, that is normal. The layout is full-size: on a laptop without a numpad that block stays gray.",
                             "Fn пернесін бағдарлама көрмейді: оны тіркестерде тексеріңіз (Fn + F-пернелер дыбысты, жарықтықты және т.б. өзгертуі керек, мұндай басулар «Басқа пернелерде» көрінеді). Win пернесі «Бастау» мәзірін ашуы мүмкін, бұл қалыпты. Сызба толық өлшемді: сандық блогы жоқ ноутбукта ол сұр күйінде қалады."),

        // Датчики
        ["SensorsSubtitle"] = ("Температуры, нагрузка, частоты и вентиляторы в реальном времени", "Temperatures, load, clocks and fans in real time", "Температура, жүктеме, жиіліктер және желдеткіштер нақты уақытта"),
        ["SensorsLoading"] = ("Подключаюсь к датчикам… Первый запуск может занять несколько секунд.", "Connecting to sensors… The first start may take a few seconds.", "Датчиктерге қосылуда… Алғашқы іске қосу бірнеше секунд алуы мүмкін."),
        ["SensorsError"] = ("Не удалось подключиться к датчикам", "Could not access sensors", "Датчиктерге қосылу мүмкін болмады"),
        ["TileCpuTemp"] = ("Температура процессора", "CPU temperature", "Процессор температурасы"),
        ["TileCpuLoad"] = ("Загрузка процессора", "CPU load", "Процессор жүктемесі"),
        ["TileCpuPower"] = ("Мощность процессора", "CPU power", "Процессор қуаты"),
        ["TileGpuTemp"] = ("Температура видеокарты", "GPU temperature", "Бейнекарта температурасы"),
        ["TileGpuLoad"] = ("Загрузка видеокарты", "GPU load", "Бейнекарта жүктемесі"),
        ["TileDiskTemp"] = ("Самый горячий накопитель", "Hottest drive", "Ең ыстық жинақтағыш"),
        ["NoData"] = ("Нет данных", "No data", "Деректер жоқ"),
        ["NeedAdmin"] = ("Нужны права администратора", "Administrator rights required", "Әкімші құқықтары қажет"),
        ["NeedPawnIo"] = ("Нужен драйвер PawnIO", "PawnIO driver required", "PawnIO драйвері қажет"),
        ["ShowAllSensors"] = ("Все датчики", "All sensors", "Барлық датчиктер"),
        ["ShowAllSensorsTip"] = ("Показать и служебные датчики (движки D3D, общая память и т. п.)", "Also show technical sensors (D3D engines, shared memory, etc.)", "Қызметтік датчиктерді де көрсету (D3D қозғалтқыштары, ортақ жад және т.б.)"),
        ["ColNow"] = ("Сейчас", "Now", "Қазір"),
        ["ColMin"] = ("Мин", "Min", "Мин"),
        ["ColMax"] = ("Макс", "Max", "Макс"),
        ["RestartAdmin"] = ("Перезапустить от администратора", "Restart as administrator", "Әкімші ретінде қайта іске қосу"),
        ["BannerAdminTitle"] = ("Программа запущена без прав администратора", "Running without administrator rights", "Бағдарлама әкімші құқықтарынсыз іске қосылған"),
        ["BannerAdminText"] = ("Видеокарта и диски видны и так, но температура процессора и датчики материнской платы доступны только с правами администратора.",
                               "GPU and drives are visible anyway, but CPU temperature and motherboard sensors require administrator rights.",
                               "Бейнекарта мен дискілер көрінеді, бірақ процессор температурасы мен аналық плата датчиктері тек әкімші құқықтарымен қолжетімді."),
        ["OpenPawnIo"] = ("Скачать PawnIO", "Download PawnIO", "PawnIO жүктеу"),
        ["BannerPawnTitle"] = ("Не установлен драйвер PawnIO", "PawnIO driver is not installed", "PawnIO драйвері орнатылмаған"),
        ["BannerPawnText"] = ("Без него не видны температура и мощность процессора и датчики материнской платы. Это открытый подписанный драйвер, его использует LibreHardwareMonitor. Можно также установить командой: winget install PawnIO. После установки перезапустите программу.",
                              "Without it CPU temperature, CPU power and motherboard sensors are unavailable. It is an open-source signed driver used by LibreHardwareMonitor. You can also install it with: winget install PawnIO. Restart the app afterwards.",
                              "Онсыз процессор температурасы мен қуаты және аналық плата датчиктері көрінбейді. Бұл LibreHardwareMonitor қолданатын ашық, қолтаңбалы драйвер. Сондай-ақ мына командамен орнатуға болады: winget install PawnIO. Орнатқаннан кейін бағдарламаны қайта іске қосыңыз."),
        ["StTemperature"] = ("Температуры", "Temperatures", "Температуралар"),
        ["StLoad"] = ("Нагрузка", "Load", "Жүктеме"),
        ["StClock"] = ("Частоты", "Clocks", "Жиіліктер"),
        ["StPower"] = ("Мощность", "Power", "Қуат"),
        ["StFan"] = ("Вентиляторы", "Fans", "Желдеткіштер"),
        ["StControl"] = ("Управление вентиляторами", "Fan control", "Желдеткіштерді басқару"),
        ["StVoltage"] = ("Напряжения", "Voltages", "Кернеулер"),
        ["StCurrent"] = ("Ток", "Current", "Ток"),
        ["StData"] = ("Объём данных", "Data", "Деректер көлемі"),
        ["StSmallData"] = ("Память", "Memory", "Жад"),
        ["StThroughput"] = ("Скорость", "Throughput", "Жылдамдық"),
        ["StLevel"] = ("Уровень / износ", "Level / wear", "Деңгей / тозу"),
        ["StEnergy"] = ("Энергия", "Energy", "Энергия"),
        ["StFrequency"] = ("Частота", "Frequency", "Жиілік"),
        ["StFactor"] = ("Коэффициенты", "Factors", "Коэффициенттер"),
        ["StTimeSpan"] = ("Время", "Time", "Уақыт"),
        ["UnitRpm"] = ("об/мин", "RPM", "айн/мин"),
        ["UnitW"] = ("Вт", "W", "Вт"),
        ["UnitV"] = ("В", "V", "В"),
        ["UnitA"] = ("А", "A", "А"),
        ["UnitMBs"] = ("МБ/с", "MB/s", "МБ/с"),
        ["UnitKBs"] = ("КБ/с", "KB/s", "КБ/с"),

        // Накопители
        ["StorageSubtitle"] = ("Состояние дисков (SMART) и тест скорости", "Drive health (SMART) and speed test", "Дискілер күйі (SMART) және жылдамдық тесті"),
        ["StorageLoading"] = ("Читаю данные дисков…", "Reading drive data…", "Диск деректері оқылуда…"),
        ["Verdict"] = ("Оценка", "Assessment", "Бағалау"),
        ["Reasons"] = ("Почему", "Why", "Себебі"),
        ["VerdictGood"] = ("Хорошее", "Good", "Жақсы"),
        ["VerdictWarn"] = ("Внимание", "Caution", "Назар аударыңыз"),
        ["VerdictBad"] = ("Плохое", "Bad", "Нашар"),
        ["ReasonWindowsBad"] = ("Windows считает диск неисправным", "Windows reports the drive as unhealthy", "Windows дискіні ақаулы деп санайды"),
        ["ReasonWindowsWarn"] = ("Windows выдаёт предупреждение", "Windows reports a warning", "Windows ескерту береді"),
        ["ReasonLifeLow"] = ("ресурс почти исчерпан", "endurance almost exhausted", "ресурс таусылуға жақын"),
        ["ReasonLifeMid"] = ("ресурс меньше 30 %", "less than 30 % endurance left", "ресурс 30 %-дан аз"),
        ["ReasonSpare"] = ("резерв ячеек ниже порога", "spare blocks below threshold", "қосалқы ұяшықтар шектен төмен"),
        ["ReasonErrors"] = ("есть неисправленные ошибки чтения/записи", "uncorrected read/write errors", "түзетілмеген оқу/жазу қателері бар"),
        ["ReasonHot"] = ("высокая температура", "high temperature", "жоғары температура"),
        ["Volumes"] = ("Разделы", "Volumes", "Бөлімдер"),
        ["WindowsHealth"] = ("Оценка Windows", "Windows status", "Windows бағасы"),
        ["LifeLeft"] = ("Остаток ресурса", "Endurance left", "Қалған ресурс"),
        ["SpareLeft"] = ("Резерв ячеек", "Available spare", "Қосалқы ұяшықтар"),
        ["Threshold"] = ("порог", "threshold", "шегі"),
        ["DiskTemp"] = ("Температура", "Temperature", "Температура"),
        ["MaxRecorded"] = ("максимум за всё время", "lifetime max", "барлық уақыттағы максимум"),
        ["PowerOnHours"] = ("Наработка", "Power-on time", "Жұмыс уақыты"),
        ["UnitHours"] = ("ч", "h", "сағ"),
        ["UnitDays"] = ("дн.", "days", "күн"),
        ["PowerCycles"] = ("Включений", "Power cycles", "Қосылу саны"),
        ["DataWritten"] = ("Записано за всё время", "Total written", "Барлығы жазылған"),
        ["DataRead"] = ("Прочитано за всё время", "Total read", "Барлығы оқылған"),
        ["IoErrors"] = ("Ошибки чтения/записи", "Read/write errors", "Оқу/жазу қателері"),
        ["IoErrorsFmt"] = ("{0} всего, {1} неисправленных", "{0} total, {1} uncorrected", "барлығы {0}, түзетілмегені {1}"),
        ["BannerStorageTitle"] = ("Часть данных доступна только администратору", "Some data requires administrator rights", "Деректердің бір бөлігі тек әкімшіге қолжетімді"),
        ["BannerStorageText"] = ("Наработка, число включений, ошибки и износ дисков читаются только с правами администратора.",
                                 "Power-on hours, power cycles, errors and wear are only readable with administrator rights.",
                                 "Жұмыс уақыты, қосылу саны, қателер мен тозу тек әкімші құқықтарымен оқылады."),
        ["BenchTitle"] = ("Тест скорости", "Speed test", "Жылдамдық тесті"),
        ["BenchSubtitle"] = ("Чтение и запись в обход кэша Windows, как в CrystalDiskMark. Каждый замер длится 5 секунд.",
                             "Reads and writes bypassing the Windows cache, like CrystalDiskMark. Each measurement takes 5 seconds.",
                             "CrystalDiskMark сияқты Windows кэшін айналып өтіп оқу және жазу. Әр өлшеу 5 секундқа созылады."),
        ["BenchDrive"] = ("Диск", "Drive", "Диск"),
        ["FreeOfFmt"] = ("свободно {0} из {1}", "{0} free of {1}", "{1} ішінен {0} бос"),
        ["BenchSize"] = ("Размер файла", "File size", "Файл өлшемі"),
        ["BenchStart"] = ("Запустить тест", "Start test", "Тестті бастау"),
        ["BenchStop"] = ("Остановить", "Stop", "Тоқтату"),
        ["BenchRead"] = ("Чтение", "Read", "Оқу"),
        ["BenchWrite"] = ("Запись", "Write", "Жазу"),
        ["UnitMBsLong"] = ("МБ/с", "MB/s", "МБ/с"),
        ["BenchPreparing"] = ("Подготовка файла:", "Preparing file:", "Файл дайындалуда:"),
        ["BenchDone"] = ("Готово", "Done", "Дайын"),
        ["BenchCancelled"] = ("Тест остановлен", "Test stopped", "Тест тоқтатылды"),
        ["BenchNoSpace"] = ("Недостаточно свободного места на диске", "Not enough free space on the drive", "Дискіде бос орын жеткіліксіз"),
        ["BenchNoAccess"] = ("Нет доступа к диску. Попробуйте перезапустить от администратора.", "No access to the drive. Try restarting as administrator.", "Дискіге қол жеткізу жоқ. Әкімші ретінде қайта іске қосып көріңіз."),
        ["BenchError"] = ("Ошибка теста", "Test error", "Тест қатесі"),
        ["BenchNote"] = ("Тест создаёт временный файл в папке ProLootTesterTemp на выбранном диске и удаляет его после завершения. Для SSD это безопасно: объём записи — несколько гигабайт. МБ/с = 1 000 000 байт в секунду, как у CrystalDiskMark. RND4K Q32T16 — пиковая производительность (16 потоков), остальные режимы совпадают со стандартным профилем CrystalDiskMark.",
                         "The test creates a temporary file in the ProLootTesterTemp folder on the selected drive and deletes it afterwards. This is safe for SSDs: only a few gigabytes are written. MB/s = 1,000,000 bytes per second, as in CrystalDiskMark. RND4K Q32T16 is peak performance (16 threads); the other modes match the standard CrystalDiskMark profile.",
                         "Тест таңдалған дискідегі ProLootTesterTemp қалтасында уақытша файл жасайды және аяқталғаннан кейін оны жояды. SSD үшін бұл қауіпсіз: бірнеше гигабайт қана жазылады. МБ/с = секундына 1 000 000 байт, CrystalDiskMark сияқты. RND4K Q32T16 — шекті өнімділік (16 ағын), қалған режимдер CrystalDiskMark стандартты профиліне сәйкес келеді."),

        // Звук и микрофон
        ["AudioSubtitle"] = ("Динамики, наушники и микрофон", "Speakers, headphones and microphone", "Динамиктер, құлаққаптар және микрофон"),
        ["SpeakersTitle"] = ("Динамики и наушники", "Speakers & headphones", "Динамиктер және құлаққаптар"),
        ["SpeakersDesc"] = ("Проверьте, что левый и правый каналы не перепутаны, а при развёртке от 20 Гц до 20 кГц и на басу нет хрипа, дребезга и провалов. Для поиска хруста включите «Хруст и дребезг» и плавно поднимайте громкость до 70–80 %: звук должен оставаться чистым гулом, без треска, шуршания и дребезга корпуса. Начните с небольшой громкости.",
                            "Check that left and right are not swapped and that the 20 Hz – 20 kHz sweep and bass tone play without distortion, rattling or dropouts. To find crackling, play “Rattle & buzz” and slowly raise the volume to 70–80 %: the sound should stay a clean hum, without crackling, rustling or the chassis rattling. Start at a low volume.",
                            "Сол және оң арналар ауысып кетпегенін, ал 20 Гц – 20 кГц сыпыру мен баста қырылдау, дірілдеу және үзілістер жоқ екенін тексеріңіз. Сықырды табу үшін «Сықыр және діріл» сигналын қосып, дыбысты 70–80 %-ға дейін біртіндеп көтеріңіз: дыбыс шытырлаусыз, сыбдырсыз және корпус дірілінсіз таза гуіл болып қалуы керек. Төмен дыбыстан бастаңыз."),
        ["OutputDevice"] = ("Устройство вывода", "Output device", "Шығару құрылғысы"),
        ["InputDevice"] = ("Микрофон", "Microphone", "Микрофон"),
        ["Volume"] = ("Громкость сигнала", "Signal volume", "Сигнал дыбысы"),
        ["ToneLeft"] = ("Левый канал", "Left channel", "Сол арна"),
        ["ToneRight"] = ("Правый канал", "Right channel", "Оң арна"),
        ["ToneBoth"] = ("Оба канала", "Both channels", "Екі арна"),
        ["ToneSweep"] = ("Развёртка 20 Гц – 20 кГц", "Sweep 20 Hz – 20 kHz", "Сыпыру 20 Гц – 20 кГц"),
        ["ToneBass"] = ("Бас 60 Гц", "Bass 60 Hz", "Бас 60 Гц"),
        ["ToneRattle"] = ("Хруст и дребезг 30–300 Гц", "Rattle & buzz 30–300 Hz", "Сықыр және діріл 30–300 Гц"),
        ["ToneStop"] = ("Стоп", "Stop", "Тоқтату"),
        ["NowPlaying"] = ("Играет", "Playing", "Ойнатылуда"),
        ["MicTitle"] = ("Микрофон (диктофон)", "Microphone (recorder)", "Микрофон (диктофон)"),
        ["MicDesc"] = ("Скажите что-нибудь — индикатор должен двигаться. Затем запишите 5 секунд и прослушайте: голос должен быть чистым, без треска и гула.",
                       "Say something — the meter should move. Then record 5 seconds and listen back: the voice should be clear, without crackling or hum.",
                       "Бірдеңе айтыңыз — индикатор қозғалуы керек. Содан кейін 5 секунд жазып, тыңдаңыз: дауыс сыртылсыз және гуілсіз таза болуы тиіс."),
        ["MicLevel"] = ("Уровень", "Level", "Деңгей"),
        ["Record5"] = ("Записать 5 секунд", "Record 5 seconds", "5 секунд жазу"),
        ["PlayRecording"] = ("Прослушать запись", "Play recording", "Жазбаны тыңдау"),
        ["Recording"] = ("Идёт запись", "Recording", "Жазылуда"),
        ["RecordDone"] = ("Запись готова", "Recording ready", "Жазба дайын"),
        ["PlayingRecording"] = ("Воспроизводится запись…", "Playing recording…", "Жазба ойнатылуда…"),
        ["AudioError"] = ("Ошибка звука", "Audio error", "Дыбыс қатесі"),
        ["AudioNote"] = ("Если индикатор микрофона не двигается, проверьте «Параметры → Конфиденциальность → Микрофон»: должен быть включён доступ для классических приложений. Для проверки разъёма наушников подключите их и выберите в списке устройств.",
                         "If the microphone meter does not move, check Settings → Privacy → Microphone: access for desktop apps must be enabled. To test the headphone jack, plug headphones in and select them in the device list.",
                         "Микрофон индикаторы қозғалмаса, «Параметрлер → Құпиялылық → Микрофон» бөлімін тексеріңіз: классикалық қолданбаларға рұқсат қосылуы керек. Құлаққап ұясын тексеру үшін құлаққапты қосып, тізімнен таңдаңыз."),

        // Камеры
        ["CamerasSubtitle"] = ("Изображение, фокус и частота кадров", "Image, focus and frame rate", "Сурет, фокус және кадр жиілігі"),
        ["Camera"] = ("Камера", "Camera", "Камера"),
        ["CameraMode"] = ("Режим", "Mode", "Режим"),
        ["CameraStart"] = ("Включить камеру", "Start camera", "Камераны қосу"),
        ["CameraStop"] = ("Выключить", "Stop", "Өшіру"),
        ["CameraOpening"] = ("Подключаюсь к камере…", "Opening camera…", "Камераға қосылуда…"),
        ["CameraIdle"] = ("Нажмите «Включить камеру»", "Press “Start camera”", "«Камераны қосу» батырмасын басыңыз"),
        ["NoCameras"] = ("Камеры не найдены", "No cameras found", "Камералар табылмады"),
        ["CameraError"] = ("Не удалось открыть камеру", "Could not open the camera", "Камераны ашу мүмкін болмады"),
        ["CameraFpsFmt"] = ("Камера отдаёт {0} кадр/с · показано {1} кадр/с", "Camera delivers {0} fps · shown {1} fps", "Камера {0} кадр/с береді · {1} кадр/с көрсетілді"),
        ["CamerasNote"] = ("Проверьте резкость, цвета, отсутствие пятен и полос. В темноте частота кадров веб-камер ноутбуков обычно падает — это нормально. Если камера не открывается, проверьте «Параметры → Конфиденциальность → Камера» и не занята ли она другой программой.",
                           "Check sharpness, colors, and that there are no spots or stripes. In low light laptop webcams usually drop their frame rate — that is normal. If the camera does not open, check Settings → Privacy → Camera and whether another app is using it.",
                           "Анықтықты, түстерді және дақтар мен жолақтардың жоқтығын тексеріңіз. Қараңғыда ноутбук веб-камераларының кадр жиілігі әдетте төмендейді — бұл қалыпты. Камера ашылмаса, «Параметрлер → Құпиялылық → Камера» бөлімін және оны басқа бағдарлама пайдаланып тұрмағанын тексеріңіз."),

        // Производительность
        ["NavPerformance"] = ("Производительность", "Performance", "Өнімділік"),
        ["PerfSubtitle"] = ("Баллы процессора и скорость памяти", "CPU scores and memory speed", "Процессор ұпайлары және жад жылдамдығы"),
        ["PerfStart"] = ("Запустить тест", "Run benchmark", "Тестті бастау"),
        ["PerfStop"] = ("Остановить", "Stop", "Тоқтату"),
        ["PerfDone"] = ("Готово", "Done", "Дайын"),
        ["PerfCancelled"] = ("Тест остановлен", "Benchmark stopped", "Тест тоқтатылды"),
        ["PerfError"] = ("Ошибка теста", "Benchmark error", "Тест қатесі"),
        ["TileCpuSingle"] = ("Процессор: одно ядро", "CPU: single core", "Процессор: бір ядро"),
        ["TileCpuMulti"] = ("Процессор: все ядра", "CPU: all cores", "Процессор: барлық ядролар"),
        ["TileMemRead"] = ("Память: чтение", "Memory: read", "Жад: оқу"),
        ["TileMemLatency"] = ("Память: задержка", "Memory: latency", "Жад: кідіріс"),
        ["PointsUnit"] = ("баллов", "points", "ұпай"),
        ["UnitGBsLong"] = ("ГБ/с", "GB/s", "ГБ/с"),
        ["UnitNs"] = ("нс", "ns", "нс"),
        ["OneThread"] = ("1 поток", "1 thread", "1 ағын"),
        ["ThreadsFmt"] = ("{0} потоков", "{0} threads", "{0} ағын"),
        ["Scaling"] = ("Прирост", "Scaling", "Өсім"),
        ["TotalScore"] = ("Итог", "Overall", "Қорытынды"),
        ["CpuInteger"] = ("Целочисленные вычисления", "Integer math", "Бүтін сандар есептеулері"),
        ["CpuFloat"] = ("Плавающая точка", "Floating point", "Жылжымалы нүкте"),
        ["CpuSimd"] = ("Векторные (SIMD/AVX)", "Vector (SIMD/AVX)", "Векторлық (SIMD/AVX)"),
        ["CpuSort"] = ("Сортировка данных", "Data sorting", "Деректерді сұрыптау"),
        ["MemRead"] = ("Чтение", "Read", "Оқу"),
        ["MemWrite"] = ("Запись", "Write", "Жазу"),
        ["MemCopy"] = ("Копирование", "Copy", "Көшіру"),
        ["MemLatency"] = ("Задержка", "Latency", "Кідіріс"),
        ["MaxCpuTemp"] = ("Макс. температура процессора во время теста", "Max CPU temperature during the test", "Тест кезіндегі процессордың макс. температурасы"),
        ["MaxCpuPower"] = ("макс. мощность", "max power", "макс. қуат"),
        ["PerfNote"] = ("Тест занимает около минуты. Перед запуском закройте тяжёлые программы. Баллы пропорциональны скорости: вдвое больше баллов — вдвое быстрее. Шкала предварительная и будет откалибрована по эталонным системам для будущего рейтинга. Задержка памяти измеряется без больших страниц, поэтому она немного выше, чем в AIDA64.",
                        "The benchmark takes about a minute. Close heavy programs before running it. Points are proportional to speed: twice the points means twice as fast. The scale is preliminary and will be calibrated against reference systems for the upcoming rating. Memory latency is measured without large pages, so it is slightly higher than in AIDA64.",
                        "Тест шамамен бір минутқа созылады. Іске қоспас бұрын ауыр бағдарламаларды жабыңыз. Ұпайлар жылдамдыққа пропорционал: екі есе көп ұпай — екі есе жылдам. Шкала алдын ала және болашақ рейтинг үшін эталондық жүйелер бойынша калибрленеді. Жад кідірісі үлкен беттерсіз өлшенеді, сондықтан ол AIDA64-тегіден сәл жоғары."),

        // Рейтинг ProLoot
        ["RatingTitle"] = ("Рейтинг ProLoot", "ProLoot rating", "ProLoot рейтингі"),
        ["RatingDesc"] = ("Сравните свой компьютер с другими: результат CPU попадёт в общий рейтинг на pro-loot.store. Отправка — только по кнопке и с вашего согласия.",
                          "Compare your PC with others: the CPU result goes to the public rating on pro-loot.store. Sent only when you press the button and agree.",
                          "Компьютеріңізді басқалармен салыстырыңыз: CPU нәтижесі pro-loot.store сайтындағы жалпы рейтингке түседі. Тек батырма арқылы және сіздің келісіміңізбен жіберіледі."),
        ["RatingSend"] = ("Отправить результат в рейтинг ProLoot", "Submit result to ProLoot rating", "Нәтижені ProLoot рейтингіне жіберу"),
        ["RatingRetry"] = ("Повторить отправку", "Retry sending", "Қайта жіберу"),
        ["RatingOpen"] = ("Открыть результат", "Open result", "Нәтижені ашу"),
        ["RatingDelete"] = ("Удалить из рейтинга", "Remove from rating", "Рейтингтен жою"),
        ["RatingDeleteConfirm"] = ("Нажмите ещё раз, чтобы удалить", "Click again to remove", "Жою үшін тағы басыңыз"),
        ["RatingPage"] = ("Рейтинг на сайте", "Rating on the website", "Сайттағы рейтинг"),
        ["RatingNeedRun"] = ("Сначала выполните полный тест производительности — затем результат можно отправить.", "Run the full benchmark first, then you can submit the result.", "Алдымен толық өнімділік тестін орындаңыз, содан кейін нәтижені жіберуге болады."),
        ["RatingPreparing"] = ("Собираю сведения о компьютере…", "Collecting computer details…", "Компьютер туралы мәліметтер жиналуда…"),
        ["RatingConsentDeclined"] = ("Отправка отменена: без согласия ничего не отправляется.", "Cancelled: nothing is sent without consent.", "Жіберу тоқтатылды: келісімсіз ештеңе жіберілмейді."),
        ["RatingSending"] = ("Отправляю результат…", "Sending result…", "Нәтиже жіберілуде…"),
        ["RatingAccepted"] = ("Результат опубликован в рейтинге ProLoot.", "The result is published in the ProLoot rating.", "Нәтиже ProLoot рейтингінде жарияланды."),
        ["RatingPending"] = ("Результат сохранён и ожидает проверки.", "The result is saved and awaiting review.", "Нәтиже сақталды және тексеруді күтуде."),
        ["RatingRateLimited"] = ("Слишком много отправок за последний час. Попробуйте позже.", "Too many submissions in the last hour. Please try later.", "Соңғы сағатта тым көп жіберілді. Кейінірек қайталаңыз."),
        ["RatingNetwork"] = ("Не удалось связаться с сайтом. Проверьте интернет и нажмите «Повторить отправку».", "Could not reach the website. Check your connection and press “Retry sending”.", "Сайтқа қосылу мүмкін болмады. Интернетті тексеріп, «Қайта жіберу» батырмасын басыңыз."),
        ["RatingRejected"] = ("Сайт не принял результат", "The website rejected the result", "Сайт нәтижені қабылдамады"),
        ["RatingDeleted"] = ("Результат удалён из рейтинга.", "The result was removed from the rating.", "Нәтиже рейтингтен жойылды."),
        ["RatingDeleteFailed"] = ("Не удалось удалить результат", "Could not remove the result", "Нәтижені жою мүмкін болмады"),
        ["RatingLastFmt"] = ("Последняя отправка: {0}.", "Last submission: {0}.", "Соңғы жіберу: {0}."),
        ["ConsentTitle"] = ("Публикация результата", "Publish result", "Нәтижені жариялау"),
        ["ConsentIntro"] = ("На сайте pro-loot.store будут опубликованы конфигурация компьютера и результаты тестов. Проверьте, что уходит:",
                            "The computer configuration and test results will be published on pro-loot.store. Check what is sent:",
                            "pro-loot.store сайтында компьютер конфигурациясы мен тест нәтижелері жарияланады. Не жіберілетінін тексеріңіз:"),
        ["ConsentNever"] = ("Не отправляются: серийные номера, имя компьютера и пользователя, буквы разделов, список программ, сетевые адреса. Опубликованный результат можно удалить кнопкой «Удалить из рейтинга».",
                            "Never sent: serial numbers, computer and user names, drive letters, installed programs, network addresses. A published result can be removed with “Remove from rating”.",
                            "Жіберілмейді: сериялық нөмірлер, компьютер мен пайдаланушы аты, бөлім әріптері, бағдарламалар тізімі, желі мекенжайлары. Жарияланған нәтижені «Рейтингтен жою» батырмасымен жоюға болады."),
        ["ConsentShowJson"] = ("Показать полный JSON", "Show full JSON", "Толық JSON көрсету"),
        ["ConsentCheckbox"] = ("Я согласен на публикацию конфигурации компьютера и результатов тестов на сайте pro-loot.store", "I agree to publish my computer configuration and test results on pro-loot.store", "Компьютер конфигурациясы мен тест нәтижелерін pro-loot.store сайтында жариялауға келісемін"),
        ["ConsentSend"] = ("Отправить", "Submit", "Жіберу"),
        ["ConsentCancel"] = ("Отмена", "Cancel", "Болдырмау"),

        // Единицы
        ["UnitGB"] = ("ГБ", "GB", "ГБ"),
        ["UnitTB"] = ("ТБ", "TB", "ТБ"),
        ["UnitMB"] = ("МБ", "MB", "МБ"),
        ["UnitMHz"] = ("МГц", "MHz", "МГц"),
        ["UnitHz"] = ("Гц", "Hz", "Гц"),
        ["UnitMWh"] = ("мВт·ч", "mWh", "мВт·сағ"),
    };
}
