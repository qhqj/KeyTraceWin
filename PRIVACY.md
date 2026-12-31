# 键迹的隐私边界 · KeyTrace privacy

## 启用和暂停

首次打开时统计关闭。阅读概览页提示并点击「同意并一键启用」，或通过单独的「启用统计」对话框确认后，应用才会向 Windows 注册用于日常统计的 [Raw Input](https://learn.microsoft.com/windows/win32/inputdev/about-raw-input) 通知。启用后，即使切到其他应用，输入也会计入统计。无需管理员权限。快捷键、设备分组和单独统计自动重复默认关闭。

一键启用会打开键鼠统计，尝试自动匹配键盘并设置当前用户的登录自启。首启界面预选了登录自启，可在同意前取消。仅打开程序或查看示例不会创建启动项。已同意的用户选择「一键开启」时会恢复统计、开启鼠标和登录自启，保留手动布局、DPI、分组及快捷键选择。

右键托盘图标可暂停或退出。「设置 → 撤回同意」也会停止统计。下次启动沿用上次保存的同意及启用状态。暂停、收到锁屏、会话断开或睡眠通知时取消注册，清除按住状态、拖拽状态与滚动速度桶。恢复会话后，已启用的统计可继续。关闭已授权的主窗口会收起至托盘。

**Windows 无法可靠识别所有敏感输入框。密码框也可能贡献按键频次，输入敏感内容前请暂停。** 小时总数和稀疏的按键分布仍可能透露使用习惯。数据库与导出文件未额外加密。

## 处理范围

* 事件在窗口消息中同步处理。键盘按物理位置转换为数字键码，鼠标仅累计点击、滚动量和相对位移长度。没有系统键盘钩子、字符翻译、键入文本、剪贴板、窗口标题、鼠标坐标日志或移动轨迹。
* 只保存本地日期、小时、设备组和数字汇总。按住起点、双击间隔、活跃时间计算和最近 60 秒的 KPM 桶只用于内存计数，不存单次时间戳、顺序或原始事件。键码按数值顺序写入。
* 选择开启快捷键统计后，只对指定的精确组合累计次数。设备分组开启后，临时查询设备接口路径来提取设备类别、厂商与产品编号。路径、序列号、设备句柄均不写入数据库。同型号会合并。设备组可能透露硬件型号。
* 启用自动布局时，程序会临时查询键盘接口的产品名称和报告的键数，用于匹配内置预设。匹配只需设备信息，无需输入测试文字。产品名称与接口路径不写入本机统计或偏好设置。左键点击托盘时读取当时的指针位置，仅用于放置面板。
* 「鼠标校准」会暂停日常统计。点「开始测量」后仅在校准窗口获得焦点时处理鼠标相对位移，暂存累计量用于一次 10 厘米测量。失去焦点或超时即取消。只有点击「保存」才会更新 DPI，测量数据不会写入历史。
* 「按实物核对」临时暂停常规统计，只处理本核对窗口有焦点时的按键。另存后留下的是用户定义的布局。示例数字只在内存中生成，与个人历史隔离。示例模式中调整的显示偏好和另存的布局仍可保存。
* 应用没有联网功能、账号、广告、遥测或自动更新。项目源码与发布包托管在 GitHub。

## 存储、保留和删除

`%LOCALAPPDATA%\KeyTrace\` 包含 `statistics.sqlite`、`preferences.json` 和按需创建的 `Layouts\`。默认每 60 秒提交，意外退出可能损失尚未保存的区间。默认永久保留，可在设置中修改期限。更改期限、下次启动和跨日时执行清理。按日期删除和清空统计覆盖所有设备组。恢复 JSON 先验证，再暂停并以 SQLite 事务替换全部小时数据。保留期限也会作用于恢复的数据。

登录启动快捷方式位于当前用户的启动文件夹内，名为 `KeyTrace for Windows.lnk`，启动参数为 `--login`。已授权且启用统计时启动到托盘，暂停时会显示主窗口并保持暂停。可在「设置 → 通用 → 登录时打开键迹」单独关闭自启。移动程序后请重新设置该选项。完全移除时，先关闭登录启动并从托盘退出。确认无需数据后删除上述数据目录、应用文件夹及自行导出的备份和报告。

## English

**Agree and start** enables keyboard and mouse counting, automatic keyboard matching and optional launch at sign-in. The sign-in switch is preselected and can be turned off before consent. Opening the app or demo alone adds no startup item. **Quick start** for returning users resumes counting, enables mouse statistics and creates or updates the current user's `KeyTrace for Windows.lnk` Startup shortcut with the `--login` argument. Active sessions start in the tray. Paused sessions stay paused. Disable the shortcut separately in General settings.

Counting is off until you explicitly agree. While active, Windows Raw Input delivers physical key and optional mouse events even when other apps have focus. The tray provides pause and quit. Pause closes input registration and clears transient hold, drag and speed state. A session lock, disconnect or suspend notification also stops counting. The previous running state is remembered. Closing an authorized window keeps the tray available. Withdraw consent in Settings to require a new confirmation.

**Pause before sensitive work.** Password fields can contribute counts. Sparse hourly totals can disclose habits. Local files and exports are unencrypted. The app has no network code, accounts or telemetry. It keeps no typed text, input sequence, individual timestamps, clipboard, window titles or pointer positions. Exact selected shortcuts, repeat counting, device grouping and opening at sign-in are optional. Device grouping can identify a model by vendor and product IDs. No device paths or serial numbers are retained. The physical layout check only uses its own focused window while daily statistics are suspended.

Automatic layout matching temporarily reads keyboard product descriptions and reported key counts. Product names and interface paths are never saved. A left-click on the tray icon uses the current pointer position once to place the panel. Mouse calibration pauses ordinary counting. Starting a measurement accumulates relative movement only while the calibration window is focused. A timeout or focus loss cancels the trial. Only the DPI value is saved on confirmation.

Hourly SQLite totals, preferences and layouts live under `%LOCALAPPDATA%\KeyTrace`. Retention defaults to unlimited. JSON restore replaces all groups in a transaction and leaves counting paused. To remove everything, turn off opening at sign-in, quit from the tray, and delete that folder, the app directory and any separate exports you no longer need.
