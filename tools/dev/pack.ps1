# The two downloads of a release, from what build.bat has just made:
#
#   build\3DFastCraft.zip    the whole app: the exe, the Languages folder, and the Step folder that opens STEP files
#   build\3DFastCraft.exe    the exe alone, which does everything but that
#
# Their names have no version in them, so releases/latest/download/3DFastCraft.zip goes on working.
# Says each one's size and SHA-256. Changes nothing but the zip.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$build = Join-Path $root "build"
$zip = Join-Path $build "3DFastCraft.zip"

$parts = [ordered]@{
    "3DFastCraft.exe" = "$build\3DFastCraft.exe"
    "Languages\fr.json" = "$build\Languages\fr.json"
    "Languages\ru.json" = "$build\Languages\ru.json"
    "LICENSE.txt" = "$root\LICENSE"
    "THIRD-PARTY-NOTICES.md" = "$root\THIRD-PARTY-NOTICES.md"
}
if (-not (Test-Path "$build\Step\StepConverter.exe")) { throw "build\Step is not there: run tools\step\build.ps1 first, or the zip would open no STEP files." }
Get-ChildItem "$build\Step" -File | ForEach-Object { $parts["Step\$($_.Name)"] = $_.FullName }
# Languages somebody added to the source, and not what lies beside this PC's own copy for trying out.
Get-ChildItem "$root\src\FastCraft3D\Languages\*.json" | ForEach-Object { $parts["Languages\$($_.Name)"] = $_.FullName }
foreach ($file in $parts.Values) { if (-not (Test-Path $file)) { throw "$file is not there: run build.bat first." } }

$about = @"
3DFastCraft

Unpack the whole folder anywhere and start 3DFastCraft.exe. Nothing is installed.

Keep the folder together: it is what is portable, not the exe by itself.
  Step         opens STEP files. Without it everything else still works.
  Languages    French, German, Spanish and Russian, to correct, or to add
               another beside. The exe has them inside as well.
               The app takes the language of Windows, or the one chosen in
               Settings.

https://3dfastcraft.com
"@

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path $zip) { Remove-Item $zip -Confirm:$false }
$to = [IO.Compression.ZipFile]::Open($zip, "Create")
try {
    foreach ($name in $parts.Keys) {
        # Forward slashes, as the format has them: Windows' own backslashes come out as part of a name elsewhere.
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($to, $parts[$name], "3DFastCraft/" + $name.Replace("\", "/"), "Optimal")
    }
    $writer = New-Object IO.StreamWriter ($to.CreateEntry("3DFastCraft/Read me.txt").Open())
    $writer.Write($about.Replace("`r`n", "`n").Replace("`n", "`r`n"))
    $writer.Dispose()
} finally { $to.Dispose() }

foreach ($file in "3DFastCraft.zip", "3DFastCraft.exe") {
    $made = Get-Item "$build\$file"
    "{0}  {1} bytes ({2} MB)  sha256 {3}" -f $file, $made.Length, [math]::Round($made.Length / 1MB), (Get-FileHash $made -Algorithm SHA256).Hash.ToLower()
}
