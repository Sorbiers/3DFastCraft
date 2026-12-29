# Cut a release in one go, once the notes are written. Only ever run when a release was asked for.
#
#   tools\dev\release.ps1 -Version 4.5.4 -Notes build\release-notes-v4.5.4.md
#   tools\dev\release.ps1 -Version 4.5.4 -Notes ... -SkipTests     when the suite was run already
#
# Steps, stopping at the first that fails: set <Version> in the csproj, run the suite, build.bat,
# pack.ps1 for the zip, print each download's size and SHA-256 (the notes and the site want them),
# commit "3DFastCraft x.y.z", put it on main as one commit, tag that, push main and the tag, and
# publish the GitHub release with the zip and the exe.
# The notes file must already carry both SHAs: run with -Prepare first to get them, edit the notes,
# then run again without it.
#
# The branch worked on is never pushed, and neither is its history: what is on it is not meant for
# GitHub, the roadmap least of all. main gets the files as they are at the release and nothing of how
# they came to be, and is then taken back into the branch so the next release goes on from there.
param(
    [Parameter(Mandatory)] [string]$Version,
    [string]$Notes = "",
    [switch]$Prepare,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location $root

function Step($what) { Write-Output "-- $what" }
function Check($what) { if ($LASTEXITCODE -ne 0) { Write-Output "FAILED: $what"; exit 1 } }

if (Get-Process 3DFastCraft -ErrorAction SilentlyContinue) { Write-Output "3DFastCraft is running - close it first (build.bat cannot replace the exe)."; exit 1 }

$csproj = "src\FastCraft3D\FastCraft3D.csproj"
$text = [IO.File]::ReadAllText($csproj)
$updated = [regex]::Replace($text, "<Version>[^<]*</Version>", "<Version>$Version</Version>")
if ($updated -ne $text) { [IO.File]::WriteAllText($csproj, $updated); Step "version set to $Version" }

if ($Prepare) {
    if (-not $SkipTests) { Step "tests"; & "$PSScriptRoot\check.ps1" -All; Check "tests" }
    Step "build"; & (Join-Path $root "build.bat") | Select-Object -Last 3; Check "build"
    Step "zip"; & "$PSScriptRoot\pack.ps1"
    Write-Output "Now write the notes, then run again with -Notes and without -Prepare."
    exit 0
}

if (-not $Notes -or -not (Test-Path $Notes)) { Write-Output "Notes file not found: '$Notes'"; exit 1 }
$downloads = "build\3DFastCraft.zip", "build\3DFastCraft.exe"
foreach ($file in $downloads) {
    if (-not (Test-Path $file)) { Write-Output "$file is not there - run with -Prepare first."; exit 1 }
    $sha = (Get-FileHash $file -Algorithm SHA256).Hash.ToLower()
    if (-not (Select-String -Path $Notes -SimpleMatch $sha -Quiet)) { Write-Output "The notes do not carry the SHA-256 of $file ($sha) - rebuild with -Prepare or fix the notes."; exit 1 }
}
if ((Get-Item $downloads[0]).LastWriteTime -lt (Get-Item $downloads[1]).LastWriteTime) { Write-Output "The zip is older than the exe - run tools\dev\pack.ps1 and put its SHA-256 in the notes."; exit 1 }

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
Step "commit on $branch"
git add $csproj README.md; Check "git add"
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) { git commit -q -m "3DFastCraft $Version"; Check "commit" }

git merge-base --is-ancestor main HEAD
if ($LASTEXITCODE -ne 0) { Write-Output "main has something $branch does not - merge main into it first, or the release would undo it."; exit 1 }
$private = git ls-tree -r --name-only HEAD -- docs/roadmap.md docs/roadmap.old.md
if ($private) { Write-Output "$private is in the commit, and is not to be published - git rm --cached it and commit."; exit 1 }

# Without checking main out: that would put its files over these, and the roadmap here, which Git is told to
# overlook, would be written over by the one main still has.
$released = "HEAD"
if ($branch -ne "main") {
    Step "main, as one commit"
    $released = (git commit-tree "HEAD^{tree}" -p main -m "3DFastCraft $Version").Trim(); Check "commit for main"
    git update-ref refs/heads/main $released; Check "main"
}
git tag -a "v$Version" -m "3DFastCraft $Version" $released; Check "tag"

Step "push main and the tag"
git push -q origin main; Check "push main"
git push -q origin "v$Version"; Check "push tag"
if ($branch -ne "main") { git merge -q -s ours main -m "Released as 3DFastCraft $Version"; Check "main back into $branch" }

Step "GitHub release"
gh release create "v$Version" $downloads --title "3DFastCraft $Version" --notes-file $Notes; Check "gh release"
# Read as JSON here rather than through --jq: Windows PowerShell drops the double quotes inside an
# argument to a native program, so the filter reached gh in two pieces and it refused it.
(gh release view "v$Version" --json assets | ConvertFrom-Json).assets | ForEach-Object { "$($_.name) $($_.size)" }
