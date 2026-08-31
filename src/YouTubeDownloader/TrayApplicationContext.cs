namespace YouTubeDownloader;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly MainForm _form;
    private readonly ContextMenuStrip _trayMenu;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _exitMenuItem;
    private readonly ApplicationExitCoordinator _exitCoordinator;
    private bool _exitInProgress;

    public TrayApplicationContext(MainForm form, bool startHidden = false)
    {
        _form = form;
        _exitCoordinator = new ApplicationExitCoordinator(
            () => _form.IsDownloadActive,
            _form.CancelDownloadAsync);

        var openMenuItem = new ToolStripMenuItem("Abrir");
        openMenuItem.Click += (_, _) => ShowForm();

        _exitMenuItem = new ToolStripMenuItem("Sair");
        _exitMenuItem.Click += (_, _) => _form.RequestExit();

        _trayMenu = new ContextMenuStrip();
        _trayMenu.Items.AddRange([openMenuItem, _exitMenuItem]);

        _trayIcon = new NotifyIcon
        {
            ContextMenuStrip = _trayMenu,
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
            Text = "YouTube Downloader",
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowForm();

        _form.ExitRequested += HandleExitRequested;
        if (!startHidden)
        {
            _form.Show();
        }
    }

    protected override void ExitThreadCore()
    {
        if (!_form.IsDisposed)
        {
            _form.Dispose();
        }

        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _form.ExitRequested -= HandleExitRequested;
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayMenu.Dispose();
            _form.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ShowForm()
    {
        _form.Show();
        _form.WindowState = FormWindowState.Normal;
        _form.Activate();
    }

    private async void HandleExitRequested(object? sender, EventArgs eventArgs)
    {
        if (_exitInProgress)
        {
            return;
        }

        _exitInProgress = true;
        _exitMenuItem.Enabled = false;
        try
        {
            var canExit = await _exitCoordinator.TryPrepareExitAsync(ConfirmActiveDownloadCancellation);
            if (!canExit)
            {
                return;
            }

            _form.Hide();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            ExitThread();
        }
        catch (Exception exception)
        {
            MessageBox.Show(_form, exception.Message, "Não foi possível sair", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!_form.IsDisposed)
            {
                _exitInProgress = false;
                _exitMenuItem.Enabled = true;
            }
        }
    }

    private bool ConfirmActiveDownloadCancellation() =>
        MessageBox.Show(
            _form,
            "Existe um download em andamento. Deseja cancelar o download e sair?",
            "Confirmar saída",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
}
