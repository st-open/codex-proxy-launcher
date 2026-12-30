using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace CodexProxyLauncher;

public partial class MainWindow : Window
{
    static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Home=Environment.GetEnvironmentVariable("CODEX_HOME") is {Length:>0} h ? Path.GetFullPath(h) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
    static readonly string Config=Path.Combine(Home,"config.toml"), Prefs=Path.Combine(Local,"CodexProxyLauncher","settings.json");
    readonly int[] hours={1,6,24,72};
    readonly Reader reader=new(Home);
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(3)};
    readonly Forms.NotifyIcon tray=new();
    Settings settings=Settings.Load(Prefs);
    List<Row> rows=new();
    string? thread;
    bool all,busy,ready,quit,failed,initializing=true;
    int launched,used;
    string? detected;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle,int cmd);

    [STAThread]
    public static int Main(string[] args)
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        if(args.Length==2 && args[0]=="--probe-child"){
            File.WriteAllText(args[1],Environment.GetEnvironmentVariable("HTTPS_PROXY")??"");return 0;
        }
        if(args.Length==3 && args[0]=="--verify-delta"){
            try{
                var current=File.ReadAllBytes(Environment.ProcessPath!);
                var output=Updater.Apply(File.ReadAllBytes(args[1]),File.ReadAllBytes(args[2]),current.Length);
                return current.SequenceEqual(output)?0:1;
            }catch{return 1;}
        }
        if(args.Length==2 && args[0]=="--hold-update-test" && Guid.TryParseExact(args[1],"N",out _)){
            using var ready=System.Threading.EventWaitHandle.OpenExisting(@"Local\CXTest-"+args[1]);
            using var done=System.Threading.EventWaitHandle.OpenExisting(@"Local\CXDone-"+args[1]);
            ready.Set();
            return done.WaitOne(30000)?0:1;
        }
        var app=new Application();
        if(args.Contains("--self-test")){
            try{Tests.Run();return 0;}
            catch(Exception err){File.WriteAllText("self-test-error.txt",err.ToString());return 1;}
        }
        using var mutex=new System.Threading.Mutex(true,@"Local\CodexProxyLauncher41",out var first);
        using var signal=StartupSignal(args);
        if(!first&&signal==null){MessageBox.Show("启动器已运行，请从系统托盘打开连接面板。");return 0;}
        var w=new MainWindow();
        w.ContentRendered+=async (_,_)=>{
            signal?.Set();
            if(signal==null && !File.Exists(Disabled) && !w.checkedAtStart){
                w.checkedAtStart=true;
                await w.CheckUpdate(false);
            }
        };
        return app.Run(w);
    }
    public MainWindow(bool testing=false)
    {
        InitializeComponent();
        Range.SelectedIndex=Array.IndexOf(hours,settings.Hours);
        AutoCheck.IsChecked=!File.Exists(Disabled);
        AppVersion.Text=$"v{Updater.Current} · {Updater.Edition}";
        initializing=false;
        if(testing)return;
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.Text="Codex 连接面板";tray.Visible=true;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("显示连接面板",null,(_,_)=>Restore());
        menu.Items.Add("退出监控",null,(_,_)=>{if(Panel.IsEnabled){quit=true;Close();}});
        tray.ContextMenuStrip=menu;tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)Restore();};
        Closing+=(_,e)=>{if(!quit){e.Cancel=true;Hide();}};
        Closed+=(_,_)=>{timer.Stop();tray.Dispose();menu.Dispose();};
        timer.Tick+=async (_,_)=>await Refresh();
        Loaded+=async (_,_)=>{timer.Start();await Refresh();};
    }
    void Restore(){Show();WindowState=WindowState.Normal;Activate();}
    static Process? Running()
    {
        foreach(var name in new[]{"Codex","ChatGPT"})
            foreach(var p in Process.GetProcessesByName(name)){
                try{if(p.MainWindowHandle!=IntPtr.Zero)return p;}catch(InvalidOperationException){}
                p.Dispose();
            }
        return null;
    }
    static readonly string DotEnv=Path.Combine(Home,".env");
    bool storeStarted;
    void RemoveStoreProxy(object sender,RoutedEventArgs e)
    {
        try {
            var port=StoreProxy.Read(DotEnv);
            if(port==null){MessageBox.Show(StoreProxy.Conflict);return;}
            if(port==0)return;
            if(MessageBox.Show($"移除启动器创建的 {DotEnv}？已运行进程需重启后生效。","关闭商店版代理",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            StoreProxy.Change(DotEnv,port.Value,0);
            RemoveStore.Visibility=Visibility.Collapsed;
            storeStarted=false;
        } catch(Exception err){MessageBox.Show(err.Message);}
    }
    static async Task<string?> Detect()
    {
        foreach(var file in new[]{@"Programs\Codex\Codex.exe",@"Codex\Codex.exe"})
            if(File.Exists(Path.Combine(Local,file)))return Path.Combine(Local,file);
        var id=await StoreLaunch.FindId();
        if(id!=null)return id;
        var chat=Path.Combine(Local,@"Programs\ChatGPT\ChatGPT.exe");
        return File.Exists(chat)?chat:null;
    }
    async Task OpenPackage(string? id)
    {
        id ??= await StoreLaunch.FindId();
        if(id==null){MessageBox.Show("无法定位已注册的 Codex 应用。请从开始菜单打开 Codex，面板仍可监控。");return;}
        var old=StoreProxy.Read(DotEnv);
        if(old==null){MessageBox.Show(StoreProxy.Conflict);return;}
        int port=settings.Port;
        if(!await Settings.Probe(port)){MessageBox.Show("请先打开本机代理并检查端口。");return;}
        if(!Directory.Exists(Home)){MessageBox.Show("请先从开始菜单运行一次 Codex，完成初始化后退出。");return;}
        if(old!=port){
            string warning=$"通过 Windows 注册入口启动 Codex，并为桌面端请求代理 127.0.0.1:{port}。\n\n后台代理变量会持久保存在 {DotEnv}。共用这个目录的 Codex CLI 和继承变量的子进程也会受影响。不会更改系统代理。\n\n关闭本地代理前，请点「移除商店代理」并重启 Codex。是否继续？";
            if(MessageBox.Show(warning,"启用商店版独立代理",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        }
        StoreProxy.Start(DotEnv,old.Value,port,()=>StoreLaunch.Activate(id,port));
        launched=0;storeStarted=true;
        Note.Text="已请求系统启动商店版，请在代理客户端确认实际连接。";
    }
    async Task Refresh()
    {
        if(busy)return;
        busy=true;
        try{
            int n=settings.Port;
            var probe=Settings.Probe(n);
            try{rows=await Task.Run(reader.Load);failed=false;}catch(Exception){failed=true;rows.Clear();}
            ready=await probe && settings.Port==n;
            var on=Transport.Read(Config);
            Mode.Text="模型传输    "+(on==true?"强制 HTTP":on==false?"自动":"配置待检查");
            Switch.Content=on==true?"恢复自动":"强制 HTTP…";
            Address.Text="127.0.0.1:"+settings.Port;
            PortStatus.Text=ready?"●  端口可连接":"●  端口未响应";
            PortStatus.Foreground=BrushOf(ready?"#61EFC8":"#FFBE78");
            using var process=Running();
            var storePort=StoreProxy.Read(DotEnv);
            RemoveStore.Visibility=storePort is >0 ? Visibility.Visible:Visibility.Collapsed;
            RemoveStore.IsEnabled=!starting;
            Launch.Content=process!=null?"切换到 Codex":"启动 Codex";
            Launch.IsEnabled=!starting;
            Note.Text=storePort is >0 ? $"Codex .env 端口 {storePort}。"+(storePort!=settings.Port?"下次启动商店版时确认更换端口。":storeStarted?"已请求启动，请在代理客户端核实流量。":"此设置也影响同目录 CLI。"):process==null?"启动时自动识别商店版和普通版。":launched==process.Id?$"已传入端口 {used}，实际传输见下方记录。":"桌面端已运行。应用代理前请先完全退出桌面端。";
            Clock.Text="每 3 秒更新  ·  "+DateTime.Now.ToString("HH:mm:ss");
            Render();
            var latest=Reader.Filter(rows,settings.Hours,"",false,null).FirstOrDefault();
            tray.Text="Codex · "+(failed?"日志不可用":latest!=null && latest.Item.Time>DateTimeOffset.UtcNow.ToUnixTimeSeconds()-60?latest.Item.Label:"空闲");
        }finally{busy=false;}
    }
    static Brush BrushOf(string color)=>(Brush)new BrushConverter().ConvertFromString(color)!;
    void Render()
    {
        if(initializing)return;
        var list=Reader.Filter(rows,settings.Hours,Search.Text.Trim(),all,thread).ToList();
        if(Records.ItemsSource is not List<Row> old || !old.SequenceEqual(list))Records.ItemsSource=list;
        var first=list.FirstOrDefault();
        Empty.Text=failed?"无法读取 Codex 日志，请检查 CODEX_HOME 和日志版本。":first==null?"此时段暂无匹配的事件":"";
        Empty.IsHitTestVisible=false;
        Caption.Text=thread!=null?"该会话最近事件":all?"最近事件":"最近会话事件";
        Headline.Text=failed?"日志读取失败":first?.Item.Label??"暂无记录";
        Detail.Text=first==null?"等待 Codex 发起请求":first.Item.Stamp+"    "+first.Title;
        Dot.Fill=BrushOf(first?.Item.Kind switch{1=>"#47E4BB",3=>"#FF8090",2 or 4 or 7=>"#FFB45B",_=>"#54CFFF"});
        Back.Visibility=thread==null?Visibility.Collapsed:Visibility.Visible;
        Overview.Visibility=History.Visibility=thread!=null?Visibility.Collapsed:Visibility.Visible;
        Overview.Background=History.Foreground=all?Brushes.White:BrushOf("#2165DC");
        History.Background=Overview.Foreground=all?BrushOf("#2165DC"):Brushes.White;
    }
    void PickRow(object s,SelectionChangedEventArgs e)
    {
        if(Records.SelectedItem is not Row r || r.Item.Thread==""||thread!=null)return;
        thread=r.Item.Thread;Search.Clear();Render();
    }
    void OverviewClick(object s,RoutedEventArgs e){all=false;Render();}
    void HistoryClick(object s,RoutedEventArgs e){all=true;Render();}
    void BackClick(object s,RoutedEventArgs e){thread=null;Search.Clear();Records.SelectedIndex=-1;Render();}
    void SearchChanged(object s,TextChangedEventArgs e)=>Render();
    void RangeChanged(object s,SelectionChangedEventArgs e)
    {
        if(initializing||Range.SelectedIndex<0)return;
        settings=settings with{Hours=hours[Range.SelectedIndex]};Save();Render();
    }
    void Save(){try{settings.Save(Prefs);}catch(Exception e){MessageBox.Show(e.Message);}}
    async void RefreshClick(object s,RoutedEventArgs e)=>await Refresh();
    void OpenSettings(object s,RoutedEventArgs e)
    {
        Port.Text=settings.Port.ToString();Exe.Text=settings.Exe;Result.Text="使用 HTTP 或混合端口，测试仅检查 TCP 连接。";
        Overlay.Visibility=Visibility.Visible;Panel.IsEnabled=false;Port.Focus();
    }
    void CancelSettings(object s,RoutedEventArgs e){Overlay.Visibility=Visibility.Collapsed;Panel.IsEnabled=true;}
    void Browse(object s,RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="桌面应用 (*.exe)|*.exe"};
        if(picker.ShowDialog()==true)Exe.Text=picker.FileName;
    }
    void PortChanged(object s,TextChangedEventArgs e){if(Result!=null)Result.Text=Settings.Valid(Port.Text)?"":"请输入 1 至 65535 的端口号。";}
    void ResetPort(object s,RoutedEventArgs e)=>Port.Text="7890";
    async void TestPort(object s,RoutedEventArgs e){
        string value=Port.Text;if(!Settings.Valid(value))return;
        bool ok=await Settings.Probe(int.Parse(value));if(Port.Text==value)Result.Text=ok?"端口可连接":"端口未响应";
    }
    async void SaveSettings(object s,RoutedEventArgs e){
        if(!Settings.Valid(Port.Text))return;
        string path=Exe.Text.Trim();
        if(StoreLaunch.IsPackagePath(path))path="";
        if(path!=""&&(!Path.IsPathFullyQualified(path)||!File.Exists(path)||!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))){Result.Text="请选择有效的 EXE 文件。";return;}
        settings=new(int.Parse(Port.Text),settings.Hours,path);Save();CancelSettings(s,e);Launch.IsEnabled=false;await Refresh();
    }
    async void ToggleMode(object s,RoutedEventArgs e)
    {
        using var p=Running();
        if(p!=null){MessageBox.Show("请完全退出 Codex 桌面端后再切换。");return;}
        var current=Transport.Read(Config);
        if(current==null){MessageBox.Show("配置缺失或包含自定义服务，未改动。请检查 "+Config);return;}
        var text=current.Value?"移除启动器添加的 HTTP 配置，恢复自动模式。":"沿用 OpenAI 登录，跳过 WebSocket 重试。可能影响多轮速度、历史会话显示或部分功能。首次启用会备份原配置。";
        if(MessageBox.Show(text+"\n\n将持久修改 "+Config+"，影响桌面端与 CLI。请先结束相关任务。继续吗？","模型传输",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{Transport.Apply(Config,!current.Value);await Refresh();}catch(Exception err){MessageBox.Show(err.Message);}
    }
    bool starting,checkedAtStart;
    async void LaunchClick(object s,RoutedEventArgs e)
    {
        if(starting)return;
        using var app=Running();
        if(app!=null){ShowWindowAsync(app.MainWindowHandle,9);SetForegroundWindow(app.MainWindowHandle);return;}
        starting=true;Launch.IsEnabled=false;RemoveStore.IsEnabled=false;
        try{
            var target=settings.Exe!=""?settings.Exe:detected??=await Detect();
            if(target==null){MessageBox.Show("未找到 Codex 桌面端，请在设置中选择程序。");return;}
            if(StoreLaunch.ValidId(target)){await OpenPackage(target);return;}
            if(StoreLaunch.IsPackagePath(target)){await OpenPackage(null);return;}
            if(StoreProxy.Read(DotEnv) is >0){MessageBox.Show("请先移除商店代理，再用普通版启动。");return;}
            if(!await Settings.Probe(settings.Port)){MessageBox.Show("本机代理端口未响应。");return;}
            using var p=Process.Start(settings.StartInfo(target))!;
            storeStarted=false;launched=p.Id;used=settings.Port;
        }catch(Exception ex){detected=null;MessageBox.Show("启动失败。请从开始菜单打开 Codex 进行监控，或在设置中检查桌面程序路径。\n"+ex.Message);}
        finally{starting=false;await Refresh();}
    }
}
