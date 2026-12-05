# Orpheon for Xbox

UWP AppX for Xbox Dev Mode, aligned with Orpheon’s **Android TV** product — not a radio toy.

## What matches Android TV

- First-run **login / setup**: continue without account, **YouTube Music** WebView sign-in, or **Pass** (receive settings + extensions from the phone on the same Wi‑Fi).
- Floating tabs: **Home**, **Your Library**, **Search**, **Extensions**, **Now Playing**.
- Public **catalog** search and charts (Deezer metadata, same family of sources as Android’s MetadataApi).
- Album / artist drill-down, lyrics (LRCLIB), local file playback.
- **Extensions** packages received via Pass are stored like on Android (`package.zip` + registry).

## What is still catching up

On Android TV, **full-track audio** comes from **audio-source extensions** (Rhino JS sandbox). Xbox already **receives and stores** those packages through Pass; the JS host that resolves streams is the next piece. Until then, catalog tracks play the public **preview** when Deezer provides one, and otherwise tell you to Pass extensions from the phone — same gate as TV without a source.

## Install

1. Download **`Orpheon-Xbox-Install-x64.zip`** from
   [Xbox releases](https://github.com/devaxto/OrpheonXbox/releases).
2. Xbox Dev Mode → Device Portal (PC on the same LAN).
3. **Apps** → deploy `Orpheon-Xbox.appx` / `Orpheon-Xbox-Dev-x64.appx`, add `Dependencies/`, trust `Orpheon-Dev.cer` if asked.
4. Launch from Dev Home → complete login / Pass → use the TV tabs.

```bash
PORTAL_USER='…' PORTAL_PASS='…' ./xbox/install-xbox-appx.sh \
  https://192.168.x.x:11443 /path/to/Orpheon-Xbox.appx
```

## Build

Windows x64, VS 2022 UWP workload, SDK 10.0.26100.0:

```powershell
./xbox/Build-Appx.ps1
```

Orpheon derives from [Myspoti](https://github.com/kota-zo/myspoti) / [Orpheon](https://github.com/kota-zo/Orpheon) under [GPL-3.0](../LICENSE).
