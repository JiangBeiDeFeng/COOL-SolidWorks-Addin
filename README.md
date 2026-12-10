# COOL — SolidWorks 2021+ 加工件智能出图 & 全项目 BOM 检索插件

[![Version](https://img.shields.io/badge/version-v2.0-2563eb.svg)](CHANGELOG.md)
[![Platform](https://img.shields.io/badge/SolidWorks-2021%2B%20x64-183661.svg)](#快速安装)
[![License](https://img.shields.io/badge/license-MIT-16a34a.svg)](LICENSE)

**COOL** 是一款免费开源的 **SolidWorks 原生 64 位 C# COM 插件**，内嵌在 SolidWorks 右侧任务窗格（TaskPane）与顶部 `COOL` 命令栏中，一站式解决 **“加工件批量自动出图”** 与 **“全项目螺栓/标准件分类检索导出 Excel”** 两大高频痛点。

---

## 核心功能

### 1. 加工件出图（Tab 1）
* **一键扫描总装 / 文件夹（`.SLDPRT` / `.STEP` / `.STP`）**：
  * 自动分色归类：钣金加工件、机加加工件、型材焊件、外部导入(待确认)、标准外购件。
  * **只扫描可见件**：自动跳过隐藏/压缩零件与子装配，按需自动还原大型装配体模式下轻化（蓝色羽毛）的可见子装配。
  * **点击表格行即在 3D 视口高亮定位**，支持双击直接修改数量、材质与表面处理。
* **常用材质 & 表面处理下拉预设**：内置 15 种常见 CNC/钣金材质和 14 种常用表面工艺，支持分零件批量填入。
* **全自动出图与工整国标标注**：
  * **钣金 1:1 展开 DXF**（按 `材质_板厚` 自动分目录，含折弯线）+ 工程图第 2 页展开图与折弯注释。
  * **机加 3D STEP** + **工程图 `.SLDDRW` / `.PDF`(全页) / `.DWG`**。
  * **工整国标标注**：水平折线引出、防跨件长引线、防交叉穿字、原生异型孔避让、去尾随零，支持**三视图隐藏线透视**与实体着色轴测图。
  * **直发加工厂清单**：自动输出精简版 **`加工件清单_发加工厂.csv`**（仅含序号、零件名称、工艺类型、数量、材质、表面处理、板厚、外形尺寸、备注）。

### 2. 全项目 BOM 检索 & 分类 Excel 导出（Tab 2）
* **8 大工程分类自动汇总**：紧固件、钣金加工件、机加加工件、型材与外框结构、气动与液压元件、传动与机械标准件、电气与传感元件、其他外购/导入件，并统计各子装配用量分布。
* **螺栓/紧固件专项解析**：自动提取类型（内六角/沉头/盘头/外六角/紧定/螺母/平垫/弹垫/定位销）、国标/型号、螺纹规格 (`M2`~`M36`)、长度 (`mm`) 与总颗数（支持 Toolbox 配置、属性、米思米编码及 3D 包络外形反推），支持关键字即时过滤。
* **原生零依赖多表 `.xlsx` 导出**（Office / WPS 通用，带冻结表头、筛选下拉、自动列宽和 `SUM` 公式）：
  * **全项目分类 Excel（8 分表）**：项目总览汇总、紧固件明细、紧固件按 M 规格汇总、加工件清单、气动与传动标准件、电气与传感元件、型材与外框结构、全项目总 BOM 明细。
  * **紧固件采购 Excel（2 分表）**：需求颗数 + 自动 `+10%` 建议余量 + 按 M 规格统计表。

---

## 目录结构

```text
COOL-SolidWorks-Addin/
├── assets/
│   └── icons/          # 插件界面与命令栏图标资源
├── scripts/
│   ├── build.ps1       # 一键 x64 编译脚本（免装 Visual Studio）
│   ├── install.bat     # 安装 / 更新插件（双击自动提权）
│   └── uninstall.bat   # 卸载插件（双击自动提权）
├── src/
│   ├── AssemblyInfo.cs
│   ├── CoolAddin.cs              # SolidWorks ISwAddin COM 入口
│   ├── CoolTaskPaneControl.cs    # 右侧双标签 WinForms 面板
│   ├── DrawingAndExportEngine.cs # 工程图排版、国标标注与批量导出引擎
│   ├── Models.cs                 # 核心数据模型
│   ├── ProjectBomEngine.cs       # 全项目 8 类 BOM 与紧固件规格解析引擎
│   ├── ScannerEngine.cs          # 总装/文件夹扫描与加工件识别引擎
│   └── XlsxExporter.cs           # 零依赖原生 OpenXML (.xlsx) 导出器
├── CHANGELOG.md
├── LICENSE
└── README.md
```

---

## 快速安装

> 环境要求：Windows 10/11 64 位 + SolidWorks 2021 及以上版本。

### 方式 A：直接下载安装包（推荐）
1. 前往 [Releases](https://github.com/JiangBeiDeFeng/COOL-SolidWorks-Addin/releases) 下载最新版 `COOL-SolidWorks-Addin-v2.0-win64.zip` 并解压到固定目录；
2. 关闭 SolidWorks，双击运行 **`scripts\install.bat`**（会自动请求管理员权限）；
3. 重新打开 SolidWorks，右侧任务窗格出现蓝色 **`C`** 图标（`COOL`），顶部出现 **`COOL`** 工具栏。

### 方式 B：从源码一键编译（无需 Visual Studio）
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```
编译完成后双击 **`scripts\install.bat`** 注册即可。

### 卸载
关闭 SolidWorks，双击运行 **`scripts\uninstall.bat`** 即可彻底清理注册表项。

---

## 开源协议
本项目基于 [MIT License](LICENSE) 开源。
