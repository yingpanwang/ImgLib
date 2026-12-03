namespace ImgLib.AotSmoke;

/// <summary>断言失败时抛出，用于在步骤内快速中断并记录明确原因。</summary>
internal sealed class SmokeAssertionException : Exception
{
    public SmokeAssertionException(string message) : base(message) { }
}

/// <summary>
/// 极简断言与步骤编排器：每步独立捕获异常并输出 [PASS]/[FAIL]，
/// 全部步骤执行结束后按失败数量返回非零退出码。
/// </summary>
internal sealed class SmokeRunner
{
    private readonly List<string> _failures = new();
    private int _stepNumber;

    /// <summary>执行一个命名步骤；捕获异常记录为失败但继续后续步骤，便于一次收集多个问题。</summary>
    public async Task StepAsync(string name, Func<Task> action)
    {
        _stepNumber++;
        Console.WriteLine();
        Console.WriteLine($"--- 步骤 {_stepNumber}：{name} ---");
        try
        {
            await action().ConfigureAwait(false);
            Console.WriteLine($"[PASS] 步骤 {_stepNumber}：{name}");
        }
        catch (SmokeAssertionException ex)
        {
            _failures.Add($"步骤 {_stepNumber}（{name}）：{ex.Message}");
            Console.WriteLine($"[FAIL] 步骤 {_stepNumber}：{name} -> {ex.Message}");
        }
        catch (Exception ex)
        {
            _failures.Add($"步骤 {_stepNumber}（{name}）：{ex.GetType().Name}: {ex.Message}");
            Console.WriteLine($"[FAIL] 步骤 {_stepNumber}：{name} -> {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex);
        }
    }

    /// <summary>断言条件必须为真，否则抛出带说明的断言异常。</summary>
    public static void Require(bool condition, string message)
    {
        if (!condition)
            throw new SmokeAssertionException(message);
    }

    /// <summary>断言字符串非空。</summary>
    public static void RequireNotEmpty(string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new SmokeAssertionException(message);
    }

    /// <summary>输出汇总并返回进程退出码（0 表示全部通过）。</summary>
    public int Finish()
    {
        Console.WriteLine();
        Console.WriteLine("========== Smoke 汇总 ==========");
        if (_failures.Count == 0)
        {
            Console.WriteLine("全部步骤通过。");
            return 0;
        }

        Console.WriteLine($"存在 {_failures.Count} 个失败步骤：");
        foreach (string failure in _failures)
            Console.WriteLine("  - " + failure);
        return 1;
    }
}
