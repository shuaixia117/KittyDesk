# 三维渲染制作规范

用 Blender 渲染单方向 17 动作包时用。照此交付的文件夹可以直接在 设置 > 动作与素材 里导入，不用改程序。点点的四方向素材和由视频转换的新动作不按这份规格，见[素材规范](pet-assets.md)和素材仓库。

这里规定的是一个方向、17 个动作的固定交付规格。画布、朝右和动作齐全是这套规格的要求，不是程序的限制；程序能接受的范围和多方向格式见[素材规范](pet-assets.md)。

- **必须**：不满足时程序会拒绝、停用动作，或位置明显不对。
- **建议**：观感上的要求，可以按实际效果调整，但整套素材要统一。
- 17 个动作的名称、帧数和时长沿用现有定义，以[附录 A](#附录-a完整的-petjson)为准。
- 猫的外观以私下提供的参考照片为准，本文不描述。照片、工程文件和成品帧都不要提交到公开仓库。

## 1　交付内容

一个文件夹，里面有 `pet.json` 和 311 张透明 PNG。17 个动作共引用 410 帧，部分图片由多个动作共用，所以实际只需渲染 311 张。

最省事的做法：

1. 把附录 A 原样存成 `pet.json`。
2. 用附录 B 的脚本渲染，图片会放到清单要求的位置。
3. 按实际画面重新量点击区和嘴部坐标，改进 `pet.json`（见第 8 节）。
4. 按第 12 节验收。

**先做样片，再批量渲染。** 先交 6 张关键姿态图（第 5.2 节）和一段 `petHead`，在桌面上确认大小、毛边、脚底和朝向，再渲染其余动作。相机、灯光、毛发一旦批量渲染就不要再改，改了就要整套重渲。

## 2　分辨率与透明通道

| 项目 | 要求 |
| --- | --- |
| 画布 | **必须**全部为 896 × 544 像素，每张都一样，不裁边 |
| 格式 | **必须**是 PNG。推荐 8 位 RGBA。也接受带透明信息（tRNS）的 8 位索引色，但 256 色可能让毛发边缘出现色带，转换后要看效果 |
| 透明 | **必须**有真实的透明通道，背景完全透明。不要棋盘格、纯色底或白边 |
| 半透明边缘 | 毛发边缘保留半透明像素，颜色用直通（straight）alpha，即 Blender 输出 PNG 的默认方式。边缘不能带黑边或背景色 |
| 留边 | 不透明内容离画布四边至少 8 像素，任何动作都不能被裁到 |
| 色彩 | sRGB。所有帧用同一套色彩管理。程序不读取 ICC 配置 |
| 不要画进图里 | 球、信封、文字、人手、地面、投影、背景。球和信封由程序绘制 |

体高 140（默认）时，屏幕缩放到 250% 也不需要放大图片。体高调到最大的 280 且缩放为 200% 时会放大约 1.6 倍，画面会变软，这是可以接受的。

## 3　相机、朝向与灯光

- **朝向，必须**：猫面朝**画面右侧**，对应 `"facing": "right"`。球只会抛向这一侧，程序不会翻转图片。
- **禁止镜像，必须**：不能把朝左的画面水平翻转来用，左右花纹会换边。面朝右时，离镜头近的是猫自己的右侧身体。
- **机位固定，必须**：所有动作共用一台相机，不推拉、不跟随、不改焦距。
- **正交相机，建议**：猫的大小不随前后移动变化，位置也容易算准。附录 B 的脚本按正交相机计算。
- **角度，建议**：身体朝向与画面平面成 20° 到 30°，头再略转向镜头，能看到双眼。俯角 5° 到 8°。俯角越大，靠近镜头的爪子在画面里越低，脚底越难对齐。
- **灯光，建议**：固定不动，不随动作变化。不渲染地面投影，不用景深、辉光和运动模糊。

角度只要在定稿图上确认过就锁定，不必严格等于建议值。

## 4　脚底锚点与身体定位

锚点在画布的 **(462, 448)**，单位是像素，左上角为原点。程序把 y = 448 这条线放在任务栏上沿，与屏幕缩放、体型大小无关。

- **必须**：待机时，**画面里位置最低的那只着地爪**，爪底落在 y = 448，误差不超过 2 像素。
- **必须**：待机时从脚底线到耳尖高 360 像素，即耳尖在 y = 88 附近。这个高度对应设置里的“猫高 140”。
- 锚点的 x 取身体着地范围的水平中点。缩放时猫以这一点为中心变大变小。
- 靠近镜头和远离镜头的爪子因俯角不在同一高度，建议相差不超过 12 像素。
- 脚底线以下还有 96 像素。尾毛、腹毛可以垂下来，会与任务栏重叠，建议不超过 40 像素。爪子不能伸到线下。
- 猫在原地做动作，根骨骼不平移。着地的爪子在整段动作里漂移不超过 2 像素，否则看起来像在打滑。
- `lieDown` 翻身、`pounce` 前扑时身体可以移动，但仍要在画布内，动作结束时回到规定的姿态。

## 5　17 个动作

### 5.1　帧数、帧率、时长

| 动作 ID | 含义 | 帧数 | 等效帧率（帧/秒） | 总时长（毫秒） | 每帧（毫秒） | 播放 | 每轮间停顿（毫秒） |
| --- | --- | ---: | ---: | ---: | ---: | --- | --- |
| `idle` | 趴着待机 | 29 | 8.58 | 3380 | 116–117 | 循环 | 520–2050 |
| `blink` | 慢眨眼 | 17 | 17.71 | 960 | 56–57 | 一次 | — |
| `ear` | 动耳朵 | 17 | 19.32 | 880 | 51–52 | 一次 | — |
| `tail` | 摆尾尖 | 29 | 15.68 | 1850 | 63–64 | 一次 | — |
| `lookUp` | 抬头 | 27 | 16.88 | 1600 | 59–60 | 一次 | — |
| `petHead` | 摸头（闭眼蹭手） | 39 | 19.35 | 2015 | 51–52 | 一次 | — |
| `stretch` | 伸懒腰 | 33 | 15.35 | 2150 | 65–66 | 一次 | — |
| `paw` | 抬爪 | 19 | 16.38 | 1160 | 55–110 | 一次 | — |
| `sleep` | 蜷睡 | 29 | 6.84 | 4240 | 146–147 | 循环 | — |
| `lieDown` | 侧躺（翻身露肚子） | 19 | 18.63 | 1020 | 53–54 | 一次 | — |
| `belly` | 露肚子（停住） | 31 | 9.09 | 3410 | 110 | 循环 | 370–845 |
| `bellyRub` | 揉肚子（抱爪轻蹬） | 43 | 19.20 | 2240 | 52–53 | 一次 | — |
| `rollBack` | 翻回趴姿 | 19 | 19.90 | 955 | 50–51 | 一次 | — |
| `watch` | 盯球 | 15 | 15.00 | 1000 | 66–67 | 循环 | — |
| `crouch` | 伏低蓄势 | 11 | 16.74 | 657 | 59–60 | 循环 | — |
| `pounce` | 扑球 | 18 | 21.66 | 831 | 46–47 | 一次 | — |
| `carry` | 叼信 | 15 | 7.46 | 2010 | 134 | 循环 | 820–2150 |

- ID 区分大小写，例如 `lookUp`、`petHead`、`bellyRub`。
- 帧数是播放时的帧次，第一帧编号为 0。`ms` 决定实际速度，程序不按固定帧率播放。
- 单帧时长四舍五入到整数毫秒：第 i 帧为 `round((i+1)×总时长÷帧数) − round(i×总时长÷帧数)`。`paw` 例外，第 7 帧和最后一帧各停 110 毫秒，其余为 55 或 56 毫秒。
- 在 Blender 里预览原速，把帧率设为 24，FPS Base 设为 `24 × 总时长 ÷ 帧数 ÷ 1000`。例如 `petHead` 为 1.24。

### 5.2　起始与结束姿态

整套动作靠 6 个关键姿态衔接。每个姿态只有一张图，相关动作的首尾都直接用它，切换时才不会跳。

| 代号 | 姿态 | 对应图片 |
| --- | --- | --- |
| A | 趴着，头抬起，睁眼 | `idle/000` |
| B | 侧躺，肚子露向镜头，稳定不动 | `lieDown/018` |
| C | 趴着，注视右前方 | `watch/000` |
| D | 前身压低，准备扑出 | `crouch/000` |
| E | 蜷起睡着，闭眼 | `sleep/000` |
| F | 趴着叼信，嘴微闭 | `carry/000` |

| 动作 ID | 起始 | 结束 | 过程 | 需要渲染的编号 | 张数 |
| --- | --- | --- | --- | --- | ---: |
| `idle` | A | A | 胸腹缓慢起伏，耳尖、尾尖几乎不动 | 000–014 | 15 |
| `blink` | A | A | 慢慢闭眼再睁开 | 001–015 | 15 |
| `ear` | A | A | 一只耳朵轻转一下 | 001–015 | 15 |
| `tail` | A | A | 尾尖抬起、摆动、落回 | 001–027 | 27 |
| `lookUp` | A | A | 抬头看，停一下，放松 | 001–025 | 25 |
| `petHead` | A | A | 迎向手，眯眼，脸颊上蹭，再放松 | 001–037 | 37 |
| `stretch` | A | A | 前爪前伸，背拉长，收回 | 001–031 | 31 |
| `paw` | A | A | 靠近镜头的前爪抬起，停一下，放下 | 001–017 | 17 |
| `sleep` | E | E | 睡着时缓慢呼吸 | 000–014 | 15 |
| `lieDown` | A | B | 前爪松开，肩背先着地，后腿弯曲，停稳 | 001–018 | 18 |
| `belly` | B | B | 侧躺呼吸，中途爪子轻动一次 | 001–015、020 | 16 |
| `bellyRub` | B | B | 前爪合拢，后脚轻蹬两下，舒展 | 001–041 | 41 |
| `rollBack` | B | A | `lieDown` 的图片倒着播，用时略短 | 不用渲染 | 0 |
| `watch` | C | C | 盯着球，头和耳朵微动 | 000–007 | 8 |
| `crouch` | D | D | 伏低，臀部、尾尖轻晃 | 000–005 | 6 |
| `pounce` | 接近 D | C | 前爪拍出、触球、收回 | 000–016 | 17 |
| `carry` | F | F | 叼着信，轻微呼吸 | 000–007 | 8 |

`lieDown` 倒放就是 `rollBack`，所以翻身过程反着看也要自然。

## 6　循环与衔接

- **循环动作**：`idle`、`sleep`、`belly`、`watch`、`crouch`、`carry`。清单里用来回播的写法，例如 `idle` 是 0、1、…、14、…、1、0，所以只渲染前一半。呼吸类动作反着看也自然，适合这样做。
- `belly` 的第 20 帧单独渲染，用来代替来回播时的 010。它是在 010 的姿势上让爪子轻动一下。
- 写了 `restMs` 的动作，每播完一轮停在第 0 帧，停多久在范围内随机。停的时候不耗 CPU。
- **一次性动作**：其余 11 个。播完后按 `next` 走：`lieDown`、`bellyRub` 接 `belly`，其他接 `idle`。玩球时 `pounce` 播完接 `watch`。
- 下面几处之间没有过渡动作，只有 120 毫秒淡化，两边的身体位置、大小和尾巴要尽量接近：A↔E、A↔C、A↔F、C→D、D→`pounce/000`。
- 待机可能在呼吸到一半时被打断，所以 `idle` 起伏要小，轮廓变化建议不超过 4 像素。

## 7　关键交互帧与触发条件

| 动作 | 什么时候播 | 画面要求 |
| --- | --- | --- |
| `idle` | 平时 | 第 000 张是所有动作的起点 |
| `blink` `ear` `tail` | 待机停顿结束时随机播放 | — |
| `lookUp` | 点一下身体、晚饭提醒、点托盘图标 | — |
| `petHead` | 点头部，或在头部来回抚摸 | 中段眼睛闭上，第 19 帧要能单独看 |
| `stretch` | 午饭提醒、晚安提醒 | — |
| `paw` | 点猫爪、下午休息提醒 | 第 7 帧有停顿，建议此时抬到最高，到第 9 帧仍抬着 |
| `sleep` | 23:00 到 6:00，或开启专注 | — |
| `lieDown` | 双击身体（头和爪以外） | 最后一帧（018）完全停稳 |
| `belly` | 侧躺结束后停在这里，12 秒没人理就翻回去 | 肚子朝向镜头，不被腿挡住 |
| `bellyRub` | 露肚子时点肚子或来回揉 | — |
| `rollBack` | 露肚子时再次双击身体，或等到超时 | — |
| `watch` | 抛出球之后 | 看向右前方地面附近 |
| `crouch` | 球慢下来、靠近爪子时 | — |
| `pounce` | 球进入爪子够得着的范围 | **第 4 帧触球**，见下 |
| `carry` | 前一天留了便签，第二天第一次用电脑时 | 嘴部位置固定，信封叠在上面 |

**触球帧是唯一与程序逻辑绑定的帧。** `"contactFrame": 4` 指从 0 数的第 4 帧，文件是 `pounce/004.png`，开始后约 185 毫秒显示。球只在这一帧改变方向。

- 这一帧前爪**必须**伸到最远处并接近地面。
- 球停在 `pounce` 的 `paw` 点击区右边再往右 30 像素附近。按附录 A 的数值，球心约在 x = 856。体高 140 时，球的半径约合画布 28 像素，球心 y 约为 420。爪尖应碰到球的左侧，即 x 在 826 左右。
- 程序对球的位置有容差：模拟 1200 次触球，球心通常比上面的位置再偏右约 76 像素，最多 117 像素，所以现在看起来球会略早弹开。素材仍按上面的位置做，不要为此把爪子伸得更远。这一点留给程序处理。
- 如果触球放在别的帧，**必须**同时改 `contactFrame`。
- 这一帧缺失时，程序会停用扑球，也就不能玩球。

**减少动态效果时**，程序不连续播放，只显示单张图片，这些图要能独立成立：

- 静息姿态显示第 0 帧。
- 一次性动作显示正中间一帧，编号为 `帧数 ÷ 2` 取整，停约 1.1 秒。例如 `petHead` 是 019，`bellyRub` 是 021，`stretch` 是 016。
- 侧躺直接换成 `belly` 的第 0 帧（姿态 B），翻回直接换成姿态 A，不显示翻身的中间帧。

## 8　点击区与嘴部坐标

单位都是画布像素。点击区写成矩形，程序按矩形的内切椭圆判断。附录 A 里的数值来自上一版素材，**重新渲染后必须按新画面重量**。

| 名称 | 量哪里 | 写在哪些动作里 |
| --- | --- | --- |
| `head` | 两耳根到下巴，不含胡须 | `idle` `sleep` `pounce` `carry` |
| `rear` | 腰臀部位。目前与身体其他位置效果相同，可以粗略量 | `idle` `carry` |
| `paw` | 靠近镜头的前爪 | `idle` `sleep` `pounce` `carry` |
| `belly` | 露出的肚子，避开前后腿 | `belly` `bellyRub` |
| `mouth` | 上下唇的咬合点，一个坐标 | `idle` `belly` `bellyRub` `carry` |

- 信封宽 68、高 46 像素，上边缘中点在 `mouth` 上方 4 像素处。`carry` 的嘴部在整段动作里移动不超过 2 像素。
- 没写点击区的动作沿用 `idle` 的。`lieDown`、`rollBack` 写成空的 `{}`，翻身途中不响应点击。
- `pounce` 的 `paw` 按触球帧量，它决定球停在哪里。

## 9　文件命名与目录

```
cat-pack/
├─ pet.json
└─ frames/
   ├─ idle/       000.png … 014.png
   ├─ blink/      001.png … 015.png
   ├─ petHead/    001.png … 037.png
   ├─ lieDown/    001.png … 018.png
   ├─ belly/      001.png … 015.png、020.png
   ├─ pounce/     000.png … 016.png
   └─ …           其余动作见 5.2 的编号，没有 rollBack 文件夹
```

- 路径为 `frames/<动作 ID>/<三位编号>.png`，编号等于该动作时间线上的帧号，从 000 开始。扩展名小写。
- 编号可以不连续。首尾借用别的动作的图时，不需要再放一份。
- `pet.json` 用 UTF-8 编码。里面的路径用 `/`，只写相对路径，不能指向文件夹外面。
- 导入时选直接含有 `pet.json` 的那一层。程序不读取 ZIP。
- 工程文件、原片和预览视频放在这个文件夹外面。

## 10　pet.json 字段

| 字段 | 含义 |
| --- | --- |
| `name` | 显示在设置里的名字 |
| `prototype` | 真实素材写 `false`。写 `true` 时设置里会标注为原型 |
| `canvasWidth` `canvasHeight` | 画布大小，与图片一致 |
| `bodyHeight` | 待机时脚底线到耳尖的像素高度 |
| `facing` | 猫面朝画面哪一侧，本套为 `right` |
| `anchor` | 脚底锚点 |
| `actions.<ID>.frames` | 按播放顺序列出 `file` 和 `ms`（16 到 60000）。同一张图可以重复引用 |
| `actions.<ID>.loop` | 是否循环 |
| `actions.<ID>.restMs` | 循环动作每轮之间的停顿范围，`[最短, 最长]` |
| `actions.<ID>.next` | 播完后接哪个动作 |
| `actions.<ID>.contactFrame` | 只用于 `pounce`，触球帧的序号 |
| `actions.<ID>.zones` | 点击区和嘴部坐标 |

## 11　Blender 渲染与导出

附录 B 的脚本用 Blender 5.2.6 LTS 的 Python 模块（bpy）和几何体测试场景完整跑过：311 张全部输出，通过了素材检查和程序导入。没有在带界面的 Blender 和其他版本上测试过，也没有用真实毛发测试过。

**场景里需要准备：**

1. 一台相机，方向按第 3 节摆好，设为场景相机。大小和平移由脚本计算，不用手调。
2. 名为 `FootAnchor` 的空物体。**从相机视角看**，高度对准待机时最低那只着地爪的爪底，左右对准身体着地范围的中点。
3. 名为 `EarTip` 的空物体，放在待机时最高的耳尖。
4. 每个动作在时间线上占一段，在它的第 0 帧处加一个**时间线标记**，名字就是动作 ID。`rollBack` 不需要。各段之间留出空隙，避免关键帧互相影响。
5. 首尾姿态按 5.2 摆好。例如 `petHead` 的第 0 帧和第 38 帧必须与 `idle` 的第 0 帧完全相同。

**渲染设置**，脚本会统一设好，手动渲染时照此设置：

| 项目 | 值 |
| --- | --- |
| 分辨率 | 896 × 544，100% |
| 胶片 | 透明（Film > Transparent） |
| 输出 | PNG，RGBA，8 位 |
| 色彩管理 | View Transform 为 Standard，Look 为 None |
| 抖动（Dither） | 0 |
| 运动模糊 | 关 |
| Cycles 噪点种子 | 固定，不随帧变化。同一姿势每次渲染结果相同 |
| 元数据 | 全部关闭。Blender 默认会把工程文件的完整路径写进每张 PNG |

**毛发：** 建议用 Cycles。发丝数量、随机种子和引导曲线在整套动作中保持不变。毛发或布料有动力学时先烘焙，再渲染。采样数以缩小到 40% 后看不出闪烁为准。

**命令：**

```bat
blender -b cat.blend --python render_pack.py -- D:\cat-pack --only idle/000,lieDown/018,watch/000,crouch/000,sleep/000,carry/000,petHead
```

```bat
blender -b cat.blend --python render_pack.py -- D:\cat-pack
```

```bat
blender -b cat.blend --python render_pack.py -- D:\cat-pack --check
```

第一条只渲染指定的图或动作，用于样片。第二条渲染还没有的图，中断后再运行会接着做。第三条检查有没有缺图、有没有碰到画布边缘，以及每个动作的首尾是否与共用的关键姿态一致。改了动画要重渲时，加 `--force`。

## 12　验收标准

### 12.1　自动检查，全部通过才算交付

| 步骤 | 做法 | 通过标准 |
| --- | --- | --- |
| 渲染检查 | 上面的 `--check` | “问题 0 处” |
| 素材检查 | `node tools/pet-preview/check.mjs D:\cat-pack` | 输出 `17 个动作 · 410 帧次 · 311 张 PNG`，没有提醒 |
| 导入测试 | 设置 `KITTY_PACK` 后运行 `dotnet test`，见[构建与发布](building.md) | 没有失败，“真实素材包导入并重新加载”显示通过而不是跳过 |
| 桌面导入 | 设置 > 动作与素材 > 导入素材文件夹 | 显示“保存后换成”和素材名，下面没有任何提醒 |

改过帧数或共用关系时，410 和 311 会变，以自己的清单为准。

### 12.2　人工检查，在 Windows 桌面上看

| 项目 | 标准 |
| --- | --- |
| 外观 | 与参考照片一致，左右花纹没有换边，各动作之间不变样 |
| 毛边 | 分别放在深色、白色窗口上看，没有黑边、白边和缺口 |
| 脚底 | 猫踩在任务栏上沿，不悬空也不陷进去。100%、150%、200% 缩放各看一次 |
| 打滑 | 着地的爪子不漂移 |
| 衔接 | 摸头、侧躺、揉肚子、翻回、扑球各连续做 5 次，看不到明显跳变或重影 |
| 触球 | 爪子碰到球的同时球弹开 |
| 叼信 | 信封像被咬住，不浮在空中 |
| 点击 | 头、背、肚子、爪子点得准。猫周围的透明处能点到下面的窗口 |
| 减少动态 | 打开后，每个姿势单独看都自然 |

### 12.3　缺图时程序怎么处理

这是意外情况下的保护，**正式交付不允许缺图**。

| 情况 | 处理 |
| --- | --- |
| 一个动作连续缺不超过 3 帧，合计不超过 20%（至少容许 1 帧） | 跳过这些帧，给出提醒 |
| 超过上面的界线 | 停用这个动作，退回替代动作或待机 |
| `pounce` 的触球帧缺失，或 `contactFrame` 超出范围 | 停用扑球，不能玩球 |
| `idle` 缺失，或缺得超过上面的界线 | 拒绝整包，继续用原来的猫 |
| `pet.json` 缺失、语法错误或字段类型不对 | 拒绝整包，说明出错位置 |
| 图片存在但损坏，或尺寸不对 | 拒绝整包，列出文件名 |

按播放帧次计算。来回播的动作少一张图，通常算缺两帧。原因会显示在设置页，也会写进数据目录下的 `logs\app.log`。

## 附录 A　完整的 pet.json

存成 UTF-8 编码的 `pet.json` 即可使用。`name`、`zones` 要按实际情况改。

<details>
<summary>展开完整清单（17 个动作，410 帧次，311 张图片）</summary>

```json
{
  "name": "你的猫", "prototype": false,
  "canvasWidth": 896, "canvasHeight": 544, "bodyHeight": 360,
  "facing": "right",
  "anchor": { "x": 462, "y": 448 },
  "actions": {
    "idle": {
      "loop": true, "restMs": [520, 2050],
      "zones": {"head": { "x": 554, "y": 93, "w": 212, "h": 195}, "rear": { "x": 163, "y": 243, "w": 205, "h": 154}, "paw": { "x": 657, "y": 382, "w": 119, "h": 75}, "mouth": { "x": 662, "y": 247}},
      "frames": [
        {"file":"frames/idle/000.png","ms":117}, {"file":"frames/idle/001.png","ms":116}, {"file":"frames/idle/002.png","ms":117},
        {"file":"frames/idle/003.png","ms":116}, {"file":"frames/idle/004.png","ms":117}, {"file":"frames/idle/005.png","ms":116},
        {"file":"frames/idle/006.png","ms":117}, {"file":"frames/idle/007.png","ms":116}, {"file":"frames/idle/008.png","ms":117},
        {"file":"frames/idle/009.png","ms":117}, {"file":"frames/idle/010.png","ms":116}, {"file":"frames/idle/011.png","ms":117},
        {"file":"frames/idle/012.png","ms":116}, {"file":"frames/idle/013.png","ms":117}, {"file":"frames/idle/014.png","ms":116},
        {"file":"frames/idle/013.png","ms":117}, {"file":"frames/idle/012.png","ms":116}, {"file":"frames/idle/011.png","ms":117},
        {"file":"frames/idle/010.png","ms":116}, {"file":"frames/idle/009.png","ms":117}, {"file":"frames/idle/008.png","ms":117},
        {"file":"frames/idle/007.png","ms":116}, {"file":"frames/idle/006.png","ms":117}, {"file":"frames/idle/005.png","ms":116},
        {"file":"frames/idle/004.png","ms":117}, {"file":"frames/idle/003.png","ms":116}, {"file":"frames/idle/002.png","ms":117},
        {"file":"frames/idle/001.png","ms":116}, {"file":"frames/idle/000.png","ms":117}
      ]
    },
    "blink": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":56}, {"file":"frames/blink/001.png","ms":57}, {"file":"frames/blink/002.png","ms":56},
        {"file":"frames/blink/003.png","ms":57}, {"file":"frames/blink/004.png","ms":56}, {"file":"frames/blink/005.png","ms":57},
        {"file":"frames/blink/006.png","ms":56}, {"file":"frames/blink/007.png","ms":57}, {"file":"frames/blink/008.png","ms":56},
        {"file":"frames/blink/009.png","ms":57}, {"file":"frames/blink/010.png","ms":56}, {"file":"frames/blink/011.png","ms":57},
        {"file":"frames/blink/012.png","ms":56}, {"file":"frames/blink/013.png","ms":57}, {"file":"frames/blink/014.png","ms":56},
        {"file":"frames/blink/015.png","ms":57}, {"file":"frames/idle/000.png","ms":56}
      ]
    },
    "ear": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":52}, {"file":"frames/ear/001.png","ms":52}, {"file":"frames/ear/002.png","ms":51},
        {"file":"frames/ear/003.png","ms":52}, {"file":"frames/ear/004.png","ms":52}, {"file":"frames/ear/005.png","ms":52},
        {"file":"frames/ear/006.png","ms":51}, {"file":"frames/ear/007.png","ms":52}, {"file":"frames/ear/008.png","ms":52},
        {"file":"frames/ear/009.png","ms":52}, {"file":"frames/ear/010.png","ms":51}, {"file":"frames/ear/011.png","ms":52},
        {"file":"frames/ear/012.png","ms":52}, {"file":"frames/ear/013.png","ms":52}, {"file":"frames/ear/014.png","ms":51},
        {"file":"frames/ear/015.png","ms":52}, {"file":"frames/idle/000.png","ms":52}
      ]
    },
    "tail": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":64}, {"file":"frames/tail/001.png","ms":64}, {"file":"frames/tail/002.png","ms":63},
        {"file":"frames/tail/003.png","ms":64}, {"file":"frames/tail/004.png","ms":64}, {"file":"frames/tail/005.png","ms":64},
        {"file":"frames/tail/006.png","ms":64}, {"file":"frames/tail/007.png","ms":63}, {"file":"frames/tail/008.png","ms":64},
        {"file":"frames/tail/009.png","ms":64}, {"file":"frames/tail/010.png","ms":64}, {"file":"frames/tail/011.png","ms":64},
        {"file":"frames/tail/012.png","ms":63}, {"file":"frames/tail/013.png","ms":64}, {"file":"frames/tail/014.png","ms":64},
        {"file":"frames/tail/015.png","ms":64}, {"file":"frames/tail/016.png","ms":63}, {"file":"frames/tail/017.png","ms":64},
        {"file":"frames/tail/018.png","ms":64}, {"file":"frames/tail/019.png","ms":64}, {"file":"frames/tail/020.png","ms":64},
        {"file":"frames/tail/021.png","ms":63}, {"file":"frames/tail/022.png","ms":64}, {"file":"frames/tail/023.png","ms":64},
        {"file":"frames/tail/024.png","ms":64}, {"file":"frames/tail/025.png","ms":64}, {"file":"frames/tail/026.png","ms":63},
        {"file":"frames/tail/027.png","ms":64}, {"file":"frames/idle/000.png","ms":64}
      ]
    },
    "lookUp": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":59}, {"file":"frames/lookUp/001.png","ms":60}, {"file":"frames/lookUp/002.png","ms":59},
        {"file":"frames/lookUp/003.png","ms":59}, {"file":"frames/lookUp/004.png","ms":59}, {"file":"frames/lookUp/005.png","ms":60},
        {"file":"frames/lookUp/006.png","ms":59}, {"file":"frames/lookUp/007.png","ms":59}, {"file":"frames/lookUp/008.png","ms":59},
        {"file":"frames/lookUp/009.png","ms":60}, {"file":"frames/lookUp/010.png","ms":59}, {"file":"frames/lookUp/011.png","ms":59},
        {"file":"frames/lookUp/012.png","ms":59}, {"file":"frames/lookUp/013.png","ms":60}, {"file":"frames/lookUp/014.png","ms":59},
        {"file":"frames/lookUp/015.png","ms":59}, {"file":"frames/lookUp/016.png","ms":59}, {"file":"frames/lookUp/017.png","ms":60},
        {"file":"frames/lookUp/018.png","ms":59}, {"file":"frames/lookUp/019.png","ms":59}, {"file":"frames/lookUp/020.png","ms":59},
        {"file":"frames/lookUp/021.png","ms":60}, {"file":"frames/lookUp/022.png","ms":59}, {"file":"frames/lookUp/023.png","ms":59},
        {"file":"frames/lookUp/024.png","ms":59}, {"file":"frames/lookUp/025.png","ms":60}, {"file":"frames/idle/000.png","ms":59}
      ]
    },
    "petHead": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":52}, {"file":"frames/petHead/001.png","ms":51}, {"file":"frames/petHead/002.png","ms":52},
        {"file":"frames/petHead/003.png","ms":52}, {"file":"frames/petHead/004.png","ms":51}, {"file":"frames/petHead/005.png","ms":52},
        {"file":"frames/petHead/006.png","ms":52}, {"file":"frames/petHead/007.png","ms":51}, {"file":"frames/petHead/008.png","ms":52},
        {"file":"frames/petHead/009.png","ms":52}, {"file":"frames/petHead/010.png","ms":51}, {"file":"frames/petHead/011.png","ms":52},
        {"file":"frames/petHead/012.png","ms":52}, {"file":"frames/petHead/013.png","ms":51}, {"file":"frames/petHead/014.png","ms":52},
        {"file":"frames/petHead/015.png","ms":52}, {"file":"frames/petHead/016.png","ms":51}, {"file":"frames/petHead/017.png","ms":52},
        {"file":"frames/petHead/018.png","ms":52}, {"file":"frames/petHead/019.png","ms":51}, {"file":"frames/petHead/020.png","ms":52},
        {"file":"frames/petHead/021.png","ms":52}, {"file":"frames/petHead/022.png","ms":51}, {"file":"frames/petHead/023.png","ms":52},
        {"file":"frames/petHead/024.png","ms":52}, {"file":"frames/petHead/025.png","ms":51}, {"file":"frames/petHead/026.png","ms":52},
        {"file":"frames/petHead/027.png","ms":52}, {"file":"frames/petHead/028.png","ms":51}, {"file":"frames/petHead/029.png","ms":52},
        {"file":"frames/petHead/030.png","ms":52}, {"file":"frames/petHead/031.png","ms":51}, {"file":"frames/petHead/032.png","ms":52},
        {"file":"frames/petHead/033.png","ms":52}, {"file":"frames/petHead/034.png","ms":51}, {"file":"frames/petHead/035.png","ms":52},
        {"file":"frames/petHead/036.png","ms":52}, {"file":"frames/petHead/037.png","ms":51}, {"file":"frames/idle/000.png","ms":52}
      ]
    },
    "stretch": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":65}, {"file":"frames/stretch/001.png","ms":65}, {"file":"frames/stretch/002.png","ms":65},
        {"file":"frames/stretch/003.png","ms":66}, {"file":"frames/stretch/004.png","ms":65}, {"file":"frames/stretch/005.png","ms":65},
        {"file":"frames/stretch/006.png","ms":65}, {"file":"frames/stretch/007.png","ms":65}, {"file":"frames/stretch/008.png","ms":65},
        {"file":"frames/stretch/009.png","ms":66}, {"file":"frames/stretch/010.png","ms":65}, {"file":"frames/stretch/011.png","ms":65},
        {"file":"frames/stretch/012.png","ms":65}, {"file":"frames/stretch/013.png","ms":65}, {"file":"frames/stretch/014.png","ms":65},
        {"file":"frames/stretch/015.png","ms":65}, {"file":"frames/stretch/016.png","ms":66}, {"file":"frames/stretch/017.png","ms":65},
        {"file":"frames/stretch/018.png","ms":65}, {"file":"frames/stretch/019.png","ms":65}, {"file":"frames/stretch/020.png","ms":65},
        {"file":"frames/stretch/021.png","ms":65}, {"file":"frames/stretch/022.png","ms":65}, {"file":"frames/stretch/023.png","ms":66},
        {"file":"frames/stretch/024.png","ms":65}, {"file":"frames/stretch/025.png","ms":65}, {"file":"frames/stretch/026.png","ms":65},
        {"file":"frames/stretch/027.png","ms":65}, {"file":"frames/stretch/028.png","ms":65}, {"file":"frames/stretch/029.png","ms":66},
        {"file":"frames/stretch/030.png","ms":65}, {"file":"frames/stretch/031.png","ms":65}, {"file":"frames/idle/000.png","ms":65}
      ]
    },
    "paw": {
      "loop": false, "next": "idle",
      "frames": [
        {"file":"frames/idle/000.png","ms":55}, {"file":"frames/paw/001.png","ms":55}, {"file":"frames/paw/002.png","ms":56},
        {"file":"frames/paw/003.png","ms":55}, {"file":"frames/paw/004.png","ms":55}, {"file":"frames/paw/005.png","ms":55},
        {"file":"frames/paw/006.png","ms":56}, {"file":"frames/paw/007.png","ms":110}, {"file":"frames/paw/008.png","ms":55},
        {"file":"frames/paw/009.png","ms":56}, {"file":"frames/paw/010.png","ms":55}, {"file":"frames/paw/011.png","ms":55},
        {"file":"frames/paw/012.png","ms":55}, {"file":"frames/paw/013.png","ms":56}, {"file":"frames/paw/014.png","ms":55},
        {"file":"frames/paw/015.png","ms":55}, {"file":"frames/paw/016.png","ms":55}, {"file":"frames/paw/017.png","ms":56},
        {"file":"frames/idle/000.png","ms":110}
      ]
    },
    "sleep": {
      "loop": true,
      "zones": {"head": { "x": 550, "y": 118, "w": 214, "h": 195}, "paw": { "x": 657, "y": 382, "w": 119, "h": 75}},
      "frames": [
        {"file":"frames/sleep/000.png","ms":146}, {"file":"frames/sleep/001.png","ms":146}, {"file":"frames/sleep/002.png","ms":147},
        {"file":"frames/sleep/003.png","ms":146}, {"file":"frames/sleep/004.png","ms":146}, {"file":"frames/sleep/005.png","ms":146},
        {"file":"frames/sleep/006.png","ms":146}, {"file":"frames/sleep/007.png","ms":147}, {"file":"frames/sleep/008.png","ms":146},
        {"file":"frames/sleep/009.png","ms":146}, {"file":"frames/sleep/010.png","ms":146}, {"file":"frames/sleep/011.png","ms":146},
        {"file":"frames/sleep/012.png","ms":147}, {"file":"frames/sleep/013.png","ms":146}, {"file":"frames/sleep/014.png","ms":146},
        {"file":"frames/sleep/013.png","ms":146}, {"file":"frames/sleep/012.png","ms":147}, {"file":"frames/sleep/011.png","ms":146},
        {"file":"frames/sleep/010.png","ms":146}, {"file":"frames/sleep/009.png","ms":146}, {"file":"frames/sleep/008.png","ms":146},
        {"file":"frames/sleep/007.png","ms":147}, {"file":"frames/sleep/006.png","ms":146}, {"file":"frames/sleep/005.png","ms":146},
        {"file":"frames/sleep/004.png","ms":146}, {"file":"frames/sleep/003.png","ms":146}, {"file":"frames/sleep/002.png","ms":147},
        {"file":"frames/sleep/001.png","ms":146}, {"file":"frames/sleep/000.png","ms":146}
      ]
    },
    "lieDown": {
      "loop": false, "next": "belly",
      "zones": {},
      "frames": [
        {"file":"frames/idle/000.png","ms":54}, {"file":"frames/lieDown/001.png","ms":53}, {"file":"frames/lieDown/002.png","ms":54},
        {"file":"frames/lieDown/003.png","ms":54}, {"file":"frames/lieDown/004.png","ms":53}, {"file":"frames/lieDown/005.png","ms":54},
        {"file":"frames/lieDown/006.png","ms":54}, {"file":"frames/lieDown/007.png","ms":53}, {"file":"frames/lieDown/008.png","ms":54},
        {"file":"frames/lieDown/009.png","ms":54}, {"file":"frames/lieDown/010.png","ms":54}, {"file":"frames/lieDown/011.png","ms":53},
        {"file":"frames/lieDown/012.png","ms":54}, {"file":"frames/lieDown/013.png","ms":54}, {"file":"frames/lieDown/014.png","ms":53},
        {"file":"frames/lieDown/015.png","ms":54}, {"file":"frames/lieDown/016.png","ms":54}, {"file":"frames/lieDown/017.png","ms":53},
        {"file":"frames/lieDown/018.png","ms":54}
      ]
    },
    "belly": {
      "loop": true, "restMs": [370, 845],
      "zones": {"belly": { "x": 244, "y": 192, "w": 273, "h": 205}, "mouth": { "x": 628, "y": 318}},
      "frames": [
        {"file":"frames/lieDown/018.png","ms":110}, {"file":"frames/belly/001.png","ms":110}, {"file":"frames/belly/002.png","ms":110},
        {"file":"frames/belly/003.png","ms":110}, {"file":"frames/belly/004.png","ms":110}, {"file":"frames/belly/005.png","ms":110},
        {"file":"frames/belly/006.png","ms":110}, {"file":"frames/belly/007.png","ms":110}, {"file":"frames/belly/008.png","ms":110},
        {"file":"frames/belly/009.png","ms":110}, {"file":"frames/belly/010.png","ms":110}, {"file":"frames/belly/011.png","ms":110},
        {"file":"frames/belly/012.png","ms":110}, {"file":"frames/belly/013.png","ms":110}, {"file":"frames/belly/014.png","ms":110},
        {"file":"frames/belly/015.png","ms":110}, {"file":"frames/belly/014.png","ms":110}, {"file":"frames/belly/013.png","ms":110},
        {"file":"frames/belly/012.png","ms":110}, {"file":"frames/belly/011.png","ms":110}, {"file":"frames/belly/020.png","ms":110},
        {"file":"frames/belly/009.png","ms":110}, {"file":"frames/belly/008.png","ms":110}, {"file":"frames/belly/007.png","ms":110},
        {"file":"frames/belly/006.png","ms":110}, {"file":"frames/belly/005.png","ms":110}, {"file":"frames/belly/004.png","ms":110},
        {"file":"frames/belly/003.png","ms":110}, {"file":"frames/belly/002.png","ms":110}, {"file":"frames/belly/001.png","ms":110},
        {"file":"frames/lieDown/018.png","ms":110}
      ]
    },
    "bellyRub": {
      "loop": false, "next": "belly",
      "zones": {"belly": { "x": 244, "y": 192, "w": 273, "h": 205}, "mouth": { "x": 628, "y": 318}},
      "frames": [
        {"file":"frames/lieDown/018.png","ms":52}, {"file":"frames/bellyRub/001.png","ms":52}, {"file":"frames/bellyRub/002.png","ms":52},
        {"file":"frames/bellyRub/003.png","ms":52}, {"file":"frames/bellyRub/004.png","ms":52}, {"file":"frames/bellyRub/005.png","ms":53},
        {"file":"frames/bellyRub/006.png","ms":52}, {"file":"frames/bellyRub/007.png","ms":52}, {"file":"frames/bellyRub/008.png","ms":52},
        {"file":"frames/bellyRub/009.png","ms":52}, {"file":"frames/bellyRub/010.png","ms":52}, {"file":"frames/bellyRub/011.png","ms":52},
        {"file":"frames/bellyRub/012.png","ms":52}, {"file":"frames/bellyRub/013.png","ms":52}, {"file":"frames/bellyRub/014.png","ms":52},
        {"file":"frames/bellyRub/015.png","ms":52}, {"file":"frames/bellyRub/016.png","ms":53}, {"file":"frames/bellyRub/017.png","ms":52},
        {"file":"frames/bellyRub/018.png","ms":52}, {"file":"frames/bellyRub/019.png","ms":52}, {"file":"frames/bellyRub/020.png","ms":52},
        {"file":"frames/bellyRub/021.png","ms":52}, {"file":"frames/bellyRub/022.png","ms":52}, {"file":"frames/bellyRub/023.png","ms":52},
        {"file":"frames/bellyRub/024.png","ms":52}, {"file":"frames/bellyRub/025.png","ms":52}, {"file":"frames/bellyRub/026.png","ms":53},
        {"file":"frames/bellyRub/027.png","ms":52}, {"file":"frames/bellyRub/028.png","ms":52}, {"file":"frames/bellyRub/029.png","ms":52},
        {"file":"frames/bellyRub/030.png","ms":52}, {"file":"frames/bellyRub/031.png","ms":52}, {"file":"frames/bellyRub/032.png","ms":52},
        {"file":"frames/bellyRub/033.png","ms":52}, {"file":"frames/bellyRub/034.png","ms":52}, {"file":"frames/bellyRub/035.png","ms":52},
        {"file":"frames/bellyRub/036.png","ms":52}, {"file":"frames/bellyRub/037.png","ms":53}, {"file":"frames/bellyRub/038.png","ms":52},
        {"file":"frames/bellyRub/039.png","ms":52}, {"file":"frames/bellyRub/040.png","ms":52}, {"file":"frames/bellyRub/041.png","ms":52},
        {"file":"frames/lieDown/018.png","ms":52}
      ]
    },
    "rollBack": {
      "loop": false, "next": "idle",
      "zones": {},
      "frames": [
        {"file":"frames/lieDown/018.png","ms":50}, {"file":"frames/lieDown/017.png","ms":51}, {"file":"frames/lieDown/016.png","ms":50},
        {"file":"frames/lieDown/015.png","ms":50}, {"file":"frames/lieDown/014.png","ms":50}, {"file":"frames/lieDown/013.png","ms":51},
        {"file":"frames/lieDown/012.png","ms":50}, {"file":"frames/lieDown/011.png","ms":50}, {"file":"frames/lieDown/010.png","ms":50},
        {"file":"frames/lieDown/009.png","ms":51}, {"file":"frames/lieDown/008.png","ms":50}, {"file":"frames/lieDown/007.png","ms":50},
        {"file":"frames/lieDown/006.png","ms":50}, {"file":"frames/lieDown/005.png","ms":51}, {"file":"frames/lieDown/004.png","ms":50},
        {"file":"frames/lieDown/003.png","ms":50}, {"file":"frames/lieDown/002.png","ms":50}, {"file":"frames/lieDown/001.png","ms":51},
        {"file":"frames/idle/000.png","ms":50}
      ]
    },
    "watch": {
      "loop": true,
      "frames": [
        {"file":"frames/watch/000.png","ms":67}, {"file":"frames/watch/001.png","ms":66}, {"file":"frames/watch/002.png","ms":67},
        {"file":"frames/watch/003.png","ms":67}, {"file":"frames/watch/004.png","ms":66}, {"file":"frames/watch/005.png","ms":67},
        {"file":"frames/watch/006.png","ms":67}, {"file":"frames/watch/007.png","ms":66}, {"file":"frames/watch/006.png","ms":67},
        {"file":"frames/watch/005.png","ms":67}, {"file":"frames/watch/004.png","ms":66}, {"file":"frames/watch/003.png","ms":67},
        {"file":"frames/watch/002.png","ms":67}, {"file":"frames/watch/001.png","ms":66}, {"file":"frames/watch/000.png","ms":67}
      ]
    },
    "crouch": {
      "loop": true,
      "frames": [
        {"file":"frames/crouch/000.png","ms":60}, {"file":"frames/crouch/001.png","ms":59}, {"file":"frames/crouch/002.png","ms":60},
        {"file":"frames/crouch/003.png","ms":60}, {"file":"frames/crouch/004.png","ms":60}, {"file":"frames/crouch/005.png","ms":59},
        {"file":"frames/crouch/004.png","ms":60}, {"file":"frames/crouch/003.png","ms":60}, {"file":"frames/crouch/002.png","ms":60},
        {"file":"frames/crouch/001.png","ms":59}, {"file":"frames/crouch/000.png","ms":60}
      ]
    },
    "pounce": {
      "loop": false, "next": "idle", "contactFrame": 4,
      "zones": {"paw": { "x": 723, "y": 370, "w": 103, "h": 87}, "head": { "x": 580, "y": 127, "w": 210, "h": 182}},
      "frames": [
        {"file":"frames/pounce/000.png","ms":46}, {"file":"frames/pounce/001.png","ms":46}, {"file":"frames/pounce/002.png","ms":47},
        {"file":"frames/pounce/003.png","ms":46}, {"file":"frames/pounce/004.png","ms":46}, {"file":"frames/pounce/005.png","ms":46},
        {"file":"frames/pounce/006.png","ms":46}, {"file":"frames/pounce/007.png","ms":46}, {"file":"frames/pounce/008.png","ms":47},
        {"file":"frames/pounce/009.png","ms":46}, {"file":"frames/pounce/010.png","ms":46}, {"file":"frames/pounce/011.png","ms":46},
        {"file":"frames/pounce/012.png","ms":46}, {"file":"frames/pounce/013.png","ms":46}, {"file":"frames/pounce/014.png","ms":47},
        {"file":"frames/pounce/015.png","ms":46}, {"file":"frames/pounce/016.png","ms":46}, {"file":"frames/watch/000.png","ms":46}
      ]
    },
    "carry": {
      "loop": true, "restMs": [820, 2150],
      "zones": {"head": { "x": 554, "y": 93, "w": 212, "h": 195}, "paw": { "x": 657, "y": 382, "w": 119, "h": 75}, "mouth": { "x": 662, "y": 238}, "rear": { "x": 163, "y": 243, "w": 205, "h": 154}},
      "frames": [
        {"file":"frames/carry/000.png","ms":134}, {"file":"frames/carry/001.png","ms":134}, {"file":"frames/carry/002.png","ms":134},
        {"file":"frames/carry/003.png","ms":134}, {"file":"frames/carry/004.png","ms":134}, {"file":"frames/carry/005.png","ms":134},
        {"file":"frames/carry/006.png","ms":134}, {"file":"frames/carry/007.png","ms":134}, {"file":"frames/carry/006.png","ms":134},
        {"file":"frames/carry/005.png","ms":134}, {"file":"frames/carry/004.png","ms":134}, {"file":"frames/carry/003.png","ms":134},
        {"file":"frames/carry/002.png","ms":134}, {"file":"frames/carry/001.png","ms":134}, {"file":"frames/carry/000.png","ms":134}
      ]
    }
  }
}
```

</details>

## 附录 B　render_pack.py

<details>
<summary>展开脚本</summary>

```python
# 用法（在素材文件夹里先放好 pet.json）：
#   blender -b cat.blend --python render_pack.py -- D:\cat-pack            渲染还没有的图
#   blender -b cat.blend --python render_pack.py -- D:\cat-pack --only pounce,idle/000 --force
#   blender -b cat.blend --python render_pack.py -- D:\cat-pack --check    检查首尾衔接和画布边缘
import bpy, json, os, sys
import numpy as np

args = sys.argv[sys.argv.index("--") + 1:]
root = os.path.abspath(args[0])
only = set(args[args.index("--only") + 1].split(",")) if "--only" in args else None
pet = json.load(open(os.path.join(root, "pet.json"), encoding="utf-8"))
W, H, BODY = pet["canvasWidth"], pet["canvasHeight"], pet["bodyHeight"]
AX, AY = pet["anchor"]["x"], pet["anchor"]["y"]
sc = bpy.context.scene
start = {m.name: m.frame for m in sc.timeline_markers}      # 标记名 = 动作名，标记处是该动作的第 0 帧
lost = [a for a in pet["actions"] if a != "rollBack" and a not in start]
if lost: sys.exit("缺少时间线标记：" + "、".join(lost))

# ---- 输出设置 ----
r = sc.render
r.resolution_x, r.resolution_y, r.resolution_percentage = W, H, 100
r.pixel_aspect_x = r.pixel_aspect_y = 1
r.film_transparent, r.use_motion_blur, r.use_persistent_data, r.dither_intensity = True, False, True, 0
if hasattr(r.image_settings, "media_type"): r.image_settings.media_type = "IMAGE"
r.image_settings.file_format, r.image_settings.color_mode, r.image_settings.color_depth = "PNG", "RGBA", "8"
r.use_file_extension = r.use_overwrite = True
for p in r.bl_rna.properties.keys():                       # 不把工程路径、日期等写进图片
    if p.startswith("use_stamp"): setattr(r, p, False)
sc.view_settings.view_transform, sc.view_settings.look = "Standard", "None"
if r.engine == "CYCLES": sc.cycles.seed, sc.cycles.use_animated_seed = 0, False

# ---- 相机：方向由美术决定，大小和平移按两个空物体算出来 ----
sc.frame_set(start["idle"])
cam = sc.camera
view = cam.matrix_world.normalized().inverted()
foot = view @ sc.objects["FootAnchor"].matrix_world.translation
ear = view @ sc.objects["EarTip"].matrix_world.translation
cam.data.type, cam.data.sensor_fit = "ORTHO", "HORIZONTAL"
cam.data.ortho_scale = s = (ear.y - foot.y) * W / BODY
cam.data.shift_x = foot.x / s - (AX - W / 2) / W
cam.data.shift_y = foot.y / s + (AY - H / 2) / W
print(f"正交宽度 {s:.4f}，平移 {cam.data.shift_x:.4f} {cam.data.shift_y:.4f}")

def shoot(action, i, path):
    sc.frame_set(start[action] + i)
    r.filepath = path
    bpy.ops.render.render(write_still=True)

def alpha_and_color(path):
    im = bpy.data.images.load(path)
    a = np.empty(W * H * 4, np.float32); im.pixels.foreach_get(a); bpy.data.images.remove(im)
    a = a.reshape(H, W, 4)[::-1]; return a[..., 3], a[..., :3] * a[..., 3:]

files = sorted({f["file"] for a in pet["actions"].values() for f in a["frames"]})
def split(f): _, a, n = f.split("/"); return a, int(n[:-4])

if "--check" in args:
    gone = [f for f in files if not os.path.exists(os.path.join(root, f))]
    if gone: sys.exit(f"还缺 {len(gone)} 张：" + "、".join(gone[:10]))
    bad = 0
    for f in files:
        al, _ = alpha_and_color(os.path.join(root, f))
        if max(al[:8].max(), al[-8:].max(), al[:, :8].max(), al[:, -8:].max()) > 0: print("碰到画布边缘：", f); bad += 1
    tmp = os.path.join(bpy.app.tempdir, "edge.png")
    for a, act in pet["actions"].items():               # 首尾借用别的动作的图时，时间线上的姿势必须与那张图一致
        fr = act["frames"]
        for i in (0, len(fr) - 1):
            if a == "rollBack" or act["loop"] and i or split(fr[i]["file"]) == (a, i): continue
            shoot(a, i, tmp); x, y = alpha_and_color(tmp), alpha_and_color(os.path.join(root, fr[i]["file"]))
            d = max(np.abs(x[0] - y[0]).mean(), np.abs(x[1] - y[1]).mean()) * 255
            if d > 1: print(f"衔接不一致：{a} 第 {i} 帧与 {fr[i]['file']} 平均相差 {d:.1f}/255"); bad += 1
    print("检查完成，问题", bad, "处"); sys.exit(1 if bad else 0)

todo = [f for f in files if (not only or split(f)[0] in only or f[7:-4] in only) and ("--force" in args or not os.path.exists(os.path.join(root, f)))]
for k, f in enumerate(todo, 1):
    shoot(*split(f), os.path.join(root, f)); print(f"[{k}/{len(todo)}] {f}")
```

</details>
