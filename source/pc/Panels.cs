using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using IOPath=System.IO.Path;

namespace ShengDu {
    internal sealed partial class Desktop {
        string parent="";
        void Back(){ToPage(parent);}
        void ToPage(string key){
            if(page=="InstallPage" && key!="InstallPage")ReleaseCode();
            if(key=="" || key=="Settings")parent="";else parent=page=="Settings"?"Settings":"";
            page=key;
            Visible("Panel",key!="");Visible("Home",key=="");
            Visible("ManualPage",key=="ManualPage");Visible("Settings",key=="Settings");
            Visible("InstallPage",key=="InstallPage");Visible("InfoPage",key=="Help" || key=="Metrics");
            if(key=="Settings"){
                Label("PanelTitle","设置");SetPrefs();
            }
            if(key=="ManualPage"){
                Label("PanelTitle","手动连接");Label("HostError","");
                var box=Get<TextBox>("Host");box.Text=pref.Manual;
                var route=Route.All().FirstOrDefault();
                Label("HostHelp",route==null?"请先连接手机热点或 Wi-Fi。":"本机地址   "+route.Local+"\n连接成功后会记住设备，切换网络时继续自动查找。");
                box.Focus();box.SelectAll();
            }
            if(key=="InstallPage"){
                Label("PanelTitle",pref.Paired?"更新手机端  1.2":"安装手机端");
                Label("ScanHint",pref.Paired?"扫码覆盖安装，无需卸载或重新配对":"手机连接同一网络后，用相机或浏览器扫码");
                Install();
            }
            if(key=="Metrics"){Label("PanelTitle","连接详情");Diagnostics();}
            if(key=="Help"){
                Label("PanelTitle","连接与声音帮助");
                Label("LabelOne","连接手机热点");Label("LineOne","让电脑连接手机热点，或让两端加入同一个 Wi-Fi。在手机上开始串流并允许系统授权，首次配对时核对六位数字。");
                Label("LabelTwo","重启后如何连接");Label("LineTwo","开启「登录后在托盘启动」。手机仍在串流时，电脑联网后会自动重连。若共享已结束，在手机上重新开始即可，无需取消配对。");
                Label("LabelThree","连上后没有声音");Label("LineThree","检查电脑输出和声渡音量。若系统将内录一起静音，可在手机端关闭「仅在电脑播放」。通话和受保护内容可能没有声音。");
                Label("Foot","卡顿时可改选「稳定」。安卓结束共享后，需要在手机上重新开始串流。");
            }
            if(animate && View.IsVisible)Get<Grid>(page==""?"Home":"Panel").BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.65,1,TimeSpan.FromMilliseconds(145)));
        }
        void Manual(bool automatic){
            if(!pref.Ready){Label("HostError","正在读取配对，请稍后重试");return;}
            string text=Get<TextBox>("Host").Text.Trim();IPAddress ip;
            if(!automatic) {
                if(!Route.Valid(text,out ip)){Label("HostError","请输入手机显示的局域网 IPv4 地址");return;}
                if(!Route.All().Any(x=>x.OnLink(ip))){Label("HostError","地址不在本机局域网内，请检查热点或 Wi-Fi");return;}
            }
            pref.Manual=automatic?"":text;pref.Save();service.Retry(false);ToPage("");Refresh();
        }
        void SetPrefs(){
            bool startup=Preferences.LaunchAtLogin;
            Get<Border>("Switch").Background=startup?(Brush)View.FindResource("Accent"):new SolidColorBrush(Color.FromRgb(205,217,233));
            Get<Ellipse>("SwitchKnob").HorizontalAlignment=startup?HorizontalAlignment.Right:HorizontalAlignment.Left;
            System.Windows.Automation.AutomationProperties.SetName(Get<Button>("Startup"),startup?"关闭登录启动":"开启登录启动");
            Get<Button>("ManualItem").IsEnabled=pref.Ready;
            Label("ManualLabel",pref.Manual.Length>0?pref.Manual+"    ›":"自动查找    ›");
            Get<Button>("Forget").IsEnabled=pref.Paired;
        }
        void Startup(){
            try{Preferences.LaunchAtLogin=!Preferences.LaunchAtLogin;}catch{Alert("未能更改登录启动设置。请检查 Windows 启动文件夹中是否有其他同名快捷方式。");}
            SetPrefs();
        }
        void Forget(){
            if(MessageBox.Show(View,"当前连接会断开。下次使用时，请在手机右上角也忘记电脑，然后重新配对。","忘记手机？",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            service.Retry(true);ToPage("");Refresh();
        }
        void Diagnostics(){
            var sound=service.Audio;var output=service.Output;
            var stats=sound==null?new Stats():sound.Snapshot();
            bool live=service.Status==State.Live;
            Label("LabelOne","手机连接");
            string line=live?(service.Hotspot?"热点直连":"局域网")+"   ·   "+service.Address+"\n"+(service.Compatibility?"兼容传输 TCP":"实时传输 UDP")+"   ·   48 kHz   ·   立体声":"连接已断开，正在等待手机";
            Label("LineOne",line);Label("LabelTwo","播放设备");
            Label("LineTwo",!live?"系统默认设备":service.Paused?"接收已暂停":output==null?"正在打开设备":output.Error!=""?output.Error:output.Device);
            Label("LabelThree","接收缓冲");
            Label("LineThree",!live || service.Paused?"暂无数据":
                "当前 "+stats.Queued+" ms    ·    目标 "+stats.Target+" ms\n已修复 "+stats.Recovered+" 包    ·    未恢复 "+stats.Lost+" 包\n缓冲耗尽 "+stats.Starved+" 次    ·    抖动 "+stats.Jitter.ToString("0.0")+" ms");
            string note="缓冲只反映电脑端暂存的声音时长。总延迟还受手机内录、网络和播放设备影响。";
            if(live && !service.Paused){
                if(!service.Modern)note="更新手机端后，网络恢复稳定时可自动切回实时传输。";
                else if(service.Validating)note="正在检查实时传输的稳定性，声音继续通过 TCP 播放。";
                else if(service.Compatibility)note="当前使用兼容传输。网络恢复稳定后会尝试切回实时传输。";
                else if(service.Returns>0)note="本次连接已自动恢复实时传输 "+service.Returns+" 次。缓冲时长不等于总延迟。";
            }
            Label("Foot",note);
        }
        void ReleaseCode(){
            if(installer!=null){installer.Dispose();installer=null;}
            Get<Image>("Qr").Source=null;
        }
        void Install(){
            ReleaseCode();
            Label("QrError","");Label("Countdown","");
            var route=Route.All().FirstOrDefault();
            if(route==null){Label("QrError","请先让电脑连接手机热点或 Wi-Fi，再刷新二维码");return;}
            try{
                installer=new InstallLink(route);
                Get<Image>("Qr").Source=InstallLink.Draw(installer.Url);
                UpdateInstall();
            }catch(Exception){ReleaseCode();Label("QrError","无法开启局域网下载\n请用 USB 传送安装包");}
        }
        void UpdateInstall(){
            if(installer==null)return;
            int seconds=installer.Remaining;
            if(seconds<=0){
                ReleaseCode();Label("QrError","二维码已失效\n请点下方刷新");Label("Countdown","");return;
            }
            Label("Countdown",installer.Downloaded?"安装包已发送，请在手机上确认安装":string.Format("仅限本地网络   ·   {0}:{1:00} 后失效",seconds/60,seconds%60));
        }
        void Reveal(){
            try{
                string path=IOPath.Combine(IOPath.GetDirectoryName(Preferences.AppExe),"声渡.apk");
                var data=InstallLink.Resource("app.apk");
                if(!File.Exists(path) || !Preferences.Match(Preferences.Hash(File.ReadAllBytes(path)),Preferences.Hash(data))){
                    string dir=IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"声渡");
                    Directory.CreateDirectory(dir);
                    path=IOPath.Combine(dir,"声渡.apk");
                    if(File.Exists(path) && !Preferences.Match(Preferences.Hash(File.ReadAllBytes(path)),Preferences.Hash(data)))
                        path=IOPath.Combine(dir,"声渡-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".apk");
                    if(!File.Exists(path))File.WriteAllBytes(path,data);
                }
                Process.Start("explorer.exe","/select,\""+path+"\"");
            }catch{Alert("无法打开安装包目录，请使用同目录的「声渡.apk」。");}
        }
        void Alert(string message){MessageBox.Show(View,message,"声渡",MessageBoxButton.OK,MessageBoxImage.Information);}
    }
}
