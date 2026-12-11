#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# Install Orpheon on an Xbox Dev Mode console via Device Portal.
# Run on a machine that can reach the console (same LAN).
set -euo pipefail

usage() {
  cat <<'EOF'
Usage:
  PORTAL_USER=a PORTAL_PASS=a ./xbox/install-xbox-appx.sh \
    https://192.168.1.19:11443 \
    /path/to/Orpheon.Xbox_*.appx

Optional env:
  SKIP_DEPS=1   skip Dependencies/x64 next to the APPX
EOF
}

if [[ $# -lt 2 ]]; then
  usage
  exit 1
fi

PORTAL="${1%/}"
APPX="$2"
USER_NAME="${PORTAL_USER:-}"
PASS="${PORTAL_PASS:-}"

if [[ -z "$USER_NAME" || -z "$PASS" ]]; then
  echo "Set PORTAL_USER and PORTAL_PASS." >&2
  exit 1
fi
if [[ ! -f "$APPX" ]]; then
  echo "APPX not found: $APPX" >&2
  exit 1
fi

FORM=(-F "file=@${APPX}")
if [[ "${SKIP_DEPS:-0}" != "1" ]]; then
  DEP_DIR="$(dirname "$APPX")/Dependencies/x64"
  if [[ -d "$DEP_DIR" ]]; then
    while IFS= read -r -d '' dep; do
      FORM+=(-F "file=@${dep}")
    done < <(find "$DEP_DIR" -maxdepth 1 -type f -name '*.appx' -print0 | sort -z)
  fi
fi

PACKAGE_NAME="$(basename "$APPX")"
echo "Portal: $PORTAL"
echo "Uploading $PACKAGE_NAME (+ deps if present)…"
curl -k -sS -u "${USER_NAME}:${PASS}" \
  -X POST "${PORTAL}/api/app/packagemanager/package?package=$(python3 -c 'import urllib.parse,sys; print(urllib.parse.quote(sys.argv[1]))' "$PACKAGE_NAME")" \
  "${FORM[@]}"
echo
echo "Done. Launch Orpheon from Dev Home on the console."
