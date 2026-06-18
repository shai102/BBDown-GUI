using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace BBDown.Gui;

public partial class MainWindow : Window
{
    private const string ProgressMarker = "::bbdown-progress ";

    private Process? _runningProcess;
    private CancellationTokenSource? _runCts;
    private readonly StringBuilder _processOutput = new();
    private readonly object _processOutputLock = new();
    private readonly SemaphoreSlim _promptLock = new(1, 1);
    private int _lastVideoPromptIndex = -1;
    private int _lastAudioPromptIndex = -1;
    private int _lastQualityPromptIndex = -1;

    public MainWindow()
    {
        InitializeComponent();
        PopulateCombos();

        var settings = GuiSettings.Load();
        LoadDefaults(settings.Preferences);
        settings.MainWindow?.ApplyTo(this);
        Closing += (_, _) =>
        {
            StopDownload();
            SaveSettings();
        };
    }

    private void PopulateCombos()
    {
        QualityBox.Items.Add("自动选择最佳");
        QualityBox.Items.Add("1080P 优先");
        QualityBox.Items.Add("720P 优先");
        QualityBox.Items.Add("仅音频");
        QualityBox.Items.Add("仅视频");

        ApiBox.Items.Add("网页接口");
        ApiBox.Items.Add("APP 接口");
        ApiBox.Items.Add("TV 接口");
        ApiBox.Items.Add("国际版接口");

        ThreadCountBox.Items.Add("8");
        ThreadCountBox.Items.Add("16");
        ThreadCountBox.Items.Add("24");
        ThreadCountBox.Items.Add("32");
    }

    // ============ 窗口控制 / Window chrome ============

    private void MinButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        var maximized = WindowState == WindowState.Maximized;
        RootBorder.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = maximized ? "" : "";
        MaxButton.ToolTip = maximized ? "向下还原" : "最大化";
    }

    // ============ 设置 / Settings ============

    private void LoadDefaults(AppPreferences preferences)
    {
        SetComboIndex(QualityBox, preferences.QualityIndex);
        SetComboIndex(ApiBox, preferences.ApiIndex);
        SetComboText(ThreadCountBox, preferences.ThreadCount);

        OutputBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "BBDownDownloads");
        UrlBox.Text = preferences.Url ?? "";
        PageBox.Text = preferences.PageSelection ?? "";
        if (!string.IsNullOrWhiteSpace(preferences.OutputDirectory))
        {
            OutputBox.Text = preferences.OutputDirectory;
        }

        ExeBox.Text = !string.IsNullOrWhiteSpace(preferences.ExePath)
            ? preferences.ExePath
            : FindDefaultBBDownPath() ?? "";

        ManualSelectBox.IsChecked = preferences.ManualSelect;
        MultiThreadBox.IsChecked = preferences.MultiThread;
        ForceReplaceHostBox.IsChecked = preferences.ForceReplaceHost;
        InfoOnlyBox.IsChecked = preferences.InfoOnly;
        DanmakuBox.IsChecked = preferences.DownloadDanmaku;
        SubtitleBox.IsChecked = preferences.DownloadSubtitle;
        CoverBox.IsChecked = preferences.DownloadCover;
        DebugBox.IsChecked = preferences.Debug;

        StatusLabel.Text = string.IsNullOrWhiteSpace(ExeBox.Text)
            ? "未找到 BBDown.exe，请手动选择。"
            : "准备就绪。";
    }

    private void SaveSettings()
    {
        GuiSettings.Update(settings =>
        {
            settings.MainWindow = WindowPlacement.From(this);
            settings.Preferences = new AppPreferences
            {
                Url = UrlBox.Text.Trim(),
                PageSelection = PageBox.Text.Trim(),
                OutputDirectory = OutputBox.Text.Trim(),
                ExePath = ExeBox.Text.Trim(),
                QualityIndex = QualityBox.SelectedIndex,
                ApiIndex = ApiBox.SelectedIndex,
                ThreadCount = ComboText(ThreadCountBox),
                ManualSelect = ManualSelectBox.IsChecked == true,
                MultiThread = MultiThreadBox.IsChecked == true,
                ForceReplaceHost = ForceReplaceHostBox.IsChecked == true,
                InfoOnly = InfoOnlyBox.IsChecked == true,
                DownloadDanmaku = DanmakuBox.IsChecked == true,
                DownloadSubtitle = SubtitleBox.IsChecked == true,
                DownloadCover = CoverBox.IsChecked == true,
                Debug = DebugBox.IsChecked == true,
            };
        });
    }

    private static void SetComboIndex(ComboBox comboBox, int index) =>
        comboBox.SelectedIndex = index >= 0 && index < comboBox.Items.Count ? index : 0;

    private static string ComboText(ComboBox comboBox) => comboBox.SelectedItem?.ToString() ?? "";

    private static void SetComboText(ComboBox comboBox, string? text)
    {
        var index = text == null ? -1 : comboBox.Items.IndexOf(text);
        comboBox.SelectedIndex = index >= 0 ? index : Math.Min(1, comboBox.Items.Count - 1);
    }

    // ============ 下载流程 / Download ============

    private async void DownloadButton_Click(object sender, RoutedEventArgs e) => await StartDownloadAsync();

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopDownload();

    private void ClearLogButton_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

    private async Task StartDownloadAsync()
    {
        if (_runningProcess != null) return;

        var exePath = GetExecutablePath();
        if (exePath == null) return;

        if (string.IsNullOrWhiteSpace(UrlBox.Text))
        {
            MessageBox.Show(this, "请先输入视频链接或 BV 号。", "缺少链接", MessageBoxButton.OK, MessageBoxImage.Warning);
            UrlBox.Focus();
            return;
        }

        var outputDir = OutputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            outputDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "BBDownDownloads");
            OutputBox.Text = outputDir;
        }
        Directory.CreateDirectory(outputDir);

        SaveSettings();
        var args = BuildArguments(outputDir);
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = outputDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = Encoding.UTF8,
        };
        startInfo.Environment["BBDOWN_GUI_PROGRESS"] = "1";
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        LogBox.Clear();
        ResetProgress();
        AppendLogLine($"BBDown GUI {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        AppendLogLine("命令: " + FormatCommand(exePath, args));
        AppendLogLine("");

        var process = new Process { StartInfo = startInfo };
        _runningProcess = process;
        _runCts = new CancellationTokenSource();
        ResetInteractiveState();

        try
        {
            if (!process.Start()) throw new InvalidOperationException("无法启动 BBDown.exe。");
            SetRunning(true);

            var outputTask = ReadStreamAsync(process.StandardOutput, _runCts.Token);
            var errorTask = ReadStreamAsync(process.StandardError, _runCts.Token);
            await process.WaitForExitAsync(_runCts.Token);
            await Task.WhenAll(outputTask, errorTask);

            AppendLogLine("");
            AppendLogLine($"退出码: {process.ExitCode}");
            if (process.ExitCode == 0)
            {
                DownloadProgress.Value = 100;
                ProgressText.Text = "完成";
                StatusLabel.Text = "任务完成。";
            }
            else
            {
                StatusLabel.Text = "任务结束，但 BBDown 返回了错误。";
            }
        }
        catch (OperationCanceledException)
        {
            AppendLogLine("");
            AppendLogLine("任务已停止。");
            StatusLabel.Text = "任务已停止。";
        }
        catch (Exception ex)
        {
            AppendLogLine("");
            AppendLogLine("启动失败: " + ex.Message);
            MessageBox.Show(this, ex.Message, "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusLabel.Text = "启动失败。";
        }
        finally
        {
            process.Dispose();
            _runCts?.Dispose();
            _runCts = null;
            _runningProcess = null;
            SetRunning(false);
        }
    }

    private List<string> BuildArguments(string outputDir)
    {
        var args = new List<string>
        {
            UrlBox.Text.Trim(),
            "--work-dir",
            outputDir,
            "--multi-thread",
            MultiThreadBox.IsChecked == true ? "true" : "false",
            "--force-replace-host",
            ForceReplaceHostBox.IsChecked == true ? "true" : "false",
        };
        if (MultiThreadBox.IsChecked == true && int.TryParse(ComboText(ThreadCountBox), out var threadCount))
        {
            args.Add("--multi-thread-count");
            args.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        }

        if (InfoOnlyBox.IsChecked == true) args.Add("--only-show-info");
        if (!string.IsNullOrWhiteSpace(PageBox.Text))
        {
            args.Add("--select-page");
            args.Add(PageBox.Text.Trim());
        }
        if (ManualSelectBox.IsChecked == true && InfoOnlyBox.IsChecked != true) args.Add("--interactive");
        if (DanmakuBox.IsChecked == true) args.Add("--download-danmaku");
        if (SubtitleBox.IsChecked != true) args.Add("--skip-subtitle");
        if (CoverBox.IsChecked != true) args.Add("--skip-cover");
        if (DebugBox.IsChecked == true) args.Add("--debug");

        switch (QualityBox.SelectedIndex)
        {
            case 1:
                args.Add("--dfn-priority");
                args.Add("1080P 高码率,1080P 高清,720P 高清,480P 清晰,360P 流畅");
                break;
            case 2:
                args.Add("--dfn-priority");
                args.Add("720P 高清,480P 清晰,360P 流畅");
                break;
            case 3:
                args.Add("--audio-only");
                break;
            case 4:
                args.Add("--video-only");
                break;
        }

        switch (ApiBox.SelectedIndex)
        {
            case 1:
                args.Add("--use-app-api");
                break;
            case 2:
                args.Add("--use-tv-api");
                break;
            case 3:
                args.Add("--use-intl-api");
                break;
        }

        return args;
    }

    private async Task ReadStreamAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var buffer = new char[1024];
        var pending = new StringBuilder();
        while (!cancellationToken.IsCancellationRequested)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read == 0) break;
            var text = new string(buffer, 0, read);
            await ProcessStreamTextAsync(text, pending, cancellationToken);
        }

        if (pending.Length > 0 && !pending.ToString().StartsWith(ProgressMarker, StringComparison.Ordinal))
        {
            var text = pending.ToString();
            AppendLog(text);
            await HandleInteractiveOutputAsync(text, cancellationToken);
        }
    }

    private async Task ProcessStreamTextAsync(string text, StringBuilder pending, CancellationToken cancellationToken)
    {
        pending.Append(text);

        while (pending.Length > 0)
        {
            var current = pending.ToString();
            var newlineIndex = current.IndexOf('\n');
            if (newlineIndex >= 0)
            {
                var line = current[..(newlineIndex + 1)];
                pending.Remove(0, newlineIndex + 1);
                await DispatchOutputAsync(line, cancellationToken);
                continue;
            }

            if (current.StartsWith(ProgressMarker, StringComparison.Ordinal))
            {
                return;
            }

            pending.Clear();
            await DispatchOutputAsync(current, cancellationToken);
        }
    }

    private async Task DispatchOutputAsync(string text, CancellationToken cancellationToken)
    {
        var normalized = text.TrimEnd('\r', '\n');
        if (normalized.StartsWith(ProgressMarker, StringComparison.Ordinal))
        {
            UpdateProgressStatus(normalized[ProgressMarker.Length..]);
            return;
        }

        AppendLog(text);
        await HandleInteractiveOutputAsync(text, cancellationToken);
    }

    private void UpdateProgressStatus(string payload)
    {
        var values = payload
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);

        values.TryGetValue("percent", out var percentText);
        values.TryGetValue("downloaded", out var downloadedText);
        values.TryGetValue("total", out var totalText);
        values.TryGetValue("speed", out var speedText);

        _ = double.TryParse(percentText, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent);
        _ = long.TryParse(downloadedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var downloaded);
        _ = long.TryParse(totalText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var total);
        _ = long.TryParse(speedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var speed);

        var status = total > 0
            ? $"正在下载… {FormatBytes(downloaded)} / {FormatBytes(total)}"
            : $"正在下载… {FormatBytes(downloaded)}";
        var detail = total > 0
            ? $"{percent:0.0}%   {FormatBytes(speed)}/s"
            : $"{FormatBytes(speed)}/s";

        UpdateProgressUi(percent, status, detail);
    }

    private void UpdateProgressUi(double percent, string status, string detail)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => UpdateProgressUi(percent, status, detail));
            return;
        }

        DownloadProgress.Value = Math.Clamp(percent, 0, 100);
        StatusLabel.Text = status;
        ProgressText.Text = detail;
    }

    private void ResetProgress()
    {
        DownloadProgress.Value = 0;
        ProgressText.Text = "";
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = Math.Max(0, bytes);
        var unit = 0;
        double display = value;
        while (display >= 1024 && unit < units.Length - 1)
        {
            display /= 1024;
            unit++;
        }

        return $"{display:0.##} {units[unit]}";
    }

    // ============ 交互选流 / Interactive prompts ============

    private void ResetInteractiveState()
    {
        lock (_processOutputLock)
        {
            _processOutput.Clear();
        }
        _lastVideoPromptIndex = -1;
        _lastAudioPromptIndex = -1;
        _lastQualityPromptIndex = -1;
    }

    private async Task HandleInteractiveOutputAsync(string text, CancellationToken cancellationToken)
    {
        if (ManualSelectBox.IsChecked != true || _runningProcess == null || _runningProcess.HasExited) return;

        string snapshot;
        lock (_processOutputLock)
        {
            _processOutput.Append(text);
            snapshot = _processOutput.ToString();
        }

        await _promptLock.WaitAsync(cancellationToken);
        try
        {
            _lastVideoPromptIndex = await HandlePromptAsync(snapshot, "请选择一条视频流(输入序号):", "选择视频流", PromptKind.Video, _lastVideoPromptIndex, cancellationToken);
            _lastAudioPromptIndex = await HandlePromptAsync(snapshot, "请选择一条音频流(输入序号):", "选择音频流", PromptKind.Audio, _lastAudioPromptIndex, cancellationToken);
            _lastQualityPromptIndex = await HandlePromptAsync(snapshot, "请选择最想要的清晰度(输入序号):", "选择清晰度", PromptKind.Quality, _lastQualityPromptIndex, cancellationToken);
        }
        finally
        {
            _promptLock.Release();
        }
    }

    private async Task<int> HandlePromptAsync(string output, string prompt, string title, PromptKind kind, int lastPromptIndex, CancellationToken cancellationToken)
    {
        var promptIndex = output.LastIndexOf(prompt, StringComparison.Ordinal);
        if (promptIndex < 0 || promptIndex == lastPromptIndex) return lastPromptIndex;

        var choices = ExtractChoices(output, promptIndex, kind);
        var selected = await ShowChoiceDialogAsync(title, choices, cancellationToken);
        var selectedIndex = selected?.Index ?? 0;

        AppendLogLine($"GUI 已选择: {selectedIndex}");
        if (_runningProcess is { HasExited: false })
        {
            await _runningProcess.StandardInput.WriteLineAsync(selectedIndex.ToString());
            await _runningProcess.StandardInput.FlushAsync(cancellationToken);
        }

        return promptIndex;
    }

    private async Task<TrackChoice?> ShowChoiceDialogAsync(string title, IReadOnlyList<TrackChoice> choices, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return null;

        return await Dispatcher.InvokeAsync(() =>
        {
            var dialog = new TrackChoiceWindow(title, choices) { Owner = this };
            return dialog.ShowDialog() == true ? dialog.SelectedChoice : null;
        }).Task;
    }

    private static IReadOnlyList<TrackChoice> ExtractChoices(string output, int promptIndex, PromptKind kind)
    {
        var beforePrompt = output[..promptIndex];
        var section = kind switch
        {
            PromptKind.Video => ExtractSection(beforePrompt, "条视频流.", "条音频流."),
            PromptKind.Audio => ExtractSection(beforePrompt, "条音频流.", null),
            _ => TailLines(beforePrompt, 80),
        };

        var choices = new List<TrackChoice>();
        foreach (var rawLine in section.Split('\n'))
        {
            var line = StripLogPrefix(rawLine).Trim();
            var dotIndex = line.IndexOf('.');
            if (dotIndex <= 0) continue;
            if (!int.TryParse(line[..dotIndex].Trim(), out var index)) continue;

            var text = line[(dotIndex + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(text)) continue;
            choices.Add(new TrackChoice(index, text));
        }

        return choices;
    }

    private static string ExtractSection(string text, string startMarker, string? endMarker)
    {
        var start = text.LastIndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0) return TailLines(text, 80);

        start += startMarker.Length;
        var section = text[start..];
        if (!string.IsNullOrEmpty(endMarker))
        {
            var end = section.IndexOf(endMarker, StringComparison.Ordinal);
            if (end >= 0) section = section[..end];
        }

        return section;
    }

    private static string TailLines(string text, int count)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        return string.Join('\n', lines.Skip(Math.Max(0, lines.Length - count)));
    }

    private static string StripLogPrefix(string line)
    {
        var normalized = line.Replace("\r", "");
        var marker = normalized.IndexOf(" - ", StringComparison.Ordinal);
        return marker >= 0 ? normalized[(marker + 3)..] : normalized;
    }

    // ============ 控制 / Controls ============

    private void StopDownload()
    {
        try
        {
            _runCts?.Cancel();
            if (_runningProcess is { HasExited: false })
            {
                _runningProcess.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            AppendLogLine("停止失败: " + ex.Message);
        }
    }

    private void SetRunning(bool running)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => SetRunning(running));
            return;
        }

        DownloadButton.IsEnabled = !running;
        StopButton.IsEnabled = running;
        OpenFolderButton.IsEnabled = !running;
        if (running) StatusLabel.Text = "正在运行…";
    }

    private void BrowseOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择下载保存目录",
        };
        if (Directory.Exists(OutputBox.Text)) dialog.InitialDirectory = OutputBox.Text;

        if (dialog.ShowDialog(this) == true)
        {
            OutputBox.Text = dialog.FolderName;
        }
    }

    private void BrowseExeButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 BBDown.exe",
            Filter = "BBDown.exe|BBDown.exe|可执行文件|*.exe|所有文件|*.*",
            CheckFileExists = true,
        };

        var current = ExeBox.Text.Trim();
        if (File.Exists(current)) dialog.InitialDirectory = Path.GetDirectoryName(current);

        if (dialog.ShowDialog(this) == true)
        {
            ExeBox.Text = dialog.FileName;
            StatusLabel.Text = "已选择 BBDown.exe。";
        }
    }

    private void LoginButton_Click(object sender, RoutedEventArgs e) => StartLogin("login");

    private void LoginTvButton_Click(object sender, RoutedEventArgs e) => StartLogin("logintv");

    private void StartLogin(string command)
    {
        var exePath = GetExecutablePath();
        if (exePath == null) return;

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/k \"\"{exePath}\" {command}\"",
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
            UseShellExecute = true,
        };
        Process.Start(startInfo);
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var outputDir = OutputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputDir)) return;
        Directory.CreateDirectory(outputDir);
        Process.Start(new ProcessStartInfo { FileName = outputDir, UseShellExecute = true });
    }

    private string? GetExecutablePath()
    {
        var exePath = ExeBox.Text.Trim();
        if (File.Exists(exePath)) return exePath;

        MessageBox.Show(this, "找不到 BBDown.exe，请选择正确路径。", "缺少 BBDown.exe", MessageBoxButton.OK, MessageBoxImage.Warning);
        ExeBox.Focus();
        return null;
    }

    private static string? FindDefaultBBDownPath()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "BBDown.exe"),
            Path.Combine(desktop, "BBDown", "BBDown.exe"),
            Path.Combine(desktop, "BBDown.exe"),
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string FormatCommand(string exePath, IEnumerable<string> args) =>
        Quote(exePath) + " " + string.Join(" ", args.Select(Quote));

    private static string Quote(string value) =>
        value.Any(char.IsWhiteSpace) ? $"\"{value.Replace("\"", "\\\"")}\"" : value;

    // ============ 日志 / Log ============

    private void AppendLogLine(string text) => AppendLog(text + Environment.NewLine);

    private void AppendLog(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => AppendLog(text));
            return;
        }

        var normalized = text
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Replace("\n", Environment.NewLine);
        LogBox.AppendText(normalized);
        LogBox.ScrollToEnd();
    }
}
