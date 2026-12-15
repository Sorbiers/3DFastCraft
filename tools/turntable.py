"""Turntable video of a 3MF model for YouTube Shorts and the like.

    python tools/turntable.py model.3mf out.mp4 [frames]

1080x1920 portrait, 30 fps, 8 s, one full turn, so the clip loops without a jump.
Needs numpy, Pillow and ffmpeg on PATH. Optional [frames] renders only the first N,
for checking the framing quickly.

A small numpy rasteriser rather than the app's renderer: the app has no headless
render path, and this keeps the look (site background, orange rim light) in one file.
"""
import re, sys, zipfile, math, subprocess
import numpy as np
from PIL import Image

src, out = sys.argv[1], sys.argv[2]
W, H, SS, FPS, SECS = 1080, 1920, 2, 30, 8
w, h = W * SS, H * SS

# --- mesh from 3MF
z = zipfile.ZipFile(src)
V, T = [], []
for n in z.namelist():
    if n.endswith('.model'):
        t = z.read(n).decode('utf-8', 'ignore')
        for obj in re.finditer(r'<mesh>(.*?)</mesh>', t, re.S):
            base = len(V)
            V += [tuple(map(float, m)) for m in re.findall(r'<vertex x="([^"]+)" y="([^"]+)" z="([^"]+)"', obj[1])]
            T += [(int(a) + base, int(b) + base, int(c) + base) for a, b, c in re.findall(r'<triangle v1="(\d+)" v2="(\d+)" v3="(\d+)"', obj[1])]
V = np.array(V); T = np.array(T)
lo, hi = V.min(0), V.max(0)
V = V - np.array([(lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, lo[2]])  # centred, standing on z=0
radius = np.linalg.norm(V[:, :2], axis=1).max()
height = hi[2] - lo[2]

# normals (world)
P = V[T]
N = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0])
N /= np.linalg.norm(N, axis=1, keepdims=True) + 1e-12

# --- background: dark like the site, a soft glow behind the model
yy, xx = np.mgrid[0:H, 0:W]
d = np.sqrt(((xx - W / 2) / W) ** 2 + ((yy - H * 0.47) / H * 1.6) ** 2)
glow = np.clip(1 - d / 0.75, 0, 1) ** 2
bg = np.stack([12 + 22 * glow, 14 + 24 * glow, 17 + 30 * glow], -1)

base_col = np.array([0.80, 0.81, 0.83])  # light grey PLA
accent = np.array([1.0, 0.42, 0.17])     # the site's orange, as a rim light

elev = math.radians(32)
dist = radius * 4.2
fov = math.radians(24)
f = (w / 2) / math.tan(fov / 2) * 0.74
target = np.array([0, 0, height * 0.42])

frames = FPS * SECS
limit = int(sys.argv[3]) if len(sys.argv) > 3 else frames
ff = subprocess.Popen(['ffmpeg', '-y', '-loglevel', 'error', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', f'{W}x{H}',
                       '-r', str(FPS), '-i', '-', '-c:v', 'libx264', '-preset', 'slow', '-crf', '17',
                       '-pix_fmt', 'yuv420p', '-movflags', '+faststart', out], stdin=subprocess.PIPE)

for i in range(limit):
    az = 2 * math.pi * i / frames + math.radians(-35)
    eye = target + dist * np.array([math.cos(elev) * math.sin(az), -math.cos(elev) * math.cos(az), math.sin(elev)])
    fwd = target - eye; fwd /= np.linalg.norm(fwd)
    right = np.cross(fwd, [0, 0, 1]); right /= np.linalg.norm(right)
    up = np.cross(right, fwd)
    rel = V - eye
    cx, cy, cz = rel @ right, rel @ up, rel @ fwd
    sx = w / 2 + f * cx / cz
    sy = h * 0.47 - f * cy / cz

    # lights: a key from upper left of the camera, a fill, and an orange rim from behind
    key = -fwd * 0.85 + up * 0.55 - right * 0.40; key /= np.linalg.norm(key)
    rim = fwd * 0.8 + up * 0.4 + right * 0.4; rim /= np.linalg.norm(rim)
    view = -fwd
    n = N.copy()
    flip = (n @ view) < 0
    n[flip] *= -1  # two-sided
    lam = np.clip(n @ key, 0, 1)
    spec = np.clip(n @ ((key + view) / np.linalg.norm(key + view)), 0, 1) ** 40
    rimv = np.clip(n @ rim, 0, 1) ** 2
    shade = (0.38 + 0.62 * lam)[:, None] * base_col + 0.18 * spec[:, None] + 0.45 * rimv[:, None] * accent
    shade = np.clip(shade, 0, 1)

    img = np.zeros((h, w, 3)); zb = np.full((h, w), np.inf); mask = np.zeros((h, w), bool)
    X, Y, Z = sx[T], sy[T], cz[T]
    for k in range(len(T)):
        x0, x1, x2 = X[k]; y0, y1, y2 = Y[k]
        area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if abs(area) < 1e-9: continue
        bx0, bx1 = max(int(min(X[k])), 0), min(int(max(X[k])) + 1, w)
        by0, by1 = max(int(min(Y[k])), 0), min(int(max(Y[k])) + 1, h)
        if bx0 >= bx1 or by0 >= by1: continue
        py, px = np.mgrid[by0:by1, bx0:bx1] + 0.5
        w0 = ((x1 - px) * (y2 - py) - (x2 - px) * (y1 - py)) / area
        w1 = ((x2 - px) * (y0 - py) - (x0 - px) * (y2 - py)) / area
        w2 = 1 - w0 - w1
        inside = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not inside.any(): continue
        # perspective-correct depth
        zz = 1 / (w0 / Z[k][0] + w1 / Z[k][1] + w2 / Z[k][2])
        sub = zb[by0:by1, bx0:bx1]
        win = inside & (zz < sub - 1e-4)
        sub[win] = zz[win]
        img[by0:by1, bx0:bx1][win] = shade[k]
        mask[by0:by1, bx0:bx1] |= win

    # downsample (antialias)
    m = mask.reshape(H, SS, W, SS).mean((1, 3))[..., None]
    col = img.reshape(H, SS, W, SS, 3).mean((1, 3)) * 255
    # soft contact shadow under the model
    bx = W / 2; by = (h * 0.47 - f * ((-eye + 0) @ up * 0 + (np.array([0, 0, 0]) - eye) @ up) / ((np.array([0, 0, 0]) - eye) @ fwd)) / SS
    rx = radius * 1.05 * f / dist / SS; ry = rx * math.sin(elev) * 1.1
    shadow = np.clip(1 - np.sqrt(((xx - bx) / rx) ** 2 + ((yy - by) / ry) ** 2), 0, 1) ** 0.8 * 0.75
    frame = bg * (1 - shadow[..., None])
    frame = frame * (1 - m) + col  # col is already weighted by coverage
    ff.stdin.write(np.clip(frame, 0, 255).astype(np.uint8).tobytes())
    if i % 30 == 0 or i == 60:
        print(f'frame {i}/{frames}', flush=True)
        if i in (0, 60): Image.fromarray(np.clip(frame, 0, 255).astype(np.uint8)).save(out.replace('.mp4', f'-{i}.png'))

ff.stdin.close(); ff.wait()
print('done', out)
