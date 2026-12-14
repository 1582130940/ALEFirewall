<#
.SYNOPSIS
    Builds ALE Firewall as one small standalone executable.

.DESCRIPTION
    Targets .NET Framework 4.8, which ships with Windows 10 (1903+) and
    Windows 11. Nothing is bundled: the result is one exe.

        ALEFirewall-<commit>.exe                 opens the window
        ALEFirewall-<commit>.exe <command> ...   runs a command line command

    Version format: <Version>-<git commit 12>, e.g. 1.0.0-0123456789ab.
    The commit also appears in the output file name.

.PARAMETER Configuration
    Build configuration (Release by default).

.PARAMETER Commit
    Override the git commit part of the version.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Commit = ''
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot

$version = ([xml](Get-Content (Join-Path $here 'Directory.Build.props'))).Project.PropertyGroup.Version

if (-not $Commit) {
    try { $Commit = (git -C $here rev-parse --short=12 HEAD 2>$null) } catch { $Commit = '' }
}

if (-not $Commit) {
    $Commit = '000000000000'
    Write-Host 'No git commit found (not a repository yet) - version will read as "dev".' -ForegroundColor Yellow
}

# Manifests are parsed by Windows before any of our code runs; invalid XML there
# makes the exe fail to start with an unhelpful "side-by-side configuration"
# error. Fail the build here instead.
foreach ($manifest in Get-ChildItem -Path (Join-Path $here 'src') -Recurse -Filter app.manifest) {
    try {
        [xml](Get-Content $manifest.FullName -Raw) | Out-Null
    } catch {
        throw ("Invalid manifest " + $manifest.FullName + ": " + $_.Exception.Message)
    }
}

$fullVersion = "$version-$Commit"
$dist = Join-Path $here 'dist'

Write-Host "ALE Firewall $fullVersion  ($Configuration)" -ForegroundColor Cyan

# Keep the embedded changelog in sync with the commit being shipped.
& (Join-Path $here 'tools\gen-changelog.ps1') -Version $version

if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Force -Path $dist | Out-Null

$common = @('-c', $Configuration, "-p:GitCommit=$Commit",
            '-p:Optimize=true', '-p:DebugType=none', '-p:DebugSymbols=false',
            '-p:ErrorReport=none', '-p:GenerateDocumentationFile=false')

dotnet build (Join-Path $here 'src\ALEFirewall.App\ALEFirewall.App.csproj') @common
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

$appOut = Join-Path $here "src\ALEFirewall.App\bin\$Configuration\net48"
$exe = Join-Path $appOut 'ALEFirewall.exe'
if (-not (Test-Path $exe)) { throw "Build output not found: $exe" }

# One file. No companion DLL: the core sources are compiled in.
$final = Join-Path $dist "ALEFirewall-$Commit.exe"
Copy-Item $exe $final -Force

$info = (Get-Item $final).VersionInfo
$size = [math]::Round((Get-Item $final).Length / 1KB, 1)

Write-Host ''
Write-Host ("Artifact : " + (Split-Path $final -Leaf))
Write-Host ("Size     : " + $size + " KB")
Write-Host ("Version  : " + $info.ProductVersion + "  (file " + $info.FileVersion + ")")
Write-Host ("Path     : " + $final)
Write-Host ''
$artifact = Split-Path $final -Leaf
Write-Host 'Usage:' -ForegroundColor Green
Write-Host ('  double-click ' + $artifact + '   open the window')
Write-Host ('  ' + $artifact + ' list           list blocked programs')
Write-Host ('  ' + $artifact + ' --help         full command reference')
