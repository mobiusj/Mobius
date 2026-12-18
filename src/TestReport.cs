using System.Security.Cryptography;
using System.Xml;

namespace Mobius;

// A fresh suite name and output file bind each read to this attempt and phase.
// Only the identity digest crosses back to the UI. Failure output stays in the project.
internal sealed record TestReport(RequestEvidence Request,Guid? FailedTarget=null)
{
    internal string Suite {get;}="mobius_"+Guid.NewGuid().ToString("N");
    internal string Message {get;init;}="";
    internal bool Reading {get;init;}

    internal Guid Read(ProjectDirectory directory)
    {
        using var file=directory.OpenReport(Suite+".xml");
        using var xml=XmlReader.Create(file,new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1024*1024
        });
        bool failed=FailedTarget==null;
        Guid? target=null;
        int suites=0,failures=0;
        while(xml.Read())
        {
            if(xml.NodeType!=XmlNodeType.Element)continue;
            if(xml.NamespaceURI.Length!=0)throw new InvalidDataException();
            switch(xml.Depth,xml.Name)
            {
                case (0,"testsuites"):break;
                case (1,"testsuite") when suites==0 && xml.GetAttribute("name")==Suite &&
                    xml.GetAttribute("tests")=="1" && xml.GetAttribute("errors")=="0" && xml.GetAttribute("skipped")=="0" &&
                    xml.GetAttribute("failures")== (failed?"1":"0"):
                    suites++;
                    break;
                case (2,"testcase") when target==null && xml.GetAttribute("status")==null && xml.GetAttribute("result")==null:
                    var group=xml.GetAttribute("classname");
                    var name=xml.GetAttribute("name");
                    if(string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(name))throw new InvalidDataException();
                    var hash=SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{group,name}));
                    target=new Guid(hash.AsSpan(0,16));
                    break;
                case (3,"failure") when failed && failures==0:
                    failures++;
                    break;
                default:throw new InvalidDataException();
            }
        }
        if(target==null || (failures==1)!=failed || !failed && FailedTarget!=target)throw new InvalidDataException();
        return target.Value;
    }
}

public partial class Shell
{
    TestReport? checkingReport;

    void ReportPanel(StackPanel panel,ProjectWorkspace project,TestReport report)
    {
        bool first=report.FailedTarget==null;
        panel.Children.Add(Txt(first?"核对本次失败用例":"已核实失败 · 复测同一用例",15,"Ink",true));
        panel.Children.Add(Txt("在项目根目录运行单个用例，例如 python -m pytest tests/test_cart.py::test_total。换成你的用例，在命令末尾追加下方参数。每轮结束后允许读取。"));
        var arguments=new TextBox {IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(6),
            Text=$"-o junit_suite_name={report.Suite} --junitxml={report.Suite}.xml"};
        panel.Children.Add(arguments);
        System.Windows.Automation.AutomationProperties.SetName(arguments,"本轮 pytest 参数");
        panel.Children.Add(Txt("仅在本机读取上方 XML（最多 1 MiB），核对套件名、类名、用例名及结果。复测通过即保存本次成功基线。报告可能包含输出，请自行清理。",12,"Muted"));
        if(report.Message.Length>0)panel.Children.Add(Txt(report.Message,13,"Blue"));
        var read=Btn(first?"允许读取失败报告":"允许读取复测报告",()=>_=ReadReport(project,report),"primary");
        read.IsEnabled=!report.Reading;
        panel.Children.Add(Pair(Btn("取消",()=> {
            if(checkingReport!=report)return;
            CancelReport();
            RefreshProjects();
        },"link"),read));
    }

    void CancelReport()
    {
        if(checkingReport==null)return;
        var project=failedTests.FirstOrDefault(pair=>pair.Value.Source==SessionSource.JUnit &&
            pair.Value.Attempt==checkingReport.Request.Attempt).Key;
        if(project!=null)failedTests.Remove(project);
        checkingReport=null;
    }

    async Task ReadReport(ProjectWorkspace project,TestReport report)
    {
        var request=report.Request;
        if(checkingReport!=report || report.Reading || CurrentRequest(project)!=request || page!="项目")return;
        var pending=report with {Reading=true,Message="正在核对…"};
        checkingReport=pending;
        RefreshProjects();
        try
        {
            if(CurrentProject!=project)return;
            var target=await Task.Run(()=>report.Read(project.Directory));
            if(checkingReport!=pending || CurrentRequest(project)!=request || CurrentProject!=project ||
                Projects.Baseline(project)?.Attempt==request.Attempt || ProjectDirectory.Inspect(project.Root)!=project.Directory)return;
            bool passed=report.FailedTarget!=null;
            var assertion=new TaskAssertion(Guid.NewGuid(),request.Attempt,request.RequestId!.Value,SessionSource.JUnit,
                target,DateTimeOffset.UtcNow,passed);
            PublishTaskAssertion(assertion);
            if(!passed && failedTests.GetValueOrDefault(project)==assertion)checkingReport=new(request,target);
            else if(passed && Projects.Baseline(project)?.Attempt==request.Attempt)checkingReport=null;
            else checkingReport=report with {Message="未能保存核验结果，请检查本机存储后重试，或取消后人工验收。"};
        }
        catch(Exception)
        {
            if(checkingReport==pending)checkingReport=report with {Message="报告无法核实。请按本轮参数运行同一用例，检查文件、结果和读取权限后重试。"};
        }
        finally
        {
            if(checkingReport==pending)CancelReport();
            RefreshRequest(project);
        }
    }
}
