using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Mobius;

// Own only the LAN proxy settings written by this instance. WinINet keeps
// the PAC URL independently, so leave it in place and restore its flags.
internal sealed class ProxyLease
{
    internal record Settings(int Flags,string Server,string Bypass);
    internal record Snapshot(Settings Original,Settings Applied);
    readonly Func<Settings> read;
    readonly Action<Settings> write;
    readonly string file;
    public bool Active
    {
        get
        {
            if(!File.Exists(file))return false;
            try { return read()==Previous().Applied; }
            catch(Exception) { return false; }
        }
    }
    public Settings Current => read();
    internal static bool HasOtherProxy(Settings value) => (value.Flags & 6)!=0;

    Snapshot Previous()
    {
        var raw=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<Snapshot>(raw)??throw new InvalidDataException();
    }

    internal ProxyLease(string folder,Func<Settings>? query=null,Action<Settings>? apply=null)
    {
        file=Path.Combine(folder,"proxy.previous");
        read=query??WinInet.Read;
        write=apply??WinInet.Write;
    }

    public void Enable(int port,Settings confirmed)
    {
        var original=read();
        if(original!=confirmed)throw new IOException("系统代理已变更，请重新确认。");
        if(File.Exists(file))
        {
            if(Previous().Applied==original)return;
            File.Delete(file);
        }
        var target=new Settings(3,$"127.0.0.1:{port}","localhost;127.*;[::1];<local>");
        if(original==target) throw new IOException("Windows 已使用相同代理，请先在系统设置中确认。");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var data=JsonSerializer.SerializeToUtf8Bytes(new Snapshot(original,target));
        File.WriteAllBytes(file+".tmp",ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
        File.Move(file+".tmp",file);
        try
        {
            write(target);
            if(read()!=target) throw new IOException("Windows 代理未生效");
        }
        catch
        {
            Restore();
            throw;
        }
    }

    public void Restore()
    {
        if(!File.Exists(file))return;
        var saved=Previous();
        if(read()==saved.Applied)
        {
            write(saved.Original);
            if(read()!=saved.Original)throw new IOException("请在 Windows 设置中检查代理恢复状态");
        }
        File.Delete(file);
    }

    static class WinInet
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Option { public int Key; public IntPtr Value; }
        [StructLayout(LayoutKind.Sequential)]
        struct Options { public int Size; public IntPtr Connection; public int Count,Error; public IntPtr Values; }
        [DllImport("wininet.dll",SetLastError=true)]
        static extern bool InternetQueryOptionW(IntPtr internet,int key,ref Options options,ref int size);
        [DllImport("wininet.dll",SetLastError=true)]
        static extern bool InternetSetOptionW(IntPtr internet,int key,ref Options options,int size);
        [DllImport("wininet.dll",EntryPoint="InternetSetOptionW")]
        static extern bool Notify(IntPtr internet,int key,IntPtr data,int size);
        [DllImport("kernel32.dll")]
        static extern IntPtr GlobalFree(IntPtr memory);

        internal static Settings Read()=>Access(null);
        internal static void Write(Settings value)=>Access(value);

        static Settings Access(Settings? value)
        {
            var values=new Option[] { new(){Key=value==null?10:1},new(){Key=2},new(){Key=3} };
            var pin=GCHandle.Alloc(values,GCHandleType.Pinned);
            var options=new Options { Size=Marshal.SizeOf<Options>(), Count=values.Length, Values=pin.AddrOfPinnedObject() };
            try
            {
                int size=options.Size;
                if(value==null)
                {
                    if(!InternetQueryOptionW(IntPtr.Zero,75,ref options,ref size)) throw new IOException("Windows 代理读取失败");
                    return new(values[0].Value.ToInt32(),Marshal.PtrToStringUni(values[1].Value)??"",Marshal.PtrToStringUni(values[2].Value)??"");
                }
                values[0].Value=value.Flags;
                values[1].Value=Marshal.StringToHGlobalUni(value.Server);
                values[2].Value=Marshal.StringToHGlobalUni(value.Bypass);
                if(!InternetSetOptionW(IntPtr.Zero,75,ref options,size))throw new IOException("Windows 代理写入失败");
                Notify(IntPtr.Zero,39,IntPtr.Zero,0);
                Notify(IntPtr.Zero,37,IntPtr.Zero,0);
                return value;
            }
            finally
            {
                for(int i=1;i<values.Length;i++)
                    if(value==null) GlobalFree(values[i].Value); else Marshal.FreeHGlobal(values[i].Value);
                pin.Free();
            }
        }
    }
}
