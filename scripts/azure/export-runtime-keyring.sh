#!/bin/sh
# Only run after explicit key-material export approval. No remote filesystem writes.
set -eu
ring=/home/app/.aspnet/DataProtection-Keys
[ -d "$ring" ] && [ ! -L "$ring" ] || exit 20
listing=$(find "$ring" -mindepth 1 -maxdepth 1 -printf 'RING_FILE|%f|%s|%T@|%y\n' | sort)
actual_listing=$(printf '%s' "$listing" | sha256sum | cut -d ' ' -f 1)
[ "$actual_listing" = "$expected_listing" ] || exit 25
set --
keys=0
for file in "$ring"/key-*.xml "$ring"/revocation-*.xml; do
    [ -e "$file" ] || continue
    [ -f "$file" ] && [ ! -L "$file" ] && [ -r "$file" ] || exit 21
    name=${file##*/}
    printf '%s\n' "$name" | grep -Eq '^(key-[0-9a-fA-F-]{36}|revocation-[A-Za-z0-9-]+)\.xml$' || exit 22
    case "$name" in key-*) keys=$((keys+1));; esac
    set -- "$@" "$name"
done
# Reviewed scope is the currently observed one-key ring. Drift requires a new review.
[ "$keys" -eq 1 ] && [ "$#" -le 20 ] || exit 23
printf 'BACKUP_BEGIN\n'
tar -C "$ring" -cf - -- "$@" | base64
# Recheck after reading files; a changed listing prevents a complete accepted frame.
listing=$(find "$ring" -mindepth 1 -maxdepth 1 -printf 'RING_FILE|%f|%s|%T@|%y\n' | sort)
actual_listing=$(printf '%s' "$listing" | sha256sum | cut -d ' ' -f 1)
[ "$actual_listing" = "$expected_listing" ] || exit 26
printf 'BACKUP_END\nUNINET_METADATA_DONE\n'
