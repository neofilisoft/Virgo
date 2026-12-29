#!/usr/bin/env bash
# Writes a machine readable report of the Linux native toolchain available inside WSL.
set -u
REPORT="$1"
{
  echo "arch=$(uname -m)"
  echo "kernel=$(uname -r)"
  for t in g++ c++ gcc cc make ninja cmake strip; do
    if command -v "$t" >/dev/null 2>&1; then
      echo "$t=$(command -v "$t")"
    else
      echo "$t=MISSING"
    fi
  done
  if command -v g++ >/dev/null 2>&1; then
    echo "gxx_version=$(g++ -dumpfullversion 2>/dev/null || g++ -dumpversion)"
  fi
} > "$REPORT" 2>&1
