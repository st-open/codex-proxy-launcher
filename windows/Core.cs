using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace CodexProxyLauncher;

record Settings(int Port = 7890, int Hours = 24, string Exe = "")
{
    public static bool Valid(string value) => int.TryParse(value, out int n) && n is > 0 and <= 65535 && n.ToString() == value;
    public static Settings Load(string path)
    {
        try {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path));
            if (s != null && Valid(s.Port.ToString()) && s.Hours is 1 or 6 or 24 or 72 && s.Exe != null) return s;
        } catch (Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException) {}
        return new();
    }
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this));
    }
    public ProcessStartInfo StartInfo(string exe)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(exe)! };
        foreach(var key in new[]{"HTTP_PROXY","HTTPS_PROXY","ALL_PROXY"})
            info.Environment[key] = $"http://127.0.0.1:{Port}";
        info.Environment["NO_PROXY"]="localhost,127.0.0.1,::1";
        return info;
    }
    public static async Task<bool> Probe(int port)
    {
        using var c=new TcpClient();
        try { await c.ConnectAsync("127.0.0.1",port).WaitAsync(TimeSpan.FromSeconds(1)); return true; }
        catch(Exception e) when(e is SocketException or TimeoutException) { return false; }
    }
}

static class Transport
{
    const string First="model_provider = \"launcher_http\"\n";
    const string Block="\n[model_providers.launcher_http]\nname = \"OpenAI\"\nwire_api = \"responses\"\nrequires_openai_auth = true\nsupports_websockets = false\n";
    static readonly UTF8Encoding Utf8=new(false,true);
    public static bool? State(string text)
    {
        string s=text.Replace("\r\n","\n");
        if(s.StartsWith(First,StringComparison.Ordinal) && s.Contains(Block)) return true;
        if(s.Contains("launcher_http") || Regex.IsMatch(s,"(?m)^\\s*[\"']?(model_provider|profile)[\"']?\\s*=")) return null;
        return false;
    }
    public static bool? Read(string path)
    {
        try { return State(File.ReadAllText(path,Utf8)); } catch { return null; }
    }
    public static void Apply(string path,bool on)
    {
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new IOException("配置文件是链接，请手动检查。");
        byte[] before=File.ReadAllBytes(path);
        bool bom=before.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        string s=Utf8.GetString(before,bom?3:0,before.Length-(bom?3:0));
        if(State(s)!=!on) throw new IOException("配置已变化或存在自定义服务，未覆盖。");
        string nl=s.Contains("\r\n")?"\r\n":"\n";
        string first=First.Replace("\n",nl), block=Block.Replace("\n",nl);
        if(!on && (!s.StartsWith(first,StringComparison.Ordinal)||!s.Contains(block))) throw new IOException("配置格式已变动，请检查备份。");
        string next=on ? first+s+block : s.Remove(s.IndexOf(block,StringComparison.Ordinal),block.Length).Substring(first.Length);
        string temp=path+"."+Guid.NewGuid()+".tmp", backup=path+".before-launcher-http";
        try {
            File.WriteAllText(temp,next,new UTF8Encoding(bom));
            if(on && !File.Exists(backup)) File.Copy(path,backup);
            if(!File.ReadAllBytes(path).SequenceEqual(before)) throw new IOException("配置正在被修改，已取消写入。");
            File.Replace(temp,path,null);
        } finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}

record Entry(long Id,long Time,string Thread,int Kind)
{
    public string Label=>new[]{"","WS 握手成功","HTTP 响应","WS 连接失败","回退至 HTTP","WS 连接中","WS 请求","HTTP 请求"}[Kind];
    public string Color=>Kind switch{1=>"#087765",3=>"#BA3346",5 or 6=>"#225FC9",_=>"#A64A08"};
    public string Tint=>Kind switch{1=>"#DCF7EF",3=>"#FFE9EC",5 or 6=>"#E6EFFF",_=>"#FFF0DC"};
    public string Stamp {
        get {var d=DateTimeOffset.FromUnixTimeSeconds(Time).LocalDateTime;return d.ToString(d.Date==DateTime.Today?"HH:mm:ss":"MM-dd HH:mm");}
    }
}
record Row(Entry Item,string Title);
class Reader(string home)
{
    long last;
    List<Entry> cache=new();
    public List<Row> Load()
    {
        var options=new SqliteConnectionStringBuilder {DataSource=Path.Combine(home,"logs_2.sqlite"),Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=1};
        using var db=new SqliteConnection(options.ConnectionString);
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT coalesce(max(id),0) FROM logs";
        long top=(long)cmd.ExecuteScalar()!;
        if(top<last){cache.Clear();last=0;}
        if(top>last){
            using var source=new StreamReader(typeof(Reader).Assembly.GetManifestResourceStream("CodexProxyLauncher.events.sql")!);
            cmd.CommandText=source.ReadToEnd();
            cmd.Parameters.AddWithValue("$last",last);
            using var rows=cmd.ExecuteReader();
            var add=new List<Entry>();
            while(rows.Read())add.Add(new(rows.GetInt64(0),rows.GetInt64(1),rows.GetString(2),rows.GetInt32(3)));
            add.Reverse();
            cache=add.Concat(cache).Take(12000).ToList();
            last=Math.Max(top,add.FirstOrDefault()?.Id??0);
        }
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        cache.RemoveAll(e=>e.Time<now-259200);
        var names=new Dictionary<string,string>();
        var index=Path.Combine(home,"session_index.jsonl");
        if(File.Exists(index)){
            using var file=new FileStream(index,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var input=new StreamReader(file);
            while(input.ReadLine() is string line){
                try{
                    using var d=JsonDocument.Parse(line);
                    if(d.RootElement.TryGetProperty("id",out var id)&&d.RootElement.TryGetProperty("thread_name",out var title)
                       &&id.GetString() is string key && title.GetString() is {Length:>0} name)names[key]=name;
                }catch(Exception e) when(e is InvalidOperationException or JsonException){}
            }
        }
        return cache.Select(e=>new Row(e,e.Thread==""?"未关联会话的事件":names.GetValueOrDefault(e.Thread,"未命名会话 · "+e.Thread[..Math.Min(8,e.Thread.Length)]))).ToList();
    }
    public static IEnumerable<Row> Filter(IEnumerable<Row> rows,int hours,string search,bool all,string? thread)
    {
        long cutoff=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-3600*hours;
        var list=rows.Where(r=>r.Item.Time>=cutoff && (thread==null||r.Item.Thread==thread)
            && (r.Title.Contains(search,StringComparison.OrdinalIgnoreCase)||r.Item.Thread.Contains(search,StringComparison.OrdinalIgnoreCase)));
        if(all||thread!=null)return list;
        return list.Where(r=>r.Item.Thread!=""&&(search!=""||(!r.Title.StartsWith("未命名会话 · ")&&r.Title!="Guardian review"))).DistinctBy(r=>r.Item.Thread);
    }
}
