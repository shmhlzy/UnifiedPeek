param([Parameter(Mandatory=$true)][string]$AssemblyPath)
$ErrorActionPreference = 'Stop'
# Only parse in-memory task definitions. Never register or run a task.
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$taskType = $assembly.GetType('TrackpadForceClick.ElevatedLoginTask', $true)
$kindType = $assembly.GetType('TrackpadForceClick.ElevatedTaskKind', $true)
$build = $taskType.GetMethod('BuildTaskXml', [Reflection.BindingFlags]'Static,NonPublic')
$read = $taskType.GetMethod('TaskPackage', [Reflection.BindingFlags]'Static,NonPublic')
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$service = New-Object -ComObject 'Schedule.Service'
$service.Connect()
$package = Join-Path $PSScriptRoot 'Folder with spaces & data\UnifiedPeek.exe'
foreach ($kind in [Enum]::GetValues($kindType)) {
    $task = $service.NewTask(0)
    $xml = $build.Invoke($null, @($sid.PSObject.BaseObject,$assembly.Location.PSObject.BaseObject,$kind.PSObject.BaseObject,$package.PSObject.BaseObject))
    $task.XmlText = $xml
    $decoded = $read.Invoke($null, @($task.XmlText.PSObject.BaseObject))
    if ($decoded -cne $package) { throw "Package path lost: $kind" }
    if ($task.Actions.Item(1).Path -cne $assembly.Location) { throw "Unexpected action: $kind" }
    Write-Output "Task Scheduler accepted $kind XML and preserved the package path."
}
