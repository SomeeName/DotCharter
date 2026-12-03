"""Make the diatonic harmonizer's face from the pitch correction face (#1082).

The pedal has no art of its own. It reuses pitch-correction-face.webp as it is and
only repaints the printed text, so every label names the control the app puts there:

    SCALE selector   -> scale, six positions (one tick added at the bottom)
    SPEED knob       -> INTERVAL (stepped)
    AMOUNT knob      -> VOICE 2 (stepped, OFF straight up)
    HUMANIZE knob    -> LEVEL
    MIX knob         -> LEVEL 2
    KEY window       -> KEY (unchanged)
    FORMANT toggle   -> MIX knob (the AMOUNT knob's own tick ring copied over it)
    title            -> DIATONIC HARMONY

Old text is painted out with the plate's own colour (inpainted from around it, with the
plate's grain added back) and new text is drawn in the colour, cap height and width of
the label it replaces (Bahnschrift, squeezed to the original's width ratio).

    python tools/rig-art/make-diatonic-harmonizer-face.py [--out <png>]

Writes Assets/Rig/Faces/diatonic-harmonizer-face.webp (lossless; run compress-faces.py
after) unless --out is given. The matching faceplates.json entry is written by hand.
"""
import argparse
import os

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
FACES = os.path.join(REPO, 'DotCharter.Tone.UI', 'Assets', 'Rig', 'Faces')
SOURCE = os.path.join(FACES, 'pitch-correction-face.webp')
TARGET = os.path.join(FACES, 'diatonic-harmonizer-face.webp')
FONT = 'C:/Windows/Fonts/bahnschrift.ttf'


def lilac(rgb):
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    return (r > 100) & (b > 110) & (g < r - 20)


class Face:
    def __init__(self, path):
        self.im = Image.open(path).convert('RGBA')
        self.rgb = np.array(self.im)[..., :3].copy()
        self.alpha = np.array(self.im)[..., 3]
        self.orig = self.rgb.copy()
        self.rng = np.random.default_rng(1082)

    def erase(self, box, grow=3):
        """Paint the printed text inside box out with the plate around it."""
        x0, y0, x1, y1 = box
        mask = np.zeros(self.rgb.shape[:2], np.uint8)
        mask[y0:y1, x0:x1] = lilac(self.rgb[y0:y1, x0:x1].astype(int)).astype(np.uint8) * 255
        mask = cv2.dilate(mask, np.ones((2 * grow + 1, 2 * grow + 1), np.uint8))
        bgr = cv2.cvtColor(self.rgb, cv2.COLOR_RGB2BGR)
        filled = cv2.cvtColor(cv2.inpaint(bgr, mask, 7, cv2.INPAINT_TELEA), cv2.COLOR_BGR2RGB)
        # Inpainting smooths; put the plate's grain (std ~2.5) back.
        grain = self.rng.normal(0, 2.5, filled.shape)
        sel = mask > 0
        filled = filled.astype(float)
        filled[sel] += grain[sel]
        self.rgb[sel] = np.clip(filled[sel], 0, 255).astype(np.uint8)

    def erase_disc(self, cx, cy, r):
        """Paint out everything (a nut, its shadow) inside a disc."""
        mask = np.zeros(self.rgb.shape[:2], np.uint8)
        cv2.circle(mask, (round(cx), round(cy)), r, 255, -1)
        bgr = cv2.cvtColor(self.rgb, cv2.COLOR_RGB2BGR)
        filled = cv2.cvtColor(cv2.inpaint(bgr, mask, 9, cv2.INPAINT_TELEA), cv2.COLOR_BGR2RGB).astype(float)
        sel = mask > 0
        filled[sel] += self.rng.normal(0, 2.5, filled.shape)[sel]
        self.rgb[sel] = np.clip(filled[sel], 0, 255).astype(np.uint8)

    def colour(self, box):
        x0, y0, x1, y1 = box
        px = self.orig[y0:y1, x0:x1].reshape(-1, 3).astype(int)
        px = px[lilac(px)]
        bright = px[px.sum(1) >= np.percentile(px.sum(1), 60)]
        return tuple(int(v) for v in np.median(bright, 0))

    def width_of(self, box):
        x0, y0, x1, y1 = box
        xs = np.nonzero(lilac(self.orig[y0:y1, x0:x1].astype(int)).any(0))[0]
        return xs.max() - xs.min() + 1

    def text(self, word, cap, weight, squeeze, colour, anchor, at):
        """Draw word with cap height cap; anchor 'c' centres on at, 'l'/'r' aligns that edge,
        at[1] is the cap top."""
        size = 200
        font = ImageFont.truetype(FONT, size)
        font.set_variation_by_axes([weight, 100])
        h = font.getbbox('H')
        scale = cap / (h[3] - h[1])
        font = ImageFont.truetype(FONT, max(1, round(size * scale * 4)))
        font.set_variation_by_axes([weight, 100])
        hb = font.getbbox('H')
        bb = font.getbbox(word)
        layer = Image.new('L', (bb[2] - bb[0] + 8, hb[3] - hb[1] + 8 + max(0, bb[3] - hb[3])), 0)
        ImageDraw.Draw(layer).text((4 - bb[0], 4 - hb[1]), word, font=font, fill=255)
        w = max(1, round(layer.width / 4 * squeeze))
        layer = layer.resize((w, max(1, round(layer.height / 4))), Image.LANCZOS)
        cap_top = 1  # the 4 px margin, scaled down
        x = {'c': at[0] - w / 2, 'l': at[0] - 1, 'r': at[0] - w + 1}[anchor]
        x, y = round(x), round(at[1] - cap_top)
        a = np.array(layer).astype(float)[..., None] / 255
        h0, w0 = a.shape[:2]
        region = self.rgb[y:y + h0, x:x + w0].astype(float)
        a = a[:region.shape[0], :region.shape[1]]
        self.rgb[y:y + h0, x:x + w0] = np.clip(region * (1 - a) + np.array(colour) * a, 0, 255).astype(np.uint8)

    def squeeze_for(self, word, box, cap, weight):
        font = ImageFont.truetype(FONT, 400)
        font.set_variation_by_axes([weight, 100])
        h = font.getbbox('H')
        bb = font.getbbox(word)
        return self.width_of(box) / ((bb[2] - bb[0]) * cap / (h[3] - h[1]))

    def copy_art(self, src_box, dx, dy):
        """Copy the printed art (ticks, marks, nut) of src_box, shifted by (dx, dy)."""
        x0, y0, x1, y1 = src_box
        patch = self.orig[y0:y1, x0:x1].astype(float)
        diff = np.abs(patch - np.median(patch.reshape(-1, 3), 0)).sum(2)
        m = cv2.GaussianBlur(np.clip((diff - 12) / 20, 0, 1).astype(np.float32), (5, 5), 0)[..., None]
        dst = self.rgb[y0 + dy:y1 + dy, x0 + dx:x1 + dx].astype(float)
        self.rgb[y0 + dy:y1 + dy, x0 + dx:x1 + dx] = np.clip(dst * (1 - m) + patch * m, 0, 255).astype(np.uint8)

    def save(self, path):
        out = Image.fromarray(np.dstack([self.rgb, self.alpha]), 'RGBA')
        if path.lower().endswith('.webp'):
            out.save(path, 'WEBP', lossless=True)
        else:
            out.save(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=TARGET)
    args = ap.parse_args()
    f = Face(SOURCE)

    # Label boxes on the 920 x 1412 source (measured from the lilac print).
    heads = {'SCALE': (150, 115, 260, 152), 'SPEED': (405, 115, 515, 152), 'AMOUNT': (645, 115, 795, 152),
             'HUMANIZE': (245, 415, 407, 451), 'MIX': (587, 415, 652, 451), 'FORMANT': (554, 709, 701, 745)}
    small = {'CHROMATIC': (68, 195, 168, 226), 'MAJOR': (168, 160, 242, 190), 'MINOR': (257, 195, 322, 226),
             'PENTATONIC': (77, 316, 187, 347), 'BLUES': (253, 317, 314, 348),
             '0s': (388, 334, 410, 366), '500ms': (510, 334, 593, 366), '0a': (646, 334, 668, 366),
             '10a': (766, 334, 797, 366), 'OFF': (542, 822, 586, 855), 'PRESERVE': (667, 822, 767, 855)}
    title_box = (185, 990, 732, 1058)

    head_col = f.colour(heads['SPEED'])
    small_col = f.colour(small['CHROMATIC'])
    mark_col = f.colour(small['0s'])
    title_col = f.colour(title_box)
    head_sq = f.squeeze_for('HUMANIZE', heads['HUMANIZE'], 22, 600)
    small_sq = f.squeeze_for('CHROMATIC', small['CHROMATIC'], 17, 500)
    mark_sq = f.squeeze_for('500 ms', small['500ms'], 19, 500)
    title_sq = f.squeeze_for('PITCH CORRECTION', title_box, 56, 600)

    for name in ('SPEED', 'AMOUNT', 'HUMANIZE', 'MIX', 'FORMANT'):
        f.erase(heads[name])
    for name in ('CHROMATIC', 'MAJOR', 'MINOR', 'PENTATONIC', 'BLUES', '0s', '500ms', '0a', '10a', 'OFF', 'PRESERVE'):
        f.erase(small[name])
    f.erase(title_box)

    # FORMANT toggle -> a knob: paint the toggle nut out, copy AMOUNT's ring + nut + 0/10 over it.
    tx, ty = 620.5, 803.6
    f.erase_disc(tx, ty, 42)
    ax, ay = 716, 259
    dx, dy = round(tx - ax), round(ty - ay)
    f.copy_art((ax - 105, ay - 100, ax + 105, ay + 108), dx, dy)

    # Scale selector: a sixth tick straight down (the top tick, mirrored through the nut).
    sx, sy = 204, 259
    top = f.orig[sy - 69:sy - 44, sx - 8:sx + 9][::-1].astype(float)
    m = cv2.GaussianBlur(lilac(top.astype(int)).astype(np.float32), (3, 3), 0)[..., None]
    dst = f.rgb[sy + 44:sy + 69, sx - 8:sx + 9].astype(float)
    f.rgb[sy + 44:sy + 69, sx - 8:sx + 9] = np.clip(dst * (1 - m) + top * m, 0, 255).astype(np.uint8)

    def head(word, cx, y):
        f.text(word, 22, 600, head_sq, head_col, 'c', (cx, y))

    head('INTERVAL', 459, 123)
    head('VOICE 2', 716, 123)
    head('LEVEL', 326, 423)
    head('LEVEL 2', 620, 423)
    head('MIX', tx, 688)

    def mark(word, anchor, x, y):
        f.text(word, 17, 500, small_sq, small_col, anchor, (x, y))

    # Selector order = the scale values: Major, Natural Minor, Harmonic Minor, Pentatonic,
    # Blues, Chromatic at -142, -66, 0, 66, 142, 180 degrees.
    mark('MAJOR', 'r', 168, 323)
    mark('MINOR', 'r', 162, 202)
    mark('HARM MIN', 'c', 205, 167)
    mark('PENTA', 'l', 264, 202)
    mark('BLUES', 'l', 262, 324)
    mark('CHROM', 'c', 204, 337)

    def scale_mark(word, cx):
        f.text(word, 19, 500, mark_sq, mark_col, 'c', (cx, 341))

    scale_mark('OCT DN', 400)
    scale_mark('OCT UP', 518)
    scale_mark('OCT DN', 657)
    scale_mark('OCT UP', 775)

    f.text('DIATONIC HARMONY', 56, 600, title_sq, title_col, 'c', (458.5, 996))
    f.save(args.out)


if __name__ == '__main__':
    main()
