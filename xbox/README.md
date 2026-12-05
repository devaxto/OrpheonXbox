# Orpheon for Xbox

An x64 UWP port for Xbox Dev Mode. This first version ports Live Radio from Orpheon for Android TV and uses native Xbox focus navigation and media controls. Search Radio Browser for stations and Deezer for track previews. Play a station, a supported audio file from the system picker, or an HTTP(S) audio stream. Saved streams stay on the console and can be reopened from **Saved streams**. Select multiple audio files to play them in a queue with previous, next and automatic advance. Use **Add to playlist** while playing a station or a full stream URL to create or update a named playlist on the console. Playlists retain the order in which you added streams.

Use the controller D-pad or left stick to move focus and **A** to select. Playback controls appear in the Now playing panel. File locations depend on what the device exposes through its picker.

Orpheon derives from [Myspoti](https://github.com/kota-zo/myspoti). The port and application source are available under the repository’s [GPL-3.0 license](../LICENSE). See [third-party notices](../THIRD_PARTY_NOTICES.md).

## Lyrics

Files with track, artist and duration metadata look up lyrics on LRCLIB. If synchronized lyrics are available, the current and next lines follow playback and seeking. Use **Open LRC** to attach your own timed lyrics to a file or stream. Deezer previews show plain lyrics where available because the preview start time in the full track is unknown.

## Build a development APPX

Use a Windows x64 machine with Visual Studio 2022, the UWP development workload, and Windows SDK 10.0.26100.0. From the repository root in PowerShell, run:

```powershell
./xbox/Build-Appx.ps1
```

The script restores packages, builds the x64 APPX, and signs it with a development certificate. It prints the package path under `xbox/dist/`. The public certificate and any generated framework APPX dependencies are next to the package. The private key stays out of the distributable.

The **Xbox APPX** workflow runs the same build on Windows. Its `orpheon-xbox-dev-x64` artifact contains the package, public certificate, and generated framework APPX dependencies.

## Verify on Xbox

Enable Dev Mode and open the Xbox Device Portal. Deploy the Orpheon APPX with its framework dependencies if requested, then launch it from Dev Home. On a Windows test PC, trust the development certificate before sideloading.

Use the controller to search for a station and start playback. Confirm that focus is visible across the search, station list and player, that A selects the focused item, and that pausing and resuming works. Also try a direct audio URL and a local file if the system picker exposes one.

The catalog plays Deezer previews. Full-track extension sources, local-file playlists, QR transfer, word-by-word lyrics and AutoMix still need Xbox implementations.
