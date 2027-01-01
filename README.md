<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.png">
    <img src="SimpleFans/SimpleFans.png" alt="SimpleFans" width="240">
  </picture>
  <br>
  Control your fans and see live temperatures on 64-bit Windows (x64).
  <br>
  By <a href="https://github.com/mitchellcirey">@mitchellcirey</a>
</p>

## Get started

1. Install the [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe). Install [PawnIO](https://pawnio.eu/) for motherboard fans.
2. Run the **[SimpleFans installer](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SetUpSimpleFans.exe)** to start on **Auto** when you sign in, or [run without installing](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SimpleFans.exe).
3. Click the fan icon by the clock. Drag a slider to set the speed or choose **Auto**.

<p align="center">
  <img src="docs/simple-fans.png" alt="SimpleFans in dark mode with both fan controls on Auto and seven live temperature readings" width="620">
</p>

Close the window to keep SimpleFans running by the clock. Updates download automatically. Open **Patch notes** to see what changed.

## Widget

Open **Widget** to change the text size, colors, and readings. Choose **Move widget**, drag it where you want it, then let go to lock it there.

<details>
<summary>See the widget settings</summary>

<img src="docs/widget.png" alt="SimpleFans widget controls with a live preview and four corner shortcuts" width="620">

</details>

## SF MCP

Open **SF MCP**, turn on your app, then reopen it. Ask **“What are my PC temperatures?”**

Choose Codex, Claude Desktop, Claude Code, Google Antigravity, Gemini CLI or Grok Build / Cursor. Grok Build and Cursor share a switch.

Apps can read temperatures while SimpleFans is running. They can’t change fan speeds. Turn a switch off to stop sharing.

Using a web chat? Click **Copy temps** and paste the readings into your message.

<details>
<summary>See SF MCP</summary>

<img src="docs/sf-mcp.png" alt="SF MCP with switches for each connection and a Copy temps button" width="620">

</details>

## Missing a fan?

SimpleFans scans when it starts. Open **Hardware** to see what it found. After connecting a fan or installing a driver, switch to **Auto** and click **Scan again**.

Several fans can share one slider. **View only** means SimpleFans can read the speed but can’t change it. Some laptops keep fan control locked.

<details>
<summary>Supported hardware</summary>

SimpleFans checks Intel and AMD processors, Intel, AMD and NVIDIA graphics, and supported motherboard and USB fan controllers. It also shows drive and memory temperatures when available.

Speed control depends on the motherboard or graphics driver. Supported Radeon and NVIDIA cards can have sliders. USB hubs and identified pumps are view only.

</details>

<details>
<summary>Build from source</summary>

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run [`build.cmd`](build.cmd). The app and installer go in the `out` folder. Both include the SF MCP reader.

</details>
