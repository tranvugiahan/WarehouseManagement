param([Parameter(Mandatory = $true)][string]$TestDatabaseName)

# Integration check for a NEW disposable database created by the schema script.
# Never target warehouse_db. Credentials are read from the process environment only.
$ErrorActionPreference = 'Stop'
if ($TestDatabaseName -notmatch '^warehouse_mvc_(fresh|verify)_[a-f0-9]+$') {
    throw 'Only a disposable warehouse_mvc_fresh/verify database name is allowed.'
}
if (-not $env:ConnectionStrings__WarehouseDb) { throw 'Configure ConnectionStrings__WarehouseDb for this process.' }
$settings = [System.Data.SqlClient.SqlConnectionStringBuilder]::new($env:ConnectionStrings__WarehouseDb)
$settings['Initial Catalog'] = $TestDatabaseName
$originalConnection = $env:ConnectionStrings__WarehouseDb
$env:ConnectionStrings__WarehouseDb = $settings.ConnectionString
$appProcess = $null
$client = $null

try {
    & dotnet tools/WarehouseManagement.DbSetup/bin/Debug/net8.0/WarehouseManagement.DbSetup.dll verify
    if ($LASTEXITCODE -ne 0) { throw 'Schema mapping check failed.' }

    $password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $setupInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $setupInfo.ArgumentList.Add('tools/WarehouseManagement.DbSetup/bin/Debug/net8.0/WarehouseManagement.DbSetup.dll')
    $setupInfo.ArgumentList.Add('init-admin')
    $setupInfo.UseShellExecute = $false
    $setupInfo.CreateNoWindow = $true
    $setupInfo.RedirectStandardInput = $true
    $setupInfo.RedirectStandardOutput = $true
    $setupInfo.RedirectStandardError = $true
    $setupProcess = [Diagnostics.Process]::new()
    $setupProcess.StartInfo = $setupInfo
    $null = $setupProcess.Start()
    foreach ($line in @('initial-admin', 'initial-admin@example.test', 'Initial Admin', $password, $password)) {
        $setupProcess.StandardInput.WriteLine($line)
    }
    $setupProcess.StandardInput.Close()
    $null = $setupProcess.StandardOutput.ReadToEnd()
    $null = $setupProcess.StandardError.ReadToEnd()
    $setupProcess.WaitForExit()
    if ($setupProcess.ExitCode -ne 0) { throw 'Initial admin creation failed; this check needs an empty database.' }
    $setupProcess.Dispose()
    Write-Output 'PASS: initial admin created with a runtime-generated password.'

    & dotnet tools/WarehouseManagement.DbSetup/bin/Debug/net8.0/WarehouseManagement.DbSetup.dll init-admin
    if ($LASTEXITCODE -ne 1) { throw 'Initializer did not refuse an existing user database.' }
    Write-Output 'PASS: repeated initialization refuses to overwrite users.'

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $baseUrl = 'http://127.0.0.1:' + $port
    $appInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $appInfo.ArgumentList.Add((Join-Path $PWD 'WarehouseManagement/bin/Debug/net8.0/WarehouseManagement.dll'))
    foreach ($argument in @('--urls', $baseUrl, '--environment', 'Development')) { $appInfo.ArgumentList.Add($argument) }
    $appInfo.WorkingDirectory = Join-Path $PWD 'WarehouseManagement'
    $appInfo.UseShellExecute = $false
    $appInfo.CreateNoWindow = $true
    $appInfo.RedirectStandardOutput = $true
    $appInfo.RedirectStandardError = $true
    $appInfo.Environment['Logging__LogLevel__Default'] = 'Warning'
    $appProcess = [Diagnostics.Process]::new()
    $appProcess.StartInfo = $appInfo
    $null = $appProcess.Start()

    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $handler.CookieContainer = [Net.CookieContainer]::new()
    $client = [Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(5)
    $html = $null
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        try { $html = $client.GetStringAsync($baseUrl + '/Auth/Login').GetAwaiter().GetResult(); break }
        catch { Start-Sleep -Milliseconds 250 }
    }
    if (-not $html) { throw 'Verification application did not start.' }
    function Get-CsrfToken($html) {
        $inputTag = [regex]::Match($html, '<input[^>]*name="__RequestVerificationToken"[^>]*>').Value
        return [Net.WebUtility]::HtmlDecode([regex]::Match($inputTag, 'value="([^"]+)"').Groups[1].Value)
    }
    $fields = [Collections.Generic.Dictionary[string,string]]::new()
    $fields['__RequestVerificationToken'] = Get-CsrfToken $html
    $fields['UsernameOrEmail'] = 'initial-admin'
    $fields['Password'] = $password
    $response = $client.PostAsync($baseUrl + '/Auth/Login', [Net.Http.FormUrlEncodedContent]::new($fields)).GetAwaiter().GetResult()
    if ([int]$response.StatusCode -ne 302) { throw 'Fresh database login failed.' }
    $userPage = $client.GetAsync($baseUrl + '/User/Index').GetAwaiter().GetResult()
    if ([int]$userPage.StatusCode -ne 200) { throw 'Protected MVC page failed.' }
    $fields = [Collections.Generic.Dictionary[string,string]]::new()
    $fields['__RequestVerificationToken'] = Get-CsrfToken ($userPage.Content.ReadAsStringAsync().GetAwaiter().GetResult())
    $response = $client.PostAsync($baseUrl + '/Auth/Logout', [Net.Http.FormUrlEncodedContent]::new($fields)).GetAwaiter().GetResult()
    if ([int]$response.StatusCode -ne 302) { throw 'Fresh database logout failed.' }
    Write-Output 'PASS: real MVC login, protected user page and logout on the freshly scripted database.'
} catch {
    throw ('Disposable DB check failed ({0}); connection details suppressed.' -f $_.Exception.GetType().Name)
} finally {
    if ($client) { $client.Dispose() }
    if ($appProcess) {
        if (-not $appProcess.HasExited) { $appProcess.Kill(); $appProcess.WaitForExit() }
        $appProcess.Dispose()
    }
    $env:ConnectionStrings__WarehouseDb = $originalConnection
}
