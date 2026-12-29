# Makes the package the Microsoft Store takes: build\store\3DFastCraft-x.y.z.msix.
#
#   tools\dev\store.ps1
#
# The same app as build.bat makes, laid out as a folder rather than packed into one exe: Windows unpacks
# and updates a package by itself, and the exe would unpack its libraries a second time. Not signed -
# the Store signs what it gives out. Needs the Windows SDK's makeappx and makepri.
#
# To try it here, with Windows' developer mode on, it is installed from the folder as it stands:
#
#   Add-AppxPackage -Register build\store\app\AppxManifest.xml
#   Get-AppxPackage *3DFastCraft | Remove-AppxPackage          takes it away again
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location $root

$out = Join-Path $root "build\store"
$app = Join-Path $out "app"

function Step($what) { Write-Output "-- $what" }
function Check($what, $said) { if ($LASTEXITCODE -ne 0) { $said | Select-Object -Last 25; Write-Output "FAILED: $what"; exit 1 } }

$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Directory -ErrorAction SilentlyContinue |
    Where-Object { (Test-Path "$($_.FullName)\x64\makeappx.exe") -and (Test-Path "$($_.FullName)\x64\makepri.exe") } |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
if (-not $kit) { Write-Output "makeappx.exe and makepri.exe were not found: install the Windows SDK."; exit 1 }
$tools = "$($kit.FullName)\x64"

$running = Get-Process 3DFastCraft -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app\*" }
if ($running) { Write-Output "3DFastCraft is running from the package's folder - close it first."; exit 1 }

$version = ([xml](Get-Content src\FastCraft3D\FastCraft3D.csproj -Raw)).SelectSingleNode("//Version").InnerText
if ($version -notmatch '^[1-9]\d*\.\d+\.\d+$') { Write-Output "The Store takes no version like $version - three numbers, and nothing after them."; exit 1 }
$who = & ([scriptblock]::Create((Get-Content tools\store\identity.psd1 -Raw)))

Step "publish $version"
if (Test-Path $app) { Remove-Item $app -Recurse -Force -Confirm:$false }
New-Item -ItemType Directory -Force "$app\Images" | Out-Null
$said = dotnet publish src\FastCraft3D -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -o $app --nologo
Check "publish" $said
Get-ChildItem $app -Recurse -Filter *.pdb | Remove-Item -Force -Confirm:$false
if (-not (Test-Path "$root\build\Step\StepConverter.exe")) { Write-Output "build\Step is not there: run tools\step\build.ps1 first, or the package would open no STEP files."; exit 1 }
Copy-Item "$root\build\Step" "$app\Step" -Recurse

Step "pictures"
powershell -NoProfile -STA -File "$PSScriptRoot\make-icon.ps1" -Store "$app\Images"; Check "pictures" ""

Step "manifest"
$manifest = [IO.File]::ReadAllText("$root\tools\store\AppxManifest.xml")
foreach ($key in "Name", "Publisher", "PublisherDisplayName") { $manifest = $manifest.Replace("{$key}", [Security.SecurityElement]::Escape($who[$key])) }
$manifest = $manifest.Replace("{Version}", $version)
[IO.File]::WriteAllText("$app\AppxManifest.xml", $manifest, (New-Object Text.UTF8Encoding $false))

# The index by which Windows finds the picture for a size. Only over the pictures: over the whole folder it
# would take in every file of the app.
$index = Join-Path $out "index"
if (Test-Path $index) { Remove-Item $index -Recurse -Force -Confirm:$false }
New-Item -ItemType Directory -Force $index | Out-Null
Copy-Item "$app\Images" $index -Recurse
$said = & "$tools\makepri.exe" createconfig /cf "$out\priconfig.xml" /dq lang-en-US /pv 10.0.0 /o; Check "makepri createconfig" $said
# As it comes, it puts the larger pictures into index files of their own, for packages that are fetched
# apart; in one package nothing reads those, and a scaled screen got the small picture stretched.
$config = [xml](Get-Content "$out\priconfig.xml" -Raw)
$apart = $config.SelectSingleNode("/resources/packaging")
if ($apart) { $apart.ParentNode.RemoveChild($apart) | Out-Null; $config.Save("$out\priconfig.xml") }
$said = & "$tools\makepri.exe" new /cf "$out\priconfig.xml" /pr $index /mn "$app\AppxManifest.xml" /of "$app\resources.pri" /o; Check "makepri new" $said
Remove-Item $index -Recurse -Force -Confirm:$false
Remove-Item "$out\priconfig.xml" -Force -Confirm:$false

Step "pack"
$package = Join-Path $out "3DFastCraft-$version.msix"
$said = & "$tools\makeappx.exe" pack /d $app /p $package /h SHA256 /o; Check "makeappx" $said

$file = Get-Item $package
Write-Output ("{0}  {1} MB" -f $file.FullName, [math]::Round($file.Length / 1MB))
if ($who.Publisher -eq "CN=Placeholder") { Write-Output "Its identity is a placeholder: the Store will not take it. See tools\store\identity.psd1." }
