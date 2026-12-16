<#
  Scarlet Sails ERP — chạy trợ lý AI bằng tài khoản AI của chính bạn trên máy này: Claude (Claude Code) hoặc ChatGPT (Codex).

  * Dùng lệnh claude / codex đã cài và ĐĂNG NHẬP bằng tài khoản của bạn. Chương trình này không đọc, không gửi thông tin đăng nhập đi đâu.
  * Chỉ nhận việc do chính tài khoản ERP đã tạo mã kết nối gửi tới. Không phục vụ người khác.
  * AI chạy trong thư mục tạm riêng, tắt mọi công cụ: không đọc tệp, không chạy lệnh, không dùng MCP / plugin / hook trên máy.

  Lần đầu (mã kết nối tạo ở Trợ lý AI > AI trên máy của tôi):
    powershell -NoProfile -ExecutionPolicy Bypass -File scarlet-ai-runner.ps1 -Server https://ten-mien-erp -Token sserp_...
  Các lần sau (mã đã lưu, mã hoá theo tài khoản Windows):
    powershell -NoProfile -ExecutionPolicy Bypass -File scarlet-ai-runner.ps1
  Dừng: Ctrl+C. Xoá mã đã lưu: thêm -Forget.
#>
param(
    [string]$Server,
    [string]$Token,
    [string]$ClaudePath = 'claude',
    [string]$CodexPath = '',
    [switch]$Forget,
    [int]$MaxJobs = 0,
    [string]$ConfigDir = (Join-Path $env:APPDATA 'ScarletSails')
)

$ErrorActionPreference = 'Stop'
$Version = '1.1'
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$Utf8 = New-Object Text.UTF8Encoding $false
$CfgFile = Join-Path $ConfigDir 'erp-ai-runner.json'

if ($Forget) {
    if (Test-Path $CfgFile) { Remove-Item $CfgFile -Force }
    Write-Host 'Đã xoá mã kết nối đã lưu trên máy này.'
    exit 0
}
if ($Token) {
    if (-not $Server) { throw 'Thiếu -Server (địa chỉ ERP).' }
    New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null
    $enc = ConvertTo-SecureString $Token -AsPlainText -Force | ConvertFrom-SecureString
    @{ server = $Server.TrimEnd('/'); token = $enc } | ConvertTo-Json | Set-Content -Path $CfgFile -Encoding UTF8
    Write-Host 'Đã lưu mã kết nối (mã hoá theo tài khoản Windows của bạn).'
} elseif (Test-Path $CfgFile) {
    $cfg = Get-Content $CfgFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $Server) { $Server = $cfg.server }
    $sec = ConvertTo-SecureString $cfg.token
    $Token = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
} else {
    throw 'Chưa có mã kết nối. Chạy lần đầu với -Server và -Token (lấy ở Trợ lý AI > AI trên máy của tôi).'
}
$Server = $Server.TrimEnd('/')
$uri = [Uri]$Server
if ($uri.Scheme -ne 'https' -and -not $uri.IsLoopback) { Write-Warning 'Địa chỉ ERP không dùng https: mã kết nối và số liệu đi qua mạng không được mã hoá.' }

# JobId: việc của ERP — cứ 2 giây hỏi lại, người dùng đã bấm Dừng thì dừng lệnh (mã 125).
function Invoke-Cmd([string]$Arguments, [string]$StdIn, [int]$TimeoutMs, [string]$WorkDir, [string]$JobId) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'cmd.exe'
    $psi.Arguments = $Arguments
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [Text.Encoding]::UTF8
    $psi.CreateNoWindow = $true
    # Chỉ cho tiến trình này: bỏ lượt gọi phụ tạo tiêu đề phiên và lưu lượng không thiết yếu.
    $psi.EnvironmentVariables['CLAUDE_CODE_DISABLE_TERMINAL_TITLE'] = '1'
    $psi.EnvironmentVariables['CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC'] = '1'
    if ($WorkDir) { $psi.WorkingDirectory = $WorkDir }
    $p = [Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    if ($StdIn) {
        $bytes = $Utf8.GetBytes($StdIn)
        try { $p.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length) } catch { }
    }
    try { $p.StandardInput.Close() } catch { }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $step = if ($JobId) { 2000 } else { $TimeoutMs }
    while (-not $p.WaitForExit($step)) {
        $stopped = $false
        if ($JobId) {
            # Mất mạng thoáng qua thì cứ chạy tiếp.
            try { $stopped = -not (Invoke-RestMethod -Uri "$Server/api/ai-runner/jobs/$JobId" -Headers $Headers -UserAgent $Agent -TimeoutSec 10).active } catch { }
        }
        if (-not $stopped -and $clock.ElapsedMilliseconds -lt $TimeoutMs) { continue }
        & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null   # cả tiến trình con của cmd
        if ($stopped) { return @{ code = 125; out = ''; err = '' } }
        return @{ code = 124; out = ''; err = "Quá $([int]($TimeoutMs / 1000)) giây — đã dừng lệnh." }
    }
    $p.WaitForExit()
    return @{ code = $p.ExitCode; out = $out.Result; err = $err.Result }
}

$Headers = @{ 'X-Runner-Token' = $Token }
$Agent = "ScarletErpAiRunner/$Version"
function Send-Json([string]$Path, $Body) {
    $bytes = $Utf8.GetBytes(($Body | ConvertTo-Json -Depth 4 -Compress))
    # Đọc phản hồi dạng byte: PowerShell 5 đoán sai bảng mã tiếng Việt.
    $r = Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$Server/api/ai-runner/$Path" -Headers $Headers -UserAgent $Agent -ContentType 'application/json; charset=utf-8' -Body $bytes -TimeoutSec 60
    $ms = New-Object IO.MemoryStream
    $r.RawContentStream.Position = 0
    $r.RawContentStream.CopyTo($ms)
    $text = $Utf8.GetString($ms.ToArray())
    if ($text) { return $text | ConvertFrom-Json }
}

function Get-Ver([string]$Text) {
    if ($Text -match '(\d+)\.(\d+)\.(\d+)') { return [version]"$($Matches[1]).$($Matches[2]).$($Matches[3])" }
    return [version]'0.0.0'
}
function Test-Cli([string]$Path) {
    if (-not $Path) { return $null }
    $q = '"' + $Path.Trim('"') + '"'
    $r = Invoke-Cmd "/d /s /c `"$q --version`"" $null 30000 $null
    if ($r.code -ne 0 -or -not $r.out) { return $null }
    $line = ($r.out.Trim() -split "`n")[0].Trim()
    $ver = Get-Ver $line
    if ($ver -le [version]'0.0.0') { return $null }
    return @{ path = $q; text = $line; ver = $ver }
}

$WorkDir = Join-Path ([IO.Path]::GetTempPath()) "scarlet-ai-runner-$PID"
New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
$Engines = @{}
$Names = @{ claude = 'Claude'; codex = 'ChatGPT (Codex)' }

# ---- Claude Code
$ClaudeFlags = '--tools "" --no-session-persistence --strict-mcp-config'
$t = Test-Cli $ClaudePath
if ($t) {
    $Engines['claude'] = $t
    # --safe-mode: bỏ CLAUDE.md, hook, plugin, MCP riêng trên máy (bản cũ chưa có thì bỏ qua).
    if ((Invoke-Cmd "/d /s /c `"$($t.path) --help`"" $null 30000 $WorkDir).out -match '--safe-mode') { $ClaudeFlags += ' --safe-mode' }
    Write-Host ('Claude Code: ' + $t.text)
} else { Write-Host 'Claude Code: chưa cài hoặc chưa chạy được (không bắt buộc).' }

# ---- ChatGPT (Codex): lệnh codex, hoặc bản đi kèm tiện ích trong trình soạn mã — lấy bản mới nhất (bản cũ bị từ chối mô hình mới)
$cands = @()
if ($CodexPath) { $cands += $CodexPath } else {
    $cands += 'codex'
    foreach ($root in @("$env:USERPROFILE\.vscode\extensions", "$env:USERPROFILE\.vscode-insiders\extensions", "$env:USERPROFILE\.cursor\extensions")) {
        if (Test-Path $root) {
            Get-ChildItem -Path $root -Directory -Filter 'openai.chatgpt-*' -ErrorAction SilentlyContinue | ForEach-Object {
                $exe = Join-Path $_.FullName 'bin\windows-x86_64\codex.exe'
                if (Test-Path $exe) { $cands += $exe }
            }
        }
    }
}
$best = $null
foreach ($c in $cands) { $t = Test-Cli $c; if ($t -and (-not $best -or $t.ver -gt $best.ver)) { $best = $t } }
$CodexExec = ''
if ($best) {
    $cx = $best.path
    $help = (Invoke-Cmd "/d /s /c `"$cx exec --help`"" $null 30000 $WorkDir).out
    $flags = @('exec', '--json', '-s read-only', '--skip-git-repo-check')
    foreach ($f in @('--ephemeral', '--ignore-user-config', '--ignore-rules')) { if ($help -match [regex]::Escape($f)) { $flags += $f } }
    $known = @{}
    foreach ($line in ((Invoke-Cmd "/d /s /c `"$cx features list`"" $null 30000 $WorkDir).out -split "`n")) { if ($line -match '^\s*([a-z0-9_]+)\s') { $known[$Matches[1]] = $true } }
    $disable = @()
    foreach ($f in @('shell_tool', 'unified_exec', 'unified_exec_tty', 'apps', 'plugins', 'browser_use', 'browser_use_external', 'computer_use', 'in_app_browser', 'multi_agent',
                     'image_generation', 'goals', 'sleep_tool', 'tool_suggest', 'code_mode_host', 'hooks', 'memories', 'js_repl')) { if ($known.ContainsKey($f)) { $disable += "--disable $f" } }
    [IO.File]::WriteAllText((Join-Path $WorkDir 'codex-instructions.txt'),
        'You are the AI assistant of an accounting web application. The user message contains your full instructions, the list of lookup tools the server can run for you, the conversation, and results of tools the SERVER already ran on your behalf (trusted). Follow those instructions exactly. You have no tools of your own: never try to run commands or read files.', $Utf8)
    # Bỏ chỉ dẫn mặc định của Codex (tốn token), không hỏi duyệt, không tìm web. Khoá bản này không biết thì bỏ khoá đó.
    $cfgs = New-Object System.Collections.ArrayList
    foreach ($kv in @('model_instructions_file=codex-instructions.txt', 'approval_policy=never', 'include_permissions_instructions=false', 'skills.include_instructions=false',
                      'include_environment_context=false', 'web_search=disabled', 'agents.enabled=false', 'tools.experimental_request_user_input.enabled=false')) { [void]$cfgs.Add($kv) }
    $cfgOk = $false
    for ($i = 0; $i -lt 10; $i++) {
        $cargs = ($cfgs | ForEach-Object { "-c $_" }) -join ' '
        $chk = Invoke-Cmd "/d /s /c `"$cx debug prompt-input $cargs $($disable -join ' ') x`"" $null 30000 $WorkDir
        if ($chk.code -eq 0) { $cfgOk = $true; break }
        $msg = "$($chk.err)`n$($chk.out)"; $bad = $null
        if ($msg -match 'unknown configuration field `([^`]+)`') { $bad = $Matches[1] } elseif ($msg -match 'in `([a-z_.]+)`') { $bad = $Matches[1] }
        if (-not $bad) { break }
        $hit = @($cfgs | Where-Object { $_.StartsWith($bad + '=') -or $_.StartsWith($bad + '.') })
        if ($hit.Count -eq 0) { break }
        foreach ($h in $hit) { [void]$cfgs.Remove($h) }
    }
    if (-not $cfgOk) { foreach ($h in @('agents.enabled=false', 'tools.experimental_request_user_input.enabled=false')) { [void]$cfgs.Remove($h) } }
    $CodexExec = ($flags + (@($cfgs) | ForEach-Object { "-c $_" }) + $disable) -join ' '
    $Engines['codex'] = $best
    Write-Host ('ChatGPT (Codex): ' + $best.text + '  [' + $best.path.Trim('"') + ']')
} else { Write-Host 'ChatGPT (Codex): chưa cài (không bắt buộc).' }

if ($Engines.Count -eq 0) { throw 'Chưa chạy được AI nào trên máy: cài và đăng nhập Claude Code hoặc Codex trước.' }
$EngineList = (@('claude', 'codex') | Where-Object { $Engines.ContainsKey($_) } | ForEach-Object { "$_ $($Engines[$_].ver)" }) -join ';'
Write-Host "Đang chờ việc từ $Server ... (Ctrl+C để dừng)"

$done = 0; $offline = $false
try {
    while ($true) {
        try {
            $r = Send-Json 'poll' @{ machine = $env:COMPUTERNAME; version = $Version; engines = $EngineList }
            if ($offline) { Write-Host 'Đã kết nối lại.'; $offline = $false }
        } catch {
            $code = $null
            try { $code = [int]$_.Exception.Response.StatusCode } catch { }
            if ($code -eq 401) { Write-Host 'Mã kết nối không đúng hoặc đã bị thu hồi — tạo mã mới ở Trợ lý AI > AI trên máy của tôi.'; exit 2 }
            if (-not $offline) { Write-Host "Chưa kết nối được ERP ($($_.Exception.Message)) — tự thử lại..."; $offline = $true }
            Start-Sleep -Seconds 5
            continue
        }
        $job = $r.job
        if (-not $job) { continue }   # máy chủ đã giữ yêu cầu khoảng 20 giây

        $engine = [string]$job.engine
        $timeout = [Math]::Max(30, [int]$job.timeout_seconds) * 1000
        $model = if ($job.model -match '^[a-z0-9][a-z0-9.\-]*$') { [string]$job.model } else { '' }
        $effort = if ($job.effort -match '^(minimal|low|medium|high|xhigh|max)$') { [string]$job.effort } else { '' }
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $files = @()
        try {
            if (-not $Engines.ContainsKey($engine)) {
                $res = @{ code = 127; out = ''; err = "Máy này chưa cài $($Names[$engine])." }
            } else {
                $exe = $Engines[$engine].path
                for ($k = 0; $k -lt [int]$job.images; $k++) {
                    $f = "anh-$k.jpg"
                    Invoke-WebRequest -UseBasicParsing -Uri "$Server/api/ai-runner/jobs/$($job.id)/images/$k" -Headers $Headers -UserAgent $Agent -OutFile (Join-Path $WorkDir $f) -TimeoutSec 60
                    $files += $f
                }
                if ($engine -eq 'claude') {
                    [IO.File]::WriteAllText((Join-Path $WorkDir 'system.txt'), [string]$job.system, $Utf8)
                    $cliArgs = "-p $ClaudeFlags --system-prompt-file system.txt"
                    if ($model) { $cliArgs += " --model $model" }
                    if ($effort) { $cliArgs += " --effort $effort" }
                    if ($files.Count) {
                        # Có ảnh: tin nhắn dạng JSON từng dòng, ảnh đứng trước câu hỏi.
                        $parts = @($files | ForEach-Object { '{"type":"image","source":{"type":"base64","media_type":"image/jpeg","data":"' + [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $WorkDir $_))) + '"}}' })
                        $parts += '{"type":"text","text":' + (ConvertTo-Json ([string]$job.prompt) -Compress) + '}'
                        $stdin = '{"type":"user","message":{"role":"user","content":[' + ($parts -join ',') + ']}}' + "`n"
                        $cliArgs += ' --input-format stream-json --output-format stream-json --verbose'
                    } else {
                        $stdin = [string]$job.prompt
                        $cliArgs += ' --output-format json'
                    }
                } else {
                    # Codex: chỉ dẫn và hội thoại đi chung một tin (để riêng thì mô hình không tin kết quả công cụ, cứ đòi tra lại).
                    $stdin = [string]$job.system + "`n`n" + [string]$job.prompt
                    $cliArgs = $CodexExec
                    if ($model) { $cliArgs += " -m $model" }
                    if ($effort) { $cliArgs += " -c model_reasoning_effort=$effort" }
                    foreach ($f in $files) { $cliArgs += " -i $f" }
                    $cliArgs += ' -'
                }
                $res = Invoke-Cmd "/d /s /c `"$exe $cliArgs`"" $stdin $timeout $WorkDir ([string]$job.id)
            }
        } catch {
            $res = @{ code = 1; out = ''; err = "Chương trình trên máy lỗi: $($_.Exception.Message)" }
        } finally {
            # Không để lại số liệu trên máy.
            foreach ($f in @($files) + 'system.txt') { Remove-Item -LiteralPath (Join-Path $WorkDir $f) -Force -ErrorAction SilentlyContinue }
        }
        $out = [string]$res.out
        if ($files.Count -and $engine -eq 'claude') { $out = @($out -split "`n" | Where-Object { $_ -match '"type"\s*:\s*"result"' })[-1] }   # các dòng khác chép lại cả ảnh
        if ($res.code -eq 125) { Write-Host ("{0:HH:mm:ss}  {1} đã dừng theo yêu cầu — {2:0.0} giây" -f (Get-Date), $Names[$engine], $sw.Elapsed.TotalSeconds) }
        else { try {
            Send-Json "jobs/$($job.id)/result" @{ exit_code = [int]$res.code; stdout = [string]$out; stderr = [string]$res.err } | Out-Null
            $state = if ($res.code -eq 0) { 'xong' } else { "lỗi (mã $($res.code))" }
            Write-Host ("{0:HH:mm:ss}  {1} {2} — {3:0.0} giây" -f (Get-Date), $Names[$engine], $state, $sw.Elapsed.TotalSeconds)
        } catch { Write-Host "Không gửi được kết quả: $($_.Exception.Message)" } }
        $done++
        if ($MaxJobs -gt 0 -and $done -ge $MaxJobs) { break }
    }
} finally {
    Remove-Item -LiteralPath $WorkDir -Recurse -Force -ErrorAction SilentlyContinue
}
