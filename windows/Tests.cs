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
    public static void Run()
    {
        var root=Directory.CreateTempSubdirectory("launcher-test-").FullName;
        try{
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
