#!/usr/bin/env python3
"""Builds Cypher's Windows icons from the approved mark geometry (Mac app, handoff/icon-v2).

Writes into src/Cypher.Win/Assets/Icons:
  Cypher.ico                      the app icon: 16, 20, 24, 32, 40, 48, 64 and 256 px (256 as PNG)
  TrayWhite.ico, TrayBlack.ico    the tray mark for dark and light taskbars: 16, 20, 24, 32, 40, 48 px
  TrayWhiteAttention.ico,         the same at 45 percent with a solid dot at the bottom right,
  TrayBlackAttention.ico          shown while the app waits for the user (Mac: Glyph.menuBar(attention:))
and src/Cypher.Win/Shell/TrayIconData.g.cs, the four tray icons packed into code for the app.

  python3 tools/IconBuild/build_icons.py            build (rerunnable, output is deterministic)
  python3 tools/IconBuild/build_icons.py --compare <mac icon_256x256.png>
                                                     also measure the 256 px render against the Mac's

Needs numpy (BSD-3-Clause). Everything else is the standard library, so no browser or font
renderer decides the antialiasing and every run gives the same bytes.

The geometry is the Mac master: seven parallel-sided segments on an octagonal ring, the eighth
position (pointing right) open. Sizes the Mac also ships (16, 32, 64, 256) use its numbers
exactly; 20, 24, 40 and 48 are Windows-only sizes, drawn the same way with edges snapped to
whole pixels so the shell never has to scale a neighbour size down to mush.
"""
import math
import os
import struct
import sys
import zlib

import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
OUT = os.path.join(ROOT, 'src', 'Cypher.Win', 'Assets', 'Icons')

TILE_RGB = (10, 10, 10)                      # #0A0A0A, the Mac tile
TILE, RADIUS = 824.0, 185.4                  # master tile and corner radius on the 1024 canvas

# App icon per pixel size: tile edge, mark centre x, outer apothem, inner apothem, gap.
APP = {
    256: dict(tile=206, cx=130, R=59, r=34, g=4),      # Mac
    64: dict(tile=52, cx=32, R=15, r=8, g=1.8),        # Mac
    48: dict(tile=40, cx=24, R=11, r=6, g=1.4),
    40: dict(tile=32, cx=20, R=10, r=5, g=1.1),
    32: dict(tile=26, cx=16, R=8, r=4, g=0.9),         # Mac: gaps are thin facet lines
    24: dict(tile=20, cx=12, R=6, r=3, g=0.7),
    20: dict(tile=18, cx=10, R=6, r=3, g=0),           # solid angular C, as the Mac's 16
    16: dict(tile=14, cx=8, R=5, r=2.5, g=0),          # Mac
}

# Tray mark per pixel size: outer apothem, inner apothem, gap, centred in the box. The Mac menu
# bar glyph is R 8, r 4.5, gap 0.8 in an 18 px box; the tray box is 16 px at 100 percent, so the
# mark keeps the same share of its box and every vertical and horizontal edge on a pixel line.
TRAY = {
    16: dict(R=7, r=4, g=0.8),      # 100 percent
    20: dict(R=9, r=5, g=1.0),      # 125 percent
    24: dict(R=11, r=6, g=1.2),     # 150 percent
    32: dict(R=14, r=8, g=1.6),     # 200 percent
    40: dict(R=18, r=10, g=2.0),    # 250 percent
    48: dict(R=21, r=12, g=2.4),    # 300 percent
}


def segments(cx, cy, R, r, g):
    """The seven segments as quads. Position 0 (pointing right) is the open one."""
    t = math.tan(math.radians(22.5))
    d = (g / 2) / math.cos(math.radians(22.5))
    base = [(R, -(t * R - d)), (R, t * R - d), (r, t * r - d), (r, -(t * r - d))]
    out = []
    for k in range(1, 8):
        a = math.radians(45 * k)
        ca, sa = math.cos(a), math.sin(a)
        out.append([(cx + x * ca - y * sa, cy + x * sa + y * ca) for x, y in base])
    return out


# Apple style continuous corner (top right), three cubics as offsets in units of the radius.
CORNER = [
    ((1.52866483, 0), (1.08849296, 0), (0.86840694, 0), (0.63149379, 0.07491139)),
    ((0.63149379, 0.07491139), (0.37282383, 0.16905956), (0.16905956, 0.37282383), (0.07491139, 0.63149379)),
    ((0.07491139, 0.63149379), (0, 0.86840694), (0, 1.08849296), (0, 1.52866483)),
]


def squircle(x0, y0, size, radius, n=24):
    """Rounded square with continuous corners, flattened to a polygon."""
    cx, cy, h = x0 + size / 2, y0 + size / 2, size / 2
    pts = []
    for q in range(4):
        a = math.pi / 2 * q
        ca, sa = math.cos(a), math.sin(a)
        for seg in CORNER:
            ctrl = []
            for u, v in seg:
                x, y = h - u * radius, -h + v * radius
                ctrl.append((cx + x * ca - y * sa, cy + x * sa + y * ca))
            for i in range(n + 1):
                s = i / n
                m = 1 - s
                pts.append(tuple(m ** 3 * ctrl[0][j] + 3 * m * m * s * ctrl[1][j] + 3 * m * s * s * ctrl[2][j] + s ** 3 * ctrl[3][j] for j in (0, 1)))
    return pts


def coverage(w, h, polys, ss):
    """Antialiased coverage (0..1) of convex polygons by supersampling at ss x ss per pixel."""
    big = np.zeros((h * ss, w * ss), dtype=bool)
    cols = np.arange(w * ss) + 0.5
    for pts in polys:
        p = np.array(pts, dtype=float) * ss
        ymin = max(0, int(math.floor(p[:, 1].min())))
        ymax = min(h * ss, int(math.ceil(p[:, 1].max())))
        if ymax <= ymin:
            continue
        ys = np.arange(ymin, ymax) + 0.5
        xl = np.full(len(ys), np.inf)
        xr = np.full(len(ys), -np.inf)
        for i in range(len(p)):
            (xa, ya), (xb, yb) = p[i], p[(i + 1) % len(p)]
            if ya == yb:
                continue
            hit = (ys >= min(ya, yb)) & (ys < max(ya, yb))
            x = xa + (ys - ya) * (xb - xa) / (yb - ya)
            xl = np.where(hit, np.minimum(xl, x), xl)
            xr = np.where(hit, np.maximum(xr, x), xr)
        big[ymin:ymax] |= (cols[None, :] >= xl[:, None]) & (cols[None, :] < xr[:, None])
    return big.reshape(h, ss, w, ss).mean(axis=(1, 3))


def disc(w, h, cx, cy, radius, ss=16):
    ys = (np.arange(h * ss) + 0.5) / ss
    xs = (np.arange(w * ss) + 0.5) / ss
    inside = (xs[None, :] - cx) ** 2 + (ys[:, None] - cy) ** 2 <= radius ** 2
    return inside.reshape(h, ss, w, ss).mean(axis=(1, 3))


def app_icon(size):
    """The tile with its 7 percent white hairline and the white mark, straight alpha RGBA."""
    s = APP[size]
    ss = 8 if size >= 128 else 16
    m = (size - s['tile']) / 2
    rad = RADIUS / TILE * s['tile']
    hw = max(1.0, size / 512.0)
    tile = coverage(size, size, [squircle(m, m, s['tile'], rad)], ss)
    inner = coverage(size, size, [squircle(m + hw, m + hw, s['tile'] - 2 * hw, rad - hw)], ss)
    mark = coverage(size, size, segments(s['cx'], size / 2, s['R'], s['r'], s['g']), ss)
    edge = np.clip(tile - inner, 0, 1)[..., None] * 0.07
    rgb = np.array(TILE_RGB, dtype=float) * (1 - edge) + 255.0 * edge
    rgb = rgb * (1 - mark[..., None]) + 255.0 * mark[..., None]
    return np.concatenate([np.round(rgb), np.round(tile[..., None] * 255)], axis=-1).astype(np.uint8)


def tray_mark(size, rgb, attention):
    s = TRAY[size]
    c = size / 2
    a = coverage(size, size, segments(c, c, s['R'], s['r'], s['g']), 16)
    if attention:
        # Mac: the mark at 45 percent, a 5 pt dot at the bottom right of the 18 pt box and a
        # clear ring 1.5 pt wide around it so the dot stays apart from the lower segment.
        k = size / 18.0
        cx = cy = 15.0 * k
        ring = disc(size, size, cx, cy, 4.0 * k)
        dot = disc(size, size, cx, cy, 2.5 * k)
        a = np.maximum(a * 0.45 * (1 - ring), dot)
    out = np.zeros((size, size, 4), dtype=np.uint8)
    out[..., :3] = rgb
    out[..., 3] = np.round(a * 255)
    return out


def png_bytes(rgba):
    h, w, _ = rgba.shape
    raw = np.zeros((h, w * 4 + 1), dtype=np.uint8)
    raw[:, 1:] = rgba.reshape(h, w * 4)

    def chunk(tag, data):
        c = struct.pack('>I', len(data)) + tag + data
        return c + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff)

    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(raw.tobytes(), 9)) + chunk(b'IEND', b''))


def dib_bytes(rgba):
    """A 32 bit icon frame: BITMAPINFOHEADER with doubled height, bottom-up BGRA, then an all
    zero AND mask (the alpha channel decides). Small frames stay BMP because some older shell
    paths still read only BMP frames below 256 px."""
    h, w, _ = rgba.shape
    header = struct.pack('<IiiHHIIiiII', 40, w, h * 2, 1, 32, 0, w * h * 4, 0, 0, 0, 0)
    bgra = rgba[::-1, :, [2, 1, 0, 3]].tobytes()
    mask_row = ((w + 31) // 32) * 4
    return header + bgra + b'\0' * (mask_row * h)


def write_ico(path, frames):
    """frames: list of RGBA arrays, smallest first. 256 px frames are stored as PNG."""
    blobs = [png_bytes(f) if f.shape[0] >= 256 else dib_bytes(f) for f in frames]
    out = struct.pack('<HHH', 0, 1, len(frames))
    offset = 6 + 16 * len(frames)
    for f, b in zip(frames, blobs):
        n = f.shape[0]
        out += struct.pack('<BBBBHHII', n % 256, n % 256, 0, 0, 1, 32, len(b), offset)
        offset += len(b)
    with open(path, 'wb') as fh:
        fh.write(out + b''.join(blobs))


def read_png(path):
    """Minimal reader for 8 bit RGBA or RGB non-interlaced PNGs (what the Mac iconset holds)."""
    data = open(path, 'rb').read()
    pos, idat = 8, b''
    while pos < len(data):
        n, tag = struct.unpack('>I4s', data[pos:pos + 8])
        body = data[pos + 8:pos + 8 + n]
        if tag == b'IHDR':
            w, h, depth, ctype = struct.unpack('>IIBB', body[:10])
        elif tag == b'IDAT':
            idat += body
        pos += 12 + n
    assert depth == 8 and ctype in (2, 6), 'unsupported PNG'
    bpp = 4 if ctype == 6 else 3
    raw = zlib.decompress(idat)
    stride = w * bpp
    img = np.zeros((h, stride), dtype=np.int32)
    prev = np.zeros(stride, dtype=np.int32)
    for y in range(h):
        ft = raw[y * (stride + 1)]
        line = np.frombuffer(raw[y * (stride + 1) + 1:(y + 1) * (stride + 1)], dtype=np.uint8).astype(np.int32)
        cur = np.zeros(stride, dtype=np.int32)
        for x in range(stride):
            a = cur[x - bpp] if x >= bpp else 0
            b = prev[x]
            c = prev[x - bpp] if x >= bpp else 0
            if ft == 0: v = 0
            elif ft == 1: v = a
            elif ft == 2: v = b
            elif ft == 3: v = (a + b) // 2
            else:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                v = a if pa <= pb and pa <= pc else (b if pb <= pc else c)
            cur[x] = (line[x] + v) & 0xFF
        img[y] = cur
        prev = cur
    img = img.reshape(h, w, bpp)
    if bpp == 3:
        img = np.concatenate([img, np.full((h, w, 1), 255)], axis=-1)
    return img


def compare(mac_png):
    ours = app_icon(256).astype(np.int32)
    mac = read_png(mac_png)
    if mac.shape != ours.shape:
        print('compare: size differs, Mac %s, ours %s' % (mac.shape, ours.shape))
        return
    diff = np.abs(ours - mac)
    # Compare premultiplied colour too, since a fully transparent pixel's RGB means nothing.
    pm = np.abs(ours[..., :3] * ours[..., 3:4] // 255 - mac[..., :3] * mac[..., 3:4] // 255)
    print('compare 256 px with %s' % mac_png)
    print('  max channel difference (straight RGBA): %d' % diff.max())
    print('  max premultiplied colour difference: %d, mean %.4f' % (pm.max(), pm.mean()))
    print('  pixels differing by more than 2: %d of %d' % (int((diff.max(axis=-1) > 2).sum()), 256 * 256))
    print('  opaque coverage: ours %d px, Mac %d px' % (int((ours[..., 3] > 127).sum()), int((mac[..., 3] > 127).sum())))


def main():
    os.makedirs(OUT, exist_ok=True)
    write_ico(os.path.join(OUT, 'Cypher.ico'), [app_icon(n) for n in sorted(APP)])
    for name, rgb in (('White', (255, 255, 255)), ('Black', (0, 0, 0))):
        write_ico(os.path.join(OUT, 'Tray%s.ico' % name), [tray_mark(n, rgb, False) for n in sorted(TRAY)])
        write_ico(os.path.join(OUT, 'Tray%sAttention.ico' % name), [tray_mark(n, rgb, True) for n in sorted(TRAY)])
    write_tray_source()
    print('wrote icons to %s' % OUT)
    if len(sys.argv) == 3 and sys.argv[1] == '--compare':
        compare(sys.argv[2])
    if len(sys.argv) == 3 and sys.argv[1] == '--preview':
        preview(sys.argv[2])


def write_tray_source():
    """The four tray icons as raw deflate in base64 inside a C# file, so Cypher.Win carries them
    without a resource entry in its project file. Decoded once at start by TrayIcon."""
    import base64
    lines = []
    for name in ('TrayWhite', 'TrayBlack', 'TrayWhiteAttention', 'TrayBlackAttention'):
        raw = open(os.path.join(OUT, name + '.ico'), 'rb').read()
        c = zlib.compressobj(9, zlib.DEFLATED, -15)
        packed = base64.b64encode(c.compress(raw) + c.flush()).decode('ascii')
        lines.append('        ["%s"] = "%s",' % (name, packed))
    src = ('// Generated by tools/IconBuild/build_icons.py from Assets/Icons/Tray*.ico. Do not edit.\n'
           'using System.Collections.Generic;\n\n'
           'namespace Cypher.Win.Shell;\n\n'
           'internal static class TrayIconData\n{\n'
           '    /// <summary>Icon name to the .ico file as raw deflate, base64.</summary>\n'
           '    public static readonly IReadOnlyDictionary<string, string> Deflated = new Dictionary<string, string>\n    {\n'
           + '\n'.join(lines) + '\n    };\n}\n')
    with open(os.path.join(ROOT, 'src', 'Cypher.Win', 'Shell', 'TrayIconData.g.cs'), 'w') as fh:
        fh.write(src)


def preview(folder):
    """Writes enlarged PNGs of every frame into a working folder, for looking at."""
    os.makedirs(folder, exist_ok=True)
    for n in sorted(APP):
        img = app_icon(n)
        k = max(1, 256 // n)
        open(os.path.join(folder, 'app-%d.png' % n), 'wb').write(png_bytes(np.repeat(np.repeat(img, k, 0), k, 1)))
    for n in sorted(TRAY):
        for att in (False, True):
            for name, rgb, bg in (('white', (255, 255, 255), (32, 32, 32)), ('black', (0, 0, 0), (238, 238, 238))):
                img = tray_mark(n, rgb, att).astype(float)
                a = img[..., 3:4] / 255
                flat = img[..., :3] * a + np.array(bg, dtype=float) * (1 - a)
                flat = np.concatenate([np.round(flat), np.full(a.shape, 255.0)], -1).astype(np.uint8)
                k = 192 // n
                open(os.path.join(folder, 'tray-%s%s-%d.png' % (name, '-att' if att else '', n)), 'wb').write(png_bytes(np.repeat(np.repeat(flat, k, 0), k, 1)))


if __name__ == '__main__':
    main()
