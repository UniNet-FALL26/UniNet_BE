#!/bin/sh
# READ ONLY. Never cat a key file, environment dump, certificate or appsettings file.
# Output is limited to UID, known path settings, key IDs and encryption presence.
set -f
printf 'UID|%s\n' "$(id -u)"
printf 'GID|%s\n' "$(id -g)"
for name in HOME XDG_DATA_HOME GitHub__KeyRingPath AssessorOnboarding__KeyRingPath; do
    value=$(printenv "$name" 2>/dev/null || true)
    [ -z "$value" ] || printf 'PATH|%s|%s\n' "$name" "$value"
done
printf 'SEARCH|CANDIDATES_ONLY_NOT_PROVIDER_PROOF\n'
# Bounded filesystem discovery, not a claim that every possible custom ring is covered.
find /app /root /home /mnt /var/lib /tmp -maxdepth 8 -type f -name 'key-*.xml' 2>/dev/null |
head -n 200 |
while IFS= read -r file; do
    [ -r "$file" ] || continue
    key_id=$(sed -n 's/.*<key id="\([0-9a-fA-F-]*\)".*/\1/p' "$file")
    if [ -z "$key_id" ]; then printf 'INVALID_KEY_METADATA\n'; continue; fi
    encrypted=no
    grep -Eq '<encryptedSecret|<EncryptedData' "$file" && encrypted=yes
    printf 'KEY|%s|%s|%s\n' "$key_id" "$encrypted" "$file"
done
# Exact default-ring entry metadata for approved backup drift detection. No file contents.
ring=/home/app/.aspnet/DataProtection-Keys
[ -d "$ring" ] && [ ! -L "$ring" ] || exit 24
find "$ring" -mindepth 1 -maxdepth 1 -printf 'RING_FILE|%f|%s|%T@|%y\n' | sort
printf 'UNINET_METADATA_DONE\n'
