using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProLootTester.Services;

public enum SubmitState { Accepted, PendingReview, Rejected, RateLimited, NetworkError, Deleted }

/// <summary>Сохранённый локально ответ сервера по одной отправке.</summary>
public sealed class Submission
{
    public string RunId { get; set; } = "";
    public string? Id { get; set; }
    public string? Url { get; set; }
    public string? Status { get; set; }
    public string? DeleteToken { get; set; }
    public double? Percentile { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public bool Deleted { get; set; }
}

public sealed record SubmitOutcome(SubmitState State, Submission? Submission, string? Error);

/// <summary>Одна метрика сравнения: ваш результат и медиана других с тем же компонентом.</summary>
public sealed record CompareMetric(string Key, double? Yours, double? Others);

/// <summary>Компонент (процессор, видеокарта, память, накопитель) и его сравнение с другими.</summary>
public sealed record CompareComponent(string Kind, string Model, int Samples, double? Percentile, List<CompareMetric> Metrics);

/// <summary>Всё, что намерено за один полный прогон «Производительности».</summary>
public sealed record PerfRunData(
    string RunId,
    DateTimeOffset FinishedAt,
    double DurationSeconds,
    IReadOnlyList<CpuResult> Cpu,
    double? CpuSingle,
    double? CpuMulti,
    int ThreadsUsed,
    float? MaxCpuTemp,
    float? MaxCpuPower,
    float? MaxCpuClock,
    MemoryResult? Memory,
    GpuResult? Gpu,
    VramTestResult? Vram,
    float? MaxGpuTemp,
    float? MaxGpuPower,
    float? MaxGpuClock,
    DiskRun? Disk,
    double? IdleCpuLoad,
    string? PowerSource,
    string? PowerPlan,
    bool SensorsAvailable,
    BusLink? GpuLink = null);

/// <summary>
/// Отправка результата в рейтинг ProLoot (POST /api/bench/results) и удаление.
/// Повтор после ошибки отправляет тот же run_id и неизменный JSON.
/// </summary>
public static class RatingService
{
    public const string Endpoint = "https://pro-loot.store/api/bench/results";
    public const string RatingPage = "https://pro-loot.store/important/system-rating";

    private static readonly HttpClient Http = CreateClient();

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProLootTester");

    private static string SubmissionsFolder => Path.Combine(Folder, "submissions");

    public static string AppVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ProLootTester", AppVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    // ---------- Идентификаторы ----------

    /// <summary>Постоянный случайный UUID установки (не вычисляется из железа).</summary>
    public static string InstallId
    {
        get
        {
            var path = Path.Combine(Folder, "install_id");
            try
            {
                if (File.Exists(path))
                {
                    var saved = File.ReadAllText(path).Trim().ToLowerInvariant();
                    if (Guid.TryParse(saved, out _)) return saved;
                }
                Directory.CreateDirectory(Folder);
                var id = Guid.NewGuid().ToString("D").ToLowerInvariant();
                File.WriteAllText(path, id);
                return id;
            }
            catch
            {
                return Guid.NewGuid().ToString("D").ToLowerInvariant();
            }
        }
    }

    public static string NewRunId() => Guid.NewGuid().ToString("D").ToLowerInvariant();

    // ---------- Формирование JSON ----------

    private static readonly (string Key, string Id)[] CpuIds =
    [
        ("CpuInteger", "integer"), ("CpuFloat", "float"), ("CpuSimd", "simd"), ("CpuSort", "sort"),
    ];

    /// <summary>Можно ли отправлять: сервер требует все четыре подтеста cpu-1.</summary>
    public static bool HasCompleteCpu(IReadOnlyList<CpuResult>? cpu) =>
        cpu != null && CpuIds.All(x => cpu.Any(c => c.Key == x.Key && c.SingleScore > 0 && c.MultiScore > 0));

    public static string BuildPayload(PerfRunData d, List<DiskHealth>? disks,
        IReadOnlyDictionary<string, TestOutcome> checks, string language)
    {
        var system = SystemSnapshot.Collect(disks);
        system["bios"] = RunInfo.Bios();
        system["security"] = new JsonObject { ["vbs"] = RunInfo.VbsEnabled() };
        var cpu = d.Cpu;
        var single = d.CpuSingle;
        var multi = d.CpuMulti;
        var memory = d.Memory;
        var diskRun = d.Disk;

        var subtests = new JsonArray();
        foreach (var (key, id) in CpuIds)
        {
            var r = cpu.First(c => c.Key == key);
            subtests.Add(new JsonObject
            {
                ["id"] = id,
                ["single"] = Math.Round(r.SingleScore),
                ["multi"] = Math.Round(r.MultiScore),
            });
        }

        JsonObject? thermal = d.MaxCpuTemp == null && d.MaxCpuPower == null && d.MaxCpuClock == null ? null : new JsonObject
        {
            ["max_temp_c"] = d.MaxCpuTemp is float t ? Math.Round(t) : null,
            ["max_power_w"] = d.MaxCpuPower is float p ? Math.Round(p) : null,
            ["max_clock_mhz"] = d.MaxCpuClock is float f ? Math.Round(f) : null,
        };

        var results = new JsonObject
        {
            ["cpu"] = new JsonObject
            {
                ["single"] = single is double s ? Math.Round(s) : null,
                ["multi"] = multi is double m ? Math.Round(m) : null,
                ["scaling"] = single is double s2 && multi is double m2 && s2 > 0 ? Math.Round(m2 / s2, 2) : null,
                ["threads_used"] = d.ThreadsUsed,
                ["subtests"] = subtests,
                ["thermal"] = thermal,
            },
            ["memory"] = memory == null ? null : new JsonObject
            {
                ["read_gbs"] = Math.Round(memory.ReadGBs, 1),
                ["write_gbs"] = Math.Round(memory.WriteGBs, 1),
                ["copy_gbs"] = Math.Round(memory.CopyGBs, 1),
                ["latency_ns"] = Math.Round(memory.LatencyNs, 1),
            },
            ["storage"] = StorageResults(system["storage"]!.AsArray(), diskRun),
            ["gpu"] = GpuJson(d),
        };

        var checksJson = new JsonObject();
        foreach (var id in new[] { "display.colors", "display.gradients", "display.motion", "keyboard", "audio.speakers", "audio.mic", "cameras" })
        {
            var outcome = checks.TryGetValue(id, out var o) ? o : TestOutcome.NotRun;
            checksJson[id] = outcome switch { TestOutcome.Passed => "passed", TestOutcome.Failed => "failed", _ => "not_run" };
        }

        var root = new JsonObject
        {
            ["schema"] = "proloot.bench.result",
            ["schema_version"] = "1.1",
            ["run_id"] = d.RunId,
            ["created_at"] = d.FinishedAt.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["app"] = new JsonObject
            {
                ["name"] = "ProLoot Tester",
                ["version"] = AppVersion,
                ["platform"] = OperatingSystem.IsWindows() ? (Environment.Is64BitProcess ? "windows-x64" : "windows-x86") : Platform.Posix.RuntimePlatform,
                ["language"] = language,
            },
            ["methodology"] = new JsonObject
            {
                ["cpu"] = PerfBenchmark.CpuMethodology,
                ["memory"] = memory == null ? null : PerfBenchmark.MemoryMethodology,
                ["storage"] = diskRun == null ? null : DiskBenchmark.Methodology,
                ["gpu"] = d.Gpu == null ? null : GpuBenchmark.Methodology,
            },
            ["client"] = new JsonObject
            {
                ["install_id"] = InstallId,
                ["consent"] = true,
                ["is_admin"] = SensorService.IsAdmin,
            },
            ["run"] = new JsonObject
            {
                ["duration_s"] = Math.Round(d.DurationSeconds),
                ["idle_cpu_load_pct"] = d.IdleCpuLoad,
                ["power_source"] = d.PowerSource,
                ["power_plan"] = d.PowerPlan,
                ["sensors_available"] = d.SensorsAvailable,
            },
            ["system"] = system,
            ["results"] = results,
            ["checks"] = checksJson,
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static JsonObject? GpuJson(PerfRunData d)
    {
        if (d.Gpu == null) return null;
        var subtests = new JsonArray();
        foreach (var sub in d.Gpu.Subtests)
            subtests.Add(new JsonObject
            {
                ["id"] = sub.Id,
                ["value"] = Math.Round(sub.Value, 2),
                ["unit"] = sub.Unit,
                ["score"] = Math.Round(sub.Score),
            });
        return new JsonObject
        {
            ["adapter"] = new JsonObject
            {
                ["name"] = d.Gpu.Adapter.Name,
                ["vendor_id"] = $"0x{d.Gpu.Adapter.VendorId:x4}",
                ["vram_mb"] = (long)(d.Gpu.Adapter.DedicatedBytes >> 20),
                ["pcie_under_load"] = d.GpuLink?.ToJson(),
            },
            ["score"] = Math.Round(d.Gpu.Score),
            ["subtests"] = subtests,
            ["thermal"] = d.MaxGpuTemp == null && d.MaxGpuPower == null && d.MaxGpuClock == null ? null : new JsonObject
            {
                ["max_temp_c"] = d.MaxGpuTemp is float t ? Math.Round(t) : null,
                ["max_power_w"] = d.MaxGpuPower is float p ? Math.Round(p) : null,
                ["max_core_clock_mhz"] = d.MaxGpuClock is float c ? Math.Round(c) : null,
            },
            ["vram_test"] = d.Vram == null ? null : new JsonObject
            {
                ["passed"] = d.Vram.Passed,
                ["tested_mb"] = d.Vram.TestedMb,
                ["errors"] = d.Vram.Errors,
                ["passes"] = d.Vram.Passes,
            },
        };
    }

    private static readonly string[] ModeIds = ["seq1m_q8t1", "seq1m_q1t1", "rnd4k_q32t1", "rnd4k_q1t1", "rnd4k_q32t16"];

    private static JsonArray StorageResults(JsonArray systemStorage, DiskRun? run)
    {
        var list = new JsonArray();
        if (run == null) return list;

        // Ссылка на диск в блоке system: по модели, без букв разделов.
        string? diskRef = null;
        foreach (var node in systemStorage)
            if (run.DiskModel != null && node?["model"]?.GetValue<string>() == run.DiskModel)
                diskRef = node["ref"]!.GetValue<string>();
        if (diskRef == null) return list;

        var modes = new JsonObject();
        for (int i = 0; i < DiskBenchmark.Tests.Length && i < ModeIds.Length; i++)
        {
            var read = run.Results[i, 0];
            var write = run.Results[i, 1];
            if (read == null || write == null) return list; // только полный прогон
            var mode = new JsonObject
            {
                ["read_mbs"] = Math.Round(read.MBps, 2),
                ["write_mbs"] = Math.Round(write.MBps, 2),
            };
            if (DiskBenchmark.Tests[i].Random)
            {
                mode["read_iops"] = Math.Round(read.Iops);
                mode["write_iops"] = Math.Round(write.Iops);
                mode["read_latency_us"] = Math.Round(read.LatencyUs);
                mode["write_latency_us"] = Math.Round(write.LatencyUs);
            }
            modes[ModeIds[i]] = mode;
        }

        list.Add(new JsonObject
        {
            ["disk_ref"] = diskRef,
            ["file_size_mib"] = run.FileSizeMiB,
            ["modes"] = modes,
        });
        return list;
    }

    // ---------- Отправка и удаление ----------

    public static async Task<SubmitOutcome> SubmitAsync(string runId, string payload, CancellationToken ct = default)
    {
        HttpResponseMessage response;
        try
        {
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            response = await Http.PostAsync(Endpoint, content, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new SubmitOutcome(SubmitState.NetworkError, null, ex.Message);
        }

        using (response)
        {
            var body = await SafeReadAsync(response, ct);
            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK)
            {
                var submission = ParseSubmission(runId, body);
                if (submission == null)
                    return new SubmitOutcome(SubmitState.Rejected, null, "Unexpected server response");
                Save(submission);
                var state = string.Equals(submission.Status, "pending_review", StringComparison.OrdinalIgnoreCase)
                    ? SubmitState.PendingReview
                    : SubmitState.Accepted;
                return new SubmitOutcome(state, submission, null);
            }

            var error = ErrorText(body) ?? $"HTTP {(int)response.StatusCode}";
            if ((int)response.StatusCode == 429) return new SubmitOutcome(SubmitState.RateLimited, null, error);
            if ((int)response.StatusCode >= 500) return new SubmitOutcome(SubmitState.NetworkError, null, error);
            return new SubmitOutcome(SubmitState.Rejected, null, error);
        }
    }

    public static async Task<SubmitOutcome> DeleteAsync(Submission submission, CancellationToken ct = default)
    {
        if (submission.Id == null || submission.DeleteToken == null)
            return new SubmitOutcome(SubmitState.Rejected, submission, "No delete token");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Endpoint}/{Uri.EscapeDataString(submission.Id)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", submission.DeleteToken);
            using var response = await Http.SendAsync(request, ct);
            var body = await SafeReadAsync(response, ct);
            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound)
            {
                submission.Deleted = true;
                Save(submission);
                return new SubmitOutcome(SubmitState.Deleted, submission, null);
            }
            var error = ErrorText(body) ?? $"HTTP {(int)response.StatusCode}";
            return new SubmitOutcome((int)response.StatusCode == 429 ? SubmitState.RateLimited : SubmitState.Rejected, submission, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new SubmitOutcome(SubmitState.NetworkError, submission, ex.Message);
        }
    }

    /// <summary>
    /// Сравнение результата с другими по каждому компоненту:
    /// GET /api/bench/results/{id}/compare. Если сайт ещё не поддерживает — null.
    /// </summary>
    public static async Task<List<CompareComponent>?> CompareAsync(string id, CancellationToken ct = default)
    {
        try
        {
            using var response = await Http.GetAsync($"{Endpoint}/{Uri.EscapeDataString(id)}/compare", ct);
            if (!response.IsSuccessStatusCode) return null;
            var node = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
            var list = new List<CompareComponent>();
            foreach (var c in node?["components"]?.AsArray() ?? new JsonArray())
            {
                if (c == null) continue;
                var metrics = new List<CompareMetric>();
                foreach (var m in c["metrics"]?.AsArray() ?? new JsonArray())
                {
                    if (m?["key"]?.GetValue<string>() is not string key) continue;
                    metrics.Add(new CompareMetric(key, Num(m["yours"]), Num(m["others"])));
                }
                list.Add(new CompareComponent(
                    c["kind"]?.GetValue<string>() ?? "",
                    c["model"]?.GetValue<string>() ?? "",
                    (int)(Num(c["samples"]) ?? 0),
                    Num(c["percentile"]),
                    metrics));
            }
            return list;
        }
        catch { return null; }
    }

    private static double? Num(JsonNode? n)
    {
        try { return n?.GetValue<double>(); }
        catch { return null; }
    }

    private static async Task<string> SafeReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadAsStringAsync(ct); }
        catch { return ""; }
    }

    private static string? ErrorText(string body)
    {
        try
        {
            var node = JsonNode.Parse(body);
            return node?["error"]?.GetValue<string>();
        }
        catch { return null; }
    }

    private static Submission? ParseSubmission(string runId, string body)
    {
        try
        {
            var node = JsonNode.Parse(body);
            if (node == null) return null;
            double? percentile = null;
            try { percentile = node["ranking"]?["percentile"]?.GetValue<double>(); } catch { /* null */ }
            return new Submission
            {
                RunId = runId,
                Id = node["id"]?.GetValue<string>(),
                Url = node["url"]?.GetValue<string>(),
                Status = node["status"]?.GetValue<string>(),
                DeleteToken = node["delete_token"]?.GetValue<string>(),
                Percentile = percentile,
                SubmittedAt = DateTimeOffset.Now,
            };
        }
        catch { return null; }
    }

    // ---------- Локальное хранение (в папке пользователя, токен не публикуется) ----------

    private static void Save(Submission s)
    {
        try
        {
            Directory.CreateDirectory(SubmissionsFolder);
            File.WriteAllText(Path.Combine(SubmissionsFolder, $"{s.RunId}.json"),
                JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* не критично */ }
    }

    /// <summary>Последняя сохранённая отправка (для кнопок «Открыть» и «Удалить» после перезапуска).</summary>
    public static Submission? LoadLatest()
    {
        try
        {
            if (!Directory.Exists(SubmissionsFolder)) return null;
            return Directory.GetFiles(SubmissionsFolder, "*.json")
                .Select(f =>
                {
                    try { return JsonSerializer.Deserialize<Submission>(File.ReadAllText(f)); }
                    catch { return null; }
                })
                .Where(s => s != null)
                .OrderByDescending(s => s!.SubmittedAt)
                .FirstOrDefault();
        }
        catch { return null; }
    }
}
