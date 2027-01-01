# ChipLab 第三方材料与许可范围

这份说明适用于 ChipLab 同版的源码和 Windows 桌面包。[项目许可](./LICENSE)只覆盖项目有权授权的原创部分。原有权利声明及第三方条款继续适用。

## 课程电路与教学内容

- `Native/Models` 和桌面版 `Models` 中的 `CPU-rfinal(back_up).circ` 与 `Cache-LRU-课下底版.circ` 是本版使用的电路输入。对课程提供的底版、原有电路和图形，项目未另行授予第三方权利。引用、重新分发和修改须有相应依据。
- 课程标题、页码、实验编号和电路标识用于对应教学内容。引用外部电路的矢量图、截图、连接表及相关派生数据中的原有内容同样保留各自权利。项目原创讲解和配图的许可见 [CC BY-NC 4.0](./LICENSES/CC-BY-NC-4.0.txt)。
- Logisim 用作课程电路编辑及交叉检查工具。此发行包不包含 Logisim 的 JAR。

## 工艺与硬件

设计使用 [SkyWater SKY130 PDK](https://github.com/google/skywater-pdk) 及下列库。上游公开仓库的许可证副本见 [Apache License 2.0](./LICENSES/SKY130-LICENSE.txt)。

| 上游组件 | 对应内容 |
| --- | --- |
| [sky130_fd_sc_hd](https://github.com/google/skywater-pdk-libs-sky130_fd_sc_hd) | 标准单元 |
| [sky130_fd_pr](https://github.com/google/skywater-pdk-libs-sky130_fd_pr) | 基础器件 |
| [sky130_fd_io](https://github.com/google/skywater-pdk-libs-sky130_fd_io) | I/O 单元 |

项目对物理设计结果进行了提取、建立索引、压缩和可视化。`Silicon` 和 `Evidence` 中的相关材料用于复核本设计，未随附完整 PDK。这份上游声明不替代所用工艺发行版和各文件的具体条款。所用工具、工艺库、商标和第三方数据均不因项目许可而改变授权。

## 桌面运行库

Windows x64 发行包随附 Microsoft.NETCore.App 与 Microsoft.WindowsDesktop.App 的运行时组件。相应许可及第三方声明随桌面 ZIP 保存在 `notices`，分发时请一并保留。界面使用本机可用的系统字体。

## 署名

引用项目原创材料时可使用「ChipLab · 计算机组成实验室」，并标明所用版本、来源、适用许可及改动。原始作者或其他权利人另有署名要求的，保留对应说明。
