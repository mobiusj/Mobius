using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace Mobius;

internal sealed record ProjectDirectory(string Root,string Target,ulong Volume,Guid FileId)
{
    const uint ListDirectory=1,ReadAttributes=0x80,BackupSemantics=0x02000000;
    const int FileIdInfo=18;

    [StructLayout(LayoutKind.Sequential)]
    struct Identity {public ulong Volume; public Guid Id;}

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string path,uint access,FileShare share,IntPtr security,
        FileMode mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out Identity id,int size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,int count,uint flags);

    [StructLayout(LayoutKind.Sequential)]
    struct FileStandardInfo {public long Allocation,Length; public uint Links; public byte Deleting,Directory;}

    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out FileStandardInfo info,int size);

    internal FileStream OpenReport(string name)
    {
        if(Inspect(Root)!=this || name!=Path.GetFileName(name))throw new InvalidDataException();
        const uint read=0x80000000,openReparsePoint=0x00200000;
        const int fileStandardInfo=1;
        string path=Path.Combine(Target,name);
        var handle=CreateFile(path,read,FileShare.Read,IntPtr.Zero,FileMode.Open,openReparsePoint,IntPtr.Zero);
        try
        {
            var buffer=new StringBuilder(32768);
            if(handle.IsInvalid || GetFinalPathNameByHandle(handle,buffer,buffer.Capacity,0) is 0 or >=32768 ||
                buffer.ToString()!=@"\\?\"+path || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
                !GetFileInformationByHandleEx(handle,fileStandardInfo,out FileStandardInfo info,Marshal.SizeOf<FileStandardInfo>()) ||
                info.Links!=1 || info.Length is <=0 or >1024*1024 || Inspect(Root)!=this)throw new InvalidDataException();
            return new FileStream(handle,FileAccess.Read);
        }
        catch {handle.Dispose();throw;}
    }

    internal bool SameIdentity(ProjectDirectory other)=>Volume==other.Volume && FileId==other.FileId;

    internal static ProjectDirectory Inspect(string path)
    {
        if(!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
            throw new DirectoryNotFoundException();
        string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if(!Directory.Exists(root))throw new DirectoryNotFoundException();
        using var handle=CreateFile(root,ListDirectory|ReadAttributes,FileShare.ReadWrite,IntPtr.Zero,FileMode.Open,BackupSemantics,IntPtr.Zero);
        var buffer=new StringBuilder(32768);
        if(handle.IsInvalid || !GetFileInformationByHandleEx(handle,FileIdInfo,out Identity identity,Marshal.SizeOf<Identity>()) ||
            GetFinalPathNameByHandle(handle,buffer,buffer.Capacity,0) is 0 or >=32768)
            throw new DirectoryNotFoundException();
        var target=buffer.ToString();
        if(target.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))throw new DirectoryNotFoundException();
        if(target.StartsWith(@"\\?\"))target=target[4..];
        return new(root,target,identity.Volume,identity.Id);
    }
}
