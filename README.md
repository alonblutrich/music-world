![Music World: an abstract mountain landscape in teal](assets/music-world-hero.svg)

# Music World

A local Windows experiment that turns currently playing system audio into a real-time 3D landscape.

**Work in progress.** Live system-mix response and browser controls have been exercised on one workstation. The measurements below describe that observation, not a finished release or a performance guarantee.

[The idea](#the-idea) · [Privacy and controls](#privacy-and-controls) · [Run locally](#run-locally) · [Design](#design) · [Evidence and current limits](#evidence-and-current-limits)

## Quick start

On Windows with .NET SDK 9.0.321 and Chrome with WebGL2, run `dev.cmd build` then `dev.cmd run`, and open `http://127.0.0.1:8765/`. Review the displayed playback device and press Start to begin capture. Stop releases it. The interface is in Hebrew.

## Signal flow

```mermaid
flowchart LR
    A[Windows playback device] --> B[WASAPI loopback]
    B --> C[In-memory analysis]
    C --> D[Local bounded metrics]
    D --> E[WebGL2 landscape]
```

## The idea
Bass, midrange, high-frequency energy and overall level influence a perspective landscape with terrain, lighting, distant ridges and atmospheric depth. The scene receives bounded metrics from a local Windows audio service; it does not receive recorded audio.

The source is the **default Windows playback device's shared-mode system mix**, not a microphone or a specific streaming service. That mix can include notifications and calls. Check the displayed device and capture scope before pressing Start.

## Privacy and controls
- No capture on launch. Start is explicit; Stop releases capture.
- No microphone, music-file upload, account sign-in, Spotify API or OAuth.
- PCM is analyzed in memory; it is not saved, uploaded or sent to the browser.
- Local UI and API bind to 127.0.0.1:8765, with same-origin checks and an in-memory session token.
- An owner-session heartbeat expires after 2.5 seconds without renewal. Device changes stop capture rather than silently switching sources.
- A separate, clearly labeled button plays a weak two-second test tone only after a click. Its output still has to travel through Windows loopback; it does not inject metrics into the scene.

Protected content, exclusive-mode playback, unsupported mix formats and unavailable devices may not be capturable. The application does not change system volume, the selected device or protection settings.

## Run locally
Requires Windows, Chrome with WebGL2 and **.NET SDK 9.0.321** already installed. The current developer command uses the standard Windows SDK location. No package or SDK installation is performed by the project.

The current local WIP prototype targets .NET 9, which is [out of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core); migration to a supported .NET release is separate work before wider use.

From this checkout in Command Prompt:

    dev.cmd doctor
    dev.cmd build
    dev.cmd test
    dev.cmd run

Then open:

    http://127.0.0.1:8765/

The interface is currently in Hebrew. Capture starts only after its Start button is clicked. Keep the terminal running while using the page. The fixed port must be available. Build output and tool caches stay under .local and are not part of the source repository.

The test command uses synthetic sessions, formats and signal data. It does not access live audio, open a browser or change Windows settings.

## Design
- server/: ASP.NET Core local service, WASAPI shared-mode loopback worker, bounded in-memory analysis and session/generation lifecycle.
- web/: dependency-free WebGL2 terrain and a same-origin browser controller.
- tests/capture/: safe managed regression checks.

All runtime assets are local; the page uses no CDN. The server discloses the playback device before starting. No particular song, service or per-application stream is identified.

## Evidence and current limits

The current visual checkpoint adds continuous forward flight through a green valley and instanced city buildings, with audio-driven lift and speed and an optional calm mode. This visual revision is experimental: controlled frame-cadence validation and dynamic experience review are still pending.

The measurements below describe the earlier stationary prototype, before the drone-flight revision. They are not performance results for the current visuals.
On one workstation, live system-mix audio was observed changing the scene uniforms; the specific music source was not identified. Stop showed the current control state as stopped and the scene inactive with zeroed uniforms. A 960×760 layout was also inspected.

One 1280×720, DPR 1 observation lasted 30,000.7 ms and recorded 1,800 requestAnimationFrame callbacks, with a 16.8 ms 95th-percentile RAF interval and 13.5 ms 95th-percentile time from metric receipt to frame. The page was visibly inspected before and after the interval; the user reported that it remained in the foreground. Continuous visibility was not independently established. RAF cadence is not GPU execution time, and metric-to-frame timing is not audible-input-to-screen latency. These observations do not guarantee performance on other hardware.

The unchanged audio-service code and synthetic suite previously passed build and test with 45 assertions. Later visual changes do not inherit live or performance acceptance from that result. Lease expiry and device-loss behavior were checked synthetically; those checks do not establish live device-loss behavior.

No binary release, automated CI badge, cross-machine performance guarantee or license grant is asserted here.