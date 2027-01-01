<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.png">
    <img src="SimpleFans/SimpleFans.png" alt="SimpleFans" width="240">
  </picture>
  <br>
  Control your fans and see live temperatures on Windows.
</p>

## Get started

1. Install the [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe). Install [PawnIO](https://pawnio.eu/) for motherboard fans.
2. Run the **[SimpleFans installer](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SetUpSimpleFans.exe)** to start on **Auto** when you sign in, or [run without installing](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SimpleFans.exe).
3. Click the fan icon by the clock. Drag a slider to set the speed or choose **Auto**.

<p align="center">
  <img src="docs/simple-fans.png" alt="SimpleFans in dark mode with both fan controls on Auto and seven live temperature readings" width="620">
</p>

Close the window to keep SimpleFans running by the clock. Updates download automatically.

## Widget

Open **Widget** to change the text size, colors, and readings. Choose **Move widget**, drag it where you want it, then let go to lock it there.

<details>
<summary>See the widget settings</summary>

<img src="docs/widget.png" alt="SimpleFans widget controls with a live preview and four corner shortcuts" width="620">

</details>

## Codex

Turn on **Settings → Codex** in SimpleFans. Save [SimpleFans.Codex.exe](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SimpleFans.Codex.exe) somewhere permanent. In PowerShell, open that folder and run this once.

```powershell
codex mcp add simplefans -- (Resolve-Path .\SimpleFans.Codex.exe).Path
```

Open a new Codex chat and ask **“What are my PC temperatures?”** It can read live temperatures while SimpleFans is running. It can’t change fan speeds. Turn the switch off to stop sharing.

## Missing a fan?

Several fans can share one slider. Check **Other fans** for connections that don’t report a speed.

<details>
<summary>Supported hardware</summary>

SimpleFans detects fans on supported AMD Radeon cards and motherboards with an NCT6779D chip. Tested on an ASRock B450M Steel Legend with a Radeon RX 6600.

</details>

<details>
<summary>Build from source</summary>

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run [`build.cmd`](build.cmd). The app, installer, and optional Codex reader go in the `out` folder.

</details>
