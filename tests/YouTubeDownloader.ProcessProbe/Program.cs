using System.Diagnostics;

if (args is ["--tree-child"])
{
    var childPidLog = Environment.GetEnvironmentVariable("YTDLP_PROBE_PID_LOG")
        ?? throw new InvalidOperationException("YTDLP_PROBE_PID_LOG is required for a tree child.");
    await File.AppendAllTextAsync(childPidLog, $"child={Environment.ProcessId}{Environment.NewLine}");
    await Task.Delay(Timeout.InfiniteTimeSpan);
    return;
}

var logPath = Environment.GetEnvironmentVariable("YTDLP_PROBE_LOG")
    ?? throw new InvalidOperationException("YTDLP_PROBE_LOG is required.");

await File.WriteAllLinesAsync(logPath, args);

var url = args[^1];
Console.WriteLine("[download]  42.5% of 10.00MiB");

if (url == "https://example.test/error")
{
    await Console.Error.WriteLineAsync("probe failure");
    Environment.ExitCode = 7;
}
else if (url == "https://example.test/cancel")
{
    await Task.Delay(Timeout.InfiniteTimeSpan);
}
else if (url == "https://example.test/slow")
{
    await Task.Delay(TimeSpan.FromSeconds(2));
}
else if (url == "https://example.test/tree")
{
    var pidLog = Environment.GetEnvironmentVariable("YTDLP_PROBE_PID_LOG")
        ?? throw new InvalidOperationException("YTDLP_PROBE_PID_LOG is required for a process tree.");
    await File.WriteAllTextAsync(pidLog, $"parent={Environment.ProcessId}{Environment.NewLine}");
    using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--tree-child")
    {
        UseShellExecute = false,
        CreateNoWindow = true
    }) ?? throw new InvalidOperationException("The probe child could not be started.");
    await Task.Delay(Timeout.InfiniteTimeSpan);
}
