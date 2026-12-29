using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Hosting.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest;

/// <summary>
/// Test harness that runs assertions against a WinUI window and outputs TAP results.
/// Each fixture receives a Harness instance and calls Check/CheckAsync to report results.
/// </summary>
internal sealed class Harness
{
    private readonly Window _window;
    private int _failures;
    private int _checks;
    private int _skips;

    // Persistent title bar with visual test-result segments
    private TextBlock? _subtitleText;
    private readonly List<Border> _testSegments = new();
    private Border? _contentArea;

    // Windows taskbar progress via ITaskbarList3 COM interface
    private IntPtr _hwnd;
    private ITaskbarList3? _taskbar;
    private int _totalTests;

    public Harness(Window window) { _window = window; _currentWindow = window; }
    public Window Window => _window;
    public int Failures => _failures;
    public void RecordFailure() => _failures++;

    // Some fixtures deliberately exercise a *second* projection over the same
    // native control. Remove only the performance cache before forcing GC; leave
    // the native state, event subscriptions and the fresh-wrapper oracle intact.
    internal static void ReleaseWrapperForCollection(FrameworkElement control)
    {
        if (Core.Reconciler.TryGetReactorState(control, out var state))
            state.Wrapper = null;
    }

    /// <summary>
    /// Assertions attempted, passing or failing. Snapshotted around each fixture by
    /// <see cref="SelfTestRunner"/> so a fixture that emitted <i>only</i> skips can be told apart
    /// from one that actually asserted something (issue #1061). Counts the throwing overloads too:
    /// an exception is an assertion attempt, not an absence of one.
    /// </summary>
    public int Checks => _checks;

    /// <summary>Skip directives emitted — see <see cref="Skip"/>.</summary>
    public int Skips => _skips;

    // -- TitleBar setup ---------------------------------------------------

    public void SetupTitleBar(int totalTests)
    {
        _testSegments.Clear();

        // Grid of equal-width columns — one per test, colored on completion
        var segmentBar = new Grid { IsHitTestVisible = false };
        for (int i = 0; i < totalTests; i++)
        {
            segmentBar.ColumnDefinitions.Add(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var seg = new Border
            {
                Background = new SolidColorBrush(
                    global::Windows.UI.Color.FromArgb(30, 200, 200, 200)),
            };
            Grid.SetColumn(seg, i);
            segmentBar.Children.Add(seg);
            _testSegments.Add(seg);
        }

        // Subtitle label in a semi-transparent pill for readability over the bar
        _subtitleText = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var textPill = new Border
        {
            Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(180, 0, 0, 0)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 2, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            IsHitTestVisible = false,
            Child = _subtitleText,
        };

        var titleBarArea = new Grid { Height = 48 };
        titleBarArea.Children.Add(segmentBar);
        titleBarArea.Children.Add(textPill);

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        Grid.SetRow(titleBarArea, 0);
        rootGrid.Children.Add(titleBarArea);

        // Keeps the machine's real mouse out of the fixtures: WinUI raises PointerEntered on
        // whatever mounts under a resting cursor, which changes hover state a fixture drives through
        // its Simulate* hooks (issue #1991). Fixtures never send real input; that is the E2E tier's
        // job. Popups, flyouts and other windows are outside this subtree and still see the mouse.
        _contentArea = new Border { IsHitTestVisible = false };
        Grid.SetRow(_contentArea, 1);
        rootGrid.Children.Add(_contentArea);

        _window.Content = rootGrid;
        _window.ExtendsContentIntoTitleBar = true;
        _window.SetTitleBar(titleBarArea);

        // Initialize Windows taskbar progress overlay
        _totalTests = totalTests;
        try
        {
            _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            // Reuse core's AOT-safe [GeneratedComInterface] singleton (which calls
            // HrInit internally) instead of a duplicate [ComImport] activation.
            _taskbar = TaskbarComSingleton.TryGet();
            if (_taskbar is not null)
            {
                _taskbar.SetProgressState(_hwnd, NativeTaskbarProgressState.Normal);
                _taskbar.SetProgressValue(_hwnd, 0, (ulong)totalTests);
            }
        }
        catch
        {
            _taskbar = null; // graceful fallback if COM init fails
        }
    }

    public void UpdateProgress(int current, string fixtureName)
    {
        if (_subtitleText is not null)
            _subtitleText.Text = $"{current}/{_testSegments.Count} \u2014 {fixtureName}";

        _taskbar?.SetProgressValue(_hwnd, (ulong)current, (ulong)_totalTests);
    }

    /// <summary>
    /// Sets the taskbar to green (complete) or red (error) when all tests finish.
    /// </summary>
    public void FinalizeTaskbarProgress()
    {
        if (_taskbar is null) return;
        _taskbar.SetProgressValue(_hwnd, (ulong)_totalTests, (ulong)_totalTests);
        _taskbar.SetProgressState(_hwnd,
            _failures > 0 ? NativeTaskbarProgressState.Error : NativeTaskbarProgressState.NoProgress);
    }

    /// <summary>
    /// Colors the segment at <paramref name="index"/> green (pass) or red (fail).
    /// </summary>
    public void MarkFixtureResult(int index, bool passed)
    {
        if (index < 0 || index >= _testSegments.Count) return;
        _testSegments[index].Background = new SolidColorBrush(
            passed
                ? global::Windows.UI.Color.FromArgb(255, 76, 175, 80)   // green
                : global::Windows.UI.Color.FromArgb(255, 244, 67, 54)); // red
    }

    /// <summary>
    /// Colors the segment at <paramref name="index"/> yellow to indicate a skipped fixture.
    /// </summary>
    public void MarkFixtureSkipped(int index)
    {
        if (index < 0 || index >= _testSegments.Count) return;
        _testSegments[index].Background = new SolidColorBrush(
            global::Windows.UI.Color.FromArgb(255, 255, 193, 7)); // amber/yellow
    }

    public ReactorHost CreateHost()
    {
        var host = new ReactorHost(_window);
        if (_contentArea is not null)
            host.ContentTarget = _contentArea;
        s_createdHosts.Add(new WeakReference<ReactorHost>(host));
        return host;
    }

    // Hosts the current fixture built with CreateHost, which Render drains alongside the
    // primary window's host (issue #1679). Weak, so the tracker never roots a host a fixture
    // disposed. Scoped to one fixture: the harness never disposes these hosts,
    // so a process-wide list would make every Render wait on every earlier fixture's host.
    private static readonly List<WeakReference<ReactorHost>> s_createdHosts = new();

    /// <summary>Stops <see cref="Render"/> waiting on hosts from the previous fixture.</summary>
    internal static void ForgetCreatedHosts() => s_createdHosts.Clear();

    /// <summary>Entries currently tracked for <see cref="Render"/>, live or not.</summary>
    internal static int TrackedCreatedHostCount => s_createdHosts.Count;

    /// <summary>The hosts <see cref="Render"/> drains: the primary window's, plus this fixture's live CreateHost hosts.</summary>
    private static List<ReactorHost> HostsToDrain()
    {
        var hosts = new List<ReactorHost>(s_createdHosts.Count + 1);
        if (ReactorApp.PrimaryWindow?.Host is { } primary)
            hosts.Add(primary);
        // One pass prunes collected or disposed entries and collects the rest.
        s_createdHosts.RemoveAll(weak =>
        {
            if (!weak.TryGetTarget(out var host) || host.IsDisposed) return true;
            if (!hosts.Contains(host)) hosts.Add(host);
            return false;
        });
        return hosts;
    }

    private static bool AllIdle(List<ReactorHost> hosts) => hosts.TrueForAll(static host => host.IsIdle);

    /// <summary>
    /// Places arbitrary content into the test content area (below the TitleBar).
    /// Use this instead of setting Window.Content directly to avoid overwriting
    /// the TitleBar and progress bar.
    /// </summary>
    public void SetContent(UIElement? content)
    {
        if (_contentArea is not null)
            _contentArea.Child = content;
        else
            _window.Content = content;
    }

    // -- TAP assertion helpers -------------------------------------------

    public void Check(string name, bool result)
    {
        _checks++;
        if (result)
            Console.WriteLine($"ok {name}");
        else
        {
            Console.WriteLine($"not ok {name} - assertion failed");
            _failures++;
        }
    }

    /// <summary>
    /// <see cref="Check(string, bool)"/>, but carries the inputs into the failure line.
    /// </summary>
    /// <remarks>
    /// <para>TAP <c>#</c> comment lines are diagnostics, and the reporting layers drop them:
    /// <c>SelfTestBatch</c>'s parser keeps only lines starting <c>ok</c> / <c>not ok</c>, so a
    /// fixture that logs its inputs with <c>Console.WriteLine("# …")</c> still surfaces as a
    /// bare "assertion failed" in the MSTest detail. That is only visible in the raw TAP fast
    /// loop.</para>
    /// <para>Use this for a check whose inputs are not recoverable from the check name — a live
    /// resource URI, a resolved path, an identity read off the running package. A verdict
    /// without its inputs says something is wrong without saying which half disagreed.</para>
    /// <para><paramref name="detail"/> is emitted after the name, where the batch parser
    /// already tolerates arbitrary text: attribution reads the first token only.</para>
    /// </remarks>
    public void Check(string name, bool result, string detail)
    {
        _checks++;
        if (result)
            Console.WriteLine($"ok {name}");
        else
        {
            Console.WriteLine($"not ok {name} - assertion failed: {Sanitize(detail)}");
            _failures++;
        }
    }

    /// <summary>Keeps a detail string on one TAP line so the parser cannot mis-split it.</summary>
    private static string Sanitize(string detail) =>
        detail.Replace("\r", " ", StringComparison.Ordinal)
              .Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>
    /// Emits a TAP "skipped" line for a check this run cannot make, without counting it as a pass
    /// OR a failure. The assertion stays explicit in the log instead of being silently dropped.
    ///
    /// <para><b>A skip is not an assertion, and the reporting layer now says so.</b> The
    /// directive below is a TAP payload, and <c>SelfTestBatch</c> used to discard it: any line
    /// starting <c>ok </c> satisfied the parser's <c>sawChecksForCurrent</c> guard — the flag whose
    /// whole purpose is to catch a fixture that asserted nothing. So a fixture whose only output
    /// was a skip reported <b>PASSED</b>, indistinguishable from one that ran and passed
    /// (issue #1061). It is now reported <b>SKIPPED</b>: amber in the title bar, counted in the
    /// Host's <c># Total skipped fixtures:</c> trailer, and surfaced as an MSTest skip rather than
    /// a green tick.</para>
    ///
    /// <para><b>Three legitimate reasons to skip</b>, all in use today, and the reason a skip is
    /// reported rather than failed differs for each:
    /// <list type="bullet">
    ///   <item><description><i>Undeterminable precondition.</i> The machine cannot answer the
    ///     question — <c>GetCursorPos</c> on a non-interactive desktop, DWM corner attributes on
    ///     Windows 10, focus on a headless harness. Failing these would redden the suite on
    ///     exactly the machines the skip was introduced to accommodate.</description></item>
    ///   <item><description><i>Coverage owned by another tier.</i> Live input cannot be
    ///     synthesized in-process, so the leg is asserted by the E2E suite instead — e.g.
    ///     <c>EventStateSplit_RawHatch_HandledChildParentStillFires</c>. The behaviour <i>is</i>
    ///     covered; not here.</description></item>
    ///   <item><description><i>A tracked product gap.</i> A real defect with an issue number, e.g.
    ///     <c>"issue #942 - decorator retags the target"</c>. Here the product genuinely is broken
    ///     — the skip is a deliberate, referenced deferral, not a claim of health.</description>
    ///   </item>
    /// </list>
    /// Because the third case exists, <b>a skipped fixture must never be read as evidence the
    /// product works</b> — only that this run did not establish otherwise. That is precisely why
    /// reporting it as PASSED was a bug worth fixing, and why SKIPPED is not simply a nicer green.
    /// Put the reason in <paramref name="reason"/>, with an issue number when there is one; it is
    /// the only thing a reader of the skip report gets.</para>
    ///
    /// <para><b>Prefer an observable precondition over a bare skip.</b> When the precondition
    /// <i>can</i> be asserted, assert it first and skip only the leg that genuinely cannot be
    /// observed — see <c>NativeDockingA11yFixture.cs</c>, which does
    /// <c>H.Check(focusStartsOutside)</c> before its <c>H.Skip</c> + <c>return</c>. That shape
    /// keeps a real red available for the case where the harness itself broke.</para>
    /// </summary>
    public void Skip(string name, string reason)
    {
        _skips++;
        Console.WriteLine($"ok {name} # SKIP {reason}");
    }

    public void Check(string name, Func<bool> test)
    {
        try { Check(name, test()); }
        catch (Exception ex)
        {
            _checks++;
            Console.WriteLine($"not ok {name} - {ex.GetType().Name}: {ex.Message}");
            _failures++;
        }
    }

    public async Task CheckAsync(string name, Func<Task<bool>> test)
    {
        try { Check(name, await test()); }
        catch (Exception ex)
        {
            _checks++;
            Console.WriteLine($"not ok {name} - {ex.GetType().Name}: {ex.Message}");
            _failures++;
        }
    }

    // -- Render / timing -------------------------------------------------

    /// <summary>
    /// Waits for the primary window's host and every live host this fixture made with
    /// <see cref="CreateHost"/> to finish all pending render passes, then forces a
    /// synchronous WinUI layout update so ActualWidth/ActualHeight are current.
    /// Pass a non-zero <paramref name="ms"/> only for genuinely async operations
    /// (e.g. WebView2 initialization) that need wall-clock time beyond the render.
    /// </summary>
    public static async Task Render(int ms = 0)
    {
        // Bounded convergence loop. A single (WaitForIdle → UpdateLayout →
        // Low-yield → UpdateLayout) pass drains one wave of WinUI's lazy
        // realization: TabView selecting a pane → its ContentPresenter
        // realizes → the pane's body mounts. But composed surfaces (a Reactor
        // DockManager whose pane content is another DockManager, or a TabView
        // inside a TabView) need MULTIPLE waves because each wave's mount
        // schedules the next wave's Normal-priority realization message.
        //
        // We loop until Reactor reports idle AND we've done at least
        // `minPasses` rounds (so purely WinUI-driven multi-wave realization
        // — which doesn't necessarily touch Reactor's renderPending flag —
        // still gets enough dispatcher drain). Steady state (one-wave trees)
        // exits after pass 2 with no real cost: WaitForIdleAsync short-
        // circuits when Reactor was already idle and UpdateLayout is a no-op
        // when nothing's dirty.
        //
        // The single Low-yield + 16ms Delay combo was previously load-
        // bearing for ~98.4% of fixtures; the multi-wave NativeDocking sites
        // (TabView → nested DockManager → nested TabView) were the remaining
        // ~1.6% flake source observed in 1000-iteration stress runs.
        //
        // The hosts drained are the primary window's plus every live host the
        // current fixture made with H.CreateHost (issue #1679), so a state
        // change inside a fixture's own host is awaited like one in the
        // primary host. A host built with `new ReactorHost(...)` is not
        // tracked; its fixture drains it with host.WaitForIdleAsync().
        var dq = DispatcherQueue.GetForCurrentThread();
        const int minPasses = 2;
        const int maxPasses = 4;

        List<ReactorHost> hosts = [];
        int pass = 0;
        for (; pass < maxPasses; pass++)
        {
            // Re-read each pass: a host may have been disposed since the last one.
            hosts = HostsToDrain();
            foreach (var host in hosts)
                await host.WaitForIdleAsync();

            // Re-read window content each pass — an async mount may have
            // replaced it between passes.
            (_currentWindow?.Content as UIElement)?.UpdateLayout();

            // Yield once at Low priority AFTER UpdateLayout so any
            // Normal-priority TabView content-realization messages scheduled
            // by the layout pass drain before we probe.
            var yieldTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!dq.TryEnqueue(DispatcherQueuePriority.Low, () => yieldTcs.SetResult()))
                yieldTcs.SetResult();
            await yieldTcs.Task;

            // Re-run layout in case the just-realized content needs an
            // arrangement pass (e.g. a Memo body that mounted during the
            // yield needs to size its TextBlocks before FindText can match
            // by exact-text).
            (_currentWindow?.Content as UIElement)?.UpdateLayout();

            // Stability gate: at least `minPasses` rounds AND every drained host idle.
            // A nested sub-host that bumpTicks during realization flips
            // IsIdle false → loop until it settles or we hit the cap.
            if (pass + 1 >= minPasses && AllIdle(hosts)) break;
        }

        // Diagnostic: if we exited at the cap and a host is still
        // non-idle, surface a TAP comment so the next flake is greppable
        // instead of silent. Mirrors WaitForIdleAsync's yield-cap log.
        if (pass >= maxPasses && !AllIdle(hosts))
            Console.WriteLine("# Harness.Render exited at maxPasses while a host was still non-idle");

        // Small breathing room for the compositor to finish processing
        // visual tree changes. Without this, rapid fixture transitions can
        // outpace the WinUI compositor and cause native segfaults.
        await Task.Delay(16 + ms);
    }

    /// <summary>
    /// Pumps render passes until <paramref name="condition"/> holds, re-evaluating
    /// it on the live visual tree after each pass. Returns true once it holds, or
    /// false if it never does within <paramref name="maxPasses"/>.
    ///
    /// This is the contention-proof alternative to asserting against a one-shot
    /// snapshot taken right after a single <see cref="Render"/>. WinUI surfaces
    /// like nested DockManager/TabView realize their inner content over multiple
    /// dispatcher waves that Reactor's idle predicate cannot observe, so a fixed
    /// wave count can be outpaced on a contended CI runner. Looping a re-queried
    /// predicate against real pumps converges regardless of how many waves the
    /// runtime takes (the NativeAOT host consistently needs one more than JIT).
    ///
    /// The predicate MUST re-query the tree each call (e.g. call
    /// <see cref="FindText"/>/<see cref="FindControl{T}"/> inside it) — passing a
    /// value captured from an earlier snapshot defeats the loop.
    ///
    /// Pass a non-zero <paramref name="perPassMs"/> for conditions that need
    /// wall-clock time per pass (e.g. waiting for an exit transition to play out).
    /// </summary>
    public static async Task<bool> WaitFor(Func<bool> condition, int maxPasses = 25, int perPassMs = 0)
    {
        for (int i = 0; i < maxPasses; i++)
        {
            if (condition()) return true;
            await Render(perPassMs);
        }
        return condition();
    }

    /// <summary>
    /// Like <see cref="WaitFor"/>, but bounded by wall-clock time instead of a pass
    /// count. Use it for conditions completed by something outside the dispatcher's
    /// control — a compositor <c>ScopedBatch.Completed</c>, a native window message —
    /// whose latency on a software-rendered CI VM has a long tail that no pass count
    /// tracks (a pass costs 2-4 dispatcher drains plus <paramref name="perPassMs"/>,
    /// and that cost itself varies with load). Returns as soon as the condition holds,
    /// so a generous <paramref name="timeoutMs"/> costs nothing when healthy.
    /// </summary>
    public static async Task<bool> WaitForWithin(Func<bool> condition, int timeoutMs, int perPassMs = 16)
    {
        var sw = global::System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return true;
            await Render(perPassMs);
        }
        return condition();
    }

    private static Window? _currentWindow;

    // -- VisualTree query helpers ----------------------------------------

    /// <summary>Search root: the content area (below TitleBar) if set up, else Window.Content.</summary>
    private DependencyObject? SearchRoot => (DependencyObject?)_contentArea?.Child ?? _window.Content;

    public T? FindControl<T>(Func<T, bool> predicate) where T : DependencyObject
    {
        var root = SearchRoot;
        if (root is null) return default;
        return FindInTree(root, predicate);
    }

    public List<T> FindAllControls<T>(Func<T, bool> predicate) where T : DependencyObject
    {
        var results = new List<T>();
        var root = SearchRoot;
        if (root is not null)
            FindAllInTree(root, predicate, results);
        return results;
    }

    public Button? FindButton(string label)
        => FindControl<Button>(b => b.Content is string s && s == label);

    public TextBlock? FindText(string text)
        => FindControl<TextBlock>(tb => tb.Text == text);

    public TextBlock? FindTextContaining(string substring)
        => FindControl<TextBlock>(tb => tb.Text?.Contains(substring) == true);

    public int CountControls<T>() where T : DependencyObject
        => FindAllControls<T>(_ => true).Count;

    // -- Interaction helpers ----------------------------------------------

    /// <summary>
    /// Invokes the <see cref="Button"/> whose Content equals <paramref name="label"/>.
    ///
    /// <para>Throws when the button is missing OR disabled. A fixture is a stimulus followed
    /// by an assertion, so a stimulus that silently does not land leaves the assertion
    /// measuring the UNSTIMULATED state — and every assertion of the form "X was left
    /// alone" / "X was restored" / "X is still within tolerance" passes on that state. The
    /// fixture then goes green having exercised nothing, and "clicked it" is byte-identical
    /// to "silently did nothing" at the call site (issue #1063).</para>
    ///
    /// <para>To assert that a disabled button ignores clicks, use
    /// <see cref="RequireButtonDisabled"/> — it too throws when the label is wrong, so the
    /// assertion cannot pass for the wrong reason.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">No such button, or the button is disabled.</exception>
    public void ClickButton(string label)
    {
        var btn = RequireButton(nameof(ClickButton), label);
        if (!btn.IsEnabled)
            throw new InvalidOperationException(
                $"{nameof(ClickButton)}(\"{OneLine(label)}\"): the Button is disabled, so the click was NOT " +
                $"delivered. If the fixture means to prove that a disabled button ignores clicks, " +
                $"call {nameof(RequireButtonDisabled)} instead.");

        InvokeButton(btn);
    }

    /// <summary>
    /// Asserts that the button carrying <paramref name="label"/> is present but disabled —
    /// and therefore that no click can land on it. Deliberately does NOT click.
    ///
    /// <para>This is the sanctioned way to prove "a disabled button ignores clicks". It
    /// throws in BOTH failure directions: a wrong label and an unexpectedly ENABLED button
    /// are each a broken fixture. That is why it returns <c>void</c> rather than a
    /// <c>bool</c> — a returned flag can be dropped at the call site, and a silently
    /// ignorable signal is precisely the defect this guard exists to prevent (issue #1063).
    /// Reintroducing one here would rebuild the bug inside its own fix.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">No such button, or the button is enabled.</exception>
    public void RequireButtonDisabled(string label)
    {
        var btn = RequireButton(nameof(RequireButtonDisabled), label);
        if (btn.IsEnabled)
            throw new InvalidOperationException(
                $"{nameof(RequireButtonDisabled)}(\"{OneLine(label)}\"): the Button is ENABLED, but the " +
                $"fixture expected it to be disabled. A real click would land here, so whatever the " +
                $"fixture asserts next about nothing having happened would be measuring the wrong thing.");
    }

    /// <summary>
    /// Flips the <see cref="CheckBox"/> whose Content equals <paramref name="label"/>.
    /// Throws when there is no such CheckBox, for the reasons in <see cref="ClickButton"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">No CheckBox carries <paramref name="label"/>.</exception>
    public void ToggleCheckBox(string label)
    {
        var cb = FindControl<CheckBox>(c => c.Content is string s && s == label)
            ?? throw new InvalidOperationException(
                $"{nameof(ToggleCheckBox)}(\"{OneLine(label)}\"): no CheckBox with that Content is in the " +
                $"visual tree. {DescribeContent<CheckBox>("CheckBox")}");

        cb.IsChecked = cb.IsChecked is not true;
    }

    private Button RequireButton(string caller, string label)
        => FindButton(label)
           ?? throw new InvalidOperationException(
               $"{caller}(\"{OneLine(label)}\"): no Button with that Content is in the visual tree. " +
               DescribeContent<Button>("Button"));

    private static void InvokeButton(Button btn)
    {
        var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(btn);
        var invokeProvider = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
            peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
        invokeProvider.Invoke();
    }

    /// <summary>
    /// "3 Button(s) present: "Save", "Cancel", "Reset"." — turns a crash line into a fix
    /// without a debugger attach, the way <c>UiElementResolver.FindByName</c> does for E2E.
    /// </summary>
    private string DescribeContent<T>(string kind) where T : ContentControl
    {
        var all = FindAllControls<T>(_ => true);
        if (all.Count == 0) return $"No {kind} is mounted at all.";

        var labels = all
            .Select(c => c.Content is string s ? $"\"{OneLine(s)}\"" : $"<{c.Content?.GetType().Name ?? "null"}>")
            .Take(20)
            .ToList();
        var more = all.Count > labels.Count ? $", \u2026 (+{all.Count - labels.Count} more)" : "";
        return $"{all.Count} {kind}(s) present: {string.Join(", ", labels)}{more}.";
    }

    /// <summary>
    /// Escapes the characters that would break the single-line TAP record this text ends up
    /// in. A throw from here surfaces as <c>not ok &lt;n&gt; &lt;fixture&gt;_CRASH - &lt;msg&gt;</c>
    /// (SelfTestRunner.cs), and SelfTestBatch.ParseTap reads that stream line by line — so a
    /// raw newline inside a control label would split one failure into two records and the
    /// tail could be re-read as a forged <c>ok</c> / <c># Total failures:</c> line.
    /// </summary>
    private static string OneLine(string s)
        => s.Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    // -- Tree walking ----------------------------------------------------

    private static T? FindInTree<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        if (root is T match && predicate(match)) return match;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindInTree(VisualTreeHelper.GetChild(root, i), predicate);
            if (found is not null) return found;
        }
        return null;
    }

    private static void FindAllInTree<T>(DependencyObject root, Func<T, bool> predicate, List<T> results) where T : DependencyObject
    {
        if (root is T match && predicate(match)) results.Add(match);
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
            FindAllInTree(VisualTreeHelper.GetChild(root, i), predicate, results);
    }
}

// Windows taskbar progress uses core's AOT-safe
// Microsoft.UI.Reactor.Hosting.Shell.ITaskbarList3 / TaskbarComSingleton
// (see _taskbar init in SetupTitleBar) — no duplicate [ComImport] shim here.
