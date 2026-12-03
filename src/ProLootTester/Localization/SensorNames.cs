using System.Text.RegularExpressions;

namespace ProLootTester.Localization;

/// <summary>
/// Перевод типовых названий датчиков LibreHardwareMonitor.
/// Неизвестные и сугубо технические названия (D3D, Tctl/Tdie) остаются как есть.
/// </summary>
public static class SensorNames
{
    private static readonly (Regex Pattern, string Ru, string Kk)[] Rules =
    [
        // Процессор
        (R(@"^CPU Core #(\d+)$"), "Ядро #$1", "Ядро #$1"),
        (R(@"^Core #(\d+)$"), "Ядро #$1", "Ядро #$1"),
        (R(@"^Core #(\d+) \(Effective\)$"), "Ядро #$1 (эффективная)", "Ядро #$1 (тиімді)"),
        (R(@"^Cores \(Average\)$"), "Ядра (среднее)", "Ядролар (орташа)"),
        (R(@"^Cores \(Average Effective\)$"), "Ядра (средняя эффективная)", "Ядролар (орташа тиімді)"),
        (R(@"^CPU Total$"), "Общая загрузка", "Жалпы жүктеме"),
        (R(@"^CPU Core Max$"), "Самое загруженное ядро", "Ең жүктелген ядро"),
        (R(@"^(CPU )?Package$"), "Весь процессор", "Бүкіл процессор"),
        (R(@"^Core Max$"), "Самое горячее ядро", "Ең ыстық ядро"),
        (R(@"^Core Average$"), "Среднее по ядрам", "Ядролар бойынша орташа"),
        (R(@"^Bus Speed$"), "Частота шины", "Шина жиілігі"),
        (R(@"^Cores$"), "Ядра", "Ядролар"),
        (R(@"^SoC$"), "Система на кристалле (SoC)", "Кристалдағы жүйе (SoC)"),

        // Видеокарта
        (R(@"^GPU Core$"), "Графическое ядро", "Графикалық ядро"),
        (R(@"^GPU Hot Spot$"), "Самая горячая точка", "Ең ыстық нүкте"),
        (R(@"^GPU Memory Junction$"), "Чипы видеопамяти", "Бейнежад чиптері"),
        (R(@"^GPU Memory$"), "Видеопамять", "Бейнежад"),
        (R(@"^GPU Memory Total$"), "Видеопамять: всего", "Бейнежад: барлығы"),
        (R(@"^GPU Memory Used$"), "Видеопамять: занято", "Бейнежад: пайдаланылған"),
        (R(@"^GPU Memory Free$"), "Видеопамять: свободно", "Бейнежад: бос"),
        (R(@"^GPU Memory Controller$"), "Контроллер памяти", "Жад контроллері"),
        (R(@"^GPU Video Engine$"), "Видеодвижок", "Бейне қозғалтқышы"),
        (R(@"^GPU Bus$"), "Шина PCIe", "PCIe шинасы"),
        (R(@"^GPU Package$"), "Вся видеокарта", "Бүкіл бейнекарта"),
        (R(@"^GPU Board Power$"), "Мощность платы", "Плата қуаты"),
        (R(@"^GPU Shader$"), "Шейдерные блоки", "Шейдер блоктары"),
        (R(@"^GPU Fan( \d+)?$"), "Вентилятор$1", "Желдеткіш$1"),
        (R(@"^GPU PCIe Rx$"), "PCIe: приём", "PCIe: қабылдау"),
        (R(@"^GPU PCIe Tx$"), "PCIe: передача", "PCIe: жіберу"),

        // Память
        (R(@"^Memory$"), "Загрузка памяти", "Жад жүктемесі"),
        (R(@"^Memory Used$"), "Занято", "Пайдаланылған"),
        (R(@"^Memory Available$"), "Свободно", "Бос"),
        (R(@"^Virtual Memory$"), "Загрузка виртуальной памяти", "Виртуалды жад жүктемесі"),
        (R(@"^Virtual Memory Used$"), "Виртуальная: занято", "Виртуалды: пайдаланылған"),
        (R(@"^Virtual Memory Available$"), "Виртуальная: свободно", "Виртуалды: бос"),

        // Материнская плата
        (R(@"^Fan #(\d+)$"), "Вентилятор #$1", "Желдеткіш #$1"),
        (R(@"^CPU Fan$"), "Вентилятор процессора", "Процессор желдеткіші"),
        (R(@"^System Fan #?(\d+)$"), "Корпусный вентилятор #$1", "Корпус желдеткіші #$1"),
        (R(@"^Pump Fan$"), "Помпа", "Сорғы"),
        (R(@"^Temperature #(\d+)$"), "Температура #$1", "Температура #$1"),
        (R(@"^System$"), "Система", "Жүйе"),
        (R(@"^Chipset$"), "Чипсет", "Чипсет"),
        (R(@"^Motherboard$"), "Материнская плата", "Аналық плата"),

        // Накопители
        (R(@"^(Composite )?Temperature$"), "Температура", "Температура"),
        (R(@"^Temperature (\d+)$"), "Температура $1", "Температура $1"),
        (R(@"^Data Read$"), "Прочитано за всё время", "Барлық уақытта оқылған"),
        (R(@"^Data Written$"), "Записано за всё время", "Барлық уақытта жазылған"),
        (R(@"^Read Rate$"), "Скорость чтения", "Оқу жылдамдығы"),
        (R(@"^Write Rate$"), "Скорость записи", "Жазу жылдамдығы"),
        (R(@"^Read Activity$"), "Активность чтения", "Оқу белсенділігі"),
        (R(@"^Write Activity$"), "Активность записи", "Жазу белсенділігі"),
        (R(@"^Total Activity$"), "Общая активность", "Жалпы белсенділік"),
        (R(@"^Used Space$"), "Занято места", "Пайдаланылған орын"),
        (R(@"^Available Spare$"), "Резерв ячеек", "Қосалқы ұяшықтар"),
        (R(@"^Available Spare Threshold$"), "Порог резерва ячеек", "Қосалқы ұяшықтар шегі"),
        (R(@"^Percentage Used$"), "Износ", "Тозу"),
        (R(@"^Remaining Life$"), "Остаток ресурса", "Қалған ресурс"),
        (R(@"^Critical Temperature$"), "Критическая температура (порог)", "Сыни температура (шегі)"),
        (R(@"^Warning Temperature$"), "Температура предупреждения (порог)", "Ескерту температурасы (шегі)"),

        // Батарея
        (R(@"^Charge Level$"), "Уровень заряда", "Заряд деңгейі"),
        (R(@"^Degradation Level$"), "Износ", "Тозу"),
        (R(@"^Designed Capacity$"), "Заводская ёмкость", "Зауыттық сыйымдылық"),
        (R(@"^Full Charged Capacity$"), "Полная ёмкость сейчас", "Қазіргі толық сыйымдылық"),
        (R(@"^Remaining Capacity$"), "Остаток заряда", "Қалған заряд"),
        (R(@"^Charge Rate$"), "Скорость зарядки", "Зарядтау жылдамдығы"),
        (R(@"^Discharge Rate$"), "Скорость разрядки", "Разрядтау жылдамдығы"),
        (R(@"^Charge/Discharge Rate$"), "Скорость заряда/разряда", "Заряд/разряд жылдамдығы"),
        (R(@"^Voltage$"), "Напряжение", "Кернеу"),
        (R(@"^Current$"), "Ток", "Ток"),
        (R(@"^Remaining Time \(Estimated\)$"), "Осталось работы (оценка)", "Қалған жұмыс уақыты (шамамен)"),
    ];

    private static Regex R(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Translate(string name)
    {
        if (Loc.Lang == "en") return name;
        foreach (var (pattern, ru, kk) in Rules)
            if (pattern.IsMatch(name))
                return pattern.Replace(name, Loc.Lang == "kk" ? kk : ru);
        return name;
    }

    /// <summary>Пороговые значения из прошивки — это не замеры.</summary>
    public static bool IsThreshold(string name) =>
        name.Contains("Critical", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Threshold", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Limit", StringComparison.OrdinalIgnoreCase);
}
