# Draws the Windows app icon: python make_icon.py <folder>
# The same design as the macOS scripts/make_icon.swift: a hole-punched sheet of faintly grained paper,
# a screenplay page scribbled in gray in the screenplay's own layout, and a binder clip at the top right.
# Few and large shapes, so it still reads at 16 pixels. The rounded corners are drawn in: macOS masks its icons itself,
# on Windows the file has to bring its own shape.
# Needs Pillow; only for regenerating Assets/, not for building.
import math
import os
import sys
from PIL import Image, ImageDraw, ImageFilter

# Drawn at twice the size and scaled down, as Pillow does not smooth the edges of its shapes.
SIZE = 2048
SCALE = SIZE / 824

HOLE_X = 232
HOLE_RADIUS = 46
HOLE_ROWS = [716, 512, 308]
# The edges of the sheets underneath, as seen in each hole.
HOLE_EDGES = 5
HOLE_EDGE_STEP = 3.5
# The finished script under the top sheet, seen at the bottom.
STACK_SHEETS = 7
STACK_SHEET_HEIGHT = 5
INK_WIDTH = 20
INK = 0.62
# Scene heading, a character's name and two lines of dialogue, as wavy handwriting:
# where each line runs, how tall its waves are, and where they start.
SCRIBBLES = [(330, 830, 622, 24, 0.4), (520, 680, 500, 18, 2.1), (430, 790, 418, 18, 4.0), (430, 720, 336, 18, 1.3)]
CLIP_LEFT, CLIP_RIGHT, CLIP_TOP, CLIP_BOTTOM = 580, 830, 924, 786


def x(v):
    return (v - 100) * SCALE


def y(v):
    """The Swift design has its origin at the bottom left."""
    return SIZE - (v - 100) * SCALE


def scribble(left, right, row, height, phase):
    """The handwriting: loose humps whose height swells and fades along the line, settling onto it at both ends."""
    points = []
    v = left
    while v <= right:
        t = v - left
        ease = min(1, t / 30, (right - v) / 30)
        swell = 0.55 + 0.45 * math.sin(2 * math.pi * t / 160 + phase)
        wave = math.sin(2 * math.pi * t / 64 + phase + 0.6 * math.sin(2 * math.pi * t / 110))
        points.append((x(v), y(row + height * ease * swell * wave)))
        v += 2
    return points


def grain():
    """Noise in the gray of paper fibers, the same every time."""
    size = 512
    state = 0x5C219A7E
    alpha = bytearray(size * size)
    mask = (1 << 64) - 1
    for i in range(size * size):
        state = (state * 6364136223846793005 + 1442695040888963407) & mask
        alpha[i] = int((state >> 56) * 0.08)
    layer = Image.new("RGBA", (size, size), (89, 89, 89, 0))
    layer.putalpha(Image.frombytes("L", (size, size), bytes(alpha)))
    return layer


RADIUS = int(190 * SIZE / 1024)


def icon_shape(lift=0):
    """The icon's outline, raised by the given number of design units, as a mask."""
    shape = Image.new("L", (SIZE, SIZE), 0)
    up = lift * SCALE
    ImageDraw.Draw(shape).rounded_rectangle((0, -up, SIZE - 1, SIZE - 1 - up), radius=RADIUS, fill=255)
    return shape


def draw_stack(sheet):
    """A thick, finished script under the top sheet: the sheets under it, edge on, along the icon's own
    rounding. Returns the top sheet's outline, raised above them."""
    for index in range(STACK_SHEETS):
        # Lighter toward the top of the stack, every other edge a shade darker.
        white = 0.80 + 0.12 * index / STACK_SHEETS + (0 if index % 2 == 0 else 0.035)
        sheet.paste(gray(white), (0, 0), icon_shape(index * STACK_SHEET_HEIGHT))
    top = icon_shape(STACK_SHEETS * STACK_SHEET_HEIGHT)
    # The top sheet's soft shadow on the stack.
    shadow = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    shadow.paste((0, 0, 0, 41), (0, int(2 * SCALE)), top)
    sheet.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(6 * SCALE)))
    return top


def gray(white):
    v = int(round(255 * white))
    return (v, v, v, 255)


def draw_icon():
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    mask = Image.new("L", (SIZE, SIZE), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, SIZE - 1, SIZE - 1), radius=RADIUS, fill=255)
    sheet = Image.new("RGBA", (SIZE, SIZE), (255, 255, 255, 255))
    d = ImageDraw.Draw(sheet)

    # Faint paper on the top sheet: a little lighter at the top, and a fine grain.
    top = draw_stack(sheet)
    paper = Image.new("RGBA", (SIZE, SIZE), (255, 255, 255, 255))
    dp = ImageDraw.Draw(paper)
    for v in range(SIZE):
        shade = int(round(255 * (1 - 0.045 * v / (SIZE - 1))))
        dp.line((0, v, SIZE, v), fill=(shade, shade, shade, 255))
    paper.alpha_composite(grain().resize((SIZE, SIZE), Image.BILINEAR))
    sheet.paste(paper, (0, 0), top)

    width = int(INK_WIDTH * SCALE)
    for line in SCRIBBLES:
        points = scribble(*line)
        d.line(points, fill=gray(INK), width=width, joint="curve")
        for px, py in (points[0], points[-1]):
            d.ellipse((px - width / 2, py - width / 2, px + width / 2, py + width / 2), fill=gray(INK))

    # The punched holes are dark rather than see-through. Looking in from a little above, the far wall
    # of each shows the edges of the sheets underneath, darker the deeper they are.
    r = HOLE_RADIUS * SCALE
    cx = x(HOLE_X)
    for row in HOLE_ROWS:
        d.ellipse((cx - r, y(row - 6) - r, cx + r, y(row - 6) + r), fill=gray(0.84))
        inside = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
        di = ImageDraw.Draw(inside)
        for edge in range(HOLE_EDGES + 1):
            depth = edge * HOLE_EDGE_STEP
            fade = edge / HOLE_EDGES
            white = 0.13 if edge == HOLE_EDGES else 0.62 - 0.40 * fade - (0 if edge % 2 == 0 else 0.05)
            di.ellipse((cx - r, y(row - depth) - r, cx + r, y(row - depth) + r), fill=gray(white))
        hole = Image.new("L", (SIZE, SIZE), 0)
        ImageDraw.Draw(hole).ellipse((cx - r, y(row) - r, cx + r, y(row) + r), fill=255)
        sheet.paste(inside, (0, 0), Image.composite(inside.split()[3], hole, hole))

    clip_layer = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    draw_clip(clip_layer)
    shadow = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    shadow.paste((0, 0, 0, 70), (0, int(6 * SCALE)), clip_layer.split()[3])
    sheet.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(14 * SCALE)))
    sheet.alpha_composite(clip_layer)

    img.paste(sheet, (0, 0), mask)
    return img.resize((1024, 1024), Image.LANCZOS)


def draw_clip(layer):
    d = ImageDraw.Draw(layer)
    left, right, top, bottom = CLIP_LEFT, CLIP_RIGHT, CLIP_TOP, CLIP_BOTTOM
    mid = (left + right) / 2
    wire = gray(0.5)
    width = int(20 * SCALE)
    # The wire handle, a long loop lying on the paper: one stroke down, round the bend and up again.
    r = 36
    loop = [(mid + r * math.cos(math.radians(a)), bottom - 56 + r * math.sin(math.radians(a))) for a in range(180, 361, 6)]
    points = [(left + 50, bottom + 10)] + loop + [(right - 50, bottom + 10)]
    points = [(x(px), y(py)) for px, py in points]
    d.line(points, fill=wire, width=width, joint="curve")
    for px, py in (points[0], points[-1]):
        d.ellipse((px - width / 2, py - width / 2, px + width / 2, py + width / 2), fill=wire)
    # The black spring-steel body, narrower toward the paper.
    d.rounded_rectangle((x(left), y(bottom + 40), x(right), y(bottom)), radius=16 * SCALE, fill=gray(0.06))
    d.polygon([(x(left + 10), y(top)), (x(right - 10), y(top)), (x(right), y(bottom + 30)), (x(left), y(bottom + 30))], fill=gray(0.06))
    # The sheen, and the rolled lower lip holding the handle.
    d.rectangle((x(left + 40), y(top - 10), x(left + 72), y(bottom + 44)), fill=(48, 48, 48, 255))
    d.rounded_rectangle((x(left + 4), y(bottom + 22), x(right - 4), y(bottom)), radius=11 * SCALE, fill=gray(0.28))


def main():
    out = sys.argv[1]
    os.makedirs(out, exist_ok=True)
    big = draw_icon()
    big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "Scripter.png"))
    big.save(os.path.join(out, "Scripter.ico"), sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)])


main()
