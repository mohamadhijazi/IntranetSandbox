# AI Intranet

The [v1.0.0.1 release](https://github.com/mohamadhijazi/IntranetSandbox/releases/tag/v1.0.0.1) includes prebuilt Linux x86-64 containers for local use with SQLite, MySQL 8.4 and PostgreSQL 16.

Download `AI-Intranet-v1.0.0.1-linux-amd64.zip`, extract it and run these commands from the folder containing `images.tar`. For an existing installation, first review the [upgrade steps](AiIntranet/docker/RELEASE.md#upgrade-from-v1000).

```sh
docker load -i images.tar
docker compose -f docker-compose.sqlite.yml up -d --wait
```

Trust the local certificate below, then open [SQLite setup](https://localhost:7445/setup) and create the first administrator. See the [container guide](AiIntranet/docker/RELEASE.md) for MySQL, PostgreSQL, ports and persistence, or the [application README](AiIntranet/README.md) for features and source builds.

## Trust the localhost certificate

Each stack generates its own certificate. Run these steps from the Compose folder for your own running stack. Replace `sqlite` with `mysql` or `postgres` as needed. Only copy the public certificate. Restart the browser after import and repeat when the certificate changes.

**Windows PowerShell** — Copy the public certificate, verify the subject is `CN=localhost` and check its thumbprint before confirming the import for your account.

```powershell
$file = Join-Path $env:TEMP "intranet-sqlite-$([guid]::NewGuid()).cer"
docker compose -f docker-compose.sqlite.yml cp web:/run/intranet/localhost.cer $file
if ($LASTEXITCODE -ne 0) { throw "Certificate copy failed" }
Get-PfxCertificate -FilePath $file | Format-List Subject, Issuer, NotAfter, Thumbprint
Import-Certificate -FilePath $file -CertStoreLocation Cert:\CurrentUser\Root
Remove-Item -LiteralPath $file
```

**Linux with Chrome or Chromium** — Start and close the browser once. On Debian or Ubuntu, install the NSS tools, check the certificate and trust it for your browser user.

```sh
sudo apt install libnss3-tools
docker compose -f docker-compose.sqlite.yml cp web:/run/intranet/localhost.crt ./intranet-sqlite.crt
openssl x509 -in ./intranet-sqlite.crt -noout -subject -issuer -dates -fingerprint -sha256
db="$HOME/.local/share/pki/nssdb"
if [ -d "$HOME/.pki/nssdb" ]; then db="$HOME/.pki/nssdb"; fi
certutil -d "sql:$db" -A -t "P,," -n "AI Intranet sqlite" -i ./intranet-sqlite.crt
```

See the [certificate guide](AiIntranet/docker/RELEASE.md#trust-the-local-certificate) for verification, Fedora and removal steps.

## Run HTML in a document library

Starting with v1.0.0.1, [standalone HTML pages](AiIntranet/README.md#document-library-html) in any library can run inline and linked JavaScript and CSS and use same-origin `fetch` as the signed-in viewer. The local stacks enable this by default. Only grant upload and edit access to trusted contributors when this feature is on.

## Build and verify a release

With PowerShell 7.4+, Git, and Docker Compose v2, run these commands from the repository root. The build packages the committed `HEAD` using the version in `AiIntranet/Directory.Build.props`. Use a fresh output directory for each build of the same version.

```powershell
./AiIntranet/docker/New-Release.ps1
./AiIntranet/docker/Test-Release.ps1 ./AiIntranet/temp/releases/AI-Intranet-v1.0.0.1-linux-amd64.zip
```

The test verifies the checksum, loads the images and exercises setup, persistence and login in temporary Compose projects for all three databases.
