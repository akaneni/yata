# Writes the winget manifests of a published version: the latest ones in microsoft/winget-pkgs with the
# version, installer, date and release notes replaced. Everything else, descriptions in English and
# Portuguese included, stays as it was reviewed there. Needs the GitHub CLI (gh). Submits nothing.
# Usage: ./tools/winget-manifest.ps1 -Version 0.10.0 -Out <folder> [-From <folder with base manifests>]
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Out, [string]$From)
$ErrorActionPreference = "Stop"

$id = "akaneni.Yata"
$package = "repos/microsoft/winget-pkgs/contents/manifests/a/akaneni/Yata"
$files = "$id.yaml", "$id.installer.yaml", "$id.locale.en-US.yaml", "$id.locale.pt-BR.yaml"
$utf8 = New-Object Text.UTF8Encoding $false
$Out = (New-Item $Out -ItemType Directory -Force).FullName

function Invoke-Gh {
    $result = & gh @args
    if ($LASTEXITCODE -ne 0) { throw "gh $args failed" }
    $result
}

# The versioned installer, never the Yata-Setup.exe copy: that one's download count is the site's.
$setup = "Yata-Setup-$Version.exe"
$release = Invoke-Gh release view "v$Version" -R akaneni/yata --json publishedAt | Out-String | ConvertFrom-Json
$date = ([datetime]$release.publishedAt).ToUniversalTime().ToString("yyyy-MM-dd")
$temp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid())
try {
    Invoke-Gh release download "v$Version" -R akaneni/yata -p $setup -p SHA256SUMS.txt -D $temp
    $hash = (Get-FileHash (Join-Path $temp $setup) -Algorithm SHA256).Hash
    if ((Get-Content (Join-Path $temp "SHA256SUMS.txt")) -notcontains "$($hash.ToLower())  $setup") {
        throw "$setup doesn't match the release's SHA256SUMS.txt"
    }
}
finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }

$base = @{}
if ($From) {
    foreach ($file in $files) { $base[$file] = [IO.File]::ReadAllText((Join-Path (Resolve-Path $From) $file), $utf8) }
}
else {
    $latest = Invoke-Gh api $package --jq ".[].name" | Sort-Object { [version]$_ } | Select-Object -Last 1
    "Based on $id $latest"
    # A file this script doesn't know (a new language, say) would be lost in silence.
    $published = Invoke-Gh api "$package/$latest" --jq ".[].name"
    if (Compare-Object $files $published) { throw "Unexpected files in $id ${latest}: $published" }
    foreach ($file in $files) {
        $content = (Invoke-Gh api "$package/$latest/$file" --jq ".content") -join ""
        $base[$file] = $utf8.GetString([Convert]::FromBase64String($content))
    }
}

function Set-Field([string]$file, [string]$name, [string]$value) {
    $pattern = "(?m)^([ -]*${name}: )[^\r\n]*"
    $count = [regex]::Matches($base[$file], $pattern).Count
    if ($count -ne 1) { throw "${file}: expected one $name, found $count" }
    $base[$file] = [regex]::Replace($base[$file], $pattern, "`${1}$value")
}

foreach ($file in $files) { Set-Field $file "PackageVersion" $Version }
Set-Field "$id.installer.yaml" "InstallerUrl" "https://github.com/akaneni/yata/releases/download/v$Version/$setup"
Set-Field "$id.installer.yaml" "InstallerSha256" $hash
Set-Field "$id.installer.yaml" "ReleaseDate" $date
Set-Field "$id.locale.en-US.yaml" "ReleaseNotesUrl" "https://getyata.app/changelog#v$Version"
Set-Field "$id.locale.pt-BR.yaml" "ReleaseNotesUrl" "https://getyata.app/pt/changelog#v$Version"

foreach ($file in $files) { [IO.File]::WriteAllText((Join-Path $Out $file), $base[$file], $utf8) }
"Manifests of $id $Version in $Out"
