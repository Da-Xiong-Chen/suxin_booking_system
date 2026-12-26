#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateRange(0, 65535)][int]$Port = 0,
    [switch]$UseBuiltDll,
    # A role that may create databases; the script adds its own isolated database name.
    [string]$PostgresServer = 'Host=127.0.0.1;Port=5433;Username=booking;Password=booking-local'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runName = 'verification-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$runDirectory = Join-Path $projectRoot ('.local\' + $runName)
$dataDirectory = Join-Path $runDirectory 'data'
New-Item -ItemType Directory -Path $dataDirectory -Force | Out-Null
$reportPath = Join-Path $runDirectory 'report.json'
$checks = New-Object 'System.Collections.Generic.List[object]'
$secrets = New-Object 'System.Collections.Generic.List[string]'
$testPassword = 'Verify-' + [Guid]::NewGuid().ToString('N') + '!'
$secrets.Add($testPassword)
$secrets.Add($PostgresServer)
$ownedProcess = $null
$serverStarts = 0
$success = $false
$failure = $null
$csrf = $null
$previousDataDirectory = $env:COUNSELING_DATA_DIR
$previousConnection = $env:ConnectionStrings__Default
$databaseName = 'verify_' + [Guid]::NewGuid().ToString('N')
$previousPassword = $env:COUNSELING_ADMIN_PASSWORD
$previousDotnetRoot = $env:DOTNET_ROOT
$previousEnvironment = $env:ASPNETCORE_ENVIRONMENT

function New-TestClient {
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.CookieContainer = New-Object System.Net.CookieContainer
    $handler.AllowAutoRedirect = $false
    $http = New-Object System.Net.Http.HttpClient($handler)
    $http.Timeout = [TimeSpan]::FromSeconds(25)
    return $http
}
$publicClient = New-TestClient
$adminClient = New-TestClient

$listener = New-Object System.Net.Sockets.TcpListener([Net.IPAddress]::Loopback, $Port)
try { $listener.Start(); $Port = $listener.LocalEndpoint.Port }
finally { $listener.Stop() }
$baseUrl = 'http://127.0.0.1:' + $Port
$publishedExecutable = Join-Path $projectRoot 'dist\win-x64\CounselingBooking.exe'
$assemblyPath = Join-Path $projectRoot 'bin\Release\net10.0\CounselingBooking.dll'
if (-not (Test-Path -LiteralPath $assemblyPath)) {
    $assemblyPath = Join-Path $projectRoot 'bin\Release\net10.0\win-x64\CounselingBooking.dll'
}
$localDotnet = [IO.Path]::GetFullPath((Join-Path $projectRoot '..\..\.tooling\dotnet\dotnet.exe'))
$serverKind = 'unresolved'

function Assert-Check([bool]$Condition, [string]$Name) {
    if (-not $Condition) { throw ('FAILED: ' + $Name) }
    $checks.Add([pscustomobject]@{ name = $Name; passed = $true })
}

function New-ApiRequest([string]$Method, [string]$Path, $Payload, [string]$Token, [string]$CsrfToken, [string]$RawBody) {
    $request = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($Method)), ($baseUrl + $Path))
    if (-not [string]::IsNullOrEmpty($RawBody)) {
        $request.Content = New-Object System.Net.Http.StringContent($RawBody, [Text.Encoding]::UTF8, 'application/json')
    }
    elseif ($null -ne $Payload) {
        $json = ConvertTo-Json -InputObject $Payload -Depth 8 -Compress
        $request.Content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
    }
    if (-not [string]::IsNullOrEmpty($Token)) {
        $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Token)
    }
    if (-not [string]::IsNullOrEmpty($CsrfToken)) { $request.Headers.Add('X-CSRF-TOKEN', $CsrfToken) }
    return $request
}

function Read-ApiResponse($Response) {
    try {
        $text = $Response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $body = $null
        if (-not [string]::IsNullOrWhiteSpace($text)) {
            try { $body = $text | ConvertFrom-Json } catch { }
        }
        if ($null -ne $body -and $null -ne $body.PSObject.Properties['managementToken']) {
            $secrets.Add([string]$body.managementToken)
        }
        $setCookies = @()
        if ($Response.Headers.Contains('Set-Cookie')) { $setCookies = @($Response.Headers.GetValues('Set-Cookie')) }
        return [pscustomobject]@{
            Status = [int]$Response.StatusCode
            Body = $body
            Text = $text
            ContentType = [string]$Response.Content.Headers.ContentType
            CacheControl = [string]$Response.Headers.CacheControl
            SetCookies = $setCookies
        }
    }
    finally { $Response.Dispose() }
}

function Send-Api {
    param([string]$Method, [string]$Path, $Payload = $null, [string]$Token = '', [switch]$Admin, [switch]$WithCsrf, [string]$RawBody = $null)
    $headerToken = ''
    if ($WithCsrf) { $headerToken = $script:csrf }
    $request = New-ApiRequest $Method $Path $Payload $Token $headerToken $RawBody
    $http = $publicClient
    if ($Admin) { $http = $adminClient }
    try { return Read-ApiResponse ($http.SendAsync($request).GetAwaiter().GetResult()) }
    finally { $request.Dispose() }
}

function Start-OwnedServer {
    $script:serverStarts += 1
    $env:COUNSELING_DATA_DIR = $dataDirectory
    $env:ConnectionStrings__Default = $PostgresServer + ';Maximum Pool Size=20;Database=' + $databaseName
    $env:COUNSELING_ADMIN_PASSWORD = $testPassword
    $env:ASPNETCORE_ENVIRONMENT = 'Production'
    $script:ownedProcess = Start-Process -FilePath $serverFile -ArgumentList $serverArguments -WorkingDirectory $projectRoot -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $runDirectory ('server-' + $script:serverStarts + '.stdout.log')) `
        -RedirectStandardError (Join-Path $runDirectory ('server-' + $script:serverStarts + '.stderr.log'))
    for ($attempt = 0; $attempt -lt 120; $attempt += 1) {
        $script:ownedProcess.Refresh()
        if ($script:ownedProcess.HasExited) { throw 'Owned server exited before readiness; inspect the isolated server logs.' }
        try {
            $health = Send-Api 'GET' '/api/health'
            if ($health.Status -eq 200 -and $health.Body.status -eq 'ok') { return }
        } catch { }
        Start-Sleep -Milliseconds 150
    }
    throw 'Owned server did not become ready on its isolated loopback port.'
}

function Stop-OwnedServer {
    if ($null -ne $script:ownedProcess) {
        $script:ownedProcess.Refresh()
        if (-not $script:ownedProcess.HasExited) {
            Stop-Process -Id $script:ownedProcess.Id -ErrorAction Stop
            $script:ownedProcess.WaitForExit()
        }
        $script:ownedProcess.Dispose()
        $script:ownedProcess = $null
    }
}

function New-BookingPayload([int]$SlotId) {
    return @{ slotId = $SlotId; service = 'individual'; name = '  API示範訪客  '; phone = '0900000000'; email = 'demo@example.com'; consent = $true }
}

function Login-Admin {
    $session = Send-Api 'GET' '/api/session' -Admin
    $script:csrf = [string]$session.Body.csrfToken
    $login = Send-Api 'POST' '/api/admin/login' @{ username = 'admin'; password = $testPassword } -Admin -WithCsrf
    if ($login.Status -ne 200 -or -not $login.Body.authenticated) { throw 'Admin login did not succeed.' }
    $session = Send-Api 'GET' '/api/session' -Admin
    $script:csrf = [string]$session.Body.csrfToken
    return $login
}

try {
    if ((Test-Path -LiteralPath $publishedExecutable) -and -not $UseBuiltDll) {
        $serverFile = $publishedExecutable
        $serverArguments = @('--urls', $baseUrl)
        $serverKind = 'published-executable'
    }
    else {
        if (-not (Test-Path -LiteralPath $assemblyPath)) { throw 'Release assembly is missing; build the project first.' }
        if (Test-Path -LiteralPath $localDotnet) {
            $serverFile = $localDotnet
            $env:DOTNET_ROOT = Split-Path $localDotnet -Parent
        } else { $serverFile = (Get-Command dotnet -ErrorAction Stop).Source }
        $serverArguments = @(('"' + $assemblyPath + '"'), '--urls', $baseUrl)
        $serverKind = 'release-dll'
    }
    Start-OwnedServer
    $health = Send-Api 'GET' '/api/health'
    Assert-Check ($health.Status -eq 200 -and $health.Body.storage -eq 'PostgreSQL') 'Health reports a running PostgreSQL backend'
    $config = Send-Api 'GET' '/api/config'
    Assert-Check ($config.Status -eq 200 -and $config.Body.isDemo -and $config.Body.timeZone -eq 'Asia/Taipei') 'Public configuration identifies the demo and Taiwan timezone'
    $expectedCounselors = @('劉素鳳','劉懿慧','簡杏桂','鄭素玉','蔡富傑','劉璐琍','林儀甄','林琬蓁','吳郁儒','高紹芬','謝亞倫')
    Assert-Check (@($config.Body.counselors).Count -eq 11 -and @($config.Body.services).Count -eq 3) 'Fresh database contains eleven official-roster counselors and three services'
    $actualCounselorNames = @($config.Body.counselors | ForEach-Object { $_.name })
    Assert-Check (($actualCounselorNames -join '|') -ceq ($expectedCounselors -join '|')) 'The eleven counselor names and order match the verified official team page'
    Assert-Check (@($config.Body.services | Where-Object { $_.durationMinutes -ne 50 }).Count -eq 0) 'All demo services explicitly use fifty-minute sessions'
    $today = [DateTime]::ParseExact([string]$config.Body.today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $from = $today.AddDays(1).ToString('yyyy-MM-dd')
    $to = $today.AddDays(21).ToString('yyyy-MM-dd')
    $slotQuery = '/api/slots?from=' + $from + '&to=' + $to
    $slots = Send-Api 'GET' $slotQuery
    $available = @($slots.Body.items | Where-Object { $_.isAvailable })
    Assert-Check ($slots.Status -eq 200 -and $available.Count -ge 3) 'Fresh database has future available demo slots'
    $availableCounselorIds = @($available | ForEach-Object { [int]$_.counselorId } | Select-Object -Unique)
    Assert-Check (@($config.Body.counselors | Where-Object { [int]$_.id -notin $availableCounselorIds }).Count -eq 0 -and $availableCounselorIds.Count -eq 11) 'Every official-roster counselor has future demo availability and no legacy counselor is offered'
    Assert-Check ($slots.Text -notmatch '"(phone|email|internalNotes|managementToken|managementTokenHash)"\s*:') 'Public availability does not disclose visitor data or private tokens'
    Assert-Check ($slots.CacheControl -match 'no-store' -and $config.CacheControl -match 'no-store') 'Public API responses disable storage in shared caches'
    Assert-Check ($slots.Text -match '"startAt"\s*:\s*"[^"]+Z"') 'Public schedule timestamps are UTC on the wire'
    $invalidRange = Send-Api 'GET' ('/api/slots?from=' + $from + '&to=' + $today.AddDays(50).ToString('yyyy-MM-dd'))
    Assert-Check ($invalidRange.Status -eq 400) 'Public availability rejects an overlong date range'
    $invalidDate = Send-Api 'GET' '/api/slots?from=not-a-date&to=not-a-date'
    Assert-Check ($invalidDate.Status -eq 400) 'Public availability rejects malformed dates'
    $anonymousAdmin = Send-Api 'GET' '/api/admin/bookings'
    Assert-Check ($anonymousAdmin.Status -eq 401) 'Anonymous callers cannot read administrative bookings'

    $slotId = [int]$available[0].id
    $validPayload = New-BookingPayload $slotId
    $blank = $validPayload.Clone(); $blank.name = ' '
    $invalid = Send-Api 'POST' '/api/bookings' $blank
    Assert-Check ($invalid.Status -eq 400 -and $null -ne $invalid.Body.errors.name) 'A blank guest name returns a named validation error'
    $badPhone = $validPayload.Clone(); $badPhone.phone = '12345'
    $invalid = Send-Api 'POST' '/api/bookings' $badPhone
    Assert-Check ($invalid.Status -eq 400 -and $null -ne $invalid.Body.errors.phone) 'Invalid mobile contact numbers are rejected'
    $noConsent = $validPayload.Clone(); $noConsent.consent = $false
    $invalid = Send-Api 'POST' '/api/bookings' $noConsent
    Assert-Check ($invalid.Status -eq 400) 'A booking requires explicit contact-data consent'
    $badEmail = $validPayload.Clone(); $badEmail.email = 'invalid-email'
    $invalid = Send-Api 'POST' '/api/bookings' $badEmail
    Assert-Check ($invalid.Status -eq 400 -and $null -ne $invalid.Body.errors.email) 'A malformed optional email is rejected'
    $badService = $validPayload.Clone(); $badService.service = 'not-a-service'
    $invalid = Send-Api 'POST' '/api/bookings' $badService
    Assert-Check ($invalid.Status -eq 400) 'Unrecognized service codes are rejected'
    $longName = $validPayload.Clone(); $longName.name = ('字' * 41)
    $invalid = Send-Api 'POST' '/api/bookings' $longName
    Assert-Check ($invalid.Status -eq 400) 'Overlong guest names are rejected'
    $invalid = Send-Api -Method 'POST' -Path '/api/bookings' -RawBody '{bad-json'
    Assert-Check ($invalid.Status -eq 400) 'Malformed JSON returns HTTP 400'

    $validPayload.status = 'completed'; $validPayload.reference = 'client-controlled'; $validPayload.internalNotes = 'not allowed'
    $created = Send-Api 'POST' '/api/bookings' $validPayload
    Assert-Check ($created.Status -eq 201 -and $created.Body.booking.status -eq 'confirmed') 'A valid submission immediately confirms the booking'
    $reference = [string]$created.Body.reference
    $managementToken = [string]$created.Body.managementToken
    Assert-Check ($reference -ne 'client-controlled' -and $managementToken.Length -ge 32) 'The backend generates a reference and a strong private management code'
    Assert-Check ($created.Body.booking.name -ceq 'API示範訪客' -and $created.Text -notmatch '"internalNotes"\s*:') 'Guest input is trimmed and creation does not expose internal notes'
    $duplicate = Send-Api 'POST' '/api/bookings' (New-BookingPayload $slotId)
    Assert-Check ($duplicate.Status -eq 409) 'A second reservation for the same occupied slot is rejected'
    $private = Send-Api 'GET' ('/api/bookings/' + $reference) -Token $managementToken
    Assert-Check ($private.Status -eq 200 -and $private.Body.reference -eq $reference -and $private.Body.status -eq 'confirmed') 'A correct private management code reads its own booking'
    $missingCode = Send-Api 'GET' ('/api/bookings/' + $reference)
    $wrongCode = Send-Api 'GET' ('/api/bookings/' + $reference) -Token 'incorrect-management-code'
    Assert-Check ($missingCode.Status -eq 404 -and $wrongCode.Status -eq 404) 'Private booking details are hidden without the correct management code'
    $wrongReference = Send-Api 'GET' '/api/bookings/nonexistent-reference' -Token $managementToken
    Assert-Check ($wrongReference.Status -eq 404) 'An unknown booking reference returns the same not-found response'
    $calendar = Send-Api 'GET' ('/api/bookings/' + $reference + '/calendar') -Token $managementToken
    Assert-Check ($calendar.Status -eq 200 -and $calendar.ContentType -match 'text/calendar' -and $calendar.Text -match 'BEGIN:VCALENDAR' -and $calendar.Text -match 'DTSTART') 'The authorized visitor can download a calendar event'
    Assert-Check ($calendar.Text -notmatch [Regex]::Escape($managementToken) -and $calendar.Text -notmatch '0900000000') 'Calendar exports exclude private management codes and phone numbers'
    $occupied = Send-Api 'GET' $slotQuery
    Assert-Check (@($occupied.Body.items | Where-Object { $_.id -eq $slotId -and -not $_.isAvailable }).Count -eq 1) 'The public schedule marks the occupied slot unavailable'
    Assert-Check ($occupied.Text -notmatch 'API示範訪客|0900000000|demo@example.com') 'Occupied public schedule entries never reveal the visitor identity'

    $session = Send-Api 'GET' '/api/session' -Admin
    $csrf = [string]$session.Body.csrfToken
    Assert-Check ($session.Status -eq 200 -and -not $session.Body.authenticated -and $csrf.Length -gt 20) 'The anonymous session provides an antiforgery token'
    $noCsrf = Send-Api 'POST' '/api/admin/login' @{ username = 'admin'; password = $testPassword } -Admin
    Assert-Check ($noCsrf.Status -eq 400) 'Administrative login rejects a missing antiforgery token'
    $badLogin = Send-Api 'POST' '/api/admin/login' @{ username = 'admin'; password = 'definitely-wrong-password' } -Admin -WithCsrf
    Assert-Check ($badLogin.Status -eq 401) 'Incorrect administrative credentials return HTTP 401'
    $login = Login-Admin
    Assert-Check ($login.Status -eq 200 -and $login.Body.authenticated) 'The configured local administrator can sign in'
    Assert-Check (($login.SetCookies -join ';') -match '(?i)httponly' -and ($login.SetCookies -join ';') -match '(?i)samesite=strict') 'The administrative session cookie is HttpOnly and SameSite Strict'
    $adminList = Send-Api 'GET' '/api/admin/bookings' -Admin
    Assert-Check ($adminList.Status -eq 200 -and $adminList.Body.summary.total -eq 1 -and $adminList.Body.items[0].reference -eq $reference) 'Authenticated administrative listing contains the newly confirmed reservation'
    Assert-Check ($adminList.Text -notmatch '"(managementToken|managementTokenHash)"\s*:' -and $adminList.CacheControl -match 'no-store') 'Administrative responses omit management secrets and disable caching'
    $adminBooking = @($adminList.Body.items | Where-Object { $_.reference -eq $reference })[0]
    $version = [int]$adminBooking.version
    $missingWriteCsrf = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference) @{ status = 'confirmed'; internalNotes = '行政備註'; version = $version } -Admin
    Assert-Check ($missingWriteCsrf.Status -eq 400) 'Authenticated administrative writes still require antiforgery protection'
    $tooLong = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference) @{ status = 'confirmed'; internalNotes = ('字' * 1001); version = $version } -Admin -WithCsrf
    Assert-Check ($tooLong.Status -eq 400) 'Overlong internal administrative notes are rejected'
    $premature = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference) @{ status = 'completed'; internalNotes = ''; version = $version } -Admin -WithCsrf
    Assert-Check ($premature.Status -eq 409) 'A future appointment cannot be marked completed before it begins'
    $savedNotes = '<strong>行政聯繫測試</strong>'
    $updated = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference) @{ status = 'confirmed'; internalNotes = $savedNotes; version = $version } -Admin -WithCsrf
    Assert-Check ($updated.Status -eq 200 -and $updated.Body.internalNotes -ceq $savedNotes -and $updated.Body.version -eq ($version + 1)) 'A valid administrative update saves literal notes and increments the version'
    $stale = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference) @{ status = 'confirmed'; internalNotes = '舊版本'; version = $version } -Admin -WithCsrf
    Assert-Check ($stale.Status -eq 409) 'A stale editing version cannot overwrite newer changes'
    $private = Send-Api 'GET' ('/api/bookings/' + $reference) -Token $managementToken
    Assert-Check ($private.Text -notmatch '"internalNotes"\s*:|行政聯繫測試|managementTokenHash') 'Visitor receipt responses do not leak administrative notes or hashes'
    $search = Send-Api 'GET' ('/api/admin/bookings?search=' + [Uri]::EscapeDataString('API示範訪客')) -Admin
    Assert-Check ($search.Body.filteredCount -eq 1 -and $search.Body.summary.total -eq 1) 'Administrative search finds the visitor and preserves global totals'
    $searchNotes = Send-Api 'GET' ('/api/admin/bookings?search=' + [Uri]::EscapeDataString('行政聯繫測試')) -Admin
    Assert-Check ($searchNotes.Body.filteredCount -eq 0) 'Administrative search does not search internal notes'
    $invalidSearch = Send-Api 'GET' ('/api/admin/bookings?search=' + ('x' * 101)) -Admin
    Assert-Check ($invalidSearch.Status -eq 400) 'Administrative search enforces the maximum length'
    $cannotClose = Send-Api 'PATCH' ('/api/admin/slots/' + $slotId) @{ isOpen = $false } -Admin -WithCsrf
    Assert-Check ($cannotClose.Status -eq 409) 'An occupied slot cannot be closed behind a confirmed booking'

    $cancelled = Send-Api 'POST' ('/api/bookings/' + $reference + '/cancel') @{} -Token $managementToken
    Assert-Check ($cancelled.Status -eq 200 -and $cancelled.Body.status -eq 'cancelled') 'The visitor can cancel an upcoming confirmed appointment'
    $again = Send-Api 'POST' ('/api/bookings/' + $reference + '/cancel') @{} -Token $managementToken
    Assert-Check ($again.Status -eq 409) 'A second cancellation returns a state conflict'
    $released = Send-Api 'GET' $slotQuery
    Assert-Check (@($released.Body.items | Where-Object { $_.id -eq $slotId -and $_.isAvailable }).Count -eq 1) 'Cancellation releases the slot for a new visitor'
    $rebooked = Send-Api 'POST' '/api/bookings' (New-BookingPayload $slotId)
    Assert-Check ($rebooked.Status -eq 201 -and $rebooked.Body.reference -ne $reference) 'A released slot accepts a new independently managed booking'
    $reference2 = [string]$rebooked.Body.reference
    $adminList = Send-Api 'GET' '/api/admin/bookings' -Admin
    $adminBooking2 = @($adminList.Body.items | Where-Object { $_.reference -eq $reference2 })[0]
    $adminCancelled = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference2) @{ status = 'cancelled'; internalNotes = '行政取消示範'; version = $adminBooking2.version } -Admin -WithCsrf
    Assert-Check ($adminCancelled.Status -eq 200 -and $adminCancelled.Body.status -eq 'cancelled') 'The administrator can cancel a confirmed reservation'
    $reactivate = Send-Api 'PATCH' ('/api/admin/bookings/' + $reference2) @{ status = 'confirmed'; internalNotes = ''; version = $adminCancelled.Body.version } -Admin -WithCsrf
    Assert-Check ($reactivate.Status -eq 409) 'A terminal cancelled reservation cannot be reactivated'

    $adminDate = $today.AddDays(30)
    while ($adminDate.DayOfWeek -eq [DayOfWeek]::Sunday -or $adminDate.DayOfWeek -eq [DayOfWeek]::Saturday) { $adminDate = $adminDate.AddDays(1) }
    $counselorId = [int]$config.Body.counselors[0].id
    $newSlotPayload = @{ counselorId = $counselorId; date = $adminDate.ToString('yyyy-MM-dd'); time = '13:00' }
    $newSlot = Send-Api 'POST' '/api/admin/slots' $newSlotPayload -Admin -WithCsrf
    Assert-Check ($newSlot.Status -eq 201 -and $newSlot.Body.isOpen) 'The administrator can create a valid new future whole-hour slot'
    $newSlotId = [int]$newSlot.Body.id
    $duplicateSlot = Send-Api 'POST' '/api/admin/slots' $newSlotPayload -Admin -WithCsrf
    Assert-Check ($duplicateSlot.Status -eq 409) 'Duplicate counselor start times are rejected'
    $halfHour = $newSlotPayload.Clone(); $halfHour.time = '13:30'
    $invalidSlot = Send-Api 'POST' '/api/admin/slots' $halfHour -Admin -WithCsrf
    Assert-Check ($invalidSlot.Status -eq 400) 'A non-whole-hour slot is rejected'
    $sundayDate = $adminDate
    while ($sundayDate.DayOfWeek -ne [DayOfWeek]::Sunday) { $sundayDate = $sundayDate.AddDays(1) }
    $sundaySlot = $newSlotPayload.Clone(); $sundaySlot.date = $sundayDate.ToString('yyyy-MM-dd')
    $invalidSlot = Send-Api 'POST' '/api/admin/slots' $sundaySlot -Admin -WithCsrf
    Assert-Check ($invalidSlot.Status -eq 400) 'Sunday availability cannot be opened'
    $earlySlot = $newSlotPayload.Clone(); $earlySlot.time = '09:00'
    $invalidSlot = Send-Api 'POST' '/api/admin/slots' $earlySlot -Admin -WithCsrf
    Assert-Check ($invalidSlot.Status -eq 400) 'An appointment outside demo opening hours is rejected'
    $closed = Send-Api 'PATCH' ('/api/admin/slots/' + $newSlotId) @{ isOpen = $false } -Admin -WithCsrf
    Assert-Check ($closed.Status -eq 200 -and -not $closed.Body.isOpen) 'The administrator can close an empty future slot'
    $closedBooking = Send-Api 'POST' '/api/bookings' (New-BookingPayload $newSlotId)
    Assert-Check ($closedBooking.Status -eq 409) 'A closed slot cannot receive a reservation'
    $reopened = Send-Api 'PATCH' ('/api/admin/slots/' + $newSlotId) @{ isOpen = $true } -Admin -WithCsrf
    Assert-Check ($reopened.Status -eq 200 -and $reopened.Body.isOpen) 'An empty closed slot can be reopened'

    $raceSlotId = [int]$available[1].id
    $raceJobs = New-Object 'System.Collections.Generic.List[object]'
    try {
        for ($i = 0; $i -lt 6; $i += 1) {
            $request = New-ApiRequest 'POST' '/api/bookings' (New-BookingPayload $raceSlotId) '' '' $null
            $raceJobs.Add([pscustomobject]@{ request = $request; task = $publicClient.SendAsync($request) })
        }
        $raceResponses = @($raceJobs | ForEach-Object { Read-ApiResponse ($_.task.GetAwaiter().GetResult()) })
    }
    finally { foreach ($job in $raceJobs) { $job.request.Dispose() } }
    $raceWinners = @($raceResponses | Where-Object { $_.Status -eq 201 })
    $raceConflicts = @($raceResponses | Where-Object { $_.Status -eq 409 })
    Assert-Check ($raceWinners.Count -eq 1 -and $raceConflicts.Count -eq 5) 'Six simultaneous requests produce exactly one confirmed reservation'
    $raceReference = [string]$raceWinners[0].Body.reference
    $raceToken = [string]$raceWinners[0].Body.managementToken

    $bookRequest = New-ApiRequest 'POST' '/api/bookings' (New-BookingPayload $newSlotId) '' '' $null
    $closeRequest = New-ApiRequest 'PATCH' ('/api/admin/slots/' + $newSlotId) @{ isOpen = $false } '' $csrf $null
    try {
        $bookTask = $publicClient.SendAsync($bookRequest)
        $closeTask = $adminClient.SendAsync($closeRequest)
        $bookRace = Read-ApiResponse ($bookTask.GetAwaiter().GetResult())
        $closeRace = Read-ApiResponse ($closeTask.GetAwaiter().GetResult())
    }
    finally { $bookRequest.Dispose(); $closeRequest.Dispose() }
    Assert-Check (($bookRace.Status -eq 201 -and $closeRace.Status -eq 409) -or ($bookRace.Status -eq 409 -and $closeRace.Status -eq 200)) 'Booking and closing the same slot cannot both succeed'
    $adminSlotsQuery = '/api/admin/slots?from=' + $adminDate.ToString('yyyy-MM-dd') + '&to=' + $adminDate.ToString('yyyy-MM-dd')
    $adminSlots = Send-Api 'GET' $adminSlotsQuery -Admin
    $racedSlot = @($adminSlots.Body.items | Where-Object { $_.id -eq $newSlotId })[0]
    Assert-Check (($racedSlot.isOpen -and $racedSlot.isBooked) -or (-not $racedSlot.isOpen -and -not $racedSlot.isBooked)) 'The raced slot ends in a consistent open-booked or closed-empty state'

    $beforeRestart = Send-Api 'GET' '/api/admin/bookings' -Admin
    $expectedTotal = 3
    if ($bookRace.Status -eq 201) { $expectedTotal += 1 }
    Assert-Check ($beforeRestart.Body.summary.total -eq $expectedTotal -and $beforeRestart.Body.summary.cancelled -eq 2) 'Rejected and competing requests create no extra reservations'
    $beforeSlots = Send-Api 'GET' $slotQuery
    $logoutWithoutCsrf = Send-Api 'POST' '/api/admin/logout' @{} -Admin
    Assert-Check ($logoutWithoutCsrf.Status -eq 400) 'Administrative logout is antiforgery protected'
    $logout = Send-Api 'POST' '/api/admin/logout' @{} -Admin -WithCsrf
    Assert-Check ($logout.Status -eq 200 -and -not $logout.Body.authenticated) 'Administrative sign-out ends the session'
    $afterLogout = Send-Api 'GET' '/api/admin/bookings' -Admin
    Assert-Check ($afterLogout.Status -eq 401) 'Administrative records are protected again after sign-out'

    Stop-OwnedServer
    Start-OwnedServer
    $persistedCancelled = Send-Api 'GET' ('/api/bookings/' + $reference) -Token $managementToken
    $persistedConfirmed = Send-Api 'GET' ('/api/bookings/' + $raceReference) -Token $raceToken
    Assert-Check ($persistedCancelled.Status -eq 200 -and $persistedCancelled.Body.status -eq 'cancelled' -and $persistedCancelled.Body.createdAt -eq $created.Body.booking.createdAt) 'Restart preserves cancellation and the original creation time'
    Assert-Check ($persistedConfirmed.Status -eq 200 -and $persistedConfirmed.Body.status -eq 'confirmed') 'Restart preserves the winning reservation and its hashed management code'
    $afterSlots = Send-Api 'GET' $slotQuery
    Assert-Check (@($afterSlots.Body.items).Count -eq @($beforeSlots.Body.items).Count) 'Restart retains the schedule without duplicating seeded slots'
    $relogin = Login-Admin
    $afterRestart = Send-Api 'GET' '/api/admin/bookings' -Admin
    $persistedAdmin = @($afterRestart.Body.items | Where-Object { $_.reference -eq $reference })[0]
    Assert-Check ($afterRestart.Body.summary.total -eq $expectedTotal -and $persistedAdmin.internalNotes -ceq $savedNotes) 'Restart preserves administrative notes and reservation totals'
    $success = $true
}
catch { $failure = $_.Exception.Message }
finally {
    try { Stop-OwnedServer } catch { if ($null -eq $failure) { $failure = $_.Exception.Message; $success = $false } }
    $publicClient.Dispose(); $adminClient.Dispose()
    $env:COUNSELING_DATA_DIR = $previousDataDirectory
    $env:ConnectionStrings__Default = $previousConnection
    $env:COUNSELING_ADMIN_PASSWORD = $previousPassword
    $env:DOTNET_ROOT = $previousDotnetRoot
    $env:ASPNETCORE_ENVIRONMENT = $previousEnvironment
    if ($null -ne $failure) { foreach ($secret in $secrets) { if (-not [string]::IsNullOrEmpty($secret)) { $failure = $failure.Replace($secret, '[redacted]') } } }
    $report = [ordered]@{
        success = $success; checkedAtUtc = [DateTime]::UtcNow.ToString('o'); serverKind = $serverKind
        checksPassed = $checks.Count; serverStarts = $serverStarts; isolatedDataDirectory = $dataDirectory
        isolatedDatabase = $databaseName
        failure = $failure; checks = @($checks.ToArray())
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding UTF8
}
if (-not $success) { throw ('Verification failed: ' + $failure + '. Report: ' + $reportPath) }
Write-Output ('PASS: ' + $checks.Count + ' checks; privacy, concurrency, and restart persistence verified; owned processes stopped.')
Write-Output ('Report: ' + $reportPath)
