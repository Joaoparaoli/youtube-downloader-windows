using Xunit;

namespace YouTubeDownloader.Tests;

public sealed class DownloadRunnerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"YouTubeDownloader.Tests.{Guid.NewGuid():N}");

    [Fact]
    public void Process_probe_path_contains_a_runnable_build()
    {
        Assert.True(File.Exists(ProbePath()), $"Process probe was not found at '{ProbePath()}'.");
        Assert.True(File.Exists(Path.ChangeExtension(ProbePath(), ".dll")), $"Process probe assembly was not found beside '{ProbePath()}'.");
    }

    [Fact]
    public async Task RunAsync_passes_each_argument_and_reports_parsed_output()
    {
        Directory.CreateDirectory(_directory);
        var logPath = Path.Combine(_directory, "arguments.txt");
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", logPath);
        var updates = new List<DownloadProgress>();
        var paths = CreatePaths();

        await new DownloadRunner().RunAsync(
            DownloadMode.Video,
            "https://example.test/success?title=two words&x=1",
            paths,
            new RecordingProgress(updates),
            CancellationToken.None);

        var arguments = await File.ReadAllLinesAsync(logPath);
        Assert.Equal(YtDlpArguments.Build(DownloadMode.Video, "https://example.test/success?title=two words&x=1", paths), arguments);
        var update = Assert.Single(updates);
        Assert.Equal(42, update.Percent);
        Assert.Equal("[download]  42.5% of 10.00MiB", update.Status);
    }

    [Fact]
    public async Task RunAsync_throws_last_process_message_when_process_fails()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new DownloadRunner().RunAsync(
            DownloadMode.Audio,
            "https://example.test/error",
            CreatePaths(),
            new RecordingProgress([]),
            CancellationToken.None));

        Assert.Equal("probe failure", error.Message);
    }

    [Theory]
    [InlineData("yt-dlp.exe")]
    [InlineData("ffmpeg.exe")]
    [InlineData("ffprobe.exe")]
    [InlineData("deno.exe")]
    public async Task RunAsync_rejects_a_missing_packaged_dependency_before_starting_yt_dlp(string missingFileName)
    {
        Directory.CreateDirectory(_directory);
        var logPath = Path.Combine(_directory, "arguments.txt");
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", logPath);
        var paths = CreatePaths();
        var missingPath = missingFileName switch
        {
            "yt-dlp.exe" => paths.YtDlp,
            "ffmpeg.exe" => Path.Combine(paths.FfmpegDirectory, "ffmpeg.exe"),
            "ffprobe.exe" => paths.Ffprobe,
            "deno.exe" => paths.Deno,
            _ => throw new InvalidOperationException("Caso de teste desconhecido.")
        };
        File.Delete(missingPath);

        var error = await Assert.ThrowsAsync<FileNotFoundException>(() => new DownloadRunner().RunAsync(
            DownloadMode.Video,
            "https://example.test/success",
            paths,
            new RecordingProgress([]),
            CancellationToken.None));

        Assert.Equal(missingPath, error.FileName);
        Assert.False(File.Exists(logPath), "yt-dlp não deve iniciar quando uma dependência local está ausente.");
    }

    [Fact]
    public async Task Cancel_stops_the_active_process()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        var runner = new DownloadRunner();
        var run = runner.RunAsync(DownloadMode.Audio, "https://example.test/cancel", CreatePaths(), new RecordingProgress([]), CancellationToken.None);

        await WaitForFileAsync(Path.Combine(_directory, "arguments.txt"));
        runner.Cancel();

        await Assert.ThrowsAsync<InvalidOperationException>(() => run);
    }

    [Fact]
    public async Task RunAsync_drains_output_before_propagating_cancellation()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        using var cancellation = new CancellationTokenSource();
        var progress = new BlockingProgress();
        var run = new DownloadRunner().RunAsync(
            DownloadMode.Audio,
            "https://example.test/cancel",
            CreatePaths(),
            progress,
            cancellation.Token);

        await progress.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await Task.Delay(100);

        Assert.False(run.IsCompleted);

        progress.Release();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task CancelAsync_is_idempotent_when_the_process_exits_concurrently()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        var runner = new DownloadRunner();
        var run = runner.RunAsync(
            DownloadMode.Audio,
            "https://example.test/success",
            CreatePaths(),
            new RecordingProgress([]),
            CancellationToken.None);

        await WaitForFileAsync(Path.Combine(_directory, "arguments.txt"));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => runner.CancelAsync()));

        _ = await Record.ExceptionAsync(() => run);
    }

    [Fact]
    public async Task CancelAsync_requested_while_starting_is_applied_after_process_publication()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        var publicationBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePublication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new DownloadRunner(() =>
        {
            publicationBlocked.TrySetResult();
            releasePublication.Task.GetAwaiter().GetResult();
        });
        var run = Task.Run(() => runner.RunAsync(
            DownloadMode.Audio,
            "https://example.test/cancel",
            CreatePaths(),
            new RecordingProgress([]),
            CancellationToken.None));

        await publicationBlocked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var cancellation = runner.CancelAsync();

        Assert.False(cancellation.IsCompleted);
        releasePublication.TrySetResult();

        await cancellation;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run);
    }

    [Fact]
    public async Task CancelAsync_propagates_a_non_race_process_termination_failure()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        var publicationBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePublication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new DownloadRunner(
            () =>
            {
                publicationBlocked.TrySetResult();
                releasePublication.Task.GetAwaiter().GetResult();
            },
            _ => Task.FromException(new System.ComponentModel.Win32Exception(5)));
        var run = Task.Run(() => runner.RunAsync(
            DownloadMode.Audio,
            "https://example.test/success",
            CreatePaths(),
            new RecordingProgress([]),
            CancellationToken.None));

        await publicationBlocked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var cancellation = runner.CancelAsync();
        releasePublication.TrySetResult();

        var error = await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => cancellation);
        Assert.Equal(5, error.NativeErrorCode);
        await run;
    }

    [Fact]
    public async Task RunAsync_keeps_ownership_when_token_cancellation_cannot_terminate_the_process()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        using var cancellation = new CancellationTokenSource();
        var runner = new DownloadRunner(null, _ => Task.FromException(new System.ComponentModel.Win32Exception(5)));
        var paths = CreatePaths();
        var run = runner.RunAsync(
            DownloadMode.Audio,
            "https://example.test/slow",
            paths,
            new RecordingProgress([]),
            cancellation.Token);

        await WaitForFileAsync(Path.Combine(_directory, "arguments.txt"));
        cancellation.Cancel();

        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => run);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(
            DownloadMode.Audio,
            "https://example.test/success",
            paths,
            new RecordingProgress([]),
            CancellationToken.None));
        await WaitForFileUnlockedAsync(Path.Combine(Path.GetDirectoryName(paths.YtDlp)!, "YouTubeDownloader.ProcessProbe.dll"));
    }

    [Fact]
    public async Task CancelAsync_does_not_dispose_process_before_pending_cancellation_finishes()
    {
        Directory.CreateDirectory(_directory);
        using var environment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", Path.Combine(_directory, "arguments.txt"));
        var releaseCancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new DownloadRunner(null, async process =>
        {
            await releaseCancellation.Task;
            _ = process.HasExited;
        });
        var run = runner.RunAsync(
            DownloadMode.Audio,
            "https://example.test/slow",
            CreatePaths(),
            new RecordingProgress([]),
            CancellationToken.None);

        await WaitForFileAsync(Path.Combine(_directory, "arguments.txt"));
        var cancellation = runner.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(cancellation.IsCompleted);
        releaseCancellation.TrySetResult();
        await cancellation;
    }

    [Fact]
    public async Task CancelAsync_waits_for_the_owned_process_tree_and_redirected_output_to_finish()
    {
        Directory.CreateDirectory(_directory);
        var argumentLog = Path.Combine(_directory, "arguments.txt");
        var pidLog = Path.Combine(_directory, "pids.txt");
        using var argumentsEnvironment = new EnvironmentVariableScope("YTDLP_PROBE_LOG", argumentLog);
        using var pidsEnvironment = new EnvironmentVariableScope("YTDLP_PROBE_PID_LOG", pidLog);
        var progress = new BlockingProgress();
        var runner = new DownloadRunner();
        var run = runner.RunAsync(
            DownloadMode.Video,
            "https://example.test/tree",
            CreatePaths(),
            progress,
            CancellationToken.None);
        var processIds = await WaitForProcessTreeAsync(pidLog);
        await progress.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var cancellation = runner.CancelAsync();
        try
        {
            await Task.Delay(100);
            Assert.False(cancellation.IsCompleted);
        }
        finally
        {
            progress.Release();
        }

        await cancellation.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => run);
        Assert.All(processIds, processId => Assert.False(IsProcessAlive(processId), $"O processo {processId} permaneceu ativo."));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private AppPaths CreatePaths()
    {
        var toolsDirectory = Directory.CreateDirectory(Path.Combine(_directory, "tools")).FullName;
        var probeSource = ProbePath();
        var ytDlp = Path.Combine(toolsDirectory, "yt-dlp.exe");
        if (!File.Exists(ytDlp))
        {
            File.Copy(probeSource, ytDlp);
        }

        foreach (var sidecarSuffix in new[] { ".dll", ".deps.json", ".runtimeconfig.json" })
        {
            var sidecar = Path.Combine(
                Path.GetDirectoryName(probeSource)!,
                Path.GetFileNameWithoutExtension(probeSource) + sidecarSuffix);
            var isolatedSidecar = Path.Combine(toolsDirectory, Path.GetFileName(sidecar));
            if (!File.Exists(isolatedSidecar))
            {
                File.Copy(sidecar, isolatedSidecar);
            }
        }

        var ffmpegDirectory = Directory.CreateDirectory(Path.Combine(toolsDirectory, "ffmpeg")).FullName;
        var ffmpeg = Path.Combine(ffmpegDirectory, "ffmpeg.exe");
        var ffprobe = Path.Combine(ffmpegDirectory, "ffprobe.exe");
        var deno = Path.Combine(toolsDirectory, "deno", "deno.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(deno)!);
        File.WriteAllBytes(ffmpeg, []);
        File.WriteAllBytes(ffprobe, []);
        File.WriteAllBytes(deno, []);
        return new("root", "video", "audio", ytDlp, ffmpegDirectory, ffprobe, deno);
    }

    private static string ProbePath()
    {
        var testOutput = new DirectoryInfo(AppContext.BaseDirectory);
        var targetFramework = testOutput.Name;
        var configuration = testOutput.Parent?.Name
            ?? throw new InvalidOperationException("The test output directory does not include a build configuration.");

        return Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "YouTubeDownloader.ProcessProbe", "bin", configuration, targetFramework,
            "YouTubeDownloader.ProcessProbe.exe"));
    }

    private static async Task WaitForFileAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!File.Exists(path))
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private static async Task<int[]> WaitForProcessTreeAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (File.Exists(path))
            {
                try
                {
                    var lines = await File.ReadAllLinesAsync(path, timeout.Token);
                    if (lines.Length == 2)
                    {
                        return lines.Select(line => int.Parse(line[(line.IndexOf('=') + 1)..])).ToArray();
                    }
                }
                catch (IOException)
                {
                    // O filho está anexando sua linha; tente novamente após o arquivo fechar.
                }
            }

            await Task.Delay(20, timeout.Token);
        }
    }

    private static async Task WaitForFileUnlockedAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            try
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return;
            }
            catch (IOException)
            {
                await Task.Delay(20, timeout.Token);
            }
        }
    }

    private static bool IsProcessAlive(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private sealed class EnvironmentVariableScope : IDisposable
    {
        private readonly string _name;
        private readonly string? _previous;

        public EnvironmentVariableScope(string name, string value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }

    private sealed class RecordingProgress(List<DownloadProgress> updates) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => updates.Add(value);
    }

    private sealed class BlockingProgress : IProgress<DownloadProgress>
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Started => _started;

        public void Report(DownloadProgress value)
        {
            _started.TrySetResult();
            _release.Task.GetAwaiter().GetResult();
        }

        public void Release() => _release.TrySetResult();
    }
}
