# Charon

> **Silent Windows desktop ferry for text, images, and files.**  
> Windows 桌面暗黑极简全能悬浮中转站 —— 融合「强化版可编辑剪贴板」与「原生文件/图片临时暂存架」。

[![.NET 9](https://img.shields.io/badge/.NET-9.0%20Windows-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?style=flat-square)](#)
[![License: MIT](https://img.shields.io/badge/License-MIT-C9A657?style=flat-square)](LICENSE)

---

## 简介

**Charon（卡戎）** 取意古希腊神话中的「冥河摆渡人」，致力于解决多窗口、跨应用办公时频繁切窗拖拽、剪贴板无法二次编辑、临时文件散落桌面等痛点。

整体采用**现代暗黑扁平极简设计**，搭配克制的**拉丝暗金边框**与几何渡舟星芒徽章：未展开时静默化作一枚悬浮球或紧贴屏边的黑曜石金丝细条，需要时一触即发，纯本地离线运行，零云端上传。

## 核心特性

### 悬浮球与无感贴边交互
* **自由拖动与贴边收细线**：支持在单屏或多屏任意摆放；拖近屏幕左/右/上物理外边缘（自动避开双屏拼接缝）松手即吸附，闲置后平滑收为紧贴屏边的黑曜石窄条 + 渐变拉丝金细丝。
* **0 延迟拖拽呼出**：拖住外部文件、图片或文本触碰悬浮球/边缘细条，0 延迟直接弹出面板并高亮投放区；也支持快速直接松手在悬浮球上暂存。
* **丝滑过渡与防打扰**：悬浮球与圆角主面板之间具备平滑缩放/淡入过渡；未开启图钉锁定时点击外部自动收起，编辑文本或锁定图钉时常驻不打断。
* **极低资源占用**：基于原生 WPF (.NET 9)，悬浮球静默态私有内存约 **9–14 MB**，CPU 占用接近 **0%**；支持 PerMonitorV2 多高分屏适配与开机静默自启。

### 强化文本中转（可编辑剪贴板）
* 支持窗口内 `Ctrl+V` 粘贴、外部选中文字拖入或点击 `+ 新建` 录入文本卡片。
* 单击正文即可就地多行编辑，停止输入 500ms 或失焦自动原子化保存。
* 内置一键 **纯文本**（清除隐形控制符/BOM/特殊空格）与 **去空行**（清理冗余空行与首尾空格）小工具。
* 一键复制 / 双击标题栏复制，或直接按住卡片拖入任意第三方软件输入框。

### 原生文件与图片暂存架
* 支持拖入单个或多个文件、文件夹，以及粘贴系统截图（自动存为本地 PNG 并展示高清缩略图与分辨率，双击可大图预览）。
* 严格调用 Windows 原生 **`CF_HDROP` (`DoDragDrop` + `DROPEFFECT_COPY`)** 协议拖出，无缝兼容资源管理器、微信、QQ、飞书、钉钉、邮箱及浏览器文件上传框，且默认复制保留副本不丢失（支持 `Ctrl`/`Shift` 多选批量拖出与复制）。
* **分级本地缓存策略**：
  * 小于阈值（默认 `100 MB`，可在设置中调整）的文件与截图拷贝至 `%LocalAppData%\Charon\Cache\`，原文件移动/删除后仍可正常摆渡；
  * 大于等于阈值的大文件/文件夹仅存路径引用（标记 `快捷引用`），删除记录时**绝不触碰用户源文件**。
* **防误删与清理**：卡片级删除、`Delete` 批量删除、一键清空普通项（保留置顶常用区）、置顶项二次确认、删除后 **3 秒底部撤销条**、启动自动清理孤立缓存。

---

## 快捷操作一览

| 操作 / 快捷键 | 说明 |
| :--- | :--- |
| `Alt + Space`（可在设置自定义） | 全局呼出 / 收起主面板 |
| 单击悬浮球 / 边缘细条 | 在附近智能展开主面板 |
| 按住悬浮球拖动（≥ 5px） | 自由移动；靠近物理外边缘自动吸附并收为细条 |
| 拖文件至悬浮球 / 主面板 | 0 延迟展开并暂存文件、文件夹、图片或文本 |
| `Ctrl + V`（非编辑态） | 将剪贴板文本、截图或文件直接暂存为卡片 |
| `Ctrl + C` / `Delete` | 复制 / 删除当前选中的一张或多张卡片 |
| `Ctrl + F` | 聚焦搜索框按正文或文件名即时筛选 |
| `Ctrl + Z` | 删除后 3 秒内快速撤销 |
| `Esc` | 依次清空搜索 → 退出文本编辑 → 收起为悬浮球 |

---

## 快速开始

### 环境要求
* Windows 10 (1903+) 或 Windows 11
* [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

### 构建、测试与运行

```powershell
# 克隆仓库
git clone https://github.com/Viola-ZYC/Charon.git
cd Charon

# 编译 Release 版本
dotnet build Charon.sln -c Release

# 运行单元测试
dotnet test Charon.sln -c Release --no-build

# 启动应用
dotnet run --project src/Charon.App -c Release
```

编译后的可执行文件位于：`src/Charon.App/bin/Release/net9.0-windows/Charon.exe`

---

## 项目结构

```text
Charon/
├── Charon.sln
├── windows_prd.md                     # 产品需求文档 (PRD)
├── src/
│   ├── Charon.Core/                   # 领域模型、多屏吸附算法、原子存储与缓存管理、文本工具
│   └── Charon.App/                    # WPF 原生桌面端、暗黑扁平主题、悬浮球、Win32 互操作
└── tests/
    └── Charon.Tests/                  # xUnit 单元测试
```

---

## 隐私与安全

* **100% 本地离线运行**：无遥测、无强制联网、不上传任何剪贴板文本或文件数据。
* 默认数据路径：`%LocalAppData%\Charon\`（可在设置面板自定义存储目录）。

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
