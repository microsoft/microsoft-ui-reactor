# Release checks shared by build/pipelines/templates/reactor-build-steps.yml (the OneBranch build
# that ships) and .github/workflows/release.yml (the public validation build), so the two can't
# drift. Dot-source it from PowerShell 7.

# The live <ReactorPublicVersion> in Directory.Build.props. Commented-out definitions are ignored
# and the last definition wins, as in MSBuild (mirrors VersionSource.Parse in the CLI).
function Get-ReactorPublicVersion([string] $PropsPath) {
    $live = [regex]::Replace((Get-Content -Raw -LiteralPath $PropsPath), '<!--.*?-->', '', 'Singleline')
    $versions = [regex]::Matches($live, '<ReactorPublicVersion>\s*([^<]+?)\s*</ReactorPublicVersion>')
    if ($versions.Count -eq 0) { throw "ReactorPublicVersion not found in $PropsPath." }
    $versions[$versions.Count - 1].Groups[1].Value.Trim()
}

# A release tag publishes to nuget.org and feeds the GitHub release, so its package version, the
# tag and the docs' <ReactorPublicVersion> must be one version. Throws when they disagree on a
# refs/tags/v* build. Other branches, and the nightly channel, are not release builds. Returns the
# tag version it checked, or $null when the build isn't a release build.
function Assert-ReleaseVersion([string] $SourceBranch, [string] $PackageVersion, [string] $Channel, [string] $PropsPath) {
    if ($SourceBranch -notlike 'refs/tags/v*' -or $Channel -eq 'nightly') { return $null }
    $tagVersion = $SourceBranch.Substring('refs/tags/v'.Length)
    if ($PackageVersion -ne $tagVersion) {
        throw "Package version '$PackageVersion' does not match release tag version '$tagVersion'. Leave the version parameter as 'auto' for tag builds."
    }
    $propVersion = Get-ReactorPublicVersion $PropsPath
    if ($propVersion -ne $tagVersion) {
        throw "Release tag version '$tagVersion' does not match ReactorPublicVersion '$propVersion' in Directory.Build.props. See docs/contributing/release-runbook.md."
    }
    $tagVersion
}

# The framework package bundles Reactor.Wrappers.Abstractions.dll into lib/ (spec 058 §15.7), and
# Reactor.slnx builds that project per platform: packing after a whole-solution build is what put
# an ARM64-only copy in the v0.1.0-preview.15 and v0.1.0-preview.16 packages. Only build order keeps
# it out, so check what was packed: every managed DLL outside runtimes/ must be platform-neutral IL
# (I386 machine, IL-only, no 32-bit requirement). Returns the checked entries.
function Assert-PackagesAnyCpu([string] $NupkgDirectory) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $checked = [System.Collections.Generic.List[string]]::new()
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($nupkg in Get-ChildItem $NupkgDirectory -Filter *.nupkg -File) {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($nupkg.FullName)
        try {
            foreach ($entry in $zip.Entries) {
                # RID-specific assets under runtimes/ may target one platform on purpose.
                if ($entry.FullName -notlike '*.dll' -or $entry.FullName -like 'runtimes/*') { continue }
                $bytes = [System.IO.MemoryStream]::new()
                $stream = $entry.Open()
                try { $stream.CopyTo($bytes) } finally { $stream.Dispose() }
                $bytes.Position = 0
                $pe = [System.Reflection.PortableExecutable.PEReader]::new($bytes)
                try {
                    $machine = $pe.PEHeaders.CoffHeader.Machine
                    $cor = $pe.PEHeaders.CorHeader
                    $anyCpu = $null -ne $cor -and
                        $machine -eq [System.Reflection.PortableExecutable.Machine]::I386 -and
                        $cor.Flags.HasFlag([System.Reflection.PortableExecutable.CorFlags]::ILOnly) -and
                        -not $cor.Flags.HasFlag([System.Reflection.PortableExecutable.CorFlags]::Requires32Bit)
                    $checked.Add("$($nupkg.Name): $($entry.FullName)")
                    if (-not $anyCpu) {
                        $flags = if ($cor) { $cor.Flags } else { 'none (not managed)' }
                        $problems.Add("$($nupkg.Name): $($entry.FullName) has machine $machine, CLR flags $flags.")
                    }
                } finally { $pe.Dispose() }
            }
        } finally { $zip.Dispose() }
    }
    # The assembly this check exists for must be among those checked, or it proves nothing.
    if (-not ($checked | Where-Object { $_ -like '*/Reactor.Wrappers.Abstractions.dll' })) {
        throw "No packed Reactor.Wrappers.Abstractions.dll under $NupkgDirectory. Checked: $($checked -join '; ')"
    }
    if ($problems.Count -gt 0) { throw "Packed assemblies that are not AnyCPU:`n$($problems -join "`n")" }
    $checked
}

# Exactly one package per expected id, one lib/ folder per package, and ReactorApplication.xbf
# beside Microsoft.UI.Reactor.dll. A file packed to a literal lib\$(TargetFramework)\ path lands in
# a second folder (…22621.0 vs NuGet's …22621); only a pack of an already-built tree shows it.
function Assert-PackageLayout([string] $NupkgDirectory,
    [string[]] $PackageIds = @('Microsoft.UI.Reactor', 'Microsoft.UI.Reactor.Advanced', 'Microsoft.UI.Reactor.Devtools')) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $packages = @(Get-ChildItem $NupkgDirectory -Filter *.nupkg -File | Where-Object { $_.Name -notlike '*.symbols.nupkg' })
    if ($packages.Count -eq 0) { throw "No .nupkg under $NupkgDirectory." }
    $problems = [System.Collections.Generic.List[string]]::new()
    # All the packages ship together; a missing one must fail here, not publish a partial release.
    # A digit after the id keeps Microsoft.UI.Reactor from matching Microsoft.UI.Reactor.Advanced.
    foreach ($id in $PackageIds) {
        $matched = @($packages | Where-Object { $_.Name -match "^$([regex]::Escape($id))\.\d" })
        if ($matched.Count -ne 1) { $problems.Add("Expected one $id package in $NupkgDirectory, found $($matched.Count).") }
    }
    foreach ($nupkg in $packages) {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($nupkg.FullName)
        try { $entries = @($zip.Entries | ForEach-Object FullName) } finally { $zip.Dispose() }
        $libs = @($entries | Where-Object { $_ -like 'lib/*/*' } | ForEach-Object { $_.Split('/')[1] } | Sort-Object -Unique)
        if ($libs.Count -ne 1) {
            $problems.Add("$($nupkg.Name) has $($libs.Count) lib/ folders: $($libs -join ', ')")
        } elseif ($nupkg.Name -match '^Microsoft\.UI\.Reactor\.\d') {
            foreach ($required in 'Microsoft.UI.Reactor.dll', 'Microsoft.UI.Reactor.pri', 'Microsoft.UI.Reactor/Hosting/ReactorApplication.xbf') {
                if ($entries -notcontains "lib/$($libs[0])/$required") { $problems.Add("$($nupkg.Name) has no lib/$($libs[0])/$required") }
            }
        }
    }
    if ($problems.Count -gt 0) { throw "Package layout problems:`n$($problems -join "`n")" }
    $packages.Count
}
