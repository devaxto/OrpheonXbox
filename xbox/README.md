# Orpheon for Xbox

An x64 UWP AppX for Xbox Dev Mode, shaped after Orpheon’s **Android TV** shell: floating tabs for **Home**, **Your Library**, **Search** and **Now Playing**, with controller focus navigation.

Home browses Live Radio (Radio Browser). Search looks up Deezer track previews. Your Library keeps saved streams and named playlists on the console. Now Playing shows transport controls and lyrics. You can also open local audio files or paste an HTTP(S) stream URL.

Use the controller D-pad or left stick to move focus and **A** to select. Starting playback opens the Now Playing tab.

Orpheon derives from [Myspoti](https://github.com/kota-zo/myspoti) / [Orpheon](https://github.com/kota-zo/Orpheon). The port and application source are available under the repository’s [GPL-3.0 license](../LICENSE). See [third-party notices](../THIRD_PARTY_NOTICES.md).

## Install the APPX on Xbox

1. On the Xbox, enable **Dev Mode** and open the **Xbox Device Portal** in a browser.
2. From this repository’s **Actions → Xbox APPX** workflow, download either:
   - `Orpheon-Xbox-Dev-x64.appx` (standalone package), or
   - `Orpheon-Xbox-Install-x64` (package + `Orpheon-Dev.cer` + framework dependencies).
3. In the Device Portal, install the APPX. If the console asks for frameworks, install the `Dependencies/x64` packages from the install ZIP first, then the Orpheon APPX.
4. Trust / install `Orpheon-Dev.cer` if the portal requires the development certificate.
5. Launch **Orpheon** from Dev Home.

On a Windows PC, trust the certificate before sideloading the same APPX.

## Lyrics

Files with track, artist and duration metadata look up lyrics on LRCLIB. If synchronized lyrics are available, the current and next lines follow playback and seeking. Use **Open LRC** to attach your own timed lyrics to a file or stream. Deezer previews show plain lyrics where available because the preview start time in the full track is unknown.

## Build a development APPX

Use a Windows x64 machine with Visual Studio 2022, the UWP development workload, and Windows SDK 10.0.26100.0. From the repository root in PowerShell, run:

```powershell
./xbox/Build-Appx.ps1
```

The script restores packages, builds the x64 APPX, and signs it with a development certificate. It prints the package path under `xbox/dist/`. The public certificate and any generated framework APPX dependencies are next to the package. The private key stays out of the distributable.

The **Xbox APPX** workflow runs the same build on Windows. Its `orpheon-xbox-dev-x64` artifact contains the package, public certificate, and generated framework APPX dependencies. After a successful package run, dispatch the workflow with that run ID to publish `Orpheon-Xbox-Dev-x64.appx` and `Orpheon-Xbox-Install-x64`.

## Verify on Xbox

Enable Dev Mode and open the Xbox Device Portal. Deploy the Orpheon APPX with its framework dependencies if requested, then launch it from Dev Home.

Confirm the Android TV-style tabs: Home (radio), Your Library (saved streams / playlists), Search (track previews), Now Playing. Focus must be visible, **A** selects, and pause/resume works. Also try a direct audio URL and a local file if the system picker exposes one.

The catalog plays Deezer previews. Full-track extension sources, local-file library sync from the phone, QR transfer, word-by-word lyrics and AutoMix still need Xbox implementations.
