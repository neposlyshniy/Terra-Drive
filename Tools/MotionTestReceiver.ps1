param(
    [string]$Channel = 'TerraDrive_4DOF_TEST',
    [string]$ReportPath = '',
    [string]$StopFile = '',
    [int]$ParentProcessId = 0,
    [double]$DurationSeconds = 600,
    [string]$KnownVector = ''
)

# Independent Windows process. Read-only access to the 48-byte payload; writes ACKs only to __DIAG.
# This script never starts X-DOF, loads an SDK, or opens a non-test channel.
$ErrorActionPreference = 'Stop'
if (-not [Text.RegularExpressions.Regex]::IsMatch($Channel, '^TerraDrive_4DOF_TEST(?:_[A-Za-z0-9_-]*)?$') -or $Channel.Length -gt 96) {
    throw 'Only the TerraDrive_4DOF_TEST namespace is permitted.'
}
if ([IntPtr]::Size -ne 8 -or -not [BitConverter]::IsLittleEndian) { throw 'Windows x64 little-endian required.' }
if ($DurationSeconds -le 0 -or $DurationSeconds -gt 3600) { throw 'Invalid test receiver duration.' }
$frequency = [Diagnostics.Stopwatch]::Frequency
$began = [Diagnostics.Stopwatch]::GetTimestamp()
$dataMap = $null; $diagMap = $null; $data = $null; $diag = $null; $mutex = $null
$values = [double[]](0,0,0,0,0,0)
$expected = [double[]](0,0,0,0,0,0)
$minimum = [double[]]([double]::PositiveInfinity,[double]::PositiveInfinity,[double]::PositiveInfinity,[double]::PositiveInfinity,[double]::PositiveInfinity,[double]::PositiveInfinity)
$maximum = [double[]]([double]::NegativeInfinity,[double]::NegativeInfinity,[double]::NegativeInfinity,[double]::NegativeInfinity,[double]::NegativeInfinity,[double]::NegativeInfinity)
$known = $null
if ($KnownVector) {
    $parts = $KnownVector.Split(','); if($parts.Length -ne 6){throw 'Known vector requires six invariant doubles.'}
    $known = [double[]]::new(6)
    for($i=0;$i -lt 6;$i++){$known[$i]=[double]::Parse($parts[$i],[Globalization.CultureInfo]::InvariantCulture)}
}
$reads = 0L; $mismatches = 0L; $invalid = 0L; $inactive = 0L; $lastSequence = -1L
$knownSeen = $false; $senderStopped = $false; $status = 'Waiting'; $errorText = $null; $session = 0L
$formatChecked = $false; $lastState = 0; $staleEvents = 0; $firstRead = 0L; $lastExpected = [double[]](0,0,0,0,0,0)
$lastHeartbeat = 0L; $heartbeatObservedAt = 0L; $heartbeatAdvanced = $false
try {
    while ($null -eq $data) {
        if (([Diagnostics.Stopwatch]::GetTimestamp()-$began)/[double]$frequency -gt 15) {throw 'Timed out waiting for TEST sender.'}
        if ($StopFile -and [IO.File]::Exists($StopFile)) {$status='Cancelled';break}
        try {
            $dataMap=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($Channel,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
            $diagMap=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($Channel+'__DIAG',[IO.MemoryMappedFiles.MemoryMappedFileRights]::ReadWrite)
            $mutex=[Threading.Mutex]::OpenExisting($Channel+'__SYNC')
            $data=$dataMap.CreateViewAccessor(0,48,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
            $diag=$diagMap.CreateViewAccessor(0,256,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::ReadWrite)
        } catch {
            foreach($resource in @($data,$diag,$dataMap,$diagMap,$mutex)){if($resource){$resource.Dispose()}}
            $data=$null;$diag=$null;$dataMap=$null;$diagMap=$null;$mutex=$null
            [Threading.Thread]::Sleep(25)
        }
    }
    while($data) {
        $now=[Diagnostics.Stopwatch]::GetTimestamp()
        if(($now-$began)/[double]$frequency -gt $DurationSeconds){$status='DurationCompleted';break}
        if($StopFile -and [IO.File]::Exists($StopFile)){$status='Cancelled';break}
        if($ParentProcessId -gt 0){try{$parent=[Diagnostics.Process]::GetProcessById($ParentProcessId);$parent.Dispose()}catch{$status='ParentClosed';break}}
        $held=$false
        try {try{$held=$mutex.WaitOne(20)}catch [Threading.AbandonedMutexException]{$held=$true}
            if($held) {
                $magic=$diag.ReadInt32(0)
                if($magic -eq 0){continue}
                if($magic -ne 0x54444D32 -or $diag.ReadInt32(4) -ne 1 -or $diag.ReadInt32(8) -ne 48 -or $diag.ReadInt32(12) -ne 6 -or $diag.ReadInt32(240) -ne 64 -or $diag.ReadInt32(244) -ne 1 -or $data.Capacity -ne 48){throw 'Packet type/size/header mismatch.'}
                $formatChecked=$true;$session=$diag.ReadInt64(16)
                $sequence=$diag.ReadInt64(24);$publisherTicks=$diag.ReadInt64(32);$writerFrequency=$diag.ReadInt64(40)
                $active=$diag.ReadInt32(48) -eq 1;$writerState=$diag.ReadInt32(52)
                $sourceAgeAtPublication=$diag.ReadDouble(64);$sourceAge=$diag.ReadDouble(72)
                $now=[Diagnostics.Stopwatch]::GetTimestamp()
                if($publisherTicks -ne $lastHeartbeat){
                    if($lastHeartbeat -ne 0){$heartbeatAdvanced=$true}
                    $lastHeartbeat=$publisherTicks;$heartbeatObservedAt=$now
                }
                $finite=$true;$equal=$true;$allZero=$true
                for($i=0;$i -lt 6;$i++) {
                    $values[$i]=$data.ReadDouble([long]($i*8));$expected[$i]=$diag.ReadDouble([long](80+$i*8))
                    if([double]::IsNaN($values[$i])-or[double]::IsInfinity($values[$i])-or[double]::IsNaN($expected[$i])-or[double]::IsInfinity($expected[$i])){$finite=$false}
                    if([BitConverter]::DoubleToInt64Bits($values[$i])-ne[BitConverter]::DoubleToInt64Bits($expected[$i])){$equal=$false}
                    if($values[$i] -ne 0){$allZero=$false}
                }
                $state=2
                # Never compare absolute clocks across processes. Observe a changing writer heartbeat
                # with OUR monotonic clock; a frozen map on connection is never accepted as live.
                $fresh=$heartbeatAdvanced -and ($now-$heartbeatObservedAt)/[double]$frequency -le 1 -and
                    -not [double]::IsNaN($sourceAgeAtPublication) -and -not [double]::IsInfinity($sourceAgeAtPublication) -and
                    -not [double]::IsNaN($sourceAge) -and -not [double]::IsInfinity($sourceAge) -and
                    $sourceAge -gt 0 -and $sourceAgeAtPublication -ge 0 -and $sourceAgeAtPublication -le $sourceAge
                if(-not $finite){$state=5;if($sequence -ne $lastSequence){$invalid++};$errorText='Non-finite payload/expected tuple.'}
                elseif(-not $equal -or (-not $active -and -not $allZero)){$state=4;if($sequence -ne $lastSequence){$mismatches++};$errorText='Payload differs from intended tuple/order or inactive payload is nonzero.'}
                elseif($active -and -not $fresh){$state=3;if($lastState -ne 3){$staleEvents++}}
                elseif($active) {
                    $state=1
                    if($sequence -ne $lastSequence) {
                        $reads++;if($firstRead -eq 0){$firstRead=$now}
                        $matchesKnown=$null -ne $known
                        for($i=0;$i -lt 6;$i++) {
                            $minimum[$i]=[Math]::Min($minimum[$i],$values[$i]);$maximum[$i]=[Math]::Max($maximum[$i],$values[$i])
                            if($known -and [BitConverter]::DoubleToInt64Bits($values[$i])-ne[BitConverter]::DoubleToInt64Bits($known[$i])){$matchesKnown=$false}
                        }
                        if($matchesKnown){$knownSeen=$true}
                    }
                } elseif($sequence -ne $lastSequence){$inactive++}
                $lastSequence=$sequence;$lastState=$state;$lastExpected=[double[]]$expected.Clone()
                $diag.Write(128,[long]$sequence);$diag.Write(136,[long]$now);$diag.Write(144,[long]$reads)
                $diag.Write(152,[long]$mismatches);$diag.Write(160,[long]$invalid);$diag.Write(168,[int]$state);$diag.Write(172,[int]$PID)
                for($i=0;$i -lt 6;$i++){$diag.Write([long](176+$i*8),[double]$values[$i])}
                $diag.Write(224,[long]$firstRead)
                if($writerState -eq 0 -or $writerState -eq 5){$senderStopped=$true;$status='SenderStopped';break}
            }
        } finally {if($held){$mutex.ReleaseMutex()}}
        [Threading.Thread]::Sleep(5)
    }
} catch {$status='Error';$errorText=$_.Exception.Message}
finally {
    foreach($resource in @($data,$diag,$dataMap,$diagMap,$mutex)){if($resource){$resource.Dispose()}}
    $report=[ordered]@{channel=$Channel;pid=$PID;status=$status;error=$errorText;session=$session;formatChecked=$formatChecked;payloadBytes=48;doubleChannels=6;type='IEEE754 binary64 little-endian';order=@('Pitch','Roll','Yaw','Surge','Sway','Heave');validReads=$reads;mismatches=$mismatches;invalidValues=$invalid;staleEvents=$staleEvents;inactiveTransitions=$inactive;knownVectorSeen=$knownSeen;senderStopped=$senderStopped;lastReceived=$values;lastExpected=$lastExpected;minimum=$(if($reads -gt 0){$minimum}else{$null});maximum=$(if($reads -gt 0){$maximum}else{$null})}
    $json=$report|ConvertTo-Json -Depth 6
    if($ReportPath){[IO.File]::WriteAllText($ReportPath,$json,[Text.UTF8Encoding]::new($false))}else{$json}
}
