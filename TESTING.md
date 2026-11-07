# Testing Reactor

Reactor has four test suites. Each lives in its own project, so there are no filters to remember — one command per suite.

| # | Suite | Project | Runner | What it tests |
|---|-------|---------|--------|---------------|
| 1 | **Unit** | `tests/Reactor.Tests` | xUnit (MTP) | Algorithms, reconciliation, Yoga layout, hooks, D3 — no WinUI window |
| 2 | **Selftest** | `tests/Reactor.SelfTests` | MSTest (MTP; wraps TAP subprocess) | Full reconciler pipeline against real WinUI controls, in-process |
| 3 | **Packaged selftest** | `tests/Reactor.PackagedTests` | MSTest (MTP; wraps TAP subprocess) | The same fixtures under **MSIX package identity** |
| 4 | **E2E** | `tests/Reactor.AppTests` | MSTest (MTP) + winapp ui | Cross-process UIA validation, real user input |

Every suite runs on **Microsoft.Testing.Platform**. `global.json` sets
`test.runner` to `Microsoft.Testing.Platform` because xunit.v3 v4 dropped the
VSTest bridge; the MSTest projects set `EnableMSTestRunner` so they speak the
same protocol. The suite commands below are unchanged — MTP still takes the
project positionally — but the VSTest-era *flags* have MTP spellings (see
[Flag translation](#flag-translation)).

## Four commands

```bash
# 1. Unit
dotnet test tests/Reactor.Tests -p:Platform=x64

# 2. Selftest (in-process WinUI, ~10s; no filter needed)
dotnet test tests/Reactor.SelfTests

# 3. Packaged selftest (registers an MSIX layout; needs Developer Mode)
dotnet test tests/Reactor.PackagedTests -p:Platform=x64

# 4. E2E (requires the winapp CLI)
dotnet test tests/Reactor.AppTests

# All four
dotnet test tests/Reactor.Tests -p:Platform=x64 && dotnet test tests/Reactor.SelfTests && dotnet test tests/Reactor.PackagedTests -p:Platform=x64 && dotnet test tests/Reactor.AppTests
```

`Reactor.SelfTests` and `Reactor.AppTests` declare a `ProjectReference` to `Reactor.AppTests.Host` with `ReferenceOutputAssembly="false"`, so `dotnet test` rebuilds the Host first. No stale binaries. `Reactor.PackagedTests` does the same for `Reactor.PackagedTests.Host`.

For `Reactor.DocPipeline.Tests`, see [Running the doc pipeline tests](docs/contributing/doc-pipeline.md#running-the-doc-pipeline-tests).

## Keeping test projects connected to CI

When adding a test project, declare `<IsTestProject>true</IsTestProject>` in its
csproj and add a direct, single-command `dotnet test` step in an unrestricted PR
workflow. `CiTestProjectCoverageTests` checks this wiring recursively. For a suite
intentionally excluded from PR testing, keep the declaration and add its
repository-relative csproj path and a reason to `PrTestExemptions` in that test
class. Follow the gate's failure diagnostics, and check CI results to confirm
tests ran. Steps mentioning `TESTINGPLATFORM_EXITCODE_IGNORE` anywhere in their
workflow or command are rejected. The check uses literal csproj XML without
evaluating imports, SDK defaults, or `if`/`needs` reachability.

## Flag translation

The suites moved to Microsoft.Testing.Platform when xunit.v3 v4 removed VSTest
support, so the old `dotnet test` flags have new spellings. The extension
packages are already referenced by the projects that need them.

| VSTest (before) | MTP (now) | Needs |
|---|---|---|
| `dotnet test <proj>` | `dotnet test <proj>` *(unchanged — the project is still positional; `--project` also works)* | — |
| `--logger "console;verbosity=normal"` | *(drop it — terminal output is always on)* | — |
| `--logger "trx;LogFileName=x.trx"` | `--report-trx --report-trx-filename x.trx` | `Microsoft.Testing.Extensions.TrxReport` |
| `--results-directory <dir>` | `--results-directory <dir>` *(unchanged)* | — |
| `--blame-hang-timeout 180s --blame-hang-dump-type none` | `--hangdump --hangdump-timeout 180s --hangdump-type None` | `Microsoft.Testing.Extensions.HangDump` |
| `--filter "FullyQualifiedName~Foo"` **(xUnit)** | `--filter-class "*Foo*"` (also `--filter-method`, `--filter-namespace`, `--filter-not-class`) | — |
| `--filter "Category=Perf"` **(xUnit trait)** | `--filter-trait "Category=Perf"` | — |
| `--filter "ClassName=Foo"` **(MSTest)** | `--filter "ClassName=Foo"` *(unchanged — MSTest keeps the VSTest expression syntax)* | — |

> The two families are not interchangeable in both directions, so the failure is
> asymmetric. MSTest **rejects** xUnit's `--filter-class` with exit code 5
> (invalid arguments) rather than silently running everything. xUnit is the
> lenient one: it accepts both its own `--filter-*` family **and** the VSTest
> `--filter` expression, so an older `--filter "FullyQualifiedName~Foo"` still
> works against the xUnit suites and selects the same tests. The `--filter-*`
> spellings are preferred for new commands, but a surviving `--filter` on an
> xUnit suite is stale style, not breakage.
>
> Verified on this tree: `--filter "FullyQualifiedName~SwallowedErrorAudit"` and
> `--filter-class "*SwallowedErrorAudit*"` both select the same 11 tests, and
> `--filter-class` against `tests/Reactor.SelfTests` exits 5.

### MSBuild switches are not `dotnet test` switches

Every flag on a `dotnet test` command line is handled by one of two layers, and it
matters which:

1. **`dotnet test` itself** recognises a set of options and uses them to drive the build
   and the run — `-p:` / `--property`, `-c`, `-f`, `-r`, `-a` / `--arch`, `--os`, `-v`,
   `-e`, `-t:` / `-target:`, `--no-build`, `--no-restore`, `-bl`.
2. **Everything else is forwarded verbatim to the test executable**, where MTP and the
   xUnit runner parse it. That is not a failure mode — it is how the whole table above
   works. `--filter-class`, `--parallel`, `--max-threads`, `--report-trx` and `--hangdump`
   are all forwarded, and all valid.

The run breaks only when a token is recognised by **neither** layer. MTP then rejects it as
an unknown option and exits **5 (`InvalidCommandLine`)** before a single test runs.
MSBuild-only switches are the common way to land in that gap: they look like build flags,
but `dotnet test` does not accept them and the test host has never heard of them.

| Handled by `dotnet test` | Forwarded, and valid | Recognised by neither — breaks the run |
|---|---|---|
| `-p:` / `--property`, `-c`, `-f`, `-r`, `-a` / `--arch`, `--os`, `-v`, `-e`, `-t:` / `-target:`, `--no-build`, `--no-restore`, `-bl`, `--results-directory`, `--minimum-expected-tests` | `--filter`, `--filter-class`, `--filter-trait`, `--parallel`, `--max-threads`, `--report-trx`, `--hangdump` | `-m` / `-maxcpucount`, `-nodereuse` / `-nr`, `--nologo`, `-warnaserror`, `-graphBuild` |

Two of these are counter-intuitive enough to call out. `--nologo` is a real `dotnet build`
switch and reads like a harmless one, but `dotnet test` does not accept it, so it kills the
run exactly like `-m:1`. Conversely `-t:`/`-target:` **is** accepted, even though
`dotnet test --help` does not list it — so "not in `--help`" is not a reliable test for
whether a flag is safe. When in doubt, run the command against a known-passing filter and
check that the test count is non-zero.

Environment variables are not argv tokens, so `MSBUILDDISABLENODEREUSE=1` is safe. The test
host does inherit it — child processes inherit the environment — but it is never parsed as
an MTP option, which is what the rejection above turns on.

So when a build needs `-m:1 -nodereuse:false` (the `CS2012 …\intermediatexaml\Microsoft.UI.Reactor.dll`
race — see [`AGENTS.md`](AGENTS.md) field notes), split the command in two:

```bash
dotnet build tests/Reactor.Tests -p:Platform=x64 -p:SkipSignaturesGen=true -m:1 -nodereuse:false
dotnet test  tests/Reactor.Tests --no-build -p:Platform=x64
```

**Recognising the failure.** Nothing prints *why* the command line was rejected — the test
host's message is not surfaced — so the run looks like this, and the summary prose scans as
green even though nothing ran:

```text
...\Reactor.Tests.dll (net10.0-windows10.0.22621.0) Zero tests ran
Test run summary: Zero tests ran
  error: 1
  total: 0   failed: 0   succeeded: 0   skipped: 0
```

The reliable tell is the module label. A run that started prints the handshake-derived
`net10.0|x64`; a rejected one falls back to the project's full
`net10.0-windows10.0.22621.0`, because the test host died before its handshake. Exit 5 is
*invalid command line* — the same code MSTest returns for `--filter-class` above — and is
**not** MTP's zero-tests policy, which is exit 8. (Issue #1140.)

## When to write which test

| If you're testing… | Write a… |
|---|---|
| An algorithm, pure function, record equality, hook bookkeeping, D3 math — anything that doesn't need a WinUI window | **Unit test** in `tests/Reactor.Tests/` |
| How an element mounts/updates against a real WinUI control, layout math against real Yoga+XAML, reconciler behavior end-to-end, assertions via `VisualTreeHelper` | **Selftest fixture** in `tests/Reactor.AppTests.Host/SelfTest/Fixtures/` (registered in `SelfTestFixtureRegistry`, wrapped by a `[TestMethod]` in `SelfTestBatch`) |
| Real user input (clicks, keystrokes, tab navigation), UIA properties as seen by assistive tech, cross-process behavior, XAML Island interop | **E2E test** in `tests/Reactor.AppTests/Tests/` |
| Anything that changes under **MSIX package identity** — `ms-appx:` resolution, `Package.Current`, MRT lookups, `PackageRuntime.IsPackaged` branches | **Selftest fixture** as above, gated with `PackagedIdentityFixtures.RequirePackagedTier` **and** declared `SelfTestTier.Packaged` so the unpackaged tier does not run it |

Rule of thumb: start with a unit test. Drop to selftest only when you need a live control. Reach for E2E only when you need cross-process UIA — E2E is the slowest and flakiest tier.

### Mutation checks must prove the mutation ran

For native control-identity checks, compare the control's attached `ReactorState`
(`Reconciler.GetOrCreateReactorState`), not `RuntimeHelpers.GetHashCode` of a
C#/WinRT wrapper. A control carrying `ReactorState` keeps its wrapper until
unmount, detach or pool return, so a mounted control's wrapper survives GC. A
subtree dropped without an unmount is only collected by a full GC: its
native/state/wrapper cycle is broken by the runtime's reference-tracker walk,
which young collections skip, so use `GC.Collect()` (not `GC.Collect(0)`) when
asserting that one is collectible.

A fixture that deliberately exercises a second projection must call
`Harness.ReleaseWrapperForCollection(control)` before
`GC.Collect()` and keep the original wrapper out of the collecting method's
locals. The Stack/WrapGrid panel fixtures do this between observations and
assert both native identity and the reordered child sequence.

For a closed `CommandBarFlyout` GC regression (#1957), keep its target in the live
tree and collect before reading command controls into locals or lists. The commands
are factory-created controls, not mounted elements; the target's
`ReactorState.CommandBarFlyoutCommands` owns their retained wrappers. Leave that
production retention intact. To observe the original wrappers without retaining
them, use raw weak `GCHandle`s created in a `NoInlining` helper, as in
`CommandBarFlyoutCollectionFixtures`. A WinRT weak reference can resolve a fresh
projection and is not an oracle for the original managed wrapper.

Assert that gen2 collections actually occurred, labels survived, the flyout opened
through `ShowAt` or target invocation, and the current command callback ran. In each
case, keep a plain native `CommandBarFlyout` alive with an unreferenced `AppBarButton`
and require its original wrapper's weak handle to die under the same GC stimulus.
This collection control proves that unrooted commands are actually collected;
gen2 counts alone cannot establish that, especially for the allocation variant.
The explicit-retention positive control still verifies survival with test-owned
command references, but cannot establish the stimulus's effectiveness on its own.
Teardown checks keep the retired target alive while checking that it no longer
retains commands; callback and abandoned-target collectibility checks use full GC
and avoid keeping the objects under test in collecting locals.

Before interpreting a green mutation run, verify the source diff contains the intended edit at
exactly the target site, the build and test processes both exited successfully, and the product
assembly containing that source was rebuilt after the edit. Do not infer success by matching
stdout: pipelines can swallow failures and stale binaries can still report `Passed`.
CRLF-sensitive replacements, ambiguous anchors, failed compilation, node races, and
timestamp-preserving restores can all make a mutation look tested when it was absent or applied
elsewhere. After restoring, require `git status --porcelain` to match the pre-mutation state
rather than treating a subsequent passing test as proof of the restore.

### Judging whether a flake fix worked

N clean runs only support a fix if `(1-p)^N` is small for an observed failure rate with
`0 < p < 1`. At `p = 0.25`, three consecutive passes happen **42%** of the time, and roughly
`N = 10` is needed for ~95% confidence. Synthetic-input E2E tests for timing defects often have
`p` fixed at `0` or `1` by queue ordering; reruns then have zero statistical power, so
mutation-test the detector instead. Prefer a *mechanism* that explains the observed failure text
over any number of green runs; run counts corroborate a cause, they don't establish one.

**Budget increases only refute one class of race.** Raising a poll/wait budget and still failing
rules out "we sampled too early". It does not rule out an event that never fires, an ordering
race decided before the first poll, or a lost wakeup — all budget-insensitive. The sound
conclusion is "not a *too-short-poll* problem", which is narrower than "not a race". Don't let
the narrower finding promote a fixture into an "environmental" bucket it then stops being
investigated in; confirm that label by running it on a quiet machine with a known
window-manager state, and only apply it if it goes clean there.

---

## 1. Unit tests (`tests/Reactor.Tests`) — xUnit

xUnit tests covering framework internals **without a WinUI window**: element creation, reconciliation algorithms (LIS, keyed/positional), Yoga layout, localization, property hashing, control pooling, hooks, D3 charting math.

**When to run:** after any code change. Fast, no prerequisites beyond the .NET SDK.

```bash
dotnet test tests/Reactor.Tests

# Run a specific test class
dotnet test tests/Reactor.Tests --filter-class "*ReconcilerMountUpdateTests*"
```

### Checking XML documentation in `Reactor.Tests`

`Reactor.Tests` generates XML documentation by default. Release builds,
including the CI solution build, fail on malformed XML (`CS1570`) or unresolved
`cref` references (`CS1574`). Fix `CS1570` first so the compiler can report the
remaining documentation diagnostics. Missing member documentation (`CS1591`)
is permitted. See [issue #1053](https://github.com/microsoft/microsoft-ui-reactor/issues/1053).

### Committed index generation and verification

Run generation and verification separately. `ApiIndexGeneratorTests.Index_IsUpToDate`
compares both the primary API index and the plugin copy.
The API and Search index tests only compare the committed files and never rewrite them.

From the repo root, generate with `mur --regen-api` (both API copies) or
`dotnet run --project tools/Reactor.SearchIndex` (the Gallery search index), then verify:

```powershell
dotnet test tests/Reactor.Tests -p:Platform=x64 -p:SkipSignaturesGen=true -p:SkipReactorApiGen=true --filter-class "*Tooling.ApiIndexGeneratorTests" --filter-method "*Index_IsUpToDate"
dotnet run --project tools/Reactor.SearchIndex -- --check
```

Use `-p:Platform=ARM64` for the API test on ARM64. Keep both `Skip*` build properties:
without them, the build can regenerate an API index before the test gets to compare it.

### Console-mutating tests need collection isolation

Tests that write to `Console.Out`/`Console.Error` must be grouped with `[Collection("ConsoleTests")]` to prevent cross-test interference.

### Running the suite under a non-en-US locale

The CI runner's locale is `en-US`, so an *unpinned* test is structurally blind to culture-sensitive defects — a machine-readable string built with the ambient culture, or a test asserting an en-US literal against a deliberately culture-sensitive path. Both stay green in CI and fail only on a contributor's machine. Issue #1159 was exactly this: `D3Color.ToRgb()` emitted `rgba(128, 64, 32, 0,5)` on every comma-decimal locale, and 12 tests failed for anyone outside en-US.

There are two complementary tools, and they do different jobs.

**1. `[CulturedFact]` — pins one test, and runs in CI.** Because the runner sets the culture per test case, a `[CulturedFact(new[] { "nl-NL" })]` guard bites on the en-US CI runner too. That is what makes it a regression gate rather than a local convenience. It replaces `[Fact]`, and the culture is appended to the test's display name (`MyTest[nl-NL]`), so a failure says which culture.

Note the constructor takes a `string[]` — the trailing parameters are compiler-supplied caller info, so it cannot be `params`:

```csharp
[CulturedFact(new[] { "nl-NL" })]
public void Formats_With_Comma_Decimal_Separator() { … }
```

Which culture to pin, and why it matters — picking the wrong one produces a test that cannot fail:

- **`en-US`** when the formatted literal is *incidental* — the test covers a branch and merely needs a stable string. This makes an otherwise silently host-dependent expectation explicit.
- **A comma-decimal culture (e.g. `nl-NL`)** when the point *is* that the product honours the ambient culture. An en-US pin cannot prove that: invariant and en-US format identically, so the assertion holds whichever the product uses. Only the comma output discriminates.

`CellRenderersTests` carries both halves of that pair as a worked example: `FormatValue_Format_With_Decimal` (en-US, incidental literal) and `FormatValue_Honors_CurrentCulture_Not_Invariant` (nl-NL, proves the contract). Flipping `CellRenderers.FormatValue` to invariant reddens only the second.

**2. `REACTOR_TESTS_CULTURE` — sweeps the whole suite for tests nobody thought to pin.** `[CulturedFact]` only protects code someone already suspected. This env var re-runs *everything* under another locale, which is how you find the next #1159:

```powershell
$env:REACTOR_TESTS_CULTURE = 'nl-NL'
dotnet test tests/Reactor.Tests --no-build -p:Platform=x64
```

`TestSetup.Initialize()` (the `[ModuleInitializer]`) applies it as the assembly's *default* culture, so a `[CulturedFact]` test still overrides it. An unrecognised name, or a process running under invariant globalization, throws rather than silently leaving the run on en-US — a switch that quietly did nothing would report a meaningless pass.

Product code is the mirror image: pin `CultureInfo.InvariantCulture` for anything machine-readable (`rgba(...)`, SVG path data, a dev-tool table meant to read the same everywhere), and leave user-facing text — grid cells, screen-reader summaries — on the current culture.

### Repo lints ride in this tier

Some tests here parse repo *sources* with Roslyn rather than exercising Reactor at runtime, so a gallery or docs edit can fail `dotnet test tests/Reactor.Tests` with no code change at all. The ones under `Tooling/`:

| Test | Fails when |
|---|---|
| `GallerySnippetAgreementTests` | A `SampleCard` snippet uses a lowerCamelCase name that does not exist in the live code beside it — the snippet renamed, or the card did and the snippet did not. Direction is snippet → live only: a snippet may omit, it may not invent. |
| `GallerySampleLintTests` | An ItemsView view builder returns something other than an item-container root; a shape paints with `.Background(...)` instead of `Fill`/`Stroke`; or an `ms-appx` asset is missing or not copied to the output. Also checks [PUA glyph fonts](#pua-glyph-fonts-in-gallery-samples) in live gallery code and displayed snippets. |
| `SearchIndexGeneratorTests` | `samples/ReactorGallery/reactor-search-index.json` is stale. Regenerate with `dotnet run --project tools/Reactor.SearchIndex`. |
| `SearchIndexCoverageTests` | A routed Gallery card is missing or out of order in the index, or a [manifest entry](tests/Reactor.Tests/Tooling/SearchIndexCoverageTests.cs) no longer names a source card. This check still catches omissions after index regeneration. |

A snippet-agreement failure names the page, line, card title and identifier, and says which of the two sides to move. There is no allowlist: fix the snippet or fix the card.

#### PUA glyph fonts in gallery samples

`PuaStringContent_HasFontFamily` checks string content in `TextBlock`, named
text styles such as `Body` and `Caption`, and button factories such as
`Button`, `ToggleButton`, and `HyperlinkButton`. It checks live `ControlPages`
code and compile-time `SampleCard` snippets for `.FontFamily(...)` on the
element's own fluent chain. See the [Gallery authoring notes](samples/ReactorGallery/README.md#editing-sample-snippets).

Roslyn resolves compile-time constants in the page's context and skips
unreachable content in constant conditionals and simple switches. The lint
checks source, so runtime-generated snippets, runtime font values, and font
changes through record assignments are outside its scope.

After building the unit-test project, run the PUA checks with:

```powershell
dotnet test tests/Reactor.Tests --no-build -p:Platform=x64 --filter-class '*GallerySampleLintTests' --filter-method '*Pua*'
```

---

## 2. Selftest (`tests/Reactor.SelfTests`) — MSTest + TAP

In-process checks that run inside a real WinUI window at CPU speed. Each fixture (in `tests/Reactor.AppTests.Host/SelfTest/Fixtures/`) mounts UI via `ReactorHost`, runs assertions through `VisualTreeHelper`, and emits TAP to stdout. `SelfTestBatch` launches the Host subprocess, parses TAP, and maps each fixture to a `[TestMethod]` so MSTest reports them individually. This is the **only** way to test the reconciler end-to-end against real WinUI controls.

Content mounted with `H.SetContent` or `H.CreateHost()` is not hit-testable, so the machine's real mouse can't change the state a fixture checks. `FindElementsInHostCoordinates` from the window root skips it too; search from an element inside the fixture instead. Simulate hover through the control's `Simulate*` hooks, and put tests that need real pointer input in the E2E tier.

**When to run:** after reconciler, control mount/update, or any UI-related changes.

```bash
dotnet test tests/Reactor.SelfTests
```

For faster iteration with raw TAP output, you can bypass MSTest and run the Host directly:

```bash
# Raw TAP output
dotnet run --project tests/Reactor.AppTests.Host -- --self-test

# Filter by fixture name (a case-insensitive substring match, so a prefix works)
dotnet run --project tests/Reactor.AppTests.Host -- --self-test --filter "Flex"

# One CI shard: the k-th of n round-robin slices of the corpus
dotnet run --project tests/Reactor.AppTests.Host -- --self-test --shard 1/2
```

For several filters on the same edit, build the Debug host once. It builds Reactor through
its project reference. A separate Release build checks Release-only settings but does not
warm the Debug build. Stop on build failure so you don't run an old binary.

```powershell
dotnet build tests\Reactor.AppTests.Host -c Debug -p:Platform=x64
if ($LASTEXITCODE) { throw 'Host build failed' }
foreach ($filter in 'Flex', 'SourceMapReadPath_') {
    dotnet run --project tests\Reactor.AppTests.Host --no-build -c Debug -p:Platform=x64 -- --self-test --filter $filter
    if ($LASTEXITCODE) { throw "Selftest failed for $filter" }
}
```

### Sharding the corpus across runners

CI splits the selftest corpus across runners with `--shard <k>/<n>`: three for the Selftests and
Packaged Selftests jobs, four for AOT Selftests (its per-shard NativeAOT publish is the longest
fixed cost, so it needs the extra shard to finish with the others), and three for the Coverage
lanes. The split lives in
`tests/_shared/SelfTestShard.cs`, which both hosts and both wrappers compile.

- **It is a partition by construction.** Non-pinned fixtures are dealt round-robin in registry
  order, so each of them lands in exactly one shard and a new fixture needs no list edit.
- **Pinned controls run in every shard.** `SelfTestVerdict_OnlySkips_PositiveControl` and
  `Packaged_IdentityGuard` are what the wrappers' suite-level checks assert on.
- **The shard is selected before `--filter`**, so a fixture's shard does not depend on the filter.
- **A malformed spec exits 2** before anything runs. Failing open would run all or none of the
  suite while still looking sharded.

`--list-fixtures` honours `--shard` too, so discovery and the run select the same set. The wrappers
take the shard from `REACTOR_SELFTEST_SHARD=<k>/<n>` and run it with no other change. Two tests
make sure no shard quietly drops part of the suite:

- `Shards_PartitionTheCorpus` lists every shard and requires each non-pinned fixture in exactly one
  of them and the pinned controls in all of them. Unsharded runs check a 1/2 + 2/2 split, so the
  mechanism is proven locally too.
- `Run_CoversExactlyTheDiscoveredFixtures` requires the run's TAP plan to match discovery.

The AOT job and the coverage lanes run the Host directly, so they use
`tests/Reactor.AppTests.Host/Test-SelfTestShards.ps1` for the same partition check.

A tiny shard is also the quickest way to smoke-test the whole wrapper locally. With the projects
already built,
`$env:REACTOR_SELFTEST_SHARD='1/64'; dotnet test tests/Reactor.SelfTests -p:Platform=x64 --no-build --filter "ClassName~SelfTestBatch"`
ran 25 fixtures (1/64 of the corpus plus the pinned control) and the 8 suite-level checks in
about 20 seconds on a dev box.

> **PowerShell gotcha:** the Host is a GUI-subsystem exe. `$x = & $exe --list-fixtures` neither
> waits for it nor captures its output. Pipe the call instead:
> `& $exe --list-fixtures 2>&1 | ForEach-Object { "$_" }`.

### Not every test here wraps a TAP fixture

`SelfTestBatch` is the TAP wrapper, but the project also holds tests that drive the Host in
*different* modes because the thing under test is the process itself.
`ShutdownPolicyProcessLifetimeTests` is the current example: `--self-test` cannot answer
"did the process survive its last window closing?", because that Host terminates itself
when the run ends — and it cannot reach a code path guarded by
`Application.Current is ReactorApplication` at all, because inside the selftest Host that
is always true.

Two Host modes serve it:

| Mode | Question | Exit codes |
|---|---|---|
| `--shutdown-policy-probe <policy> [--with-tray] [--no-window] [--reopen] [--excluded-window] [--close-tray] [--legacy-run]` | Does the event loop outlive its last window (or a zero-surface startup)? | `42` still alive, `1` loop unwound, `45` reopen failed |
| `--shutdown-policy-gate-probe` | Does Reactor leave a *non*-Reactor `Application`'s lifetime alone? | `43` gate held, `44` gate violated, `46` inconclusive |

Every arm has a counterpart asserting the opposite outcome, so a "still alive" or "gate
held" result is a measurement rather than a probe that can only report one thing.

Reach for this shape only when in-process observation is structurally impossible — process
lifetime, startup ordering, a branch that depends on who owns the `Application`. Anything
you can see from inside a live window belongs in a fixture. Share `HostProcess` for
locating and running the Host so every mode agrees on where the binary lives; it reads the
configuration and TFM stamped into the test assembly by `Reactor.SelfTests.csproj`, so
`dotnet test -c Release` finds the Release Host rather than a stale Debug one.

### Fixture registration and TAP names

Register each fixture with one name and factory in the ordered `Registrations` table. SelfTest
uses `tests/Reactor.AppTests.Host/SelfTest/SelfTestFixtureRegistry.cs`. E2E uses
`tests/Reactor.AppTests.Host/FixtureRegistry.cs`. Keep the relative order of existing entries
because it determines SelfTest execution order and shard assignment, and E2E navigation order.

`--list-fixtures` lists only SelfTest fixtures for the current host tier.
`FixtureRegistryConsistencyTests` in `Reactor.Tests` checks both tables for duplicate fixture names, and that an entry carries `SelfTestTier.Packaged` exactly when its name has the `Packaged_` prefix.

Search the whole host tree for names from TAP output. *Fixture* names are registered in the table,
and the class they map to is often spelled differently (`CenterOnCurrent_UsesCursorMonitor`
maps to `CenterOnCurrentUsesCursorMonitor`). *Check* names come from `H.Check(...)` in the
fixture implementations.

| probe | blind spot |
|---|---|
| grep `SelfTest/Fixtures/` only | fixture names whose class name differs |
| grep `SelfTestFixtureRegistry.cs` only | check-only names — e.g. `WindowLevel_RuntimeFlip_Topmost`, `TabViewFill_Mounted`, `ExitTr_Removed` are all registry=0 |
| **grep `tests/Reactor.AppTests.Host/` whole** | A substring search can match a longer fixture name. Search for the full quoted fixture name. |

One blind spot survives even the whole-tree grep: check names built by interpolation —
`H.Check($"A11y_Role_{role}_Mounted", …)` — match no literal anywhere, so grepping the TAP name
you actually saw returns zero. Search the invariant stem (`A11y_Role_`) instead.

Both narrow probes return a *confident zero*, which reads as "this fixture doesn't exist" and
invites re-attributing a real flake as branch-local or renamed. Both directions were hit during
one flakiness audit, and the check-only example above is the assertion at the centre of issue
#927 — a rule that silently fails on the most-discussed flake in the audit is worse than no
rule, because its user has no reason to doubt the answer. Two probes with complementary blind
spots don't compose into coverage unless you run both, and if you're running both the
whole-tree grep is cheaper than remembering why.

### Skipping a check — `H.Skip` and the three-state verdict

A selftest fixture has **three** outcomes, not two. `H.Check(name, cond)` asserts;
`H.Skip(name, reason)` says *"I could not assert this here"* and emits `ok <name> # SKIP <reason>`.

| what the fixture emitted | Host title-bar | `dotnet test` verdict |
|---|---|---|
| ≥1 `H.Check`, none failed | green | **Passed** |
| any failed check | red | **Failed** |
| ≥1 `H.Skip` and **zero** checks | amber | **Skipped** (`Assert.Inconclusive`) |
| nothing at all | red | **Failed** — the Host emits `not ok <n> <fixture> - fixture ran to completion without emitting a single check or skip` |

A fixture that both checks and skips stays **Passed**; its skipped check names and reasons are
still listed in the run's skip report so a fixture cannot quietly erode to skipping everything
it used to assert.

The last row is enforced on **both** sides on purpose. The wrapper has always failed a silent
fixture, but the Host used to paint it green and emit no `not ok` line at all — so the two
disagreed, and the raw-TAP consumers had only the Host to go on. Since the AOT job greps
`^not ok `, a fixture that asserted nothing was invisible precisely where nothing was left to
correct it.

Until [#1061](https://github.com/microsoft/microsoft-ui-reactor/issues/1061) the third row
collapsed into the first: `ParseTap` treated any `ok ` line as evidence that the fixture had
asserted something, so a fully-skipped fixture was reported **PASSED** — the `# SKIP` directive
satisfied the very flag that exists to catch a fixture asserting nothing. Two anti-vacuity
mechanisms cancelled each other out.

**Prefer asserting the precondition, then skipping.** The strongest shape keeps a real check on
the environment probe itself, so the fixture still proves *something* and only the part that
genuinely cannot run is skipped (`NativeDockingA11yFixture.cs`):

```csharp
var ok = TryGetSomething(out var value);
H.Check("Probe_Succeeded", ok);          // a real assertion, runs everywhere
if (!ok) { H.Skip("Thing_Behaves", "probe unavailable on this desktop"); return; }
H.Check("Thing_Behaves", value == expected);
```

Three reasons to skip are legitimate, and they are **not** interchangeable when you read a result:

| reason | example | what a Skipped result means |
|---|---|---|
| Undeterminable precondition | `GetCursorPos` on a non-interactive desktop; DWM corners on Windows 10 | this machine cannot answer the question |
| Coverage owned by another tier | `EventStateSplit_RawHatch_HandledChildParentStillFires` — live KeyDown, asserted by E2E | covered, just not here |
| A tracked product gap | `"issue #942 - decorator retags the target"` | the product **is** broken; the skip is a referenced deferral |

Because the third row exists, **never read a skip as evidence the product works** — only that this
run did not establish otherwise. That is exactly why reporting one as PASSED was worth fixing, and
why SKIPPED is not just a politer green. Always put an issue number in the reason when there is
one; the reason string is all a reader of the skip report gets. And if you are reaching for a skip
to silence a flake, fix the flake instead — a skip makes the flake invisible rather than absent.

**"This tier structurally cannot run it" is not on that list, and must not be expressed as a skip.**
A skip is a per-run observation; tier applicability is a fixed property of the fixture, so a skip
would restate the same permanent fact on every run and accumulate in the amber inventory — which is
what [#1154](https://github.com/microsoft/microsoft-ui-reactor/issues/1154) was. Declare the tier in
its `SelfTestFixtureRegistry.Registrations` entry instead and the fixture is simply not selected; see §3.

For raw-TAP consumers (the AOT job pipes `--self-test` straight to a `.tap` artifact and greps
`^not ok `), the Host emits a `# Total skipped fixtures: N` trailer — placed *after*
`# Total failures:` so the abort discriminator below is unaffected — followed by
`# Skipped fixture list: <names>` when non-zero. Each fully-skipped fixture also gets its own
`# Fully skipped fixture: <name> - N check(s) skipped, 0 assertions ran` line as it happens.
Alongside them, and reporting a different thing, come `# Total not-applicable fixtures: N` and
`# Not applicable fixture list: <names>` (§3) — fixtures that deliberately did **not** run here.
All five prefixes are deliberately distinct so a grep for one does not match the others.

One fixture, `SelfTestVerdict_OnlySkips_PositiveControl`, is **expected** to be Skipped on every
run. It asserts nothing on purpose: it is the positive control that proves the SKIPPED verdict
still works end to end, since the Host half of the mechanism lives in a project no test can
reference. Its amber is the healthy result — don't "fix" it, and don't copy it as a template.
`SkippedFixtures_AreReported` fails if it ever stops being reported as fully skipped.

### Selftest waiting patterns — `Render` vs `WaitFor` vs `WaitForIdleAsync`

Selftests run against a real WinUI dispatcher: most user-visible work (template realization, layout, content-presenter materialization, control intrinsic `Loaded` handlers) lands on *later* dispatcher waves, not synchronously with the mount call. Wait for a concrete state or completion signal instead of guessing with `Task.Delay(<n>)`, and pick the right primitive for the host you're driving:

| You want to… | Use | Why |
|---|---|---|
| Pump the dispatcher once because you only need an event queue drain (no realization, no layout) | `await Harness.Render()` | Drains `ReactorApp.PrimaryWindow?.Host` and every live host the current fixture made with `H.CreateHost()` to idle, runs `UpdateLayout`, yields Low, re-layouts. Cheap when nothing is dirty. |
| Wait until a probe predicate against the live visual tree holds | `await Harness.WaitFor(() => H.FindText("Foo") is not null)` | Re-queries the predicate each pass against the current tree. The contention-proof alternative to a one-shot snapshot. Pass `maxPasses`/`perPassMs` to tune. **The predicate must re-query** — capturing a value from before the loop defeats it. |
| Wait for a timer's cleanup to finish | A completion callback awaited with `Task.WaitAsync(timeout)` | Register before triggering the operation, signal after cleanup, and assert the actual state afterward. Report a timeout through `H.Check` rather than letting it escape. |
| Check survival through a hold period or a refreshed deadline | An injected scheduler with captured callbacks; see [timer lifetime tests](#timer-lifetime-tests) | Elapsed time is the stimulus. Advance controlled schedules instead of waiting on a predicate that is already true. |
| Drain any other host: one you built with `new ReactorHost(myWindow)`, a `ReactorHostControl`, or a secondary window's host | `await host.WaitForIdleAsync(); ((UIElement)window.Content).UpdateLayout();` | `Harness.Render()` drains only the primary window's host and the hosts `H.CreateHost()` returned during the current fixture (#1679), so a state change inside any other host re-renders a host `Harness.Render()` never awaits. Drive that host directly, then poll the outcome with `Harness.WaitFor`. Add a `Low`-priority `TryEnqueue` yield after `UpdateLayout` if you need to drain WinUI's deferred realization messages (TabView content-presenters, TitleBar template parts, etc.). |

**Anti-pattern — blind delays:**

```csharp
// ❌ Flaky: Task.Delay is a guess; it won't catch a slower runner.
host.Mount(...);
await Task.Delay(200);
await Harness.Render();    // pumps the WRONG host: `host` is `new ReactorHost(window)`, not H.CreateHost()
var ctrl = FindFirst<MyControl>(window.Content);   // may be null on this pass
```

**Correct pattern — bounded convergence against the right host:**

```csharp
// ✅ Drives the isolated host to idle, lays out its window, then
//    polls the predicate against re-queried visual-tree state.
host.Mount(...);
await host.WaitForIdleAsync();
((UIElement)window.Content).UpdateLayout();

MyControl? ctrl = null;
for (int pass = 0; pass < 8; pass++)
{
    ctrl = FindFirst<MyControl>(window.Content);
    if (ctrl is not null) break;
    await host.WaitForIdleAsync();
    ((UIElement)window.Content).UpdateLayout();
}
```

Rules of thumb:

- **`Render` only when you literally need an event-queue pump.** Anything that may be delayed (layout, control realization, template part materialization, `Loaded` cascades, lazy content presenters) needs `WaitFor` (predicate-based) or a bounded `WaitForIdleAsync` loop — not `Render` alone.
- **`WaitFor` over a single `Render` + snapshot probe.** A one-shot probe right after `Render()` is the classic flake source on contended/AOT runners. `WaitFor` re-queries; `Render` is a single wave.
- **But NOT for negative or exact-count assertions — `WaitFor` short-circuits.** `WaitFor` evaluates the predicate *before* its first `Render`, so it returns immediately when the predicate is already true. That makes it the wrong primitive whenever the delay is itself the observation window:
  - *"X did not happen"* / *"fired exactly once"* / *"state is unchanged"* — e.g. `count == 0`, `CycleCountForTests == 1`, `IsExpanded` still true. Converting these to `WaitFor` makes them **vacuous**: they pass at t=0 without ever giving a violation time to appear. Keep an explicit `Render(N)` window for dispatcher observations; use [controlled scheduling](#timer-lifetime-tests) when elapsed time itself is under test.
  - Conversely, `WaitFor` is correct for *positive eventual* conditions — a control appears, a bit flips, a callback lands — because the predicate is false until the transition completes.
  - The test: **can the predicate be true before the action you are testing?** If yes, preserve the appropriate observation window, use controlled scheduling, or strengthen the predicate so it cannot (e.g. gate on `sv.VerticalOffset < 1` as well as the row text, so a still-realized row can't satisfy it while scrolled away).
- **Converting a fixed delay to `WaitFor` is not a safe default — the remediation can itself be the vacuous one.** Because `WaitFor` establishes its predicate *at the moment it returns* and nothing more, the conversion is correct for an *eventual* assertion (false at t=0, converges) and silently vacuous for a *survival* assertion — "still visible", "still expanded" — which is true at t=0 and short-circuits at zero elapsed time. Before converting, ask: **if the predicate is true the instant `WaitFor` is called, does the next assertion still mean what I think it means?**
- **Ask the same of a precondition `throw`.** Report-and-return when the fixture's other checks remain meaningful; throw loudly when the fixture is structurally invalid (a renamed reflection target) and they do not.
- **Converting a gate can strip a settle a *later* assertion relied on.** If a following `H.Check` depended on the removed `Render(N)` rather than on its own wait, it will start failing. Give each check its own `WaitFor` instead of letting it inherit someone else's delay.
- **`host.WaitForIdleAsync()` for every other host.** `Harness.Render` and `Harness.WaitFor` drain only the primary window's host and the hosts `H.CreateHost()` returned during the current fixture. A host built with `new ReactorHost(...)`, a `ReactorHostControl`, or a secondary window's host is unknown to both.
- **A `ReactorHostControl` root from `ComponentFactory` / `ComponentType` doesn't exist until `Loaded`.** The control creates it in its own `Loaded` handler, which WinUI raises asynchronously after the layout pass that inserts it, so before that `WaitForIdleAsync` returns at once with nothing drained. Use `LoadedRootSettle` (`tests/Reactor.AppTests.Host/SelfTest/LoadedRootSettle.cs`): `Attach` before `SetContent`, then `WaitAsync`, which waits on wall-clock time for content and only then drains the control (#1998).
- **Save and restore `ReactorApp.ActiveHostInternal`** when using an isolated host so subsequent fixtures see the shared host they expect (`var prev = ReactorApp.ActiveHostInternal; try { … } finally { if (prev is not null) ReactorApp.ActiveHostInternal = prev; }`).

### Timer lifetime tests

[ReconcileHighlightOverlayLifecycleTests](tests/Reactor.AppTests.Host/SelfTest/Fixtures/ReconcileHighlightOverlayLifecycleTests.cs)
is the worked example for [issue #995](https://github.com/microsoft/microsoft-ui-reactor/issues/995).
It combines a real-timer completion check with controlled scheduling for lifetime assertions.

For **eventual expiry**, register the completion callback before `Show`, then await it with a
bounded timeout. Keep the initial creation check and inspect the real sprite and tracking counts
afterward: a notification alone does not prove that cleanup succeeded. The fixture uses this pattern:

```csharp
var expired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
overlay.TestExpiryCompleted = () => expired.TrySetResult();
overlay.Show(canvas, targets, Array.Empty<UIElement>());
H.Check("Expiry_Created", overlay.LiveSpriteCount == 1);

bool completed;
try
{
    await expired.Task.WaitAsync(TimeSpan.FromSeconds(5));
    completed = true;
}
catch (TimeoutException) { completed = false; }
H.Check("Expiry_Completed", completed);
H.Check("Expiry_Cleared", overlay.LiveSpriteCount == 0 && overlay.ActiveTargetCount == 0);
```

For **survival and refresh**, the overlay accepts an instance-level
`scheduleExpiry(delay, onExpire)` callback that returns a cancellation callback. Production uses
a one-shot UI dispatcher timer; the fixture captures schedules and advances their due callbacks
on the UI thread. Both execute the same expiry handler in
[ReconcileHighlightOverlay](src/Reactor/Hosting/ReconcileHighlightOverlay.cs), rather than calling
`TestForceExpire()`, which performs cleanup directly.

With an 800ms hold, the refresh fixture checks this timeline without wall-clock delays:

| Controlled time | Action / expected state |
|---|---|
| 0ms | Show; original deadline is 800ms. |
| 500ms | Still alive; refresh cancels the old schedule and sets a new deadline at 1300ms. |
| 900ms | Still alive beyond the original deadline. |
| 1299ms | Still alive immediately before the refreshed deadline. |
| 1300ms | Current callback removes both the sprite and tracking entry. |

Cancellation must not make the test scheduler incapable of delivering an already queued callback.
The queued-expiry fixture makes the original callback due without dispatching it, refreshes, then
delivers that old callback after cancellation and checks that the refreshed sprite survives.
The disposal fixture also delivers captured callbacks after cleanup to verify they are harmless.

Verify these oracles by disabling cleanup, sprite creation, refresh re-arming, and the stale-schedule
identity guard individually. The corresponding checks must fail while their positive controls and
the TAP trailer remain present. Restore and rebuild the product assembly between mutations and
the final passing run; see [mutation checks](#mutation-checks-must-prove-the-mutation-ran).

```powershell
dotnet build tests/Reactor.AppTests.Host -c Debug -p:Platform=x64 -p:SkipSignaturesGen=true -m:1 -nodereuse:false
dotnet run --project tests/Reactor.AppTests.Host --no-build -c Debug -p:Platform=x64 -- --self-test --filter OverlayLifecycle
```

### Suite duration budget — and why a single arbitrary fixture failure may not be about that fixture

The whole `--self-test` subprocess runs under **one shared process budget**. When it expires, the wrapper kills the Host and attributes the kill to whichever fixture happened to be in flight. That attribution is **positional, not causal** — the named fixture is not shown to be at fault, and the name changes from run to run.

This shape cost six separate investigations before it was diagnosed (issue #988), because the report looks exactly like a normal assertion failure. **Read the abort reason before debugging the named fixture:**

| `_abortedReason` prefix | What actually happened | What to do |
|---|---|---|
| `Run aborted by dispatcher-starvation hang on fixture 'X'` | The Host's off-dispatcher watchdog saw no fixture progress for 60 s, named `X`, and fast-failed the process. **Causal** — `X` is the culprit. This is the ordinary hang path. | Debug `X`. `--filter X` reproduces it. Set `DOTNET_DbgEnableMiniDump=1` for a dump. |
| `Run aborted by dispatcher-starvation hang on fixture 'X' (FailFast did not land; the wrapper's budget killed the process)` | Same signal, but the process would not die even under `FailFast`. **Still causal**, and the extra clause is the diagnosis: it points below the CLR — a native lock or a wedged UI thread. | Debug `X` as above, but expect a native cause. A dump is worth more than a managed stack here. |
| `Run aborted: suite exceeded its <N>s budget with fixture 'X' in flight (POSITIONAL attribution…)` | The suite ran out of its shared budget with no hang signal. `X` was merely in flight. | Look at the reported elapsed-vs-budget, **not** at `X`. `--filter X` removes the other ~1400 fixtures that shared the budget — it removes the cause, so it passes whether or not `X` is healthy, in *either* direction. |
| `Run aborted after fixture 'X'` / `Run aborted before fixture 'X'` — with ` (Host died mid-run with no '# Total failures:' trailer — NOT a budget kill; issue #978)` | The Host process stopped mid-fixture on its own (usually a native crash). **This is not #988**, and raising the budget does nothing for it. | Read the exit-code classification in the message first. Check the tail output and stderr for the native fault. |
| Same prefixes, with ` (Host finished its run, then exited abnormally)` | The Host reached the end of its run — the trailer is present — and then failed to exit cleanly, **or** it ran to completion without ever naming the missing fixtures. | Start with teardown and the TAP output. Issue #680 (0xC0000005 at final process exit) is a known teardown cause. Compare missing fixture names with `--list-fixtures` for the same Host binary, tier, and shard. |

> **Do not let the two "arbitrary victim" failures collapse into one.** A budget kill (#988) and a silent mid-run death (#978) look nearly identical from outside: one fixture blamed, everything after it missing, and the victim moving between runs. The discriminator is the **`# Total failures:` trailer** — a budget kill interrupts a Host that *would* have printed it, whereas a Host that dies mid-fixture never reaches it. Prefer the trailer over elapsed time: timing corroborates but cannot decide, because a slow machine and a fast crash produce overlapping durations. The abort reasons above state which one fired, so this is readable off any skipped fixture without a re-run.

> **A third mode is deliberately absent from the table: an all-green run whose process still exits non-zero.** Every fixture reports `ok`, the trailer is present, nothing is skipped — and the Host then faults on the way out (`STATUS_STOWED_EXCEPTION` / `0xC000027B` is the usual one under WinUI). There is no `_abortedReason` for this and there should not be: nothing was interrupted and no fixture can be blamed, so a row keyed on an abort prefix would be unreachable. It surfaces as its own named failure instead — **`HostProcessExitsCleanly_NoTeardownCrash`** — which prints the exit code with its NTSTATUS interpretation. **If that test is the only red one, read the classified code and look at teardown: not at a fixture, and not at the budget.** Note this diagnosis does *not* reach the coverage leg: `tools/coverage/run-coverage.ps1` runs the Host directly under `dotnet-coverage` rather than through this wrapper, so the same fault there appears only as a non-zero exit from the collect step.

> **A `0xC000027B` names its exception in the log.** When managed code throws into WinUI (an event handler, a timer tick) and nothing handles it, WinUI fail-fasts the Host with `STATUS_STOWED_EXCEPTION`, mid-run or on the way out. Just before that, the Host writes `# Unhandled exception in fixture <name>: <type> 0x<HRESULT>: <message>` followed by the managed stack as `#   ` comment lines. Read those first. They are in the Host's own stdout, so they reach every leg, the coverage lanes included. The fixture named is the one *in flight*; for a late callback such as a timer tick or a deferred event it need not be the fixture that armed it, and the stack says whose event it was. Example: an `AutoSuggestBox` dropped within 150 ms of a text change used to fail-fast one or two fixtures later, from its deferred `TextChanged` (see `AutoSuggestBoxCollectedStateTickFixture`).

> **A native-origin `0xC000027B` has no stack to print.** When a WinUI component fails in its *own* native code (for example while a window is being destroyed), the exception printed is a bare `COMException` with no `at` lines (issue #1345: `COMException 0x80004005: Unspecified error` after a TitleBar window closed). The printer also writes the exception's `Exception.Data` entries (`RestrictedDescription` and similar) as `#   data` lines, but the originating native stack exists only in a crash dump. The packaged CI job therefore has WER write a dump of `Reactor.PackagedTests.Host.exe`. When the job fails, it runs `cdb` `!analyze -v` against that dump on the runner and prints the report in a collapsed `cdb analysis of <dump>` log group. The dump itself is never uploaded, so no process memory leaves the runner. Fixtures that close a secondary window where such a failure is expected wrap the close in `AsyncTeardownGuard.CloseAndSettleAsync`. It marks only a native-origin `E_FAIL` / teardown-reentry `COMException` as handled, and only while the close settles, and prints `# <site>: handled an async native teardown exception` so the event stays in the log. Use it for teardown you do not own; never use it around the behaviour a fixture asserts.

Positional attribution means **unproven, not exonerated**. The absence of a `HANG_DETECTED` signal does not clear `X`: the watchdog can be disabled by env or by an attached debugger, and a pathologically slow or order-dependent fixture can pump the dispatcher often enough never to trip it. Start with suite duration; if duration looks normal, `X` becoming the suspect again is the one scenario that fits.

> **The trailer states what the Host *got to do* — not *which binary did it*.** Every reading above assumes the Host you ran was built from the tree you are debugging, and `--no-build` does not check that. If the preceding build failed and an earlier binary is still on disk, the run proceeds against the stale one and emits a byte-identical trailer, exit code and TAP plan. Nothing in the output distinguishes it. Note the direction: this fails toward **a false green, which ends an investigation**, whereas the more familiar staleness traps produce a false red, which starts one. So whenever you pass `--no-build`, make the build a separate step that fails closed:
>
> ```powershell
> dotnet build tests/Reactor.AppTests.Host -c Debug -p:Platform=x64
> if ($LASTEXITCODE -ne 0) { throw "build failed - selftest output would be STALE" }
> dotnet run --project tests/Reactor.AppTests.Host --no-build -c Debug -p:Platform=x64 -- --self-test --filter "<Prefix>"
> ```

Fixtures with no result are reported **Skipped (`Assert.Inconclusive`)**, not passed. A skipped fixture carries no information about itself.

**The budget is a backstop, not the hang detector.** Two Host-side watchdogs detect hangs and both name a culprit: a per-fixture graceful timeout (emits `not ok <n> <fixture>_TIMEOUT`) and the 60 s off-dispatcher watchdog (emits `Bail out! HANG_DETECTED: <name>`). The wrapper cap only fires when both were unable to. So it is sized as *"the suite could not legitimately take this long"*, not *"the suite normally takes this long"* — raising it does not delay hang detection.

| Knob | Default | Purpose |
|---|---|---|
| `REACTOR_SELFTEST_TIMEOUT_SECONDS` | 900 | Hard process budget. Malformed or non-positive values fall back to the default. |
| `REACTOR_SELFTEST_HANG_TIMEOUT_SECONDS` | 60 | Host off-dispatcher hang watchdog. **`0` or negative disables it entirely** (useful when attaching a debugger, which also auto-disables it); malformed values fall back to 60. |
| `REACTOR_SELFTEST_VIZ_PACING` | unset | Set to `1` to restore the human-observable pacing in the docking visual-demo fixtures. |
| `REACTOR_SELFTEST_SHARD` | unset | `<k>/<n>` runs one shard of the corpus (see [Sharding](#sharding-the-corpus-across-runners)). Read by both wrappers. Malformed values fail discovery rather than falling back. |
| `REACTOR_SELFTEST_DIAG_DIR` | unset | Directory for the Host's one loopback stall dump (see the note below). Unset means no dump. CI sets it in the Coverage and Packaged lanes. |

> **The loopback warm-up (issue #1718).** Before the first fixture, the Host starts one loopback `HttpListener`, sends it one request and closes it, off the UI thread. In the JIT lanes the first use of that path has stalled for tens of seconds, and before the warm-up it landed inside the first network fixture (`Hosting_PreviewCaptureServerEndpoints`). Every run prints `# Loopback warm-up: <ms> ms` with process counters (`cpu`, `jit`, `asm`, `gc`, `tp`), plus a per-step line when it took a second or more. A warm-up that fails or runs past 120 s is reported, and on GitHub Actions also emitted as a `::warning`, but never fails the run. That fixture still starts its server off the UI thread within a 25 s budget (`SelfTest/LoopbackHttp.cs`), so a stall there is one `_CRASH`, not a shard abort. With `REACTOR_SELFTEST_DIAG_DIR` set, a warm-up still running after 10 s makes the Host ask its own runtime for a heap dump and print `# Loopback stall: ... dump written to <path>`. The "Print loopback stall stacks" steps in `ci.yml` and `coverage.yml` run `tests/Reactor.AppTests.Host/Show-LoopbackStallDumps.ps1`, which prints the managed (`dotnet-dump`) and native (`cdb`) stacks on the runner. As with the packaged host's crash dumps, the dump itself is never uploaded. The same script reads a dump locally: `pwsh tests/Reactor.AppTests.Host/Show-LoopbackStallDumps.ps1 -DumpDir <dir>`.

**Keeping the margin.** The Host emits `# Suite elapsed: <seconds>` and `# Fixture time: <name> <ms>` as TAP comments (inert to `ParseTap` and to CI's `^not ok ` greps), and `SelfTestBatch.SuiteDuration_WithinBudget` reports elapsed / budget / % every run. Above `SuiteDurationWarnSeconds` it also reports Inconclusive — deliberately not a failure, since duration depends on runner speed and a hard gate here would itself be a flake. If you see that warning, trim suite time or raise the budget **deliberately**, rather than discovering the cap in an unrelated red PR.

> **Where the number actually shows up on CI: the job summary, not the log.** Measured, because the obvious channel does not work: under `dotnet test` the tests run in a child `testhost` process whose stdout the runner does **not** forward. A probe writing a `::warning::` line via `Console.WriteLine` *and* via the raw standard-output handle produced neither marker at `console;verbosity=normal`, and `Assert.Inconclusive`'s message was not shown either — the run printed only `Skipped SuiteDuration_WithinBudget`. So the duration report is written to `$GITHUB_STEP_SUMMARY` (plain file I/O by the test process, immune to whatever the runner does with stdout) and renders on the run page. The console lines are kept for local `vstest`/IDE runs, where they *are* visible. If you add another diagnostic here, check which channel it lands in before trusting it — a report nobody receives is the same silent erosion this section exists to prevent.

To find what to trim, rank the per-fixture times:

```powershell
Select-String -Path run.tap -Pattern '^# Fixture time: ' | ForEach-Object {
  $p = $_.Line.Substring(16).Trim() -split '\s+'
  [pscustomobject]@{ Name = $p[0]; Ms = [double]$p[1] }
} | Sort-Object Ms -Descending | Select-Object -First 20
```

Before converting a fixed wait you find that way, re-read the `WaitFor` short-circuit rule above — several of the slowest fixtures spend their time on *stimulus* (repeated flips feeding a bounded-growth leak guard, framerate sampling), and shortening those silently weakens the assertion instead of speeding up the suite.

> **Already tried and rejected: replacing `Harness.Render`'s `Task.Delay(16 + ms)` with a compositor-frame wait.** It is the obvious target — 2718 call sites all paying a fixed ~16 ms, nominally ≥43 s of the suite — so it will be proposed again. Measured, it does not pay:
>
> | arm | host-reported suite elapsed |
> |---|---|
> | `CompositionTarget.Rendering` frame signal, capped at 16 ms | 306.6 s, 293.4 s, + one run that died natively at fixture 1366/1401 |
> | unconditional `Task.Delay(16 + ms)` (shipping behaviour) | 328.0 s (cold), 300.8 s, 300.3 s |
>
> Interleaved on one machine, alternating arms, three pairs: **≈0–3 %**, inside the run-to-run noise. The reason it doesn't pay is the same reason it looks attractive — subscribing to `CompositionTarget.Rendering` makes the UI thread produce frames continuously, so the frame arm buys back most of the delay it saves. And the delay is not arbitrary padding: it is a documented guard against fixture transitions outpacing the compositor and faulting natively, which is what the truncated run above looks like.
>
> An **earlier** measurement of the same change showed a 14.4 % win. It was wrong: the "legacy" arm it compared against still subscribed the frame counter before checking the opt-out flag, so the baseline carried the continuous-frame cost and the win was mostly the instrument. If you re-attempt this, verify the control arm is byte-for-byte the shipping path before believing any number it produces.

### The two `CenterOnCurrent` fixtures fail — or skip — as a pair, for two different reasons

`CenterOnCurrent_UsesCursorMonitor` (`Phase1WindowingFixtures.cs`) and
`PersistPlacement_FallbackWhenEmpty` (`Phase3WindowingFixtures.cs`) are **selftest** fixtures,
not unit tests — don't go hunting for them in `Reactor.Tests`. They are the *same assertion
twice*: both open a `WindowStartPosition.CenterOnCurrent` window and check its centre lands in
the work area of the monitor under the mouse, so they move as a **pair** — seeing only one of
them is the surprise, not seeing both. Neither is a render-timing race, so `WaitFor` will not
help. **Two different mechanisms in two different environments — check which one you are in
before theorising:**

- **Non-interactive session (CI agents, RDP-disconnected, locked, headless).** `GetCursorPos`
  returns **ACCESS_DENIED (err 5)** and never writes its `out` param, so the cursor monitor
  cannot be determined at all — a **100% deterministic** condition, not a flake. Confirmed by
  direct P/Invoke probe on two separate machines. Both fixtures now `H.Skip` here rather than
  assert, so the expected symptom on such a machine is a **reported Skipped result, not a red**
  — and, since [#1061](https://github.com/microsoft/microsoft-ui-reactor/issues/1061), not a
  silent green either: a fixture whose only TAP output is a skip is now surfaced as MSTest
  Skipped with its reason, so "this machine cannot test it" is distinguishable from "this
  machine tested it and it worked". A red means this is not your mechanism. Note
  `System.Windows.Forms.Cursor.Position` **hides** the condition —
  it surfaces the uninitialised `(0,0)` instead of the failure, so probe `GetCursorPos(out p)`
  directly (`False` / `LastError=5`) rather than through it.
- **Interactive multi-monitor box.** A TOCTOU: `GetCursorPos` is sampled *before*
  `OpenAndSettle`, so a cursor crossing a monitor boundary while the window opens invalidates
  the captured work rect. Intermittent, and **structurally impossible on a single display** —
  if you are on one virtual desktop with no boundary to cross, this is not your mechanism.
  This is the only one of the two that still produces a red.

Do not assume "quiet machine ⇒ passes": that holds only in the interactive case.

### Generated-wrapper metadata consumer (issue #1565)

`tests\aot_trim_proof\Reactor.WrapperMetadata` is a separate, code-only app:
no `App.xaml`, no explicit provider construction, and no shared selftest bootstrap
that could accidentally root metadata. It realizes SettingsCard/SettingsExpander,
a second Toolkit library, and a provider-free control, then changes six texts and
requires the native card header's identity to survive. It exits nonzero on failure
or a 45-second timeout. It opens a window but does not inject foreground input.

```powershell
dotnet build tests\aot_trim_proof\Reactor.WrapperMetadata -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:SkipSignaturesGen=true -m:1 -nr:false
& .\tests\aot_trim_proof\Reactor.WrapperMetadata\bin\x64\Debug\net10.0-windows10.0.22621.0\win-x64\Reactor.WrapperMetadata.exe

# In a Visual Studio Developer environment:
dotnet publish tests\aot_trim_proof\Reactor.WrapperMetadata -c Release -p:Platform=x64 -r win-x64 -p:PublishAotInternal=true --self-contained -p:SkipSignaturesGen=true -m:1 -nr:false -o artifacts\wrapper-metadata-aot
& .\artifacts\wrapper-metadata-aot\Reactor.WrapperMetadata.exe
```

The JIT run must log `dynamic-code=True`; the native run must log
`dynamic-code=False`. Both must print `PASS updated six texts` and exit 0.
The unused RadialGauge wrapper is a trimming sentinel: native output should contain
the used `CardElement`/SettingsControls provider symbols but not `UnusedGaugeElement`
or the RadialGauge metadata-provider namespace.

The in-repo proof uses central package versions and Windows App SDK injection.
For shipping-package coverage, pack `src\Reactor` at a unique local version and copy
**only** this proof's `.csproj` and `Program.cs` into a fresh directory outside the
repository and any inherited `Directory.Build.*` / `Directory.Packages.props`.
Materialize its package versions in that **external copy**, where CPM is off by
default and the repository's SDK injection is absent:

```powershell
# $consumer is the full path to the copied Reactor.WrapperMetadata.csproj.
# Use the current central values from Directory.Build.props / Directory.Packages.props.
dotnet add $consumer package Microsoft.WindowsAppSDK --version 2.6.6-experimental --no-restore
dotnet add $consumer package CommunityToolkit.WinUI.Controls.SettingsControls --version 8.3.261208 --no-restore
dotnet add $consumer package CommunityToolkit.WinUI.Controls.HeaderedControls --version 8.3.261208 --no-restore
dotnet add $consumer package CommunityToolkit.WinUI.Controls.RadialGauge --version 8.3.261208 --no-restore
```

Then run the same build/publish commands against the external project with
`-p:ReactorPackageVersion=<version>` and
`-p:RestoreAdditionalProjectSources=<local-package-feed>`. That selects a
`PackageReference` instead of all three Reactor project references, exercising the
generator and authoring attributes shipped in the nupkg. Use separate output
directories; never add explicit provider roots to this automatic-registration proof.

### Running selftests under NativeAOT

The Host app supports an AOT-published build so the selftest suite doubles as Reactor's primary AOT regression gate. The framework itself is AOT-clean (see [`docs/aot-support.md`](docs/aot-support.md)) but a meaningful slice of selftest *fixtures* still trip over reflection paths the AOT compiler can't preserve. Those fixtures are pre-skipped via a baked-in pattern list so the run completes and the remaining failures are visible.

**1. Publish the Host with AOT.** The publish step shells out to MSVC's `link.exe`, so it must run inside a Visual Studio Developer environment. From a Developer Command Prompt / Developer PowerShell (or after sourcing `Launch-VsDevShell.ps1`):

```powershell
dotnet publish tests/Reactor.AppTests.Host `
    -c Release -p:Platform=x64 -r win-x64 `
    -p:PublishAotInternal=true --self-contained `
    -o artifacts/aot-host
```

`PublishAotInternal=true` is the internal opt-in property that flips `PublishAot` on for the Host (kept opt-in so an ordinary `dotnet build Reactor.slnx` doesn't pay the AOT compile cost). Swap `-r win-x64` / `-p:Platform=x64` for `win-arm64` / `ARM64` on ARM machines.

`-o artifacts/aot-host` pins the publish output to a stable, predictable path. Without it, the binary lands under the default-shape `tests/Reactor.AppTests.Host/bin/<Platform>/<Config>/<TFM>/<RID>/publish/Reactor.AppTests.Host.exe` — fine, but the TFM/RID/SDK-version segments drift over time, so the explicit `-o` is friendlier for scripts and docs.

**2. Run the suite.** Same `--self-test` flag as the JIT build:

```bash
./artifacts/aot-host/Reactor.AppTests.Host.exe --self-test
```

Output is the same TAP stream as a normal selftest run. The runner detects AOT at startup (`RuntimeFeature.IsDynamicCodeSupported == false`) and emits `# SKIP crashes/hangs under NativeAOT` lines for known-bad fixtures. Those roll into the `# Total skipped fixtures: N` trailer alongside `# Total failures: N`, so a raw `.tap` artifact tells you how much of the suite actually ran — grepping `^not ok ` alone cannot, because a skipped fixture produces no `not ok` line.

**3. Filtering known-bad fixtures.** The skip list lives in `DefaultAotSkipPatterns` in `tests/Reactor.AppTests.Host/SelfTest/SelfTestRunner.cs`. Entries are either an exact fixture name or a prefix-wildcard ending in `*` — by convention these match a fixture family, e.g. `MyFamily_*`. When you discover a new AOT crasher, you have two choices:

- **Without rebuilding** (best for iteration): append patterns via the `REACTOR_AOT_SKIP` env var. They merge into the defaults — they do *not* replace them.

  ```bash
  REACTOR_AOT_SKIP="MyFixture_Crasher,SomeFamily_*" \
    ./.../Reactor.AppTests.Host.exe --self-test
  ```

- **Permanent**: add the pattern to `DefaultAotSkipPatterns` and re-publish. Leave a comment naming the family / observed crash mode so a future contributor can verify whether the underlying issue has been fixed and drop the entry.

A native crash terminates the AOT process — the per-fixture managed watchdog can't fire. Iterate by tailing the TAP output for the *last* `# Running: <name>` line before exit, add that name to the skip list, and re-run. Be conservative when wildcarding a family: many `Family_*` fixtures pass even when one member crashes.

**4. Expected pass count.** As of 2026-10-05, an AOT run of the suite produces: 1598 fixtures total → 19 skipped, 0 failed. Seventeen of those skips came from `DefaultAotSkipPatterns` (they are the ones tagged `# SKIP crashes/hangs under NativeAOT`); `SelfTestVerdict_OnlySkips_PositiveControl` is skipped by design on every run; and `ValCov_Issue1262_PredicateCancellationReported` self-skips its checks because `EventListener` callbacks do not flow under a NativeAOT publish. Since then the three Devtools fixtures in that list went with the in-app MCP server, so `DefaultAotSkipPatterns` now has 14 entries; re-probe for the current totals. The skip list covers fixtures that exercise subsystems documented as not-yet-AOT-clean in [`docs/aot-support.md`](docs/aot-support.md) (PropertyGrid auto-discovery, `UseObservable` on POCOs, hot-reload state migration, XAML-metadata-dependent control hosting). When you fix one of those subsystems, drop the corresponding entries from `DefaultAotSkipPatterns` — `SelfTestRunner.ValidateDefaultSkipPatterns` aborts the run (TAP `Bail out!`, exit 1) if an entry stops matching a real fixture, but nothing detects an entry that has merely started *passing*, so re-probe periodically.

### Transforms matrix and behaviour ledger

Spec 066 (transforms on the composition visual, [#1630](https://github.com/microsoft/microsoft-ui-reactor/issues/1630))
lands as a stack of layers, and each one must change behaviour only on purpose. The
`TransformsMatrix` selftest ([`TransformsMatrixFixture.cs`](tests/Reactor.AppTests.Host/SelfTest/Fixtures/TransformsMatrixFixture.cs),
spec 066 §12.1) records what every combination of transform modifiers, implicit transitions and
compositor features actually does, and compares it with a ledger committed before the first layer.

**The matrix.** Every *Transform × Transition × Feature* triple (8 × 6 × 9 = 432 cases, the eighth transform being `.TransformOrigin` from spec 066 layer 5), with the
wrapper (direct, keyed `Memo`, `ModifiedElement`), flow direction, reduced motion, user code (a
`.Set` facade write, a facade `Translation` drag) and a sub-variant assigned so that every pair of
values across all eight dimensions occurs at least once. The generator is seeded, and a case id is
just its triple, for example `Scale.Opacity.Animate`, so ids never change when the pairwise
assignment does. Reduced motion is `TransitionEngine.OverrideAnimationsEnabled`, which is what
Reactor reads. On `main` only navigation transitions read it, and XAML implicit
transitions follow the system setting, which a run doesn't change. Layer 2 makes `.XxxTransition()`
read it (spec 066 §5.5), and declares the ledger change. Layer 5 adds `TransformOrigin` to the transform axis.

**What a case records.** Each case runs one lifecycle — `mount`, `change` (the declared values),
`removeFeature`, `addFeature`, `removeModifier`, `unmount`, `rentPlain` and `rentTransformed`
(rent from the pool as a plain and as a transformed element) — and records, per step: `threw`,
`pose` (the RenderTargetBitmap bounding box), `active` (the pose while hover, an enter or an exit
holds the channel), `motion` (per changed channel: `ANIMATING`, `JUMPED`, `NOT-APPLIED`, `HELD`),
`curve` (progress at a quarter of the time, in steps of 0.2: linear reads 0.2, the Fluent
(0.8,0,0.2,1) ease 0.0, the compositor's default ease-out 0.6), except under a facade `Translation` drag,
where the handoff migrates the drag at a varying moment, so `curve` is recorded but never compared, `running` (animations still going
when the step settled), `residue` (transitions still installed after `removeModifier`, #1626, or `remounted` when a keyed `Memo` replaced the control),
`opacity` (the settled opacity at the target's centre, in steps of 0.05, so a lost update reads 1.00
instead of 0.80), `hit`/`uia`/`ttv`, `channel` (facade or visual), `pool` and `diag` (`DiagnosticLog` warnings).
Motion is controller-driven, layout `Offset` included: each new animation is paused and seeked to
its start, 25%, 50% and 100%, measured from where it actually starts, so no verdict depends on
wall-clock timing. Two things RenderTargetBitmap can't see are recorded as such rather than
guessed: a XAML transition in flight (`unobservable`) and a lone `CenterPoint` (`invisible`). An
inconclusive verdict fails the case after its reruns, and so does a compositor that stops producing
frames. Facade `Translation` drag cases also record `screen`, the PrintWindow pose, because
RenderTargetBitmap reports a drag the screen doesn't show once translation is enabled (spec 066
§12.2, Q1f; it reproduced over RDP in the spike, not on hosted runners, and each run logs which). It
needs an interactive desktop (hosted runners have one): without one the instrument is skipped, the
field reads `skip`, which matches any value, and a record run with a desktop replaces a recorded
`skip` with the real pose.

`model` says whether the step agrees with the analytic composition model
([`CompositionModel.cs`](tests/Reactor.AppTests.Host/SelfTest/TransformsMatrix/CompositionModel.cs)),
and the ledger pins every disagreement exactly (a throw or a `screen` pose is pinned by its own field).
Each disagreement on `main`, a throw included, must be attributed
by exactly one rule in `transforms-ledger.known.json`, and a full run fails on a rule that no
longer matches anything. Don't bend the model to fit `main`.

Before recording or comparing, the fixture runs a positive and a negative control for every
oracle (`TransformsMatrix_Instrument_*`) and stops if one fails. A pool soak (`@soak.short`,
`@soak.full`) churns random elements and checks every plain renter for leftover facades, XAML
transitions and a taken visual, and every renter from the visual lane (`visualRented`, spec 066
§7.2) for a non-identity visual, leftover implicit keys and running animations; its violation
counts are in the ledger, so a layer that fixes a
leak declares it. The full run also records platform probes (`@probe`) and, with an interactive
desktop and system animations on, logs PrintWindow evidence for the XAML transition curve
(`# TransformsMatrix screen:` lines), which is never recorded because it depends on the desktop.

**Three files** in [`tests/Reactor.AppTests.Host/SelfTest/Baselines/`](tests/Reactor.AppTests.Host/SelfTest/Baselines/):

| File | Written by | Contents |
|---|---|---|
| `transforms-ledger.json` | the recorder; never edit it by hand | One line per case step. Your PR's diff of it shows reviewers exactly which behaviours changed |
| `transforms-ledger.expected.json` | you, per PR | One entry per intended change: `{ "case", "step", "field", "before", "after", "reason" }`. `case`, `step` and `field` take `*` and `{a,b}`; `step`, `before` and `after` default to `*`; `(absent)` is a value only one side has (a pairwise reassignment shows as step and field `dims`). The reason starts with `§9 row N` or `fixes #NNNN` |
| `transforms-ledger.known.json` | you | Rules attributing model disagreements: `{ "case", "dims", "step", "part", "issue", "note" }`, where `part` is `pose`, `active` or `motion:<channel>`, `dims` matches the case's pairwise dimensions (`*user=SetFacade*`), and `issue` is `#NNNN` or `§9 row N` |

The fixture reads these files from the checkout, so editing or re-recording them needs no
rebuild. The packaged host falls back to the copies embedded at build time.

**Modes.** `REACTOR_TRANSFORMS_MATRIX` picks one:

```powershell
# Default, in the normal (sharded) selftest corpus: the controls, a fixed seeded sample (the
# control group, then cases until every value of every dimension appears; 9 today) and a short
# soak, compared with the ledger. About a minute.
dotnet run --project tests/Reactor.AppTests.Host --no-build -c Debug -p:Platform=x64 -- --self-test --filter TransformsMatrix

# Every case, the full soak and the probes, compared with the ledger. About 25 minutes locally.
$env:REACTOR_TRANSFORMS_MATRIX = 'full'

# The same run, but it rewrites transforms-ledger.json instead of comparing.
$env:REACTOR_TRANSFORMS_MATRIX = 'record'

# Narrow a full or record run: `|`-separated patterns over case ids. A filtered record
# replaces only the matching cases in the ledger.
$env:REACTOR_TRANSFORMS_MATRIX_FILTER = 'Scale.*.Animate|@soak.short'
```

A mismatch or an inconclusive oracle reruns the case up to three times before it fails, and
poses compare within ±2 DIP. Record mode reruns a changed case once to confirm the change, and
keeps a committed value that the new observation matches within tolerance, so regenerating the
ledger only rewrites lines whose behaviour changed. If any check fails (an oracle, a model rule, a
change that doesn't reproduce), it writes `transforms-ledger.rejected.json` instead of the ledger. Under NativeAOT the `diag` field isn't
compared, because `EventListener` callbacks don't flow there.

**Declaring a change (every layer after V).**

1. Run the record mode and commit the regenerated `transforms-ledger.json`. Read its diff.
2. Replace the contents of `transforms-ledger.expected.json` with one entry per intended change,
   citing the spec 066 §9 row it introduces or the issue it fixes. Remove or narrow a
   `known.json` rule whose disagreements your layer fixed.
3. `TransformsMatrixTests.Ledger_ChangesFromTheBase_AreAllDeclared` (in `Reactor.Tests`, every
   PR) diffs your ledger against the one on the PR's **base** commit. An undeclared difference
   fails with a ready-to-paste entry; so does an expectation that matches no difference (stale).
   The control group (`None.None.None`, every other dimension at its default) can't change at
   all except its `rentTransformed` step, and no expectation can excuse it.
4. Expectations identical to the base's were landed by an earlier PR, so they're ignored: a PR
   that doesn't touch the ledger never has to clear them, and one that does replaces them.

CI passes the base commit's files in `REACTOR_TRANSFORMS_LEDGER_BASE` and
`REACTOR_TRANSFORMS_EXPECTED_BASE` (`absent` when the base has none, `skip` outside a PR).
Locally the base is the merge base with `origin/main`. On a branch stacked on another layer, set
`REACTOR_TRANSFORMS_BASE_REF` to the parent branch, for example
`$env:REACTOR_TRANSFORMS_BASE_REF = 'origin/my-layer-1'`.

**CI.** The `Transforms matrix` workflow
([`.github/workflows/transforms-matrix.yml`](.github/workflows/transforms-matrix.yml)) runs the
full mode on PRs carrying the `transforms-matrix` label, which spec 066 layer PRs add, and nightly
on `main`, where any difference from `main`'s own ledger is a regression or a flaky case. A
manual run with `mode: record`, or a PR labelled `transforms-matrix-record`, uploads a regenerated
ledger as an artifact (`transforms-matrix-record`), for when your machine records different poses
than a hosted runner or can't record at all: a locked or disconnected session renders no
compositor frames, and the instrument controls then refuse to record. The matrix never runs
inside the sharded selftest corpus.
---

## 3. Packaged selftest (`tests/Reactor.PackagedTests`) — MSTest + TAP, under MSIX identity

Tier 2's fixture corpus, run inside a process that has **MSIX package identity**.

Every other tier runs unpackaged, so anything consulting package identity — `ms-appx:` resolution,
`Package.Current`, MRT, the `PackageRuntime.IsPackaged` branches — is asserted nowhere. #1145 was
exactly that shape: a packaged-only icon bug whose selftest stayed green for its whole life.

`Reactor.PackagedTests.Host` owns no source; it links every `.cs` from `Reactor.AppTests.Host` and
adds only MSIX properties and a `Package.appxmanifest`, so the two hosts cannot drift. The shim
registers that layout and launches its `uap5:AppExecutionAlias` stub, which keeps package identity
while still inheriting stdout — so the TAP contract and flags from tier 2 are reused unchanged.

### The registered identity is per-checkout, not the one in the manifest

An MSIX `Identity/@Name` is machine-global, and so is an execution alias. Registered literally,
this tier could only ever run in one checkout at a time: registration is name-scoped rather than
path-scoped, so a second checkout starting its packaged run would evict the first one's package and
repoint `%LOCALAPPDATA%\Microsoft\WindowsApps\reactor-packaged-test-host.exe` at its own build
output — leaving the first run either dead or, worse, silently exercising the wrong binary.

So `AppxLooseLayoutDeployment` derives both from the layout directory before registering, rewriting
the **generated** `AppxManifest.xml` in the build output:

```text
Microsoft.UI.Reactor.PackagedTests.Host   ->  Microsoft.UI.Reactor.PackagedTests.Host.w53j3givo
reactor-packaged-test-host.exe            ->  reactor-packaged-test-host-w53j3givo.exe
```

The suffix is a hash of the canonicalised layout directory — the build output the package is
registered from, e.g. `tests\Reactor.PackagedTests.Host\bin\x64\Debug\net10.0-windows…\AppX`. That
path is stable for a checkout and different between checkouts, so the derived identity is too. Two
worktrees — or two agents — can run the packaged tier concurrently without seeing each other. The
derivation itself lives in `tests/_shared/WorktreeIdentity.cs`, linked into both the deployment and
the host so the two sides cannot disagree about it.

Consequences worth knowing:

- **`Package.appxmanifest` still holds the base identity**, and that is what
  `Deployment_Constants_Match_The_Manifest` checks. The rewrite only ever touches build output, so
  it is idempotent and self-healing: a rebuild regenerates the base name and the next run derives
  again.
- **Cleanup is scoped to this layout.** `Register()` removes registrations under this layout's
  derived name, plus any package installed *from this exact directory* (which is what reclaims a
  registration made under the base name before identities were derived), plus derived-shaped
  packages whose directory no longer exists (a deleted worktree). None of those rules can match a
  live checkout other than this one.
- **Sweeping by hand is machine-wide — and destructive while anything is running.**
  `Get-AppxPackage -Name 'Microsoft.UI.Reactor.PackagedTests.Host*'` matches *every* checkout's
  derived package, not just yours, so unregistering what it returns will evict a packaged run
  happening in another worktree. Use it only as a deliberate clean-slate sweep once all packaged
  runs have stopped (this is why CI can: the runner has exactly one checkout). Routine per-run
  cleanup needs no manual step at all — `Register()` already scopes itself to this layout. If you
  do need to remove one checkout's package while others live, match the exact derived name or the
  install location rather than the wildcard. Note the bare base name matches nothing once
  identities are derived.
- **Filter the publisher before you remove anything.** A name wildcard alone can match a
  current-user package from a *different* publisher that happens to share the prefix, and a bare
  `| Remove-AppxPackage` would unregister it. The deployment rewrites only `Identity/@Name`,
  never `Identity/@Publisher`, so every registration this repo is entitled to remove carries
  `CN=Microsoft.UI.Reactor.PackagedTests.Host` exactly. Both automated sweeps already filter on
  it — `AppxLooseLayoutDeployment` at runtime and the `Unregister packaged host` step in CI — so
  any sweep you run by hand should too:

  ```powershell
  Get-AppxPackage -Name 'Microsoft.UI.Reactor.PackagedTests.Host*' |
      Where-Object { $_.Publisher -eq 'CN=Microsoft.UI.Reactor.PackagedTests.Host' } |
      Remove-AppxPackage
  ```
- **`Packaged_IdentityGuard` stays an exact equality check.** It re-derives the expected name from
  `AppContext.BaseDirectory` rather than being told it, which works because the tier already
  requires the install location and the running directory to be the same path.

#### Verifying coexistence by hand

The automated tests prove the derivation is *distinct* — different layouts yield different package
names and different alias stubs, and one layout is stable across reruns. They do not prove Windows
then keeps two such registrations and two alias stubs alive **at the same time**, because the
automated tiers only ever register one package per run. That last step is a machine-level fact, so
it is checked by hand when the derivation or the registration path changes. An automated check was
considered and declined as not worth its cost (#1264).

Roughly ten minutes, and it needs Developer Mode plus a second checkout:

```powershell
# 1. Two checkouts, each with the packaged host built. Branch from a ref that actually
#    CONTAINS the derivation you are testing - origin/main once your change has merged,
#    otherwise the branch under test. A probe cut from a ref without the derivation
#    registers the undifferentiated name and the check reads as a failure it did not find.
git worktree add -b coexist-probe C:\src\probe <ref-with-the-derivation>
dotnet build tests\Reactor.PackagedTests.Host -p:Platform=x64   # in each checkout

# 2. Start BOTH suites and leave them running. Two shells, started within a few seconds
#    of each other, so one run's registration overlaps the other's.
dotnet test tests\Reactor.PackagedTests -p:Platform=x64         # shell 1: checkout A
dotnet test tests\Reactor.PackagedTests -p:Platform=x64         # shell 2: checkout B (C:\src\probe)

# 3. From a THIRD shell, while both are still running, take the measurement.
#    Publisher-scoped so a same-prefix package from another publisher cannot be miscounted
#    as one of ours.
Get-AppxPackage -Name 'Microsoft.UI.Reactor.PackagedTests.Host*' |
    Where-Object { $_.Publisher -eq 'CN=Microsoft.UI.Reactor.PackagedTests.Host' } |
    Select-Object Name, InstallLocation
Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WindowsApps\reactor-packaged-test-host*.exe"
```

**Step 3 has to run while both suites are still going.** Each `dotnet test` unregisters its own
package in `PackagedSelfTestBatch` class cleanup, so a run that has finished has already removed
the very registration this is trying to observe: sequential runs never overlap, and waiting for
both concurrent runs to exit leaves nothing to see. A third shell is the only vantage point from
which the two-package state exists. If the suites are too quick to catch, raise
`REACTOR_PACKAGED_TIMEOUT_SECONDS` or run a filtered subset that takes longer.

What it has to show: **two** packages with different `Name` values and different
`InstallLocation`s, and **two** alias stubs. One of either means the second registration evicted
the first, which is the failure the derivation exists to prevent, and the tier would then silently
exercise the wrong binary.

**Last run: PASS.** Recorded here so the check carries evidence rather than a promise. Two
checkouts of the branch that introduced the derivation, both full packaged suites started within
seconds of each other, measured from a third shell while both were live:

```text
Microsoft.UI.Reactor.PackagedTests.Host.w53j3givo  C:\Users\...\azchohfi-jubilant-happiness\tests\...
Microsoft.UI.Reactor.PackagedTests.Host.wmphu2equ  C:\src\probe\tests\Reactor.PackagedTests.Host\bin\...
reactor-packaged-test-host-w53j3givo.exe
reactor-packaged-test-host-wmphu2equ.exe
```

Two names, two install locations, two stubs. Both suites then ran to completion overlapped at
**1648 passed / 0 failed** each, which is a stronger result than the check requires: coexisting
registrations are what it asks for, but two green concurrent corpora also show the two hosts did
not disturb each other's fixtures. Re-measure when the derivation or the registration path changes;
a pass recorded against older code is not evidence about new code.

Clean up with the publisher-scoped wildcard sweep described above, once both runs have stopped:

```powershell
Get-AppxPackage -Name 'Microsoft.UI.Reactor.PackagedTests.Host*' |
    Where-Object { $_.Publisher -eq 'CN=Microsoft.UI.Reactor.PackagedTests.Host' } |
    Remove-AppxPackage
git worktree remove C:\src\probe
git branch -D coexist-probe
```

### Writing a packaged fixture

Fixtures live in the shared corpus (`tests/Reactor.AppTests.Host/SelfTest/Fixtures/`). Add the
fixture's name and factory to `SelfTestFixtureRegistry.Registrations`. Then configure the
packaged tier in two steps. **Gate** the fixture body.

```csharp
if (!PackagedIdentityFixtures.RequirePackagedTier(H, this)) return;
```

**Declare** the tier as the third element of the fixture's `Registrations` entry.

```csharp
("Packaged_MyNewThing", static harness => new MyNewThingFixture(harness), SelfTestTier.Packaged),
```

Register it with the **`Packaged_`** prefix — that is what the shim's
`IdentityDependentFixtures_Actually_Asserted` guard uses to decide which fixtures must never skip.

The two steps do different jobs and neither replaces the other. The **declaration** governs
*selection*: an undeclared fixture is offered to every tier, so the unpackaged host runs it, hits
the gate, and emits a skip that lands in the run's amber skip inventory — a permanent entry
describing a condition that is structural rather than incidental
([#1154](https://github.com/microsoft/microsoft-ui-reactor/issues/1154)). The **gate** is what
makes that mistake degrade gracefully: without it the fixture would reach `ApplicationData.Current`
unpackaged and report an opaque `COMException` instead of a skip that states its reason.

> **The gate is not a second, independent identity check — do not read it as one.** It and the
> tier filter both call `PackagedIdentityFixtures.IsPackagedTier`, which compares the *entry
> assembly name* and nothing else. Inside the packaged host it returns true whether or not the
> process actually has MSIX identity, so the gate can never skip there. A mis-launched packaged
> host — broken registration, stale alias, running the `.exe` straight out of the build output —
> is caught by **`Packaged_IdentityGuard`**, which asserts `PackageRuntime.IsPackaged`,
> `Package.Current` and the install location and **fails** when they don't hold. That failure, and
> `IdentityDependentFixtures_Actually_Asserted` requiring the guard to have *passed*, is the whole
> of the identity evidence.

So `--list-fixtures` is **tier-dependent**: the unpackaged host does not list, and does not run,
the fixtures declared `SelfTestTier.Packaged`. Both hosts print what they excluded, after
`# Total failures:`:

```
# Total not-applicable fixtures: 3
# Not applicable fixture list: Packaged_IdentityGuard, Packaged_SettingsStoreRoundTrip, …
```

That trailer exists because the fix for #1154 was a *removal*, and success and catastrophe produce
the same observation when you fix something by removing it: "no amber" is what you get whether the
filter works or whether somebody deleted the packaged corpus. Both shims assert on the trailer,
and they demand opposite things — `SelfTestBatch.NotApplicableFixtures_AreExcludedFromThisTier`
requires a non-empty list and that none of those names reached discovery or the run;
`PackagedSelfTestBatch.EveryFixture_IsApplicableToThePackagedTier` requires **zero**. A tier probe
stuck on one answer would otherwise look correct from whichever side agreed with it. For the same
reason a *missing* trailer is never read as a count of zero — that would let a host which stopped
reporting satisfy the packaged assertion by silence.

The gate keys off the entry assembly, not `PackageRuntime.IsPackaged`: a fixture that skipped
whenever identity was missing would treat the fault as an excuse, reporting green where the tier
should be red. The guard fixture fails instead — which is the behaviour that makes the requirement
structural.

If a fixture ever needs the *absence* of identity, adding a mirror `SelfTestTier.Unpackaged` is
deliberately **two** changes, not one: the enum member, and relaxing
`EveryFixture_IsApplicableToThePackagedTier` — which today requires the packaged host to exclude
nothing, so the first unpackaged-only fixture would fail it while behaving correctly. Do both at
once, with a real fixture to pin the contract against.

### Scope and knobs

The whole corpus runs under identity, split across three CI runners. With two runners, the test
step took 2m35s-3m07s per shard on hosted runners in 2026-09.

| Environment variable | Effect |
|---|---|
| `REACTOR_PACKAGED_FILTER=<substring>` | Narrow to a subset. `Packaged_IdentityGuard` is fetched in a second pass if your filter excludes it. |
| `REACTOR_SELFTEST_SHARD=<k>/<n>` | Run one shard, as CI does. Shared with the unpackaged wrapper; `Packaged_IdentityGuard` is pinned into every shard. |
| `REACTOR_PACKAGED_HOST_DIR=<dir>` | Use a different built layout. Absolute, cwd-relative, or repo-relative. |
| `REACTOR_PACKAGED_TIMEOUT_SECONDS=<n>` | Override the 900 s process budget. |

### Requirements

- **Developer Mode** (or sideloading) — registering an unsigned loose layout needs it. Without it
  the tier **fails** rather than skipping.
- Build with `-p:Platform=x64` (or `ARM64`), like any WinUI app project.
- The registration is removed in `ClassCleanup` and again by the CI job's `always()` step; a leaked
  one owns the alias and would make the next run exercise a stale binary.

---

## 4. E2E tests (`tests/Reactor.AppTests`) — MSTest + winapp ui

End-to-end tests that use the winapp CLI (`winapp ui`) to simulate real user input (clicks, keyboard, tab navigation) through the cross-process UI Automation pipeline. These verify the full input → render → output path and validate that UIA properties are visible to assistive technology.

**When to run:** before shipping. Slow, and requires the winapp CLI.

E2E test classes (across two host apps):

| Class | Host | What it tests |
|-------|------|---------------|
| `InteractiveTests` | WinUI | Counter clicks, observable mutation |
| `AccessibilityTests` | WinUI | WCAG property validation via UIA |
| `AccessibilityInteractionTests` | WinUI | Keyboard nav, live regions, headings, semantic panels |
| `EventHandlerTests` | WinUI | OnTapped, OnSizeChanged, OnPointerPressed, OnKeyDown, UseReducer |
| `DataGridTests` | WinUI | Click-to-edit, keyboard commit |
| `ToolkitInputTests` | WinUI | Toolkit range thumbs, suggestion/token input, sizer drags, actual Tab focus |
| `WinFormsInteropTests` | WinForms | XAML Island rendering, tab navigation, UIA across boundaries |

```bash
dotnet test tests/Reactor.AppTests

# A specific class
dotnet test tests/Reactor.AppTests --filter "ClassName=Microsoft.UI.Reactor.AppTests.Tests.AccessibilityTests"
```

> **Requires:** the **winapp CLI** (`winapp ui`). Install it with `winget install Microsoft.WinAppCli` (or run `./bootstrap.ps1`, which installs it for you). The harness resolves it from `$REACTOR_WINAPP_EXE` (an absolute path, honored first), then `%LOCALAPPDATA%\Microsoft\WindowsApps\winapp.exe`, then `winapp` on PATH. Unit and selftest runs don't need it.
>
> **WinForms tests** also require `Reactor.WinFormsTests.Host` to build. It launches a separate WinForms app with a XAML Island.

When `viaSendInput: true` injects a modifier chord, it can compress the gap between key messages
enough that queue ordering makes a timing-sensitive race always won or always lost (`p` is `0`
or `1`) for that environment and tool version. If the defect is *when* state is read rather than
*whether* input arrived, prove the detector with a mutation before counting repeated green E2E
runs as evidence.

### Toolkit real-input cases (#1601)

`ToolkitInputTests` hosts the actual `samples/apps/wct-controls` pages and mappings,
not parallel test-only adapters. Both test hosts import the same sample sources and
dependencies. The six `ToolkitInput_*` routes expose only range, rich suggestions,
tokenizing text and the three sizers; they never navigate to the camera page.
The host adds template-part automation IDs and read-only, sequenced native observations.
Tests require an observation newer than the first post-action read, so a rejected
range edit cannot pass on a stale pre-drag value.

The eight cases cover accepted and rejected drags of both range thumbs, two
Down/Enter rich-suggestion commits, typed token conversion/free text/removal,
ContentSizer height, PropertySizer target width and both bounds, GridSplitter
column widths, and forward/reverse focus traversal through the range thumbs.
Keyboard tests use `App.SendKeys(..., viaSendInput: true)` without a focus target;
pointer actions use `App.Click`/`App.Drag`. UIA Invoke is used only by the existing
fixture navigator/reset infrastructure, never as the interaction under test.
Drag diagnostics are captured in MSTest output/TRX: the pre-drag source bounds,
DPI and requested destination, followed by the unmodified successful CLI JSON
with its resolved endpoints. These are input geometry, not native manipulation
deltas; do not infer the latter from pointer displacement alone.
ContentSizer additionally buffers native manipulation starting/started/delta/completed
events, initial target size and drag settings, then publishes them as HelpText only
after completion. Its oracle derives the exact declared height from the native
cumulative deltas and captured initial ActualHeight using Toolkit's truncation and
bounds contract, not raw pointer distance. It requires a fresh completed gesture,
nonzero movement in the intended direction, matching CLI coordinates/window,
independent advertised-target identity and measurements, and an unchanged sizer
sibling. Forward and reverse gestures each use their own start size. Only settled
layout retains the existing two-DIP rounding tolerance; declared height must match
exactly. The observers do not mark events handled, change manipulation settings or
request renders during input. `ContentSizerOracleTests` exercises this validation
headlessly without starting the host.
GridSplitter has a separate oracle for its native Columns/PreviousAndNext,
two-star-column contract. It captures the advertised grid/panes independently,
checks stable definition identities and exact native star weights from initial
ActualWidths plus/minus the signed cumulative delta, then checks settled pane
geometry and the unchanged pixel middle column/grid/row. Native bounds reject
invalid candidate pairs; this is not PropertySizer's clamp contract.
`GridSplitterOracleTests` covers the pure calculation and evidence validation.
RangeSelector keyboard **value** changes remain unsupported by the sample's
controlled mapping because this Toolkit version does not raise `ValueChanged`
for them. Tab traversal does not claim to cover that limitation.

Headless preparation (no host launch or package registration):

```powershell
dotnet build tests\Reactor.AppTests -c Debug -p:Platform=x64 -p:SkipSignaturesGen=true -m:1 -nodereuse:false
dotnet build tests\Reactor.PackagedTests.Host -c Debug -p:Platform=x64 -p:SkipSignaturesGen=true -m:1 -nodereuse:false
pwsh -NoProfile -File tests\Reactor.AppTests\InputGuardClassification.Tests.ps1
dotnet test tests\Reactor.AppTests --no-build -c Debug -p:Platform=x64 --filter "ClassName=Microsoft.UI.Reactor.AppTests.Tests.InputCapabilityDiagnosticsTests|ClassName=Microsoft.UI.Reactor.AppTests.Tests.ContentSizerOracleTests|ClassName=Microsoft.UI.Reactor.AppTests.Tests.GridSplitterOracleTests|ClassName=Microsoft.UI.Reactor.AppTests.Tests.InfrastructureHelperTests"
```

For a separately authorized read-only readiness capture,
`SessionInteractivityGuard.CaptureInputCapability()` records one `GetCursorPos`
result and its immediate native error before sampling caller/desktop metadata.
Error zero on a failed call is reported as unknown, never fabricated as
`ACCESS_DENIED`. Metadata is labeled as later, non-atomic context; it does not
prove the reason for the earlier result. `GetState()` remains a separate probe:
`Active` does not establish that its WTS query succeeded or guarantee foreground
ownership, and cursor readability does not prove a future input call is allowed.
The existing failure remains Inconclusive and prevents dispatch without retry.
CI's skipped-input gate and stress reporting recognize the stable
`[REACTOR_E2E_INPUT_BLOCKED]` marker, independently of the precise native error
wording, so these Inconclusive results cannot be mistaken for executed passes.
`InputCapabilityDiagnosticsTests` checks this reporting with fake observations,
without making native readiness calls.

Compilation and headless helper tests are **not runtime input passes**. To execute
the new cases, obtain explicit authorization for an unlocked, interactive Windows
desktop with input injection available, the pinned SDK/.NET runtime and a working
`winapp ui` CLI. Reserve that desktop for the run, with no simultaneous user input,
other UI automation or selftests. No camera access, OS settings changes, elevation
or Appx installation/registration is needed. After authorization, the bounded run is:

```powershell
$env:REACTOR_E2E_RETRIES = '0'
dotnet test tests\Reactor.AppTests --no-build -c Debug -p:Platform=x64 --filter "ClassName=Microsoft.UI.Reactor.AppTests.Tests.ToolkitInputTests" --report-trx --report-trx-filename toolkit-input.trx
```

Require eight executed passes, not skips/inconclusive results. Stop on detected
human input and seek renewed authorization rather than trying another transport
or host. Runtime checks and mutation checks remain necessary before closing #1601;
the authored test inventory alone does not establish coverage.

### The suite runs as one named winapp workflow

> **This section describes a winapp that carries [winappCli#767][winapp767], and nothing in it is
> in force without one.** That PR *introduced* interactive-desktop coordination wholesale — the
> lock, the scheduler, the participant registry, the `ui yield` verb, and the coordination call in
> every `ui` verb. It merged **2026-09-09** and first shipped in **v0.7.0 (2026-09-24)**; every
> earlier release (v0.6.0, v0.6.1) predates it and has **no turn arbitration at all** — not merely
> a missing `ui yield`. `setup-WinAppCli` downloads `releases/download/<tag>/winappcli-<arch>.zip`
> and defaults to `latest`, so CI picked v0.7.0 up automatically. Against an older build the
> stamped variable is simply an unread environment variable: inert, harmless, and
> forward-compatible, which is why this wiring started working the day a release carried #767 with
> no change here. The E2E job records which winapp it resolved and whether the verb is present in its step
> summary, so this is an observed fact per run rather than an assumption; `ui yield` is a sound
> sentinel for the whole subsystem precisely because #767 is what added it.

[winapp767]: https://github.com/microsoft/winappCli/pull/767

Every `winapp ui` mutation takes a turn on the interactive desktop, so two agents driving UI at
once are serialized rather than interleaved. That arbitration is unconditional and cannot be
switched off. What *is* opt-in is **continuity**: an anonymous `winapp ui` command drops the
desktop the instant it exits, so a concurrent run can slip in between our click and the assertion
that reads its result. A command that names its workflow keeps a short post-command idle grace
instead, which closes that window.

`WinAppUi` therefore stamps `WINAPP_UI_WORKFLOW_ID` onto every child it spawns
(`WinAppUi.CreateStartInfo` is the single site, so no verb can miss it), and `AppTestBase` yields
the turn in `[TestCleanup]` once a test has actually used winapp — holding it across the much
longer gaps *between* tests would block a waiting agent for the idle grace after every test.

The yield is also gated on the resolved winapp implementing `ui yield` at all, probed once per
test process and cached on `WinAppUi.SupportsUiYield`. Against a pre-#767 build there is no turn
to release, so the handoff would spawn a `winapp.exe` per UI test only to have it exit on an
unknown verb.

**The probe reads the command set, not an exit code.** It asks `winapp ui --cli-schema` for the
command set and looks for `yield` among the subcommand names, falling back to parsing
`winapp ui --help` on builds that predate that flag (both described below). The obvious cheaper
probe does not work, and the way it fails is worth knowing, because it looks like it works.
Measured against winapp 0.6.3-prerelease.92:

```text
winapp ui yield        --help  -> exit 0   (verb exists)
winapp ui bogusverbxyz --help  -> exit 0   (verb does NOT exist)
winapp ui bogusverbxyz         -> exit 1   (control: the non-help path still errors)
```

An unrecognized verb is not rejected. winapp prints the *parent* help instead — output
byte-identical to `winapp ui --help`, never naming the token it did not understand — so an
exit-code probe answers "present" for every verb, including invented ones. Searching that output
for the verb name fails for the same reason: the parent listing carries every verb's description,
so the word is there whether or not the verb is. Only a command entry separates them.

The probe asks `winapp ui --cli-schema` first, which answers exactly rather than by inference: it
emits a JSON object whose `subcommands` keys *are* the command set, so no prose is interpreted and
a description can never be mistaken for a verb. Parsing `winapp ui --help` is kept as a fallback
rather than deleted, because a winapp old enough to lack `yield` may also predate `--cli-schema` —
and that is exactly the build this probe exists to detect, so answering `Unreadable` there would
throw away a measurement the older path can still make. The help parser reads command entries as
the lines at the section's *shallowest* indent: renderers wrap long descriptions onto more deeply
indented continuation lines, whose first word is prose that would otherwise read as a command.

The probe is a tri-state (`WinAppUi.UiVerbSupport`). `Unreadable` is deliberately not folded into
`Absent`: if no command set comes back, or none of the long-standing verbs (`status`, `inspect`,
`invoke`) appear in it, then the parse failed and nothing was established — reporting that as
"the verb is missing" would be publishing a measurement that was never taken, and would also let
a future reformat of winapp's help read as "yield was removed" forever. Under
`REACTOR_E2E_REQUIRE_UI_YIELD`, anything short of `Present` fails.

Both attempts share a single 10-second budget, and a schema attempt that *times out* stops the
probe rather than falling through. A binary that hangs has not reported that `--cli-schema` is
unsupported, so spawning a second child to hang again would spend the rest of the budget to learn
nothing — and two independently bounded waits would let an unresponsive winapp cost twice the
advertised probe time. The worst case is one 10-second wait plus a single 5-second kill grace
(`TryKill` waits that long for the child to actually go), so 15 seconds rather than 10.

**CI enforces the verb, and proves the gate can fire.** Since winapp v0.7.0 (2026-09-24) ships
#767, the E2E job runs the suite with `REACTOR_E2E_REQUIRE_UI_YIELD=1`, so an unconfirmed verb
fails the job instead of skipping. The CLI is deliberately left unpinned (`setup-WinAppCli`
defaults to `latest`): releases only move forward, so `latest` carries the verb, and a future
release that dropped it *should* redden the job rather than be hidden by a pin.

That covers the passing arm, but a gate only ever observed passing establishes nothing. The
`Prove the strict ui yield gate can fail` step therefore points `REACTOR_WINAPP_EXE` at a binary
that is not winapp and requires the run to fail **and** carry the gate's own message — a bare
non-zero exit would equally match an invalid command line (5) or a zero-test run (8). Pointing at
a non-winapp keeps that deterministic no matter which version `latest` resolves to.

An ambient `WINAPP_UI_WORKFLOW_ID` wins, so an agent harness can group a whole test run with its
own surrounding `winapp ui` calls into one workflow. Only a *usable* value is inherited: winapp
rejects an empty or over-long id on every single command, so one of those would fail the entire
suite rather than merely lose continuity, and the harness synthesizes an id instead.

> **Which winapp is "the resolved winapp" matters.** `WinAppUi.ResolveWinAppExe()` prefers
> `$REACTOR_WINAPP_EXE`, then `%LOCALAPPDATA%\Microsoft\WindowsApps\winapp.exe`, and only then
> `PATH`. Installing a specific winapp and putting it on `PATH` therefore does not guarantee the
> suite uses it. CI's capability step resolves *`PATH` ahead of the alias* — deliberately not the
> harness's order, because `setup-WinAppCli` installs into a tool directory it prepends to `PATH`
> and never touches LocalAppData, so preferring the alias would mean the build CI just installed
> is never the one tested — and exports the winner as `REACTOR_WINAPP_EXE`. Since that is the
> harness's *first* candidate, the two still agree: CI picks, the harness follows. The suite logs
> the path it resolved beside the capability for the same reason. This was not hypothetical: the
> step and the suite once reported opposite answers for the verb inside a single job. Note that
> CI pins the *setup action* by SHA but not the CLI version it installs (the action's `version`
> input defaults to `latest`), which is deliberate — see the strict-gate note above.

> **This does not stop a non-winapp window stealing the foreground.** Turn arbitration only
> coordinates winapp callers. On a busy desktop, clicks still fail with
> `{"error":{"code":"foreground_not_target"}}` when an unrelated app takes the foreground
> mid-test — a real and reproducible source of local flake that is *not* a product regression.
> Running the tier on a desktop you are not also using is the only fix for that.

> **Don't foreground the Host with a bare `SetForegroundWindow` from the test process.** winapp's
> click/drag verbs activate the Host with a real pointer press, but a test that asks for the
> foreground itself is subject to Windows' foreground lock: once another process's input (such as
> an earlier winapp click) has activated a different window, the long-lived test process's call is
> silently refused. Every retry then repeats the same refused call. `MarkdownSelectionInputProofTests.AcquireForeground`
> first injects a zero mouse input (no movement, no button) so the test process owns the last
> input, then retries `SetForegroundWindow` each poll. It avoids an `AttachThreadInput` bridge,
> which can block on a hung foreground thread. On timeout it reports what held the foreground.

> **Our own Host launch is one of those windows.** The guarantee covers the *body* of a run,
> not its startup. `HostLaunch.LaunchAndBind` starts the Host and brings its window up directly,
> before any `winapp ui` call has been made and therefore before this suite holds a turn at all.
> So two suites whose startups overlap can each foreground a Host while the other is mid-input,
> and the symptom is an ordinary `foreground_not_target` on the *other* agent's click. Stagger
> starts if you are launching several runs at once; once both are past `AssemblyInit` the
> arbitration above applies normally. Closing this properly needs winapp to arbitrate a turn for
> a process it did not spawn, which is not something the CLI exposes today.

### Don't parallelize the E2E tier

The assembly carries `[assembly: DoNotParallelize]`. That is not a performance preference: the
tier's tests share a desktop, a workflow id and a process-wide winapp invocation counter, so they
are not independent in the way parallelization assumes. Two examples of what breaks, both
silently — a headless test can see the invocation counter move because a *concurrent* UI test
spawned winapp, and then release the shared turn out from under it; and `WinAppWorkflowIdTests`
sends a real `ui yield` to prove the wiring works, which would release whatever turn a neighbour
was holding. MSTest does not parallelize unless asked, so the attribute changes nothing today;
it is there so a `.runsettings` or a `--parallel` can't flip the assumption the tier is built on
without anyone noticing, because the resulting failures would read as ordinary UI flake.

CI instead splits the tier across **two runners**, each with its own desktop, using
`tests/Reactor.AppTests/Select-E2EShard.ps1`. Shard 1 runs the classes listed in `ci.yml`'s
`E2E_SHARD1_CLASSES`, and shard 2 runs the exact complement, so a new class lands in shard 2
automatically. Before either shard runs, discovery must show both halves non-empty and summing
to the whole suite. Afterwards, each shard's TRX must account for every test it selected. Each
shard uploads its TRX, which holds the per-test durations to rebalance the list against. The
selector's discovery-output parser is pinned by `Select-E2EShard.Tests.ps1`, which each shard runs
before selecting.

### Don't co-locate the E2E and selftest tiers

CI runs them as separate jobs on separate runners today, and that isolation is load-bearing
rather than incidental. E2E drives real pointer input, foregrounds windows and changes Z-order;
some selftest fixtures read live desktop state — the two `CenterOnCurrent`-based ones sample the
cursor's monitor while opening a real window. Running E2E first on one machine and then
`--self-test` took a clean unmodified tree from 0 to 8 failures — reproducible, and the standing
repro for those fixtures. So if you consolidate jobs to save runner minutes, or run both tiers
locally back-to-back, expect selftest reds that are an artefact of tier ordering and not of your
change. Fix the fixtures' desktop-state dependence before merging the jobs, not after.

---

## Code coverage

The canonical coverage metric is **unit + selftest merged**. Run both and merge:

```bash
# (install once: dotnet tool install -g dotnet-coverage)

# --- Unit tests ---
dotnet build tests/Reactor.Tests -c Debug -p:Optimize=false -p:DebugType=portable
dotnet-coverage collect -s coverage.settings.xml \
  --output unit.cobertura.xml --output-format cobertura \
  -- dotnet test tests/Reactor.Tests --no-build

# --- Selftest ---
# Step 1: Rebuild with explicit Debug settings (required for instrumentation)
dotnet build src/Reactor                      -c Debug -p:Optimize=false -p:DebugType=portable --no-incremental
dotnet build tests/Reactor.AppTests.Host      -c Debug -p:Optimize=false -p:DebugType=portable --no-incremental

# Step 2: Instrument the product DLLs statically
#         (dynamic instrumentation skips referenced assemblies)
dotnet-coverage instrument \
  "tests/Reactor.AppTests.Host/bin/$(RuntimeIdentifier)/Debug/net10.0-windows10.0.22621.0/Microsoft.UI.Reactor.dll" \
  -s coverage.settings.xml
dotnet-coverage instrument \
  "tests/Reactor.AppTests.Host/bin/$(RuntimeIdentifier)/Debug/net10.0-windows10.0.22621.0/Microsoft.UI.Reactor.Advanced.dll" \
  -s coverage.settings.xml

# Step 3: Collect
dotnet-coverage collect -s coverage.settings.xml \
  --output selftest.cobertura.xml --output-format cobertura \
  -- dotnet run --project tests/Reactor.AppTests.Host --no-build -- --self-test

# --- Merge ---
# The exact union of covered lines. Not `dotnet-coverage merge`: it drops covered lines
# from these reports (tests/coverage/ci/README.md explains why). It refuses reports that
# do not list the same lines, such as a selftest report whose Microsoft.UI.Reactor.Advanced.dll was
# not instrumented in Step 2.
pwsh tests/coverage/ci/Merge-Cobertura.ps1 -OutFile merged.cobertura.xml \
  unit.cobertura.xml selftest.cobertura.xml
```

Replace `$(RuntimeIdentifier)` with `ARM64` or `x64`, or omit the platform segment if you used the default platform from `Directory.Build.props`. The `coverage.settings.xml` file in the repo root controls which modules are included and excludes generated code (`obj/`, `*.g.cs`) and test-host scaffolding exercised only by the winapp/E2E runner.

### When `run-coverage.ps1` aborts before the merge

`tools/coverage/run-coverage.ps1` (`-UnitOnly`, `-SkipBuild`) drives the recipe above and writes
`coverage/merged.cobertura.xml`. It **aborts before the merge step on any test failure**, so a
red selftest fixture — the `CenterOnCurrent` pair in §2 above is the usual one — leaves you with
both legs collected and no merged file. Merge them by hand:

```powershell
pwsh tests/coverage/ci/Merge-Cobertura.ps1 -OutFile coverage\merged.cobertura.xml coverage\unit.cobertura.xml coverage\selftest.cobertura.xml
```

### Running coverage in CI

You don't have to run the merge locally — the **Coverage** workflow
(`.github/workflows/coverage.yml`) runs this same unit + selftest recipe and
reports the merged line/branch numbers, **compared against a cached `main`
baseline**. It runs the recipe as parallel lanes: one unit lane and three selftest
shards, each running `Measure-Coverage.ps1 -Part Unit|SelfTest`. A final
**Merged coverage** job unions their reports (`-Part Merge`), and refuses to
report a number unless it received exactly the expected lane reports.

- **Automatic on every PR:** it runs on each PR commit, measures the merged
  coverage of the **PR head** (a unit lane and three selftest shards, merged), and posts a **sticky
  comment** showing `base | PR | Δ` for line + branch, with a direction-aware
  status (✅ higher / ⚠️ lower / ≈ within noise). It updates in place on new
  commits. No action needed — it just works. (Doc-only PRs are skipped.)
- **Baseline refresh on `main`:** each push to `main` measures that commit and stores
  a `coverage-baseline` artifact, so PRs never re-measure main. A PR compares
  against the baseline of the `main` commit it is based on (its merge base), waiting
  up to 45 minutes if that commit is still being measured. If that commit has no
  baseline, the PR uses its nearest ancestor's and the comment says how many commits
  apart they are. See the
  [baseline model](tests/coverage/ci/README.md#baseline-model). Until the first
  post-merge push publishes a baseline, PRs render "baseline unavailable".
- **Manual trigger (PR):** use **Actions → Coverage → Run workflow** and enter the
  PR number, or run `gh workflow run coverage.yml -f pr_number=<PR>`. This measures
  that PR head (works for forks) and writes the numbers to the run's **job
  summary** — it does not post a PR comment (the poster only comments for automatic
  `pull_request` runs, where the PR is resolved from the trusted head SHA).
- **Manual trigger (branch):** run it with the PR number left **blank** to measure
  the selected branch — e.g. `gh workflow run coverage.yml --ref main` (on the
  default branch this refreshes the baseline). The **absolute** numbers are written
  to the run's **job summary**.

The measurement runs in the unprivileged `pull_request` context (it builds and
runs PR code, so it holds no write token) and uploads only the raw numbers; the
privileged `coverage-comment.yml` (`workflow_run`) checks out trusted code,
re-validates the head numbers **and** the `main` baseline for the PR's base, renders the
comparison comment, and posts it, resolving the target PR from the trusted
`workflow_run` head SHA. Measuring only the head, not the base as well, keeps a PR to
one measurement; a missing baseline is non-fatal (it degrades to a "baseline unavailable"
note). See [`tests/coverage/ci/README.md`](tests/coverage/ci/README.md) and the
workflow headers for the full layout + security rationale.
