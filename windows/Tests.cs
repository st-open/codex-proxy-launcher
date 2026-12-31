using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using Microsoft.Data.Sqlite;

namespace CodexProxyLauncher;
static class Tests
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);}
    static void TestStore(string root)
    {
        string path=Path.Combine(root,".env");
        const int port=17981;
        var inherited=Environment.GetEnvironmentVariable("HTTPS_PROXY");
        Check(StoreLaunch.Arguments(port)=="--proxy-server=http://127.0.0.1:17981","Electron arguments");
        try { StoreProxy.Start(path,0,port,()=>throw new InvalidOperationException("simulated failure")); }
        catch(InvalidOperationException){}
        Check(!File.Exists(path),"activation error rolls back new proxy");
        StoreProxy.Start(path,0,port,()=>Check(StoreProxy.Read(path)==port,"config ready before activation"));
        try { StoreProxy.Start(path,port,17982,()=>throw new InvalidOperationException()); }
        catch(InvalidOperationException){}
        Check(StoreProxy.Read(path)==port,"failed change rolls back");
        StoreProxy.Change(path,port,0);
        File.WriteAllText(path,"USER_VALUE=untouched");
        try{StoreProxy.Change(path,0,port);}catch(IOException){}
        Check(File.ReadAllText(path)=="USER_VALUE=untouched"&&StoreProxy.Read(path)==null,"protect user dotenv");
        File.Delete(path);
        Check(Environment.GetEnvironmentVariable("HTTPS_PROXY")==inherited,"parent environment unchanged");
        if(Environment.GetEnvironmentVariable("CODEX_TEST_CLI") is string cli)
            ProbeCli(cli,root,path).GetAwaiter().GetResult();
    }

    static async System.Threading.Tasks.Task ProbeCli(string cli,string root,string path)
    {
        using var proxy=new TcpListener(IPAddress.Loopback,0);
        proxy.Start();
        int port=((IPEndPoint)proxy.LocalEndpoint).Port;
        StoreProxy.Change(path,0,port);
        var info=new ProcessStartInfo(cli){UseShellExecute=false,WorkingDirectory=root,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var k in info.Environment.Keys.Where(k=>k.Contains("PROXY",StringComparison.OrdinalIgnoreCase)||k.StartsWith("CODEX")||k.StartsWith("OPENAI")).ToList())info.Environment.Remove(k);
        info.Environment["CODEX_HOME"]=root;
        info.Environment["CODEX_API_KEY"]="dummy-local-test";
        info.Environment["OPENAI_API_KEY"]="dummy-local-test";
        info.Environment["OPENAI_BASE_URL"]="https://codex-probe.invalid/v1";
        foreach(var arg in new[]{"exec","--ephemeral","--skip-git-repo-check","-c","openai_base_url=\"https://codex-probe.invalid/v1\"","--sandbox","read-only","Reply OK without tools."})info.ArgumentList.Add(arg);
        using var process=Process.Start(info)!;
        process.StandardInput.Close();
        _=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        try {
            using var deadline=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(40));
            while(true){
                using var client=await proxy.AcceptTcpClientAsync(deadline.Token);
                using var input=new StreamReader(client.GetStream());
                var line=await input.ReadLineAsync(deadline.Token);
                if(line?.StartsWith("CONNECT codex-probe.invalid:443 ")==true)break;
            }
        }catch(OperationCanceledException){
            throw new Exception("Codex CLI proxy test timed out. "+(process.HasExited?await error:""));
        }finally{
            if(!process.HasExited)process.Kill(true);
            await process.WaitForExitAsync();
            StoreProxy.Change(path,port,0);
        }
    }

    static void TaskRunUpdates(string root)
    {
        System.Threading.Tasks.Task.Run(()=>UpdateTests.Run(root)).GetAwaiter().GetResult();
    }
    public static void Run()
    {
        var root=Directory.CreateTempSubdirectory("launcher-test-").FullName;
        try{
            TaskRunUpdates(root);
            TestStore(Directory.CreateDirectory(Path.Combine(root,"store-probe")).FullName);
            Check(StoreLaunch.IsPackagePath(@"C:\Program Files\WindowsApps\OpenAI.Codex_26.1218.14179.0_x64__2p2nqsd0c76g0\app\Codex.exe"),"Store path");
            Check(!StoreLaunch.IsPackagePath(@"C:\Programs\Codex\Codex.exe"),"Unpackaged desktop path");
            Check(StoreLaunch.ValidId("OpenAI.Codex_2p2nqsd0c76g0!App")&&!StoreLaunch.ValidId("Other.App_2p2nqsd0c76g0!App"),"AUMID validation");
            const string family = "OpenAI.Codex_2p2nqsd0c76g0!";
            Check(StoreLaunch.SelectDesktop(family+"Skydive|app/ChatGPT.exe\r\n"+family+"App|app/ChatGPT.exe")==family+"App","Store ChatGPT entry");
            Check(StoreLaunch.SelectDesktop(family+"Desktop|app\\Codex.exe")==family+"Desktop","Legacy Store entry");
            Check(StoreLaunch.SelectDesktop(family+"Skydive|app/ChatGPT.exe\nOther.App!App|ChatGPT.exe")==null,"Reject unrelated entries");
            Check(Settings.Valid("7890")&&!Settings.Valid("0")&&!Settings.Valid("65536")&&!Settings.Valid("abcd"),"port validation");
            var settings=new Settings(8888,6);
            var prefs=Path.Combine(root,"settings.json");settings.Save(prefs);
            Check(Settings.Load(prefs)==settings,"settings");
            using(var server=new TcpListener(IPAddress.Loopback,0)){
                server.Start();
                Check(Settings.Probe(((IPEndPoint)server.LocalEndpoint).Port).GetAwaiter().GetResult(),"TCP probe");
            }
            var file=Path.Combine(root,"env.txt");
            var start=settings.StartInfo(Environment.ProcessPath!);
            start.ArgumentList.Add("--probe-child");start.ArgumentList.Add(file);
            using(var child=Process.Start(start)!){
                Check(child.WaitForExit(20000)&&child.ExitCode==0&&File.ReadAllText(file)=="http://127.0.0.1:8888","proxy inheritance");
            }
            string config=Path.Combine(root,"config.toml");
            foreach(var nl in new[]{"\n","\r\n"}){
                string raw="model = \"example\""+nl+"[features]"+nl;
                File.WriteAllText(config,raw);
                Transport.Apply(config,true);
                Check(Transport.Read(config)==true,"HTTP enabled");
                File.AppendAllText(config,nl+"# other edits");
                Transport.Apply(config,false);
                Check(File.ReadAllText(config)==raw+nl+"# other edits","config restored");
            }
            Check(File.Exists(config+".before-launcher-http")&&Transport.State("model_provider = 'custom'")==null,"backup and conflict guard");
            using(var db=new SqliteConnection("Pooling=False;Data Source="+Path.Combine(root,"logs_2.sqlite"))){
                db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="""
                  CREATE TABLE logs(id INTEGER PRIMARY KEY,ts INTEGER,thread_id TEXT,target TEXT,feedback_log_body TEXT);
                  INSERT INTO logs VALUES
                  (1,unixepoch(),'test','codex_api::endpoint::responses_websocket','connecting to Responses WebSocket'),
                  (2,unixepoch(),'test','codex_api::endpoint::responses_websocket','failed to connect to Responses WebSocket'),
                  (3,unixepoch(),'test','codex_core::client','falling back to HTTP'),
                  (4,unixepoch(),'test','codex_http_client::client','transport="responses_http"'),
                  (5,unixepoch(),NULL,'codex_api::endpoint::responses_websocket','successfully connected to Responses WebSocket'),
                  (6,unixepoch()-300000,'expired','codex_core::client','falling back to HTTP');
                  """;
                cmd.ExecuteNonQuery();
            }
            File.WriteAllText(Path.Combine(root,"session_index.jsonl"),"{\"id\":\"test\",\"thread_name\":\"模拟对话\"}\n");
            var reader=new Reader(root);var rows=reader.Load();
            Check(rows.Select(r=>r.Item.Kind).SequenceEqual(new[]{1,2,4,3,5})&&reader.Load().Count==5,"events and deduplication");
            Check(Reader.Filter(rows,24,"模拟",false,null).Single().Item.Kind==2,"overview");
            Check(Reader.Filter(rows,24,"",true,"test").Count()==4,"history");
            var w=new MainWindow(true);
            w.Measure(new Size(910,758));w.Arrange(new Rect(0,0,910,758));w.UpdateLayout();
            Check(w.FindName("Switch")!=null && w.FindName("Port")!=null && w.FindName("Records")!=null,"WPF controls");
            w.Close();
        }finally{Directory.Delete(root,true);}
    }
}
