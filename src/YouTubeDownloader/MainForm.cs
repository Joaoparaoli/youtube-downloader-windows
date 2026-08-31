using System.Diagnostics;

namespace YouTubeDownloader;

internal sealed class MainForm : Form
{
    private readonly AppPaths _paths;
    private readonly DownloadRunner _runner;
    private readonly TextBox _urlTextBox;
    private readonly Button _videoButton;
    private readonly Button _audioButton;
    private readonly ProgressBar _progressBar;
    private readonly Label _statusLabel;
    private readonly Button _openFolderButton;
    private bool _downloadInProgress;
    private bool _exitCancellationRequested;
    private string? _lastOutputFolder;

    public MainForm(AppPaths paths, DownloadRunner runner)
    {
        _paths = paths;
        _runner = runner;

        Text = "YouTube Downloader";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = true;
        ClientSize = new Size(620, 340);
        Font = new Font("Segoe UI", 9.5F);
        BackColor = AppAppearance.Background;
        ForeColor = AppAppearance.TextPrimary;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24, 20, 24, 20),
            ColumnCount = 1,
            RowCount = 6,
            BackColor = AppAppearance.Background
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var iconPicture = new PictureBox
        {
            Image = Icon?.ToBitmap(),
            Size = new Size(42, 42),
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(0, 0, 14, 0)
        };

        var titleLabel = new Label
        {
            AutoSize = true,
            Text = "YouTube Downloader",
            Font = new Font("Segoe UI Semibold", 16F),
            ForeColor = AppAppearance.TextPrimary,
            Margin = new Padding(0)
        };

        var subtitleLabel = new Label
        {
            AutoSize = true,
            Text = "Baixe vídeos e áudios de forma simples.",
            ForeColor = AppAppearance.TextSecondary,
            Margin = new Padding(1, 2, 0, 0)
        };

        var titleStack = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0)
        };
        titleStack.Controls.AddRange([titleLabel, subtitleLabel]);

        var header = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 20)
        };
        header.Controls.AddRange([iconPicture, titleStack]);

        var urlLabel = new Label
        {
            AutoSize = true,
            Text = "Link do YouTube",
            Font = new Font("Segoe UI Semibold", 9.5F),
            ForeColor = AppAppearance.TextPrimary,
            Margin = new Padding(0, 0, 0, 7)
        };

        _urlTextBox = new TextBox
        {
            Dock = DockStyle.Top,
            PlaceholderText = "https://www.youtube.com/watch?v=...",
            Margin = new Padding(0, 0, 0, 16),
            Font = new Font("Segoe UI", 10.5F),
            BorderStyle = BorderStyle.FixedSingle
        };

        _videoButton = new Button
        {
            AutoSize = false,
            Size = new Size(148, 40),
            Text = "▶  Baixar vídeo",
            Margin = new Padding(0, 0, 10, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = AppAppearance.PrimaryRed,
            ForeColor = AppAppearance.OnPrimary,
            Font = new Font("Segoe UI Semibold", 9.5F),
            Cursor = Cursors.Hand
        };
        _videoButton.FlatAppearance.BorderSize = 0;
        _videoButton.FlatAppearance.MouseOverBackColor = AppAppearance.PrimaryRedHover;
        _videoButton.Click += async (_, _) => await StartDownloadAsync(DownloadMode.Video);

        _audioButton = new Button
        {
            AutoSize = false,
            Size = new Size(140, 40),
            Text = "♫  Baixar áudio",
            Margin = new Padding(0, 0, 10, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = AppAppearance.Surface,
            ForeColor = AppAppearance.TextPrimary,
            Font = new Font("Segoe UI Semibold", 9.5F),
            Cursor = Cursors.Hand
        };
        _audioButton.FlatAppearance.BorderColor = AppAppearance.Border;
        _audioButton.Click += async (_, _) => await StartDownloadAsync(DownloadMode.Audio);

        _openFolderButton = new Button
        {
            AutoSize = false,
            Size = new Size(124, 40),
            Enabled = false,
            Text = "Abrir pasta",
            Margin = new Padding(0),
            FlatStyle = FlatStyle.Flat,
            BackColor = AppAppearance.Surface,
            ForeColor = AppAppearance.TextPrimary,
            Cursor = Cursors.Hand
        };
        _openFolderButton.FlatAppearance.BorderColor = AppAppearance.Border;
        _openFolderButton.Click += (_, _) => OpenOutputFolder();

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 18)
        };
        buttons.Controls.AddRange([_videoButton, _audioButton, _openFolderButton]);

        _progressBar = new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 8,
            Margin = new Padding(0, 0, 0, 14)
        };

        _statusLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            Text = "Pronto para baixar.",
            TextAlign = ContentAlignment.TopLeft,
            ForeColor = AppAppearance.TextSecondary
        };

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(urlLabel, 0, 1);
        layout.Controls.Add(_urlTextBox, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        layout.Controls.Add(_progressBar, 0, 4);
        layout.Controls.Add(_statusLabel, 0, 5);
        Controls.Add(layout);

        FormClosing += HandleFormClosing;
    }

    public event EventHandler? ExitRequested;

    internal bool IsDownloadActive => _downloadInProgress;

    internal void RequestExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    internal async Task CancelDownloadAsync()
    {
        _exitCancellationRequested = true;
        try
        {
            await _runner.CancelAsync();
        }
        catch
        {
            _exitCancellationRequested = false;
            throw;
        }
    }

    private async Task StartDownloadAsync(DownloadMode mode)
    {
        var url = _urlTextBox.Text.Trim();
        if (!UrlValidator.IsValidHttpUrl(url))
        {
            MessageBox.Show(this, "Informe uma URL HTTP ou HTTPS válida.", "URL inválida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _urlTextBox.Focus();
            return;
        }

        _downloadInProgress = true;
        _exitCancellationRequested = false;
        _videoButton.Enabled = false;
        _audioButton.Enabled = false;
        _openFolderButton.Enabled = false;
        _progressBar.Style = ProgressBarStyle.Marquee;
        _progressBar.Value = 0;
        _statusLabel.Text = "Iniciando download...";

        var outputFolder = mode == DownloadMode.Video ? _paths.Video : _paths.Audio;
        var progress = new Progress<DownloadProgress>(UpdateProgress);

        try
        {
            await _runner.RunAsync(mode, url, _paths, progress, CancellationToken.None);
            _lastOutputFolder = outputFolder;
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Value = 100;
            _statusLabel.Text = $"Concluído. Arquivos salvos em {outputFolder}";
            _openFolderButton.Enabled = true;
        }
        catch (Exception exception) when (!_exitCancellationRequested)
        {
            _statusLabel.Text = "Não foi possível concluir o download.";
            MessageBox.Show(this, exception.Message, "Erro no download", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch when (_exitCancellationRequested)
        {
            // A saída confirmada já está encerrando o aplicativo.
        }
        finally
        {
            _downloadInProgress = false;
            _videoButton.Enabled = true;
            _audioButton.Enabled = true;
            if (_progressBar.Style == ProgressBarStyle.Marquee)
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
            }
        }
    }

    private void UpdateProgress(DownloadProgress progress)
    {
        if (progress.Percent is { } percent)
        {
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Value = Math.Clamp(percent, _progressBar.Minimum, _progressBar.Maximum);
        }

        if (!string.IsNullOrWhiteSpace(progress.Status))
        {
            _statusLabel.Text = progress.Status;
        }
    }

    private void OpenOutputFolder()
    {
        if (_lastOutputFolder is null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_lastOutputFolder) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Não foi possível abrir a pasta", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void HandleFormClosing(object? sender, FormClosingEventArgs eventArgs)
    {
        if (eventArgs.CloseReason != CloseReason.UserClosing)
        {
            return;
        }

        eventArgs.Cancel = true;
        Hide();
    }
}
