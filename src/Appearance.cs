using System.Windows.Input;

namespace Mobius;

public partial class Shell
{
    sealed record Appearance(bool? Dark = null, bool ReduceMotion = false);
    Appearance prefs = new();
    bool ReduceMotion => App.CompatibilityBuild || prefs.ReduceMotion || !SystemParameters.ClientAreaAnimation;
    string AppearanceFile => Path.Combine(Vault, "appearance.dat");
    bool workspaceDark;

    void LoadAppearance(bool desktop)
    {
        if (!desktop && IsolatedDirectory == null) return;
        try
        {
            if (File.Exists(AppearanceFile)) prefs = Desk.Load<Appearance>(AppearanceFile);
        }
        catch (Exception) { Notify("未能读取桌面外观，请在设置中重新选择。"); }
        if (desktop) workspaceDark = ReadTheme();
        SetTheme(prefs.Dark ?? workspaceDark);
    }

    void WorkspaceTheme(bool dark)
    {
        workspaceDark = dark;
        SetTheme(prefs.Dark ?? dark);
    }

    void AppearancePage()
    {
        var origin = previousPage;
        var back = Btn("返回" + (origin == "总览" ? "首页" : Area(origin).Title), () => Go(origin), "primary");
        var choices = new UniformGrid { Rows = 1, Margin = new Thickness(-3, 12, -3, 18) };
        var controls = new Dictionary<string, Control>();
        void Apply(Appearance next, string focus)
        {
            try { Desk.Save(AppearanceFile, next); }
            catch (Exception) { Notify("外观未保存，请检查本机存储权限后重试。"); return; }
            Notify("");
            prefs = next;
            // Recreate the always-visible brand as well as page illustrations when animation changes.
            brand.Tag = null;
            lastNavigation = null;
            appearanceFocus = focus;
            var dark = next.Dark ?? workspaceDark;
            if (darkTheme != dark) SetTheme(dark);
            else Render();
        }
        void Choice(string label, bool? dark)
        {
            var button = Btn(label, () => Apply(prefs with { Dark = dark }, label), prefs.Dark == dark ? "primary" : "normal");
            button.Margin = new Thickness(3, 0, 3, 0);
            button.Padding = new Thickness(3, 9, 3, 9);
            choices.Children.Add(button);
            controls[label] = button;
        }
        Choice("浅色", false);
        Choice("深色", true);
        Choice("跟随工作区", null);
        var motion = Switch("减少动效", App.CompatibilityBuild || prefs.ReduceMotion,
            () => Apply(prefs with { ReduceMotion = !prefs.ReduceMotion }, "减少动效"));
        motion.IsEnabled = !App.CompatibilityBuild;
        controls["减少动效"] = motion;
        var options = Stack(Pair(Txt("主题", 18, "Ink", true), Txt("当前主题 · " + (darkTheme ? "深色" : "浅色"), 12, "Muted")),
            choices, Line("减少动效", App.CompatibilityBuild ? "兼容版固定使用静态图形。" : "将无限环和流向动画切换为静态图形。", motion),
            Line("搜索功能和资源", "", Btn("打开搜索", Search, "link")),
            Line("快捷面板", "", Btn("打开面板", Quick, "link")),
            Line("刷新当前页面", "", Btn("刷新", () => _ = Reload(), "link")));
        var preview = Stack(Txt("Mobius", 17, "Ink", true), Infinity(154), back);
        preview.VerticalAlignment = VerticalAlignment.Center;
        foreach (FrameworkElement item in preview.Children) item.HorizontalAlignment = HorizontalAlignment.Center;
        back.Margin = new Thickness(0, 16, 0, 0);
        back.MinWidth = 154;
        Add(Columns(Frame(options, "Field", 21, 20), Frame(preview, "Field", 16, 20), 2));
        Add(Block("工作区设置", Jump(Indigo, "\uE896", "偏好与备份", "同步配置与管理备份", () => Go("网关设置")),
            Jump(Azure, "\uE9D9", "运行诊断", "检查工作区、网关与线路", () => Go("诊断")),
            Jump(Rose, "\uE946", "关于 Mobius", "版本、更新与第三方许可", () => Go("关于"))));
        if (IsActive) Keyboard.Focus(controls.GetValueOrDefault(appearanceFocus, back));
        appearanceFocus = "";
    }
    string appearanceFocus = "";
}
