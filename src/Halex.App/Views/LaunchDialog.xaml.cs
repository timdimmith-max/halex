using System.Diagnostics;
using System.Windows;
using Halex.Core;
using Wpf.Ui.Controls;

namespace Halex.App;

/// <summary>Pipeline progress that can be observed before any window exists (the no-window fast path fills it, a dialog attaches later).</summary>
internal sealed class ProgressHub : IProgress<InstallProgress>
{
    public volatile InstallProgress? Last;
    /// <summary>Set once real work (a download) starts: the fast path then needs a window.</summary>
    public volatile bool NeedsUi;
    public event Action<InstallProgress>? Updated;
    public void Report(InstallProgress p) { Last = p; if (p.BytesTotal > 0) NeedsUi = true; Updated?.Invoke(p); }
}

public partial class LaunchDialog : FluentWindow
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _shown;                                   // progress never moves backwards (retries/resume can report less)
    private long _lastBytes; private TimeSpan _lastT; private double _speed; // EWMA bytes/s
    private long _lastRender;
    private string _errorText = "";
    private TaskCompletionSource? _errorClosed;

    private bool _finished;
    /// <summary>Close because the launch is done (closing any other way cancels it).</summary>
    public void Finish() { _finished = true; Close(); }

    public event Action? Cancelled;

    public LaunchDialog()
    {
        InitializeComponent();
        Closed += (_, _) => { if (_errorClosed is not null) _errorClosed.TrySetResult(); else if (!_finished) Cancelled?.Invoke(); }; // the X means the same as Cancel
        Heading.Text = L.T("Starting Roblox"); Stage.Text = L.T("Checking for updates…"); CancelBtn.Content = L.T("Cancel"); CopyBtn.Content = L.T("Copy details"); ExportBtn.Content = L.T("Export diagnostics");
        System.Windows.Automation.AutomationProperties.SetName(Bar, L.T("Progress"));
        if (Environment.GetCommandLineArgs().Contains("--splash-demo")) DemoTicker();
    }

    internal void Attach(ProgressHub hub)
    {
        hub.Updated += p => Dispatcher.BeginInvoke(() => Update(p));
        if (hub.Last is { } l) Update(l);
    }

    /// <summary>Weighted: download 0–70 %, extract 70–95 %, apply 95–100 %.</summary>
    public void Update(InstallProgress p)
    {
        if (_clock.ElapsedMilliseconds - _lastRender < 50 && p.Stage == "Downloading") return; // ≤ ~20 Hz
        _lastRender = _clock.ElapsedMilliseconds;
        double pct; string text;
        switch (p.Stage)
        {
            case "Downloading":
                pct = p.BytesTotal > 0 ? 70.0 * Math.Min(1, (double)p.BytesDone / p.BytesTotal) : 0;
                var now = _clock.Elapsed;
                if ((now - _lastT).TotalMilliseconds >= 500) { var inst = (p.BytesDone - _lastBytes) / (now - _lastT).TotalSeconds; _speed = _speed == 0 ? inst : _speed * 0.7 + inst * 0.3; (_lastBytes, _lastT) = (p.BytesDone, now); }
                var eta = _speed > 10_240 && now.TotalSeconds > 2 ? $" · {Math.Max(1, (p.BytesTotal - p.BytesDone) / _speed):0} s left" : "";
                text = $"Downloading · {p.BytesDone / 1048576.0:0} / {p.BytesTotal / 1048576.0:0} MB" + (_speed > 0 ? $" · {_speed / 1048576.0:0.0} MB/s" : "") + eta;
                Heading.Text = L.T("Updating Roblox"); break;
            case "Extracting": pct = 70 + 25.0 * p.PackagesDone / Math.Max(1, p.PackagesTotal); text = $"Installing · {p.PackagesDone}/{p.PackagesTotal}"; Heading.Text = L.T("Updating Roblox"); break;
            case "Finalizing": pct = 95; text = L.T("Finishing up"); break;
            default: pct = _shown; text = p.Stage; break;
        }
        _shown = Math.Max(_shown, pct); Bar.Value = _shown; Stage.Text = text;
    }

    public Task ShowErrorAsync(Exception e)
    {
        _errorText = (e is HalexException h ? h.Code + ": " : "") + Redactor.Scrub(e.Message);
        Heading.Text = L.T("Couldn't start Roblox"); Stage.Text = _errorText; Bar.Value = 0; CancelBtn.Content = L.T("Close");
        CopyBtn.Visibility = ExportBtn.Visibility = Visibility.Visible;
        _errorClosed = new(); return _errorClosed.Task;
    }

    private void OnCancel(object s, RoutedEventArgs e) => Close();
    private void OnCopy(object s, RoutedEventArgs e) => Clipboard.SetText(_errorText);
    private void OnExport(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.SaveFileDialog { FileName = "halex-diagnostics.zip", Filter = "Zip|*.zip" };
        if (d.ShowDialog(this) != true) return;
        var h = AppHost.Instance; var r = Diagnostics.Export(h.Paths, d.FileName, AppHost.Version, new VersionStore(h.Paths).List());
        Stage.Text = $"Saved {r.Files} files, {r.Redactions} redactions. Review before sharing.";
    }

    private void DemoTicker()
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        t.Tick += (_, _) => { Bar.Value = (Bar.Value + 0.5) % 100; Stage.Text = $"Downloading · {Bar.Value * 3:0} / 300 MB · 18.4 MB/s · 9 s left"; };
        t.Start();
    }
}
