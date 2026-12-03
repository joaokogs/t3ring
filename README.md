# T3 Rings

A small Logitech plugin that puts the handful of T3 Code actions you reach for most on the **MX Actions Ring** and the **MX Creative Keypad**:

- **New Thread** — brings T3 Code to the front and opens its **new-thread draft**, exactly like the sidebar button (including the project picker). Nothing is created until you send.
- **Commit** — commits the open thread's checkout; T3 Code writes the message unless one is configured.
- **Push** — pushes the current branch.
- **Create PR** — creates the pull request for the current branch.
- **Settings** — pair this plugin with a T3 Code environment (pair link) and disconnect.

It talks to T3 Code through the same client API its own web and mobile clients use: pair link → Bearer session → WebSocket RPC. No dependency on the T3 Code repo, no Node sidecar, no screen scraping. Standalone C# on `net10.0`.

Independent project. Not affiliated with T3 Code, Logitech or Elgato. T3 Code is MIT; this plugin is MIT.

## Download

Get the latest build from [Releases](https://github.com/joaokogs/t3ring/releases/latest):

| Asset | What it is |
| --- | --- |
| [`T3Rings.lplug4`](https://github.com/joaokogs/t3ring/releases/latest/download/T3Rings.lplug4) | The plugin package. Install it on the computer that has the ring/keypad. |
| [`T3Rings-0.1.0.zip`](https://github.com/joaokogs/t3ring/releases/latest/download/T3Rings-0.1.0.zip) | The package plus `INSTALL.txt` and this README. |
| [`T3Rings-ActionsRing.lp5`](https://github.com/joaokogs/t3ring/releases/latest/download/T3Rings-ActionsRing.lp5) | Default profile for the MX Creative Actions Ring. |
| [`T3Rings-MXCreativeKeypad.lp5`](https://github.com/joaokogs/t3ring/releases/latest/download/T3Rings-MXCreativeKeypad.lp5) | Default profile for the MX Creative Keypad. |

Each computer needs its own pair link; do not copy `settings.json` between machines.

## How it works

1. **Pair once.** In T3 Code open **Settings → Sharing & access** and create a pair link. Press **Settings** on the ring (or run the plugin's Settings action) and paste the link.
2. **Open a thread** in T3 Code. Git actions use the thread you opened last, in its worktree or project root.
3. **Press an action.** On the Actions Ring a click is the confirmation. On the MX Keypad, Push and Create PR require a short hold (700 ms) so they are not fired by accident.
4. **New Thread** focuses the T3 Code window and runs the app's own `chat.new` shortcut (read from `~/.t3/userdata/keybindings.json`, default `mod+shift+o`, then `mod+n`). It opens the same draft and project picker as the sidebar's pencil button; nothing is sent until you press Send. If the terminal has focus in T3 Code, click the composer once before using it.

The plugin asks for `orchestration:read`, `orchestration:operate` and `source-control:write` when it spends the pair link. The token is stored in the plugin's data directory (`%LOCALAPPDATA%\Logi\LogiPluginService\PluginData\T3Rings\settings.json` on Windows). Revoke it in T3 Code at any time under **Settings → Sharing & access**.

## Build

Requirements: .NET 10 SDK and LogiPluginTool (`dotnet tool install --global LogiPluginTool`).

```powershell
npm install          # only needed to regenerate the icons and profiles
npm run assets       # writes metadata/Icon256x256.png, action symbols and profiles/*.lp5
npm run pack         # builds Release and writes dist/T3Rings.lplug4
npm run deploy       # same, then installs it with LogiPluginTool install
```

If `dotnet` or `logiplugintool` are not on `PATH`, point the scripts at them:

```powershell
$env:DOTNET = "C:\path\to\dotnet.exe"
$env:LOGIPLUGINTOOL = "C:\path\to\LogiPluginTool.dll"   # the .dll is run through $env:DOTNET
npm run deploy
```

For development, `dotnet build src/T3RingsPlugin.csproj` (Debug) writes a `T3RingsPlugin.link` into the Logi plugin folder and asks Logi Plugin Service to reload it, like Logi's own template. Release builds (and `npm run pack`) never create that link.

## Install

Requires Logi Options+ with Logi Plugin Service 6.4 or newer.

1. Download `T3Rings.lplug4` from [Releases](https://github.com/joaokogs/t3ring/releases/latest/download/T3Rings.lplug4) and install it: double-click the file, or run `LogiPluginTool install T3Rings.lplug4`. Let the installer prompt finish. From source, `npm run deploy` does the same after building.
2. In Logi Options+, open the **T3 Code** app profile and pick **T3 Rings** on the Actions Ring, or add any of the actions manually. If Options+ already made a T3 Code profile for another plugin (for example Turnkey), switch that app's profile to **T3 Rings**. If the profile is missing, import `T3Rings-ActionsRing.lp5` or `T3Rings-MXCreativeKeypad.lp5` from the same release.
3. Open **Settings → Sharing & access** in T3 Code, create a pair link, then press **T3 Rings Settings** (on the ring) and paste the link into the page that opens.

If the browser page doesn't open, the plugin log is at
`%LOCALAPPDATA%\Logi\LogiPluginService\Logs\plugin_logs\T3Rings.log`.

## Layout

```
src/                     the plugin (C#)
  Actions/               one Logi action per file
  T3/                    pair link, token exchange, WebSocket RPC
  package/               manifest, action symbols, default profiles
scripts/                 asset and profile generators
assets/                  source SVGs
tools/probe/             a dev harness that exercises the T3 client with a pair link
```

## Notes and limits

- Windows and macOS share the same manifest; pairing and RPC work on both. The Windows app is detected under `%LOCALAPPDATA%\Programs`.
- New Thread is the only local action: it needs the T3 Code desktop app on this computer and, on macOS, Accessibility permission for T3 Rings (System Settings → Privacy & Security → Accessibility) so it can send the app's shortcut. The other actions keep working against a remote environment without a local app.
- The pairing page listens on `127.0.0.1` only, lives for 15 minutes, uses a random path, and rejects cross-site form posts. The Bearer token is stored as JSON in the plugin data directory (user-only ACL); revoke it any time under **Settings → Sharing & access** in T3 Code. Pairing over a non-loopback address uses the pair link's scheme — prefer T3 Connect or Tailscale HTTPS for remote machines.
- The plugin resolves the "open thread" the way T3 Code's shell reports it: the thread with the newest `openedAt`.
- `Create PR` uses T3 Code's `create_pr` stacked action, so T3 Code decides the base branch, title and body.
- Release builds are not signed by Logitech; install the `.lplug4` directly in Options+ for personal use.

## License

MIT. The Windows app-detection and Logi project layout follow the Logitech Actions SDK template and the MIT-licensed Turnkey project (github.com/alejandrom2/turnkey).
