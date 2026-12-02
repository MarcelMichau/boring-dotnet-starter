#!/usr/bin/env bash
# S18: does .gitattributes give scripts/*.cs LF on a Windows checkout with core.autocrlf=true?
# Builds two throwaway repos (with and without the attribute) from the spike files and clones them.
# Usage: eol-check.sh <work dir outside the repo>
set -u
SRC="$(cd "$(dirname "$0")" && pwd)"
W="${1:?work dir}"; rm -rf "$W"; mkdir -p "$W"
for variant in with without; do
  r="$W/origin-$variant"; mkdir -p "$r"
  cp -r "$SRC/scripts" "$SRC/src" "$SRC/Directory.Build.props" "$SRC/Directory.Packages.props" "$SRC/BannedSymbols.txt" "$SRC/global.json" "$r/"
  rm -rf "$r/src/App/bin" "$r/src/App/obj"
  [ $variant = with ] && cp "$SRC/.gitattributes" "$r/"
  ( cd "$r" && git init -q && git add -A && git update-index --chmod=+x scripts/hello.cs \
      && git -c user.name=spike -c user.email=spike@example.invalid commit -qm init )
  git -c core.autocrlf=true clone -q "$r" "$W/clone-$variant"
  printf '%-8s scripts/hello.cs: ' $variant; file "$W/clone-$variant/scripts/hello.cs" | sed 's#^.*: ##'
  printf '%-8s src/App/Program.cs: ' $variant; file "$W/clone-$variant/src/App/Program.cs" | sed 's#^.*: ##'
done
