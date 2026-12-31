# 键迹 · KeyTrace for Windows

[English](README.md) · [下载 Windows x64](https://github.com/qhqj/KeyTraceWin/releases/latest) · [**macOS 原版**](https://github.com/qhqj/KeyTrace/blob/main/README.zh-CN.md) · [隐私说明](PRIVACY.md) · [测试记录](docs/TESTING.md)

键迹是常驻 Windows 系统托盘的离线键盘与鼠标统计工具。你可以查某一天最常用的键、比较两段时间的输入习惯，或把年度报告导出为长图和 PDF。Windows 版使用 C#、WPF、Windows Raw Input 和本地 SQLite，沿用 [macOS 原版](https://github.com/qhqj/KeyTrace) 的布局与小时统计格式。

![简体中文概览，ANSI 104 键盘，示例统计](docs/images/overview-zh.png)

## 第一次使用

1. 在 [发布页](https://github.com/qhqj/KeyTraceWin/releases) 下载 `KeyTrace-1.0.0-win-x64.zip` 和 `SHA256SUMS`。完整解压后打开 **KeyTrace.exe**。随包包含运行库，无需安装 .NET，也无需管理员权限。当前包没有代码签名，请保留 Windows 的安全保护。
2. **默认不统计。** 点击「查看示例」即可浏览演示数据。截图全部来自程序的示例模式，演示数字不会写进个人历史。
3. 开始使用时，退出示例，点击「启用统计」，阅读说明后选择「同意并启用」。授权后关闭窗口会收起到托盘。左键看今日概况，右键可以暂停、恢复、打开设置或退出。
4. **敏感操作前请先暂停。** Windows 密码框里的按键也可能计入频次，数据库和导出文件未额外加密。

在下载目录运行下面的 PowerShell 命令，可将结果与 `SHA256SUMS` 中的值对比。

```powershell
Get-FileHash .\KeyTrace-1.0.0-win-x64.zip -Algorithm SHA256
```

## 按自己正在用的键盘定布局

1. 在「设备管理」选一份外形最接近的布局。默认 ANSI 104，另有 AKKO Air 01、TKL、60%、65%、75%、96%、ANSI 108、Magic Keyboard、MacBook、Apple ISO 和 JIS。
2. 打开 **「按实物核对」**。直接按实体键可看对应位置。若位置不对，先点击屏幕上的目标键帽，再按对应的实体键。已有映射会互换。点击「另存并使用」保留新布局。核对期间暂停日常统计，只有核对窗口获得焦点时才处理按键。
3. 在「设备管理」点键帽可改文字、键码、坐标、宽高和指法。修改仅影响展示，不修改 Windows 键位。可通过 JSON 导入导出布局。
4. 使用多把键盘时，打开「按设备型号分组」并为每组选择布局。可识别的厂商和产品编号只能帮助分组，同型号或共享接收器的设备可能合并。Windows 无法仅凭设备编号确定所有实体键的位置和大小。部分 Fn 层、固件灯光键不会发送可识别的信号。

![设备管理与实物核对入口](docs/images/devices.png)

## 功能

| 页面 | 可以查看或操作的内容 |
| --- | --- |
| 概览 | 实时会话、今日、昨日、最近 7 天或 30 天、本周、本月、本年、全部时间和自定义区间。热力图支持双字符、次数、占比、单键历史和 3 倍 PNG。 |
| 键盘 | 高频、低频、未使用键，空格和退格占比，按住时长、活跃平均和峰值 KPM、最长连续输入、指法估计和单独的重复次数。 |
| 鼠标 | 五键分布、双击与拖拽估计、滚轮、相对位移和 DPI 校准。 |
| 快捷键 | 默认关闭。可选择包含 Ctrl、Alt 或 Win 的明确组合，只统计精确匹配。 |
| 历史趋势 | 对比上一等长时段、每日按键与点击、小时分布、星期分布、可点选的年度日历。 |
| 设备管理 | 可选设备分组、逐组布局、键帽编辑、实物核对和 JSON 导入导出。 |
| 年度报告 | 年度总量、十个常用按键、最忙日期、峰值时段、连续天数、左右手、热力图，支持长图和单页 PDF。 |
| 设置 | 语言、主题、配色、热力刻度、登录启动、空闲阈值、保存周期、保留期限、备份、恢复和删除。 |

![最近 30 天的历史趋势与活动日历](docs/images/trends.png)

## 数据与迁移

数据保存在 `%LOCALAPPDATA%\KeyTrace`。应用离线运行，无需账号，不保存输入正文、顺序、单次时间戳、剪贴板、窗口标题或移动轨迹。小时汇总仍可能透露使用习惯。详细边界及移除方式见[隐私说明](PRIVACY.md)。

JSON 备份覆盖所有日期与设备。恢复前先校验，随后暂停统计并以事务替换现有数据。自定义布局需要单独导出。CSV 每行一个指标，`all` 已包含设备组数据，请勿重复相加。

Windows 版可读取 macOS v1 统计格式。Windows 相对移动量存放在 `rawDistance`，来自 macOS 的点数保留在 `distance`。旧版 macOS 再导出时可能丢失扩展字段。跨平台验证使用合成样本，建议保留原始备份。

## 从源码构建

使用 Windows x64、.NET 10 SDK 和 PowerShell 7.2 或更高版本。首次构建通过 NuGet 还原 SQLite 依赖及发布运行库。

```powershell
dotnet build KeyTraceWin.slnx -c Release
dotnet run --project KeyTrace.Win -c Release
dotnet run --project KeyTrace.Tests -c Release
pwsh -File scripts/package.ps1
```

打包脚本运行测试，发布自包含的 x64 程序，逐项校验 ZIP 并生成 `dist/SHA256SUMS`。参见[测试记录和未覆盖范围](docs/TESTING.md)。

## 开源许可

与原版一致，采用 [MIT 许可](LICENSE)。原始布局和图标由 KeyTrace 贡献者提供。详见[来源与第三方声明](NOTICE.md)。
