"""Generates docs/how-it-works.svg: a looping, script-free animated SVG (CSS keyframes only).
Usage: python gen.py OUT.svg [freeze_seconds]"""
import sys, random

T = 24.0
W, H = 1000, 600
GREEN, AMBER, RED, GREY, BLUE, UPC = "#3DDC84", "#FFB547", "#FF5C5C", "#8899A6", "#4FA3FF", "#9AD0FF"
css, body = [], []
_n = [0]


def kf(stops, prefix="a"):
    """stops: [(t_seconds, 'css decls')]. Returns a class name bound to a 24 s looping animation."""
    _n[0] += 1
    name = "%s%d" % (prefix, _n[0])
    stops = sorted(stops, key=lambda s: s[0])
    if stops[0][0] > 0: stops.insert(0, (0, stops[0][1]))
    if stops[-1][0] < T: stops.append((T, stops[-1][1]))
    out, last = [], -1.0
    for t, d in stops:
        p = round(min(max(t, 0), T) / T * 100, 3)
        if p <= last: p = round(last + 0.001, 3)
        last = p
        out.append("%g%%{%s}" % (p, d))
    css.append("@keyframes %s{%s}.%s{animation:%s %gs linear infinite}" % (name, "".join(out), name, name, T))
    return name


def vis(intervals, f=0.25, lo=0, hi=1):
    """Opacity on during each (a, b) interval."""
    s = []
    for a, b in intervals:
        if a <= 0: s.append((0, "opacity:%g" % hi))
        else: s += [(a, "opacity:%g" % lo), (a + f, "opacity:%g" % hi)]
        if b >= T: s.append((T, "opacity:%g" % hi))
        else: s += [(b, "opacity:%g" % hi), (b + f, "opacity:%g" % lo)]
    if s[0][0] > 0: s.insert(0, (0, "opacity:%g" % lo))
    if s[-1][0] < T: s.append((T, "opacity:%g" % lo))
    return kf(s, "v")


def add(s): body.append(s)


def packet(x0, x1, y, t0, t1, color, fade_at_end=0.15):
    dx = x1 - x0
    c = kf([(0, "opacity:0;transform:translate(0px,0px)"),
            (t0 - 0.02, "opacity:0;transform:translate(0px,0px)"),
            (t0 + 0.05, "opacity:1;transform:translate(%gpx,0px)" % (dx * 0.05 / (t1 - t0))),
            (t1, "opacity:1;transform:translate(%gpx,0px)" % dx),
            (t1 + fade_at_end, "opacity:0;transform:translate(%gpx,0px)" % dx)], "p")
    tail = -20 if dx > 0 else 4
    add('<g class="%s" opacity="0"><rect x="%g" y="%g" width="16" height="2" rx="1" fill="%s" opacity=".35"/>'
        '<circle cx="%g" cy="%g" r="9" fill="%s" opacity=".16"/><circle cx="%g" cy="%g" r="3.6" fill="%s"/></g>'
        % (c, x0 + tail, y - 1, color, x0, y, color, x0, y, color))


def pulse(cx, cy, times, color, r0=6, scale=3.2, dur=0.7):
    s = [(0, "opacity:0;transform:scale(1)")]
    for t in times:
        s += [(t - 0.01, "opacity:0;transform:scale(1)"), (t, "opacity:.9;transform:scale(1)"),
              (t + dur, "opacity:0;transform:scale(%g)" % scale)]
    c = kf(s, "r")
    add('<circle class="%s ctr" cx="%g" cy="%g" r="%g" fill="none" stroke="%s" stroke-width="1.5" opacity="0"/>' % (c, cx, cy, r0, color))


def text(x, y, s, cls, extra=""):
    add('<text x="%g" y="%g" class="%s" %s>%s</text>' % (x, y, cls, extra, s))


# ------------------------------------------------------------------ timeline
P = [(0, 5.5), (5.5, 12), (12, 18), (18, T)]          # phases
PC = [GREEN, BLUE, RED, AMBER]
OFF0, OFF1 = 13.5, 17.5                               # outage shown on the card
DL_DONE, UL_DONE = 8.9, 11.0

# ------------------------------------------------------------------ defs + background
add('''<defs>
<linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#0D1217"/><stop offset="1" stop-color="#080B0E"/></linearGradient>
<radialGradient id="g1" cx="0.85" cy="0.1" r="0.6"><stop offset="0" stop-color="#4FA3FF" stop-opacity=".16"/><stop offset="1" stop-color="#4FA3FF" stop-opacity="0"/></radialGradient>
<radialGradient id="g2" cx="0.08" cy="0.95" r="0.55"><stop offset="0" stop-color="#3DDC84" stop-opacity=".12"/><stop offset="1" stop-color="#3DDC84" stop-opacity="0"/></radialGradient>
<pattern id="dots" width="22" height="22" patternUnits="userSpaceOnUse"><circle cx="1" cy="1" r="1" fill="#FFFFFF" opacity=".045"/></pattern>
<linearGradient id="area" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#4FA3FF" stop-opacity=".35"/><stop offset="1" stop-color="#4FA3FF" stop-opacity="0"/></linearGradient>
<filter id="sh" x="-20%" y="-20%" width="140%" height="140%"><feDropShadow dx="0" dy="6" stdDeviation="10" flood-color="#000" flood-opacity=".55"/></filter>
<clipPath id="rows"><rect x="44" y="505" width="422" height="53"/></clipPath>
<clipPath id="frame"><rect width="1000" height="600" rx="18"/></clipPath>
</defs>''')
add('<g clip-path="url(#frame)"><rect width="1000" height="600" fill="url(#bg)"/><rect width="1000" height="600" fill="url(#dots)"/>'
    '<rect width="1000" height="600" fill="url(#g1)"/><rect width="1000" height="600" fill="url(#g2)"/></g>')
add('<rect x=".5" y=".5" width="999" height="599" rx="18" fill="none" stroke="#1E2730"/>')

scene = kf([(0, "opacity:0"), (0.5, "opacity:1"), (T - 0.5, "opacity:1"), (T, "opacity:0")], "s")

# ------------------------------------------------------------------ header (static: logo, pills)
steam1 = kf([(i * 2.0 + o, "opacity:%g;transform:translate(0px,%gpx)" % (op, ty)) for i in range(12)
             for o, op, ty in ((0, 0, 2), (0.6, .9, 0), (1.6, 0, -4))], "m")
steam2 = kf([(i * 2.0 + o, "opacity:%g;transform:translate(0px,%gpx)" % (op, ty)) for i in range(12)
             for o, op, ty in ((0.0, .3, -2), (0.6, 0, -4), (0.9, 0, 2), (1.5, .9, 0), (1.99, .3, -2))], "m")
add('<g transform="translate(40,26)" fill="none" stroke="#E8EEF2" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">'
    '<path d="M1 12h20v6a8 8 0 0 1-8 8H9a8 8 0 0 1-8-8z" fill="#E8EEF2" fill-opacity=".1"/><path d="M21 14h2.5a3.5 3.5 0 0 1 0 7H20.5"/>'
    '<path class="%s" d="M8 7c-2-2 2-3 0-5" stroke="%s"/><path class="%s" d="M14 7c-2-2 2-3 0-5" stroke="%s"/></g>' % (steam1, GREEN, steam2, GREEN))
text(76, 48, 'NetCoffee', "h1")
text(181, 48, 'how it works', "h1s")

names = ["Check", "Measure", "Catch", "Remember"]
for i, (a, b) in enumerate(P):
    x = 510 + i * 115
    on = vis([(a, b)], 0.3)
    add('<rect x="%g" y="28" width="105" height="28" rx="14" fill="#141A20" stroke="#26303A"/>' % x)
    add('<g class="%s" opacity="0"><rect x="%g" y="28" width="105" height="28" rx="14" fill="%s" fill-opacity=".16" stroke="%s"/></g>' % (on, x, PC[i], PC[i]))
    add('<circle cx="%g" cy="42" r="8" fill="#26303A"/><g class="%s" opacity="0"><circle cx="%g" cy="42" r="8" fill="%s"/></g>' % (x + 18, on, x + 18, PC[i]))
    text(x + 18, 45.5, str(i + 1), "pn", 'text-anchor="middle" fill="#C5D0D8"')
    add('<g class="%s" opacity="0">' % on); text(x + 18, 45.5, str(i + 1), "pn", 'text-anchor="middle" fill="#0B0F13"'); add('</g>')
    text(x + 33, 46, names[i], "pl")
    # per-pill progress underline
    pr = kf([(0, "transform:scaleX(0)"), (a, "transform:scaleX(0)"), (b, "transform:scaleX(1)"), (b + 0.01, "transform:scaleX(0)")], "g")
    add('<rect class="%s lft" x="%g" y="61" width="77" height="2" rx="1" fill="%s"/>' % (pr, x + 14, PC[i]))

add('<g class="%s">' % scene)

caps = ["Every 30 s it asks: is the internet really there?",
        "Every 60 s it measures real download, upload, ping and jitter.",
        "When the line drops, it notices, times the outage and counts it.",
        "Every result lands in a CSV log, and History turns it into the full story."]
for i, (a, b) in enumerate(P):
    c = vis([(a + 0.1, b - 0.35)], 0.3)
    add('<g class="%s" opacity="0"><rect x="40" y="88" width="3" height="22" rx="1.5" fill="%s"/>' % (c, PC[i]))
    text(54, 105, caps[i], "cap"); add('</g>')

# ------------------------------------------------------------------ lanes + targets
LX0, LX1, BRK = 298, 692, 495
LY = [175, 265, 355]
for y in LY:
    add('<line x1="%g" y1="%g" x2="%g" y2="%g" stroke="#2A3540" stroke-width="1.5" stroke-dasharray="2 6" stroke-linecap="round"/>' % (LX0, y, LX1, y))
    add('<circle cx="%g" cy="%g" r="3" fill="#2A3540"/><circle cx="%g" cy="%g" r="3" fill="#2A3540"/>' % (LX0, y, LX1, y))

tg = [("Ping 1.1.1.1 and 8.8.8.8", "TCP fallback if ping is blocked", GREEN),
      ("HTTP probe", "captive portal? shows LIMITED", GREEN),
      ("Speed test: Cloudflare", "backup mirrors if rate-limited", BLUE)]
for (t1, t2, col), y in zip(tg, LY):
    add('<rect x="700" y="%g" width="260" height="64" rx="12" fill="#121619" stroke="#26303A" filter="url(#sh)"/>' % (y - 32))
    add('<circle cx="732" cy="%g" r="15" fill="%s" fill-opacity=".12" stroke="%s" stroke-opacity=".5"/>' % (y, col, col))
    text(758, y - 3, t1, "tt"); text(758, y + 15, t2, "ts")
# target icons
add('<g fill="none" stroke="%s" stroke-width="1.6" stroke-linecap="round">' % GREEN)
add('<circle cx="732" cy="175" r="2" fill="%s"/><path d="M726 169a8.5 8.5 0 0 0 0 12M738 169a8.5 8.5 0 0 1 0 12"/>' % GREEN)
add('<circle cx="732" cy="265" r="8"/><ellipse cx="732" cy="265" rx="3.6" ry="8"/><path d="M724 265h16"/></g>')
add('<g fill="none" stroke="%s" stroke-width="1.6" stroke-linecap="round"><path d="M724.5 359a8 8 0 1 1 15 0"/><path d="M732 357l4-7"/></g>' % BLUE)

# outage: break across the lanes
brk = vis([(12.8, 16.0)], 0.25)
add('<g class="%s" opacity="0">' % brk)
for y in LY:
    add('<line x1="%g" y1="%g" x2="%g" y2="%g" stroke="%s" stroke-opacity=".55" stroke-width="1.5" stroke-dasharray="2 6" stroke-linecap="round"/>' % (LX0, y, BRK - 14, y, RED))
    add('<rect x="%g" y="%g" width="%g" height="8" fill="#0B0F13" opacity=".7"/>' % (BRK + 14, y - 4, LX1 - BRK - 24))
    add('<circle cx="%g" cy="%g" r="11" fill="#1A1113" stroke="%s" stroke-width="1.5"/><path d="M%g %gl8 8m0-8l-8 8" stroke="%s" stroke-width="2" stroke-linecap="round"/>' % (BRK, y, RED, BRK - 4, y - 4, RED))
add('<line x1="%g" y1="192" x2="%g" y2="248" stroke="%s" stroke-opacity=".4" stroke-dasharray="3 5"/><line x1="%g" y1="282" x2="%g" y2="338" stroke="%s" stroke-opacity=".4" stroke-dasharray="3 5"/>' % (BRK, BRK, RED, BRK, BRK, RED))
add('<rect x="%g" y="131" width="116" height="22" rx="11" fill="%s" fill-opacity=".14" stroke="%s" stroke-opacity=".6"/>' % (BRK - 58, RED, RED))
text(BRK, 146, "connection lost", "tag", 'text-anchor="middle" fill="%s"' % RED)
add('</g>')
for t in (12.8,):
    for y in LY: pulse(BRK, y, [t], RED, 11, 2.2)

# lane labels
def lane_label(y, s, col, a, b, x=BRK):
    c = vis([(a, b)], 0.25)
    w = len(s) * 6.3 + 22
    add('<g class="%s" opacity="0"><rect x="%g" y="%g" width="%g" height="22" rx="11" fill="#10161B" stroke="%s" stroke-opacity=".55"/>' % (c, x - w / 2, y - 34, w, col))
    text(x, y - 19, s, "tag", 'text-anchor="middle" fill="%s"' % col); add('</g>')

lane_label(LY[0], "reply in 14 ms ✓", GREEN, 2.4, 5.1)
lane_label(LY[1], "HTTP 204 ✓  really online", GREEN, 4.4, 5.1)
lane_label(LY[2], "↓ downloading test file", BLUE, 5.9, 8.8)
lane_label(LY[2], "↑ uploading test data", UPC, 9.0, 10.9)
lane_label(LY[0], "back after 1m 40s ✓", GREEN, 17.5, 19.6)

# packets
packet(LX0, LX1, LY[0], 0.5, 1.4, GREEN); packet(LX1, LX0, LY[0], 1.5, 2.4, GREEN)
packet(LX0, LX1, LY[1], 2.5, 3.4, GREEN); packet(LX1, LX0, LY[1], 3.5, 4.4, GREEN)
for i in range(8): packet(LX1, LX0, LY[2], 5.9 + i * 0.3, 6.8 + i * 0.3, BLUE)
for i in range(5): packet(LX0, LX1, LY[2], 9.0 + i * 0.3, 9.8 + i * 0.3, UPC)
packet(LX0, BRK - 16, LY[0], 12.3, 12.8, GREEN, 0.3)          # dies at the break
packet(LX0, BRK - 16, LY[1], 13.0, 13.45, AMBER, 0.3)
packet(LX0, BRK - 16, LY[0], 14.4, 14.85, RED, 0.3)
packet(LX0, BRK - 16, LY[0], 15.3, 15.75, RED, 0.3)
packet(LX0, LX1, LY[0], 16.2, 16.9, GREEN); packet(LX1, LX0, LY[0], 16.9, 17.5, GREEN)
pulse(732, LY[0], [1.4, 16.9], GREEN, 15, 1.9); pulse(732, LY[1], [3.4], GREEN, 15, 1.9)
pulse(732, LY[2], [5.9, 6.8, 7.7, 9.8, 10.6], BLUE, 15, 1.9)

# ------------------------------------------------------------------ the card
CX, CY, CW, CH = 40, 130, 250, 292
add('<rect x="%g" y="%g" width="%g" height="%g" rx="14" fill="#121619" stroke="#FFFFFF" stroke-opacity=".2" filter="url(#sh)"/>' % (CX, CY, CW, CH))
offv = vis([(OFF0, OFF1)], 0.25)
add('<rect class="%s" opacity="0" x="%g" y="%g" width="%g" height="%g" rx="14" fill="%s" fill-opacity=".05" stroke="%s" stroke-opacity=".7" stroke-width="1.5"/>' % (offv, CX, CY, CW, CH, RED, RED))
# status
onl = vis([(0, OFF0), (OFF1, T)], 0.2)
add('<g class="%s"><circle cx="61" cy="154" r="5" fill="%s"/>' % (onl, GREEN)); text(74, 158.5, "ONLINE", "st", 'fill="%s"' % GREEN); add('</g>')
add('<g class="%s" opacity="0"><circle cx="61" cy="154" r="5" fill="%s"/>' % (offv, RED)); text(74, 158.5, "OFFLINE", "st", 'fill="%s"' % RED); add('</g>')
for (a, b), s in zip([(13.5, 14.5), (14.5, 15.5), (15.5, 16.5), (16.5, 17.5)], ["5s", "35s", "1m 05s", "1m 35s"]):
    add('<g class="%s" opacity="0">' % vis([(a + 0.1, b - 0.05)], 0.1)); text(138, 158.5, s, "st", 'fill="%s"' % RED); add('</g>')
pulse(61, 154, [2.4, 4.4, 17.5], GREEN, 5, 3.4, 0.9); pulse(61, 154, [13.5, 14.5, 15.5, 16.5], RED, 5, 3.4, 0.9)
for (a, b), s in zip([(0, 12.2), (12.2, 17.0), (17.0, T)], ["10:42", "10:44", "10:46"]):
    add('<g class="%s" opacity="0">' % vis([(a, b - 0.2)], 0.2)); text(228, 158, s, "clk", 'text-anchor="end"'); add('</g>')
add('<path d="M238 150.5h10M238 154.5h10M238 158.5h10" stroke="%s" stroke-width="1.4" stroke-linecap="round"/>' % GREY)
add('<circle cx="265" cy="154.5" r="3.2" fill="none" stroke="%s" stroke-width="1.4"/><circle cx="265" cy="154.5" r="6" fill="none" stroke="%s" stroke-width="2.6" stroke-dasharray="2.4 2.31"/>' % (GREY, GREY))
# speeds
text(56, 186, "↓ DOWNLOAD", "lbl"); text(165, 186, "↑ UPLOAD", "lbl")
text(122, 216, "Mbps", "unit"); text(224, 216, "Mbps", "unit")
for x, olds, news, t in ((56, "88.7", "93.4", DL_DONE), (165, "20.9", "21.6", UL_DONE)):
    add('<g class="%s">' % vis([(0, t - 0.15)], 0.15)); text(x, 218, olds, "big"); add('</g>')
    add('<g class="%s" opacity="0">' % vis([(t, T)], 0.15)); text(x, 218, news, "big"); add('</g>')
    fl = kf([(0, "opacity:0"), (t - 0.01, "opacity:0"), (t + 0.1, "opacity:.28"), (t + 0.9, "opacity:0")], "f")
    add('<rect class="%s" opacity="0" x="%g" y="192" width="100" height="32" rx="6" fill="%s"/>' % (fl, x - 6, BLUE))
# spark bars
random.seed(7)
hs = [random.uniform(0.72, 0.97) for _ in range(29)]
hs[9], hs[10], hs[21] = 0.38, 0.55, 0.6
SX, SY, SH = 56, 228, 34
for i, h in enumerate(hs):
    add('<rect x="%g" y="%g" width="5" height="%g" rx="1" fill="%s" opacity="%s"/>' % (SX + i * 7.3, SY + SH * (1 - h), SH * h, BLUE, ".4"))
last = kf([(0, "opacity:.6"), (UL_DONE, "opacity:.6"), (UL_DONE + 0.3, "opacity:0")], "b")
add('<rect class="%s" x="%g" y="%g" width="5" height="%g" rx="1" fill="%s"/>' % (last, SX + 28 * 7.3, SY + SH * (1 - hs[28]), SH * hs[28], BLUE))
grow = kf([(0, "transform:scaleY(0)"), (UL_DONE, "transform:scaleY(0)"), (UL_DONE + 0.5, "transform:scaleY(1)")], "b")
add('<rect class="%s btm" x="%g" y="%g" width="5" height="%g" rx="1" fill="%s"/>' % (grow, SX + 29 * 7.3, SY + SH * 0.04, SH * 0.96, BLUE))
for (a, b), s in zip([(0, 5.6), (5.8, UL_DONE - 0.2), (UL_DONE, T)], ["Last test 10:41:07 - Cloudflare", "Running speed test...", "Last test 10:42:07 - Cloudflare"]):
    add('<g class="%s" opacity="0">' % vis([(a, b)], 0.15)); text(56, 277, s, "tiny"); add('</g>')
# grid
text(56, 302, "PING", "lbl"); text(165, 302, "JITTER", "lbl"); text(165, 319, "2 ms", "val")
text(56, 342, "UPTIME", "lbl"); text(165, 342, "OUTAGES", "lbl")
text(56, 382, "ISP", "lbl"); text(56, 399, "Example Fiber", "val"); text(165, 382, "PUBLIC IP", "lbl"); text(165, 399, "203.0.113.42", "val")
def swap(x, y, items, cls="val", extra=""):
    for (a, b), s in items:
        add('<g class="%s" opacity="0">' % vis([(a, b - 0.15)], 0.15)); text(x, y, s, cls, extra); add('</g>')
swap(56, 319, [((0, OFF0), "14 ms"), ((OFF0, OFF1), "--"), ((OFF1, T), "15 ms")])
swap(56, 359, [((0, OFF0), "100.0%"), ((OFF0, OFF1), "99.9%"), ((OFF1, T), "99.8%")])
swap(165, 359, [((0, OFF0), "none"), ((OFF0, OFF1), "1  (ongoing)"), ((OFF1, T), "1  (1m 40s)")])
hl = kf([(0, "opacity:0"), (OFF0, "opacity:0"), (OFF0 + 0.2, "opacity:.22"), (OFF0 + 1.2, "opacity:0")], "f")
add('<rect class="%s" opacity="0" x="159" y="330" width="112" height="36" rx="6" fill="%s"/>' % (hl, RED))

# ------------------------------------------------------------------ card -> csv drops
ROWT = [4.5, 11.2, 13.7, 17.7]
add('<line x1="165" y1="426" x2="165" y2="456" stroke="#2A3540" stroke-width="1.5" stroke-dasharray="2 5" stroke-linecap="round"/>')
ds = [(0, "opacity:0;transform:translate(0px,0px)")]
for t in ROWT:
    ds += [(t - 0.45, "opacity:0;transform:translate(0px,0px)"), (t - 0.4, "opacity:1;transform:translate(0px,0px)"),
           (t, "opacity:1;transform:translate(0px,32px)"), (t + 0.1, "opacity:0;transform:translate(0px,32px)"), (t + 0.12, "opacity:0;transform:translate(0px,0px)")]
add('<g class="%s" opacity="0"><circle cx="165" cy="425" r="8" fill="%s" opacity=".18"/><circle cx="165" cy="425" r="3.4" fill="%s"/></g>' % (kf(ds, "d"), AMBER, AMBER))

# ------------------------------------------------------------------ bottom: CSV log
BY, BH = 462, 108
p4 = vis([(18.2, 23.4)], 0.4)
add('<rect x="40" y="%g" width="430" height="%g" rx="12" fill="#0F1418" stroke="#26303A"/>' % (BY, BH))
add('<rect x="490" y="%g" width="470" height="%g" rx="12" fill="#0F1418" stroke="#26303A"/>' % (BY, BH))
add('<g class="%s" opacity="0"><rect x="40" y="%g" width="430" height="%g" rx="12" fill="none" stroke="%s" stroke-opacity=".7"/><rect x="490" y="%g" width="470" height="%g" rx="12" fill="none" stroke="%s" stroke-opacity=".7"/></g>' % (p4, BY, BH, AMBER, BY, BH, AMBER))
add('<path d="M56 473h8l4 4v10H56z" fill="none" stroke="%s" stroke-width="1.3" stroke-linejoin="round"/>' % GREY)
text(76, 485, "netcoffee-log.csv", "mono", 'fill="#C5D0D8"')
text(454, 485, "one row per check and test", "tiny", 'text-anchor="end"')
COLS = [56, 128, 184, 254, 318, 386]
add('<text y="500" class="mono" fill="#5F6E7A" font-size="10">' + "".join('<tspan x="%g">%s</tspan>' % (x, s) for x, s in zip(COLS, ["timestamp", "type", "status", "ping_ms", "down_mbps", "up_mbps"])) + '</text>')
add('<line x1="56" y1="505" x2="454" y2="505" stroke="#1E2730"/>')
rows = [("10:41:30", "check", "Online", "14", "", "", GREEN, None),
        ("10:42:00", "check", "Online", "14", "", "", GREEN, ROWT[0]),
        ("10:42:07", "speed", "Online", "14", "93.4", "21.6", GREEN, ROWT[1]),
        ("10:44:30", "check", "Offline", "", "", "", RED, ROWT[2]),
        ("10:46:10", "check", "Online", "15", "", "", GREEN, ROWT[3])]
scroll = kf([(0, "transform:translate(0px,0px)"), (ROWT[2] - 0.05, "transform:translate(0px,0px)"), (ROWT[2] + 0.25, "transform:translate(0px,-16px)"),
             (ROWT[3] - 0.05, "transform:translate(0px,-16px)"), (ROWT[3] + 0.25, "transform:translate(0px,-32px)")], "c")
add('<g clip-path="url(#rows)"><g class="%s">' % scroll)
for i, r in enumerate(rows):
    y = 520 + i * 16
    if r[7] is not None:
        t = r[7]
        add('<g class="%s" opacity="0">' % vis([(t, T)], 0.25))
        fl = kf([(0, "opacity:0"), (t, "opacity:0"), (t + 0.15, "opacity:.25"), (t + 1.3, "opacity:0")], "f")
        add('<rect class="%s" opacity="0" x="50" y="%g" width="410" height="15" rx="4" fill="%s"/>' % (fl, y - 11, r[6]))
    else:
        add('<g opacity=".55">')
    add('<text y="%g" class="mono">' % y + "".join('<tspan x="%g" fill="%s">%s</tspan>' % (x, (r[6] if k == 2 else "#C5D0D8" if k else "#8899A6"), s) for k, (x, s) in enumerate(zip(COLS, r[:6])) if s) + '</text></g>')
add('</g></g>')
add('<path d="M475 512l6 5-6 5" fill="none" stroke="%s" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>' % GREY)

# ------------------------------------------------------------------ bottom: History
text(506, 485, "History", "tt"); text(560, 485, "Today", "ts")
for k, (t, s) in enumerate([(20.6, "Uptime 99.8%"), (21.2, "1 outage, 1m 40s"), (21.8, "Avg ↓ 91 Mbps")]):
    x = [620, 716, 842][k]; w = [88, 116, 102][k]
    add('<g class="%s" opacity="0"><rect x="%g" y="471" width="%g" height="20" rx="10" fill="%s" fill-opacity=".12" stroke="%s" stroke-opacity=".5"/>' % (vis([(t, 23.4)], 0.3), x, w, [GREEN, RED, BLUE][k], [GREEN, RED, BLUE][k]))
    text(x + w / 2, 485, s, "tag", 'text-anchor="middle" fill="%s"' % [GREEN, RED, BLUE][k]); add('</g>')
TX0, TX1, NOW, REC = 506, 944, 850, 886
add('<rect x="%g" y="498" width="%g" height="8" rx="4" fill="#1B232B"/>' % (TX0, TX1 - TX0))
add('<rect x="%g" y="498" width="%g" height="8" rx="4" fill="%s" opacity=".9"/>' % (TX0, NOW - TX0, GREEN))
rg = kf([(0, "transform:scaleX(0)"), (OFF0, "transform:scaleX(0)"), (OFF1, "transform:scaleX(1)")], "g")
add('<rect class="%s lft" x="%g" y="498" width="%g" height="8" fill="%s"/>' % (rg, NOW - 2, REC - NOW + 2, RED))
gg = kf([(0, "transform:scaleX(0)"), (OFF1, "transform:scaleX(0)"), (23.4, "transform:scaleX(1)")], "g")
add('<rect class="%s lft" x="%g" y="498" width="%g" height="8" rx="2" fill="%s" opacity=".9"/>' % (gg, REC, TX1 - REC - 20, GREEN))
text(TX0, 519, "online / offline", "tiny"); text(TX0, 560, "download speed", "tiny")
# outage callout on the timeline
add('<g class="%s" opacity="0"><path d="M%g 510v8" stroke="%s" stroke-width="1.2"/>' % (vis([(19.4, 23.4)], 0.3), (NOW + REC) / 2, RED))
text((NOW + REC) / 2, 529, "10:44 outage", "tag", 'text-anchor="middle" fill="%s"' % RED); add('</g>')
# speed chart
random.seed(3)
def line(x0, x1, n):
    pts = []
    for i in range(n + 1):
        x = x0 + (x1 - x0) * i / n
        pts.append((x, 536 + random.uniform(-5, 5) + (9 if 0.42 < i / n < 0.5 and x1 - x0 > 200 else 0)))
    return pts
def path(pts): return "M" + " L".join("%.1f %.1f" % p for p in pts)
a1, a2 = line(TX0, NOW - 4, 44), line(REC + 4, TX1 - 22, 5)
add('<path d="%s" fill="none" stroke="%s" stroke-width="1.5" stroke-linejoin="round" opacity=".3"/>' % (path(a1), BLUE))
dr1 = kf([(0, "stroke-dashoffset:1;opacity:0"), (18.5, "stroke-dashoffset:1;opacity:1"), (20.3, "stroke-dashoffset:0;opacity:1"), (23.4, "stroke-dashoffset:0;opacity:1"), (23.7, "stroke-dashoffset:0;opacity:0")], "l")
dr2 = kf([(0, "stroke-dashoffset:1;opacity:0"), (20.3, "stroke-dashoffset:1;opacity:1"), (20.7, "stroke-dashoffset:0;opacity:1"), (23.4, "stroke-dashoffset:0;opacity:1"), (23.7, "stroke-dashoffset:0;opacity:0")], "l")
ar = vis([(20.0, 23.4)], 0.6)
add('<path class="%s" opacity="0" d="%s L%.1f 552 L%.1f 552Z" fill="url(#area)"/>' % (ar, path(a1), a1[-1][0], a1[0][0]))
add('<path class="%s" d="%s" pathLength="1" stroke-dasharray="1" stroke-dashoffset="1" fill="none" stroke="%s" stroke-width="2" stroke-linejoin="round" stroke-linecap="round"/>' % (dr1, path(a1), BLUE))
add('<path class="%s" d="%s" pathLength="1" stroke-dasharray="1" stroke-dashoffset="1" fill="none" stroke="%s" stroke-width="2" stroke-linejoin="round" stroke-linecap="round"/>' % (dr2, path(a2), BLUE))
add('<rect class="%s" opacity="0" x="%g" y="524" width="%g" height="28" fill="%s" fill-opacity=".10"/>' % (vis([(19.4, 23.4)], 0.3), NOW, REC - NOW, RED))

add('</g>')  # scene

# ------------------------------------------------------------------ assemble
style = '''
text{font-family:"Segoe UI",system-ui,-apple-system,"Helvetica Neue",Arial,sans-serif}
.h1{font-size:20px;font-weight:700;fill:#FFFFFF}.h1s{font-size:14px;fill:#8899A6}
.pl{font-size:12.5px;font-weight:600;fill:#D5DEE5}.pn{font-size:10.5px;font-weight:700}
.cap{font-size:19px;font-weight:600;fill:#E8EEF2}
.lbl{font-size:10px;font-weight:600;fill:#8899A6;letter-spacing:.3px}.val{font-size:13px;fill:#E8EEF2}
.unit{font-size:11px;fill:#8899A6}.big{font-size:28px;font-weight:300;fill:#FFFFFF}
.st{font-size:13px;font-weight:600}.clk{font-size:11px;fill:#8899A6}.tiny{font-size:10px;fill:#8899A6}
.tt{font-size:13.5px;font-weight:600;fill:#E8EEF2}.ts{font-size:11px;fill:#8899A6}
.tag{font-size:11px;font-weight:600}
.mono{font-family:Consolas,"SF Mono",Menlo,"DejaVu Sans Mono",monospace;font-size:11px}
.ctr{transform-box:fill-box;transform-origin:center}
.lft{transform-box:fill-box;transform-origin:left center}
.btm{transform-box:fill-box;transform-origin:center bottom}
'''
freeze = ""
if len(sys.argv) > 2:
    freeze = "*{animation-play-state:paused!important;animation-delay:-%ss!important}" % sys.argv[2]
svg = ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 %d %d" width="%d" height="%d" role="img" '
       'aria-label="How NetCoffee works: it checks connectivity every 30 seconds, runs a speed test every 60 seconds, '
       'detects and times outages, and logs everything to a CSV file shown in the History window.">\n'
       '<title>How NetCoffee works</title>\n<style>%s%s%s</style>\n%s\n</svg>\n') % (W, H, W, H, style, "\n".join(css), freeze, "\n".join(body))
open(sys.argv[1], "w", encoding="utf-8", newline="\n").write(svg)
print(len(svg), "bytes")
