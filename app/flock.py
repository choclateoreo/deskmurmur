"""The moving icon: a small flock of dots, because the app is called DeskMurmur and a flock that moves as one is a murmuration.

idle       a small, dim cluster that turns slowly
listening  opens up and spins; your voice pushes a wave through it from the middle outwards
thinking   lines up as a comet that runs round a tilting ring
speaking   two rings that beat and wobble with the words

It uses only what comes with Python. Every frame is drawn here with smooth edges and handed to Tk as one picture, because
Tk's own circles have jagged edges. A frame takes about a millisecond.
"""
import collections, math, time, tkinter as tk

DOTS = 26
GOLDEN = math.pi * (3 - 5 ** 0.5)
SPREAD = [((i + 0.5) / DOTS) ** 0.5 for i in range(DOTS)]  # how far out each dot is, 0 to 1
STATES = "idle", "listening", "thinking", "speaking"
# (a dot's edge, a dot's middle) for each state
COLORS = {"idle": ("#77736a", "#b0aea5"), "listening": ("#cf3f7c", "#ffbdd6"),
          "thinking": ("#c98a1b", "#ffe08a"), "speaking": ("#2f9e86", "#b4f5df")}


def rgb(color):
    return [int(color[i:i + 2], 16) for i in (1, 3, 5)]


class Flock(tk.Canvas):
    def __init__(self, parent, size=64, back="#1f1e1d", **options):
        super().__init__(parent, width=size, height=size, bg=back, highlightthickness=0, bd=0, **options)
        self.size, self.back = size, rgb(back)
        self.picture = tk.PhotoImage(master=self, width=size, height=size)
        self.create_image(0, 0, image=self.picture, anchor="nw")
        self.state, self.target, self.level = "idle", 0.0, 0.0
        self.share = {x: float(x == "idle") for x in STATES}  # how much of each state shows, so they flow into each other
        self.turn, self.run, self.clock = 0.0, 0.0, 0.0
        self.echoes = collections.deque([0.0] * 12, maxlen=12)  # the last levels, so the outer dots follow the inner ones
        self.stamps, self.last, self.job = {}, time.perf_counter(), None
        middle = (size - 1) / 2
        self.glow = [max(0.0, 1 - math.hypot(x - middle, y - middle) / (size / 2)) ** 2 for y in range(size) for x in range(size)]
        self.glows = {}
        self.draw()

    def show(self, state, level=0.0):
        """state is one of STATES; level is how loud the voice is, 0 to 1."""
        self.state, self.target = state, min(max(level, 0.0), 1.0)

    def start(self):
        if not self.job:
            self.last = time.perf_counter()
            self.tick()

    def stop(self):
        """Use no processor time while the box is hidden."""
        if self.job:
            self.after_cancel(self.job)
            self.job = None

    def tick(self):
        now = time.perf_counter()
        self.step(min(now - self.last, 0.1))
        self.last = now
        self.draw()
        self.job = self.after(60 if self.share["idle"] > 0.98 else 25, self.tick)

    def step(self, seconds):
        for name in STATES:
            self.share[name] += ((name == self.state) - self.share[name]) * (1 - math.exp(-seconds * 7))
        target = self.target
        if self.state == "speaking" and not target:  # Windows' voices don't say how loud they are, so beat like syllables
            t = self.clock
            target = 0.35 + 0.65 * abs(math.sin(t * 8.5) * math.sin(t * 2.9 + 1)) if math.sin(t * 1.3) > -0.85 else 0.1
        elif self.state in ("idle", "thinking"):
            target = 0.0
        self.level += (target - self.level) * (1 - math.exp(-seconds * (22 if target > self.level else 7)))  # quick up, slow down
        self.clock += seconds
        share = self.share
        self.turn += seconds * (0.35 * share["idle"] + (0.9 + 4.2 * self.level) * share["listening"]
                                + 2.5 * share["thinking"] + 0.8 * share["speaking"])
        self.run += seconds * 4.6
        for _ in range(max(1, round(seconds / 0.025))):
            self.echoes.appendleft(self.level)

    def places(self):
        """(x, y, radius, brightness) of each dot, in shares of half the icon."""
        share, t, echoes = self.share, self.clock, self.echoes
        spots = []
        for i, out in enumerate(SPREAD):
            angle = i * GOLDEN + self.turn
            x = y = size = light = 0.0
            if (part := share["idle"]) > 0.004:
                far = out * (0.47 + 0.035 * math.sin(t * 1.5))
                x, y = x + part * far * math.cos(angle), y + part * far * math.sin(angle)
                size, light = size + part * 0.062, light + part * (0.62 + 0.2 * math.sin(t * 1.5 + out * 4))
            if (part := share["listening"]) > 0.004:
                loud = echoes[int(out * 11)]
                far = out * (0.58 + 0.25 * loud) + 0.025 * math.sin(t * 2.3 + i * 2)  # each dot also drifts a little by itself
                x, y = x + part * far * math.cos(angle), y + part * far * math.sin(angle)
                size, light = size + part * (0.06 + 0.055 * loud), light + part * (0.6 + 0.4 * loud)
            if (part := share["thinking"]) > 0.004:
                place = i / DOTS
                along = self.run - place * 4.9  # the tail covers most of the ring
                flat, lean = 0.55 + 0.35 * math.sin(t * 1.1), t * 0.7
                a, b = 0.74 * math.cos(along), 0.74 * math.sin(along) * flat
                x += part * (a * math.cos(lean) - b * math.sin(lean))
                y += part * (a * math.sin(lean) + b * math.cos(lean))
                size, light = size + part * (0.125 - 0.095 * place), light + part * (1 - 0.72 * place)
            if (part := share["speaking"]) > 0.004:
                around = math.tau * i / 16 if i < 16 else math.tau * (i - 16) / 10  # 16 outside, 10 inside
                loud = echoes[0 if i >= 16 else 3]
                wave = math.sin(around * 3 + t * 3.2)
                far = 0.56 + 0.2 * loud + 0.11 * loud * wave if i < 16 else 0.24 + 0.13 * loud
                angle = around + (self.turn if i < 16 else -self.turn * 1.3)
                x, y = x + part * far * math.cos(angle), y + part * far * math.sin(angle)
                size, light = size + part * (0.06 + 0.045 * loud + 0.02 * loud * wave), light + part * (0.72 + 0.28 * loud)
            spots.append((x, y, size, min(light, 1.0)))
        return spots

    def stamp(self, radius, dx, dy):
        """A soft-edged dot as rows of (offset from its corner, brightness). Sizes and places go in quarter pixels."""
        key = radius, dx, dy
        if key not in self.stamps:
            r, reach = radius / 4, int(radius / 4 + 2)
            rows = []
            for y in range(-reach, reach + 1):
                for x in range(-reach, reach + 1):
                    cover = min(max(r + 0.5 - math.hypot(x - dx / 4, y - dy / 4), 0), 1)
                    if cover > 0.01:
                        rows.append((y * self.size + x, cover))
            self.stamps[key] = rows, reach
        return self.stamps[key]

    def frame(self):
        """One picture, as PPM."""
        size, half = self.size, self.size / 2
        strength = round(8 * (0.35 + 0.65 * self.level) * (1 - self.share["idle"]))
        if strength not in self.glows:
            self.glows[strength] = bytes(int(x * strength * 7) for x in self.glow)
        light = bytearray(self.glows[strength])
        for x, y, radius, bright in self.places():
            x, y = half - 0.5 + x * half, half - 0.5 + y * half
            column, row = math.floor(x), math.floor(y)
            rows, reach = self.stamp(max(3, round(radius * half * 4)), int((x - column) * 4), int((y - row) * 4))
            if not (reach <= column < size - reach and reach <= row < size - reach):
                continue  # never draw past the edge
            corner, bright = row * size + column, 255 * bright
            for offset, cover in rows:
                value = int(cover * bright)
                if value > light[corner + offset]:
                    light[corner + offset] = value
        edge, middle = ([sum(self.share[s] * rgb(COLORS[s][k])[c] for s in STATES) for c in range(3)] for k in (0, 1))
        picture = bytearray(3 * size * size)
        for c in range(3):  # brightness to color: the box's own color, then the edge color, then the middle color
            low, mid, high = self.back[c], edge[c], middle[c]
            table = bytes(min(255, int(low + (mid - low) * v / 150 if v < 150 else mid + (high - mid) * (v - 150) / 105)) for v in range(256))
            picture[c::3] = light.translate(table)
        return b"P6 %d %d 255\n" % (size, size) + bytes(picture)

    def draw(self):
        self.picture.configure(data=self.frame(), format="ppm")
