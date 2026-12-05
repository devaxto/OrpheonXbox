# Orpheon for Xbox

An x64 UWP AppX for Xbox Dev Mode, shaped after Orpheon’s **Android TV** shell: floating tabs for **Home**, **Your Library**, **Search** and **Now Playing**, with controller focus navigation.

Home browses Live Radio (Radio Browser). Search looks up Deezer track previews. Your Library keeps saved streams and named playlists on the console. Now Playing shows transport controls and lyrics. You can also open local audio files or paste an HTTP(S) stream URL.

Use the controller D-pad or left stick to move focus and **A** to select. Starting playback opens the Now Playing tab.

Orpheon derives from [Myspoti](https://github.com/kota-zo/myspoti) / [Orpheon](https://github.com/kota-zo/Orpheon). The port and application source are available under the repository’s [GPL-3.0 license](../LICENSE). See [third-party notices](../THIRD_PARTY_NOTICES.md).

## Install the APPX on Xbox

1. Download **`Orpheon-Xbox-Install-x64.zip`** from the
   [Xbox releases](https://github.com/devaxto/OrpheonXbox/releases) (tag `xbox-1.0.2.0` and later).
   It contains the signed APPX, `Orpheon-Dev.cer`, and the x64 framework dependencies.
2. On the Xbox, enable **Dev Mode** and open the **Xbox Device Portal** in a browser on a PC on the **same LAN** (for example `https://192.168.x.x:11443`).
3. In the Device Portal go to **Apps** → **Install app** / **Deploy**:
   - choose `Orpheon-Xbox.appx` / `Orpheon-Xbox-Dev-x64.appx`
   - under dependencies, add every `.appx` in `Dependencies/` if prompted
   - install `Orpheon-Dev.cer` if the portal asks for the development certificate
4. Launch **Orpheon** from Dev Home.

From a PC on the same LAN you can also push the package:

```bash
PORTAL_USER='your-user' PORTAL_PASS='your-pass' \
  ./xbox/install-xbox-appx.sh https://192.168.1.19:11443 \
  /path/to/Orpheon.Xbox_1.0.1.0_x64.appx
```

```powershell
./xbox/Install-XboxAppx.ps1 -PortalUrl https://192.168.1.19:11443 -Username your-user `
  -Password (Read-Host -AsSecureString) -AppxPath .\Orpheon.Xbox_1.0.1.0_x64.appx
```

A cloud agent cannot reach a private `192.168.*` Device Portal; run the install from your LAN.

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
