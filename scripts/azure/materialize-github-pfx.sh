#!/bin/sh
# Decode a base64 PFX secret into a private runtime directory.
# Does not load/decrypt OAuth records or alter a Data Protection ring.
set -eu
if [ "$#" -ne 2 ]; then echo "Certificate materialization requires source and destination." >&2; exit 2; fi
source_file=$1
destination=$2
case "$destination" in /*.pfx) ;; *) echo "Invalid certificate destination." >&2; exit 2 ;; esac
parent=$(dirname -- "$destination")
if [ ! -r "$source_file" ] || [ -L "$parent" ] || [ -L "$destination" ]; then
  echo "Certificate source or destination unavailable." >&2; exit 2
fi
umask 077
mkdir -p -- "$parent"
chmod 700 -- "$parent"
temporary=$(mktemp "$parent/.uninet-pfx-XXXXXX")
trap 'rm -f -- "$temporary"' EXIT HUP INT TERM
if ! base64 -d "$source_file" > "$temporary" 2>/dev/null || [ ! -s "$temporary" ]; then
  echo "Certificate secret encoding is invalid." >&2; exit 2
fi
chmod 600 -- "$temporary"
if [ -e "$destination" ]; then
  if cmp -s "$temporary" "$destination"; then exit 0; fi
  echo "Existing certificate differs; refusing to overwrite." >&2
  exit 2
fi
mv -n -- "$temporary" "$destination"
if ! cmp -s "$temporary" "$destination" 2>/dev/null && [ -e "$temporary" ]; then
  echo "Certificate destination changed concurrently; refusing to overwrite." >&2
  exit 2
fi
