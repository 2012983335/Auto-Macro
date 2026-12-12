$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path $PSScriptRoot -Parent
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('BAAxisReview-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$sdk = Join-Path $env:LOCALAPPDATA 'BAAxis/dotnet/dotnet.exe'
if (-not (Test-Path $sdk)) { $sdk = (Get-Command dotnet).Source }
foreach ($name in @('Model.cs', 'GuideDisplayOptions.cs', 'Runner.cs', 'PixelRegion.cs', 'SelfTest.cs', 'RestartDetection.cs', 'SkillPlan.cs', 'UnifiedAxis.cs')) {
    Copy-Item -LiteralPath (Join-Path $sourceRoot $name) -Destination $scratch
}
# Intercept the final SendInput boundary in a temporary copy. No input reaches Windows.
$native = Get-Content -Raw -Encoding UTF8 (Join-Path $sourceRoot 'Native.cs')
$declaration = '[DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);'
if (-not $native.Contains($declaration)) { throw 'Native input boundary changed; update this acceptance harness.' }
$native = $native.Replace($declaration, 'private static uint SendInput(uint count, Input[] inputs, int size) => Acceptance.CaptureInput(count, inputs, size);')
# Hook handlers are fed synthetic events directly. Never subscribe to the desktop.
foreach ($hook in 'SetWindowsHookEx','UnhookWindowsHookEx','CallNextHookEx') {
    $pattern = '\[DllImport\("user32.dll"[^\]]*\)\] public static extern (nint|bool) ' + $hook + '(\([^;]*\));'
    if ($native -notmatch $pattern) { throw "Missing hook boundary for $hook" }
    $stub = if ($hook -eq 'UnhookWindowsHookEx') { 'true' } elseif ($hook -eq 'SetWindowsHookEx') { '1' } else { '0' }
    $native = $native -replace $pattern, ('public static $1 ' + $hook + '$2 => ' + $stub + ';')
}
$native | Set-Content (Join-Path $scratch 'Native.cs') -Encoding utf8
Copy-Item (Join-Path $PSScriptRoot 'Acceptance.cs.txt') (Join-Path $scratch 'Acceptance.cs')
Copy-Item (Join-Path $sourceRoot 'Assets/restart-menu.png') (Join-Path $scratch 'restart-menu.png')
@'
<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
  <UseWindowsForms>true</UseWindowsForms><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
 </PropertyGroup>
 <ItemGroup><EmbeddedResource Include="restart-menu.png" LogicalName="BAAxis.Assets.restart-menu.png" /></ItemGroup>
</Project>
'@ | Set-Content (Join-Path $scratch 'Review.csproj') -Encoding utf8
Push-Location $scratch
try {
    & $sdk build -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Acceptance build failed.' }
    & $sdk (Join-Path $scratch 'bin/Release/net10.0-windows/Review.dll')
    $result = $LASTEXITCODE
    Copy-Item (Join-Path $scratch 'results.txt') (Join-Path $PSScriptRoot 'latest-results.txt')
    Write-Output "Acceptance exit code $result. Temporary project $scratch"
} finally { Pop-Location }
exit $result


