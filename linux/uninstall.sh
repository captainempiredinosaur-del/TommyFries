#!/bin/sh
# Removes TommyFries. Your accounts and logins are kept unless you add --purge.
SHARE="${XDG_DATA_HOME:-$HOME/.local/share}"
rm -rf "$HOME/.local/lib/tommyfries"
rm -f "$HOME/.local/bin/tommyfries" "$SHARE/applications/tommyfries.desktop" "$SHARE/icons/hicolor/256x256/apps/tommyfries.png"
if [ "$1" = "--purge" ]; then
  rm -rf "$SHARE/tommyfries"
  echo "TommyFries and all its accounts and logins were removed."
else
  echo "TommyFries was removed. Your accounts and logins are still in $SHARE/tommyfries"
  echo "(run ./uninstall.sh --purge to delete them too)."
fi
