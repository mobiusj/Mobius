using Microsoft.Win32;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Mobius;

internal static partial class Updates
{
    internal static string Cache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mobius","Updates");
    internal static void CleanOldDownloads()
    {
        try
        {
            if(!Directory.Exists(Cache))return;
            foreach(var dir in new DirectoryInfo(Cache).EnumerateDirectories())
            {
                if(!Guid.TryParseExact(dir.Name,"N",out _) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    dir.LastWriteTimeUtc>DateTime.UtcNow.AddHours(-1))continue;
                foreach(var name in new[]{"Apply.exe","Mobius.exe","SHA256SUMS.txt","SHA256SUMS.txt.sig"})
                    File.Delete(Path.Combine(dir.FullName,name));
                if(!dir.EnumerateFileSystemInfos().Any())dir.Delete();
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }
    static readonly HttpClient Downloads=new(new HttpClientHandler {UseCookies=false,MaxAutomaticRedirections=5}) {
        Timeout=TimeSpan.FromSeconds(25), MaxResponseContentBufferSize=16384
    };

    internal static string VerifyManifest(byte[] list,byte[] signature,Version version)
    {
        using var key=RSA.Create();
        using var reader=new StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("Mobius.UpdateKey")!);
        key.ImportFromPem(reader.ReadToEnd());
        if(!key.VerifyData(list,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))throw new InvalidDataException();
        var rows=Encoding.ASCII.GetString(list).Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        string HashFor(string name)
        {
            var matches=rows.Where(line=>line.Length==66+name.Length && line[64..]=="  "+name).ToArray();
            if(matches.Length!=1 || !Regex.IsMatch(matches[0][..64],"^[0-9a-fA-F]{64}$"))throw new InvalidDataException();
            return matches[0][..64].ToUpperInvariant();
        }
        HashFor($"Mobius-{version}-Setup-x64.exe");
        return HashFor("Mobius.exe");
    }

    internal static async Task<string> Download(string source,Version version,string tag,IProgress<int> progress,CancellationToken token)
    {
        if(Repository(source)!=source || version<=Current || !(tag=="v"+version || tag==version.ToString() || tag=="V"+version))
            throw new InvalidDataException();
        var url=$"https://github.com/{source}/releases/download/{tag}/";
        var list=await Downloads.GetByteArrayAsync(url+"SHA256SUMS.txt",token).ConfigureAwait(false);
        var signature=await Downloads.GetByteArrayAsync(url+"SHA256SUMS.txt.sig",token).ConfigureAwait(false);
        var expected=VerifyManifest(list,signature,version);
        var stage=Directory.CreateDirectory(Path.Combine(Cache,Guid.NewGuid().ToString("N"))).FullName;
        string path=Path.Combine(stage,"Mobius.exe");
        try
        {
            using var response=await Downloads.GetAsync(url+"Mobius.exe",HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            const long max=512L*1024*1024;
            long size=response.Content.Headers.ContentLength??0;
            if(size>max)throw new InvalidDataException();
            using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received=0;
            int last=-1;
            var buffer=new byte[131072];
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,buffer.Length,true))
            {
                int n;
                while((n=await stream.ReadAsync(buffer,token).ConfigureAwait(false))>0)
                {
                    received+=n;
                    if(received>max)throw new InvalidDataException();
                    hash.AppendData(buffer,0,n);
                    await output.WriteAsync(buffer.AsMemory(0,n),token).ConfigureAwait(false);
                    int percent=size>0?(int)(received*100/size):0;
                    if(percent!=last){last=percent;progress.Report(percent);}
                }
            }
            if(Convert.ToHexString(hash.GetHashAndReset())!=expected || FileVersionInfo.GetVersionInfo(path).ProductVersion!=version.ToString())
                throw new InvalidDataException();
            File.WriteAllBytes(Path.Combine(stage,"SHA256SUMS.txt"),list);
            File.WriteAllBytes(Path.Combine(stage,"SHA256SUMS.txt.sig"),signature);
            return stage;
        }
        catch {File.Delete(path);throw;}
    }

    internal static void BeginInstall(string stage,Version version)
    {
        var current=Environment.ProcessPath??throw new IOException();
        if(!Path.GetExtension(current).Equals(".exe",StringComparison.OrdinalIgnoreCase))throw new IOException();
        var helper=Path.Combine(stage,"Apply.exe");
        File.Copy(current,helper);
        var start=new ProcessStartInfo(helper) {UseShellExecute=false,WorkingDirectory=stage};
        foreach(var arg in new[]{"--apply-release",Environment.ProcessId.ToString(),version.ToString(),current})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new IOException();
    }

    internal static void Replace(string stage,string target,Version version,Action<string>? launch=null)
    {
        var expected=VerifyManifest(File.ReadAllBytes(Path.Combine(stage,"SHA256SUMS.txt")),
            File.ReadAllBytes(Path.Combine(stage,"SHA256SUMS.txt.sig")),version);
        var next=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        var backup=next+".previous";
        try
        {
            File.Copy(Path.Combine(stage,"Mobius.exe"),next);
            using(var stream=File.OpenRead(next))
                if(Convert.ToHexString(SHA256.HashData(stream))!=expected || FileVersionInfo.GetVersionInfo(next).ProductVersion!=version.ToString())
                    throw new InvalidDataException();
            File.Replace(next,target,backup);
            try
            {
                if(launch!=null)launch(target);
                else
                {
                    using var launched=Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)!})??throw new IOException();
                }
            }
            catch {File.Replace(backup,target,null);throw;}
            try {File.Delete(backup);} catch(IOException) { }
        }
        finally {File.Delete(next);}
        try
        {
            using var entry=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Mobius.Desktop.x64",true);
            if(entry!=null && string.Equals(entry.GetValue("DisplayIcon") as string,target,StringComparison.OrdinalIgnoreCase))
                entry.SetValue("DisplayVersion",version.ToString());
        }
        catch(Exception ex) when(ex is UnauthorizedAccessException or IOException) { }
    }
}

public partial class App
{
    async Task ApplyRelease(string pid,string tag,string target)
    {
        try
        {
            var self=Environment.ProcessPath!;
            var stage=Path.GetDirectoryName(self)!;
            if(!string.Equals(Path.GetDirectoryName(stage),Updates.Cache,StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact(Path.GetFileName(stage),"N",out _) || !Path.IsPathFullyQualified(target) ||
                !Version.TryParse(tag,out var version) || version<=Updates.Current || !int.TryParse(pid,out var id))throw new InvalidDataException();
            try
            {
                using var previous=Process.GetProcessById(id);
                await previous.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            catch(ArgumentException) { }
            using(var before=File.OpenRead(target))
            using(var helper=File.OpenRead(self))
                if(!SHA256.HashData(before).SequenceEqual(SHA256.HashData(helper)))throw new InvalidDataException();
            Updates.Replace(stage,target,version);
            Shutdown(0);
        }
        catch(Exception)
        {
            MessageBox.Show("未能完成更新。请关闭所有 Mobius 窗口，从发布页下载并覆盖安装。","Mobius");
            Shutdown(1);
        }
    }
}
