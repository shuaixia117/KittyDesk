#!/usr/bin/env python3
"""把“走动原始帧”并进已有的四方向素材包，生成能自己走动的新包。

用法：
    python convert.py --base <四方向包> --source <原始帧文件夹> --out <新文件夹> [--name 名字]

--base    最外层有 pet.json（带 views）的四方向包。只读取。
--source  含 motion-source.json 和 frames 的文件夹。只读取。
--out     必须不存在或为空。生成的包可以直接在设置里导入。

需要 Python 3.9 以上、Pillow 和 numpy。不联网。素材和生成的包都不要放进仓库。

做这几件事：
  1. 核对原始帧：数量、尺寸、相邻两段的接缝是不是同一个姿势。接不上就停下，不生成。
  2. rise、start、walk、stop、lie 写成左右两侧的 rise、start、walk、stop、settle，逐帧位移写进 forward。
  3. 站着转身按 arcs 拆成相邻方向的 turns，中间那张只放一次。
  4. 逐帧比较 walk/start 与 stop，找出相位相同的帧，写成 stop.enter：途中被点到时从那里收步。
  5. 列出做好的和还缺的动作。缺的不补、不造。
"""
import argparse, json, shutil, sys
from pathlib import Path

import numpy as np
from PIL import Image

NAMES = {"rise": "rise", "start": "start", "walk": "walk", "stop": "stop", "lie": "settle"}
SIDES = {"right": "1", "left": "-1"}
SEAM = 0.05      # 接缝处两张图的平均差，超过就不是同一个姿势（0 到 255）


def fail(text):
    sys.exit("没有生成：" + text)


def load(path):
    """预乘 alpha，透明处的颜色不影响比较。"""
    a = np.asarray(Image.open(path).convert("RGBA")).astype(np.float32)
    return np.dstack([a[..., :3] * (a[..., 3:] / 255), a[..., 3]])


def diff(a, b):
    return float(np.abs(a - b).mean())


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    for k in ("base", "source", "out"):
        p.add_argument("--" + k, required=True, type=Path)
    p.add_argument("--name")
    o = p.parse_args()
    if o.out.exists() and any(o.out.iterdir()):
        fail("输出文件夹不是空的。")
    for a in (o.base, o.source):
        if o.out.resolve() == a.resolve() or a.resolve() in o.out.resolve().parents:
            fail("输出文件夹不能放在素材文件夹里面。")
    root = json.loads((o.base / "pet.json").read_text(encoding="utf-8-sig"))
    src = json.loads((o.source / "motion-source.json").read_text(encoding="utf-8-sig"))
    views = root.get("views") or fail("--base 不是四方向包。")
    packs = {v: json.loads((o.base / d / "pet.json").read_text(encoding="utf-8-sig")) for v, d in views.items()}
    clips, fps = src["clips"], src["fps"]
    size, anchor, body = tuple(src["canvas"]), src["anchor"], src["bodyHeight"]
    for v, m in packs.items():
        if (m["canvasWidth"], m["canvasHeight"]) != size or [m["anchor"]["x"], m["anchor"]["y"]] != anchor or m["bodyHeight"] != body:
            fail(f"{v} 的画布、锚点或体高与原始帧不同，位移对不上。")

    pics = {}
    for k, c in clips.items():
        if len(c["files"]) != len(c["forwardPx"]):
            fail(f"{k} 的图和位移数量不一致。")
        pics[k] = []
        for f in c["files"]:
            with Image.open(o.source / f) as im:
                if im.size != size:
                    fail(f"{f} 的尺寸是 {im.size}。")
            pics[k].append(load(o.source / f))
    print(f"原始帧 {sum(len(c['files']) for c in clips.values())} 张，{len(clips)} 段，{fps} 帧每秒")

    # 每帧时长取整后总和不变，例如 62.5 毫秒写成 62、63 交替
    def ms(i):
        return round((i + 1) * 1000 / fps) - round(i * 1000 / fps)

    # ---- 接缝 ----
    seams = []
    for v, s in SIDES.items():
        idle = load(o.base / views[v] / packs[v]["actions"]["idle"]["frames"][0]["file"])
        q = {n: pics[n + s] for n in NAMES}
        seams += [(f"{v} 待机→起身", idle, q["rise"][0]), (f"{v} 起身→起步", q["rise"][-1], q["start"][0]), (f"{v} 收步→趴下", q["stop"][-1], q["lie"][0]), (f"{v} 趴下→待机", q["lie"][-1], idle)]
    for name, a in src["arcs"].items():
        v, to = name.split("_"); q = pics[a["clip"]]
        for side, i in ((v, a["first"]), (to, a["last"])):
            if side in SIDES:
                seams.append((f"转身 {name} 的 {side} 站姿", q[i], pics["start" + SIDES[side]][0]))
    bad = [(n, d) for n, a, b in seams if (d := diff(a, b)) > SEAM]
    print(f"接缝 {len(seams)} 处，最大差 {max(diff(a, b) for _, a, b in seams):.5f}")
    if bad:
        fail("这些接缝不是同一个姿势：" + "、".join(f"{n}（{d:.2f}）" for n, d in bad))
    for v, s in SIDES.items():
        w, st, sp = pics["walk" + s], pics["start" + s], pics["stop" + s]
        usual = float(np.median([diff(w[i], w[i + 1]) for i in range(len(w) - 1)]))
        joins = {"起步→走路": diff(st[-1], w[0]), "走路→走路": diff(w[-1], w[0]), "走路→收步": diff(w[-1], sp[0]), "起步→收步": diff(st[-1], sp[0])}
        if any(d > usual * 1.5 for d in joins.values()):
            fail(f"{v} 的步态接不上：{joins}")

    # ---- 写新包 ----
    o.out.mkdir(parents=True, exist_ok=True)
    shutil.copytree(o.base, o.out, dirs_exist_ok=True, copy_function=shutil.copyfile)
    if o.name:
        root["name"] = o.name
        (o.out / "pet.json").write_text(json.dumps(root, ensure_ascii=False, indent=1), encoding="utf-8")
    report = {}
    for v, d in views.items():
        m = packs[v]; home = o.out / d; n = 0
        folder = home / "roam"; folder.mkdir()

        def put(files, forward=None):
            nonlocal n
            out = []
            for i, f in enumerate(files):
                to = folder / Path(f).name
                if not to.exists():
                    shutil.copyfile(o.source / f, to)
                fr = {"file": f"roam/{Path(f).name}", "ms": ms(i)}
                if forward is not None:
                    fr["forward"] = forward[i]
                out.append(fr)
            n += len(files)
            return out

        if v in SIDES:
            s = SIDES[v]
            for a, b in NAMES.items():
                c = clips[a + s]; moves = a in ("start", "walk", "stop")
                m["actions"][b] = {"loop": a == "walk", "frames": put(c["files"], c["forwardPx"] if moves else None), "zones": {}}
            m["actions"]["stop"]["enter"] = enter(pics, s)
        turns = {}
        for name, a in src["arcs"].items():
            frm, to = name.split("_")
            if frm != v:
                continue
            idx = list(range(a["first"], a["last"] + a["step"], a["step"]))
            if v not in SIDES:
                idx = idx[1:]           # 正中那张上一段刚放过，不重复
            turns[to] = {"standing": True, "frames": put([clips[a["clip"]]["files"][i] for i in idx])}
        if turns:
            m["turns"] = {**m.get("turns", {}), **turns}
        (home / "pet.json").write_text(json.dumps(m, ensure_ascii=False, indent=1), encoding="utf-8")
        report[v] = m

    # ---- 报告 ----
    print("\n| 方向 | 起身 | 起步 | 走路 | 收步 | 趴下 | 站着转向 |\n| --- | --- | --- | --- | --- | --- | --- |")
    zh = {"front": "正面", "back": "背面", "left": "左侧", "right": "右侧"}
    for v, m in report.items():
        cell = lambda k: (lambda a: f"{len(a['frames'])} 帧" + (f"，{sum(f['forward'] for f in a['frames']):.3f} px" if "forward" in a["frames"][0] else ""))(m["actions"][k]) if k in m["actions"] else ("不需要" if v not in SIDES and k in ("start", "walk", "stop") else "**缺**")
        print(f"| {zh[v]} | " + " | ".join(cell(k) for k in NAMES.values()) + " | " + ("、".join(f"{zh[t]} {len(c['frames'])} 帧" for t, c in m.get("turns", {}).items()) or "**缺**") + " |")
    for v in SIDES:
        e = report[v]["actions"]["stop"]["enter"]
        print(f"{zh[v]} 途中收步：walk {e['walk']}  start {e['start']}")
    print("\n生成好了，可以在 设置 > 动作与素材 里导入。")


def enter(pics, s):
    """第 k 帧之后接 stop 的第几帧。只收相位相同的：差别不到走路时相邻两帧通常差别的四成。"""
    walk, start, stop = pics["walk" + s], pics["start" + s], pics["stop" + s]
    usual = float(np.median([diff(walk[i], walk[i + 1]) for i in range(len(walk) - 1)]))

    def follow(a):
        best = min(range(len(stop) - 1), key=lambda j: diff(a, stop[j]))
        return best + 1 if diff(a, stop[best]) < usual * 0.4 else None

    w, st = [follow(a) for a in walk], [follow(a) for a in start]
    w[-1] = st[-1] = 0           # 走完一轮或起步结束，正好从头接
    # 起步还没到匀速时身体也在加速，只在末尾几帧、相位连续时才收
    return {"walk": w, "start": st}


if __name__ == "__main__":
    main()
