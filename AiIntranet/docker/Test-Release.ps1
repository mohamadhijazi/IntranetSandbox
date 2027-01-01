#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Archive)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ((Get-FileHash $Archive).Hash -ne ((Get-Content "$Archive.sha256" -Raw) -split '\s+')[0]) {
    throw 'Release checksum mismatch.'
}

$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    Expand-Archive $Archive $work.FullName
    $bundle = (Get-Item "$work/*/images.tar").DirectoryName
    docker load -i "$bundle/images.tar"

    foreach ($provider in 'sqlite','mysql','postgres') {
        $project = "smoke-$provider-$($work.Name)"
        $compose = @('compose','-p',$project,'-f',"$bundle/docker-compose.$provider.yml")
        $variable = $provider.ToUpperInvariant() + '_HTTPS_PORT'
        $previous = [Environment]::GetEnvironmentVariable($variable)
        try {
            [Environment]::SetEnvironmentVariable($variable, '0')
            $start = @('up','-d','--no-build','--wait','--wait-timeout','240')
            docker @compose @start
            $port = (docker @compose port web 8443).Split(':')[-1]
            $url = "https://localhost:$port"
            # Only this temporary loopback stack uses its own self-signed certificate.
            $local = @{ SkipCertificateCheck = $true; NoProxy = $true; TimeoutSec = 30; MaximumRedirection = 0 }
            $status = Invoke-RestMethod @local "$url/api/v1/setup/status"
            if (!$status.configured -or $status.provider -ne $provider -or $status.step -ne 'configure-authentication') {
                throw "Unexpected initial setup state for $provider."
            }
            $body = @{ userName = 'release-test'; password = [guid]::NewGuid().ToString('N') } | ConvertTo-Json
            $admin = Invoke-RestMethod @local "$url/api/v1/setup/admin" -Method Post -ContentType 'application/json' `
                -Body $body -Headers @{ 'X-Setup-Token' = $status.setupToken }
            if (!$admin.created) { throw "Could not create administrator on $provider." }

            docker @compose down
            docker @compose @start
            $port = (docker @compose port web 8443).Split(':')[-1]
            $url = "https://localhost:$port"
            $csrf = Invoke-RestMethod @local "$url/auth/csrf" -SessionVariable session
            Invoke-RestMethod @local "$url/auth/login" -WebSession $session -Method Post -ContentType 'application/json' `
                -Body $body -Headers @{ 'X-CSRF-Token' = $csrf.requestToken } | Out-Null
            $me = Invoke-RestMethod @local "$url/api/v1/auth/me" -WebSession $session
            if (!$me.authenticated -or $me.name -ne 'release-test' -or $me.roles -notcontains 'GlobalAdmin') {
                throw "Administrator login failed for $provider."
            }
            Write-Host "$provider passed setup, restart and administrator login."
        }
        finally {
            [Environment]::SetEnvironmentVariable($variable, $previous)
            docker @compose down --volumes
        }
    }
}
finally {
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
