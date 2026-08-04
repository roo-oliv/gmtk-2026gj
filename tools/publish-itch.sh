#!/usr/bin/env bash
#
# publish-itch.sh — build, verify and push this game's itch.io uploads.
#
# Channels:
#   html5        the KNI/BlazorGL web head, played in the browser
#   osx-arm64    macOS .app bundle, Apple Silicon
#   osx-x64      macOS .app bundle, Intel
#
# Package (local and reversible — touches nothing outside the repo):
#   tools/publish-itch.sh                      # every channel
#   tools/publish-itch.sh --only web
#   tools/publish-itch.sh --only mac
#   tools/publish-itch.sh --only web --serve    # + boot the web build at an itch-like subpath
#   tools/publish-itch.sh --only web --zip      # + a zip for manual dashboard upload
#
# Publish (outward-facing, so it is opt-in):
#   tools/publish-itch.sh --push --target roooliv/witch-v-necromancer
#
# Each channel is verified before it can be pushed, because every failure mode below produces a
# BUILD THAT SUCCEEDS and an upload that does not run:
#
#   web  * <base href> must be RELATIVE. itch serves from html-classic.itch.zone/html/<build-id>/,
#          so "/" points the Blazor loader at the CDN root and every _framework/ fetch 404s.
#        * index.html must sit at the upload root — itch opens <root>/index.html and nothing else.
#        * Content/ must hold real assets. The KNI content build is a separate MSBuild path from the
#          C# compile; it can no-op while the build reports success, and the game then boots and
#          throws on its first Load<Texture2D>.
#        * The nkast.Wasm.* JS interop shims are hand-versioned in index.html and hard-coupled to the
#          restored package version; a bump 404s them at runtime with no build-time warning.
#   mac  * The bundle must be Contents/MacOS/<CFBundleExecutable> with the exec bit intact, or macOS
#          reports a damaged application.
#        * A bundle launches with CWD=/, so anything resolving content relative to the working
#          directory dies. This game resolves from AppDomain.BaseDirectory only (verified), which is
#          Contents/MacOS — where the publish output and its Content/ go.
#
# PIPEFAIL HAZARD, learned the hard way: with `pipefail`, a consumer that exits early (grep -q, head -n)
# closes the pipe, the producer dies of SIGPIPE (exit 141), and the whole pipeline reports failure — so a
# passing check reads as a failing one. This script's signature check did exactly that: it aborted a
# perfectly signed build with "not signed", and the same command run by hand (no pipefail) passed, which
# sent the diagnosis chasing codesign's bundle behaviour instead. Verify by CAPTURING output into a
# variable and matching it, or with a single process that reads the file itself.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

WEB_PROJECT="Gmtk2026.Web"
DESKTOP_PROJECT="Gmtk2026.Desktop"
WEB_PUBLISH="$WEB_PROJECT/bin/Release/net8.0/publish/wwwroot"
STAGE_ROOT="artifacts/itch"

APP_NAME="Witch v Necromancer"
BUNDLE_ID="io.itch.roooliv.witch-v-necromancer"
EXECUTABLE="Gmtk2026.Desktop"
MAC_RIDS=("osx-arm64" "osx-x64")

TARGET="${ITCH_TARGET:-}"
BUTLER="${BUTLER:-butler}"
ONLY=""
SKIP_BUILD=0
DO_PUSH=0
DO_ZIP=0
DO_SERVE=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --only)       ONLY="$2"; shift 2 ;;
    --target)     TARGET="$2"; shift 2 ;;
    --butler)     BUTLER="$2"; shift 2 ;;
    --skip-build) SKIP_BUILD=1; shift ;;
    --push)       DO_PUSH=1; shift ;;
    --zip)        DO_ZIP=1; shift ;;
    --serve)      DO_SERVE=1; shift ;;
    -h|--help)    sed -n '2,40p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

[[ -z "$ONLY" || "$ONLY" == "web" || "$ONLY" == "mac" ]] || { echo "--only takes web|mac" >&2; exit 2; }
do_web=1; do_mac=1
[[ "$ONLY" == "mac" ]] && do_web=0
[[ "$ONLY" == "web" ]] && do_mac=0

say()  { printf '\n\033[1m==> %s\033[0m\n' "$*"; }
note() { printf '    %s\n' "$*"; }
die()  { printf '\n\033[1;31mFAIL: %s\033[0m\n' "$*" >&2; exit 1; }

PUSHED_CHANNELS=()

# A build label that ties an itch build back to a commit. A dirty tree is marked as such: "it worked
# on the build page" is worth nothing if you cannot tell which tree produced it.
version_label() {
  local sha dirty
  sha=$(git rev-parse --short HEAD)
  dirty=$([[ -n "$(git status --porcelain)" ]] && echo "-dirty" || echo "")
  echo "0.1.0+${sha}${dirty}"
}

push_channel() {                                  # push_channel <dir> <channel>
  local dir="$1" channel="$2" version
  version=$(version_label)
  say "Pushing $dir -> $TARGET:$channel (userversion $version)"
  "$BUTLER" push "$dir" "$TARGET:$channel" --userversion "$version"
  PUSHED_CHANNELS+=("$channel")
}

# ============================================================================ web
stage_web() {
  local stage="$STAGE_ROOT/html5"

  if [[ $SKIP_BUILD -eq 0 ]]; then
    say "Building $WEB_PROJECT (Release, web backend)"
    # MonoDreamsPlatform must be GLOBAL (-p:) so it reaches restore through the project graph — see
    # Gmtk2026.Web.csproj. Build the desktop head at least once first: the web content build borrows
    # native FreeImage/freetype from the cached dotnet-mgcb tool.
    dotnet publish "$WEB_PROJECT" -c Release -p:MonoDreamsPlatform=web
  fi
  [[ -d "$WEB_PUBLISH" ]] || die "no web publish output at $WEB_PUBLISH — drop --skip-build"

  say "Staging web -> $stage"
  rm -rf "$stage"; mkdir -p "$stage"
  cp -a "$WEB_PUBLISH/." "$stage/"          # trailing /. so index.html lands at the stage ROOT

  # Blazor emits pre-compressed copies for servers that negotiate Content-Encoding. itch does not, so
  # the loader fetches the plain files and these are dead weight — a THIRD of the upload, downloaded
  # by nobody. web.config is IIS hosting config, meaningless here.
  local pruned
  pruned=$(find "$stage" -type f \( -name '*.br' -o -name '*.gz' \) | wc -l | tr -d ' ')
  find "$stage" -type f \( -name '*.br' -o -name '*.gz' \) -delete
  rm -f "$stage/web.config"
  note "pruned $pruned pre-compressed file(s) + web.config"

  say "Verifying web upload"
  [[ -f "$stage/index.html" ]] || die "index.html is not at the upload root"

  local base_href
  # One awk over the file rather than grep|head|sed: `head -1` closes the pipe on the first match and
  # SIGPIPEs grep, which `set -o pipefail` then reports as a failure (see the note at the top).
  base_href=$(awk 'match($0, /<base href="[^"]*"/) {
      s = substr($0, RSTART, RLENGTH); sub(/.*href="/, "", s); sub(/"$/, "", s); print s; exit }' \
    "$stage/index.html")
  [[ -n "$base_href" ]] || die "no <base href> in index.html — Blazor cannot resolve _framework/"
  [[ "$base_href" != /* ]] || die "<base href=\"$base_href\"> is ABSOLUTE. itch serves from a subpath, so
      every _framework/ fetch will 404 and the game will never boot. Use \"./\" in
      $WEB_PROJECT/wwwroot/index.html."
  note "base href      $base_href (relative — resolves under itch's /html/<id>/ subpath)"

  [[ -f "$stage/_framework/blazor.boot.json" ]] || die "_framework/blazor.boot.json missing"
  [[ -f "$stage/_framework/dotnet.native.wasm" ]] || die "_framework/dotnet.native.wasm missing"

  local content_files
  content_files=$(find "$stage/Content" -type f 2>/dev/null | wc -l | tr -d ' ')
  [[ "$content_files" -gt 10 ]] || die "Content/ has only $content_files file(s) — the KNI content build
      did not run. The game will boot and then throw on its first asset load."
  note "content        $content_files built asset(s)"

  local missing=0 shim
  while read -r shim; do
    [[ -f "$stage/$shim" ]] || { note "MISSING interop shim: $shim"; missing=$((missing + 1)); }
  done < <(grep -o '_content/[^"]*\.js' "$stage/index.html")
  [[ $missing -eq 0 ]] || die "$missing interop shim(s) referenced by index.html are absent. The
      nkast.Wasm.* version in index.html's script srcs no longer matches the restored packages."
  note "interop shims  all present"
  note "upload         $(find "$stage" -type f | wc -l | tr -d ' ') files, $(du -sh "$stage" | cut -f1 | tr -d ' ')"

  if [[ $DO_ZIP -eq 1 ]]; then
    say "Zipping web build for manual upload"
    local zip_path="$STAGE_ROOT/gmtk2026-html5.zip"
    rm -f "$zip_path"
    ( cd "$stage" && zip -qr "$REPO_ROOT/$zip_path" . )   # from INSIDE, so index.html is at the zip root
    note "$zip_path ($(du -h "$zip_path" | cut -f1 | tr -d ' '))"
  fi

  if [[ $DO_SERVE -eq 1 ]]; then
    say "Local smoke test"
    exec python3 tools/serve-web-build.py "$stage"
  fi
}

# ============================================================================ mac
stage_mac() {                                     # stage_mac <rid>
  local rid="$1"
  local publish="artifacts/mac/$rid"
  local stage="$STAGE_ROOT/$rid"
  local app="$stage/$APP_NAME.app"
  local min_os
  [[ "$rid" == "osx-arm64" ]] && min_os="11.0" || min_os="10.15"

  if [[ $SKIP_BUILD -eq 0 ]]; then
    say "Building $DESKTOP_PROJECT ($rid, self-contained)"
    rm -rf "$publish"
    dotnet publish "$DESKTOP_PROJECT" -c Release -r "$rid" --self-contained true -o "$publish"
  fi
  [[ -x "$publish/$EXECUTABLE" ]] || die "no $rid publish output at $publish — drop --skip-build"

  # Ad-hoc sign the executable BEFORE it goes into the bundle, and never with --deep.
  #
  # Apple Silicon refuses to execute an unsigned arm64 binary at all, so this is load-bearing on
  # osx-arm64 (x86_64 will run unsigned, but both are signed for consistency). The ordering is the
  # subtle part: codesign inspects the PATH it is given, and a target inside .app/Contents/MacOS makes
  # it adopt the whole bundle as the signing subject and walk everything beside the executable. Both
  # things it then finds there are fatal to it —
  #   * the raw art tree, where an animation is a DIRECTORY WITH AN EXTENSION ("Chest Open.anim", see
  #     Content/Art/MANIFEST.md), which it reads as a malformed nested bundle:
  #     "bundle format unrecognized, invalid, or unsuitable"
  #   * the managed assemblies, which are not Mach-O: "code object is not signed at all ... System.IO.dll"
  # Both have to live beside the executable, because the game resolves assets from BaseDirectory. So
  # sign in the plain publish directory, where the binary is just a lone Mach-O, and let cp -a carry the
  # signature in (it is embedded in the binary, so copying preserves it).
  #
  # This does NOT avoid the Gatekeeper prompt on a downloaded build — that needs a Developer ID and
  # notarisation. It makes the app launchable once the user allows it.
  local signed=0
  if command -v codesign >/dev/null 2>&1; then
    codesign --force --sign - "$publish/$EXECUTABLE" >/dev/null 2>&1 \
      || die "codesign failed on $publish/$EXECUTABLE — an arm64 build will not launch at all"
    # Verify HERE, on the lone Mach-O, where codesign has no bundle to interpret. Asking it about the
    # copy inside .app/Contents/MacOS instead makes it adopt the BUNDLE as its subject (it reports
    # "Format=app bundle"), and it then walks the raw art tree beside the executable — the same
    # ambiguity that makes --deep unusable here. That check failed spuriously on a correctly signed
    # build; this one cannot, because there is nothing around the file to misread.
    # Captured into a variable, NOT piped into grep -q. See the pipefail note at the top of this script:
    # `codesign -dv … | grep -q …` fails spuriously under `set -o pipefail`.
    local signature
    signature=$(codesign -dv "$publish/$EXECUTABLE" 2>&1) || true
    [[ "$signature" == *"Signature=adhoc"* ]] \
      || die "codesign reported success but $publish/$EXECUTABLE is not signed"
    signed=1
  else
    note "codesign unavailable — skipping ad-hoc signature"
  fi

  say "Bundling $rid -> $app"
  rm -rf "$stage"; mkdir -p "$app/Contents/MacOS"
  cp -a "$publish/." "$app/Contents/MacOS/"
  find "$app" -name '*.pdb' -delete

  # NSHighResolutionCapable is not cosmetic here: without it macOS runs the app at 1x and upscales the
  # whole window, which softens every pixel in a game whose entire look is exact integer pixel scaling.
  cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>                  <string>$APP_NAME</string>
    <key>CFBundleDisplayName</key>           <string>$APP_NAME</string>
    <key>CFBundleIdentifier</key>            <string>$BUNDLE_ID</string>
    <key>CFBundleExecutable</key>            <string>$EXECUTABLE</string>
    <key>CFBundlePackageType</key>           <string>APPL</string>
    <key>CFBundleShortVersionString</key>    <string>0.1.0</string>
    <key>CFBundleVersion</key>               <string>0.1.0</string>
    <key>LSMinimumSystemVersion</key>        <string>$min_os</string>
    <key>LSApplicationCategoryType</key>     <string>public.app-category.games</string>
    <key>NSHighResolutionCapable</key>       <true/>
</dict>
</plist>
PLIST

  say "Verifying $rid bundle"
  [[ -f "$app/Contents/Info.plist" ]] || die "Info.plist missing"
  [[ -x "$app/Contents/MacOS/$EXECUTABLE" ]] || die "Contents/MacOS/$EXECUTABLE missing or not executable"
  local arch_line
  arch_line=$(file -b "$app/Contents/MacOS/$EXECUTABLE")
  case "$rid:$arch_line" in
    osx-arm64:*arm64*) ;;
    osx-x64:*x86_64*)  ;;
    *) die "$EXECUTABLE is '$arch_line', which does not match $rid" ;;
  esac
  note "executable     $arch_line"
  if [[ $signed -eq 1 ]]; then
    # "Did the signature survive the copy?" asked as an exact byte comparison against the file we just
    # verified, rather than by re-interrogating codesign inside a bundle. A signature is embedded in the
    # Mach-O, so identical bytes IS a preserved signature — and cmp cannot be confused by the .app around it.
    cmp -s "$publish/$EXECUTABLE" "$app/Contents/MacOS/$EXECUTABLE" \
      || die "the bundled executable differs from the signed one — cp did not carry the signature in"
    note "signature      adhoc (verified pre-copy, bytes identical after)"
  fi
  local xnb
  xnb=$(find "$app/Contents/MacOS/Content" -name '*.xnb' 2>/dev/null | wc -l | tr -d ' ')
  [[ "$xnb" -gt 10 ]] || die "only $xnb .xnb in the bundle — the MGCB content build did not run"
  note "content        $xnb built asset(s) + raw art for file: keys"
  note "bundle         $(du -sh "$stage" | cut -f1 | tr -d ' ')"
}

# ==================================================================== music preflight
# The licensed .ogg masters are gitignored (Content/ATTRIBUTION.md), and the content build stands
# tools/placeholder-track.ogg — 2s of silence — in for any that is absent so a fresh clone can build at
# all (Content/MusicPlaceholders.targets). That substitution is exactly the kind of failure this script
# exists to catch: the build SUCCEEDS, the upload works, and the game is mute. The build's GMTK0001
# warning says so, but a warning scrolls past in a wall of MSBuild output and a push does not.
#
# Checked BEFORE any build, so it costs seconds rather than a full three-channel package. Expected
# tracks come from Content.mgcb's own `#begin Music/` blocks — the same source the substitution reads,
# so a track added to the game cannot be missed here.
assert_real_music() {
  local manifest="Gmtk2026.Core/Content/Content.mgcb"
  local placeholder="tools/placeholder-track.ogg"
  local placeholder_hash="" track path missing=() silent=()

  [[ -f "$placeholder" ]] && placeholder_hash=$(shasum -a 256 "$placeholder" | cut -d' ' -f1)

  while read -r track; do
    path="Gmtk2026.Core/Content/$track"
    if [[ ! -f "$path" ]]; then
      missing+=("$track")
    elif [[ -n "$placeholder_hash" && "$(shasum -a 256 "$path" | cut -d' ' -f1)" == "$placeholder_hash" ]]; then
      silent+=("$track")
    fi
  done < <(sed -n 's|^#begin \(Music/.*\)$|\1|p' "$manifest")

  if [[ ${#missing[@]} -gt 0 || ${#silent[@]} -gt 0 ]]; then
    die "the music in this tree is not shippable.
    ${#silent[@]} silent placeholder(s): ${silent[*]:-none}
    ${#missing[@]} absent (the build would substitute silence): ${missing[*]:-none}
    Restore the real tracks with tools/clip-music.py — Content/ATTRIBUTION.md records the master and
    the exact arguments for each one. A build with these in it is mute, and nothing downstream says so."
  fi
  note "music          $(sed -n 's|^#begin Music/||p' "$manifest" | wc -l | tr -d ' ') licensed track(s) present, none placeholder"
}

# ============================================================================ run
say "Preflight"
assert_real_music
[[ $do_web -eq 1 ]] && stage_web
if [[ $do_mac -eq 1 ]]; then
  for rid in "${MAC_RIDS[@]}"; do stage_mac "$rid"; done
fi

if [[ $DO_PUSH -eq 1 ]]; then
  [[ -n "$TARGET" ]] || die "--push needs --target <user>/<game> (or ITCH_TARGET)"
  command -v "$BUTLER" >/dev/null 2>&1 || [[ -x "$BUTLER" ]] || die "butler not found at '$BUTLER'"
  [[ $do_web -eq 1 ]] && push_channel "$STAGE_ROOT/html5" "html5"
  if [[ $do_mac -eq 1 ]]; then
    for rid in "${MAC_RIDS[@]}"; do push_channel "$STAGE_ROOT/$rid" "$rid"; done
  fi
  say "Pushed: ${PUSHED_CHANNELS[*]}"
  for channel in "${PUSHED_CHANNELS[@]}"; do
    echo "    $BUTLER status $TARGET:$channel"
  done
else
  say "Packaged, not pushed"
  cat <<EOF
    Push with:
      tools/publish-itch.sh --skip-build --push --target roooliv/witch-v-necromancer

    Page settings butler cannot set (once per project):
      - Kind of project:  HTML   (else the web upload is offered as a download, not played)
      - Embed size:       1280 x 720
EOF
fi
