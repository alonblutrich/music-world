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

The current experimental demo flies forward through a green valley and instanced city buildings. System-audio level drives lift and speed, with an optional calm-motion control. A reviewer observed changing perspective in a sequence of live browser frames and verified the Start/Stop flow. This was not a continuous video or a controlled listening comparison; musical expressiveness and the strength of calm mode have not been independently validated across songs or listeners.

On one Windows workstation in Chrome, a 1280×720, DPR 1 run recorded 1,800 requestAnimationFrame intervals over 30,013 ms: the 95th-percentile RAF interval was 16.8 ms and received-metric-to-frame time was 14.7 ms. All 1,801 sampled document states were visible and focused, with no recorded visibility/focus events; the user also reported bringing Chrome to the foreground. These are browser-document observations, not independent Windows foreground verification, GPU timing or audible-input-to-screen latency. Earlier uncontrolled observations were much slower; their cause was not isolated. This is a scoped observation, not a performance guarantee.

Live system-mix measurements and camera lift changed during use; no particular song or application was identified. Stop left the camera position, route and lift unchanged in two observations three seconds apart, while animation was inactive and audio energy/uniforms were zero. Stop freezes the pose rather than resetting the camera. A 960×760 layout was also inspected.

The unchanged audio-service code and synthetic suite previously passed build and test with 45 assertions. Separate model-only checks cover bounded rendering resources, periodic terrain, Start/Stop and weak/strong/calm lift mapping; they are not live musical evidence. Lease expiry and device loss were tested synthetically, not through live hardware disconnection.

No binary release, automated CI badge, cross-machine performance guarantee or license grant is asserted here.
