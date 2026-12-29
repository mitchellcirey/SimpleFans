<img src="SimpleFans/SimpleFans.png" alt="SimpleFans" width="232">

[Download for Windows](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SetUpSimpleFans.exe) · [Run without installing](https://github.com/mitchellcirey/SimpleFans/releases/latest/download/SimpleFans.exe)

Check temperatures and adjust fan speeds in one window. Leave it on **Auto** or drag a slider. Closing the window sends it to the tray.

![Simple Fans with both controls on Auto and live temperatures below](docs/simple-fans.png)

You'll need the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0/runtime). For motherboard fans, install [PawnIO](https://pawnio.eu/) too.

It automatically finds fans on supported AMD Radeon cards and motherboards with an NCT6779D chip. Some fans share a control. I've tested it on an ASRock B450M Steel Legend with a Radeon RX 6600.

Updates download automatically. Right-click the fan by the clock to check now.

To build it yourself, install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run `build.cmd`.
