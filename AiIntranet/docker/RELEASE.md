# AI Intranet containers

Use Docker Engine with Compose v2 or Docker Desktop in Linux container mode on x86-64. Extract the release ZIP and open a terminal in the folder containing `images.tar`. Load the web and initialization images once.

```sh
docker load -i images.tar
```

Choose one command or run all three. SQLite is embedded. Docker downloads MySQL 8.4 or PostgreSQL 16 on first use if the selected database image is missing.

| Database | Start | First administrator |
| --- | --- | --- |
| SQLite | `docker compose -f docker-compose.sqlite.yml up -d --wait` | [Open setup](https://localhost:7445/setup) |
| MySQL | `docker compose -f docker-compose.mysql.yml up -d --wait` | [Open setup](https://localhost:7443/setup) |
| PostgreSQL | `docker compose -f docker-compose.postgres.yml up -d --wait` | [Open setup](https://localhost:7444/setup) |

Each stack binds only to localhost and generates its own self-signed certificate. [Trust the local certificate](#trust-the-local-certificate) before opening setup. Complete setup promptly on each instance to claim the first administrator account. The `init` container exits successfully after it creates the keys. Web and database services continue running.

**Use trusted files only.** The local stacks omit ClamAV and explicitly disable upload scanning. Deployments outside these stacks default to requiring a working scanner for uploads.

## Upgrade from v1.0.0.0

Back up your project volumes, including the keys. Review who can upload or edit [document library pages](#document-library-pages) before upgrading. Version 1.0.0.1 enables same-origin scripts for existing and new library HTML in all three local stacks.

Extract the new ZIP to a separate folder. Run the load and start commands above from that folder with the same database, Compose project name and port settings. Compose replaces the containers and reuses the existing volumes. Sign in with your existing account. Keep the old volumes intact and avoid `down -v`.

## Trust the local certificate

Run these commands on the browser machine from the folder containing the Compose files. Use only a local Docker stack you control. For MySQL or PostgreSQL, replace `sqlite` with `mysql` or `postgres` throughout. Include the same `-p` project name if you used one at startup. Only copy the public certificate. Keep `localhost.key` in Docker.

### Windows

In PowerShell, copy the certificate from the running web service and check its subject, expiration and thumbprint.

```powershell
$file = Join-Path $env:TEMP "intranet-sqlite-$([guid]::NewGuid()).cer"
docker compose -f docker-compose.sqlite.yml cp web:/run/intranet/localhost.cer $file
if ($LASTEXITCODE -ne 0) { throw "Certificate copy failed" }
Get-PfxCertificate -FilePath $file | Format-List Subject, Issuer, NotAfter, Thumbprint
```

For your own current `CN=localhost` certificate, [import it for the current Windows user](https://learn.microsoft.com/en-us/powershell/module/pki/import-certificate) and confirm the matching thumbprint if prompted.

```powershell
Import-Certificate -FilePath $file -CertStoreLocation Cert:\CurrentUser\Root
Remove-Item -LiteralPath $file
```

### Linux

For Chrome or Chromium, open the browser once to initialize its profile, then fully close it. On Debian or Ubuntu, run the following as your desktop user. On Fedora, install `nss-tools` with `sudo dnf install nss-tools` in place of the first command.

```sh
sudo apt install libnss3-tools
docker compose -f docker-compose.sqlite.yml cp web:/run/intranet/localhost.crt ./intranet-sqlite.crt
openssl x509 -in ./intranet-sqlite.crt -noout -subject -issuer -dates -fingerprint -sha256
```

Check that the certificate belongs to your local stack and is valid for `localhost`. [Chromium's Linux certificate guide](https://chromium.googlesource.com/chromium/src/+/main/docs/linux/cert_management.md) specifies `P,,` to trust a self-signed server certificate. Use the existing browser database.

```sh
db="$HOME/.local/share/pki/nssdb"
if [ -d "$HOME/.pki/nssdb" ]; then db="$HOME/.pki/nssdb"; fi
certutil -d "sql:$db" -A -t "P,," -n "AI Intranet sqlite" -i ./intranet-sqlite.crt
certutil -d "sql:$db" -L -n "AI Intranet sqlite"
```

For a single command-line request, use `curl --cacert ./intranet-sqlite.crt https://localhost:7445/health/live`. To also trust the verified certificate for clients using the [Debian or Ubuntu system trust store](https://ubuntu.com/server/docs/how-to/security/install-a-root-ca-certificate-in-the-trust-store/), run these optional commands. Browsers with a separate certificate database need their own trust configuration.

```sh
sudo install -m 0644 ./intranet-sqlite.crt /usr/local/share/ca-certificates/intranet-sqlite.crt
sudo update-ca-certificates
curl --fail https://localhost:7445/health/live
```

To undo the system import, remove only `/usr/local/share/ca-certificates/intranet-sqlite.crt` and run `sudo update-ca-certificates --fresh`.

Restart the browser and open the matching setup URL above. Repeat after certificate renewal or volume replacement. Remove the old entry by thumbprint in `certmgr.msc` under **Trusted Root Certification Authorities → Certificates** on Windows, or with `certutil -d "sql:$db" -D -n "AI Intranet sqlite"` on Linux.

## Document library pages

In builds with `LibraryHtml__TrustedSameOrigin=true`, open an HTML file by clicking its name in any document library. Both preview and published pages can run inline JavaScript and CSS, reference same-origin scripts, modules and stylesheets, and call same-origin APIs with `fetch`. **Anyone who can edit these files can run code with a reader's permissions.** Only use this mode with trusted contributors. Set the web service's `LibraryHtml__TrustedSameOrigin` to `"false"` and recreate it to isolate library pages. Generated custom apps use their separate SDK sandbox.

## Ports and persistence

Set `SQLITE_HTTPS_PORT`, `MYSQL_HTTPS_PORT` or `POSTGRES_HTTPS_PORT` before starting to change a port. These stacks reuse the corresponding source trial's project and data by default. To keep an existing installation separate, use a different port and add `-p my-new-project` after `docker compose` on every command for that instance.

To inspect logs or stop a stack, use its matching Compose file.

```sh
docker compose -f docker-compose.sqlite.yml logs --tail 100
docker compose -f docker-compose.sqlite.yml down
```

Keep the extracted files. Start again with the same command and project name to reuse the data. Back up all project volumes together, including the keys. Adding `-v` to `down` deletes the volumes and can permanently destroy access to your data.
