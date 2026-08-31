using System.Diagnostics;

namespace YouTubeDownloader;

internal sealed class DownloadRunner
{
    private readonly object _processLock = new();
    private readonly Action? _afterProcessStarted;
    private readonly Func<Process, Task>? _customProcessTermination;
    private ActiveDownload? _activeDownload;
    private bool _isStarting;
    private bool _cancelRequestedWhileStarting;
    private TaskCompletionSource<Task>? _cancellationAfterStart;

    public DownloadRunner() : this(null, null) { }

    internal DownloadRunner(Action afterProcessStarted) : this(afterProcessStarted, null) { }

    internal DownloadRunner(Action? afterProcessStarted, Func<Process, Task>? terminateProcessTree)
    {
        _afterProcessStarted = afterProcessStarted;
        _customProcessTermination = terminateProcessTree;
    }

    public async Task RunAsync(
        DownloadMode mode,
        string url,
        AppPaths paths,
        IProgress<DownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        ValidateDependencies(paths);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_processLock)
        {
            if (_isStarting || _activeDownload is not null)
            {
                throw new InvalidOperationException("Já existe um download em execução.");
            }

            _isStarting = true;
            _cancellationAfterStart = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        var process = new Process { StartInfo = CreateStartInfo(mode, url, paths) };
        WindowsProcessJob? job = null;
        ActiveDownload? activeDownload = null;
        Task<List<string>>? standardOutput = null;
        Task<List<string>>? standardError = null;
        var processStarted = false;
        var lifecycleDrained = false;
        var cancellationRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellationRegistration = cancellationToken.Register(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            cancellationRequested);

        try
        {
            job = new WindowsProcessJob();
            process.Start();
            processStarted = true;
            job.Assign(process);
            _afterProcessStarted?.Invoke();

            activeDownload = new(process, job);
            TaskCompletionSource<Task>? startingCancellation;
            var cancelAfterPublication = false;
            lock (_processLock)
            {
                _isStarting = false;
                _activeDownload = activeDownload;
                cancelAfterPublication = _cancelRequestedWhileStarting;
                _cancelRequestedWhileStarting = false;
                startingCancellation = _cancellationAfterStart;
                _cancellationAfterStart = null;
            }

            if (cancelAfterPublication)
            {
                startingCancellation!.TrySetResult(CancelActiveDownloadAsync(activeDownload));
            }
            else
            {
                startingCancellation!.TrySetResult(Task.CompletedTask);
            }

            standardOutput = ReadOutputAsync(process.StandardOutput, progress);
            standardError = ReadOutputAsync(process.StandardError, progress);

            var processExit = process.WaitForExitAsync();
            Task? tokenTermination = null;
            if (cancellationToken.IsCancellationRequested ||
                await Task.WhenAny(processExit, cancellationRequested.Task).ConfigureAwait(false) == cancellationRequested.Task)
            {
                tokenTermination = RequestTermination(activeDownload);
                await tokenTermination.ConfigureAwait(false);
            }

            await processExit.ConfigureAwait(false);
            await job.WaitForEmptyAsync().ConfigureAwait(false);
            var output = await standardOutput.ConfigureAwait(false);
            var error = await standardError.ConfigureAwait(false);
            lifecycleDrained = true;

            if (cancellationToken.IsCancellationRequested)
            {
                if (tokenTermination is not null)
                {
                    await tokenTermination.ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
            }

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(error.LastOrDefault() ?? output.LastOrDefault() ?? $"yt-dlp encerrou com código {process.ExitCode}.");
            }
        }
        catch (Exception exception) when (activeDownload is null)
        {
            FailStartingCancellation(exception);
            throw;
        }
        finally
        {
            if (activeDownload is not null)
            {
                if (lifecycleDrained)
                {
                    CompleteActiveDownload(activeDownload);
                }
                else
                {
                    ObserveOwnedTreeUntilDrained(activeDownload, standardOutput, standardError);
                }
            }
            else
            {
                ClearStartingState();
                job?.Dispose();
                if (processStarted)
                {
                    TryWaitForExit(process);
                }

                process.Dispose();
            }
        }
    }

    public void Cancel() => ObserveFailure(CancelAsync());

    public Task CancelAsync()
    {
        ActiveDownload? activeDownload;
        lock (_processLock)
        {
            if (_isStarting)
            {
                _cancelRequestedWhileStarting = true;
                return AwaitPublishedCancellationAsync(_cancellationAfterStart!.Task);
            }

            activeDownload = _activeDownload;
        }

        return activeDownload is null ? Task.CompletedTask : CancelActiveDownloadAsync(activeDownload);
    }

    private Task CancelActiveDownloadAsync(ActiveDownload activeDownload)
    {
        var termination = RequestTermination(activeDownload);
        lock (_processLock)
        {
            return activeDownload.CancellationTask ??=
                AwaitTerminationAndDrainAsync(termination, activeDownload.Drained.Task);
        }
    }

    private Task RequestTermination(ActiveDownload activeDownload)
    {
        TaskCompletionSource? completion = null;
        lock (_processLock)
        {
            if (activeDownload.TerminationTask is not null)
            {
                return activeDownload.TerminationTask;
            }

            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            activeDownload.TerminationTask = completion.Task;
        }

        try
        {
            var termination = _customProcessTermination is null
                ? activeDownload.Job.TerminateAsync()
                : _customProcessTermination(activeDownload.Process);
            ObserveFailure(CompleteTerminationAsync(completion, termination));
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }

        return completion.Task;
    }

    private void CompleteActiveDownload(ActiveDownload activeDownload)
    {
        activeDownload.Drained.TrySetResult();
        var disposeNow = false;
        var releaseAfterTermination = false;
        lock (_processLock)
        {
            if (!ReferenceEquals(_activeDownload, activeDownload))
            {
                return;
            }

            if (activeDownload.TerminationTask is { IsCompleted: false })
            {
                if (!activeDownload.ReleaseScheduled)
                {
                    activeDownload.ReleaseScheduled = true;
                    releaseAfterTermination = true;
                }
            }
            else
            {
                _activeDownload = null;
                disposeNow = true;
            }
        }

        if (releaseAfterTermination)
        {
            ObserveFailure(ReleaseAfterTerminationAsync(activeDownload));
        }
        else if (disposeNow)
        {
            activeDownload.Dispose();
        }
    }

    private async Task ReleaseAfterTerminationAsync(ActiveDownload activeDownload)
    {
        try
        {
            await activeDownload.TerminationTask!.ConfigureAwait(false);
        }
        catch
        {
            // A falha continua observável por CancelAsync.
        }

        var dispose = false;
        lock (_processLock)
        {
            if (ReferenceEquals(_activeDownload, activeDownload))
            {
                _activeDownload = null;
                dispose = true;
            }
        }

        if (dispose)
        {
            activeDownload.Dispose();
        }
    }

    private void ObserveOwnedTreeUntilDrained(
        ActiveDownload activeDownload,
        Task<List<string>>? standardOutput,
        Task<List<string>>? standardError) =>
        ObserveFailure(DrainOwnedTreeAsync(activeDownload, standardOutput, standardError));

    private async Task DrainOwnedTreeAsync(
        ActiveDownload activeDownload,
        Task<List<string>>? standardOutput,
        Task<List<string>>? standardError)
    {
        try
        {
            await activeDownload.Process.WaitForExitAsync().ConfigureAwait(false);
            await activeDownload.Job.WaitForEmptyAsync().ConfigureAwait(false);
            if (standardOutput is not null && standardError is not null)
            {
                try
                {
                    await Task.WhenAll(standardOutput, standardError).ConfigureAwait(false);
                }
                catch
                {
                    // A exceção original já foi entregue por RunAsync.
                }
            }
        }
        finally
        {
            CompleteActiveDownload(activeDownload);
        }
    }

    private void FailStartingCancellation(Exception exception)
    {
        TaskCompletionSource<Task>? startingCancellation;
        lock (_processLock)
        {
            startingCancellation = _cancellationAfterStart;
            _cancellationAfterStart = null;
            _isStarting = false;
            _cancelRequestedWhileStarting = false;
        }

        startingCancellation?.TrySetResult(Task.FromException(exception));
    }

    private void ClearStartingState()
    {
        lock (_processLock)
        {
            _isStarting = false;
            _cancelRequestedWhileStarting = false;
            _cancellationAfterStart?.TrySetResult(Task.CompletedTask);
            _cancellationAfterStart = null;
        }
    }

    private static async Task AwaitPublishedCancellationAsync(Task<Task> publication) =>
        await await publication.ConfigureAwait(false);

    private static async Task AwaitTerminationAndDrainAsync(Task termination, Task drained)
    {
        await termination.ConfigureAwait(false);
        await drained.ConfigureAwait(false);
    }

    private static async Task CompleteTerminationAsync(TaskCompletionSource completion, Task termination)
    {
        try
        {
            await termination.ConfigureAwait(false);
            completion.TrySetResult();
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private static void TryWaitForExit(Process process)
    {
        try
        {
            process.WaitForExit();
        }
        catch (InvalidOperationException)
        {
            // O processo não chegou a iniciar ou já perdeu seu handle.
        }
    }

    private static void ObserveFailure(Task task) => _ = task.ContinueWith(
        static completed => _ = completed.Exception,
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    private static ProcessStartInfo CreateStartInfo(DownloadMode mode, string url, AppPaths paths)
    {
        var startInfo = new ProcessStartInfo(paths.YtDlp)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in YtDlpArguments.Build(mode, url, paths))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static void ValidateDependencies(AppPaths paths)
    {
        var requiredFiles = new (string Name, string Path)[]
        {
            ("yt-dlp.exe", paths.YtDlp),
            ("ffmpeg.exe", Path.Combine(paths.FfmpegDirectory, "ffmpeg.exe")),
            ("ffprobe.exe", paths.Ffprobe),
            ("deno.exe", paths.Deno)
        };

        foreach (var requiredFile in requiredFiles)
        {
            if (!File.Exists(requiredFile.Path))
            {
                throw new FileNotFoundException($"{requiredFile.Name} não foi encontrado.", requiredFile.Path);
            }
        }
    }

    private static async Task<List<string>> ReadOutputAsync(StreamReader reader, IProgress<DownloadProgress> progress)
    {
        var lines = new List<string>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            lines.Add(line);
            progress.Report(YtDlpOutputParser.Parse(line));
        }

        return lines;
    }

    private sealed class ActiveDownload(Process process, WindowsProcessJob job) : IDisposable
    {
        public Process Process { get; } = process;

        public WindowsProcessJob Job { get; } = job;

        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task? TerminationTask { get; set; }

        public Task? CancellationTask { get; set; }

        public bool ReleaseScheduled { get; set; }

        public void Dispose()
        {
            Job.Dispose();
            Process.Dispose();
        }
    }
}
