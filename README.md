# COOL — SolidWorks 2021+ 加工件智能出图 & 全项目 BOM 检索插件

[![Version](https://img.shields.io/badge/version-v2.0-2563eb.svg)](CHANGELOG.md)
[![Platform](https://img.shields.io/badge/SolidWorks-2021%2B%20x64-183661.svg)](#编译与安装)
[![License](https://img.shields.io/badge/license-MIT-16a34a.svg)](LICENSE)

**COOL** 是一款免费开源的 **SolidWorks 原生 64 位 C# COM 插件**，内嵌在 SolidWorks 右侧任务窗格（TaskPane）与顶部 `COOL` 命令栏中，专为自动化设备 / 非标机械 / 教学教具设计打造，一站式解决 **“加工件批量自动出图”** 与 **“全项目螺栓/标准件分类检索导出 Excel”** 两大高频痛点。

---

## 核心功能一览

### 一、加工件出图（Tab 1）
* **一键扫描当前总装 / 文件夹（`.SLDPRT` / `.STEP` / `.STP`）**：
  * 自动识别并分色归类：**钣金加工件**、**机加加工件**、**型材焊件**、**外部导入(待确认)**、**标准外购件**。
  * **只扫描可见件**：自动跳过隐藏/压缩零件及隐藏子装配，并按需自动还原大型装配体模式下处于**轻化（蓝色羽毛）**状态的可见子装配。
  * **点击表格行即在 3D 视口高亮对应零件**，支持双击直接修改数量、材质与表面处理。
* **常用材质 & 表面处理下拉预设**：
  * 内置 15 种常见 CNC/钣金材质（`6061-T6 铝合金`、`7075-T6`、`45钢`、`SPCC`、`304 不锈钢`、`POM` 等）和 14 种常用表面工艺（`机加工本色，去毛刺，Ra1.6`、`本色阳极氧化`、`静电喷塑(RAL7035浅灰)` 等），支持不同零件分组填入。
* **全自动出图与工整国标标注**：
  * **钣金 1:1 展开 DXF**（按 `材质_板厚` 自动分目录，可选含折弯线）+ 工程图第 2 页展开图与折弯注释。
  * **机加件 3D STEP** + **工程图 `.SLDDRW` / `.PDF`(全页) / `.DWG`**。
  * **工整国标标注引擎**：自动优化图幅比例、保留国标左装订边距、原生异型孔标注自动防重叠避让、水平折线引出标注（防跨件长引线、防交叉、防穿字、去尾随零）、支持**三视图默认透视（显示隐藏线）**与真·带边线上色 3D 轴测图。
  * **直发加工厂清单**：自动输出精简版 **`加工件清单_发加工厂.csv`**（仅含序号、零件名称、工艺类型、数量、材质、表面处理、板厚、外形尺寸、备注）。

### 二、全项目 BOM 检索 & 分类 Excel 导出（Tab 2）
* **一键检索整机全部物料**，自动归入 **8 大分类**：
  1. `紧固件(螺栓/螺钉/螺母/垫片)`
  2. `钣金加工件`
  3. `机加加工件`
  4. `型材与外框结构`
  5. `气动与液压元件`
  6. `传动与机械标准件`
  7. `电气与传感元件`
  8. `其他外购/导入件`
* **螺栓/紧固件专项解析**：
  * 自动提取 **类型**（内六角圆柱头/沉头/盘头/外六角/紧定/螺母/平垫/弹垫/定位销）、**国标/型号**（`GB/T 70.1` 等）、**螺纹规格 (`M2`~`M36`)**、**长度 (`mm`)**、**精确颗数**及**所属子装配用量分布**；支持 Toolbox 配置名、自定义属性、米思米编码及 3D 外形尺寸反推。
  * 支持即时关键字搜索（如输入 `M5`、`20`、`气缸`、`PLC`）与 `只看螺栓/紧固件` 快捷筛选。
* **原生多表 `.xlsx` Excel 导出**（零外部依赖，兼容 Office / WPS）：
  * **全项目分类 Excel**：自动生成 **8 个带冻结表头、筛选器、自动列宽与 `SUM` 公式的分表**（含 `项目总览汇总`、`紧固件明细`、`紧固件按M规格汇总`、`加工件清单`、`气动与传动标准件`、`电气与传感元件`、`型材与外框结构`、`全项目总BOM明细`）。
  * **紧固件采购专用 Excel**：含需求颗数、自动 `+10%` 建议采购余量及按 `M` 规格汇总统计表。

---

## 目录结构

```text
COOL_SW_Addin/
├── src/
│   ├── AssemblyInfo.cs             # 程序集元数据
│   ├── Models.cs                   # 零件/扫描/导出选项数据模型
│   ├── CoolAddin.cs                # SolidWorks ISwAddin COM 入口与命令栏注册
│   ├── CoolTaskPaneControl.cs      # 右侧任务窗格双标签 WinForms 界面
│   ├── ScannerEngine.cs            # 总装/文件夹智能扫描与加工件分类引擎
│   ├── DrawingAndExportEngine.cs   # 工程图自动排版、国标标注、DXF/STEP/PDF/DWG 导出
│   ├── ProjectBomEngine.cs         # 全项目 8 类 BOM 检索与紧固件规格/长度解析引擎
│   └── XlsxExporter.cs             # 零依赖原生 OpenXML (.xlsx) 多表 Excel 导出器
├── bin/
│   └── icons/                      # TaskPane 与 CommandManager 高清图标资源
├── build.ps1                       # 一键 x64 编译脚本（仅需 Windows 自带 .NET 4.x，免装 VS）
├── 安装COOL插件(右键管理员运行).bat  # 一键注册插件到 SolidWorks
├── 卸载COOL插件(右键管理员运行).bat  # 一键卸载插件
├── 双击更新COOL(先关SW).bat         # 热更新部署辅助脚本
├── 插件使用说明.md                  # 详细操作手册
├── CHANGELOG.md                    # 版本迭代日志
└── LICENSE                         # MIT 开源协议
```

---

## 编译与安装（无需安装 Visual Studio）

> 环境要求：Windows 10/11 64 位 + SolidWorks 2021 及以上版本（自带 .NET Framework 4.x）。

### 1. 一键编译
在 PowerShell 中进入项目目录运行：
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
脚本会自动寻找本机 SolidWorks 安装目录中的 `SolidWorks.Interop.{sldworks,swconst,swpublished}.dll`，使用系统自带的 64 位 `csc.exe` 编译生成 `bin\COOL.dll`。

### 2. 一键安装到 SolidWorks
1. 关闭 SolidWorks；
2. 右键点击 **`安装COOL插件(右键管理员运行).bat`** → 选择 **`以管理员身份运行`**；
3. 看到 `[成功]` 提示后重新打开 SolidWorks，在右侧任务窗格即可看到蓝色 **`C`** 图标（`COOL`），顶部命令栏出现 **`COOL`** 标签。

### 3. 卸载
关闭 SolidWorks 后，右键 **`卸载COOL插件(右键管理员运行).bat`** → **`以管理员身份运行`**。

---

## 开源协议
本项目基于 [MIT License](LICENSE) 开源，可自由用于个人及企业内部研发生产。
