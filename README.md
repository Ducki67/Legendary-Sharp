<img src="assets/icon.png" alt="Legendary C# icon" width="128" align="right">

# Legendary C#

Fortnite build downloader for the OG community. A C# rewrite of [legendary](https://github.com/legendary-gl/legendary),
built for pulling old builds from Epic's CDN.


**No Epic account needed.** Manifests come from public archives, chunks come from Epic's public CDN.

> [!IMPORTANT]
> **This is the Linux-beta branch.** Linux support, thanks to [burlone0](https://github.com/burlone0), is a
> community beta. I build and test on Windows only, so there are no Linux downloads in the releases: you
> build it yourself, test it, and send fixes back as pull requests to this branch. Windows users want the
> [main branch](https://github.com/Ducki67/Legendary-Sharp) and its releases.

<img src="docs/screenshots/main-menu.png" alt="The Legendary C# main menu" width="760">


- Single 10 MB native exe with no dependencies, or a small installer that adds it to your terminal
- Reads both manifest formats, binary and the pre-2021 JSON ones
- Arrow key menu with mouse scrolling and click to pick, no commands to learn
- Install tag picker with real sizes, so a full build is one keypress
- Tells you up front how much of an old build Epic still hosts
- UEFN on its own, or added to any build from 24.30, matched by changelist
- Resumes after a crash or pause, even in the middle of a file, and verifies every chunk and file against the manifest
- Cancel keeps what is downloaded, or deletes only the files that download created
- Switch a build to another version and download only what changed, 40.40 to 40.41 is 9 GB instead of 154 GB
- Add or remove install tags on a build you already have
- Picks up builds you got elsewhere
- Writes several files at once, so builds and UEFN with thousands of small files finish fast
- Queue as many downloads as you like, they ease off when your PC is busy
- Close the window and keep downloading in the background with **Ctrl+B**, with a tray icon next to the clock (Windows only)
- Notifications when a build is ready, at the percentages you pick or when something goes wrong (Windows only)
- Limit the speed, or start downloads at a time you pick
- Sleep or shut down the PC when everything is done, with a countdown you can stop (Windows only)
- Pauses before the drive fills up and waits out internet drops on its own
- Updates itself from the menu or with `L# update` (Windows only for now)


## Install

Grab `LegendarySharp-vX.Y.Z.msi` from the [releases](https://github.com/Ducki67/Legendary-Sharp/releases)
and run it. No admin rights needed. It installs for your account only and adds:

- the `legendary#`, `L#` and `Lsharp` commands to cmd and PowerShell
- a **Legendary C#** entry in the Windows Terminal dropdown
- Start menu and desktop shortcuts

When a new version is out, the menu offers **Update**. It downloads the new installer, checks it against
GitHub's checksum and runs it. Running a newer msi by hand updates it in place too. Prefer no install?
The plain `LegendarySharp-vX.Y.Z.exe` runs from anywhere and updates itself the same way.

### Linux

Build it yourself, see **Build it** below. The native single file ends up as `publish/LegendarySharp`, or
make an AppImage that runs on any distro with glibc 2.35 or newer. Run it from any terminal, the menu and
the commands are the same as on Windows, only the paths are Linux ones: settings and the log live in
`~/.local/share/LegendarySharp`, and downloads go to `FortniteBuilds` in your Documents folder, or your home folder if there is none.

Every push to this branch is built on Ubuntu by GitHub, which downloads a real build and verifies every
file, so a broken Linux build shows up straight away. The menu itself is only tested by people using it.

Updating from inside the app is Windows only for now. On Linux, pull the branch and build it again.

**Help test it.** If something does not work, open an issue and say it is Linux, with your distro, terminal
and `log.txt`. Fixes are welcome as pull requests to the `Linux-beta` branch.

## Use

Run `L#` in a terminal or double click `LegendarySharp.exe`. Everything is in the menu:

| | |
| --- | --- |
| **Download a build** | Pick a season or jump straight to builds confirmed to download in full, choose how much of it you want, and go. **UEFN only** gets the editor on its own |
| **My builds** | Verify, repair, resume an interrupted download, switch to another version, change install tags, uninstall, add UEFN and add builds found in your build folders |
| **Downloads** | Everything queued, running or finished, with pause, resume, reorder and cancel. **Ctrl+B** sends them to the background |
| **Browse releases** | Every known build, type to filter, open one to check if Epic still has all of it, read its manifest or download it |
| **Settings** | Install folder, build folders, workers, speed limit, memory budget, default preset, disk guard, background and notifications, logo animation, mouse and scrolling. Every option explains itself |

Downloads go to `Documents\FortniteBuilds` unless you change the install root. The suggested folder is
highlighted, so typing, pasting or dragging a folder in replaces it.

Run it from a terminal inside a builds folder, any folder with "builds" in its path like
`D:\FortniteBuilds\ch3`, and it goes straight to picking a build and downloads it into a folder named
after the build right there.

## Commands

Give `L#` a command and it runs without the menu, for scripts and AI agents. Add `--json` for output a
program can read, progress then goes to stderr.

```bash
L# list --confirmed
L# info 23.50-CL-24441668
L# download 23.50-CL-24441668 --preset playable --folder D:\Builds\23.50
L# download "UEFN 27.10"
L# check 23.50-CL-24441668
L# switch D:\Builds\23.40 --to 23.50-CL-24441668
L# verify D:\Builds\23.50 --json
```

| Command | Does |
| --- | --- |
| `list [text]` | Builds that can be downloaded, filtered by text, `--season`, `--confirmed`, or `--uefn` for UEFN releases |
| `info <build>` | Sizes per preset and tag, and how much of it Epic still hosts |
| `check <build>` | Asks Epic about every piece of it and says what is missing |
| `download <build>` | Downloads and waits, `--preset` or `--tags`, `--folder`, `--skip-missing`, `--limit <MiB/s>`, `--at <time>` |
| `download "UEFN <v>"` | UEFN on its own, or into a build when `--folder` points at one |
| `builds` | Builds you have installed |
| `verify <folder>` | Hashes every file |
| `repair <folder>` | Verifies, then downloads anything broken |
| `switch <folder>` | Turns it into the version after `--to`, downloads only what changed |
| `update` | Installs the newest release if there is one, Windows only |

Exit codes are 0 done, 1 failed, 2 wrong usage, 3 finished with files missing or broken, and 130 when
stopped with Ctrl+C. Stopping keeps what is downloaded, so running the same command again carries on.
`L# --help` lists everything.

## Install tags

Tag naming changed three times. All three are understood, so presets and sizes are right on any build.

| Era | Builds | Tags |
| --- | --- | --- |
| Chunk | 13.40 to 18.30 | `chunk0`, `chunk10optional` |
| Named | 21.10 to 33.x | `core`, `br`, `stw`, `loc_de` |
| Gameplay | 34.10 and newer | `Startup`, `FortniteBR`, `GFP_JunoRoot` |

Presets run from **Full build** down to **Minimal**, with **Battle Royale** and **Save the World** in
between. You can also tick tags individually, with a running size total, or load a selective download
json if you have one for that build era.

## Old builds

Epic prunes chunks, so most old builds will not download in full no matter what tags you use. Every
Windows build up to 23.50 was checked chunk by chunk against the CDN, and it is all or nothing: a build
either downloads in full with any preset, or it is missing core files even on **Minimal**.

The app knows the result for each build. Working ones get a tick in the menu, broken ones say how many
files they will be missing. The full list is in [docs/BUILDS.md](docs/BUILDS.md).

Open any build under **Browse releases** and choose **Check this build**, or run `L# check <build>`, to ask
Epic about every single piece of it. You get one clear answer: it downloads in full, it is missing files, or
it is gone. If part of it is missing you see what each preset would lose, and you can still download
whatever survives.

## Switch a build to another version

Pick a build in **My builds**, choose **Switch version** and pick the version you want. Files both versions
share stay, and changed files are put together from what you already have plus the pieces that are new. The
closer the versions, the less there is to download:

<img src="docs/screenshots/switch-version.png" alt="What a switch downloads, before it starts" width="760">

| Full build | Whole build | Switching downloads |
| --- | --- | --- |
| 40.40 to 40.41 | 154 GB | 9 GB |
| 23.40 to 23.50 | 47 GB | 9.5 GB |
| 18.21 to 18.30 | 41 GB | 7.5 GB |
| 23.50 to 34.10 | 115 GB | 113.5 GB |

The build you have keeps working until the new one is complete and checked, then they swap. Cancel any
time before that and nothing has changed. That means it needs free space for the changed files until it is
done, the app tells you how much before it starts. Your own files in the folder are kept, UEFN is
removed because it only works with its own version, and the folder keeps its name.

## UEFN

Builds from 24.01 have a matching UEFN release, paired by changelist, installed into the same folder.
Epic still hosts them in full from 24.30-CL-25347382, older ones are missing files. See
[docs/BUILDS.md](docs/BUILDS.md#uefn).
You are offered it after a download, or add it later from **My builds**. Turn the prompt off in
**Settings**.

UEFN also downloads on its own, with no game files: pick **UEFN only** under **Download a build**, or run
`L# download "UEFN 27.10"`. It gets its own folder like `UEFN 27.10-CL-29552510` and shows up in
**My builds**. Playtesting from the editor still needs the matching build, so point the folder at that
build if you want both together.

## Downloads

Starting a download adds it to **Downloads** and hands you back the menu, with a live status line on top.
Queue as many as you like, they run one at a time. Pause, resume, reorder or cancel them from the
Downloads screen, and close the app whenever, the queue is offered back next time you open it.

A pause survives closing the app. If you close it mid-download, the download is offered back on the next
start, and you can choose to delete what it created instead. **Cancel** keeps what is downloaded,
**Cancel and delete** removes only the files that download created. Files that were already in the folder
are never touched.

Press **L** in Downloads to limit the speed, it works right away. Press **S** to start a download later, at
a time like `01:00`, `7pm` or `in 2h`. The PC stays awake until then.

While one runs it eases off when Fortnite is open, when other programs max out the CPU or when memory is
nearly full, and speeds back up after. Turn that off in **Settings**. Downloads from other windows take
turns with yours instead of fighting over bandwidth.

### Background and notifications

Press **Ctrl+B** in the menu or in Downloads and the window closes while the downloads carry on. A tray
icon next to the clock shows what is going on: hover it for the queue, click it to bring the window back,
right click to pause or stop. The background copy uses fewer workers and a lower priority, so the PC
stays smooth. Opening the app again offers to bring the downloads back into the window.

Everything here is off until you turn it on in **Settings**, **Background and notifications**:

- the tray icon while the window is open
- pop-ups when each build or the whole queue is done, at 25, 50, 75 or 90%, and when something fails
- what clicking a pop-up does, open the build folder or the app
- close the app, sleep or shut down once everything is done, with 60 seconds to cancel
- a separate speed limit for the background

Pop-ups wait while you play fullscreen and show once you are back.

<img src="docs/screenshots/background-settings.png" alt="Background and notifications settings" width="760">

### Disk guard and dropped connections

A download pauses on its own when the drive gets below 5 GiB free, change or turn that off in
**Settings**. When the internet drops, downloads wait and carry on by themselves once it is back.

## Something went wrong

Press **C** when an error shows up, pick **Copy an error report** on a failed download, or use **Copy the last
error** in **Settings**, then paste it into your issue (Windows only). Your username and PC name are left out.
Everything is also saved to `%LOCALAPPDATA%\LegendarySharp\log.txt`, or
`~/.local/share/LegendarySharp/log.txt` on Linux, so attach that there.

## Build it

Needs the .NET 10 SDK. A Release build publishes the native single file exe automatically and drops it
in `publish/`, as `LegendarySharp.exe` on Windows and `LegendarySharp` on Linux.

```bash
dotnet build "Legendary Sharp/Legendary Sharp.csproj" -c Release
```

The native step needs the Visual Studio C++ build tools. Without them the build still succeeds, it
just warns and leaves you the managed build. Skip it deliberately with `-p:PublishAfterBuild=false`.

On Linux the native step needs clang and the zlib dev package instead. For an AppImage run
`packaging/linux/build-appimage.sh`. It builds inside an Ubuntu 22.04 container (needs podman or docker),
so the result runs on any distro with glibc 2.35 or newer, and drops it in `publish/`.

Debug builds never publish.

## Contributing

Pull requests are welcome. Most useful are fixes, and reports of builds that download differently from
what [docs/BUILDS.md](docs/BUILDS.md) says.

The code has no comments by design. If something needs one to be understood, it needs renaming.

## Credits

- [derrod](https://github.com/derrod) for [legendary](https://github.com/legendary-gl/legendary), where the manifest
  and chunk formats were worked out. Independent implementation, no code shared.
- [polynite/fn-releases](https://github.com/polynite/fn-releases),
  [VastBlast/FortniteManifestArchive](https://github.com/VastBlast/FortniteManifestArchive) and
  [Mast3rGamers/UEFN-releases](https://github.com/Mast3rGamers/UEFN-releases) for the manifest archives.
- Helix, for which builds still download in full and which tags each era needs.
- [burlone0](https://github.com/burlone0) for mid-file resume, uninstall, changing install tags,
  adding existing builds, and Linux support.

## License

MIT. Free to use, modify and redistribute, including commercially. The only condition is that the
copyright notice and licence stay with it, so credit comes back to this repo.

legendary is GPL-3.0, but none of its code is here. This is an independent implementation of Epic's
file formats, which are not copyrightable. Only the name of the project is re-used.
