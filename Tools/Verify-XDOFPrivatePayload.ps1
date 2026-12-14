param([string]$ReportDirectory='Logs/HardwareFinal-20261214')
$ErrorActionPreference='Stop'
Add-Type -Path @('Assets/Plugins/4DOF/Runtime/MotionTelemetryData.cs','Assets/Plugins/4DOF/Runtime/MotionTelemetrySender.cs')
$channel='TerraDrive_XDOF_AUDIT_'+[Guid]::NewGuid().ToString('N')
$report=[IO.Path]::GetFullPath((Join-Path $ReportDirectory 'legacy-independent-receiver.json'))
$writer=[_4DOF.MotionTelemetrySender]::CreateDiagnosticSender($channel)
$reader=$null; $map=$null; $view=$null
$checks=[Collections.Generic.List[object]]::new()
function Check([string]$name,[bool]$pass) { $checks.Add(@{name=$name;pass=$pass}); if(!$pass){throw $name} }
try {
    $writer.RequireFreshSamples=$true
    $now=[Diagnostics.Stopwatch]::GetTimestamp()/[double][Diagnostics.Stopwatch]::Frequency
    $writer.Publish(1.25,-2.5,3.75,4.125,-5.5,6.875,$now,20)
    $clock=[Diagnostics.Stopwatch]::StartNew(); $writer.Start()
    $receiverScript=[IO.Path]::GetFullPath('Tools/XDOFPrivateReceiver.ps1')
    # Match the existing Unity receiver harness: execute its local source inline.
    # No execution-policy or OS setting is changed.
    $invoke="& {`n"+[IO.File]::ReadAllText($receiverScript)+"`n} -Channel '"+$channel+"' -ReportPath '"+$report.Replace("'","''")+"'"
    $encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($invoke))
    $reader=Start-Process -FilePath 'powershell.exe' -WindowStyle Hidden -ArgumentList @('-NoProfile','-NonInteractive','-EncodedCommand',$encoded) -RedirectStandardError ($report+'.stderr.txt') -RedirectStandardOutput ($report+'.stdout.txt') -PassThru
    Check 'independent receiver exits within deadline' ($reader.WaitForExit(15000))
    Check 'independent receiver succeeds' ($reader.ExitCode -eq 0)
    $received=Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
    Check 'payload is six binary64 values / 48 bytes' ($received.bytes -eq 48)
    $expected=@(1.25,-2.5,3.75,4.125,-5.5,6.875)
    $exact=$true
    foreach($row in $received.rows){ if($row.Count -ne 6){$exact=$false};for($i=0;$i -lt 6;$i++){if($row[$i] -ne $expected[$i]){$exact=$false}} }
    Check 'all six nonzero channels read in order by separate process' ($exact -and $received.rows.Count -ge 100)
    $hz=$writer.PacketsWritten/$clock.Elapsed.TotalSeconds
    Check 'writer cadence within 40–55 Hz (nominal 50)' ($hz -ge 40 -and $hz -le 55)
    $map=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($channel)
    $view=$map.CreateViewAccessor(0,48,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
    $writer.Stop()
    $zero=$true;for($i=0;$i -lt 6;$i++){if($view.ReadDouble(8*$i) -ne 0){$zero=$false}}
    Check 'stop leaves zero tuple in reader-held map' $zero
    $now=[Diagnostics.Stopwatch]::GetTimestamp()/[double][Diagnostics.Stopwatch]::Frequency
    $writer.Publish(1,2,3,4,5,6,$now,.08);$writer.Start();Start-Sleep -Milliseconds 250
    Check 'stale source stops worker without Unity callbacks' (!$writer.IsSending -and $writer.LastError -match 'expired')
    $now=[Diagnostics.Stopwatch]::GetTimestamp()/[double][Diagnostics.Stopwatch]::Frequency
    $writer.Publish([float]::NaN,2,3,4,5,6,$now,1);$writer.Start();Start-Sleep -Milliseconds 80
    Check 'nonfinite tuple stops worker' (!$writer.IsSending -and $writer.LastError -match 'Non-finite')
    $checks | Out-Null
    @{status='PASS';checks=$checks.ToArray();channel=$channel;measuredHz=$hz;rows=$received.rows.Count;physicalOutputActivated=$false;limitation='Same source compiled in independent .NET harness; live Unity adapter is checked separately.'} |
        ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $ReportDirectory 'legacy-payload-tests.json') -Encoding utf8
    Write-Output "PASS: $($checks.Count) checks; $($received.rows.Count) exact tuples; $([Math]::Round($hz,2)) Hz; private map only."
} finally {
    $writer.Dispose();if($view){$view.Dispose()};if($map){$map.Dispose()}
    if($reader){if(!$reader.HasExited){$reader.Kill();$reader.WaitForExit()};$reader.Dispose()}
}
