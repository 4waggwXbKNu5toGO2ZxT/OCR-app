#!/usr/bin/env python3
"""Generate the ScribeLite app icon (.ico and .png). Pure Python, no dependencies."""
import zlib, struct, math, os

SS = 4  # supersample factor

def clamp(v, lo=0.0, hi=1.0):
    return max(lo, min(hi, v))

def sd_round_rect(x, y, cx, cy, hw, hh, r):
    qx = abs(x - cx) - (hw - r)
    qy = abs(y - cy) - (hh - r)
    ax = max(qx, 0.0); ay = max(qy, 0.0)
    return math.hypot(ax, ay) + min(max(qx, qy), 0.0) - r

def lerp(a, b, t):
    return a + (b - a) * t

def mix(c1, c2, t):
    return tuple(lerp(c1[i], c2[i], t) for i in range(3))

def render(size):
    """Render the icon at given pixel size, return list of (r,g,b,a) rows."""
    S = size * SS
    px = [[(0, 0, 0, 0)] * S for _ in range(S)]

    # geometry in unit space [0..1]
    corner_r = 0.22
    # document sheet
    doc_cx, doc_cy = 0.5, 0.54
    doc_hw, doc_hh = 0.27, 0.33
    fold = 0.115

    # text bars (x0,x1,y,half-height)
    bar1 = (0.36, 0.62, 0.42, 0.026)
    bar2 = (0.36, 0.62, 0.52, 0.026)
    bar3 = (0.36, 0.52, 0.62, 0.032)

    grad_top = (255, 176, 138)   # light salmon
    grad_mid = (250, 128, 114)   # salmon
    grad_bot = (233, 100, 122)   # pink-salmon

    warm_white = (255, 251, 248)
    line_muted = (214, 130, 116)

    for j in range(S):
        y = (j + 0.5) / S
        ty = clamp(y)
        if ty < 0.5:
            base = mix(grad_top, grad_mid, ty / 0.5)
        else:
            base = mix(grad_mid, grad_bot, (ty - 0.5) / 0.5)
        for i in range(S):
            x = (i + 0.5) / S
            d_tile = sd_round_rect(x, y, 0.5, 0.5, 0.47, 0.47, corner_r)
            if d_tile > 0:
                continue
            alpha = clamp(-d_tile * S * 1.2 + 0.5)
            r, g, b = base

            # document sheet with folded top-right corner
            d_doc = sd_round_rect(x, y, doc_cx, doc_cy, doc_hw, doc_hh, 0.05)
            # fold triangle cut: point (1,0)-ish region above diagonal from fold start
            fx0 = doc_cx + doc_hw - fold   # fold left edge on top side
            fy0 = doc_cy - doc_hh          # top edge
            # signed dist to half-plane below the fold diagonal
            diag = ((fx0 + fold) - fy0)  # constant for line x - y = k where k = fx0+fold... compute:
            k = (fx0 + fold) - fy0        # points with (x + (-y)) > k are outside (cut)
            d_cut = (x - y) - k           # negative inside kept region
            d_sheet = max(d_doc, d_cut)
            if d_sheet < 0:
                t = clamp(-d_sheet * S * 1.2 + 0.5)
                r, g, b = mix((r, g, b), warm_white, t)

                # text bars on sheet
                for (bx0, bx1, by, bh) in (bar1, bar2, bar3):
                    dx = max(bx0 - x, x - bx1, 0.0)
                    dy = abs(y - by) - bh
                    d_bar = math.hypot(max(dx, 0.0), max(dy, 0.0)) + min(max(dx, dy), 0.0)
                    if d_bar < 0:
                        col = line_muted if by < 0.6 else (250, 110, 96)
                        tt = clamp(-d_bar * S * 1.2 + 0.5)
                        r, g, b = mix((r, g, b), col, tt)

                # folded corner flap shading
                d_flap = sd_round_rect(x, y, fx0 + fold / 2, fy0 + fold / 2, fold / 2 * 0.9, fold / 2 * 0.9, 0.02)
                if d_flap < 0 and (x - y) - k >= 0:
                    pass  # cut region stays transparent over tile bg

            px[j][i] = (int(r), int(g), int(b), int(alpha * 255))
    return px

def downsample(px, ss):
    S = len(px)
    out = size = S // ss
    rows = []
    for j in range(out):
        row = []
        for i in range(out):
            rs = gs = bs = as_ = 0
            for dj in range(ss):
                for di in range(ss):
                    r, g, b, a = px[j * ss + dj][i * ss + di]
                    rs += r; gs += g; bs += b; as_ += a
            n = ss * ss
            row.append((rs // n, gs // n, bs // n, as_ // n))
        rows.append(row)
    return rows

def png_bytes(rows):
    h = len(rows); w = len(rows[0])
    raw = bytearray()
    for row in rows:
        raw.append(0)
        for (r, g, b, a) in row:
            raw += bytes((r, g, b, a))
    def chunk(tag, data):
        c = struct.pack('>I', len(data)) + tag + data
        return c + struct.pack('>I', zlib.crc32(tag + data) & 0xFFFFFFFF)
    ihdr = struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', ihdr)
            + chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b''))

def main():
    here = os.path.dirname(os.path.abspath(__file__))
    assets = os.path.join(here, 'Assets')
    os.makedirs(assets, exist_ok=True)

    sizes = [16, 24, 32, 48, 64, 128, 256]
    rendered = {}
    for s in sizes:
        rendered[s] = downsample(render(s), SS)
        print(f'rendered {s}px')

    # write .ico (PNG-compressed entries)
    ico_path = os.path.join(assets, 'app.ico')
    with open(ico_path, 'wb') as f:
        f.write(struct.pack('<HHH', 0, 1, len(sizes)))
        offset = 6 + 16 * len(sizes)
        blobs = []
        for s in sizes:
            data = png_bytes(rendered[s])
            w = 0 if s >= 256 else s
            f.write(struct.pack('<BBBBHHII', w, w, 0, 0, 1, 32, len(data), offset))
            blobs.append(data)
            offset += len(data)
        for b in blobs:
            f.write(b)

    # standalone png (256) for titlebar/about
    with open(os.path.join(assets, 'app.png'), 'wb') as f:
        f.write(png_bytes(rendered[256]))

    print('wrote', ico_path)

if __name__ == '__main__':
    main()
