using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace CodexProxyLauncher;
static class UpdateTests
{
    static void Assert(bool ok){if(!ok)throw new InvalidDataException("Updater self-test failed");}
    static async Task LiveReplacement(string root)
    {
        var path=Path.Combine(root,"launcher.exe");
        File.Copy(Environment.ProcessPath!,path);
        File.Copy(path,path+".new");
        string token=Guid.NewGuid().ToString("N");
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\CXTest-"+token);
        using var done=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\CXDone-"+token);
        using var old=Process.Start(new ProcessStartInfo(path){UseShellExecute=false,Arguments="--hold-update-test "+token})!;
        try {
            Assert(ready.WaitOne(20000));
            await Updater.Swap(path,path+".new",async ()=>{
                string output=Path.Combine(root,"restart-test.txt");
                var start=new Settings(8210).StartInfo(path);
                start.ArgumentList.Add("--probe-child");
                start.ArgumentList.Add(output);
                using var child=Process.Start(start)!;
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                Assert(child.ExitCode==0 && File.ReadAllText(output)=="http://127.0.0.1:8210");
            });
        }finally{done.Set();await old.WaitForExitAsync();}
    }
    internal static async Task Run(string root)
    {
        using(var publicKey = new StreamReader(typeof(Updater).Assembly.GetManifestResourceStream("CodexProxyLauncher.update-public.pem")!))
        using(var checkKey=ECDsa.Create())checkKey.ImportFromPem(publicKey.ReadToEnd());
        if(Environment.GetEnvironmentVariable("TEST_EDITION") is string edition)Assert(edition==Updater.Edition);
        if(Environment.GetEnvironmentVariable("TEST_FIXTURE") is not string dir)return;
        await LiveReplacement(root);
        byte[] Load(string file)=>File.ReadAllBytes(Path.Combine(dir,file));
        byte[] old=Load("input"),next=Load("output"),delta=Load("diff");
        Package P(string n,byte[] b)=>new(n,b.Length,Updater.Digest(b));
        var target=P("target",next);
        var f=new Feed("4.3",target,target,target,P("patch",delta),Updater.Digest(old));
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var raw=JsonSerializer.SerializeToUtf8Bytes(f);
        var sig=key.SignData(raw,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence);
        Assert(Updater.Parse(raw,sig,key.ExportSubjectPublicKeyInfoPem())==f);
        raw[0]^=1;
        try{Updater.Parse(raw,sig,key.ExportSubjectPublicKeyInfoPem());throw new Exception("Modified signature accepted");}catch(InvalidDataException){}
        var path=Path.Combine(root,"test.exe");
        File.WriteAllBytes(path,old);
        foreach(var mode in new[]{"Full","Lite","corrupt","offline","wrong-base","bad-output"}){
            int downloads=0;
            Task<byte[]> Fetch(Package p){
                if(p==target){downloads++;return Task.FromResult(next);}
                if(mode=="offline")throw new IOException();
                return Task.FromResult(mode=="corrupt"?new byte[]{0}:delta);
            }
            var feed=mode=="wrong-base"? f with{baseSha256="none"}:f;
            if(mode=="bad-output"){File.WriteAllBytes(path,new byte[old.Length]);feed=f with{baseSha256=Updater.Digest(new byte[old.Length])};}
            var result=await Updater.Resolve(feed,mode=="Lite"?"Lite":"Full",path,Fetch,_=>{});
            Assert(result.SequenceEqual(next)&&downloads==(mode=="Full"?0:1));
        }
        File.WriteAllBytes(path,old);
        var settings=Path.Combine(root,"settings.json");
        new Settings(8877,6,"user.exe").Save(settings);
        File.WriteAllBytes(path+".new",next);
        try{await Updater.Swap(path,path+".new",()=>throw new TimeoutException());}catch(TimeoutException){}
        Assert(File.ReadAllBytes(path).SequenceEqual(old));
        await Updater.Swap(path,path+".new",()=>Task.CompletedTask);
        Assert(File.ReadAllBytes(path).SequenceEqual(next)&&Settings.Load(settings)==new Settings(8877,6,"user.exe"));
    }
}
