# Tribes Server Host

One Windows program that sets up and runs a **Tribes: Vengeance** dedicated server with the
community's fixes and network settings: a checkbox per fix, ProMod or Vanilla mode,
auto-restart, fast map downloads, and start-with-Windows.

- Plain WinForms `.exe` on .NET Framework 4.8 (built into Windows 10 and 11). No PowerShell, no scripts.
- The server mods and settings templates are embedded in the exe (`payload/`).
- Only the start-with-Windows step (scheduled task + firewall rules) asks for admin.
- For players' own installs, see [Tribes Vengeance Checkup](https://github.com/jkilgus/Tribes-Vengeance-Client-Checkup-Fixer).

Host instructions and every option are explained in [README.txt](README.txt), the same file
that ships in the download. Source notes are in [SOURCE.txt](SOURCE.txt).

## Download

Grab the zip from [Releases](../../releases), unzip, run `TribesServerHost.exe`. It needs an
installed copy of the game to host from. The exe isn't code-signed yet, so SmartScreen may
say "Windows protected your PC": click **More info**, then **Run anyway**.

ProMod mode also needs the host's own ProMod pack files (promod_v1rc7, meta, AutoExec);
they aren't bundled.

## Building

### On Windows (nothing to install)

Double-click `build.bat`. It uses the C# compiler that ships with Windows and embeds every
file in `payload/mods` and `payload/settings`. That compiler only speaks C# 5, so keep the
code C# 5.

### On Linux or macOS (release build)

```sh
tools/get-refs.sh          # downloads .NET Framework 4.8 reference assemblies into ref-net48/
pwsh -NoProfile -File tools/build.ps1 -RefDir ref-net48 -Out TribesServerHost.exe
```

`tools/ExeBuilderRes.cs` embeds the manifest, icon, version resource (from `src/Program.cs`)
and the payload. `tools/monobuild.sh <out.exe>` is a quick C# 5 test build with Mono's `mcs`.

Handy for testing without a window: `TribesServerHost.exe --write-config <server folder>` writes the server
ini files for the saved settings so you can diff them.

## Layout

| Path | What it is |
|---|---|
| `src/Engine.cs` | writes the server config and runs/watches the server (`--run`) |
| `src/MainForm.cs` | the window |
| `src/Payload.cs` | puts the embedded mods and settings into the server folder |
| `src/Cleanup.cs` | moves packages the server shouldn't offer (client HUD add-ons, promod in Vanilla) out of `Program\Bin` |
| `src/ServerCopy.cs` | the "separate server copy" option |
| `src/Startup.cs` | start-with-Windows task and firewall rules |
| `src/DownloadServer.cs` | built-in fast map download web server |
| `src/Logo.cs`, `src/TvStyle.cs` | icon drawing and the look shared with the Checkup |
| `payload/mods/` | the server mods (UnrealScript `.u` packages), see [CREDITS.md](CREDITS.md) |
| `payload/settings/` | settings templates from the community's live servers |
| `extras/linux-download-server/` | the map download server as a Python script + systemd unit, for hosting downloads on a Linux box |

`src/TvStyle.cs` is shared with the Checkup; keep the two copies the same.

## License

The tool's own code is MIT, see [LICENSE](LICENSE). The bundled community mods keep their
authors' terms, see [CREDITS.md](CREDITS.md). Tribes: Vengeance itself is not included and
belongs to its owners.
