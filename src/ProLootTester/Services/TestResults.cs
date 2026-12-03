namespace ProLootTester.Services;

public enum TestOutcome { NotRun, Passed, Failed }

/// <summary>Отметки пользователя по ручным тестам (пригодятся для итогового отчёта).</summary>
public static class TestResults
{
    private static readonly Dictionary<string, TestOutcome> Results = [];

    public static event Action? Changed;

    public static TestOutcome Get(string testId) =>
        Results.TryGetValue(testId, out var r) ? r : TestOutcome.NotRun;

    public static void Set(string testId, TestOutcome outcome)
    {
        Results[testId] = outcome;
        Changed?.Invoke();
    }

    public static IReadOnlyDictionary<string, TestOutcome> All => Results;
}
