using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace CodexProxyLauncher;
public partial class MainWindow
{
    static readonly string Disabled=Path.Combine(Local,"CodexProxyLauncher","disable-update-check");
    bool updating;
    async void CheckClick(object sender,RoutedEventArgs e)=>await CheckUpdate(true);
    void AutoClick(object sender,RoutedEventArgs e)
    {
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(Disabled)!);
            if(AutoCheck.IsChecked==true)File.Delete(Disabled);
            else File.WriteAllText(Disabled,"off");
        }catch(Exception ex){AutoCheck.IsChecked=!File.Exists(Disabled);MessageBox.Show(ex.Message);}
    }
    async Task CheckUpdate(bool manual)
    {
        if(updating)return;
        updating=true;
        UpdateButton.IsEnabled=false;
        UpdateButton.Content="检查中…";
        try{
            var feed=await Updater.Check(settings.Port);
            if(Version.Parse(feed.version)<=Version.Parse(Updater.Current)){
                if(manual)MessageBox.Show($"当前已是最新版本 v{Updater.Current} · {Updater.Edition}");
                return;
            }
            if(!IsVisible&&!manual){UpdateButton.ToolTip="有新版本";return;}
            var note=Updater.Edition=="Full"?"优先增量，必要时下载完整 Full 包。":"下载 Lite 完整包。";
            if(MessageBox.Show(this,$"发现 v{feed.version} · {Updater.Edition}。{note}\n仅替换启动器，保留设置和 Codex 数据。安装后将自动重启启动器。",
                "立即更新？",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Panel.IsEnabled=false;
            await Updater.Install(feed,settings.Port,msg=>UpdateButton.Content=msg);
            quit=true;Close();
        }catch(Exception e){
            UpdateButton.ToolTip="更新未完成："+e.Message;
            if(manual||!Panel.IsEnabled)MessageBox.Show("更新未完成，请检查代理和程序目录的写入权限。\n"+e.Message);
        }finally{updating=false;Panel.IsEnabled=true;UpdateButton.IsEnabled=true;UpdateButton.Content="检查更新";}
    }
    internal static EventWaitHandle? StartupSignal(string[] args)
    {
        if(args.Length==2&&args[0]=="--updated"&&Guid.TryParseExact(args[1],"N",out _)
           &&EventWaitHandle.TryOpenExisting(@"Local\CXReady-"+args[1],out var signal))return signal;
        return null;
    }
}
