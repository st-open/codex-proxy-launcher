using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexProxyLauncher;

// Only own a file we created. Never replace a user-supplied dotenv file.
static class StoreProxy
{
    internal const string Conflict = "已有自定义 .env，未改动。请检查 Codex 配置，或从开始菜单打开并仅监控。";
    static string Contents(int port)
    {
        if(port is <1 or >65535) throw new ArgumentOutOfRangeException(nameof(port));
        string proxy=$"http://127.0.0.1:{port}";
        return $"# CodexProxyLauncher v1 port={port}\nHTTP_PROXY={proxy}\nHTTPS_PROXY={proxy}\nALL_PROXY={proxy}\nNO_PROXY=localhost,127.0.0.1,::1\n";
    }
    // 0 = absent, null = not owned, positive value = managed port.
    internal static int? Read(string path)
    {
        try {
            var file=new FileInfo(path);
            if(file.LinkTarget!=null)return null;
            if(!file.Exists)return 0;
            if(file.Length>512 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
            string raw=File.ReadAllText(path);
            var match=Regex.Match(raw,@"\A# CodexProxyLauncher v1 port=(\d{1,5})\n");
            if(int.TryParse(match.Groups[1].Value,out int port) && port is >0 and <=65535 && raw==Contents(port))return port;
        } catch(Exception err) when(err is IOException or UnauthorizedAccessException){}
        return null;
    }
    internal static void Change(string path,int expected,int next)
    {
        if(Read(path)!=expected)throw new IOException(Conflict);
        if(next==expected)return;
        if(next==0){File.Delete(path);return;}
        var tmp=path+"."+Guid.NewGuid()+".tmp";
        try {
            File.WriteAllText(tmp,Contents(next),new UTF8Encoding(false));
            if(Read(path)!=expected)throw new IOException(Conflict);
            if(expected==0)File.Move(tmp,path);
            else File.Replace(tmp,path,null);
        } finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
    internal static void Start(string path,int oldPort,int port,Action activate)
    {
        Change(path,oldPort,port);
        try { activate(); }
        catch { Change(path,port,oldPort);throw; }
    }
}
