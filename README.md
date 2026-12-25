# OpenSafari

A Safari-style browser for Windows 10 and 11. Pages are drawn by WebKit, the engine Safari uses, in the Windows build that the [Playwright](https://playwright.dev) project publishes. The window is written in C# and WPF.

Maintained by Vexi (Dominik Pecka).

Not made by Apple and not connected with Apple. Safari is a trademark of Apple Inc.

## What it does

- Tabs, bookmarks, history, Reader, downloads, userscripts; light and dark. All data stays in the folder `profile` beside the program.
- Smoother scrolling and video: `build.cmd` patches the downloaded engine (`src/Engine.cs`).
- Streams H.264/AAC video from sites such as Twitch in WebKit, which has no Media Source Extensions in this build (`src/Stream.js`, `src/Stream.cs`).
- Opens YouTube and sites with copy-protected films in Microsoft Edge WebView2. Settings > Websites > Engine changes this for each site.
- Updates the engine by itself once a day, and only when the new one passes the self-test.

## Build and start

Needs 64-bit Windows, .NET Framework 4.8 and [Node.js](https://nodejs.org) 20 or newer. The C# compiler comes with Windows.

```
git clone https://github.com/VexisTheFox/OpenSafari.git
cd OpenSafari
npm ci
npm run engine
.\build.cmd
.\OpenSafari.cmd
```

## Test

The self-test drives the real window against a local web server. It needs two empty folders, so that it can't touch your own data. In a Command Prompt:

```
set OPENSAFARI_PROFILE=%TEMP%\opensafari-test
set OPENSAFARI_DOWNLOADS=%TEMP%\opensafari-test-downloads
mkdir "%OPENSAFARI_DOWNLOADS%"
start /wait "" browser\webkit-2413\OpenSafari.exe --selftest
echo %ERRORLEVEL%
```

The result is the number of failed checks. Set `OPENSAFARI_LOG` to a file name to get one line for each check.

## Your own pictures

Optional files in a folder `art` beside `build.cmd`:

- `Name.jpg` and `Name-small.jpg`: backgrounds for the start page.
- `OpenSafari.ico`: the program's icon.
- `icons.txt`: toolbar icons, one `Name=path data` on each line. The names are in `src/Window.xaml`.

## Known limits

- WebM-only and AV1 films don't play in WebKit.
- Live players that load less than about 4 seconds ahead may not start.
- Not tested on a real Windows 10 PC yet.

## Parts by others

- `src/Readability.js`: Arc90 and Mozilla, Apache License 2.0 (`src/Readability-LICENSE.md`).
- Most toolbar icons in `src/Window.xaml`: WebKit, © Apple Inc. (`src/WebKit-LICENSE.txt`).
- `lib/`: Microsoft WebView2 SDK (`lib/WebView2-LICENSE.txt`).
- `src/film.m4v`, `src/film.m4a`: four seconds of [Big Buck Bunny](https://peach.blender.org), © Blender Foundation, [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/).
