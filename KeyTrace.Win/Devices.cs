using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
    private UIElement DevicesPage()
    {
        var controls = Stack();
        foreach (var id in state.Devices())
        {
            if (controls.Children.Count > 0) controls.Children.Add(Rule());
            var current = id == "all" ? state.DefaultLayout : P.Bindings.GetValueOrDefault(id, state.DefaultLayout);
            var pick = Choice(state.Boards.Select(b => b.Name), Math.Max(0, state.Boards.FindIndex(b => b.Id == current)), 214, i =>
            {
                if (id == "all")
                {
                    P.ManualLayout = true;
                    P.AutoLayout = false;
                    P.Board = state.Boards[i].Id;
                }
                else P.Bindings[id] = state.Boards[i].Id;
                Save();
            });
            var label = id == state.Device ? Chip(state.DeviceName(id)) : Chip(state.DeviceName(id), Skin.Ink, Skin.Soft);
            controls.Children.Add(Between(Line(label, Space(), Hint(state.Connected.Contains(id) ? T("已连接", "Connected") : "")),
                Line(pick, Space(), Btn(T("查看", "View"), () => { state.Device = id; Navigate(0); }))));
        }
        var enable = Switch(P.GroupDevices, T("设备分组", "Group by model"), b =>
        {
            P.GroupDevices = b;
            state.Device = "all";
            state.Connected = b && !testing && !state.Demo ? RawInput.ConnectedModels() : [];
            Save(inputChanged: true);
        });
        enable.IsEnabled = !state.Demo;
        var auto = T("自动匹配键盘布局", "Match keyboard layout automatically");
        var recognition = RealOnly(Card(Field(auto, Line(
            P.AutoLayout ? Btn(T("重新识别", "Rescan"), () => { DetectLayout(); Build(true); }) : Space(0),
            Space(12), Switch(P.AutoLayout, auto, SetAutoLayout)), LayoutStatus)));
        return Stack(recognition, Gap(16), Section(T("按设备型号分组", "Group by device model"), Stack(
            Hint(T("根据输入设备的厂商和产品编号区分键盘、鼠标。同型号会合并，无法识别的设备只计入全部设备。不会保存设备路径或序列号。",
                "Uses vendor and product IDs. Identical models share a group. Unidentified input appears only in All devices. Paths and serial numbers are not saved.")),
            Gap(16), controls), Line(P.GroupDevices ? Btn(T("刷新", "Refresh"), () =>
            {
                if (!testing && !state.Demo) state.Connected = RawInput.ConnectedModels();
                if (!state.Devices().Contains(state.Device)) state.Device = "all";
                Build(true);
            }) : Space(0), Space(), enable)), Gap(16),
            Section(T("键盘布局", "Keyboard layout"), Stack(
                Hint(T("先选择接近实物的布局，按实物核对可修正键位。点击下方键帽还可调整位置、宽高和指法。修改只影响展示。",
                    "Choose the closest preset. Check the physical keys to correct their mapping. Select a cap below to edit its location, size or fingering. Changes only affect the display.")),
                Gap(15), new KeyboardMap(P, Board, M, EditOne), Gap(18),
                Between(Line(Btn(T("导入布局", "Import JSON"), ImportBoard), Space(),
                    Btn(T("导出布局", "Export JSON"), () => Guard(() =>
                    {
                        var path = SaveAs("KeyTrace-Layout", "json");
                        if (path != null) Data.Save(path, Board);
                    }))), Btn(T("按实物核对", "Check physical keys"), PhysicalCheck, true, "keyboard"))),
                Line(Chip(state.DeviceName(state.Device)), Space(), LayoutPicker(194))));
    }
    private void ImportBoard() => Guard(() =>
    {
        var file = OpenJson();
        if (file == null) return;
        using var input = File.OpenRead(file);
        state.AddBoard(Board.Read(input));
        Build(true);
    });

    internal static Board BindPhysicalKey(Board board, int location, int physical)
    {
        var target = board.Keys.Single(k => k.Code == location);
        if (location == physical) return board;
        var keys = board.Keys.Select(cap =>
        {
            if (cap == target) return cap with { Code = physical, Firmware = null, Aliases = null };
            if (cap.Code == physical) return cap with { Code = location, Firmware = target.Firmware, Aliases = null };
            if (cap.Aliases?.Contains(physical) == true) return cap with { Aliases = [.. cap.Aliases.Where(c => c != physical)] };
            return cap;
        }).ToArray();
        var result = board with { Keys = keys };
        result.Validate();
        return result;
    }

    private void PhysicalCheck()
    {
        var dialog = Dialog(T("核对实体键盘", "Check physical keys"), 1020);
        var draft = Board;
        var title = new TextBox { Text = Board.Name + T(" · 实物", " · Physical"), Width = 249, MaxLength = 64 };
        var status = Txt(T("按一个实体键查看它的位置", "Press a physical key to see its position"), 14, Skin.Accent, true);
        var holder = new Border { Focusable = true };
        dialog.Loaded += (_, _) => holder.Focus();
        Cap? selected = null;
        var preview = new Preferences { English = P.English, Values = 0 };
        void Refresh(int code)
        {
            var highlight = new Metrics();
            if (code >= 0) highlight.Keys[code] = new(1);
            holder.Child = new KeyboardMap(preview, draft, highlight, key =>
            {
                selected = key;
                status.Text = T($"已选择 {key.Text}，现在按下对应的实体键。", $"Selected {key.Text}. Press the corresponding physical key.");
                holder.Focus();
                Refresh(key.Code);
            });
        }
        Refresh(-1);
        nint ForegroundKey(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (!dialog.IsActive || title.IsKeyboardFocusWithin || message is not (0x100 or 0x104)) return 0;
            long details = lParam.ToInt64();
            if ((details & (1L << 30)) != 0) return 0;
            int code = KeyCodes.Map((int)((details >> 16) & 0xff), (details & (1 << 24)) != 0 ? 2 : 0, (int)wParam);
            if (code < 0) return 0;
            if (holder.IsKeyboardFocusWithin && message == 0x100) handled = true;
            if (selected != null)
            {
                draft = BindPhysicalKey(draft, selected.Code, code);
                selected = null;
            }
            var cap = draft.Keys.FirstOrDefault(k => k.Code == code);
            status.Text = cap == null ? T($"当前布局没有这个键  ·  #{code}", $"Not on this layout  ·  #{code}") :
                T($"对应键位  {cap.Text}   ·   键码 {code}", $"Position  {cap.Text}   ·   Code {code}");
            Refresh(code);
            return 0;
        }
        dialog.SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(dialog)!).AddHook(ForegroundKey);
        Fill(dialog, Stack(Txt(T("核对实体键盘", "Match your keyboard"), 21, bold: true), Gap(9),
            Hint(T("只在本窗口有焦点时核对，期间暂停日常统计。先点屏幕键帽，再按实物键即可绑定。若已有对应键位，会交换两个键码。Fn 等固件键可能没有信号。",
                "Daily counting is suspended. Only this active window checks keys. Click a cap, then press its physical key to bind it. Existing assignments swap. Firmware keys such as Fn may send no signal.")),
            Gap(16), Between(status, Btn(T("重置本次修改", "Undo all changes"), () =>
            {
                draft = Board; selected = null; Refresh(-1); status.Text = T("已重置", "Reset");
            })), Gap(18), holder, Gap(20),
            Between(title, Actions(dialog, T("另存并使用", "Save and use"), () =>
            {
                state.AddBoard(draft with { Name = title.Text.Trim() });
                return true;
            }))));
        checking = true;
        ApplyCapture();
        try { dialog.ShowDialog(); }
        finally { checking = false; ApplyCapture(); Build(true); }
    }
}
