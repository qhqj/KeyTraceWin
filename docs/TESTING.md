# Verification · Windows 1.0.0

验证环境为 Windows 11 x64，.NET SDK 10.0.405。发布版含 .NET 10.0.16 运行库。以下命令可在仓库根目录重跑。界面截图使用生成的汇总数据。

```powershell
dotnet build KeyTraceWin.slnx -c Release
dotnet run --project KeyTrace.Tests -c Release -- --core
dotnet run --project KeyTrace.Tests -c Release -- artifacts/shots
pwsh -File scripts/package.ps1
```

## 已验证

* Release 编译成功。完整自动化测试共 102 项检查，全部通过。测试使用独立临时目录，不注册系统输入，也不向系统注入模拟按键。
* 核对 12 个布局的读取、往返、冲突检查、ANSI 104 扫描码位置、左右修饰键、小键盘 Enter、实物映射互换、别名和第 95 百分位热力上限。
* 测试未同意时拒绝统计、暂停后清理、按住、重复、精确快捷键、双击、拖拽、滚动、同一键在不同设备上重叠、实时 KPM、空闲判定、闰日和星期分布。
* 测试 SQLite 合并、重开、实时会话、缓存、删除、JSON 与 CSV、错误日期、负计数、缺少关键字段、重复字段、恢复失败回滚。macOS v1 样本由对应的 Swift 数据结构人工构造。
* 测试示例入口与日期切换，渲染中英文和明暗外观的八个页面、12 套布局、3 倍 PNG 和年度 PDF。使用 Poppler 复核年度 PDF 为一页，并检查渲染内容。
* 对 ZIP 的九个条目逐个比对 SHA-256。另行解压并运行发布版，验证首次打开、第二实例唤回、正常关闭。测试结束时首启 SQLite 数据库有零条小时记录。

## 仍需真实环境核对

* 没有在用户计算机上启用全局输入统计。真实键盘、鼠标、USB 接收器、蓝牙键盘、触控板、重映射软件、热插拔、锁屏与睡眠恢复仍需实机核对。登录启动没有在测试机上打开。
* 未在另一台干净的 Windows 设备、ARM64 或多显示器不同缩放环境上验证。没有做长时间资源占用测量，也没有进行跨平台真实用户数据库迁移。Windows 版使用一个托盘进程，关闭窗口后释放界面内容。
* 活跃时间、双击、拖拽与移动距离均为估计。相对位移与硬件 DPI、加速和设备类型有关。部分键可能没有系统信号。密码框中的输入也可能计入频次。敏感操作前请先暂停。
* 统计只保留本地小时，夏令时回拨的重复小时合并。异常退出会损失尚未提交的区间。跨小时按住的时长在释放时累计。年度 PDF 是一页高分辨率图像。

## English summary

102 checks passed on Windows 11 x64 using synthetic data and isolated temporary databases. The packaged application was extracted and launched, second-instance handling and shutdown were checked, and the first-run database remained empty. A separate renderer verified the one-page report. No system input was collected during testing. Hardware delivery, lock and sleep transitions, sign-in launch, other machines, sustained performance and real cross-platform backups still need hands-on validation.
