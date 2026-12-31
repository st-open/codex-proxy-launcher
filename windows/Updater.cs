using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Diagnostics;

namespace CodexProxyLauncher;

record Package(string name,long size,string sha256);
record Feed(string version,Package full,Package lite,Package mac,Package? delta,string? baseSha256);

static class Updater
{
#if LAUNCHER_FULL
    public const string Edition="Full";
#else
    public const string Edition="Lite";
#endif
    public static readonly string Current=VersionText();
    static string VersionText(){var v=typeof(Updater).Assembly.GetName().Version!;return v.ToString(v.Build>0?3:2);}
    const string Releases="https://github.com/st-open/codex-proxy-launcher/releases/";
    static readonly string Exe=Environment.ProcessPath!;
    static readonly HttpClient Direct=Client(null);
    static HttpClient Client(IWebProxy? proxy)
    {
        var http=new HttpClient(new HttpClientHandler{Proxy=proxy,UseProxy=proxy!=null}){
            Timeout=TimeSpan.FromMinutes(5),MaxResponseContentBufferSize=200*1024*1024};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CodexProxyLauncher/4.2.1");
        return http;
    }
    public static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static string FileDigest(string path){
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
    internal static Feed Parse(byte[] raw,byte[] signature,string pem)
    {
        using var key=ECDsa.Create();
        key.ImportFromPem(pem);
        if(!key.VerifyData(raw,signature,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence))
            throw new InvalidDataException("更新签名无效，已停止。");
        var f=JsonSerializer.Deserialize<Feed>(raw)??throw new InvalidDataException();
        if(!Regex.IsMatch(f.version,@"\A\d+\.\d+(\.\d+)?\z"))throw new InvalidDataException();
        return f;
    }
    static async Task<byte[]> Get(string path,int port)
    {
        if(await Settings.Probe(port)){
            using var local=Client(new WebProxy($"http://127.0.0.1:{port}"));
            return await local.GetByteArrayAsync(Releases+path);
        }
        return await Direct.GetByteArrayAsync(Releases+path);
    }
    public static async Task<Feed> Check(int port)
    {
        using var key=new StreamReader(typeof(Updater).Assembly.GetManifestResourceStream("CodexProxyLauncher.update-public.pem")!);
        return Parse(await Get("latest/download/update.json",port),await Get("latest/download/update.sig",port),key.ReadToEnd());
    }
    static byte[] Verified(Package p,byte[] data)
    {
        if(p.size!=data.Length||Digest(data)!=p.sha256)throw new InvalidDataException("安装包校验失败。");
        return data;
    }
    internal static byte[] Apply(byte[] original,byte[] patch,long length)
    {
        if(length<=0||length>200*1024*1024)throw new InvalidDataException();
        using var stream=new GZipStream(new MemoryStream(patch),CompressionMode.Decompress);
        using var reader=new BinaryReader(stream);
        if(reader.ReadInt32()!=0x31305843)throw new InvalidDataException();
        byte[] output=new byte[length];
        for(int i=0;i<output.Length;){
            int offset=reader.ReadInt32(),count=reader.ReadInt32();
            if(count<=0||count>output.Length-i||offset< -1||offset>original.Length-count && offset!=-1)
                throw new InvalidDataException();
            if(offset==-1)stream.ReadExactly(output,i,count);
            else Buffer.BlockCopy(original,offset,output,i,count);
            i+=count;
        }
        if(stream.ReadByte()!=-1)throw new InvalidDataException();
        return output;
    }
    internal static async Task<byte[]> Resolve(Feed f,string edition,string path,Func<Package,Task<byte[]>> fetch,Action<string> report)
    {
        var target=edition=="Full"?f.full:f.lite;
        if(edition=="Full" && f.delta is { } delta && delta.size<target.size && FileDigest(path)==f.baseSha256){
            try{
                report("下载增量包…");
                var patch=Verified(delta,await fetch(delta));
                return Verified(target,Apply(File.ReadAllBytes(path),patch,target.size));
            }catch(Exception e) when(e is not OutOfMemoryException){
                report("增量不可用，正在下载完整包…");
            }
        }else report("下载完整包…");
        return Verified(target,await fetch(target));
    }
    internal static async Task Swap(string path,string next,Func<Task> run)
    {
        string backup=path+"."+Guid.NewGuid().ToString("N")+".previous";
        File.Move(path,backup);
        try{
            File.Move(next,path);
            await run();
        }catch{
            if(File.Exists(path)&&!File.Exists(next))File.Move(path,next);
            File.Move(backup,path);
            throw;
        }
        // On Windows an executing image may stay locked until the previous process exits.
        try{File.Delete(backup);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public static async Task Install(Feed f,int port,Action<string> report)
    {
        if(Version.Parse(f.version)<=Version.Parse(Current))throw new InvalidOperationException();
        var progress=new Progress<string>(report);
        string next=Exe+"."+Guid.NewGuid().ToString("N")+".new";
        var package=Edition=="Full"?f.full:f.lite;
        try{
            var bytes=await Task.Run(()=>Resolve(f,Edition,Exe,p=>Get($"download/v{f.version}/{p.name}",port),
                s=>((IProgress<string>)progress).Report(s)));
            await File.WriteAllBytesAsync(next,bytes);
            if(FileDigest(next)!=package.sha256)throw new InvalidDataException();
            report("验证启动中…");
            using var signal=new EventWaitHandle(false,EventResetMode.ManualReset,
                @"Local\CXReady-"+(Token=Guid.NewGuid().ToString("N")));
            await Swap(Exe,next,async ()=>{
                using var child=Process.Start(new ProcessStartInfo(Exe){UseShellExecute=false,Arguments="--updated "+Token})
                    ??throw new IOException("无法启动新版本");
                if(!await Task.Run(()=>signal.WaitOne(TimeSpan.FromSeconds(30)))||child.HasExited){
                    if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}
                    throw new IOException("新版启动失败，已恢复旧版。");
                }
            });
        }finally{if(File.Exists(next))File.Delete(next);}
    }
    static string Token="";
}
