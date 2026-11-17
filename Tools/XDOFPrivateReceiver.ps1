param([Parameter(Mandatory=$true)][string]$Channel,[Parameter(Mandatory=$true)][string]$ReportPath,[int]$Samples=140)
$ErrorActionPreference='Stop'
if($Channel -notmatch '^TerraDrive_XDOF_AUDIT_[a-fA-F0-9]{32}$'){throw 'Private GUID channel required'}
$map=$null;$view=$null;$rows=New-Object System.Collections.Generic.List[object]
try {
  $deadline=[DateTime]::UtcNow.AddSeconds(8)
  while($null -eq $map -and [DateTime]::UtcNow -lt $deadline){
    try {$map=[System.IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($Channel,[System.IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)}
    catch [System.IO.FileNotFoundException]{Start-Sleep -Milliseconds 30}
  }
  if($null -eq $map){throw 'Private writer did not open its map'}
  $view=$map.CreateViewAccessor(0,48,[System.IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
  for($n=0;$n -lt $Samples;$n++){
    $v=@();for($i=0;$i -lt 6;$i++){$v+= $view.ReadDouble(8*$i)}
    $rows.Add($v);Start-Sleep -Milliseconds 20
  }
  [ordered]@{status='PASS';channel=$Channel;bytes=48;readerPid=$PID;rows=$rows.ToArray()} | ConvertTo-Json -Depth 8 -Compress | Set-Content -LiteralPath $ReportPath -Encoding UTF8
} catch {
  @{status='FAIL';error=$_.Exception.Message;channel=$Channel} | ConvertTo-Json -Compress | Set-Content -LiteralPath $ReportPath -Encoding UTF8
  exit 1
} finally {if($null -ne $view){$view.Dispose()};if($null -ne $map){$map.Dispose()}}
