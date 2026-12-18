namespace Mobius;

public partial class Shell
{
    static string LicenseFolder => Path.Combine(AppContext.BaseDirectory,"licenses");

    FrameworkElement AboutLinks()
    {
        var links=Row(Btn("GitHub",()=>Open("https://github.com/mobiusj/Mobius"),"link"),
            Btn("使用帮助",()=>Open("https://github.com/mobiusj/Mobius#readme"),"link"),
            Btn("隐私说明",()=>MessageBox.Show(this,"场景和费用记录由当前 Windows 账户加密保存。分享模板前可预览内容。登录、模型调用、在线发现、线路测试与更新检查会访问对应服务。请仅向可信客户端分配本地工具。","隐私说明"),"link"),
            Btn("开源许可",()=>Open(LicenseFolder),"link"));
        links.HorizontalAlignment=HorizontalAlignment.Center;
        return links;
    }

    Border CorePicker()
    {
        var check=Btn("校验内核",()=>_=Perform(()=> {
            using var core=LocalNetwork.VerifiedCore();
            return Task.FromResult("内置 mihomo v1.19.35 校验通过");
        }),"soft");
        return Frame(Line("内置 mihomo v1.19.35","Windows x64 · 随 Mobius 更新",check));
    }

}
