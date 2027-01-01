#!/bin/sh
# Installs the .NET SDK if needed, tests, then builds dist/Taliesin.
set -eu
cd "$(dirname "$0")"
SDK_MAJOR=10

has_sdk() { command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks | grep -q "^$SDK_MAJOR\."; }

if ! has_sdk; then
    echo "Installing the .NET $SDK_MAJOR SDK. You may be asked for your password."
    if command -v apt-get >/dev/null; then sudo apt-get update && sudo apt-get install -y "dotnet-sdk-$SDK_MAJOR.0" || true
    elif command -v dnf >/dev/null; then sudo dnf install -y "dotnet-sdk-$SDK_MAJOR.0" || true
    elif command -v pacman >/dev/null; then sudo pacman -S --needed "dotnet-sdk-$SDK_MAJOR.0" || true
    elif command -v zypper >/dev/null; then sudo zypper install "dotnet-sdk-$SDK_MAJOR.0" || true
    fi
    has_sdk || { echo "Install the .NET $SDK_MAJOR SDK by hand, then run this again."; exit 1; }
fi

case "$(uname -m)" in
    x86_64) target=linux-x64 ;;
    aarch64) target=linux-arm64 ;;
    *) echo "Unsupported processor: $(uname -m)"; exit 1 ;;
esac

dotnet run --project tests/Taliesin.Tests
dotnet publish src/Taliesin.App -c Release -r "$target" --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
cp src/Taliesin.App/Assets/Fonts/OFL.txt dist/OFL-AtkinsonHyperlegibleNext.txt
dotnet run --project tests/Taliesin.UiTests -- "$PWD/dist/screenshots"
echo "Done. Start it with: ./dist/Taliesin"
