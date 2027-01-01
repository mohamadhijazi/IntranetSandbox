#requires -Version 7.4
# Build only committed files. Local databases, secrets and untracked files must stay out of the images.
[CmdletBinding()]
param([string] $OutputDirectory = (Join-Path $PSScriptRoot '../temp/releases'))

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    $revision = git -C $PSScriptRoot rev-parse HEAD
    git -C "$PSScriptRoot/../.." archive --format=zip -o "$work/source.zip" "${revision}:AiIntranet" Directory.Build.props src migrations docker
    Expand-Archive "$work/source.zip" "$work/source"
    $source = "$work/source"
    $version = ([xml](Get-Content "$source/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Expected a four-part version in Directory.Build.props.' }
    $name = "AI-Intranet-v$version-linux-amd64"
    $bundle = "$work/$name"
    New-Item -ItemType Directory -Path "$bundle/trial" | Out-Null

    # Reuse the same services as Trial.ps1, with versioned images and no build contexts.
    $common = docker compose -f "$source/docker/trial/common.yml" config --no-consistency --no-normalize --format json |
        ConvertFrom-Json -AsHashtable
    $images = foreach ($service in 'init','web') {
        $spec = $common.services[$service]
        $spec.image = "ai-intranet-${service}:v$version"
        docker build --platform linux/amd64 --target $spec.build.target -f "$source/docker/Dockerfile.web" `
            --label "org.opencontainers.image.version=$version" --label "org.opencontainers.image.revision=$revision" `
            --label org.opencontainers.image.source=https://github.com/mohamadhijazi/IntranetSandbox `
            -t $spec.image $source | Out-Host
        $spec.Remove('build')
        $spec.image
    }
    @{ services = $common.services } | ConvertTo-Json -Depth 20 | Set-Content "$bundle/trial/common.yml"
    Copy-Item "$source/docker/trial/postgres.sql" "$bundle/trial"
    Copy-Item "$source/docker/RELEASE.md" "$bundle/README.md"
    foreach ($provider in 'sqlite','mysql','postgres') {
        $file = "docker-compose.$provider.yml"
        Copy-Item "$source/docker/$file" $bundle
        docker compose -f "$bundle/$file" config --quiet
    }
    docker image save --output "$bundle/images.tar" @images
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $zip = Join-Path $OutputDirectory "$name.zip"
    Compress-Archive $bundle $zip -CompressionLevel Fastest
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name.zip" | Set-Content "$zip.sha256" -Encoding ascii
    Get-Item $zip, "$zip.sha256"
}
finally {
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
