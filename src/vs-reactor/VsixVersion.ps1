<#
.SYNOPSIS
    Map a package version to the 4-part numeric version a VSIX manifest needs.

.NOTES
    Dot-sourced by Build-Vsix.ps1, which stamps the manifest with it, and by the
    OneBranch VSIX job (build/pipelines/templates/reactor-vsix-steps.yml), which
    checks the stamped manifest against it. One copy keeps the two from drifting.

    0.1.0-preview.19 -> 0.1.0.19 (last number in the prerelease suffix), and a version that is
    already 4-part numeric passes through. A stable 0.1.0 -> 0.1.0.65535, so it sorts above every
    0.1.0 prerelease: Visual Studio only updates an installed extension to a higher version.
    Build metadata (+...) is ignored.
#>

function Convert-ToVsixVersion([string]$InputVersion) {
    if ([string]::IsNullOrWhiteSpace($InputVersion)) { return $null }
    if ($InputVersion -match '^(\d+)\.(\d+)\.(\d+)\.(\d+)$') { return $InputVersion }
    if ($InputVersion -notmatch '^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$') {
        throw "Version '$InputVersion' cannot be converted to a VSIX-safe numeric version."
    }

    $major = [int]$Matches[1]
    $minor = [int]$Matches[2]
    $patch = [int]$Matches[3]
    $prerelease = if ($Matches.Count -gt 4) { $Matches[4] } else { $null }
    $revision = 65535
    if ($prerelease) {
        $revision = 0
        $numbers = @([regex]::Matches($prerelease, '\d+') | ForEach-Object { [int]$_.Value })
        if ($numbers.Count -gt 0) { $revision = $numbers[-1] }
        if ($revision -ge 65535) { throw "Version '$InputVersion' has a prerelease number too large for a VSIX version." }
    }
    return "$major.$minor.$patch.$revision"
}
