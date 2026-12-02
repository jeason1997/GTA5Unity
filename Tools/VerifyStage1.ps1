[CmdletBinding()]
param(
    [string]$UnityEditor = 'C:/Program Files/Unity 6000.3.18f1/Editor/Unity.exe',
    [string]$ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [switch]$Native
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$logDir = (New-Item -ItemType Directory -Path (Join-Path $project 'Logs') -Force).FullName
$method = if ($Native) { 'StageOneEditorCheck.StartNative' } else { 'StageOneEditorCheck.Start' }
$marker = if ($Native) { 'UNITY_NATIVE_ARCHIVE_RESTORED' } else { 'MENU_SELECTION_MARKERS' }
$log = Join-Path $logDir $(if ($Native) { 'unity-native-verification.log' } else { 'stage1-editor-play.log' })
$arguments = "-batchmode -force-d3d11 -job-worker-count 4 -projectPath `"$project`" -executeMethod $method -logFile `"$log`""
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
try {
    if (-not $process.WaitForExit($(if ($Native) { 420000 } else { 330000 }))) {
        $process.Kill()
        throw "Editor verification timed out. See $log"
    }
    if ($process.ExitCode -ne 0 -or -not (Select-String -LiteralPath $log -SimpleMatch $marker -Quiet)) {
        throw "Editor verification failed. See $log"
    }
    $views = if ($Native) {
        @('Native-Downtown', 'Native-SecondView', 'Native-Water-On', 'Native-Water-Off', 'Native-Ymaps',
          'Native-Model', 'Native-Countryside', 'Native-Countryside-Dusk', 'Native-Overlay-On',
          'Native-Shadow-On', 'Native-Night-On', 'Native-Fallback')
    } else { @('Downtown', 'SecondView', 'Ymaps', 'Model', 'Selection') }
    foreach ($view in $views) {
        Write-Output (Join-Path $project "Builds/Verification/CodeWalker-Unity-$view.png")
    }
} finally {
    $process.Dispose()
}
