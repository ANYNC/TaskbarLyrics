#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateNotNullOrWhiteSpace()]
    [string[]]$Keyword = @('晴天 周杰伦', '稻香 周杰伦'),

    [ValidateRange(1, [int]::MaxValue)]
    [int]$Rounds = 1
)

$ErrorActionPreference = 'Stop'
$userAgent = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36'
$historicUserAgent = $userAgent.Replace('120.0.0.0', '63.0.3239.132')
$musicuUri = 'https://u.y.qq.com/cgi-bin/musicu.fcg'

function New-ComparisonRequests([string]$Query) {
    $encodedQuery = [Uri]::EscapeDataString($Query)

    @{
        Name = '历史 main'
        Uri = $musicuUri
        Method = 'Post'
        Headers = @{ Referer = 'https://c.y.qq.com/' }
        UserAgent = $historicUserAgent
        Payload = [ordered]@{
            req_1 = [ordered]@{
                method = 'DoSearchForQQMusicDesktop'
                module = 'music.search.SearchCgiService'
                param = @{ num_per_page = '20'; page_num = '1'; query = $Query; search_type = 0 }
            }
        }
        GetSearchResult = { param($Reply) $Reply.req_1 }
        GetItems = { param($Reply) $Reply.req_1.data.body.song.list }
    }
    @{
        Name = '当前 main'
        Uri = "https://c.y.qq.com/soso/fcgi-bin/search_for_qq_cp?w=$encodedQuery&format=json&n=10&p=1&t=0&remoteplace=txt.yqq.song&platform=yqq.json"
        Method = 'Get'
        Headers = @{ Referer = 'https://y.qq.com/' }
        UserAgent = $userAgent
        GetItems = { param($Reply) $Reply.data.song.list }
    }
    @{
        Name = 'PR #110'
        Uri = $musicuUri
        Method = 'Post'
        Headers = @{ Origin = 'https://y.qq.com'; Referer = 'https://y.qq.com/' }
        UserAgent = $userAgent
        Payload = [ordered]@{
            comm = [ordered]@{
                ct = 24
                cv = 4747474
                platform = 'yqq.json'
                format = 'json'
                inCharset = 'utf-8'
                outCharset = 'utf-8'
                notice = 0
                needNewCode = 1
                g_tk = 5381
                g_tk_new_20200303 = 5381
                uin = '0'
            }
            req_0 = [ordered]@{
                module = 'music.adaptor.SearchAdaptor'
                method = 'do_search_v2'
                param = [ordered]@{
                    query = $Query
                    search_type = 100
                    page_num = 10
                    page_id = 1
                    highlight = 0
                    grp = 1
                }
            }
        }
        GetSearchResult = { param($Reply) $Reply.req_0 }
        GetItems = { param($Reply) $Reply.req_0.data.body.item_song.items }
    }
}

function Invoke-ComparisonRequest([hashtable]$Request) {
    $httpStatus = $null
    $options = @{
        Uri = $Request.Uri
        Method = $Request.Method
        Headers = $Request.Headers
        UserAgent = $Request.UserAgent
        TimeoutSec = 12
        SkipHttpErrorCheck = $true
        StatusCodeVariable = 'httpStatus'
    }
    if ($Request.Payload) {
        $options.ContentType = 'application/json; charset=utf-8'
        $options.Body = [Text.Encoding]::UTF8.GetBytes(($Request.Payload | ConvertTo-Json -Depth 8 -Compress))
    }

    try {
        $reply = Invoke-RestMethod @options
        if ($httpStatus -lt 200 -or $httpStatus -ge 300) {
            return @{ Success = $false; Display = "HTTP $httpStatus" }
        }

        if ($reply -is [byte[]]) {
            $reply = [Text.Encoding]::UTF8.GetString($reply)
        }
        if ($reply -is [string]) {
            $reply = $reply.TrimStart([char]0xFEFF) | ConvertFrom-Json
        }

        $codes = @(@($reply.code, $reply.retcode) | Where-Object { $null -ne $_ })
        if ($Request.GetSearchResult) {
            $search = & $Request.GetSearchResult $reply
            $codes += @(@($search.code, $search.retcode) | Where-Object { $null -ne $_ })
        }
        foreach ($value in $codes) {
            $code = 0
            if (-not [int]::TryParse([string]$value, [ref]$code)) {
                return @{ Success = $false; Display = "HTTP $httpStatus，业务码无效" }
            }
            if ($code -ne 0) {
                return @{ Success = $false; Display = "HTTP $httpStatus，业务码 $code，0 个候选" }
            }
        }

        $items = & $Request.GetItems $reply
        $candidateCount = @($items | Where-Object { $null -ne $_ }).Count
        if ($candidateCount -eq 0) {
            return @{ Success = $false; Display = "HTTP $httpStatus，0 个候选" }
        }

        $first = $items | Select-Object -First 1
        $firstId = $first.id ?? $first.songid
        return @{ Success = $true; Display = "HTTP $httpStatus，$candidateCount 个候选，首个 ID $firstId" }
    }
    catch {
        $message = $_.Exception.Message -replace '[\r\n|]+', ' '
        return @{ Success = $false; Display = "请求或解析失败（$message）" }
    }
}

$routes = @('历史 main', '当前 main', 'PR #110')
$successes = [ordered]@{}
foreach ($route in $routes) {
    $successes[$route] = 0
}

for ($round = 1; $round -le $Rounds; $round++) {
    $results = [ordered]@{}
    foreach ($route in $routes) {
        $results[$route] = [System.Collections.Generic.List[string]]::new()
    }
    foreach ($query in $Keyword) {
        foreach ($request in (New-ComparisonRequests $query)) {
            $result = Invoke-ComparisonRequest $request
            $results[$request.Name].Add($result.Display)
            if ($result.Success) {
                $successes[$request.Name]++
            }
            Start-Sleep -Milliseconds 400
        }
    }

    $heading = @('调用方式') + @($Keyword | ForEach-Object { $_ -replace '\|', '\|' })
    "第 $round 轮"
    ''
    '| ' + ($heading -join ' | ') + ' |'
    '| ' + ((@('---') * $heading.Count) -join ' | ') + ' |'
    foreach ($route in $routes) {
        '| ' + ((@($route) + $results[$route].ToArray()) -join ' | ') + ' |'
    }
    ''
}

$totalPerRoute = $Rounds * $Keyword.Count
$summary = foreach ($route in $routes) {
    "$route $($successes[$route])/$totalPerRoute"
}
'成功次数（取得候选） ' + ($summary -join '，')
