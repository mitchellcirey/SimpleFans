<img src="SimpleFans/SimpleFans.png" alt="SimpleFans" width="232">

[Download for Windows](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SetUpSimpleFans.exe) · [Run without installing](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SimpleFans.exe)

Leave the fans on **Auto** or drag a slider. Closing the window sends it to the tray. Pick dark or light mode in **Settings**.

![Simple Fans with both controls on Auto and live temperatures below](docs/simple-fans.png)

You'll need the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0/runtime). For motherboard fans, install [PawnIO](https://pawnio.eu/) too.

It finds fans on supported AMD Radeon cards and motherboards with an NCT6779D chip. Some fans share a control. Tested on an ASRock B450M Steel Legend with a Radeon RX 6600.

Updates download automatically. Click **Check for updates** at the bottom to check now.

To build it yourself, install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run `build.cmd`.
