using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
    private bool startAtLogin = true;
    private bool detecting;
    private int detectionId;
    private string? setupResult;

    internal static bool CanStartInTray(bool login, Preferences preferences, int warningCount) =>
        login && preferences.Consented && preferences.Enabled && warningCount == 0;

    internal void Start(bool login)
    {
        // Ordinary launches always show the main window. A failed login restore must also be visible.
        if (CanStartInTray(login, P, state.Warnings.Count) && !testing)
        {
            new WindowInteropHelper(this).EnsureHandle();
            if (state.Counter.Running && tray != null)
            {
                ReleaseView();
                tray.NotifyLogin();
                return;
            }
        }
        Show();
    }

    private string LayoutStatus => !P.AutoLayout ? T("使用手动布局", "Manual layout") :
        detecting ? T("正在匹配键盘…", "Checking keyboard…") :
        state.DetectedLayout == null ? T("无法唯一匹配，使用已选布局", "No clear match. Using your chosen layout.") :
        T("已匹配  ", "Matched  ") + state.Boards.First(b => b.Id == state.DetectedLayout).Name;

    private async void DetectLayout()
    {
        int scan = ++detectionId;
        if (testing || !P.AutoLayout || state.Demo || stopped) return;
        detecting = true;
        await System.Threading.Tasks.Task.Delay(320); // Collapse the cluster of notifications from one receiver.
        if (scan != detectionId || stopped) return;
        string? id;
        try { id = await System.Threading.Tasks.Task.Run(RawInput.DetectKeyboard); }
        catch (Exception) { id = null; } // Optional descriptors are unavailable on some drivers.
        if (scan != detectionId || stopped) return;
        detecting = false;
        if (P.AutoLayout && !state.Demo)
        {
            state.DetectedLayout = id;
            if (IsVisible) Build(true);
        }
    }
    private void SetAutoLayout(bool enabled)
    {
        P.AutoLayout = enabled;
        P.ManualLayout = !enabled;
        state.DetectedLayout = null;
        detecting = false;
        DetectLayout();
        Save();
    }

    private UIElement QuickStartCard()
    {
        string login = T("同时开启登录自启，启动后收进托盘", "Also start in the tray at sign-in");
        var consent = T("同意并一键启用", "Agree and start");
        var toggle = Switch(startAtLogin, login, b => startAtLogin = b);
        var choices = Line(toggle, Space(9), Txt(login, 13, Skin.Ink, true));
        var actions = Line(Btn(T("查看示例", "Try demo"), () => Demo(true)), Space(10),
            Btn(consent, QuickEnable, true, "play"));
        string intro = T("自动匹配键盘，统计按键和鼠标活动", "Match your keyboard and count keyboard and mouse activity");
        var note = Hint(T("启用后会在其他应用中统计，关闭窗口后继续在托盘运行。只保存未加密的本机小时汇总，不保存输入正文。密码框也可能计入频次，敏感操作前请暂停。",
            "Counts across apps and stays in the tray after closing. Only unencrypted local hourly totals are kept, with no typed text. Password fields may count. Pause before sensitive input."));
        return new Border
        {
            CornerRadius = new(14), Background = Skin.Tint, Padding = new(19, 16, 19, 16),
            Child = Stack(Line(Ui.Icon("shield", 19, Skin.Accent), Space(9), Txt(intro, 16, Skin.Accent, true)),
                Gap(7), note, Gap(13), Between(choices, actions))
        };
    }

    private bool KeepLayout => !P.AutoLayout && (P.ManualLayout || P.Board != "full");
    private Button EnableButton() => Btn(T("一键开启", "Quick start"), () =>
    {
        startAtLogin = true;
        QuickEnable();
    }, true, "play");

    private UIElement UpgradeCard()
    {
        var description = KeepLayout
            ? T("开启键鼠统计，登录后自动收进托盘。保留手动布局和鼠标 DPI。",
                "Enable counting and start in the tray at sign-in. Keep your layout and mouse DPI.")
            : T("开启键鼠统计，自动匹配键盘，登录后自动收进托盘。",
                "Enable counting, match your keyboard and start in the tray at sign-in.");
        var dismiss = IconButton("close", T("不再提示", "Dismiss"), () => { P.QuickSetupSeen = true; Save(); });
        return new Border
        {
            CornerRadius = new(14), Background = Skin.Tint, Padding = new(19, 14, 15, 14),
            Child = Between(Stack(Txt(T("一键设置", "Quick setup"), 16, Skin.Accent, true), Gap(5), Hint(description)),
                Line(EnableButton(), Space(9), dismiss))
        };
    }
    private UIElement QuickSettings()
    {
        if (!P.Consented) return QuickStartCard();
        return Section(T("一键设置", "Quick setup"), Stack(
            Hint(KeepLayout
                ? T("开启键鼠统计和登录自启，保留手动布局和鼠标 DPI。可在设备管理中单独开启自动匹配。",
                    "Enable counting and start in the tray at sign-in. Keep your layout and mouse DPI. Turn on automatic matching in Devices.")
                : T("开启键鼠统计、自动匹配键盘并在登录时启动到托盘。鼠标 DPI、快捷键与分组设置保持不变。",
                    "Enable counting, match your keyboard and start in the tray at sign-in. Mouse DPI, shortcut and grouping choices are preserved.")),
            Gap(12), Between(Hint(setupResult ?? LayoutStatus), EnableButton())));
    }
    private void QuickEnable()
    {
        if (checking || state.Demo || stopped) return;
        bool previousConsent = P.Consented, previousEnabled = P.Enabled;
        bool previousAuto = P.AutoLayout, previousMouse = P.Mouse;
        bool previousSetup = P.QuickSetupSeen;
        P.QuickSetupSeen = true;
        P.Consented = true;
        P.Enabled = true;
        P.Mouse = true;
        if (!KeepLayout) P.AutoLayout = true;
        try { state.Save(); }
        catch (Exception ex)
        {
            P.Consented = previousConsent;
            P.Enabled = previousEnabled;
            P.AutoLayout = previousAuto;
            P.Mouse = previousMouse;
            P.QuickSetupSeen = previousSetup;
            Error(ex.Message);
            return;
        }
        ApplyCapture();
        if (!P.Enabled)
        {
            Guard(state.Save);
            Build(true);
            return;
        }
        setupResult = T("已启用键鼠统计", "Counting enabled");
        if (!testing)
        {
            try
            {
                if (startAtLogin || StartupShortcut.Exists) StartupShortcut.Enable(startAtLogin);
                if (startAtLogin) setupResult += T("，已设置登录启动。", ". Sign-in launch configured.");
            }
            catch (Exception ex)
            {
                setupResult = T("请在通用设置中检查登录启动。", "Check sign-in launch in General.");
                Error(setupResult + "\n" + ex.Message);
            }
        }
        DetectLayout();
        Build(true);
    }
}
