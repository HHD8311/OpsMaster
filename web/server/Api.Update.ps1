# ═══════════════════════════════════════════════════════════
#  自动更新接口（v9.0 新增，v10.0 沿用）
#  GET /api/app/update/check —— 读取 GitHub Releases 最新版本，与当前网页版版本比较
# ═══════════════════════════════════════════════════════════

Register-Route 'GET' '/api/app/update/check' {
    param($ctx)
    $api = 'https://api.github.com/repos/HHD8311/OpsMaster/releases/latest'
    $page = 'https://github.com/HHD8311/OpsMaster/releases/latest'
    $tag = ''; $notes = ''; $url = $page

    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $resp = Invoke-RestMethod -Uri $api -Headers @{ 'User-Agent' = 'OpsMaster-Web'; 'Accept' = 'application/vnd.github+json' } -TimeoutSec 10
        $tag = [string]$resp.tag_name
        $notes = [string]$resp.body
        if ($notes.Length -gt 300) { $notes = $notes.Substring(0, 300) + '…' }
        foreach ($a in @($resp.assets)) {
            if ($a.browser_download_url -and $a.browser_download_url -match '\.exe$') { $url = [string]$a.browser_download_url; break }
        }
        if (-not $url) { $url = $page }
    } catch {
        return OkJson ([pscustomobject]@{ current = $script:Version; latest = ''; newer = $false; url = $page; notes = ''; error = $_.Exception.Message })
    }

    $cur = @(); $lat = @()
    foreach ($m in [regex]::Matches([string]$script:Version, '\d+')) { $cur += [int]$m.Value }
    foreach ($m in [regex]::Matches($tag, '\d+')) { $lat += [int]$m.Value }
    $newer = $false
    for ($i = 0; $i -lt [Math]::Max($cur.Count, $lat.Count); $i++) {
        $a = if ($i -lt $cur.Count) { $cur[$i] } else { 0 }
        $b = if ($i -lt $lat.Count) { $lat[$i] } else { 0 }
        if ($b -ne $a) { $newer = $b -gt $a; break }
    }

    return OkJson ([pscustomobject]@{ current = $script:Version; latest = $tag; newer = $newer; url = $url; notes = $notes })
}
