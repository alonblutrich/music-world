![Music World: an abstract mountain landscape in teal](assets/music-world-hero.svg)

# Music World

A Windows work-in-progress experiment that maps the default playback device's system audio to a WebGL2 landscape. The interface is in Hebrew, with three selectable environments.

**Source checkpoint, not a finished release.** Rhythm accuracy, perceived musical flow, startup time and sustained normal operation remain open. Publishing this source does not establish smoothness, synchronization or customer acceptance.

The current preview has varied, attached building masses and access roads aligned with the town layout. Matched views showed clearer building hierarchy and removal of the observed facade speckling through stable per-instance material selection. Calm motion remains available. These are scoped visual improvements, not full design acceptance.

## Run the public native path

Requires Windows, Chrome with WebGL2 and **.NET SDK 9.0.321** already installed. The command file uses `C:\Program Files\dotnet\dotnet.exe`; it performs no SDK/package installation. [.NET 9 is out of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core); migration is separate work before wider use.

For development tests, install Node.js separately (the checked version was 24.22.3). Node is required by `dev.cmd test`, not by the browser/server production runtime. No Node packages are needed.

From the source directory in Command Prompt:

```bat
dev.cmd doctor
dev.cmd build
dev.cmd test
dev.cmd run --local-response
```

The normal launcher starts the server only. Open [the local interface](http://127.0.0.1:8765/) in a **NEW, separate Chrome window**, and keep that window visible while evaluating animation. This is the tested operating condition, not a guarantee about the cause of past stalls. Keep the terminal running. The fixed port must be available. Review the playback device and click Start explicitly; Stop releases capture. Build/cache/test output belongs under ignored `.local/`.

`--local-response` selects the native analysis path without resolving or loading learned-runtime configuration. Native attacks and energy response are experimental; they are not an accepted tempo/beat-phase or instrument-identification solution. A clean clone without learned configuration also uses the native path. Configuration errors in a configured learned path are errors, not permission to silently substitute another model.

## Learned mode is local-only

The optional learned path reads ignored `.local/rhythm-zero.json`. It requires an independently provisioned compatible Python interpreter, the exact hash-checked private worker/runtime modules, verified model weights and dependency assets. Those files, their machine-specific paths/configuration and internal evidence are **not distributed in this repository**. The C# bridge validates interpreter/worker identity and runtime protocol; there is no automatic download or installer.

`dev.cmd run` can select that path only when valid local prerequisites already exist. This repository is not a complete portable learned-mode package and does not promise learned-mode clone-and-run operation. Do not add personal configuration, weights or runtime assets to Git to make it appear portable. Weight/dependency licensing must be settled before any separate redistribution; this checkpoint grants no new license.

## Privacy and controls

- No capture on launch: Start is explicit; Stop releases loopback capture. Stopping capture does not necessarily terminate a warmed learned worker immediately; application disposal owns worker cleanup.
- The source is the default Windows playback device's shared-mode **system mix**, which can include notifications and calls. It is not a microphone or an isolated Spotify/application stream.
- PCM is analyzed in memory and is not saved, uploaded or sent to the browser. Learned mode passes bounded PCM through local process pipes to its separately provisioned worker.
- No music-file upload, account sign-in, Spotify API or OAuth. The server binds to `127.0.0.1:8765`, serves only `web/`, checks same-origin requests and uses in-memory session tokens.
- Owner-session heartbeat expiry and device-change guards remain. Device changes stop capture instead of silently changing sources.
- The separate test-tone button requests a weak two-second tone only after a click; tone output must pass through actual Windows loopback rather than injecting scene metrics.

Protected content, exclusive-mode playback, unavailable devices and unsupported formats may prevent capture. The program does not change device selection, system volume or content protection.

## Layout and checks

- `server/`: local ASP.NET Core service, WASAPI loopback, native analysis and bounded optional learned-worker bridge/lifecycle.
- `web/`: local, dependency-free WebGL2 scene and same-origin controller; no CDN.
- `tests/capture/`: managed synthetic checks with fake capture/worker data; no real audio device or model invocation in the documented default test command.
- `tests/web/`: Node-based unit/model checks, not actual browser, GPU, listening or end-to-end timing proof. For example, `node tests/web/onset.checks.mjs`.

The public test selection excludes internal recorded-audio comparisons, fixed-machine diagnostics, model/research runners and vendor reference sources. Their private results are not portable regression fixtures. Unsupported internal diagnostic command modes are rejected by the public managed test entrypoint. No copyrighted recording, user audio or annotation dataset is bundled.

## Evidence and limits

For the current preview, selected existing geometry, renderer and local-response checks passed, along with 36 portable observer checks. The observer now retains bounded work-timing evidence in both learned and local QA modes; this improves diagnostic coverage and does not fix presentation hitches. These checks are not browser, GPU, listening or musicality acceptance.

The earlier release baseline passed `dev.cmd build` with SDK 9.0.321 and `dev.cmd test`: 131 default synthetic assertions, four additional managed modes, wire-fixture serialization and twelve selected Node checks on Node 24.22.3. That full build/test result is historical; it was not freshly rerun in full for this preview. The command checks the Node prerequisite and stops on failure.

Matched visual observations showed a cleaner facade and more varied masses and roads. A one-workstation user-music observation reached the 15-minute target, but a later presentation gap detected through Stop failed the strict continuity check. A separate short music-input/direct-Stop check had a 19.1 ms maximum observed frame interval. It does not prove the hitch cause was fixed or establish another 15-minute pass. Browser RAF intervals are not GPU, physical display or acoustic timing.

## Known limitations

- **Intermittent presentation hitches remain open**, including in long-session observations.
- **Percussion coverage and generalization remain open.** Beat/downbeat or native attack output does not establish instrument identity or consistently correct musical response.
- Learned cold startup can be lengthy and requires the separately provisioned local-only assets described above. The public clone is not a portable learned-mode package.
- Acoustic synchronization, full design acceptance and production readiness have not been established. Source-only model scores, internal event emission and CPU-submitted visual cues measure different things.

No binary release, automated CI badge or new license grant is asserted. The landscape banner/preview are illustrations of the project, not evidence of current musical synchronization.
