TommyFries 1.2.0 for Linux
==========================
A small, fast browser built around accounts instead of tabs.
Every account in the sidebar has its own sealed login, so you can keep as many
X/Twitter, DeviantArt, Gmail or Yahoo accounts as you like.


INSTALL
-------
Debian, Ubuntu, Linux Mint, Pop!_OS, Zorin...:
  Download tommyfries_1.2.0_all.deb and double-click it, or run:
    sudo apt install ./tommyfries_1.2.0_all.deb
  It pulls in everything it needs and adds TommyFries to your app menu.

Fedora, Arch, openSUSE and others (this .tar.gz):
  1. Install GTK 3 and WebKitGTK for Python:
       Fedora:   sudo dnf install python3-gobject gtk3 webkit2gtk4.1
       Arch:     sudo pacman -S python-gobject gtk3 webkit2gtk-4.1
       openSUSE: sudo zypper install python3-gobject python3-gobject-cairo typelib-1_0-Gtk-3_0 typelib-1_0-WebKit2-4_1
  2. Unpack this folder and run:  ./install.sh
     (installs for your user only, adds TommyFries to your app menu)
  Or run it without installing:   python3 tommyfries.py

Needs WebKitGTK 2.40 or newer (any distro from 2023 on).


WHAT IT DOES
------------
- ACCOUNTS and EMAIL sections in the sidebar. The + on a section adds to it.
  Email has one-click Gmail, Yahoo Mail, GuerrillaMail, Outlook and Proton Mail.
- Each account has its own cookies, site data and cache. Accounts never see
  each other.
- Accounts you are not looking at go to sleep (unloaded, no memory) but stay
  logged in. The footer shows how many are awake and the memory used.
- Never log out: logins stay after you close and reopen TommyFries.
- Unread counts on email accounts. Right-click > "Keep awake" keeps an inbox
  live in the background.
- Built-in ad and popup blocker (the same list as the Windows version). Add your
  own domains in the menu > "Edit my extra blocklist". If a site breaks,
  right-click its account > "Block ads and popups here" to turn it off there.

Differences from the Windows version: the Linux browser engine has no built-in
password saving (use your password manager), and the footer counts blocked
popups but not blocked ads, because the engine blocks ads silently.

Shortcuts: Ctrl+1..9 switch account, Ctrl+N add account, Ctrl+L address bar,
F5 reload, Alt+Left/Right back/forward, F12 developer tools.


WHERE YOUR DATA IS
------------------
~/.local/share/tommyfries
Portable mode: put an empty file named portable.txt next to tommyfries.py and
everything is kept in a "data" folder beside it instead.


UNINSTALL
---------
.deb:     sudo apt remove tommyfries
.tar.gz:  ./uninstall.sh          (add --purge to delete accounts and logins too)
Accounts and logins live in ~/.local/share/tommyfries until you delete them.

(c) 2026 captainempiredinosaur-del. All rights reserved.
https://github.com/captainempiredinosaur-del/TommyFries
