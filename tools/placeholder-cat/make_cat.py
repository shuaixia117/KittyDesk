#!/usr/bin/env python3
"""原创占位猫：用代码画出全部帧，并生成 pet.json。
用法: pip install resvg-py pillow && python make_cat.py ../../assets/pets/placeholder
这是原型素材，不代表任何一只真实的猫。"""
import io, json, math, os, shutil, sys
import resvg_py
from PIL import Image

W, H, GROUND = 480, 360, 338
FUR, FUR2, STRIPE = "#F0C08A", "#DE9F62", "#C98448"
CREAM, LINE, PINK, EYE = "#FFF6E8", "#6B4A33", "#EE9E93", "#7FA36B"

def lerp(a, b, t): return a + (b - a) * t
def ease(t): return t * t * (3 - 2 * t)

BASE = dict(hx=0, hy=0, hr=0, eye=1.0, px=0, py=0, smile=0, earl=0, earr=0, tail=0, breath=0,
            pawx=0, pawy=0, roll=0, hug=0, kick=0, low=0, yawn=0, curl=0, wob=0)

def el(cx, cy, rx, ry, fill, extra=""): return f'<ellipse cx="{cx:.1f}" cy="{cy:.1f}" rx="{rx:.1f}" ry="{ry:.1f}" fill="{fill}" {extra}/>'
def path(d, fill="none", stroke=None, w=4, extra=""):
    s = f'stroke="{stroke}" stroke-width="{w}" stroke-linecap="round" stroke-linejoin="round"' if stroke else ""
    return f'<path d="{d}" fill="{fill}" {s} {extra}/>'

OUT = f'stroke="{LINE}" stroke-width="4"'

def head(cx, cy, p):
    o = [f'<g transform="translate({cx:.1f} {cy:.1f}) rotate({p["hr"]:.1f})">']
    for side, a in ((-1, p["earl"]), (1, p["earr"])):
        o.append(f'<g transform="translate({side*42} -38) scale({side} 1) rotate({a:.1f})">'
                 + path("M-26 8 Q-6 -34 18 -46 Q32 -16 26 22 Z", "url(#fur)", LINE)
                 + path("M-8 2 Q4 -20 15 -30 Q22 -10 18 10 Z", PINK, extra='opacity=".75"') + '</g>')
    # 头：略扁的圆，脸颊鼓一点
    o.append(path("M0 -58 C46 -58 76 -30 76 6 C76 42 44 58 0 58 C-44 58 -76 42 -76 6 C-76 -30 -46 -58 0 -58 Z", "url(#fur)", LINE))
    for d in ("M0 -54 L0 -32", "M-19 -51 L-15 -34", "M19 -51 L15 -34"): o.append(path(d, stroke=STRIPE, w=8))
    for s in (-1, 1):
        o.append(path(f"M{s*72} 4 L{s*56} 5", stroke=STRIPE, w=7)); o.append(path(f"M{s*68} 22 L{s*54} 19", stroke=STRIPE, w=7))
    o.append(path("M0 2 C12 2 16 12 30 18 C46 26 40 53 0 54 C-40 53 -46 26 -30 18 C-16 12 -12 2 0 2 Z", CREAM))
    for s in (-1, 1): o.append(el(s*46, 27, 11, 7, PINK, 'opacity=".35"'))
    e = p["eye"]
    for s in (-1, 1):
        ex, ey = s*32, 0
        if e < 0.16:
            bend = 9 if p["smile"] >= 0 else -8
            o.append(path(f"M{ex-14} {ey+3} Q{ex} {ey+3+(-bend if p['smile']>0.5 else bend)} {ex+14} {ey+3}", stroke=LINE, w=4.5))
        else:
            ry = 16*e
            o.append(f'<clipPath id="e{s+1}"><ellipse cx="{ex}" cy="{ey}" rx="15" ry="{ry:.1f}"/></clipPath>')
            o.append(el(ex, ey, 15, ry, EYE))
            o.append(f'<g clip-path="url(#e{s+1})">' + el(ex+p["px"], ey+p["py"], 9.5, 13.5, "#2B211C") + el(ex+p["px"]-3.5, ey+p["py"]-6, 4, 4.5, "#FFF") + '</g>')
            o.append(f'<ellipse cx="{ex}" cy="{ey}" rx="15" ry="{ry:.1f}" fill="none" stroke="{LINE}" stroke-width="3.5"/>')
    o.append(path("M-7 17 Q0 13 7 17 Q5 25 0 26 Q-5 25 -7 17 Z", PINK, LINE, 2.5))
    if p["yawn"] > .1: o.append(el(0, 37, 11, 13*p["yawn"], "#B7564F", f'stroke="{LINE}" stroke-width="3"'))
    else: o.append(path("M0 26 Q-1 35 -12 34 M0 26 Q1 35 12 34", stroke=LINE, w=3.2))
    for s in (-1, 1):
        for y0, y1 in ((25, 18), (31, 32), (37, 45)): o.append(path(f"M{s*44} {y0} Q{s*66} {y1-2} {s*90} {y1}", stroke="#FFF9F0", w=2.4)); 
    o.append('</g>')
    return "".join(o)

def paw(x, y, rot=0, s=1.0, pad=False):
    o = f'<g transform="translate({x:.1f} {y:.1f}) rotate({rot:.1f}) scale({s})">' + path("M-22 14 C-27 -6 -14 -16 0 -16 C14 -16 27 -6 22 14 C16 20 -16 20 -22 14 Z", CREAM, LINE)
    if pad: o += el(0, 3, 8.5, 7, PINK) + "".join(el(dx, -7 - (2 if dx == 0 else 0), 3.6, 3.8, PINK) for dx in (-9, 0, 9))
    else: o += path("M-7 6 L-7 14 M7 6 L7 14", stroke=LINE, w=3)
    return o + '</g>'

def limb(x0, y0, x1, y1, w=34):
    return path(f"M{x0:.1f} {y0:.1f} L{x1:.1f} {y1:.1f}", stroke=LINE, w=w+8) + path(f"M{x0:.1f} {y0:.1f} L{x1:.1f} {y1:.1f}", stroke=FUR, w=w)

def tail(x, y, a, base=0):
    # 尾根固定，只有尾尖在动
    pts = [(x, y), (x+58, y+4), (x+82, y-34), (x+70+a*.8, y-74-abs(a)*.15)]
    d = "M{:.1f} {:.1f} C{:.1f} {:.1f} {:.1f} {:.1f} {:.1f} {:.1f}".format(*[c for p in pts for c in p])
    tx, ty = pts[3]
    return (path(d, stroke=LINE, w=34) + path(d, stroke=FUR, w=26)
            + path(f"M{tx-1:.1f} {ty+16:.1f} L{tx:.1f} {ty:.1f}", stroke=CREAM, w=26))

def cat(**kw):
    p = {**BASE, **kw}; r = p["roll"]; o = []
    if p["curl"]:
        return svg(curl(p))
    by = p["breath"]*3; low = p["low"]
    cx, cy = 268, 256 + low*12
    rx, ry = 146 + low*8, 80 + by - low*12
    ry = lerp(ry, 72, r)
    cy = GROUND - ry
    o.append(tail(384, GROUND-24, p["tail"]))
    body = f'M{cx-rx:.1f} {GROUND-34:.1f} C{cx-rx:.1f} {cy-ry*.55:.1f} {cx-rx*.45:.1f} {cy-ry:.1f} {cx+10:.1f} {cy-ry:.1f} C{cx+rx*.72:.1f} {cy-ry:.1f} {cx+rx:.1f} {cy-ry*.1:.1f} {cx+rx:.1f} {GROUND-40:.1f} C{cx+rx:.1f} {GROUND-6:.1f} {cx+rx*.8:.1f} {GROUND} {cx+rx*.6:.1f} {GROUND} L{cx-rx*.7:.1f} {GROUND} C{cx-rx*.92:.1f} {GROUND} {cx-rx:.1f} {GROUND-12:.1f} {cx-rx:.1f} {GROUND-34:.1f} Z'
    o.append(f'<clipPath id="b"><path d="{body}"/></clipPath>')
    o.append(path(body, "url(#fur)", LINE))
    o.append('<g clip-path="url(#b)">')
    if r < .98:
        for i, x in enumerate((cx-20, cx+22, cx+62, cx+98)):
            y = cy - ry - 6 - r*70 + i*i*2.2
            o.append(path(f"M{x:.1f} {y:.1f} q{10+i*3} 26 {4+i*3} {50-i*3}", stroke=STRIPE, w=12))
    if r > 0:  # 肚皮从下沿翻上来
        o.append(el(cx-4, GROUND + 70 - r*142, 118, 58, CREAM))
        o.append(path(f"M{cx-26:.1f} {GROUND+72-r*142:.1f} q8 7 16 0 M{cx+18:.1f} {GROUND+78-r*142:.1f} q8 7 16 0", stroke="#E9D3BA", w=4))
    o.append('</g>')
    if r < .5:  # 后腿与前爪贴地
        k = 1 - r*2
        o.append(path(f"M{cx+58:.1f} {GROUND-4} C{cx+30:.1f} {GROUND-44*k-8:.1f} {cx+66:.1f} {GROUND-84*k:.1f} {cx+112:.1f} {GROUND-70*k:.1f}", stroke=LINE, w=4))
        o.append(paw(cx+62, GROUND-14, 0, .92))
        o.append(paw(208 + p["wob"], GROUND-15))
        px, py = 150 + p["pawx"], GROUND-15 + p["pawy"]
        if abs(p["pawx"]) + abs(p["pawy"]) > 8: o.append(limb(186, GROUND-44, px+4, py-8))
        front = paw(px, py, p["pawx"]*.25 - (18 if p["pawy"] < -20 else 0), pad=p["pawy"] < -50)
    else:
        k = (r-.5)*2; h = p["hug"]
        w = p["wob"]
        for (x0, y0, x1, y1, rot) in ((cx+92, GROUND-70, cx+112+p["kick"]*12, GROUND-128-p["kick"]*16, 20), (cx+44, GROUND-84, cx+56-p["kick"]*8, GROUND-140+p["kick"]*14, 6)):
            x1, y1 = lerp(x0, x1, k), lerp(y0+30, y1, k)
            o.append(limb(x0, y0, x1, y1, 36)); o.append(paw(x1, y1-6, rot+w, .95, True))
        front = ""
        for (x0, x1, hx, rot) in ((cx-36, cx-20, cx-34, 14), (cx-70, cx-74, cx-52, -14)):
            y1 = lerp(GROUND-146, GROUND-112, h); x1 = lerp(x1, hx, h); y1 = lerp(GROUND-60, y1, k)
            front += limb(x0, GROUND-74, x1, y1) + paw(x1, y1-4, rot*(1-h) + w, .92, h < .5)
    hx = lerp(150, 122, r) + p["hx"]; hy = lerp(190 + low*50 - by*.8, GROUND-66, r) + p["hy"]
    q = dict(p); q["hr"] = p["hr"] + lerp(0, -38, r) + p["wob"]*.6*r
    if r < .5: o += [head(hx, hy, q), front] if p["pawy"] < -20 or p["pawx"] < -8 else [front, head(hx, hy, q)]
    else: o += [head(hx, hy, q), front]
    return svg("".join(o))

def curl(p):
    b = p["breath"]*2.5; cx, cy = 246, GROUND-72-b/2
    o = [el(cx, cy, 142, 72+b, "url(#fur)", OUT)]
    for i, x in enumerate((cx-6, cx+36, cx+76)): o.append(path(f"M{x} {cy-66-b+i*i*4:.1f} q12 20 6 40", stroke=STRIPE, w=12))
    o.append(path(f"M{cx+40} {GROUND-10} C{cx+20} {GROUND-70} {cx+70} {GROUND-98} {cx+112} {GROUND-72}", stroke=LINE))
    o.append(head(156, GROUND-68-b*.4, {**p, "hr": -9, "eye": 0}))
    d = f"M{cx+118} {GROUND-34} C{cx+96} {GROUND+2} {cx} {GROUND-8} {196+p['tail']*.3:.1f} {GROUND-17}"
    o.append(path(d, stroke=LINE, w=34) + path(d, stroke=FUR, w=26) + path(f"M{212+p['tail']*.3:.1f} {GROUND-16} L{196+p['tail']*.3:.1f} {GROUND-17}", stroke=CREAM, w=26))
    return "".join(o)

def svg(inner):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}"><defs>'
            f'<linearGradient id="fur" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{FUR}"/><stop offset="1" stop-color="{FUR2}"/></linearGradient></defs>{inner}</svg>')

def seq(n, f): return [f(i/(n-1) if n > 1 else 0) for i in range(n)]
def bump(t): return math.sin(math.pi*t)

HEAD = dict(x=70, y=88, w=164, h=164); REAR = dict(x=292, y=170, w=130, h=160)
PAW = dict(x=116, y=296, w=122, h=46); MOUTH = dict(x=150, y=226)
UP = dict(head=HEAD, rear=REAR, paw=PAW, mouth=MOUTH)
FLIP = dict(head=dict(x=40, y=190, w=164, h=150), belly=dict(x=160, y=180, w=225, h=150), paw=None, rear=None, mouth=None)

def actions():
    A = {}
    def add(name, frames, ms, zones=UP, **k): A[name] = (frames, ms if isinstance(ms, list) else [ms]*len(frames), zones, k)
    add("idle", [dict(breath=v) for v in (0, .35, .7, 1, .7, .35)], [900, 260, 260, 700, 260, 260], loop=True, restMs=[3000, 7000])
    add("blink", [dict(eye=v) for v in (.7, .35, 0, 0, .35, .7, 1)], [70, 70, 180, 160, 80, 90, 60], next="idle")
    add("ear", [dict(earr=v) for v in (10, 20, 6, 18, 8, 0)], 75, next="idle")
    add("tail", [dict(tail=v) for v in (-8, -20, -30, -22, -4, 14, 22, 12, 0)], 85, next="idle")
    add("lookUp", [dict(hy=-14*v, py=-4*v, earl=-4*v, earr=-4*v) for v in (.3, .7, 1, 1, 1, .6, .2)], [80, 80, 900, 160, 900, 90, 80], next="idle")
    add("petHead", [dict(hy=-12*bump(t)-2, hx=8*math.sin(t*4*math.pi), hr=9*math.sin(t*4*math.pi), eye=max(0, 1-t*5) if t < .9 else .5, smile=1, earl=12, earr=12) for t in [i/17 for i in range(18)]], 85, next="idle")
    add("stretch", [dict(low=.9*bump(t), hy=-18*bump(t), hx=-22*bump(t), pawx=-44*bump(t), eye=0 if .2 < t < .85 else 1, yawn=bump(max(0, (t-.25)/.5)) if .25 < t < .75 else 0, earl=16*bump(t), earr=16*bump(t), tail=-18*bump(t)) for t in [i/17 for i in range(18)]], 110, next="idle")
    add("paw", [dict(pawx=-26*v, pawy=-66*v, hr=-4*v, px=-3*v) for v in (.3, .7, 1, .9, 1, .9, 1, .6, .25)], [70, 70, 200, 110, 110, 110, 260, 80, 70], next="idle")
    add("sleep", [dict(curl=1, breath=v) for v in (0, .5, 1, .5)], [1400, 420, 1200, 420], dict(head=dict(x=78, y=205, w=160, h=130), rear=dict(x=290, y=195, w=110, h=140), paw=None, mouth=None), loop=True, restMs=[1500, 3500])
    roll = seq(10, lambda t: dict(roll=ease(t), eye=1-.5*bump(t)))
    add("lieDown", roll, 75, next="belly")
    add("belly", [dict(roll=1, breath=v, wob=w, eye=e) for v, w, e in ((0, 0, .8), (.5, 1, .8), (1, 2, .7), (.5, 1, .8))], [900, 300, 700, 300], FLIP, loop=True)
    add("bellyRub", [dict(roll=1, hug=min(1, t*5, (1-t)*5), kick=math.sin(t*8*math.pi), wob=9*math.sin(t*4*math.pi), eye=0, smile=1) for t in [i/19 for i in range(20)]], 80, FLIP, next="belly")
    add("rollBack", roll[::-1], 75, next="idle")
    add("watch", [dict(px=-5, py=4, hx=-6, earl=-6, earr=-6, tail=v) for v in (0, -10, 0, 10)], 220, loop=True)
    add("crouch", [dict(low=v, px=-5, py=5, hx=-10*v, tail=w, wob=0, earl=8*v, earr=8*v) for v, w in ((.4, 0), (.8, -14), (1, 14), (1, -14), (1, 14))], [80, 80, 130, 130, 130], loop=True)
    add("pounce", [dict(low=a, px=-5, py=4, hx=-b*.35, pawx=-b, pawy=-c, tail=-12) for a, b, c in ((1, 10, 30), (.6, 40, 62), (.5, 74, 40), (.5, 86, 6), (.4, 60, 20), (.2, 30, 10), (0, 6, 0))], [60, 60, 55, 110, 80, 80, 80], next="watch", contactFrame=3)
    add("carry", [dict(hy=v, breath=b) for v, b in ((-4, 0), (-5, .5), (-6, 1), (-5, .5))], [900, 260, 600, 260], loop=True, restMs=[2500, 5000])
    return A

def main(out):
    if os.path.isdir(out): shutil.rmtree(out)
    man = dict(name="原创占位猫", prototype=True, credits="由 tools/placeholder-cat/make_cat.py 绘制的原型，不是真猫还原",
               canvasWidth=W, canvasHeight=H, bodyHeight=265, facing="left", anchor=dict(x=268, y=GROUND), actions={})
    for name, (frames, ms, zones, k) in actions().items():
        os.makedirs(f"{out}/{name}"); fs = []; seen = {}
        for f, d in zip(frames, ms):
            s = cat(**f)
            if s not in seen:
                seen[s] = f"{name}/{len(seen):03}.png"
                im = Image.open(io.BytesIO(bytes(resvg_py.svg_to_bytes(svg_string=s)))).convert("RGBA")
                im.save(f"{out}/{seen[s]}", optimize=True)
            fs.append(dict(file=seen[s], ms=d))
        man["actions"][name] = dict(frames=fs, **k, zones={a: b for a, b in zones.items() if b})
    json.dump(man, open(f"{out}/pet.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)

if __name__ == "__main__": main(sys.argv[1])
