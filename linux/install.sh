#!/bin/sh
# TommyFries for Linux - installs for your user only (no sudo needed for TommyFries itself).
set -e
HERE=$(cd "$(dirname "$0")" && pwd)
APP="$HOME/.local/lib/tommyfries"
BIN="$HOME/.local/bin"
SHARE="${XDG_DATA_HOME:-$HOME/.local/share}"

if ! python3 -c 'import gi; gi.require_version("Gtk","3.0"); gi.require_version("WebKit2","4.1"); from gi.repository import Gtk, WebKit2' 2>/dev/null; then
  echo "TommyFries needs GTK 3 and WebKitGTK (WebKit2 4.1) for Python. Install them first:"
  echo
  ID=""; [ -r /etc/os-release ] && . /etc/os-release
  case "$ID $ID_LIKE" in
    *debian*|*ubuntu*) echo "  sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 gir1.2-webkit2-4.1" ;;
    *fedora*|*rhel*)   echo "  sudo dnf install python3-gobject gtk3 webkit2gtk4.1" ;;
    *arch*)            echo "  sudo pacman -S python-gobject gtk3 webkit2gtk-4.1" ;;
    *suse*)            echo "  sudo zypper install python3-gobject python3-gobject-cairo typelib-1_0-Gtk-3_0 typelib-1_0-WebKit2-4_1" ;;
    *) echo "  Debian/Ubuntu/Mint: sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 gir1.2-webkit2-4.1"
       echo "  Fedora:            sudo dnf install python3-gobject gtk3 webkit2gtk4.1"
       echo "  Arch:              sudo pacman -S python-gobject gtk3 webkit2gtk-4.1" ;;
  esac
  echo
  echo "Then run ./install.sh again."
  exit 1
fi

mkdir -p "$APP" "$BIN" "$SHARE/applications" "$SHARE/icons/hicolor/256x256/apps"
cp "$HERE/tommyfries.py" "$HERE/tommyfries.png" "$APP/"
printf '#!/bin/sh\nexec python3 "%s/tommyfries.py" "$@"\n' "$APP" > "$BIN/tommyfries"
chmod 755 "$BIN/tommyfries"
cp "$HERE/tommyfries.png" "$SHARE/icons/hicolor/256x256/apps/tommyfries.png"
sed "s|^Exec=.*|Exec=$BIN/tommyfries|" "$HERE/tommyfries.desktop" > "$SHARE/applications/tommyfries.desktop"
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$SHARE/applications" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$SHARE/icons/hicolor" || true

echo "TommyFries is installed. Open it from your app menu, or run: $BIN/tommyfries"
case ":$PATH:" in *":$BIN:"*) ;; *) echo "(Tip: $BIN is not on your PATH, so typing just 'tommyfries' won't work yet. The menu entry works.)";; esac
