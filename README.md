![Music World: an abstract mountain landscape in teal](assets/music-world-hero.svg)

# Music World

An experimental Windows preview that maps the default playback device's system audio to a WebGL2 landscape. The interface is in Hebrew, with three selectable environments.

[Capabilities](#capabilities) · [Setup](#setup) · [Data flow](#data-flow) · [Privacy](#privacy-and-controls) · [Status](#status-and-limitations)

## Capabilities

| Area | Current preview |
| --- | --- |
| Landscapes | Green valley, night city and sunset coast; calm motion control. |
| Town detail | Varied, attached building masses and aligned access roads. Matched views showed clearer hierarchy and removal of the observed facade speckling through stable per-instance material selection. |
| Audio response | Continuous energy response and experimental native attacks; optional learned beat/downbeat response requires separate local assets. Neither identifies instruments. |
| Controls | Explicit Start/Stop, playback-device and system-mix disclosure, plus a separately requested two-second test tone. |

## Setup

Requires Windows, Chrome with WebGL2 and **.NET SDK 9.0.321** already installed. The command file uses `C:\Program Files\dotnet\dotnet.exe` and performs no SDK/package installation. [.NET 9 is out of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core); migration is separate work before wider use.

For development tests, install Node.js separately; the checked version was 24.22.3. Node is required by `dev.cmd test`, not by the browser/server runtime. No Node packages are needed.

From the source directory in Command Prompt:

```bat
dev.cmd doctor
dev.cmd build
dev.cmd test
dev.cmd run --local-response
```

The launcher starts only the server. Open [the local interface](http://127.0.0.1:8765/) in a **new, separate Chrome window** and keep it visible while evaluating animation. This is the tested operating condition, not an explanation for past stalls. Keep the terminal running and the fixed port available. Review the playback device before clicking Start. Build/cache/test output belongs under ignored `.local/`.

`--local-response` selects native analysis without resolving or loading learned-runtime configuration. A clean clone without learned configuration also uses that path. Configuration errors in a configured learned path remain errors; they do not silently select another model.

### Optional learned mode — local prerequisites required

**This repository is not a complete portable learned-mode package.** The optional mode reads ignored `.local/rhythm-zero.json` and requires an independently provisioned compatible Python interpreter, exact hash-checked private worker/runtime modules, verified model weights and dependency assets. These assets and machine-specific configuration are not distributed here; there is no automatic download or installer. Cold startup can be lengthy.

`dev.cmd run` can select learned mode only when valid local prerequisites already exist. Do not commit personal configuration, weights or runtime assets to make the clone appear portable. Weight/dependency licensing must be settled before separate redistribution; this checkpoint grants no new license.
### Optional Valley roof profile

When the separate learned prerequisites above are already available, use the existing opt-in command:

```bat
dev.cmd run --reviewed-profile
```

After the server starts, this opens the normal local interface with the visual, material and roof-response switches enabled. Select **Valley**, then click **Start** explicitly. No capture or music playback starts automatically. This optional roof geometry requires the private learned prerequisites; a clean clone running `--local-response` remains a native-analysis preview and does not provide the same roof response. Reduced-motion preferences may suppress the effect. Stop ends capture; close the application normally to dispose of its owned worker.

## Data flow

```mermaid
flowchart LR
    A[Windows playback device: system mix] --> B[WASAPI loopback: in-memory PCM]
    B --> C[Native analysis]
    B --> D[Optional local learned worker]
    C --> E[Metrics and events: local API]
    D --> E
    E --> F[WebGL2 landscape]
```

PCM stays off the browser. Learned mode uses bounded local process pipes; the bridge validates interpreter/worker identity and the runtime protocol.

## Privacy and controls

- **No capture on launch.** Start is explicit; Stop releases loopback capture. A warmed learned worker may remain alive after Stop; application disposal owns worker cleanup.
- The source is the default Windows playback device's shared-mode **system mix**, including possible notifications and calls. It is not a microphone or an isolated Spotify/application stream.
- PCM is analyzed in memory; it is not saved or uploaded. No music-file upload, account sign-in, Spotify API or OAuth is used.
- The server binds to `127.0.0.1:8765`, serves only `web/`, checks same-origin requests and uses in-memory session tokens. Owner-session heartbeat expiry and device-change guards remain; a device change stops capture.
- The test-tone button requests a weak two-second tone only after a click. Its output must pass through Windows loopback rather than injecting scene metrics.

Protected content, exclusive-mode playback, unavailable devices and unsupported formats may prevent capture. The program does not change device selection, system volume or content protection.

## Status and limitations

**Source preview, not a finished release.** The visual improvements above are partial progress; acoustic synchronization, full design acceptance, sustained smoothness and production readiness have not been established.

- **Earlier Valley observation:** one fixed-Valley run lasted 903.947 seconds after Ready without an observed producer or presentation failure, with 62 quiet rearms. This is scoped evidence from that earlier configuration, not continuously available sound or 15-minute roof-response endurance.
- **Current optional roof preview:** a separate short combined trial showed positive building-uniform submission and constrained sampled-motion acceptance of roof rise/return, grounding and rings. Its maximum observed frame interval was 50.3 ms. The current roof value returns to zero on Stop while historical draw-submission counters remain retained until a new Start. This does not establish uninterrupted rebound, full smoothness, per-hit musical attribution, acoustic synchronization, adaptation or a cause fix; bright-facade contrast remains a limitation.
- **Percussion coverage and generalization: open.** Experimental beat/downbeat or native attack output does not establish consistently correct musical response.
- **Measurement limits:** browser RAF, source-only model scores, internal event emission and CPU-submitted cues are different measurements; none alone proves GPU/display or acoustic timing. Diagnostic work coverage is not a hitch fix.

<details>
<summary>Validation scope and historical baseline</summary>

For this source checkpoint, the focused portable local-response checks and actual-app wiring checks passed. The existing affected startup-policy checks also passed on the byte-matching private startup source before it was copied here; no full rebuild was repeated for that copy. These synthetic checks cover source gates, the roof carrier and bounded positive draw-submission history, not GPU/display, listening or general musicality acceptance. Earlier portable observer checks remain historical evidence.

The earlier release baseline passed `dev.cmd build` with SDK 9.0.321 and `dev.cmd test`: 131 default synthetic assertions, four additional managed modes, wire-fixture serialization and twelve selected Node checks on Node 24.22.3. That full result is historical; it was not freshly rerun in full for this preview. The command checks the Node prerequisite and stops on failure.

</details>

<details>
<summary>Source layout and portable tests</summary>

- `server/`: local ASP.NET Core service, WASAPI loopback, native analysis and the bounded optional learned-worker bridge.
- `web/`: dependency-free WebGL2 scene and same-origin controller; no CDN.
- `tests/capture/`: managed synthetic checks with fake capture/worker data; no real audio device or model invocation in the documented default test command.
- `tests/web/`: Node unit/model checks; for example, `node tests/web/onset.checks.mjs`.

The public test selection excludes internal recorded-audio comparisons, fixed-machine diagnostics, model/research runners and vendor reference sources. Unsupported internal diagnostic modes are rejected by the public managed entrypoint. No copyrighted recording, user audio or annotation dataset is bundled.

</details>

No binary release, automated CI badge or new license grant is asserted. The landscape banner is an illustration, not evidence of musical synchronization.
