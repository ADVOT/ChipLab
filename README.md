# ChipLab · 计算机组成实验室

从一条 MIPS 指令出发，沿数据通路追到 Logisim 电路，再定位到 SKY130 版图中的连线和晶体管。支持单周期和五级流水线、Cache 与主存实验。

**Windows x64** · **离线桌面版** · `0b67d76fa0c8` · [许可范围](./LICENSE) · [第三方材料](./THIRD_PARTY_NOTICES.md)

![五级基础核的前递实验。C8 的两个操作数都是 21，写回尚未发生](docs/c8.png)

## 运行

1. 下载本版的 `ChipLab-0b67d76fa0c8-win-x64.zip`（984.61 MiB），完整解压。双击 `桌面版\ChipLab.exe`。运行库已包含在压缩包内。
2. 第一次选择「不熟悉，带我练习」，点「先认按钮」。平时按 `?` 查看各个控件的用途。按 `Esc` 退出讲解后即可直接操作。`F1` 打开新手教程，`Shift+F1` 打开操作手册。
3. 运行时保留整个「桌面版」目录。`Silicon/mx1.rc` 和 `Silicon/mx5.rc` 是运行数据。查看原始课件以及通过 `F7` 打开外部 GDS、DEF、完整验证报告，需要另有对应的本地资料。

## 看 21 是怎样变成 42 的

选择「五级流水线 → 基础核」，载入「写入、命中与回读」。按 `Ctrl+L`，打开「模块图 → 前递 → 找 MUX」。在教学模式从 C1 按七次 `F10` 到 C8，查看 EX #5 的两路输入。这时加法器已经算出 42，寄存器 `$t2` 仍为 0。

换成逐沿操作时，观察点可以停在 IF。点击图上提示中的 EX #5 就能回到接收方，保留时钟和镜头。还可以试试 [B 路有 3，为什么 ALU 算出 7](docs/前递实验.md) 以及 [其他汇编程序](examples/)。

## 项目内容

| 目录 | 用途 |
| --- | --- |
| [Native/Desktop](Native/Desktop/) | WPF 桌面界面、四层联动、逻辑图、引导与回放 |
| [Native/Engine](Native/Engine/) · [Native/Course](Native/Course/) | 指令、时钟、存储、异常和教学实验 |
| [Native/Layout](Native/Layout/) · [Native/Renderer](Native/Renderer/) | 物理索引、器件查询与三维绘制 |
| [Native/Models](Native/Models/) · [Native/Logisim](Native/Logisim/) | 本版使用的电路和转换工具 |
| [ASIC/src](ASIC/src/) · [ASIC/benches](ASIC/benches/) · [ASIC/tools](ASIC/tools/) | 硬件描述、测试输入和设计工具 |
| [Native/Checks](Native/Checks/) · [tools](tools/) | 电路导出、工程检查、课程数据与模型生成工具 |

课程图与综合实例可能存在一对多或多对一关系。依赖路径、信号翻转和晶体管导通状态各有独立含义。三维材料和局部器件计算有各自的近似范围。本项目没有完成实硅测试。

## 从源码构建

需要 Windows x64、.NET 10 SDK、PowerShell 7.2 以上和带 `py` 启动器的 Python 3.10 以上。本版使用 .NET SDK 10.0.301。将同版桌面 ZIP 放在源码根目录旁，在含 `Build-Desktop.ps1` 的目录执行下列命令。

```powershell
pwsh -NoProfile -File .\Build-Desktop.ps1 -DesktopZip "..\ChipLab-0b67d76fa0c8-win-x64.zip" -Check
```

首次还原需要取得对应 Windows 运行库包。NuGet 缓存齐全时，可加 `-Offline`。脚本比对 [桌面 ZIP 摘要](verification/release-prep/desktop-zip.sha256) 和 [运行文件清单](verification/desktop-win-x64.json)，补入同版模型、物理索引和原生绘图库，再编译四个托管项目。发现已经修改的同名数据会停止，避免覆盖。输出为 `Native\Desktop\bin\Release\net10.0-windows\win-x64\ChipLab.exe`。

`-Check` 使用新程序复测前递。日志在 `local-checks`。完整的[桌面包操作复核](docs/前递实验.md#复核配套发行包)覆盖首课以及石墨、图纸两种主题的宽窄窗口。可独立查看 [C++ 绘图库源码](Native/Renderer/die.cpp) 和 [MinGW 构建脚本](Native/Renderer/Build-Renderer.ps1)。

### 验证边界

- 课程 Logisim 2.7.1 的三张五级基础核电路对照覆盖 18 拍，每拍 35 个字段，差异为 0。
- 桌面程序的前递检查覆盖 4 组、200 项。源码复建的运行文件可按清单逐一核对。
- 桌面构建复用已有的版图和仿真数据。重新生成电路、物理设计、完整工程测试以及课程索引还需单独配置 Logisim、工艺工具链和相应输入。仓库不含完整 PDK、课程讲义或 ASIC 运行目录。

## 许可

项目采用源码公开、限制商业使用的方式分发。有权授权的原创软件、脚本及硬件描述代码采用 [PolyForm Noncommercial 1.0.0](LICENSES/PolyForm-Noncommercial-1.0.0.txt)。原创讲解、插图和三维美术作品采用 [CC BY-NC 4.0](LICENSES/CC-BY-NC-4.0.txt)。

分发时请保留 [许可及署名要求](LICENSE) 和 [第三方声明](THIRD_PARTY_NOTICES.md)。课程提供的电路底版、工艺库与外部组件按各自适用条款处理。
