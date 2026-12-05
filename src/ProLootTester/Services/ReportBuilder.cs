using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProLootTester.Localization;
using ProLootTester.Pages;

namespace ProLootTester.Services;

/// <summary>
/// Общий отчёт о системе в одном HTML-файле: читается в любом браузере, печатается,
/// а внутри лежат все данные в машиночитаемом JSON (блок #proloot-report) для диагностики.
/// </summary>
public static class ReportBuilder
{
    private static readonly (string Id, string Key)[] Checks =
    [
        ("display.colors", "TestColors"), ("display.gradients", "TestGradients"), ("display.motion", "TestMotion"),
        ("keyboard", "NavKeyboard"), ("audio.speakers", "ChkSpeakers"), ("audio.mic", "ChkMic"), ("cameras", "NavCameras"),
        ("mouse", "NavMouse"), ("touchpad", "ChkTouchpad"), ("touchscreen", "ChkTouchscreen"), ("pen", "ChkPen"), ("gamepad", "NavGamepad"),
    ];

    public static string DefaultFileName()
    {
        var host = new string(Environment.MachineName.Where(ch => char.IsLetterOrDigit(ch) || ch == '-').ToArray());
        return $"ProLoot-report-{host}-{DateTime.Now:yyyy-MM-dd-HHmm}.html";
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    /// <summary>Собрать отчёт (WMI и датчики — долго, вызывать не из UI-потока).</summary>
    public static string Build(string language)
    {
        var c = CultureInfo.CurrentCulture;
        var now = DateTimeOffset.Now;
        var sections = SystemInfoService.Collect();
        var disks = StorageService.Collect();
        var sensors = SensorService.Instance.IsOpen ? SensorService.Instance.Read() : [];
        var battery = BatteryService.Read();
        var batteryRun = BatteryService.Load();
        var system = SystemSnapshot.Collect(disks);
        system["bios"] = RunInfo.Bios();
        system["security"] = new JsonObject { ["vbs"] = RunInfo.VbsEnabled() };
        var cpuName = system["cpu"]?["name"]?.GetValue<string>() ?? "";
        var model = system["device"]?["model"]?.GetValue<string>() ?? system["device"]?["motherboard"]?.GetValue<string>() ?? Environment.MachineName;

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"").Append(E(language)).Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append("<title>").Append(E($"{Loc.T("RepTitle")} — {model} — {now:dd.MM.yyyy HH:mm}")).Append("</title><style>").Append(Css).Append("</style></head><body><main>");

        // Шапка
        sb.Append("<header><div class=\"brand\">PRO<span>LOOT</span> TESTER</div><h1>").Append(E(Loc.T("RepTitle"))).Append("<span>.</span></h1>");
        sb.Append("<p class=\"lead\">").Append(E(model)).Append(cpuName.Length > 0 ? " · " + E(cpuName) : "").Append("</p>");
        sb.Append("<p class=\"meta\">").Append(E($"{now.LocalDateTime.ToString("f", c)} · ProLoot Tester {RatingService.AppVersion} · {Environment.MachineName}")).Append("</p></header>");

        // Сводка
        var summary = new List<(string, string, string)>();
        foreach (var d in disks)
        {
            var (verdict, _) = d.Evaluate();
            summary.Add(($"{Loc.T("RepDisk")}: {d.Name}", Fmt.HealthText(verdict), Cls(verdict)));
        }
        if (battery.Present && battery.HealthPct is double hp)
            summary.Add((Loc.T("BatHealth"), $"{hp:0} %", hp >= 80 ? "good" : hp >= 60 ? "warn" : "bad"));
        if (StressResults.Last is { } st)
            summary.Add(($"{Loc.T("NavStress")}: {st.ModeTitle}", st.Verdict, st.Stable ? "good" : "warn"));
        if (StressResults.InterruptedText != null)
            summary.Add((Loc.T("RepInterrupted"), Loc.T("StressVerdictBad"), "bad"));
        if (PerfResults.Vram is { } vr)
            summary.Add((Loc.T("VramTest"), vr.Passed ? Loc.T("HealthGood") : string.Format(Loc.T("VramBadFmt"), vr.Errors, vr.TestedMb), vr.Passed ? "good" : "bad"));
        foreach (var (id, key) in Checks)
            if (TestResults.Get(id) is var o && o != TestOutcome.NotRun)
                summary.Add((Loc.T(key), Loc.T(o == TestOutcome.Passed ? "ResultOk" : "ResultBad"), o == TestOutcome.Passed ? "good" : "bad"));
        if (summary.Count > 0)
        {
            sb.Append("<section><h2>").Append(E(Loc.T("RepSummary"))).Append("</h2><div class=\"chips\">");
            foreach (var (label, value, cls) in summary)
                sb.Append("<div class=\"chip ").Append(cls).Append("\"><small>").Append(E(label)).Append("</small><b>").Append(E(value)).Append("</b></div>");
            sb.Append("</div>");
            if (StressResults.InterruptedText is { } crash) sb.Append("<p class=\"alert\">").Append(E(crash)).Append("</p>");
            sb.Append("</section>");
        }

        // Система
        sb.Append("<section><h2>").Append(E(Loc.T("NavSystem"))).Append("</h2><div class=\"grid\">");
        foreach (var sec in sections)
        {
            sb.Append("<div class=\"card\"><h3>").Append(E(Loc.T(sec.TitleKey))).Append("</h3><table>");
            foreach (var row in sec.Rows)
            {
                if (row.IsHeader) { sb.Append("<tr><th colspan=\"2\" class=\"sub\">").Append(E(row.Value())).Append("</th></tr>"); continue; }
                sb.Append("<tr><td>").Append(E(Loc.T(row.LabelKey!))).Append("</td><td>");
                if (row.Health != Health.None) sb.Append("<span class=\"tag ").Append(Cls(row.Health)).Append("\">").Append(E(row.Value())).Append("</span>");
                else sb.Append(E(row.Value()));
                sb.Append("</td></tr>");
            }
            sb.Append("</table></div>");
        }
        sb.Append("</div></section>");

        // Накопители
        sb.Append("<section><h2>").Append(E(Loc.T("NavStorage"))).Append("</h2><div class=\"grid\">");
        foreach (var d in disks)
        {
            var (verdict, reasons) = d.Evaluate();
            sb.Append("<div class=\"card\"><h3>").Append(E(d.Name)).Append(" <span class=\"tag ").Append(Cls(verdict)).Append("\">").Append(E(Fmt.HealthText(verdict))).Append("</span></h3><table>");
            Row(sb, Loc.T("Type"), $"{(d.IsSsd ? Loc.T("DiskSsd") : d.MediaType == 3 ? Loc.T("DiskHdd") : Loc.T("Unknown"))} · {d.Bus}");
            if (d.Link is { } link) Row(sb, Loc.T("Interface"), link.Text(Loc.T("LinkSupports")) + (link.Degraded ? " · " + Loc.T("LinkSlower") : ""));
            Row(sb, Loc.T("Capacity"), Fmt.DiskSize(d.Size));
            if (d.Volumes.Count > 0) Row(sb, Loc.T("RepVolumes"), string.Join(", ", d.Volumes));
            Row(sb, Loc.T("SerialNumber"), d.Serial);
            Row(sb, Loc.T("Firmware"), d.Firmware);
            if (d.Life is double life) Row(sb, Loc.T("RepLife"), $"{life:0} %");
            if ((d.LiveTemperature ?? d.Temperature) is double t) Row(sb, Loc.T("RepTemp"), $"{t:0} °C");
            if (d.DataWrittenGb is double w) Row(sb, Loc.T("RepWritten"), $"{w / 1000:0.00} {Loc.T("UnitTB")}");
            if (d.DataReadGb is double rd) Row(sb, Loc.T("RepRead"), $"{rd / 1000:0.00} {Loc.T("UnitTB")}");
            if (d.PowerOnHours is double h && h > 0) Row(sb, Loc.T("RepHours"), $"{h:N0} {Loc.T("UnitHours")}");
            if ((d.ReadErrorsUncorrected ?? 0) + (d.WriteErrorsUncorrected ?? 0) > 0)
                Row(sb, Loc.T("RepErrors"), $"{d.ReadErrorsUncorrected ?? 0:0} / {d.WriteErrorsUncorrected ?? 0:0}");
            foreach (var r in reasons) Row(sb, Loc.T("StressAttention"), Loc.T(r));
            sb.Append("</table></div>");
        }
        sb.Append("</div></section>");

        // Производительность
        if (PerfResults.CpuMulti != null || PerfResults.Gpu != null || PerfResults.Disk != null)
        {
            sb.Append("<section><h2>").Append(E(Loc.T("NavPerformance"))).Append("</h2><div class=\"grid\">");
            if (PerfResults.Cpu is { } cpuRes)
            {
                sb.Append("<div class=\"card\"><h3>").Append(E(Loc.T("SecCpu"))).Append("</h3><table>");
                Row(sb, Loc.T("TileCpuSingle"), $"{PerfResults.CpuSingle:N0}");
                Row(sb, Loc.T("TileCpuMulti"), $"{PerfResults.CpuMulti:N0}");
                foreach (var r in cpuRes) Row(sb, Loc.T(r.Key), $"{r.SingleScore:N0} / {r.MultiScore:N0}");
                if (PerfResults.MaxCpuTemp is float mt) Row(sb, Loc.T("StressCpuMax"), $"{mt:0} °C · {PerfResults.MaxCpuPower:0} {Loc.T("UnitW")}");
                sb.Append("</table></div>");
            }
            if (PerfResults.Memory is { } mem)
            {
                sb.Append("<div class=\"card\"><h3>").Append(E(Loc.T("SecRam"))).Append("</h3><table>");
                Row(sb, Loc.T("MemRead"), $"{mem.ReadGBs:0.0} {Loc.T("UnitGBsLong")}");
                Row(sb, Loc.T("MemWrite"), $"{mem.WriteGBs:0.0} {Loc.T("UnitGBsLong")}");
                Row(sb, Loc.T("MemCopy"), $"{mem.CopyGBs:0.0} {Loc.T("UnitGBsLong")}");
                Row(sb, Loc.T("MemLatency"), $"{mem.LatencyNs:0.0} {Loc.T("UnitNs")}");
                sb.Append("</table></div>");
            }
            if (PerfResults.Gpu is { } g)
            {
                sb.Append("<div class=\"card\"><h3>").Append(E(g.Adapter.Name)).Append("</h3><table>");
                Row(sb, Loc.T("TotalScore"), $"{g.Score:N0}");
                foreach (var t in g.Subtests) Row(sb, Loc.T("Gpu_" + t.Id), $"{t.Value:0.00} {t.Unit} · {t.Score:N0}");
                if (PerfResults.GpuLink is { } gl) Row(sb, Loc.T("PcieBus"), $"{gl.Text(Loc.T("LinkSupports"))} {Loc.T("LinkUnderLoad")}");
                if (PerfResults.MaxGpuTemp is float gt) Row(sb, Loc.T("StressGpuMax"), $"{gt:0} °C · {PerfResults.MaxGpuPower:0} {Loc.T("UnitW")}");
                if (PerfResults.Vram is { } v)
                    Row(sb, Loc.T("VramTest"), v.Passed ? string.Format(Loc.T("VramOkFmt"), v.TestedMb, v.Passes) : string.Format(Loc.T("VramBadFmt"), v.Errors, v.TestedMb));
                sb.Append("</table></div>");
            }
            if (PerfResults.Disk is { } dr)
            {
                sb.Append("<div class=\"card\"><h3>").Append(E(dr.DiskModel ?? Loc.T("SecDiskPerf"))).Append("</h3><table>");
                sb.Append("<tr><th></th><th>").Append(E(Loc.T("BenchRead"))).Append("</th><th>").Append(E(Loc.T("BenchWrite"))).Append("</th></tr>");
                for (int i = 0; i < DiskBenchmark.Tests.Length; i++)
                    sb.Append("<tr><td>").Append(E(DiskBenchmark.Tests[i].Id)).Append("</td><td>").Append(E(Mbs(dr.Results[i, 0]))).Append("</td><td>").Append(E(Mbs(dr.Results[i, 1]))).Append("</td></tr>");
                sb.Append("</table></div>");
            }
            sb.Append("</div></section>");
        }

        // Стресс-тест
        if (StressResults.Last is { } s)
        {
            sb.Append("<section><h2>").Append(E($"{Loc.T("NavStress")}: {s.ModeTitle}")).Append("</h2><div class=\"card\"><p class=\"verdict ").Append(s.Stable ? "good" : "warn").Append("\">").Append(E(s.Verdict)).Append("</p><table>");
            foreach (var (label, value) in s.Rows) Row(sb, label, value);
            sb.Append("</table></div></section>");
        }

        // Батарея
        if (battery.Present)
        {
            sb.Append("<section><h2>").Append(E(Loc.T("NavBattery"))).Append("</h2><div class=\"grid\"><div class=\"card\"><table>");
            Row(sb, Loc.T("Name"), battery.Name);
            Row(sb, Loc.T("Manufacturer"), battery.Manufacturer);
            if (battery.DesignMWh is double dm) Row(sb, Loc.T("DesignCapacity"), $"{dm:N0} {Loc.T("UnitMWh")}");
            if (battery.FullMWh is double fm) Row(sb, Loc.T("FullCapacity"), $"{fm:N0} {Loc.T("UnitMWh")}");
            if (battery.HealthPct is double bh) Row(sb, Loc.T("BatHealth"), $"{bh:0} %");
            if (battery.Cycles is int cy) Row(sb, Loc.T("Cycles"), cy.ToString(c));
            if (battery.ChargePct is double cp) Row(sb, Loc.T("Charge"), $"{cp:0} %");
            sb.Append("</table></div>");
            if (batteryRun is { } br)
            {
                sb.Append("<div class=\"card\"><h3>").Append(E(Loc.T("BatTest"))).Append("</h3><table>");
                Row(sb, Loc.T("BatProfile"), Loc.T(br.Profile));
                if (br.RuntimeFullMin is double rf) Row(sb, Loc.T("BatRuntimeFull"), "≈ " + UI.Widgets.Minutes(rf));
                if (br.RuntimeNewMin is double rn) Row(sb, Loc.T("BatRuntimeNew"), "≈ " + UI.Widgets.Minutes(rn));
                Row(sb, Loc.T("BatPowerAvg"), $"{br.AvgW:0.0} {Loc.T("UnitW")}");
                Row(sb, Loc.T("BatMeasured"), $"{UI.Widgets.Minutes(br.DurationMin)} · {br.StartPct:0} % → {br.EndPct:0} %");
                Row(sb, Loc.T("BatTestedAt"), br.StartedAt.LocalDateTime.ToString("g", c));
                sb.Append("</table></div>");
            }
            sb.Append("</div></section>");
        }

        // Устройства ввода
        if (Input.InputResults.Any)
        {
            sb.Append("<section><h2>").Append(E(Loc.T("RepInput"))).Append("</h2><div class=\"card\"><table>");
            foreach (var (label, value) in InputRows()) Row(sb, label, value);
            sb.Append("</table></div></section>");
        }

        // Ручные проверки
        sb.Append("<section><h2>").Append(E(Loc.T("RepChecks"))).Append("</h2><div class=\"card\"><table>");
        foreach (var (id, key) in Checks)
        {
            var o = TestResults.Get(id);
            sb.Append("<tr><td>").Append(E(Loc.T(key))).Append("</td><td><span class=\"tag ").Append(o == TestOutcome.Passed ? "good" : o == TestOutcome.Failed ? "bad" : "none").Append("\">")
              .Append(E(Loc.T(o == TestOutcome.Passed ? "ResultOk" : o == TestOutcome.Failed ? "ResultBad" : "RepNotRun"))).Append("</span></td></tr>");
        }
        sb.Append("</table></div></section>");

        // Датчики
        if (sensors.Count > 0)
        {
            sb.Append("<section><h2>").Append(E(Loc.T("NavSensors"))).Append("</h2><p class=\"meta\">").Append(E(Loc.T("RepSensorsNote"))).Append("</p><div class=\"grid\">");
            foreach (var hw in sensors)
            {
                var list = hw.Sensors.Where(x => x.Value != null && x.Type is not SensorType.Throughput).ToList();
                if (list.Count == 0) continue;
                sb.Append("<div class=\"card\"><h3>").Append(E(hw.Name)).Append("</h3><table><tr><th></th><th>").Append(E(Loc.T("RepNow"))).Append("</th><th>").Append(E(Loc.T("RepMin"))).Append("</th><th>").Append(E(Loc.T("RepMax"))).Append("</th></tr>");
                foreach (var x in list)
                    sb.Append("<tr><td>").Append(E(SensorNames.Translate(x.Name))).Append("</td><td>").Append(E(SensorsPage.Format(x.Type, x.Value)))
                      .Append("</td><td>").Append(E(SensorsPage.Format(x.Type, x.Min))).Append("</td><td>").Append(E(SensorsPage.Format(x.Type, x.Max))).Append("</td></tr>");
                sb.Append("</table></div>");
            }
            sb.Append("</div></section>");
        }

        // Данные для программ
        var data = new JsonObject
        {
            ["schema"] = "proloot.report",
            ["schema_version"] = "1.0",
            ["created_at"] = now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            ["app"] = new JsonObject { ["name"] = "ProLoot Tester", ["version"] = RatingService.AppVersion, ["language"] = language },
            ["system"] = system,
            ["performance"] = PerfJson(),
            ["stress"] = StressResults.Last is { } ss ? new JsonObject
            {
                ["mode"] = ss.Mode,
                ["finished_at"] = ss.FinishedAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
                ["duration_s"] = Math.Round(ss.Seconds),
                ["stable"] = ss.Stable,
                ["findings"] = new JsonArray(ss.Findings.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray()),
                ["rows"] = new JsonArray(ss.Rows.Select(r => (JsonNode?)new JsonObject { ["label"] = r.Label, ["value"] = r.Value }).ToArray()),
            } : null,
            ["stress_interrupted"] = StressResults.Interrupted is { } it ? new JsonObject { ["mode"] = it.Mode, ["started_at"] = it.At.ToString("O") } : null,
            ["battery"] = battery.Present ? JsonSerializer.SerializeToNode(battery) : null,
            ["battery_test"] = batteryRun != null ? JsonSerializer.SerializeToNode(batteryRun) : null,
            ["input"] = Input.InputResults.Any ? new JsonObject(InputRows().Select(r => new KeyValuePair<string, JsonNode?>(r.Label, r.Value))) : null,
            ["checks"] = new JsonObject(Checks.Select(k => new KeyValuePair<string, JsonNode?>(k.Id, TestResults.Get(k.Id) switch
            {
                TestOutcome.Passed => "passed", TestOutcome.Failed => "failed", _ => "not_run",
            }))),
            ["sensors"] = new JsonArray(sensors.Select(hw => (JsonNode?)new JsonObject
            {
                ["hardware"] = hw.Name,
                ["type"] = hw.Type.ToString(),
                ["sensors"] = new JsonArray(hw.Sensors.Where(x => x.Value != null).Select(x => (JsonNode?)new JsonObject
                {
                    ["name"] = x.Name, ["type"] = x.Type.ToString(), ["value"] = Round(x.Value), ["min"] = Round(x.Min), ["max"] = Round(x.Max),
                }).ToArray()),
            }).ToArray()),
        };
        var json = data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("</", "<\\/");
        sb.Append("<section><h2>").Append(E(Loc.T("RepData"))).Append("</h2><p class=\"meta\">").Append(E(Loc.T("RepDataNote"))).Append("</p>");
        sb.Append("<details><summary>JSON</summary><pre>").Append(E(json)).Append("</pre></details></section>");
        sb.Append("<script type=\"application/json\" id=\"proloot-report\">").Append(json).Append("</script>");
        sb.Append("<footer>").Append(E(Loc.T("RepFooter"))).Append(" · pro-loot.store · vk.ru/proloot</footer></main></body></html>");
        return sb.ToString();
    }

    private static double? Round(float? v) => v is float f && float.IsFinite(f) ? Math.Round(f, 3) : null;

    private static JsonObject? PerfJson()
    {
        if (PerfResults.CpuMulti == null && PerfResults.Gpu == null && PerfResults.Disk == null) return null;
        var o = new JsonObject
        {
            ["cpu_single"] = PerfResults.CpuSingle is double s ? Math.Round(s) : null,
            ["cpu_multi"] = PerfResults.CpuMulti is double m ? Math.Round(m) : null,
            ["cpu_max_temp_c"] = PerfResults.MaxCpuTemp,
            ["cpu_max_power_w"] = PerfResults.MaxCpuPower,
        };
        if (PerfResults.Memory is { } mem)
            o["memory"] = new JsonObject { ["read_gbs"] = mem.ReadGBs, ["write_gbs"] = mem.WriteGBs, ["copy_gbs"] = mem.CopyGBs, ["latency_ns"] = mem.LatencyNs };
        if (PerfResults.Gpu is { } g)
            o["gpu"] = new JsonObject
            {
                ["adapter"] = g.Adapter.Name,
                ["score"] = Math.Round(g.Score),
                ["subtests"] = new JsonArray(g.Subtests.Select(t => (JsonNode?)new JsonObject { ["id"] = t.Id, ["value"] = t.Value, ["unit"] = t.Unit, ["score"] = Math.Round(t.Score) }).ToArray()),
                ["pcie_under_load"] = PerfResults.GpuLink?.ToJson(),
                ["vram_errors"] = PerfResults.Vram?.Errors,
            };
        if (PerfResults.Disk is { } d)
        {
            var modes = new JsonObject();
            for (int i = 0; i < DiskBenchmark.Tests.Length; i++)
                modes[DiskBenchmark.Tests[i].Id] = new JsonObject { ["read_mbs"] = d.Results[i, 0]?.MBps, ["write_mbs"] = d.Results[i, 1]?.MBps };
            o["storage"] = new JsonObject { ["disk"] = d.DiskModel, ["link"] = PerfResults.DiskLink?.ToJson(), ["modes"] = modes };
        }
        return o;
    }

    private static string Mbs(BenchMeasure? m) => m == null ? "—" : $"{m.MBps.ToString(m.MBps >= 100 ? "N0" : "N2", CultureInfo.CurrentCulture)} {Loc.T("UnitMBs")}";

    private static void Row(StringBuilder sb, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        sb.Append("<tr><td>").Append(E(label)).Append("</td><td>").Append(E(value)).Append("</td></tr>");
    }

    private static string Cls(Health h) => h switch { Health.Good => "good", Health.Warn => "warn", Health.Bad => "bad", _ => "none" };

    private const string Css = """
        :root{color-scheme:dark}*{box-sizing:border-box}body{margin:0;background:#101014;color:#f5f4f7;font:15px/1.5 "Segoe UI",Arial,sans-serif}
        main{max-width:1180px;margin:0 auto;padding:36px 28px 60px}header{padding:28px 30px;border-radius:22px;border:1px solid #3a2f4b;background:linear-gradient(140deg,#231a30,#16141c);margin-bottom:26px}
        .brand{font-weight:900;letter-spacing:.06em;font-size:14px;color:#c3a6db}.brand span{color:#f1dc39}h1{font-size:40px;margin:8px 0 6px;letter-spacing:-.03em}h1 span{color:#f1dc39}
        .lead{font-size:18px;margin:0;color:#e5e1ec}.meta{color:#a49cb1;font-size:13px;margin:6px 0 0}h2{font-size:22px;margin:30px 0 12px}h3{font-size:15px;margin:0 0 10px;color:#fff}
        .grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(340px,1fr));gap:14px}.card{background:#19181f;border:1px solid #302d3a;border-radius:14px;padding:16px 18px;break-inside:avoid}
        table{width:100%;border-collapse:collapse;font-size:13.5px}td,th{padding:5px 6px;border-top:1px solid #29262f;text-align:left;vertical-align:top}tr:first-child td,tr:first-child th{border-top:0}
        td:first-child{color:#b7afc3;width:46%}th{color:#9a93a8;font-weight:600;font-size:12px}th.sub{color:#c3a6db;padding-top:12px}
        .tag{display:inline-block;padding:1px 8px;border-radius:6px;font-weight:650;font-size:12.5px}.good{color:#4ade80;background:rgba(74,222,128,.13)}.warn{color:#f5a524;background:rgba(245,165,36,.13)}.bad{color:#f2555a;background:rgba(242,85,90,.13)}.none{color:#a49cb1;background:rgba(164,156,177,.12)}
        .chips{display:flex;flex-wrap:wrap;gap:10px}.chip{padding:10px 14px;border-radius:12px;min-width:180px}.chip small{display:block;color:#cfc9d8;font-size:12px}.chip b{font-size:15px}
        .alert{padding:12px 16px;border-radius:12px;background:rgba(242,85,90,.12);color:#ff9b9f;border:1px solid rgba(242,85,90,.4)}.verdict{font-weight:700;font-size:16px;padding:8px 12px;border-radius:10px;display:inline-block;margin:0 0 10px}
        details{background:#19181f;border:1px solid #302d3a;border-radius:12px;padding:10px 14px}pre{white-space:pre-wrap;word-break:break-all;font-size:12px;color:#cfc9d8;max-height:520px;overflow:auto}
        footer{margin-top:40px;color:#7d7689;font-size:12px;text-align:center}
        @media print{body{background:#fff;color:#000}header,.card,details{background:#fff;border-color:#ccc}td:first-child,.meta,.lead{color:#333}h3,h1{color:#000}details{display:none}}
        """;

    /// <summary>Замеры мыши, тачпада, сенсорного экрана, пера и геймпада.</summary>
    private static List<(string Label, string Value)> InputRows()
    {
        var r = Input.InputResults.Clicks;
        var rows = new List<(string, string)>();
        string hz = Loc.T("UnitHz");
        if (r.Count > 0)
            rows.Add((Loc.T("NavMouse"), string.Join(", ", r.Select(kv => $"{Loc.T("MouseBtn_" + kv.Key)}: {kv.Value}"))));
        if (r.Count > 0) rows.Add((Loc.T("MouseChatter"), Input.InputResults.Chatter.ToString()));
        if (Input.InputResults.DoubleClicks > 0) rows.Add((Loc.T("MouseDoubleClicks"), Input.InputResults.DoubleClicks.ToString()));
        if (Input.InputResults.WheelUp + Input.InputResults.WheelDown > 0)
            rows.Add((Loc.T("MouseWheelTitle"), $"↑ {Input.InputResults.WheelUp} · ↓ {Input.InputResults.WheelDown} · {Loc.T("MouseWheelRev")}: {Input.InputResults.WheelReversals}"));
        if (Input.InputResults.PollPeakHz is double ph)
            rows.Add((Loc.T("MouseRatePeak"), $"{Input.InputResults.PollTypicalHz ?? ph:0} {hz} (max {ph:0} {hz})"));
        if (Input.InputResults.MaxSpeed is double ms)
            rows.Add((Loc.T("MouseSpeedPeak"), Input.InputResults.MaxSpeedInIps ? $"{ms:0} IPS" : $"{ms:0} px/s"));
        if (Input.InputResults.MaxSpeed != null)
            rows.Add((Loc.T("MouseSpinOuts"), Input.InputResults.SpinOuts.ToString() +
                (Input.InputResults.SpinOutSpeed is double sp ? (Input.InputResults.MaxSpeedInIps ? $" ({sp:0} IPS)" : $" ({sp:0} px/s)") : "")));
        if (Input.InputResults.JitterEvents is int j) rows.Add((Loc.T("MouseLinesTitle"), j.ToString()));
        if (Input.InputResults.DpiMeasured is double dpi)
            rows.Add((Loc.T("MouseDpiTitle"), $"{dpi:0} / {Input.InputResults.DpiClaimed:0} DPI"));
        if (Input.InputResults.TouchpadGestures.Count > 0)
            rows.Add((Loc.T("TouchpadTitle"), string.Join(", ", Input.InputResults.TouchpadGestures.Select(g => Loc.T("Gesture_" + g)))));
        if (Input.InputResults.TouchCoveragePct is double cov) rows.Add((Loc.T("TouchCoverage"), $"{cov:0.#} %"));
        if (Input.InputResults.TouchMaxPoints > 0) rows.Add((Loc.T("TouchMulti"), Input.InputResults.TouchMaxPoints.ToString()));
        if (Input.InputResults.TouchAccuracyPx is double acc) rows.Add((Loc.T("TouchAccuracy"), $"{acc:0.0} px"));
        if (Input.InputResults.PenSeen) rows.Add((Loc.T("PenTest"), $"{Input.InputResults.PenMaxPressure * 100:0} %"));
        if (Input.InputResults.GamepadName is string pad)
        {
            rows.Add((Loc.T("NavGamepad"), $"{pad} · {Input.InputResults.GamepadButtonsTested}/{Input.InputResults.GamepadButtonsTotal}"));
            if (Input.InputResults.LeftDrift is double ld)
                rows.Add((Loc.T("PadSticks"), string.Format(Loc.T("PadDriftFmt"), ld, Input.InputResults.RightDrift ?? 0)));
        }
        return rows;
    }
}
