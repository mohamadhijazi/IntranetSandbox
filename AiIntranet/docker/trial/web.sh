#!/bin/sh
set -eu
keys=/run/intranet
SECRETS_MASTER_KEY=$(cat "$keys/master")
TEMPLATE_SIGNING_KEY=$(cat "$keys/templates")
export SECRETS_MASTER_KEY TEMPLATE_SIGNING_KEY

case "$Database__Provider" in
    MySql)
        password=$(cat "$keys/db-password")
        Database__CoreConnectionString="Server=db;Port=3306;Database=intranet;User ID=intranet;Password=$password;SslMode=VerifyFull;SslCa=$keys/db-ca.crt"
        ;;
    Postgres)
        password=$(cat "$keys/db-password")
        Database__CoreConnectionString="Host=db;Port=5432;Database=intranet;Username=intranet;Password=$password;SSL Mode=VerifyFull;Root Certificate=$keys/db-ca.crt"
        ;;
    Sqlite)
        Database__CoreConnectionString="Data Source=/var/lib/intranet/core.db;Mode=ReadWriteCreate;Foreign Keys=True;Default Timeout=30"
        ;;
    *) echo "Unknown trial database provider" >&2; exit 1 ;;
esac
export Database__CoreConnectionString
exec dotnet Intranet.Web.dll
