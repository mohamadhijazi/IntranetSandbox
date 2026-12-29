#!/bin/sh
# This container has no network. Only public certificates leave their service volumes.
set -eu
umask 077
app=/keys/web
db=/keys/db

generate() {
    if [ ! -s "$1" ]; then
        openssl rand "$2" 32 > "$1.tmp"
        mv "$1.tmp" "$1"
    fi
}

generate "$app/master" -base64
generate "$app/templates" -base64

# A dedicated localhost leaf keeps the host's own development key out of Docker.
if [ ! -s "$app/localhost.key" ] || ! openssl x509 -checkend 86400 -noout -in "$app/localhost.crt" >/dev/null 2>&1; then
    openssl req -x509 -newkey rsa:2048 -nodes -days 365 -subj "/CN=localhost" \
        -addext 'subjectAltName=DNS:localhost,IP:127.0.0.1,IP:::1' \
        -addext 'basicConstraints=critical,CA:FALSE' -addext 'extendedKeyUsage=serverAuth' \
        -keyout "$app/localhost.key" -out "$app/localhost.crt"
fi
openssl x509 -in "$app/localhost.crt" -outform DER -out "$app/localhost.cer"

if [ -d "$db" ]; then
    generate "$db/admin-password" -hex
    generate "$db/app-password" -hex
    cp "$db/app-password" "$app/db-password"

    # Both server images use the service name "db". Only the public CA goes to Kestrel.
    if [ ! -s "$db/server.key" ] || [ ! -s "$db/ca.crt" ] ||
        ! openssl x509 -checkend 86400 -noout -in "$db/server.crt" >/dev/null 2>&1; then
        openssl req -x509 -newkey rsa:2048 -nodes -days 1825 -subj "/CN=Intranet trial database CA" \
            -addext 'basicConstraints=critical,CA:TRUE' -addext 'keyUsage=critical,keyCertSign,cRLSign' \
            -keyout /tmp/ca.key -out "$db/ca.crt"
        openssl req -newkey rsa:2048 -nodes -subj "/CN=db" \
            -keyout "$db/server.key" -out /tmp/db.csr
        printf '%s\n' 'subjectAltName=DNS:db' 'basicConstraints=critical,CA:FALSE' \
            'extendedKeyUsage=serverAuth' > /tmp/server.ext
        openssl x509 -req -in /tmp/db.csr -CA "$db/ca.crt" -CAkey /tmp/ca.key \
            -days 730 -extfile /tmp/server.ext -out "$db/server.crt"
    fi
    cp "$db/ca.crt" "$app/db-ca.crt"
    # The Debian PostgreSQL and Oracle Linux MySQL images run their servers as uid 999.
    chown -R 999:999 "$db"
    chmod 700 "$db"
    chmod 600 "$db"/*
fi

chown -R 10001:10001 "$app"
chmod 700 "$app"
chmod 600 "$app"/*
