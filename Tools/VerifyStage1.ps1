[CmdletBinding()]
param(
    [string]$UnityEditor = 'C:/Program Files/Unity 6000.3.18f1/Editor/Unity.exe',
    [string]$ProjectPath = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$logDir = (New-Item -ItemType Directory -Path (Join-Path $project 'Logs') -Force).FullName
$log = Join-Path $logDir 'stage1-editor-play.log'
$arguments = "-batchmode -force-d3d11 -job-worker-count 4 -projectPath `"$project`" -executeMethod StageOneEditorCheck.Start -logFile `"$log`""
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
try {
    if (-not $process.WaitForExit(330000)) {
        $process.Kill()
        throw "Editor verification timed out. See $log"
    }
    if ($process.ExitCode -ne 0 -or -not (Select-String -LiteralPath $log -SimpleMatch 'MENU_SELECTION_MARKERS' -Quiet)) {
        throw "Editor verification failed. See $log"
    }
    foreach ($view in @('Downtown', 'SecondView', 'Ymaps', 'Model', 'Selection')) {
        Write-Output (Join-Path $project "Builds/Verification/CodeWalker-Unity-$view.png")
    }
} finally {
    $process.Dispose()
}
