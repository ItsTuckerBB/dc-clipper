# Builds DCClipper.exe. Needs only:
#   - .NET Framework 4.8 (built into Windows 10/11)
#   - the Roslyn C# compiler, which comes with Visual Studio or the free "Build Tools for Visual Studio"
#     (https://visualstudio.microsoft.com/downloads/#build-tools-for-visual-studio-2022)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

function Find-Csc {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $hit = & $vswhere -latest -products * -find "MSBuild\**\Bin\Roslyn\csc.exe" | Select-Object -First 1
        if ($hit -and (Test-Path $hit)) { return $hit }
    }
    foreach ($base in ${env:ProgramFiles}, ${env:ProgramFiles(x86)}) {
        if (-not $base) { continue }
        $found = Get-ChildItem (Join-Path $base "Microsoft Visual Studio") -Recurse -Filter csc.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\Roslyn\\' } | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw "Couldn't find the Roslyn C# compiler. Install Visual Studio or 'Build Tools for Visual Studio' (C# workload), then run this again."
}
$csc = Find-Csc

$src = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }
$obj = Join-Path $root "obj"
New-Item -ItemType Directory -Force $obj | Out-Null
$common = @('/nologo', '/langversion:9', '/optimize+', '/deterministic', '/debug-', '/target:winexe', '/platform:anycpu',
            "/pathmap:$root=.",
            '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
            '/r:Microsoft.VisualBasic.dll')

# pass 1: build without an icon so we can render the icon with the app's own drawing code
& $csc @common "/out:$obj\stage1.exe" $src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
& "$obj\stage1.exe" --write-icon "$obj\app.ico" | Out-Null
Start-Sleep -Milliseconds 300
Remove-Item "$obj\stage1.exe" -ErrorAction SilentlyContinue

# pass 2: final exe with icon
# If DC Clipper is running, Windows won't let us overwrite it, but it does let us move it aside.
Get-ChildItem "$obj\DCClipper.previous-*.exe" -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item $_.FullName -ErrorAction SilentlyContinue }
$exe = "$root\DCClipper.exe"
if (Test-Path $exe) {
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch {
        Move-Item $exe "$obj\DCClipper.previous-$(Get-Date -Format yyyyMMddHHmmss).exe" -Force
        Write-Host "DC Clipper is running, so the old copy was moved to obj\. Restart DC Clipper to use the new build."
    }
}
& $csc @common "/win32icon:$obj\app.ico" "/out:$exe" $src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $exe"
