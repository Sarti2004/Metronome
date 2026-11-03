# Magnifier for Macro Deck 3

Press a deck key to get a lens that follows the pointer and magnifies a selected application, such as the
score in Dorico. The lens is click-through, so the application keeps receiving your clicks, and the pixel at
the centre of the lens is exactly where a click lands.

Runs on macOS and on Windows 10 version 1703 or later.

## Usage

Add the **Magnifier** action to a key and press it:

- The lens appears when the pointer is over a window of the selected application, and hides when it leaves
  or when something else covers that window.
- Press the key again to turn it off and release the capture. It also stops when the application quits, or
  when you stop the capture from the macOS menu bar.

| Setting | Default | Notes |
| --- | --- | --- |
| Command | Toggle | Toggle, turn on or turn off |
| Application | `Dorico*` | Application name, macOS bundle identifier or Windows executable name; a trailing `*` matches by prefix |
| Zoom | 2x | 1.25x to 6x |
| Lens shape | Rounded rectangle | Or circle, which uses the smaller of the two sizes |
| Lens width and height | 560 x 320 | In screen points |

The lens magnifies the pixels the application drew, not the score's vector notation. On a Retina or high-DPI
display 2x shows native pixels and stays sharp. On a 1x display every zoom level has to invent pixels. On macOS
the lens uses a Lanczos3 scaler to keep edges as crisp as it can; on Windows the system compositor does the
scaling. Neither can add detail that was never drawn.

## macOS permission

The plugin never asks for a permission. How the lens reaches a window depends on whether Macro Deck happens to
have **Screen Recording**:

| | Without Screen Recording | With Screen Recording |
| --- | --- | --- |
| First press | The system window picker opens; click the window | The lens starts straight away |
| Later presses | Toggle straight away | Toggle straight away |
| Windows | Only the one you chose | Every window of the selected application |
| When it asks again | After the chosen window closes or Macro Deck restarts | Never |

To follow every window, allow Macro Deck under System Settings, Privacy & Security, Screen Recording, then
restart Macro Deck. The picker needs macOS 14 or later; on older versions Screen Recording is required.

Expect the system's screen capture indicator in the menu bar while the magnifier is on. With Screen Recording,
newer macOS versions may also ask you to confirm the permission again from time to time.

## Windows

No permission is needed. The lens uses a DWM thumbnail, so the compositor draws the selected window directly and
nothing is captured or recorded. The lens hides over menus, dialogs and tool windows, and follows the pointer
between the application's main windows.

## Installation

1. Open Macro Deck on your PC.
2. Go to `Store`.
3. Search for `Magnifier`.
4. Click `Install`.

## Development

```bash
dotnet build
dotnet test
dotnet tool restore
dotnet macrodeck-plugin test --project src
dotnet macrodeck-plugin build --source src --output <directory outside the repository>
```

The rules for changing the code are in `AGENTS.md`. To test the permission and picker paths for real, install
the built `.macroDeckPlugin` rather than debugging, because macOS attributes Screen Recording to whichever app
launched the process.

## License

MIT
