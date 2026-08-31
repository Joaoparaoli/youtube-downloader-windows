namespace YouTubeDownloader;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (!SingleInstance.TryAcquire(@"Local\YouTubeDownloaderTray", out var instance))
        {
            return;
        }

        using (instance)
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var paths = AppPaths.Create(documents, AppContext.BaseDirectory);
            using var context = new TrayApplicationContext(
                new MainForm(paths, new DownloadRunner()),
                StartupBehavior.ShouldStartHidden(args));
            Application.Run(context);
        }
    }
}
