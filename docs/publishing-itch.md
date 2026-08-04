# Publishing to itch.io

`tools/publish-itch.sh` builds, verifies and pushes every upload. Three channels:

| Channel | What it is | Size |
| --- | --- | --- |
| `html5` | the KNI/BlazorGL web head, played in the browser | 19 MB |
| `osx-arm64` | macOS `.app`, Apple Silicon | 91 MB |
| `osx-x64` | macOS `.app`, Intel | 85 MB |

Target page: <https://roooliv.itch.io/witch-v-necromancer> → butler target `roooliv/witch-v-necromancer`.

## One-time setup

1. **butler on PATH** (currently `~/Downloads/butler-darwin-amd64/butler`; pass `--butler <path>` or
   `BUTLER=<path>` otherwise). The darwin-amd64 build runs fine on Apple Silicon under Rosetta.

   **Do not `brew install butler`** — Homebrew's `butler` is an unrelated macOS launcher app by
   ManyTricks, and there is no formula for itch's. It comes from itch's own server, which does have a
   native arm64 channel at version parity with amd64:
   ```bash
   curl -L -o butler.zip https://broth.itch.zone/butler/darwin-arm64/LATEST/archive/default
   ```
2. **Log in** — interactive, so an agent cannot do this step; ask the user to run it:
   ```bash
   butler login          # or set BUTLER_API_KEY from itch.io/user/settings/api-keys
   ```
   `butler status <target>` answering "no channel found" means **authenticated, no builds yet** — it is
   not an auth failure.
3. **Page settings butler cannot touch:**
   - **Kind of project: HTML** — otherwise the web upload is offered as a *download* instead of played.
   - **Embed size: 1280 x 720** — the game's virtual resolution (`GameRoot.VirtualWidth/Height`, mirrored
     in `wwwroot/index.html`'s `GAME_WIDTH/HEIGHT`). The canvas scales down to fit, preferring whole-number
     scales, so a bigger embed is never wrong; a *smaller* one costs the integer scale and the crisp
     pixels with it. "Click to launch in fullscreen" helps for the same reason.

## Publishing

```bash
tools/publish-itch.sh                                    # build + verify every channel, no upload
tools/publish-itch.sh --only web --serve                 # + boot the web build at an itch-like subpath
tools/publish-itch.sh --only mac
tools/publish-itch.sh --push --target roooliv/witch-v-necromancer
```

On a machine that has never built this repo, **build the desktop head first** (`dotnet build
Gmtk2026.sln`): the web content build borrows macOS/Linux FreeImage and freetype from the cached
`dotnet-mgcb` tool, and without them the KNI TextureImporter throws `DllNotFoundException`. See
`docs/engine/web-targeting.md`.

`--push` is opt-in: everything before it is local and reversible. Builds are stamped
`--userversion 0.1.0+<short-sha>`, with a dirty tree marked `-dirty`, because "it worked on the build
page" is worth nothing if you cannot tell which tree produced it. Pushing to a **draft** page does not
make the game public — releasing is a separate click.

### Confirming a push landed

`butler status roooliv/witch-v-necromancer` lists every channel with its build number. A `>` marks a
build still processing; `#N (from #M)` is a patch against the previous build, which is normal.

**Loading the project page in a browser is not a valid check while the page is a draft** — a draft 404s
for anyone not logged in as the owner, so an agent that pushes successfully and then fetches the URL
sees itch's 404 frog and can easily misread it as a failed upload. Trust `butler status`; leave the
page check to the user's own logged-in session.

## What is verified, and why each check exists

Every one of these produces a **build that succeeds** and an upload that does not run.

**Preflight — both channels, before anything is built**

| Check | The failure it catches |
| --- | --- |
| every `#begin Music/` track in `Content.mgcb` is present and is not `tools/placeholder-track.ogg` | The licensed `.ogg` masters are gitignored (`Content/ATTRIBUTION.md`), and the content build substitutes 2s of silence for any that is absent so a fresh clone can build at all. That leaves a build that succeeds, uploads, plays — and is mute. The build's `GMTK0001` warning says so, but a warning scrolls past in a wall of MSBuild output and a push does not. Checked first, so it costs seconds instead of a three-channel package. |

**Web**

| Check | The failure it catches |
| --- | --- |
| `<base href>` is relative | itch serves a build from `html-classic.itch.zone/html/<build-id>/`, never a domain root. With `href="/"` the Blazor loader asks the CDN root for `/_framework/blazor.boot.json` and every asset 404s. The classic Blazor-on-itch failure. |
| `index.html` at the upload root | itch opens `<root>/index.html` and nothing else. |
| `Content/` populated | The KNI content build is a separate MSBuild path from the C# compile. It can no-op while the build reports success; the game then boots and throws on its first `Load<Texture2D>`. |
| interop shims present | The `nkast.Wasm.*` JS shim versions are hand-written into `index.html`'s script `src`s and hard-coupled to the restored package version. A bump 404s them at runtime with no build-time warning. |

**macOS**

| Check | The failure it catches |
| --- | --- |
| `Contents/MacOS/<CFBundleExecutable>`, executable bit intact | Otherwise macOS reports a damaged application. |
| architecture matches the RID | A cross-published tree in the wrong bundle is invisible until a player runs it. |
| `.xnb` present in the bundle | Same content-build no-op as the web head. |
| ad-hoc signature | Apple Silicon refuses to execute an unsigned arm64 binary at all. |

A bundle also launches with **CWD=`/`**, which breaks anything resolving content relative to the working
directory. This game resolves from `AppDomain.BaseDirectory` only (checked — the sole use is
`DesktopPlatformServices.BaseDirectory`), and that is `Contents/MacOS`, where the publish output and its
`Content/` live.

### Pruned from the web upload

`*.br` / `*.gz` — Blazor emits pre-compressed copies for servers that negotiate `Content-Encoding`.
itch does not, so the loader fetches the plain files and these are dead weight: **9.2 MB of a 28 MB
publish**, a third of the upload, downloaded by nobody. Plus `web.config` (IIS config).

## Proving the web build before it is public

`tools/serve-web-build.py` serves the staged build at `/html/<fake-id>/` — itch's subpath shape — and
prints every 404 in red. This matters more than it sounds: the obvious test (`python3 -m http.server`
in the stage dir) serves from a root, the one layout itch *never* uses, so it passes while the real
upload is broken. It also pins `.wasm` to `application/wasm`, which
`WebAssembly.instantiateStreaming` validates and Python's MIME database does not always know.

## Two traps already hit and fixed

**The desktop build shipped its own authoring toolchain.** `Gmtk2026.Desktop.csproj` referenced
`MonoGame.Framework.Content.Pipeline` and `MonoGame.Extended.Content.Pipeline` with assets flowing, so
every packaged build carried `libassimp` (10 MB), `libfreeimage` (12 MB), FFmpeg, FFprobe, Basisu,
Crunch and SharpDX's D3D shader compiler — **~25 MB of model importers and texture compressors in a Mac
game that only ever reads `.xnb`**, and a DirectX shader compiler on a platform with no DirectX. Both are
now `ExcludeAssets="all"`: MGCB runs out-of-process (`dotnet-mgcb`, with its own pipeline) and the
`/reference:` arg resolves the importer from the NuGet *cache*, which restore fills whether or not assets
flow into the project. Verified by clearing `Gmtk2026.Core/Content/bin` and rebuilding: 45 assets built,
both bitmap fonts included. 116 MB → 91 MB.

**`codesign --deep` cannot sign this bundle.** The raw art tree lives beside the executable (it has to —
`file:` keys resolve from `BaseDirectory`), and an animation there is a *directory with an extension*
(`Chest Open.anim`, see `Content/Art/MANIFEST.md`). `--deep` reads it as a malformed nested bundle and
refuses the whole app: *"bundle format unrecognized, invalid, or unsuitable"*. The fix is to narrow the
scope, not move the resources — ad-hoc sign the executable alone. The runtime dylibs and the .NET apphost
already ship signed, and the executable's own signature is what governs whether the process may start.

## Known, not fixed

- **Gatekeeper.** The `.app` is ad-hoc signed, not Developer ID signed and not notarised, so a browser
  download is quarantined and macOS says the developer cannot be verified. Players right-click → Open, or
  `xattr -dr com.apple.quarantine "Witch v Necromancer.app"`. Installing through the itch app avoids
  the prompt. Fixing it properly needs a paid Apple Developer account.
- **91 MB for a pixel-art platformer** is the untrimmed self-contained .NET runtime (~60 MB of BCL, 22 MB
  of dylibs). `PublishTrimmed=true` would roughly halve it, but trimming a reflection-heavy stack
  (MonoGame content readers, DefaultEcs) needs real testing rather than a flag flip mid-jam.
- **~10 deliberate 404s per web boot.** `file:` art keys probe the source PNG path first and fall back to
  the MGCB content key — by design, and the fallback is what makes those keys work in a browser at all.
  Costs one dead CDN round-trip per sheet on every page load.
- **Locale-formatted numbers.** The HUD shows `PWR X1,0` in a pt-BR browser: `ToString` follows the
  browser's culture. `<InvariantGlobalization>true</InvariantGlobalization>` would force `X1.0` *and*
  drop ~3 MB of unused ICU data from the web upload — one flag, two wins, but it changes formatting
  behaviour, so it is a deliberate call rather than a cleanup.
- **No favicon**, so itch 404s that too.
- **No Windows or Linux channel.** Each is one `dotnet publish -r <rid>` plus a `butler push`; the
  script's `stage_mac` is the template.
