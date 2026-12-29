[CmdletBinding()]
param(
    [ValidateSet('mysql','postgres','sqlite','all')]
    [string] $Database = 'all',
    [ValidateSet('Start','Stop','Build','Status','Logs')]
    [string] $Action = 'Start',
    [switch] $TrustLocalCertificate
)

$ErrorActionPreference = 'Stop'
if ($TrustLocalCertificate -and ($Action -ne 'Start' -or $env:OS -ne 'Windows_NT')) {
    throw '-TrustLocalCertificate requires Start on Windows.'
}

function Invoke-TrialCompose {
    param([string] $Provider, [string[]] $Arguments)
    $definition = Join-Path $PSScriptRoot "docker-compose.$Provider.yml"
    docker compose -p "ai-intranet-$Provider" -f $definition @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Docker Compose failed for $Provider. See docker\Trial.ps1 $Provider Logs." }
}

function Import-TrialCertificate {
    param([string] $Provider)
    $file = Join-Path ([IO.Path]::GetTempPath()) ("intranet-" + [guid]::NewGuid().ToString('N') + ".cer")
    try {
        Invoke-TrialCompose $Provider @('cp', 'web:/run/intranet/localhost.cer', $file)
        $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($file)
        $constraints = $cert.Extensions['2.5.29.19']
        if ($cert.Subject -ne 'CN=localhost' -or $cert.Issuer -ne $cert.Subject -or
            !$constraints -or $constraints.CertificateAuthority -or $cert.HasPrivateKey -or
            $cert.NotAfter -le (Get-Date)) {
            throw "Unexpected certificate for $Provider."
        }
        $location = "Cert:\CurrentUser\Root\$($cert.Thumbprint)"
        if (!(Test-Path -LiteralPath $location)) {
            Import-Certificate -FilePath $file -CertStoreLocation 'Cert:\CurrentUser\Root' | Out-Null
        }
        Write-Host "$Provider certificate $location"
    }
    finally {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
}

$providers = @($Database.ToLowerInvariant())
if ($Database -eq 'all') { $providers = @('mysql','postgres','sqlite') }

# Both images are identical across providers. Build once even when starting all three.
if ($Action -in 'Build','Start') {
    Invoke-TrialCompose $providers[0] @('build','init','web')
}
foreach ($provider in $providers) {
    switch ($Action) {
        'Start' {
            Invoke-TrialCompose $provider @('up','--detach','--no-build','--wait','--wait-timeout','240')
            if ($TrustLocalCertificate) { Import-TrialCertificate $provider }
            $binding = Invoke-TrialCompose $provider @('port','web','8443')
            $port = ($binding -split ':')[-1]
            Write-Host "$provider  https://localhost:$port/setup"
        }
        'Stop'   { Invoke-TrialCompose $provider @('down') }
        'Status' { Invoke-TrialCompose $provider @('ps','--all') }
        'Logs'   { Invoke-TrialCompose $provider @('logs','--tail','100') }
    }
}
