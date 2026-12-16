<#
.SYNOPSIS
    Map a package version to the 4-part numeric version a VSIX manifest needs.

.NOTES
    Dot-sourced by Build-Vsix.ps1, which stamps the manifest with it, and by the
    OneBranch VSIX job (build/pipelines/templates/reactor-vsix-steps.yml), which
    checks the stamped manifest against it. One copy keeps the two from drifting.

    0.1.0-preview.19 -> 0.1.0.19 (last number in the prerelease suffix), 0.1.0 ->
    0.1.0.0, and a version that is already 4-part numeric passes through.
#>

function Convert-ToVsixVersion([string]$InputVersion) {
    if ([string]::IsNullOrWhiteSpace($InputVersion)) { return $null }
    if ($InputVersion -match '^(\d+)\.(\d+)\.(\d+)\.(\d+)$') { return $InputVersion }
    if ($InputVersion -notmatch '^(\d+)\.(\d+)\.(\d+)(?:[-+]([^+]+))?') {
        throw "Version '$InputVersion' cannot be converted to a VSIX-safe numeric version."
    }

    $major = [int]$Matches[1]
    $minor = [int]$Matches[2]
    $patch = [int]$Matches[3]
    $suffix = $Matches[4]
    $revision = 0
    if ($suffix) {
        $numbers = [regex]::Matches($suffix, '\d+') | ForEach-Object { [int]$_.Value }
        if ($numbers) {
            $revision = ($numbers | Select-Object -Last 1)
        }
    }
    return "$major.$minor.$patch.$revision"
}
