# Verification · Windows 1.2.1

验证环境为 Windows 11 x64，.NET SDK 10.0.405。发布版含 .NET 10.0.16 运行库。以下命令可在仓库根目录重跑。界面截图使用生成的汇总数据。

```powershell
dotnet build KeyTraceWin.slnx -c Release
dotnet run --project KeyTrace.Tests -c Release -- --core
dotnet run --project KeyTrace.Tests -c Release -- artifacts/shots
dotnet run --project KeyTrace.Tests -c Release -- --native --detect artifacts/desktop
pwsh -File scripts/test-memory.ps1
pwsh -File scripts/test-update.ps1
pwsh -File scripts/package.ps1
```

附加的联网测试需要显式传入 `--release` 或 `--download-test`，前者检查 GitHub 最新稳定版，后者从同一渠道下载、校验并解压至临时目录，不运行下载的应用。默认测试不联网。

## 已验证

* Release 编译通过，零警告。打包默认运行 220 项检查，加上 `--native` 共 245 项，全部通过。测试使用独立临时目录，不注册系统输入，也不向系统注入模拟按键。
* 合成多屏坐标验证像素增量、往返、边缘停留、设备切换、读取失败、超时重置和暂停。以 1.1 格式的 SQLite 测试库检查原始数值保留、新增像素表、重复提交、JSON 备份、CSV、按小时删除和旧版总量可读性。真实光标没有参与测试。
* 升级测试拒绝非正式版本、错误来源、错误架构、内容截断、超长下载、校验失败、路径穿越和重复 ZIP 条目。模拟自检失败后验证程序及文档还原。`scripts/test-update.ps1` 使用同一套更新代码构建两个独立测试程序，在带空格和中文的临时路径中运行真实的界面、常驻进程和更新助手之间的交接、保存标记、退出、替换、自检、重启及失败回退。测试程序不含用户数据和输入模块。
* 验证从 1.0 升级、首次同意、一键开启、关闭升级提示、手动布局和 DPI 保留、暂停状态持久化、未授权或启动告警时显示窗口。`--native` 在临时目录创建、读取、更新并移除快捷方式，核对目标和 `--login` 参数，不改 Windows 启动目录。
* 以合成设备描述检查按产品名和键数匹配、同一设备多个接口、不同候选冲突及未知设备。可选的 `--detect` 只查询本机设备描述，控制台仅显示预设 ID。本机识别为 `tkl`。鼠标使用合成位移验证 800、1600 DPI 换算、停稳时间、抖动、折返和多鼠标干扰。
* 以模拟屏幕覆盖四边任务栏、自动隐藏、隐藏图标区域、负坐标副屏、小屏和 100% 至 250% 缩放。`--native` 在 3840 × 2160、150% 缩放的桌面创建测试窗口，验证隐藏启动、拖动命中、最大化按钮命中、还原、最小化和关闭。最大化范围为 3840 × 2088。用右下角模拟点击位置放置真实面板，尺寸 531 × 639 像素，距工作区右边和底边各 15 像素，全部操作可见。
* 核对 12 个布局的读取、往返、冲突检查、ANSI 104 扫描码位置、左右修饰键、小键盘 Enter、实物映射互换、别名和第 95 百分位热力上限。
* 测试未同意时拒绝统计、暂停后清理、按住、重复、精确快捷键、双击、拖拽、滚动、同一键在不同设备上重叠、实时 KPM、空闲判定、闰日和星期分布。
* 测试 SQLite 合并、重开、实时会话、缓存、删除、JSON 与 CSV、错误日期、负计数、缺少关键字段、重复字段、恢复失败回滚。macOS v1 样本由对应的 Swift 数据结构人工构造。
* 测试示例入口与日期切换，渲染中英文和明暗外观的八个页面、12 套布局、3 倍 PNG 和年度 PDF。使用 Poppler 复核年度 PDF 为一页，并检查渲染内容。
* 打包脚本先执行自包含程序的 `--check`，加载 WPF 样式、内置键盘和 SQLite 内存数据库。该路径在单实例逻辑之前退出，不读取用户目录、不创建托盘或启动项。打包后逐个比对 ZIP 内九个条目的 SHA-256。

## 后台内存实测

同一台 Windows 11 x64 电脑，使用临时数据库和合成计数，禁用真实输入、可见托盘和启动项操作。两个版本都从含 20 次按键的同一小时开始，轮流打开并关闭主窗口、托盘面板各 3 次，每轮增加 1 次按键。关窗后等待进程退出或界面释放，最后再空闲约 1.6 秒。数据来自进程的 `WorkingSet64` 和 `PrivateMemorySize64`，单位为 MiB。没有强制垃圾回收或裁剪工作集。

| 版本 | 启动工作集 | 六轮后空闲工作集 | 六轮后空闲私有内存 |
| --- | ---: | ---: | ---: |
| v1.2.0 源码隔离测试，原有单文件压缩 | 254.74 | 296.34 | 195.03 |
| v1.2.1 测试构建，压缩放在外层 ZIP | 58.77 | 68.26 | 18.36 |

* 这是一次短时对照。v1.2.0 在单独的源码副本中接入模拟入口。仓库中的 `scripts/test-memory.ps1` 只重跑当前版本，其测试入口仅在指定 `KeyTraceProbe=true` 时编译。测试确认界面进程实际退出、托盘进程未加载 WPF、6 次新增计数和 26 次历史总数均准确。随后再开一次窗口，验证页面恢复、暂停、备份替换、删除和托盘总数同步。
* 专门在界面读取和返回快照之间触发提交，核对没有重复计算待保存的增量。模拟 720 个活跃小时、46,080 次按键和 5,760 像素，提交后只保留 720 个新小时的标识，重建后的统计一致。有旧数据的重叠小时保留本次增量。另测了失败回滚、重试、按设备筛选和保留期限。
* 表中数字不含界面打开时的内存。真实设备、数据量、运行时和系统缓存会影响结果。解压后 EXE 占用更多磁盘空间，下载仍为压缩 ZIP。

## 仍需真实环境核对

* 本次没有启用全局输入统计或实际登录自启。仍需实机核对真实登录、托盘图标点击、实体鼠标直尺测量、不同键鼠及接收器的事件上报、热插拔、锁屏与睡眠恢复。程序包未做代码签名。
* 未在另一台干净的 Windows 设备、ARM64 或多显示器不同缩放环境上验证。没有做长时间资源占用测量，也没有进行跨平台真实用户数据库迁移。
* 活跃时间、双击、拖拽与移动距离均为估计。相对位移与硬件 DPI、加速和设备类型有关。部分键可能没有系统信号。密码框中的输入也可能计入频次。敏感操作前请先暂停。
* 统计只保留本地小时，夏令时回拨的重复小时合并。异常退出会损失尚未提交的区间。跨小时按住的时长在释放时累计。年度 PDF 是一页高分辨率图像。

## English summary

All 220 default checks and 25 additional Windows checks passed using synthetic input and temporary databases. The optional `--native` suite tests window controls, actual panel bounds at a simulated tray click and a disposable shortcut outside the Startup folder. The separate `--detect` option matched an attached keyboard to TKL using device metadata. The self-contained binary passed its isolated `--check` and all nine ZIP entries were verified. Two standalone test builds exercised Windows process handoff, replacement, restart and rollback on a failed self-check. The isolated x64 test measured a 68.26 MiB idle working set and 18.36 MiB of private memory after six UI cycles. A separate v1.2.0 source harness measured 296.34 MiB and 195.03 MiB respectively. These are short synthetic runs with the interface closed. The current probe also confirms process exit, live counts across a concurrent commit, history replacement and deletion. No system input was collected. Sign-in, actual tray clicks, physical mouse measurements, hardware events, lock and sleep transitions, mixed-DPI desktops, sustained performance and real cross-platform backups still need hands-on validation.
