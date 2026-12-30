#!/bin/sh
# Installs the latest Taliesin release and adds it to the application menu.
# Not used by CI or Release. Usage: sh install.sh [remove]
set -eu

repo=https://github.com/Nuadyr/Taliesin
exec_mode=755
data_mode=644
data=${XDG_DATA_HOME:-$HOME/.local/share}
bin=$HOME/.local/bin/taliesin
entry=$data/applications/taliesin.desktop
png=$data/icons/hicolor/512x512/apps/taliesin.png
svg=$data/icons/hicolor/scalable/apps/taliesin.svg

refresh() {
    ! command -v update-desktop-database >/dev/null || update-desktop-database "$data/applications"
}

if command -v apt-get >/dev/null && command -v dpkg >/dev/null; then debian=yes; else debian=; fi

if [ "${1:-}" = remove ]; then
    if [ -n "$debian" ] && dpkg -s taliesin >/dev/null 2>&1; then sudo apt-get remove taliesin; fi
    rm -f "$bin" "$entry" "$png" "$svg"
    [ ! -d "$data/applications" ] || refresh
    echo "Taliesin removed. Your documents and version history are kept."
    exit 0
fi

[ "$(uname -m)" = x86_64 ] || { echo "Releases are x86_64 only. Build from source: sh build.sh"; exit 1; }
if ldd --version 2>&1 | grep -qi musl; then echo "The release needs glibc, so it won't run on musl systems."; exit 1; fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"

if [ -n "$debian" ]; then
    latest=$(curl -fsSLI -o /dev/null -w '%{url_effective}' "$repo/releases/latest")
    tag=${latest##*/}
    deb=taliesin_${tag#v}_amd64.deb
    curl -fLO "$repo/releases/download/$tag/$deb"
    chmod "$exec_mode" "$work"
    sudo apt-get install "./$deb"
else
    image=Taliesin-x86_64.AppImage
    curl -fLO "$repo/releases/latest/download/$image"
    chmod "$exec_mode" "$image"
    # Unpacked rather than run as an AppImage, so FUSE isn't needed.
    "./$image" --appimage-extract >/dev/null
    usr=squashfs-root/usr
    install -Dm"$exec_mode" "$usr/bin/taliesin" "$bin"
    install -Dm"$data_mode" "$usr/share/applications/taliesin.desktop" "$entry"
    install -Dm"$data_mode" "$usr/share/icons/hicolor/512x512/apps/taliesin.png" "$png"
    install -Dm"$data_mode" "$usr/share/icons/hicolor/scalable/apps/taliesin.svg" "$svg"
    # The menu may not search ~/.local/bin, so use the full path.
    sed -i "s|^Exec=taliesin |Exec=\"$bin\" |" "$entry"
    refresh
fi

echo "Done. Taliesin is in your application menu, under Office."
