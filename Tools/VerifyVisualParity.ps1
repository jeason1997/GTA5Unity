[CmdletBinding()]
param(
    [string]$UnityEditor = 'C:/Program Files/Unity 6000.3.18f1/Editor/Unity.exe',
    [string]$ProjectPath = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$logs = (New-Item -ItemType Directory -Path (Join-Path $project 'Logs') -Force).FullName
foreach ($backend in @('Legacy', 'Native')) {
    $log = Join-Path $logs "visual-parity-$backend.log"
    $method = "StageOneEditorCheck.Start${backend}Parity"
    $arguments = "-batchmode -force-d3d11 -job-worker-count 4 -projectPath `"$project`" -executeMethod $method -logFile `"$log`""
    $process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (-not $process.WaitForExit(390000)) {
            $process.Kill()
            throw "$backend visual capture timed out. See $log"
        }
        if ($process.ExitCode -ne 0 -or -not (Select-String -LiteralPath $log -SimpleMatch "VISUAL_PARITY_COMPLETE $backend" -Quiet)) {
            throw "$backend visual capture failed. See $log"
        }
    } finally {
        $process.Dispose()
    }
}
python (Join-Path $PSScriptRoot 'CompareVisualParity.py') (Join-Path $project 'Builds/Verification/VisualParity')
exit $LASTEXITCODE
