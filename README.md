<p align="center"><img src="src/fries.png" width="96" alt="TommyFries"></p>

<h1 align="center">TommyFries</h1>

<p align="center">A small, fast Windows browser built around <b>accounts instead of tabs</b>.<br>
Every account in the sidebar has its own sealed login, so you can keep as many X/Twitter, DeviantArt, Gmail or Yahoo accounts as you like.</p>

<p align="center"><a href="https://github.com/captainempiredinosaur-del/TommyFries/releases/latest"><b>⬇ Download the latest version</b></a></p>

---

## Features

- **Separate logins per account.** Each sidebar entry has its own cookies and saved passwords. Add the same site as many times as you want; the accounts never see each other.
- **Sleeping accounts use no memory.** Only the account on screen is loaded. Hidden ones freeze, then unload completely, and stay logged in. The footer shows awake/asleep counts and memory use.
- **Never log out.** Logins survive closing and reopening the browser.
- **Sort accounts your way.** Make your own sections (Art, Alts, Work…), then drag accounts between and within them. Right-click a section header to rename, move or delete it; deleting one never logs anything out.
- **Search Warrant.** The 🔍 button above the sections opens tabbed browsing with a cookie jar of its own, sealed off from all your accounts. `Ctrl+T` new tab, `Ctrl+W` close, `Ctrl+Tab` switch; tabs come back after a restart.
- **Mail Claw.** The ✉ button under Search Warrant shows every Gmail and Drifturr Mail account you've added in one scrollable list, each with its inbox underneath. Open or close each inbox, type an address to pin it to the top, click (or right-click) an address to copy it. Inboxes refresh every time you open it, and clicking a message opens it in its own account. Each inbox is read in the background with that account's own login, so your accounts aren't changed and nothing is marked read. Other inboxes (Yahoo, Proton, Outlook, GuerrillaMail) are listed with their address and unread count.
- **Copy email addresses.** Right-click any email account → *Copy email address* (if a Gmail or Drifturr address isn't known yet, TommyFries finds it without opening the account). Right-click a section → *Copy all email addresses*, one per line. Known addresses show under each account's name.
- **AI control (MCP).** ⚙ → *AI control (MCP)…* lets an AI app such as Claude Code or Claude Desktop browse for you: open accounts, read pages, click, type, scroll and take screenshots, all shown on screen. It's off until you switch it on, and it can only use the accounts you tick (the Search Warrant by default). It can never type into password, payment or one-time-code fields. The window has Copy buttons for the `claude mcp add` command and the Claude Desktop setting.
- **Proxy.** The ⚙ next to the title → *Proxy…*: HTTP, HTTPS, SOCKS5 or SOCKS4, with a Test button that shows the IP address sites will see. WebRTC is kept on the proxy too. Applies to every account after a quick restart (proxies with a username and password aren't supported yet).
- **One-click templates.** X/Twitter, DeviantArt, TikTok (opens the sign-up page first) and more for accounts.
- **ACCOUNTS and EMAIL sections.** One-click Gmail, Yahoo Mail, GuerrillaMail, Outlook, Proton Mail and Drifturr Mail, with unread-count badges. "Keep awake" keeps an inbox live in the background.
- **Built-in ad and popup blocker.** Ad, tracker and popunder networks are blocked before they download. Add your own domains, or switch blocking off for a single account.
- **Small and light.** Uses the Microsoft Edge WebView2 engine that already ships with Windows.

Keyboard: `Ctrl+1…9` switch account · `Ctrl+N` add account · `Ctrl+T` Search Warrant tab · `Ctrl+L` address bar · `F5` reload · `Alt+←/→` back/forward · `F12` developer tools.

## Install (Windows)

1. Download `TommyFries-x.y.z-win-x64.zip` from [Releases](https://github.com/captainempiredinosaur-del/TommyFries/releases/latest) and unzip it anywhere.
2. Run `TommyFries.exe`. No .NET install needed: it is built in.
3. Optional: **⚙** (next to the title) → *Create desktop & Start Menu shortcuts*.

Needs Windows 10/11 (64-bit) with the Microsoft Edge WebView2 Runtime (already part of Windows 11).

The exe isn't code-signed, so Windows SmartScreen may say *"Windows protected your PC"* the first time. Click **More info → Run anyway**. Each release lists the file's SHA-256 so you can check your copy: `certutil -hashfile TommyFries.exe SHA256`.

## Install (Linux) — beta, untested

> The Linux version is a separate app (GTK + WebKitGTK) with the same features. It has **not been run on a Linux machine yet**, so expect rough edges and please report problems in [Issues](https://github.com/captainempiredinosaur-del/TommyFries/issues).

- **Debian, Ubuntu, Mint, Pop!_OS:** download `tommyfries_1.2.0_all.deb` from the [1.2.0 release](https://github.com/captainempiredinosaur-del/TommyFries/releases/tag/v1.2.0), then double-click it or run `sudo apt install ./tommyfries_*_all.deb`.
- **Fedora, Arch, openSUSE and others:** download `TommyFries-1.2.0-linux.tar.gz` from the same release, install GTK 3 + WebKitGTK for Python (`sudo dnf install python3-gobject gtk3 webkit2gtk4.1` / `sudo pacman -S python-gobject gtk3 webkit2gtk-4.1`), unpack it and run `./install.sh`.

Needs WebKitGTK 2.40 or newer. The Linux version is still 1.2.0 (no custom sections, proxy or Search Warrant yet). Data lives in `~/.local/share/tommyfries`. Differences from Windows: no built-in password saving (use a password manager), and blocked ads aren't counted in the footer (blocked popups are).

## Your data (Windows)

**Your data** lives in `%LOCALAPPDATA%\TommyFries`. Put an empty `portable.txt` next to the exe to keep it in a `data` folder beside the exe instead. Logins are stored by the Edge engine, encrypted with your Windows account. TommyFries sends your data nowhere.

## Build from source

Windows: needs the .NET 8 SDK.

```powershell
cd src
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=true -o ..\out
```

Linux packages: `python3 linux/build.py` (works on any OS) writes the `.deb` and `.tar.gz` to `linux/out/`. Linux self-test (needs Xvfb): `bash linux/selftest.sh "python3 linux/tommyfries.py"`.

Built-in checks: `TommyFries.exe --selftest write <dir> <out.txt>`, then `--selftest read <dir> <out.txt>` (account isolation, sleeping, logins surviving a restart, ad and popup blocking), and `--selftest idle <dir> <out.txt>` (no UI repaints on an idle page).

## License

Copyright © 2026 captainempiredinosaur-del. **All rights reserved.**
You may download and use TommyFries. You may not copy, modify, or redistribute the code or the program without permission.
