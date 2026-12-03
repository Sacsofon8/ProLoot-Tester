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

        // Единицы
        ["UnitGB"] = ("ГБ", "GB", "ГБ"),
        ["UnitTB"] = ("ТБ", "TB", "ТБ"),
        ["UnitMB"] = ("МБ", "MB", "МБ"),
        ["UnitMHz"] = ("МГц", "MHz", "МГц"),
        ["UnitHz"] = ("Гц", "Hz", "Гц"),
        ["UnitMWh"] = ("мВт·ч", "mWh", "мВт·сағ"),
    };
}
