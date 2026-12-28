<#
Makes the STEP converter, the Step folder beside the app: build\Step\StepConverter.exe and Open CASCADE's libraries.

  tools\step\build.ps1                      downloads Open CASCADE's source (49 MB) and builds it: 10 to 30 minutes, once
  tools\step\build.ps1 -Occt <folder>       uses one built before, with src and b in it, and makes only the converter

Needs the C++ tools of Visual Studio 2019 or newer. Only what reading STEP needs is built, and as libraries of
their own: the LGPL wants them to be replaceable. See main.cpp.
#>
param([string]$Occt = "$PSScriptRoot\..\..\build\occt", [int]$Cores = [Math]::Max(1, [int]($env:NUMBER_OF_PROCESSORS / 3)))
$ErrorActionPreference = 'Stop'

$version = 'V7_9_3'
$hash = '5ecf094ec6b12d5413dfb851d8c3590c354058aee556e32e408bdfbf8c357d57'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'The C++ build tools of Visual Studio are not installed.' }
$cmake = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"

New-Item -ItemType Directory -Force $Occt | Out-Null
$Occt = (Resolve-Path $Occt).Path

if (-not (Test-Path "$Occt\src\CMakeLists.txt")) {
    $archive = "$Occt\src.tgz"
    if (-not (Test-Path $archive)) { Invoke-WebRequest "https://codeload.github.com/Open-Cascade-SAS/OCCT/tar.gz/refs/tags/$version" -OutFile $archive -UseBasicParsing }
    if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne $hash) { throw "$archive is not the source this was written for." }
    New-Item -ItemType Directory -Force "$Occt\src" | Out-Null
    & "$env:SystemRoot\System32\tar.exe" -xzf $archive -C "$Occt\src" --strip-components=1
    if ($LASTEXITCODE) { throw 'Unpacking Open CASCADE failed.' }
}

if (-not (Get-ChildItem "$Occt\b" -Recurse -Filter TKDESTEP.dll -ErrorAction SilentlyContinue)) {
    $off = 'Draw', 'Visualization', 'DataExchange', 'ApplicationFramework', 'ModelingAlgorithms', 'ModelingData', 'FoundationClasses', 'DETools' | ForEach-Object { "-DBUILD_MODULE_$_=OFF" }
    $without = 'FREETYPE', 'FREEIMAGE', 'TCL', 'TK', 'OPENGL', 'D3D', 'VTK', 'TBB', 'RAPIDJSON' | ForEach-Object { "-DUSE_$_=OFF" }
    & $cmake -S "$Occt\src" -B "$Occt\b" -A x64 -DBUILD_LIBRARY_TYPE=Shared '-DBUILD_ADDITIONAL_TOOLKITS=TKDESTEP TKMesh' -DBUILD_DOC_Overview=OFF -DCMAKE_CONFIGURATION_TYPES=Release @off @without
    if ($LASTEXITCODE) { throw 'Configuring Open CASCADE failed.' }
    & $cmake --build "$Occt\b" --config Release --target TKDESTEP TKMesh TKXCAF --parallel $Cores -- '-v:minimal' '-nologo'
    if ($LASTEXITCODE) { throw 'Building Open CASCADE failed.' }
}

& $cmake -S $PSScriptRoot -B "$Occt\converter" -A x64 "-DOCCT_BUILT=$Occt\b" -DCMAKE_CONFIGURATION_TYPES=Release
if ($LASTEXITCODE) { throw 'Configuring the converter failed.' }
& $cmake --build "$Occt\converter" --config Release -- '-v:minimal' '-nologo'
if ($LASTEXITCODE) { throw 'Building the converter failed.' }

# What it loads and nothing else: its own exe, the libraries behind it, the C++ runtime, and the license they come under.
$to = "$root\build\Step"
New-Item -ItemType Directory -Force $to | Out-Null
$libraries = (Get-ChildItem "$Occt\b" -Recurse -Filter TKDESTEP.dll | Select-Object -First 1).DirectoryName
$runtime = (Get-ChildItem "$vs\VC\Redist\MSVC" -Recurse -Filter msvcp140.dll | Where-Object { $_.FullName -match '\\x64\\Microsoft\.VC\d+\.CRT\\' } | Select-Object -Last 1).DirectoryName
$dumpbin = (Get-ChildItem "$vs\VC\Tools\MSVC" -Recurse -Filter dumpbin.exe | Where-Object { $_.FullName -match 'Hostx64\\x64' } | Select-Object -Last 1).FullName
$wanted = [System.Collections.Generic.Queue[string]]::new()
$taken = @{}
$wanted.Enqueue("$Occt\converter\Release\StepConverter.exe")
while ($wanted.Count) {
    $file = $wanted.Dequeue()
    $name = Split-Path $file -Leaf
    if ($taken[$name]) { continue }
    $taken[$name] = $true
    Copy-Item $file $to -Force
    foreach ($line in & $dumpbin /nologo /dependents $file) {
        if ($line -notmatch '^\s+(\S+\.dll)\s*$') { continue }
        foreach ($folder in $libraries, $runtime) { if (Test-Path "$folder\$($Matches[1])") { $wanted.Enqueue("$folder\$($Matches[1])") } }
    }
}
Copy-Item "$Occt\src\LICENSE_LGPL_21.txt", "$Occt\src\OCCT_LGPL_EXCEPTION.txt" $to -Force
$files = Get-ChildItem $to
"${to}: $($files.Count) files, {0:0.0} MB" -f (($files | Measure-Object Length -Sum).Sum / 1MB)
