# Simple Fans

Check temperatures and adjust fan speeds in one window. Leave it on **Auto** or drag a slider. Closing the window sends it to the tray.

![Simple Fans with both controls on Auto and live temperatures below](docs/simple-fans.png)

I've only tested it on an ASRock B450M Steel Legend with a Radeon RX 6600. Some fans share a control.

## Build it on Windows

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run `build.cmd`. You'll need [PawnIO](https://pawnio.eu/) for motherboard fans.

Open `SimpleFans.exe` in the `out` folder. Run `SetUpSimpleFans.exe` if you want it to start with Windows.
