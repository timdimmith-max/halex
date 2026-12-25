# SECURITY P-1/P-2/P-5/P-7: fail the build if source references process-memory/injection APIs, credential stores,
# or any P/Invoke outside the reviewed allowlist. Run from repo root.
$ErrorActionPreference = 'Stop'
$allowedPInvoke = @('DwmSetWindowAttribute','OpenProcess','CloseHandle','QueryFullProcessImageNameW','MoveFileExW','EmptyWorkingSet','WinVerifyTrust')
$forbidden = 'ReadProcessMemory','WriteProcessMemory','VirtualAllocEx','VirtualProtectEx','NtReadVirtualMemory','NtWriteVirtualMemory',
  'CreateRemoteThread','QueueUserAPC','SetWindowsHookEx','SetThreadContext','DebugActiveProcess','WaitForDebugEvent','MiniDumpWriteDump',
  'DuplicateHandle','NtDuplicateObject','ROBLOSECURITY','RobloxCookies','Login Data','ServerCertificateCustomValidationCallback','ServerCertificateValidationCallback'
$files = Get-ChildItem src -Recurse -Include *.cs | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
$bad = @()
foreach ($f in $files) {
  $t = Get-Content $f.FullName -Raw
  foreach ($w in $forbidden) { if ($t -match [regex]::Escape($w)) { $bad += "$($f.Name): forbidden reference '$w'" } }
  foreach ($m in [regex]::Matches($t, 'DllImport[^\]]*\]\s*(?:private|public|internal)?\s*static\s+extern\s+\S+\s+(\w+)')) {
    if ($allowedPInvoke -notcontains $m.Groups[1].Value) { $bad += "$($f.Name): unreviewed P/Invoke '$($m.Groups[1].Value)'" }
  }
}
# OpenProcess may only ever request PROCESS_QUERY_LIMITED_INFORMATION (0x1000)
$pp = Get-Content src/Halex.Core/ProcessProbe.cs -Raw
if ($pp -notmatch 'QueryLimited\s*=\s*0x1000') { $bad += 'ProcessProbe: OpenProcess access mask changed' }
if ($bad) { $bad | ForEach-Object { Write-Error $_ -ErrorAction Continue }; exit 1 }
Write-Host "banned-API check passed ($($files.Count) files)"
