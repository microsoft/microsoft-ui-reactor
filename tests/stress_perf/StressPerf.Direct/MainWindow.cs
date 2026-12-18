using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using StressPerf.Shared;

namespace StressPerf.Direct;

public sealed class MainWindow : Window
{
    private const string AppName = "StressPerf.Direct";

    private static readonly SolidColorBrush GreenBrush = new(Colors.LimeGreen);
    private static readonly SolidColorBrush RedBrush = new(Microsoft.UI.Colors.Red);

    private readonly StockDataSource _source = new();
    private readonly PerfTracker _perf = new();
    private readonly CliOptions _options;
    private readonly TextBlock[] _cells = new TextBlock[StockDataSource.TotalItems];
    // Last brush direction per cell, so a tick writes Foreground only when it flips,
    // as the Reactor and Rust reconcilers do.
    private readonly bool[] _isUp = new bool[StockDataSource.TotalItems];
    // StockDataSource.Update samples indices with replacement. The reconcilers (Reactor's
    // UseMemoCellsByIndex, the Rust port's dirty.dedup()) patch each cell once per tick,
    // so skip an index already written this tick instead of rewriting it.
    private readonly int[] _writtenTick = new int[StockDataSource.TotalItems];
    private int _tick;

    private DispatcherTimer? _updateTimer;
    private DispatcherTimer? _shutdownTimer;
    private Slider? _percentSlider;
    private TextBlock? _fpsText;
    private TextBlock? _memText;
    private TextBlock? _updateText;
    private Button? _toggleButton;
    private bool _running;

    public MainWindow(CliOptions options)
    {
        _options = options;
        Title = AppName;
        var (clientWidth, clientHeight) = PerfWindow.ClientSizePx(Microsoft.UI.Win32Interop.GetWindowFromWindowId(AppWindow.Id));
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32(clientWidth, clientHeight));

        BuildUI();

        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += (_, _) => _perf.FrameRendered();

        if (options.Headless)
        {
            _percentSlider!.Value = options.Percent;
            StartUpdating();
            _shutdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(options.DurationSeconds) };
            _shutdownTimer.Tick += (_, _) =>
            {
                StopUpdating();
                _shutdownTimer.Stop();
                _perf.WriteReportFile(AppName, _options.Percent);
                Close();
            };
            _shutdownTimer.Start();
        }
    }

    // Same visual tree, cell properties and per-tick writes as StressPerf.ReactorOptimized
    // and the Rust port (windows-rs reactor_perf): a Grid with an Auto controls row and a
    // star row holding a default ScrollViewer over a fixed-track Grid of TextBlocks, so the
    // three columns of the cross-framework table do equivalent work
    // (tests/stress_perf/SPEC.md, Grid Layout).
    private void BuildUI()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // --- Controls row ---
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(8) };

        _toggleButton = new Button { Content = "Start" };
        _toggleButton.Click += (_, _) => { if (_running) StopUpdating(); else StartUpdating(); };
        controls.Children.Add(_toggleButton);

        controls.Children.Add(new TextBlock { Text = "Update %:", VerticalAlignment = VerticalAlignment.Center });
        _percentSlider = new Slider { Minimum = 0, Maximum = 100, Value = _options.Percent, Width = 200 };
        controls.Children.Add(_percentSlider);

        _fpsText = new TextBlock { Text = "FPS: --", VerticalAlignment = VerticalAlignment.Center, Width = 100 };
        controls.Children.Add(_fpsText);

        _updateText = new TextBlock { Text = "Update: -- ms", VerticalAlignment = VerticalAlignment.Center, Width = 120 };
        controls.Children.Add(_updateText);

        _memText = new TextBlock { Text = "Mem: -- MB", VerticalAlignment = VerticalAlignment.Center, Width = 120 };
        controls.Children.Add(_memText);

        Grid.SetRow(controls, 0);
        root.Children.Add(controls);

        // --- Stock grid ---
        var grid = new Grid();
        for (int c = 0; c < StockDataSource.Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        for (int r = 0; r < StockDataSource.Rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });

        for (int i = 0; i < StockDataSource.TotalItems; i++)
        {
            int row = i / StockDataSource.Columns;
            int col = i % StockDataSource.Columns;
            var item = _source.Items[i];
            var tb = new TextBlock
            {
                Text = StockDataSource.FormatCell(in item),
                FontSize = 8,
                Foreground = item.IsUp ? GreenBrush : RedBrush,
                Padding = new Thickness(2, 1, 2, 1),
            };
            _isUp[i] = item.IsUp;
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
            _cells[i] = tb;
        }

        // WinUI defaults (horizontal disabled, vertical visible), like the Rust port's ScrollViewer.
        var scroll = new ScrollViewer { Content = grid };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        Content = root;
    }

    private void StartUpdating()
    {
        _running = true;
        _toggleButton!.Content = "Stop";
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _updateTimer.Tick += OnTick;
        _updateTimer.Start();
    }

    private void StopUpdating()
    {
        _running = false;
        _toggleButton!.Content = "Start";
        _updateTimer?.Stop();
        _updateTimer = null;
    }

    private void OnTick(object? sender, object e)
    {
        _perf.BeginUpdate();

        double pct = _percentSlider!.Value;
        var changed = _source.Update(pct);

        // Direct update: set TextBlock properties for changed items only
        var items = _source.Items;
        int tick = ++_tick;
        foreach (int idx in changed)
        {
            if (_writtenTick[idx] == tick) continue;
            _writtenTick[idx] = tick;
            ref readonly var item = ref items[idx];
            var tb = _cells[idx];
            tb.Text = StockDataSource.FormatCell(in item);
            if (_isUp[idx] != item.IsUp)
            {
                _isUp[idx] = item.IsUp;
                tb.Foreground = item.IsUp ? GreenBrush : RedBrush;
            }
        }

        _perf.EndUpdate();
        // For imperative WinUI variants a "render" = one tick that finished
        // patching cell properties on the live tree. Cross-variant cmp.
        _perf.RecordRender();

        // Update stats display
        _fpsText!.Text = $"FPS: {_perf.CurrentFps:F0}";
        _updateText!.Text = $"Update: {_perf.LastUpdateMs:F1} ms";
        _memText!.Text = $"Mem: {_perf.CurrentMemoryMB} MB";
    }
}
