#!/usr/bin/env python3
"""TommyFries for Linux - a small, fast browser built around accounts instead of tabs.

Every account in the sidebar gets its own WebKit data folder (cookies, storage, cache),
so the same site can be logged in as many times as you like. Accounts you are not looking
at are unloaded after a short idle time and use no memory, but stay logged in.

GTK 3 + WebKitGTK (WebKit2 4.1). Copyright (c) 2026 captainempiredinosaur-del. All rights reserved.
"""
import json
import os
import random
import re
import shutil
import string
import sys
import threading
import time
from urllib.parse import urlparse, quote_plus

VERSION = "1.2.0"
APP_DIR = os.path.dirname(os.path.abspath(__file__))

import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Pango", "1.0")
try:
    gi.require_version("WebKit2", "4.1")
except ValueError:
    gi.require_version("WebKit2", "4.0")
from gi.repository import Gdk, GdkPixbuf, Gio, GLib, Gtk, Pango, WebKit2  # noqa: E402

# ---------------------------------------------------------------- sections and presets

SECTIONS = [
    {"id": "accounts", "title": "ACCOUNTS", "add": "Add account",
     "hint": "Every account gets its own sealed cookie jar.\nAdd the same site as many times as you like.",
     "presets": [("X / Twitter", "https://x.com/"), ("DeviantArt", "https://www.deviantart.com/"),
                 ("UTTP Forum", "https://www.uttpforum.st/"), ("YouTube", "https://www.youtube.com/"),
                 ("Discord", "https://discord.com/app"), ("Reddit", "https://www.reddit.com/"),
                 ("Twitch", "https://www.twitch.tv/")]},
    {"id": "email", "title": "EMAIL", "add": "Add email",
     "hint": "Each inbox is sealed off from the others,\nso you can keep as many Gmail or Yahoo logins as you need.",
     "presets": [("Gmail", "https://mail.google.com/"), ("Yahoo Mail", "https://mail.yahoo.com/"),
                 ("GuerrillaMail", "https://www.guerrillamail.com/"), ("Outlook", "https://outlook.live.com/mail/"),
                 ("Proton Mail", "https://mail.proton.me/")]},
]
PALETTE = ["#F5B82E", "#D7372F", "#4CC38A", "#4C8DF5", "#B65CF5", "#F5784C", "#2EC4D7", "#E85C9E"]

_COUNT = re.compile(r"\((\d[\d,.]*)\s*(?:unread|new)?\)", re.I)
_ADDR = re.compile(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")


def parse_mail_title(title):
    """'Inbox (3) - me@gmail.com - Gmail' -> (3, 'me@gmail.com'). unread is None if the title says nothing."""
    unread = None
    m = _COUNT.search(title or "")
    if m:
        try:
            unread = int(m.group(1).replace(",", "").replace(".", ""))
        except ValueError:
            unread = None
    elif (title or "").lower().startswith("inbox"):
        unread = 0
    a = _ADDR.search(title or "")
    return unread, (a.group(0) if a else None)


# ---------------------------------------------------------------- ad blocker

AD_DOMAINS = """  # same list as the Windows version (src/AdBlock.cs)
doubleclick.net googlesyndication.com googleadservices.com adservice.google.com googletagservices.com
googletagmanager.com google-analytics.com 2mdn.net app-measurement.com admob.com amazon-adsystem.com assoc-
amazon.com adnxs.com adnxs-simple.com pubmatic.com rubiconproject.com openx.net casalemedia.com indexww.com
criteo.com criteo.net adform.net adsrvr.org smartadserver.com yieldmo.com sharethrough.com triplelift.com
3lift.com teads.tv media.net contextweb.com sovrn.com lijit.com gumgum.com bidswitch.net 33across.com
districtm.io emxdgt.com rhythmone.com spotxchange.com springserve.com stickyadstv.com undertone.com kargo.com
serving-sys.com flashtalking.com advertising.com adtechus.com zedo.com infolinks.com vibrantmedia.com
buysellads.com carbonads.com carbonads.net ads.yahoo.com ads.yap.yahoo.com analytics.yahoo.com bat.bing.com
an.facebook.com pixel.facebook.com ads-twitter.com static.ads-twitter.com ads.linkedin.com ads.pinterest.com
ads.tiktok.com analytics.tiktok.com an.yandex.ru mc.yandex.ru ad.mail.ru taboola.com outbrain.com
outbrainimg.com revcontent.com mgid.com zergnet.com zemanta.com nativo.com adskeeper.com adskeeper.co.uk
ezoic.net ezojs.com adthrive.com cafemedia.com mediavine.com moatads.com doubleverify.com adsafeprotected.com
scorecardresearch.com quantserve.com quantcount.com hotjar.com mouseflow.com crazyegg.com clarity.ms
bluekai.com krxd.net rlcdn.com agkn.com mathtag.com tapad.com adroll.com eyeota.net inmobi.com applovin.com
unityads.unity3d.com vungle.com chartboost.com adcolony.com mopub.com popads.net popcash.net propellerads.com
propellerclick.com onclickads.net onclkds.com adsterra.com adsterratech.com highperformanceformat.com
profitabledisplaynetwork.com exoclick.com exosrv.com realsrv.com magsrv.com juicyads.com trafficjunky.net
trafficjunky.com trafficstars.com tsyndicate.com hilltopads.net clickadu.com adcash.com admaven.com ad-
maven.com monetag.com richads.com galaksion.com evadav.com zeropark.com popmyads.com clickaine.com a-ads.com
coinzilla.com bitmedia.io
""".split()


class AdBlock:
    def __init__(self, data_dir):
        self.path = os.path.join(data_dir, "blocklist.txt")
        self.domains = set()
        self.load()

    def load(self):
        self.domains = set(AD_DOMAINS)
        if not os.path.exists(self.path):
            with open(self.path, "w", encoding="utf-8") as f:
                f.write("# TommyFries extra blocklist: one domain per line (hosts-file lines work too).\n"
                        "# Lines starting with # are ignored. Subdomains are blocked as well.\n"
                        "# example: annoying-ads.example\n")
        with open(self.path, encoding="utf-8", errors="replace") as f:
            for line in f:
                line = line.split("#", 1)[0].strip().lower()
                if not line:
                    continue
                parts = line.split()
                d = parts[-1] if len(parts) > 1 else parts[0]  # "0.0.0.0 ads.example" or "ads.example"
                d = d.strip(".")
                if re.fullmatch(r"[a-z0-9.-]+", d) and d not in ("localhost.localdomain", "0.0.0.0"):
                    self.domains.add(d)

    def is_blocked(self, url):
        host = (urlparse(url).hostname or "").lower()
        while host:
            if host in self.domains:
                return True
            if "." not in host:
                return False
            host = host.split(".", 1)[1]
            if "." not in host and host not in self.domains:  # never match a bare TLD
                return False
        return False

    def rules_json(self):
        rules = [{"trigger": {"url-filter": r"^[^:]+://+([^:/]+\.)?" + d.replace(".", r"\.") + r"[:/]"},
                  "action": {"type": "block"}} for d in sorted(self.domains)]
        return json.dumps(rules)


COSMETIC_CSS = """
ins.adsbygoogle, .adsbygoogle, [id^="google_ads_iframe"], [id^="div-gpt-ad"],
iframe[src*="doubleclick.net"], iframe[src*="googlesyndication"], iframe[id^="google_ads"],
[id^="taboola-"], .trc_related_container, .OUTBRAIN, amp-ad, amp-embed[type="taboola"],
#carbonads, [id^="mgid_"], [id^="ezoic-pub-ad"], .ezoic-ad, [class^="adthrive"], .adthrive-ad,
[data-ad-slot], [data-ad-unit], [data-google-query-id] { display: none !important; }
"""

# ---------------------------------------------------------------- storage


def resolve_data_dir():
    """Next to the app if a data folder already exists there or portable.txt sits beside it,
    otherwise the user's own ~/.local/share/tommyfries."""
    local = os.path.join(APP_DIR, "data")
    if os.path.exists(os.path.join(local, "accounts.json")) or os.path.exists(os.path.join(APP_DIR, "portable.txt")):
        return local
    base = os.environ.get("XDG_DATA_HOME") or os.path.join(os.path.expanduser("~"), ".local", "share")
    return os.path.join(base, "tommyfries")


def normalize_url(text):
    text = (text or "").strip()
    if not text:
        return ""
    if re.match(r"^[a-zA-Z][a-zA-Z0-9+.-]*:", text):
        return text
    return "https://" + text


ACCOUNT_DEFAULTS = {"Id": "", "Name": "", "HomeUrl": "", "LastUrl": None, "Color": "#F5B82E", "NeverLogOut": True,
                    "Group": "accounts", "KeepAwake": False, "BlockAds": True, "Unread": 0, "Detected": None}


class Store:
    def __init__(self, data_dir, selftest=False):
        self.dir = data_dir
        os.makedirs(data_dir, exist_ok=True)
        self.path = os.path.join(data_dir, "accounts.json")
        data = None
        if os.path.exists(self.path):
            try:
                with open(self.path, encoding="utf-8") as f:
                    data = json.load(f)
            except (OSError, ValueError):
                data = None
        if not data:
            data = {"Accounts": self.seed(selftest)}
        data.setdefault("Accounts", [])
        data.setdefault("LastAccountId", None)
        data.setdefault("IdleUnloadSeconds", 20)
        data.setdefault("BlockAds", True)
        data.setdefault("Collapsed", [])
        data.setdefault("SearchUrl", "https://duckduckgo.com/?q=")
        data.setdefault("Window", None)
        for a in data["Accounts"]:
            for k, v in ACCOUNT_DEFAULTS.items():
                a.setdefault(k, v)
        self.data = data
        self._pending = False
        self.save()

    @staticmethod
    def seed(selftest):
        if selftest:
            return [dict(ACCOUNT_DEFAULTS, Id="test-a", Name="Test A", HomeUrl="about:blank", Color="#D7372F"),
                    dict(ACCOUNT_DEFAULTS, Id="test-b", Name="Test B", HomeUrl="about:blank", Color="#4CC38A",
                         BlockAds=False)]
        return [dict(ACCOUNT_DEFAULTS, Id="uttp", Name="UTTP Forum", HomeUrl="https://www.uttpforum.st/", Color="#D7372F"),
                dict(ACCOUNT_DEFAULTS, Id="deviantart", Name="DeviantArt", HomeUrl="https://www.deviantart.com/",
                     Color="#05CC47")]

    @property
    def accounts(self):
        return self.data["Accounts"]

    def get(self, aid):
        return next((a for a in self.accounts if a["Id"] == aid), None)

    def save(self):
        tmp = self.path + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(self.data, f, indent=2)
        os.replace(tmp, self.path)

    def save_soon(self):
        if self._pending:
            return
        self._pending = True

        def go():
            self._pending = False
            self.save()
            return False
        GLib.timeout_add(600, go)

    @staticmethod
    def new_id():
        return "acct-" + "".join(random.choice(string.ascii_lowercase + string.digits) for _ in range(6))


# ---------------------------------------------------------------- process info (memory footer, self-test)


def _children_map():
    kids = {}
    for p in os.listdir("/proc"):
        if not p.isdigit():
            continue
        try:
            with open(f"/proc/{p}/stat") as f:
                st = f.read()
            ppid = int(st[st.rindex(")") + 2:].split()[1])
            kids.setdefault(ppid, []).append(int(p))
        except (OSError, ValueError, IndexError):
            pass
    return kids


def descendants(root=None):
    root = root or os.getpid()
    kids = _children_map()
    out, todo = [], [root]
    while todo:
        for c in kids.get(todo.pop(), []):
            out.append(c)
            todo.append(c)
    return out


def proc_comm(pid):
    try:
        with open(f"/proc/{pid}/comm") as f:
            return f.read().strip()
    except OSError:
        return ""


def web_process_count():
    return sum(1 for p in descendants() if proc_comm(p).startswith("WebKitWebProces"))


def proc_memory_kb(pid):
    for name, key in (("smaps_rollup", "Pss:"), ("status", "VmRSS:")):
        try:
            with open(f"/proc/{pid}/{name}") as f:
                for line in f:
                    if line.startswith(key):
                        return int(line.split()[1])
        except (OSError, ValueError):
            continue
    return 0


# ---------------------------------------------------------------- look

CSS = b"""
.tf-root { background-color: #17171a; color: #e8e8ea; }
.tf-side { background-color: #1e1e22; border-right: 1px solid #2a2a30; }
.tf-side list, .tf-side row { background-color: transparent; color: #e8e8ea; }
.tf-side row { border-radius: 8px; margin: 1px 6px; }
.tf-side row.tf-acct:hover { background-color: #26262c; }
.tf-side row.tf-acct:selected { background-color: #2f2f37; }
.tf-brand { font-weight: 800; font-size: 13pt; color: #f5b82e; }
.tf-header { color: #8a8a93; font-weight: bold; font-size: 8.5pt; }
.tf-header-unread { color: #d7372f; font-weight: bold; font-size: 8.5pt; }
.tf-hint { color: #8a8a93; font-size: 8.5pt; }
.tf-hint-title { color: #f5b82e; font-weight: bold; }
.tf-name { font-weight: 600; }
.tf-sub { color: #8a8a93; font-size: 8.5pt; }
.tf-pill { background-color: #d7372f; color: #ffffff; border-radius: 9px; padding: 0px 6px; font-size: 8pt; font-weight: bold; }
.tf-dot-awake { color: #4cc38a; font-size: 8pt; }
.tf-dot-keep { color: #f5b82e; font-size: 8pt; }
.tf-foot { color: #8a8a93; font-size: 8.5pt; }
.tf-bar { background-color: #1e1e22; border-bottom: 1px solid #2a2a30; }
.tf-bar button, .tf-side button { color: #e8e8ea; }
entry.tf-addr { background-color: #26262c; color: #e8e8ea; border: 1px solid #33333a; border-radius: 6px; }
progressbar.tf-prog trough { min-height: 2px; background-color: transparent; border: none; }
progressbar.tf-prog progress { min-height: 2px; background-color: #f5b82e; border: none; }
.tf-empty { color: #8a8a93; }
"""


def icon_path():
    for p in (os.path.join(APP_DIR, "tommyfries.png"), "/usr/share/icons/hicolor/256x256/apps/tommyfries.png"):
        if os.path.exists(p):
            return p
    return None


def flat_button(icon_name, tooltip, cb):
    b = Gtk.Button.new_from_icon_name(icon_name, Gtk.IconSize.BUTTON)
    b.set_relief(Gtk.ReliefStyle.NONE)
    b.set_tooltip_text(tooltip)
    b.set_can_focus(False)
    b.connect("clicked", lambda *_: cb())
    return b


# ---------------------------------------------------------------- sidebar rows


class HeaderRow(Gtk.ListBoxRow):
    def __init__(self, section):
        super().__init__()
        self.kind, self.section = "header", section
        self.set_selectable(False)
        box = Gtk.Box(spacing=6, margin_start=8, margin_end=2, margin_top=10, margin_bottom=2)
        self.chevron = Gtk.Label(xalign=0)
        self.chevron.get_style_context().add_class("tf-header")
        self.title = Gtk.Label(xalign=0)
        self.title.get_style_context().add_class("tf-header")
        self.unread = Gtk.Label(xalign=0)
        self.unread.get_style_context().add_class("tf-header-unread")
        self.plus = Gtk.Button(label="+")
        self.plus.set_relief(Gtk.ReliefStyle.NONE)
        self.plus.set_can_focus(False)
        self.plus.set_tooltip_text(section["add"])
        box.pack_start(self.chevron, False, False, 0)
        box.pack_start(self.title, False, False, 0)
        box.pack_start(self.unread, False, False, 0)
        box.pack_end(self.plus, False, False, 0)
        self.add(box)

    def update(self, count, unread, collapsed):
        self.chevron.set_text("\u25b8" if collapsed else "\u25be")
        self.title.set_text(f"{self.section['title']}  {count}")
        self.unread.set_text(f"{unread} unread" if unread else "")


class HintRow(Gtk.ListBoxRow):
    def __init__(self, section):
        super().__init__()
        self.kind, self.section = "hint", section
        self.set_selectable(False)
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2, margin_start=10, margin_end=8,
                      margin_top=4, margin_bottom=6)
        t = Gtk.Label(label="+ " + section["add"], xalign=0)
        t.get_style_context().add_class("tf-hint-title")
        h = Gtk.Label(label=section["hint"], xalign=0)
        h.set_line_wrap(True)
        h.get_style_context().add_class("tf-hint")
        box.pack_start(t, False, False, 0)
        box.pack_start(h, False, False, 0)
        self.add(box)


class AccountRow(Gtk.ListBoxRow):
    def __init__(self, acct):
        super().__init__()
        self.kind, self.acct = "account", acct
        self.get_style_context().add_class("tf-acct")
        box = Gtk.Box(spacing=9, margin_start=6, margin_end=8, margin_top=5, margin_bottom=5)
        self.badge = Gtk.Stack()
        self.badge.set_size_request(30, 30)
        self.letter = Gtk.Label()
        self.letter_css = Gtk.CssProvider()
        self.letter.get_style_context().add_provider(self.letter_css, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        self.letter.get_style_context().add_class("tf-badge")
        self.image = Gtk.Image()
        self.badge.add_named(self.letter, "letter")
        self.badge.add_named(self.image, "icon")
        text = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.name = Gtk.Label(xalign=0, ellipsize=Pango.EllipsizeMode.END)
        self.name.get_style_context().add_class("tf-name")
        self.sub = Gtk.Label(xalign=0, ellipsize=Pango.EllipsizeMode.END)
        self.sub.get_style_context().add_class("tf-sub")
        text.pack_start(self.name, False, False, 0)
        text.pack_start(self.sub, False, False, 0)
        self.pill = Gtk.Label()
        self.pill.get_style_context().add_class("tf-pill")
        self.pill.set_no_show_all(True)
        self.dot = Gtk.Label()
        box.pack_start(self.badge, False, False, 0)
        box.pack_start(text, True, True, 0)
        box.pack_end(self.dot, False, False, 0)
        box.pack_end(self.pill, False, False, 0)
        self.add(box)
        self._shown = {}

    def _set(self, key, value, fn):
        if self._shown.get(key) != value:
            self._shown[key] = value
            fn(value)

    def update(self, awake, icon_file):
        a = self.acct
        self._set("name", a["Name"], self.name.set_text)
        host = (urlparse(a.get("HomeUrl") or "").hostname or "").replace("www.", "")
        sub = a.get("Detected") or host
        if a.get("KeepAwake"):
            sub = sub + " \u00b7 kept awake"
        self._set("sub", sub, self.sub.set_text)
        self._set("color", a.get("Color"), lambda c: self.letter_css.load_from_data(
            (".tf-badge { background-color: %s; color: #ffffff; border-radius: 8px; font-weight: bold; }" % c).encode()))
        self._set("letter", (a["Name"][:1] or "?").upper(), self.letter.set_text)
        if icon_file and os.path.exists(icon_file):
            mtime = os.path.getmtime(icon_file)
            if self._shown.get("icon") != (icon_file, mtime):
                try:
                    pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(icon_file, 22, 22, True)
                    self.image.set_from_pixbuf(pb)
                    self._shown["icon"] = (icon_file, mtime)
                except GLib.Error:
                    pass
        self.badge.set_visible_child_name("icon" if "icon" in self._shown else "letter")
        unread = int(a.get("Unread") or 0)
        self._set("unread", unread, lambda u: (self.pill.set_text(str(u) if u < 1000 else "999+"),
                                                self.pill.set_visible(u > 0)))
        dot = ("\u25cf", "tf-dot-keep" if a.get("KeepAwake") else "tf-dot-awake") if awake else ("", "")

        def set_dot(d):
            ctx = self.dot.get_style_context()
            ctx.remove_class("tf-dot-awake")
            ctx.remove_class("tf-dot-keep")
            if d[1]:
                ctx.add_class(d[1])
            self.dot.set_text(d[0])
            self.dot.set_tooltip_text("awake" if d[0] else None)
        self._set("dot", dot, set_dot)


# ---------------------------------------------------------------- dialogs


def ask_text(parent, title, label, value=""):
    d = Gtk.Dialog(title=title, transient_for=parent, modal=True)
    d.add_buttons("Cancel", Gtk.ResponseType.CANCEL, "OK", Gtk.ResponseType.OK)
    d.set_default_response(Gtk.ResponseType.OK)
    box = d.get_content_area()
    box.set_spacing(8)
    box.set_border_width(14)
    box.pack_start(Gtk.Label(label=label, xalign=0), False, False, 0)
    e = Gtk.Entry(text=value, activates_default=True, width_chars=40)
    box.pack_start(e, False, False, 0)
    d.show_all()
    r = d.run()
    text = e.get_text().strip()
    d.destroy()
    return text if r == Gtk.ResponseType.OK and text else None


def confirm(parent, text, secondary=None):
    d = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.QUESTION,
                          buttons=Gtk.ButtonsType.OK_CANCEL, text=text)
    if secondary:
        d.format_secondary_text(secondary)
    r = d.run()
    d.destroy()
    return r == Gtk.ResponseType.OK


def info(parent, text, secondary=None):
    d = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.INFO,
                          buttons=Gtk.ButtonsType.OK, text=text)
    if secondary:
        d.format_secondary_text(secondary)
    d.run()
    d.destroy()


class AddDialog(Gtk.Dialog):
    def __init__(self, parent, section, accounts):
        super().__init__(title=section["add"], transient_for=parent, modal=True)
        self.accounts = accounts
        self.add_buttons("Cancel", Gtk.ResponseType.CANCEL, "Add", Gtk.ResponseType.OK)
        self.set_default_response(Gtk.ResponseType.OK)
        box = self.get_content_area()
        box.set_spacing(8)
        box.set_border_width(14)
        box.pack_start(Gtk.Label(label="Pick a site, or type your own:", xalign=0), False, False, 0)
        flow = Gtk.FlowBox(selection_mode=Gtk.SelectionMode.NONE, max_children_per_line=4, min_children_per_line=2)
        for name, url in section["presets"]:
            b = Gtk.Button(label=name)
            b.connect("clicked", self.pick, name, url)
            flow.add(b)
        box.pack_start(flow, False, False, 0)
        self.name = Gtk.Entry(placeholder_text="Name (e.g. Main account)", activates_default=True, width_chars=40)
        self.url = Gtk.Entry(placeholder_text="Home page (e.g. x.com)", activates_default=True)
        box.pack_start(Gtk.Label(label="Name", xalign=0), False, False, 0)
        box.pack_start(self.name, False, False, 0)
        box.pack_start(Gtk.Label(label="Home page", xalign=0), False, False, 0)
        box.pack_start(self.url, False, False, 0)
        self.show_all()

    def pick(self, _b, name, url):
        host = urlparse(url).hostname
        n = sum(1 for a in self.accounts if urlparse(a.get("HomeUrl") or "").hostname == host)
        self.name.set_text(name if n == 0 else f"{name} {n + 1}")
        self.url.set_text(url)

    def result(self):
        url = normalize_url(self.url.get_text())
        name = self.name.get_text().strip() or (urlparse(url).hostname or "").replace("www.", "")
        return (name, url) if url else None


# ---------------------------------------------------------------- one account = one session


class Session:
    def __init__(self, acct):
        self.acct = acct
        self.ctx = self.ucm = self.view = None
        self.hidden_since = None
        self.loading = False
        self.unloading = False
        self.has_filter = False


class MainWindow(Gtk.ApplicationWindow):
    def __init__(self, app, data_dir, selftest=None, out_file=None):
        super().__init__(application=app, title="TommyFries")
        self.app = app
        self.data_dir = data_dir
        self.selftest = selftest
        self.out_file = out_file
        self.log = []
        self.exit_code = 0
        self.closing = False
        self.popups_blocked = 0
        self.sessions = {}
        self.current = None
        self.filter = None
        self.rows = {}
        self.test_base = None

        if selftest in ("write", "read"):
            self.start_test_server()
            os.makedirs(data_dir, exist_ok=True)
            with open(os.path.join(data_dir, "blocklist.txt"), "w") as f:
                f.write("localhost\n")  # the self-test's stand-in for an ad server
        self.store = Store(data_dir, selftest is not None and selftest != "load")
        if self.test_base:
            for a in self.store.accounts:
                a["HomeUrl"], a["LastUrl"] = self.test_base + "/page", None
        self.adblock = AdBlock(data_dir)
        self.filter_store = WebKit2.UserContentFilterStore.new(os.path.join(data_dir, "filters"))
        self.compile_filter()
        self.watch_blocklist()

        self.build_ui()
        self.connect("delete-event", self.on_delete)
        self.connect("key-press-event", self.on_key)
        w = self.store.data.get("Window")
        if w and len(w) == 5:
            self.set_default_size(max(640, w[2]), max(420, w[3]))
            if w[4]:
                self.maximize()
        else:
            self.set_default_size(1280, 820)
        self.show_all()
        self.rebuild_list()

        first = self.store.get(self.store.data.get("LastAccountId")) or (self.store.accounts[0] if self.store.accounts else None)
        if selftest == "load":
            GLib.timeout_add(300, self.dump_rows)
        elif selftest in ("write", "read"):
            GLib.timeout_add_seconds(150, self.test_timeout)
            self.run_steps(self.test_write() if selftest == "write" else self.test_read())
        elif first:
            self.show_account(first)
        GLib.timeout_add_seconds(1, self.tick)
        GLib.timeout_add_seconds(30, self.persist_all_tick)
        GLib.timeout_add_seconds(2, self.update_footer)

    # ------------------------------------------------------------ UI

    def build_ui(self):
        prov = Gtk.CssProvider()
        prov.load_from_data(CSS)
        Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), prov, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        Gtk.Settings.get_default().set_property("gtk-application-prefer-dark-theme", True)
        ip = icon_path()
        if ip:
            self.set_icon_from_file(ip)

        root = Gtk.Box()
        root.get_style_context().add_class("tf-root")
        self.add(root)

        side = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        side.set_size_request(250, -1)
        side.get_style_context().add_class("tf-side")
        brand = Gtk.Box(spacing=8, margin_start=10, margin_end=4, margin_top=8, margin_bottom=4)
        if ip:
            brand.pack_start(Gtk.Image.new_from_pixbuf(GdkPixbuf.Pixbuf.new_from_file_at_scale(ip, 26, 26, True)),
                             False, False, 0)
        title = Gtk.Label(label="TommyFries", xalign=0)
        title.get_style_context().add_class("tf-brand")
        brand.pack_start(title, True, True, 0)
        menu_btn = Gtk.MenuButton()
        menu_btn.set_relief(Gtk.ReliefStyle.NONE)
        menu_btn.set_image(Gtk.Image.new_from_icon_name("open-menu-symbolic", Gtk.IconSize.BUTTON))
        menu_btn.set_tooltip_text("Menu")
        menu_btn.set_can_focus(False)
        menu_btn.set_popup(self.settings_menu())
        brand.pack_end(menu_btn, False, False, 0)
        side.pack_start(brand, False, False, 0)

        self.listbox = Gtk.ListBox()
        self.listbox.set_selection_mode(Gtk.SelectionMode.SINGLE)
        self.listbox.connect("row-activated", self.on_row_activated)
        self.listbox.connect("button-press-event", self.on_list_button)
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.add(self.listbox)
        side.pack_start(scroll, True, True, 0)
        self.footer = Gtk.Label(xalign=0, margin_start=12, margin_end=8, margin_top=6, margin_bottom=8)
        self.footer.get_style_context().add_class("tf-foot")
        side.pack_end(self.footer, False, False, 0)
        root.pack_start(side, False, False, 0)

        main = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        bar = Gtk.Box(spacing=2, margin_start=6, margin_end=6, margin_top=4, margin_bottom=4)
        bar_wrap = Gtk.Box()
        bar_wrap.get_style_context().add_class("tf-bar")
        bar_wrap.pack_start(bar, True, True, 0)
        self.back_btn = flat_button("go-previous-symbolic", "Back (Alt+Left)", self.go_back)
        self.fwd_btn = flat_button("go-next-symbolic", "Forward (Alt+Right)", self.go_forward)
        self.reload_btn = flat_button("view-refresh-symbolic", "Reload (F5)", self.reload)
        home_btn = flat_button("go-home-symbolic", "Account home page (Alt+Home)", self.go_home)
        self.address = Gtk.Entry(placeholder_text="Search or type an address")
        self.address.get_style_context().add_class("tf-addr")
        self.address.connect("activate", self.on_address)
        for b in (self.back_btn, self.fwd_btn, self.reload_btn, home_btn):
            bar.pack_start(b, False, False, 0)
        bar.pack_start(self.address, True, True, 4)
        main.pack_start(bar_wrap, False, False, 0)
        self.progress = Gtk.ProgressBar()
        self.progress.get_style_context().add_class("tf-prog")
        self.progress.set_no_show_all(True)
        main.pack_start(self.progress, False, False, 0)
        self.stack = Gtk.Stack()
        empty = Gtk.Label(label="Add an account with the + next to ACCOUNTS or EMAIL.")
        empty.get_style_context().add_class("tf-empty")
        self.stack.add_named(empty, "empty")
        main.pack_start(self.stack, True, True, 0)
        root.pack_start(main, True, True, 0)

    def settings_menu(self):
        m = Gtk.Menu()

        def item(label, cb):
            i = Gtk.MenuItem(label=label)
            i.connect("activate", lambda *_: cb())
            m.append(i)
            return i

        ads = Gtk.CheckMenuItem(label="Block ads and popups")
        ads.set_active(self.store.data["BlockAds"])
        ads.connect("toggled", lambda i: self.set_global_blocking(i.get_active()))
        m.append(ads)
        item("Edit my extra blocklist\u2026", self.edit_blocklist)
        m.append(Gtk.SeparatorMenuItem())
        sleep = Gtk.MenuItem(label="Sleep hidden accounts after")
        sub = Gtk.Menu()
        group = None
        for secs, label in ((10, "10 seconds"), (20, "20 seconds"), (60, "1 minute"), (300, "5 minutes"), (0, "Never")):
            r = Gtk.RadioMenuItem.new_with_label_from_widget(group, label)
            group = group or r
            r.set_active(self.store.data["IdleUnloadSeconds"] == secs)
            r.connect("toggled", lambda i, s=secs: i.get_active() and self.set_idle(s))
            sub.append(r)
        sleep.set_submenu(sub)
        m.append(sleep)
        item("Put hidden accounts to sleep now", self.sleep_now)
        m.append(Gtk.SeparatorMenuItem())
        item("Open data folder", lambda: self.open_path(self.data_dir))
        item("Keyboard shortcuts", self.show_shortcuts)
        item("About TommyFries", self.show_about)
        m.show_all()
        return m

    def account_menu(self, acct):
        m = Gtk.Menu()

        def item(label, cb):
            i = Gtk.MenuItem(label=label)
            i.connect("activate", lambda *_: cb())
            m.append(i)

        def check(label, key, after=None):
            i = Gtk.CheckMenuItem(label=label)
            i.set_active(bool(acct.get(key)))

            def toggled(w):
                acct[key] = w.get_active()
                self.store.save_soon()
                if after:
                    after()
                self.update_rows()
            i.connect("toggled", toggled)
            m.append(i)

        item("Open", lambda: self.show_account(acct))
        item("Rename\u2026", lambda: self.rename(acct))
        item("Change home page\u2026", lambda: self.change_home(acct))
        m.append(Gtk.SeparatorMenuItem())
        check("Never log out", "NeverLogOut")
        check("Keep awake (live unread count)", "KeepAwake")
        check("Block ads and popups here", "BlockAds", lambda: self.apply_blocking(self.sessions.get(acct["Id"]), True))
        m.append(Gtk.SeparatorMenuItem())
        item("Move up", lambda: self.move(acct, -1))
        item("Move down", lambda: self.move(acct, 1))
        other = "email" if acct["Group"] == "accounts" else "accounts"
        item("Move to " + next(s["title"] for s in SECTIONS if s["id"] == other).title(), lambda: self.move_group(acct, other))
        m.append(Gtk.SeparatorMenuItem())
        item("Log out (clear this account's data)\u2026", lambda: self.log_out(acct))
        item("Remove\u2026", lambda: self.remove(acct))
        m.show_all()
        return m

    # ------------------------------------------------------------ sidebar

    def rebuild_list(self):
        for r in self.listbox.get_children():
            self.listbox.remove(r)
        self.rows = {}
        self.headers = {}
        for sec in SECTIONS:
            accts = [a for a in self.store.accounts if a["Group"] == sec["id"]]
            h = HeaderRow(sec)
            h.plus.connect("clicked", lambda _b, s=sec: self.add_account(s))
            self.headers[sec["id"]] = h
            self.listbox.add(h)
            if sec["id"] in self.store.data["Collapsed"]:
                continue
            if not accts:
                self.listbox.add(HintRow(sec))
            for a in accts:
                row = AccountRow(a)
                self.rows[a["Id"]] = row
                self.listbox.add(row)
        self.listbox.show_all()
        self.update_rows()
        if self.current and self.current in self.rows:
            self.listbox.select_row(self.rows[self.current])

    def update_rows(self):
        for sec in SECTIONS:
            accts = [a for a in self.store.accounts if a["Group"] == sec["id"]]
            h = self.headers.get(sec["id"])
            if h:
                h.update(len(accts), sum(int(a.get("Unread") or 0) for a in accts), sec["id"] in self.store.data["Collapsed"])
        for aid, row in self.rows.items():
            s = self.sessions.get(aid)
            row.update(bool(s and s.view), self.icon_file(aid))

    def icon_file(self, aid):
        return os.path.join(self.data_dir, "icons", aid + ".png")

    def on_row_activated(self, _lb, row):
        if row.kind == "account":
            self.show_account(row.acct)
        elif row.kind == "hint":
            self.add_account(row.section)
        elif row.kind == "header":
            col = self.store.data["Collapsed"]
            sid = row.section["id"]
            col.remove(sid) if sid in col else col.append(sid)
            self.store.save_soon()
            self.rebuild_list()

    def on_list_button(self, _lb, ev):
        if ev.type == Gdk.EventType.BUTTON_PRESS and ev.button == 3:
            row = self.listbox.get_row_at_y(int(ev.y))
            if row is not None and row.kind == "account":
                self.account_menu(row.acct).popup_at_pointer(ev)
                return True
        return False

    def update_footer(self):
        awake = sum(1 for s in self.sessions.values() if s.view)
        asleep = len(self.store.accounts) - awake
        kb = proc_memory_kb(os.getpid()) + sum(proc_memory_kb(p) for p in descendants())
        mb = int(round(kb / 1024 / 5.0) * 5)
        text = f"{awake} awake \u00b7 {asleep} asleep \u00b7 {mb} MB"
        if self.popups_blocked:
            text += f"\n{self.popups_blocked} popup{'s' if self.popups_blocked != 1 else ''} blocked"
        if self.footer.get_text() != text:
            self.footer.set_text(text)
        return not self.closing

    # ------------------------------------------------------------ sessions

    def blocking_for(self, acct):
        return bool(self.store.data["BlockAds"] and acct.get("BlockAds", True))

    def make_session(self, acct):
        s = self.sessions.get(acct["Id"]) or Session(acct)
        self.sessions[acct["Id"]] = s
        base = os.path.join(self.data_dir, "web", acct["Id"])
        os.makedirs(base, exist_ok=True)
        dm = WebKit2.WebsiteDataManager(base_data_directory=os.path.join(base, "data"),
                                        base_cache_directory=os.path.join(base, "cache"))
        ctx = WebKit2.WebContext.new_with_website_data_manager(dm)
        try:
            ctx.set_favicon_database_directory(os.path.join(base, "favicons"))
        except Exception:
            pass
        ctx.get_cookie_manager().set_persistent_storage(os.path.join(base, "cookies.sqlite"),
                                                        WebKit2.CookiePersistentStorage.SQLITE)
        ucm = WebKit2.UserContentManager()
        ucm.add_style_sheet(WebKit2.UserStyleSheet.new(COSMETIC_CSS, WebKit2.UserContentInjectedFrames.ALL_FRAMES,
                                                       WebKit2.UserStyleLevel.USER, None, None))
        settings = WebKit2.Settings()
        settings.set_enable_developer_extras(True)
        settings.set_javascript_can_open_windows_automatically(False)
        view = WebKit2.WebView(web_context=ctx, user_content_manager=ucm, settings=settings)
        s.ctx, s.ucm, s.view, s.has_filter = ctx, ucm, view, False
        self.apply_blocking(s, False)
        view.connect("load-changed", self.on_load_changed, s)
        view.connect("notify::estimated-load-progress", lambda *_: self.update_chrome())
        view.connect("notify::uri", lambda *_: self.on_uri(s))
        view.connect("notify::title", lambda *_: self.on_title(s))
        view.connect("notify::favicon", lambda *_: self.on_favicon(s))
        view.connect("create", self.on_create, s)
        view.show()
        self.stack.add_named(view, acct["Id"])
        s.loading = True
        view.load_uri(acct.get("LastUrl") or acct.get("HomeUrl") or "about:blank")
        return s

    def apply_blocking(self, s, reload):
        if not s or not s.ucm:
            return
        want = self.blocking_for(s.acct) and self.filter is not None
        if want == s.has_filter and not (want and reload == "swap"):
            return
        s.ucm.remove_all_filters()
        if want:
            s.ucm.add_filter(self.filter)
        s.has_filter = want
        if reload and s.view:
            s.view.reload()

    def show_account(self, acct):
        if self.current and self.current != acct["Id"]:
            old = self.sessions.get(self.current)
            if old:
                old.hidden_since = time.monotonic()
        self.current = acct["Id"]
        self.store.data["LastAccountId"] = acct["Id"]
        self.store.save_soon()
        s = self.sessions.get(acct["Id"])
        if not s or not s.view:
            s = self.make_session(acct)
        s.hidden_since = None
        self.stack.set_visible_child(s.view)
        if acct["Id"] in self.rows and self.listbox.get_selected_row() is not self.rows[acct["Id"]]:
            self.listbox.select_row(self.rows[acct["Id"]])
        self.address.set_text(s.view.get_uri() or "")
        self.set_title(f"{acct['Name']} - TommyFries")
        self.update_chrome()
        self.update_rows()
        return s

    def current_session(self):
        return self.sessions.get(self.current) if self.current else None

    def unload(self, s, persist=True, then=None):
        if not s or not s.view or s.unloading:
            return

        def finish():
            s.unloading = False
            if not s.view or (s.acct["Id"] == self.current and not self.closing and persist):
                return  # shown again while we were saving
            s.acct["LastUrl"] = s.view.get_uri() or s.acct.get("LastUrl")
            self.stack.remove(s.view)
            try:
                s.view.terminate_web_process()
            except Exception:
                pass
            s.view.destroy()
            s.view = s.ctx = s.ucm = None
            s.has_filter = False
            self.store.save_soon()
            self.update_rows()
            if then:
                then()

        s.unloading = True
        if persist:
            self.persist(s, finish)
        else:
            finish()

    def persist(self, s, done=None):
        """Turn 'until the browser closes' logins into lasting ones (399 days, the most browsers allow)."""
        def end():
            if done:
                done()
        if not s or not s.ctx or not s.acct.get("NeverLogOut", True):
            end()
            return
        cm = s.ctx.get_cookie_manager()
        state = {"left": 0, "listed": False}

        def one_done(*_):
            state["left"] -= 1
            if state["left"] <= 0 and state["listed"]:
                state["listed"] = False
                end()

        def got(m, res, finish_name):
            try:
                cookies = getattr(m, finish_name)(res) or []
            except Exception:
                cookies = []
            fixed = []
            for c in cookies:
                try:
                    if c.get_expires() is None:
                        c.set_max_age(399 * 24 * 3600)
                        fixed.append(c)
                except Exception:
                    pass
            state["left"] = len(fixed)
            state["listed"] = True
            if not fixed:
                state["listed"] = False
                end()
                return
            for c in fixed:
                cm.add_cookie(c, None, lambda m2, r2: (self._finish_add(m2, r2), one_done()))

        if hasattr(cm, "get_all_cookies"):
            cm.get_all_cookies(None, lambda m, r: got(m, r, "get_all_cookies_finish"))
        else:
            uri = s.view.get_uri() if s.view else None
            if not uri or not uri.startswith("http"):
                end()
                return
            cm.get_cookies(uri, None, lambda m, r: got(m, r, "get_cookies_finish"))

    @staticmethod
    def _finish_add(m, r):
        try:
            m.add_cookie_finish(r)
        except Exception:
            pass

    def persist_all(self, done):
        live = [s for s in self.sessions.values() if s.view]
        left = {"n": len(live)}
        if not live:
            done()
            return

        def one():
            left["n"] -= 1
            if left["n"] == 0:
                done()
        for s in live:
            self.persist(s, one)

    def persist_all_tick(self):
        if not self.closing:
            self.persist_all(lambda: None)
        return not self.closing

    def tick(self):
        secs = self.store.data["IdleUnloadSeconds"]
        now = time.monotonic()
        for s in list(self.sessions.values()):
            if (s.view and s.hidden_since and secs > 0 and not s.acct.get("KeepAwake")
                    and s.acct["Id"] != self.current and now - s.hidden_since >= secs):
                self.unload(s)
        return not self.closing

    def sleep_now(self):
        for s in list(self.sessions.values()):
            if s.view and s.acct["Id"] != self.current and not s.acct.get("KeepAwake"):
                self.unload(s)

    # ------------------------------------------------------------ web view events

    def on_load_changed(self, view, event, s):
        if event == WebKit2.LoadEvent.STARTED:
            s.loading = True
        elif event == WebKit2.LoadEvent.FINISHED:
            s.loading = False
            uri = view.get_uri()
            if uri and uri.startswith("http"):
                s.acct["LastUrl"] = uri
                self.store.save_soon()
        if s.acct["Id"] == self.current:
            self.update_chrome()

    def on_uri(self, s):
        if s.acct["Id"] == self.current and not self.address.has_focus():
            self.address.set_text(s.view.get_uri() or "")
        self.update_chrome()

    def on_title(self, s):
        title = s.view.get_title() or ""
        if s.acct["Group"] == "email" or s.acct.get("KeepAwake"):
            unread, addr = parse_mail_title(title)
            changed = False
            if unread is not None and unread != s.acct.get("Unread"):
                s.acct["Unread"] = unread
                changed = True
            if addr and addr != s.acct.get("Detected"):
                s.acct["Detected"] = addr
                changed = True
            if changed:
                self.store.save_soon()
                self.update_rows()

    def on_favicon(self, s):
        try:
            surf = s.view.get_favicon()
            if surf is None:
                return
            pb = Gdk.pixbuf_get_from_surface(surf, 0, 0, surf.get_width(), surf.get_height())
            if pb is None:
                return
            os.makedirs(os.path.join(self.data_dir, "icons"), exist_ok=True)
            pb.scale_simple(32, 32, GdkPixbuf.InterpType.BILINEAR).savev(self.icon_file(s.acct["Id"]), "png", [], [])
            self.update_rows()
        except Exception:
            pass  # favicons are a nicety (needs python3-gi-cairo)

    def on_create(self, view, action, s):
        uri = action.get_request().get_uri() or ""
        if self.blocking_for(s.acct) and (self.adblock.is_blocked(uri) or not action.is_user_gesture()):
            self.popups_blocked += 1
            self.update_footer()
            return None
        if action.get_navigation_type() == WebKit2.NavigationType.LINK_CLICKED and uri.startswith("http"):
            GLib.idle_add(lambda: (view.load_uri(uri), False)[1])  # target=_blank links open in place
            return None
        popup = WebKit2.WebView.new_with_related_view(view)  # same account, so sign-in popups work
        win = Gtk.Window(title="TommyFries", transient_for=self)
        win.set_default_size(560, 700)
        win.add(popup)
        popup.connect("ready-to-show", lambda *_: win.show_all())
        popup.connect("close", lambda *_: win.destroy())
        popup.connect("notify::title", lambda p, _x: win.set_title((p.get_title() or "") + " - TommyFries"))
        popup.connect("create", self.on_create, s)
        return popup

    # ------------------------------------------------------------ toolbar

    def update_chrome(self):
        s = self.current_session()
        v = s.view if s else None
        self.back_btn.set_sensitive(bool(v and v.can_go_back()))
        self.fwd_btn.set_sensitive(bool(v and v.can_go_forward()))
        if v and s.loading:
            self.progress.set_fraction(max(0.05, v.get_estimated_load_progress()))
            self.progress.show()
        else:
            self.progress.hide()

    def on_address(self, entry):
        s = self.current_session()
        text = entry.get_text().strip()
        if not s or not text:
            return
        if re.match(r"^[a-zA-Z][a-zA-Z0-9+.-]*:", text) or ("." in text and " " not in text):
            url = normalize_url(text)
        else:
            url = self.store.data["SearchUrl"] + quote_plus(text)
        s.view.load_uri(url)
        s.view.grab_focus()

    def go_back(self):
        s = self.current_session()
        if s and s.view and s.view.can_go_back():
            s.view.go_back()

    def go_forward(self):
        s = self.current_session()
        if s and s.view and s.view.can_go_forward():
            s.view.go_forward()

    def reload(self):
        s = self.current_session()
        if s and s.view:
            s.view.reload()

    def go_home(self):
        s = self.current_session()
        if s and s.view:
            s.view.load_uri(s.acct.get("HomeUrl") or "about:blank")

    def on_key(self, _w, ev):
        ctrl = bool(ev.state & Gdk.ModifierType.CONTROL_MASK)
        alt = bool(ev.state & Gdk.ModifierType.MOD1_MASK)
        k = ev.keyval
        if (ctrl and k in (Gdk.KEY_l, Gdk.KEY_L)) or k == Gdk.KEY_F6:
            self.address.grab_focus()
            self.address.select_region(0, -1)
        elif ctrl and k in (Gdk.KEY_n, Gdk.KEY_N):
            self.add_account(SECTIONS[0])
        elif k == Gdk.KEY_F5 or (ctrl and k in (Gdk.KEY_r, Gdk.KEY_R)):
            self.reload()
        elif alt and k == Gdk.KEY_Left:
            self.go_back()
        elif alt and k == Gdk.KEY_Right:
            self.go_forward()
        elif alt and k == Gdk.KEY_Home:
            self.go_home()
        elif k == Gdk.KEY_F12:
            s = self.current_session()
            if s and s.view:
                s.view.get_inspector().show()
        elif ctrl and Gdk.KEY_1 <= k <= Gdk.KEY_9:
            order = [a for sec in SECTIONS for a in self.store.accounts if a["Group"] == sec["id"]]
            i = k - Gdk.KEY_1
            if i < len(order):
                self.show_account(order[i])
        else:
            return False
        return True

    # ------------------------------------------------------------ account actions

    def add_account(self, section):
        d = AddDialog(self, section, self.store.accounts)
        r = d.run()
        res = d.result() if r == Gtk.ResponseType.OK else None
        d.destroy()
        if not res:
            return
        name, url = res
        acct = dict(ACCOUNT_DEFAULTS, Id=Store.new_id(), Name=name, HomeUrl=url, Group=section["id"],
                    Color=random.choice(PALETTE))
        self.store.accounts.append(acct)
        if section["id"] in self.store.data["Collapsed"]:
            self.store.data["Collapsed"].remove(section["id"])
        self.store.save()
        self.rebuild_list()
        self.show_account(acct)

    def rename(self, acct):
        t = ask_text(self, "Rename", "New name:", acct["Name"])
        if t:
            acct["Name"] = t
            self.store.save_soon()
            self.update_rows()
            if acct["Id"] == self.current:
                self.set_title(f"{t} - TommyFries")

    def change_home(self, acct):
        t = ask_text(self, "Home page", "Home page for " + acct["Name"] + ":", acct.get("HomeUrl") or "")
        if t:
            acct["HomeUrl"] = normalize_url(t)
            self.store.save_soon()
            self.update_rows()

    def move(self, acct, step):
        same = [a for a in self.store.accounts if a["Group"] == acct["Group"]]
        i = same.index(acct)
        j = i + step
        if 0 <= j < len(same):
            lst = self.store.accounts
            a, b = lst.index(same[i]), lst.index(same[j])
            lst[a], lst[b] = lst[b], lst[a]
            self.store.save_soon()
            self.rebuild_list()

    def move_group(self, acct, group):
        acct["Group"] = group
        self.store.save_soon()
        self.rebuild_list()

    def _wipe(self, acct, then):
        base = os.path.join(self.data_dir, "web", acct["Id"])

        def rm():
            shutil.rmtree(base, ignore_errors=True)
            try:
                os.remove(self.icon_file(acct["Id"]))
            except OSError:
                pass
            then()
            return False
        s = self.sessions.get(acct["Id"])
        if s and s.view:
            self.unload(s, persist=False, then=lambda: GLib.timeout_add(400, rm))
        else:
            rm()

    def log_out(self, acct):
        if not confirm(self, f"Log out of {acct['Name']}?",
                       "This clears the cookies, saved site data and cache of this account only."):
            return
        acct["Unread"], acct["Detected"], acct["LastUrl"] = 0, None, None
        was_current = acct["Id"] == self.current

        def after():
            self.store.save_soon()
            self.update_rows()
            if was_current:
                self.show_account(acct)
        if was_current:
            self.current = None
        self._wipe(acct, after)

    def remove(self, acct):
        if not confirm(self, f"Remove {acct['Name']}?", "Its login and site data are deleted from this computer."):
            return
        was_current = acct["Id"] == self.current
        if was_current:
            self.current = None

        def after():
            self.sessions.pop(acct["Id"], None)
            if acct in self.store.accounts:
                self.store.accounts.remove(acct)
            self.store.save()
            self.rebuild_list()
            if was_current:
                if self.store.accounts:
                    self.show_account(self.store.accounts[0])
                else:
                    self.stack.set_visible_child_name("empty")
                    self.address.set_text("")
        self._wipe(acct, after)

    # ------------------------------------------------------------ ad blocker

    def compile_filter(self, then=None):
        data = self.adblock.rules_json().encode()

        def done(store, res):
            try:
                self.filter = store.save_finish(res)
                ok = True
            except GLib.Error as e:
                self.filter = None
                ok = False
                print("TommyFries: ad filter failed to compile:", e.message, file=sys.stderr)
            for s in self.sessions.values():
                self.apply_blocking(s, "swap" if then else False)
            if then:
                then(ok)
        self.filter_store.save("tommyfries", GLib.Bytes.new(data), None, done)

    def watch_blocklist(self):
        self._mon = Gio.File.new_for_path(self.adblock.path).monitor_file(Gio.FileMonitorFlags.NONE, None)
        self._mon_pending = False

        def changed(*_):
            if self._mon_pending:
                return
            self._mon_pending = True

            def go():
                self._mon_pending = False
                self.adblock.load()
                self.compile_filter(lambda ok: None)
                return False
            GLib.timeout_add(800, go)
        self._mon.connect("changed", changed)

    def set_global_blocking(self, on):
        self.store.data["BlockAds"] = on
        self.store.save_soon()
        for s in self.sessions.values():
            self.apply_blocking(s, True)

    def edit_blocklist(self):
        self.open_path(self.adblock.path)

    def set_idle(self, secs):
        self.store.data["IdleUnloadSeconds"] = secs
        self.store.save_soon()

    def open_path(self, path):
        try:
            Gio.AppInfo.launch_default_for_uri(Gio.File.new_for_path(path).get_uri(), None)
        except GLib.Error as e:
            info(self, "Could not open it", f"{path}\n{e.message}")

    def show_shortcuts(self):
        info(self, "Keyboard shortcuts",
             "Ctrl+1\u20269   switch account\nCtrl+N   add account\nCtrl+L / F6   address bar\n"
             "F5 / Ctrl+R   reload\nAlt+Left / Alt+Right   back / forward\nAlt+Home   account home page\n"
             "F12   developer tools\nRight-click an account for more.")

    def show_about(self):
        d = Gtk.AboutDialog(transient_for=self, modal=True)
        d.set_program_name("TommyFries")
        d.set_version(VERSION)
        d.set_comments("A light browser where every account has its own sealed login.\n\n"
                       f"Browser engine: WebKitGTK {WebKit2.get_major_version()}.{WebKit2.get_minor_version()}."
                       f"{WebKit2.get_micro_version()}\nYour data: {self.data_dir}\n"
                       f"Ad blocker: {len(self.adblock.domains)} ad networks")
        d.set_copyright("\u00a9 2026 captainempiredinosaur-del. All rights reserved.")
        d.set_website("https://github.com/captainempiredinosaur-del/TommyFries")
        ip = icon_path()
        if ip:
            d.set_logo(GdkPixbuf.Pixbuf.new_from_file_at_scale(ip, 96, 96, True))
        d.run()
        d.destroy()

    # ------------------------------------------------------------ closing

    def on_delete(self, *_):
        if self.closing:
            return False
        self.closing = True
        w, h = self.get_size()
        x, y = self.get_position()
        self.store.data["Window"] = [x, y, w, h, 1 if self.is_maximized() else 0]
        for s in self.sessions.values():
            if s.view:
                uri = s.view.get_uri()
                if uri and uri.startswith("http"):
                    s.acct["LastUrl"] = uri
        self.store.save()
        state = {"done": False}

        def finish():
            if state["done"]:
                return False
            state["done"] = True
            self.store.save()
            self.destroy()
            self.app.quit()
            return False
        self.persist_all(lambda: GLib.timeout_add(100, finish))
        GLib.timeout_add_seconds(4, finish)  # never hang on close
        return True

    # ------------------------------------------------------------ self-test

    def start_test_server(self):
        import http.server

        class H(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                body, ctype = b"<html><head><title>TommyFries test</title></head><body>ok</body></html>", "text/html"
                if self.path.endswith(".js"):
                    body, ctype = b"// ok", "application/javascript"
                self.send_response(200)
                if self.path.startswith("/set"):
                    self.send_header("Set-Cookie", "sess=1; Path=/")
                    self.send_header("Set-Cookie", "keep=1; Max-Age=86400; Path=/")
                self.send_header("Content-Type", ctype)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def log_message(self, *_a):
                pass
        srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.test_port = srv.server_address[1]
        self.test_base = f"http://127.0.0.1:{self.test_port}"

    def check(self, ok, text):
        self.log.append(("PASS " if ok else "FAIL ") + text)
        print(self.log[-1], flush=True)
        if not ok:
            self.exit_code = 1

    def js(self, view, code, cb):
        def done(v, res):
            try:
                if hasattr(v, "evaluate_javascript_finish"):
                    val = v.evaluate_javascript_finish(res)
                else:
                    val = v.run_javascript_finish(res).get_js_value()
                cb(val.to_string() if val is not None else None)
            except Exception as e:  # noqa: BLE001
                cb("ERROR " + str(e))
        if hasattr(view, "evaluate_javascript"):
            view.evaluate_javascript(code, -1, None, None, None, done)
        else:
            view.run_javascript(code, None, done)

    def run_steps(self, gen):
        """Drive a generator test: it yields ('sleep', ms), ('js', view, code) or ('until', fn, seconds)."""
        def step(value=None):
            try:
                req = gen.send(value)
            except StopIteration:
                return
            except Exception as e:  # noqa: BLE001
                self.check(False, f"test crashed: {e!r}")
                self.finish_test()
                return
            if req[0] == "sleep":
                GLib.timeout_add(req[1], lambda: (step(None), False)[1])
            elif req[0] == "js":
                self.js(req[1], req[2], lambda r: GLib.idle_add(lambda: (step(r), False)[1]))
            elif req[0] == "until":
                fn, limit, t0 = req[1], req[2], time.monotonic()

                def poll():
                    try:
                        ok = bool(fn())
                    except Exception:  # noqa: BLE001
                        ok = False
                    if ok or time.monotonic() - t0 > limit:
                        step(ok)
                        return False
                    return True
                GLib.timeout_add(100, poll)
        GLib.idle_add(lambda: (step(None), False)[1])

    def loaded(self, s, path):
        return bool(s and s.view and not s.loading and (s.view.get_uri() or "").endswith(path))

    def fetch_result(self, view):
        code = ("window.__r = null; Promise.all(["
                "fetch('/x.js').then(() => 'ok', () => 'blocked'),"
                f"fetch('http://localhost:{self.test_port}/x.js', {{mode: 'no-cors'}}).then(() => 'ok', () => 'blocked')"
                "]).then(a => { window.__r = a.join(','); }); 'started'")
        yield ("js", view, code)
        for _ in range(100):
            r = yield ("js", view, "String(window.__r)")
            if r and r != "null":
                return r
            yield ("sleep", 100)
        return "timeout"

    def test_write(self):
        ok = yield ("until", lambda: self.filter is not None, 20)
        self.check(ok, f"ad filter compiled ({len(self.adblock.domains)} domains)")
        a, b = self.store.get("test-a"), self.store.get("test-b")
        sa = self.show_account(a)
        sa.view.load_uri(self.test_base + "/set")
        ok = yield ("until", lambda: self.loaded(sa, "/set"), 20)
        c = yield ("js", sa.view, "document.cookie")
        self.check(ok and "sess=1" in (c or "") and "keep=1" in (c or ""), f"account A got its logins (cookies: {c})")
        sb = self.show_account(b)
        ok = yield ("until", lambda: self.loaded(sb, "/page"), 20)
        c = yield ("js", sb.view, "document.cookie")
        self.check(ok and c == "",
                   f"account B can't see account A's logins (cookies: '{c}')")
        r = yield from self.fetch_result(sb.view)
        self.check(r == "ok,ok", f"with blocking off, B loads the test 'ad' ({r})")
        self.show_account(a)
        r = yield from self.fetch_result(sa.view)
        self.check(r == "ok,blocked", f"A blocks the ad domain but loads the normal file ({r})")
        r = yield ("js", sa.view, "String(window.open('about:blank') === null)")
        self.check(r == "true", f"popup without a click is blocked ({r})")
        sa.view.load_uri(self.test_base + "/page")
        yield ("until", lambda: self.loaded(sa, "/page"), 20)
        self.show_account(b)
        before = web_process_count()
        self.unload(sa)
        ok = yield ("until", lambda: sa.view is None, 15)
        self.check(ok, "hidden account A was put to sleep (view unloaded)")
        ok = yield ("until", lambda: web_process_count() < before, 15)
        self.check(ok, f"A's web process ended (web processes {before} -> {web_process_count()})")
        sa = self.show_account(a)
        ok = yield ("until", lambda: self.loaded(sa, "/page"), 20)
        c = yield ("js", sa.view, "document.cookie")
        self.check(ok and "sess=1" in (c or "") and "keep=1" in (c or ""), f"A woke up still logged in (cookies: {c})")
        for title, want in (("Inbox (3) - me@gmail.com - Gmail", (3, "me@gmail.com")),
                            ("(12 unread) - Yahoo Mail", (12, None)),
                            ("Inbox - x@y.com - Gmail", (0, "x@y.com")),
                            ("Some email subject", (None, None))):
            got = parse_mail_title(title)
            self.check(got == want, f"title '{title}' -> {got}")
        self.finish_test()

    def test_read(self):
        yield ("until", lambda: self.filter is not None, 20)
        a, b = self.store.get("test-a"), self.store.get("test-b")
        sa = self.show_account(a)
        ok = yield ("until", lambda: self.loaded(sa, "/page"), 20)
        c = yield ("js", sa.view, "document.cookie")
        self.check(ok and "keep=1" in (c or ""), f"lasting login survived closing TommyFries (cookies: {c})")
        self.check(ok and "sess=1" in (c or ""), "'until browser closes' login survived too (never log out)")
        sb = self.show_account(b)
        ok = yield ("until", lambda: self.loaded(sb, "/page"), 20)
        c = yield ("js", sb.view, "document.cookie")
        self.check(ok and c == "",
                   f"accounts still sealed off after restart (B cookies: '{c}')")
        self.finish_test()

    def finish_test(self):
        if self.out_file:
            with open(self.out_file, "w") as f:
                f.write("\n".join(self.log) + "\n")
        self.on_delete()

    def test_timeout(self):
        if not self.closing:
            self.check(False, "self-test timed out")
            self.finish_test()
        return False

    def dump_rows(self):
        lines = []
        for r in self.listbox.get_children():
            if r.kind == "header":
                lines.append(f"ROW header {r.section['title']}")
            elif r.kind == "hint":
                lines.append(f"ROW hint {r.section['add']}")
            else:
                lines.append(f"ROW account \"{r.acct['Name']}\" group={r.acct['Group']} home={r.acct['HomeUrl']}")
        lines.append(f"INFO version {VERSION}, WebKitGTK {WebKit2.get_major_version()}.{WebKit2.get_minor_version()}."
                     f"{WebKit2.get_micro_version()}, data dir {self.data_dir}")
        with open(self.out_file, "w") as f:
            f.write("\n".join(lines) + "\n")
        print("\n".join(lines), flush=True)
        self.on_delete()
        return False


class App(Gtk.Application):
    def __init__(self, data_dir, selftest, out_file):
        flags = Gio.ApplicationFlags.NON_UNIQUE if selftest else Gio.ApplicationFlags.FLAGS_NONE
        super().__init__(application_id="io.github.captainempiredinosaur.TommyFries", flags=flags)
        self.args = (data_dir, selftest, out_file)
        self.win = None

    def do_activate(self):
        if self.win:
            self.win.present()
            return
        self.win = MainWindow(self, *self.args)


def main(argv):
    GLib.set_prgname("tommyfries")
    GLib.set_application_name("TommyFries")
    if len(argv) > 1 and argv[1] in ("--version", "-v"):
        print("TommyFries", VERSION)
        return 0
    data_dir, selftest, out_file = resolve_data_dir(), None, None
    if len(argv) >= 3 and argv[1] == "--where":
        with open(argv[2], "w") as f:
            f.write(data_dir)
        return 0
    if len(argv) >= 5 and argv[1] == "--selftest":
        selftest, data_dir, out_file = argv[2], os.path.abspath(argv[3]), argv[4]
    app = App(data_dir, selftest, out_file)
    app.run([argv[0]])
    return app.win.exit_code if (app.win and selftest) else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
