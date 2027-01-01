@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet publish SimpleFans\SimpleFans.csproj -c Release -o out || goto failed
dotnet publish Setup\Setup.csproj -c Release -o out || goto failed
dotnet publish Codex\SimpleFans.Codex.csproj -c Release -o out || goto failed
echo Built SimpleFans.exe, SetUpSimpleFans.exe and SimpleFans.Codex.exe in the out folder.
popd
exit /b 0

:failed
echo Build failed. Check that the .NET 10 SDK is installed.
popd
exit /b 1
