#!/usr/bin/env python3
"""Builds the Linux downloads into linux/out/ on any OS (no dpkg needed):
   tommyfries_<ver>_all.deb, TommyFries-<ver>-linux.tar.gz, SHA256SUMS-linux.txt"""
import gzip, hashlib, io, os, re, shutil, tarfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "out")
VER = re.search(r'VERSION = "(.+?)"', open(os.path.join(HERE, "tommyfries.py"), encoding="utf-8").read()).group(1)
NOW = int(time.time())


def rd(name):
    with open(os.path.join(HERE, name), "rb") as f:
        return f.read().replace(b"\r\n", b"\n") if not name.endswith(".png") else f.read()


def tar_bytes(entries, prefix="./"):
    """entries: list of (path, bytes or None for a directory, mode)."""
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w", format=tarfile.GNU_FORMAT) as t:
        for path, data, mode in entries:
            ti = tarfile.TarInfo(prefix + path)
            ti.mtime, ti.uid, ti.gid, ti.uname, ti.gname, ti.mode = NOW, 0, 0, "root", "root", mode
            if data is None:
                ti.type = tarfile.DIRTYPE
                t.addfile(ti)
            else:
                ti.size = len(data)
                t.addfile(ti, io.BytesIO(data))
    return gzip.compress(buf.getvalue(), mtime=NOW)


def with_dirs(files):
    dirs = set()
    for path, _, _ in files:
        parts = path.split("/")[:-1]
        for i in range(1, len(parts) + 1):
            dirs.add("/".join(parts[:i]) + "/")
    return [(d, None, 0o755) for d in sorted(dirs)] + files


def ar_member(name, data):
    hdr = f"{name:<16}{NOW:<12}{0:<6}{0:<6}{100644:<8}{len(data):<10}`\n".encode()
    assert len(hdr) == 60
    return hdr + data + (b"\n" if len(data) % 2 else b"")


def build_deb():
    launcher = b'#!/bin/sh\nexec python3 /usr/share/tommyfries/tommyfries.py "$@"\n'
    files = [
        ("usr/bin/tommyfries", launcher, 0o755),
        ("usr/share/tommyfries/tommyfries.py", rd("tommyfries.py"), 0o644),
        ("usr/share/tommyfries/tommyfries.png", rd("tommyfries.png"), 0o644),
        ("usr/share/icons/hicolor/256x256/apps/tommyfries.png", rd("tommyfries.png"), 0o644),
        ("usr/share/applications/tommyfries.desktop", rd("tommyfries.desktop"), 0o644),
        ("usr/share/doc/tommyfries/README.txt", rd("README-linux.txt"), 0o644),
    ]
    size_kb = sum(len(d) for _, d, _ in files) // 1024 + 1
    control = f"""Package: tommyfries
Version: {VER}
Section: web
Priority: optional
Architecture: all
Installed-Size: {size_kb}
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, gir1.2-gtk-3.0, gir1.2-webkit2-4.1
Maintainer: captainempiredinosaur-del <226799391+captainempiredinosaur-del@users.noreply.github.com>
Homepage: https://github.com/captainempiredinosaur-del/TommyFries
Description: light browser built around accounts instead of tabs
 Every account in the sidebar has its own sealed login, so you can keep as
 many X/Twitter, DeviantArt, Gmail or Yahoo accounts as you like. Hidden
 accounts sleep and use no memory but stay logged in. Built-in ad and popup
 blocker.
""".encode()
    hook = (b"#!/bin/sh\nset -e\n"
            b"command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q /usr/share/applications || true\n"
            b"command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q /usr/share/icons/hicolor || true\n")
    md5 = "".join(f"{hashlib.md5(d).hexdigest()}  {p}\n" for p, d, _ in files).encode()
    ctrl = tar_bytes([("", None, 0o755), ("control", control, 0o644), ("md5sums", md5, 0o644),
                      ("postinst", hook, 0o755), ("postrm", hook, 0o755)])
    data = tar_bytes([("", None, 0o755)] + with_dirs(files))
    deb = b"!<arch>\n" + ar_member("debian-binary", b"2.0\n") + ar_member("control.tar.gz", ctrl) + ar_member("data.tar.gz", data)
    path = os.path.join(OUT, f"tommyfries_{VER}_all.deb")
    open(path, "wb").write(deb)
    return path


def build_tar():
    top = f"TommyFries-{VER}-linux/"
    files = [("tommyfries.py", rd("tommyfries.py"), 0o755), ("tommyfries.png", rd("tommyfries.png"), 0o644),
             ("tommyfries.desktop", rd("tommyfries.desktop"), 0o644), ("install.sh", rd("install.sh"), 0o755),
             ("uninstall.sh", rd("uninstall.sh"), 0o755), ("selftest.sh", rd("selftest.sh"), 0o755),
             ("README.txt", rd("README-linux.txt"), 0o644)]
    path = os.path.join(OUT, f"TommyFries-{VER}-linux.tar.gz")
    open(path, "wb").write(tar_bytes([("", None, 0o755)] + files, prefix=top))
    return path


if __name__ == "__main__":
    shutil.rmtree(OUT, ignore_errors=True)
    os.makedirs(OUT)
    outs = [build_deb(), build_tar()]
    with open(os.path.join(OUT, "SHA256SUMS-linux.txt"), "w", newline="\n") as f:
        for p in outs:
            line = f"{hashlib.sha256(open(p, 'rb').read()).hexdigest()}  {os.path.basename(p)}"
            f.write(line + "\n")
            print(line, f"({os.path.getsize(p):,} bytes)")
