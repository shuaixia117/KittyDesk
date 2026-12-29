# 构建与发布

## 在 Windows 上

1. 安装 [.NET 10 SDK（x64）](https://dotnet.microsoft.com/download/dotnet/10.0)。
2. 双击仓库根目录的 `build.cmd`。首次需要联网下载 NuGet 包。

脚本会检查 SDK、运行测试，再生成两份结果：

- `dist\KittyDesk\KittyDesk.exe`，可以直接运行。
- `dist\KittyDesk-win-x64.zip`，发给别人用这个。

发布目录自带 .NET 运行时（在 `runtime` 子目录），对方不用安装任何东西。

## 做成礼物

把 `config/profile.example.json` 复制为 `config/profile.json`，填好猫名、昵称、署名和信。这个文件已被 `.gitignore` 忽略，不会进仓库。然后运行：

```bat
build.cmd -p:GiftProfile="%CD%\config\profile.json"
```

信要让她看到，需要把内容写进 `letters`，并把 `lettersEnabled` 改为 `true`。`letterExamples` 只是写法参考。

有处理好的真猫素材时，再加上素材目录（里面要有 `pet.json`）：

```bat
build.cmd -p:GiftProfile="%CD%\config\profile.json" -p:GiftPet="D:\cat-frames"
```

只会打包 `pet.json` 和 PNG，目录里的其他文件不会带走。所以请只放成品帧，不要放原片 PNG。

配置只在对方第一次启动时读取。她之后的修改优先，升级也不会覆盖。

## 在 Linux 或 macOS 上

```bash
dotnet test tests/KittyDesk.Tests -c Release
```

```bash
dotnet publish src/KittyDesk.App -c Release
```

结果与 Windows 上一致。需要含 Windows Desktop 组件的微软官方 SDK，部分 Linux 发行版自行编译的 SDK 不含它。

素材工具的导出测试需要 Node.js 和 Playwright，会在浏览器里真实导出一次，并更新 C# 测试使用的样例包：

```bash
node tools/pet-studio/test_export.cjs tools/pet-studio/KittyDesk-2.5D.html tests/KittyDesk.Tests/fixtures/studio-export.zip
```

要用自己电脑上的完整素材包跑同样的导入检查，先把 `KITTY_PACK` 设为含 `pet.json` 的文件夹。只读取，不复制进仓库：

```bat
set KITTY_PACK=D:\cat-pack
dotnet test tests\KittyDesk.Tests -c Release
```

动作还不全的原型包用另一个变量 `KITTY_PROTOTYPE`，用法相同。它只检查能否导入、播放和回到待机，不能代替上面的完整检查。

真实的多方向包用 `KITTY_DIANDIAN_MULTI`，指向最外层带 `views` 的文件夹。它核对安装副本、帧序和帧长、借用与回退，数字按当前这份包写，换包时改 `LocalMultiPackTests.cs`。方向各自的子文件夹是普通包，要单独查时用 `KITTY_PROTOTYPE`。

把走动的原始帧并进四方向包（需要 Python、Pillow 和 numpy），再检查结果：

```bat
python tools\roam-pack\convert.py --base D:\four-views --source D:\roam-frames --out D:\roam-pack
set KITTY_DIANDIAN_ROAM=D:\roam-pack
dotnet test tests\KittyDesk.Tests -c Release
```

四个方向都能起身和趴下的包用另一个变量 `KITTY_DIANDIAN_FOUR`，指向素材自带脚本的输出文件夹，数字写在 `LocalFourWayPackTests.cs`。它和上面那份“正面、背面只能路过”的旧包分开检查，两个变量可以同时设：

```bat
set KITTY_DIANDIAN_FOUR=D:\four-way-pack
dotnet test tests\KittyDesk.Tests -c Release
```

要得到一份会自己走动的多方向几何体示例包，把 `KITTY_VIEW_DEMO` 设为一个新文件夹，再在设置里导入它。这个变量是写入位置，不要指向真实素材：

```bat
set KITTY_VIEW_DEMO=D:\view-demo
dotnet test tests\KittyDesk.Tests -c Release --filter DemoPack
```

## 测试用的启动参数

| 参数 | 作用 |
| --- | --- |
| `--data-dir 路径` | 使用另一份数据，不碰正式数据 |
| `--test-time "2026-03-02 22:29"` | 从指定时刻开始走时，用来测提醒和次日便签 |
| `--do Capture` | 让已在运行的小猫执行命令，可选 `Show` `Capture` `Translate` `Meeting` `Settings` `Play` `Exit` |

## 目录

| 位置 | 内容 |
| --- | --- |
| `src/KittyDesk.Core` | 提醒、便签、术语、翻译协议、手势、球、坐标换算，不依赖 Windows |
| `src/KittyDesk.App` | WPF 界面和 Windows 接口 |
| `tests/KittyDesk.Tests` | 自动化测试 |
| `assets/pets/placeholder` | 占位猫的帧和动作清单 |
| `tools/placeholder-cat` | 绘制占位猫的脚本 |
| `tools/pet-preview` | 离线预览素材包和检查清单的工具 |
| `tools/pet-studio` | 素材工具（单个网页）和它的导出测试 |
| `third_party` | 英文识别数据、VC++ 运行库和许可证 |
