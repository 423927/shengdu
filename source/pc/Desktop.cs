using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;
using Path=System.Windows.Shapes.Path;

namespace ShengDu {
    internal sealed partial class Desktop : IDisposable {
        public readonly Window View;
        readonly Receiver service;
        readonly Preferences pref;
        readonly DispatcherTimer timer=new DispatcherTimer();
        readonly DispatcherTimer writeBack=new DispatcherTimer();
        Forms.NotifyIcon tray;
        Forms.ToolStripMenuItem trayToggle;
        readonly Line[] bars=new Line[9];
        readonly double[] baseline={.17,.33,.59,.28,.83,.48,.25,.40,.13};
        readonly double[] levels=new double[9];
        readonly bool animate=SystemParameters.ClientAreaAnimation;
        double phase;
        State previous=(State)(-1);
        bool closed,binding;
        string page="",lastTitle="",lastVolume="",lastMode="",lastTray="";
        int tick;
        InstallLink installer;
        T Get<T>(string name)where T:class{return (T)View.FindName(name);}
        void Label(string name,string text){var t=Get<TextBlock>(name);if(t.Text!=text)t.Text=text;}
        void Visible(string name,bool show){var v=Get<UIElement>(name);Visibility value=show?Visibility.Visible:Visibility.Collapsed;if(v.Visibility!=value)v.Visibility=value;}
        void Click(string name,Action action){Get<Button>(name).Click+=delegate{action();};}
        static BitmapImage ReadPng(string name){
            using(var s=new MemoryStream(InstallLink.Resource(name))){
                var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=s;b.EndInit();b.Freeze();return b;
            }
        }
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int size);
        public Desktop(Receiver receiver,bool enableTray) {
            service=receiver;pref=receiver.Pref;
            using(var data=new MemoryStream(InstallLink.Resource("Main.xaml")))View=(Window)XamlReader.Load(data);
            var logo=ReadPng("brand.png");View.Icon=logo;
            Get<Image>("Logo").Source=logo;Get<Image>("Devices").Source=ReadPng("devices.png");
            View.Height=Math.Min(568,SystemParameters.WorkArea.Height-18);View.Width=View.Height*422/568;
            var chrome=new WindowChrome {CaptionHeight=0,CornerRadius=new CornerRadius(10),GlassFrameThickness=new Thickness(0),ResizeBorderThickness=new Thickness(0),UseAeroCaptionButtons=false};
            WindowChrome.SetWindowChrome(View,chrome);
            View.SourceInitialized+=delegate{
                try{int rounded=2;DwmSetWindowAttribute(new WindowInteropHelper(View).Handle,33,ref rounded,4);}catch{}
            };
            View.StateChanged+=delegate{if(View.WindowState==WindowState.Minimized)Hide();};
            View.Closed+=delegate{closed=true;ReleaseCode();};
            View.KeyDown+=HandleKeys;
            Get<Grid>("Header").MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(e.LeftButton==MouseButtonState.Pressed)try{View.DragMove();}catch{}
            };
            Canvas level=Get<Canvas>("Level");
            for(int i=0;i<bars.Length;i++) {
                levels[i]=baseline[i];
                double x=195+(i-4)*9.3;
                double half=2+levels[i]*26;
                bars[i]=new Line{X1=x,X2=x,Y1=122-half,Y2=122+half,Stroke=Brushes.White,StrokeThickness=5.2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                level.Children.Add(bars[i]);
            }
            Click("Hide",Hide);Click("Close",()=>View.Close());
            Click("Menu",()=>ToPage(page=="Settings"?"":"Settings"));
            Click("Back",Back);
            Click("GetPhone",MainButton);
            Click("Manual",()=>ToPage("ManualPage"));Click("ManualItem",()=>ToPage("ManualPage"));
            Click("PhoneItem",()=>ToPage("InstallPage"));Click("HelpItem",()=>ToPage("Help"));
            Click("Metrics",()=>ToPage("Metrics"));Click("Forget",Forget);
            Click("UpdatePhone",ShowInstall);
            Click("CancelPair",()=>{service.CancelPair();Refresh();});
            Click("Startup",Startup);
            Click("NewCode",Install);Click("GetFile",Reveal);
            Click("Connect",()=>Manual(false));Click("Discover",()=>Manual(true));
            Click("Pause",()=>{service.Toggle();Refresh();});
            Click("Mute",delegate{
                pref.Muted=!pref.Muted;if(!pref.Muted && pref.Volume==0)pref.Volume=50;
                ChangeSound();
            });
            var slider=Get<Slider>("Volume");
            slider.Value=pref.Volume;
            slider.ValueChanged+=delegate{
                if(binding)return;
                pref.Volume=(int)Math.Round(slider.Value);pref.Muted=false;ChangeSound();
            };
            Click("Fast",()=>SetMode(0));Click("Auto",()=>SetMode(1));Click("Stable",()=>SetMode(2));
            if(enableTray) MakeTray();
            service.VolumeChanged+=PhoneChanged;
            writeBack.Interval=TimeSpan.FromMilliseconds(330);writeBack.Tick+=delegate{writeBack.Stop();pref.Save();};
            timer.Tick+=delegate{Refresh();};
            timer.Interval=TimeSpan.FromMilliseconds(280);Refresh();timer.Start();
        }
        void HandleKeys(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){if(page!="")Back();else Hide();e.Handled=true;}
            if(e.Key==Key.Enter && page=="ManualPage" && Get<TextBox>("Host").IsKeyboardFocused){Manual(false);e.Handled=true;}
            if(e.Key==Key.Space && page=="" && service.Status==State.Live && !(Keyboard.FocusedElement is Button)){service.Toggle();Refresh();e.Handled=true;}
        }
        void MakeTray(){
            tray=new Forms.NotifyIcon();
            using(var s=new MemoryStream(InstallLink.Resource("brand.ico")))tray.Icon=new System.Drawing.Icon(s,32,32);
            tray.Text="声渡";var menu=new Forms.ContextMenuStrip();menu.ShowImageMargin=false;
            menu.Items.Add("打开声渡",null,delegate{Show();});
            trayToggle=new Forms.ToolStripMenuItem("暂停接收");trayToggle.Click+=delegate{service.Toggle();Refresh();};menu.Items.Add(trayToggle);
            menu.Items.Add("设置",null,delegate{Show();ToPage("Settings");});
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出",null,delegate{View.Close();});
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Show();};
            tray.Visible=true;
        }
        public void Show(){
            if(closed)return;
            if(!View.IsVisible)View.Show();
            if(View.WindowState!=WindowState.Normal)View.WindowState=WindowState.Normal;
            View.Activate();Refresh();
        }
        public void ShowInstall(){if(closed)return;Show();ToPage("InstallPage");}
        void Hide(){
            if(page=="InstallPage")ToPage("");
            View.Hide();
        }
        void MainButton(){
            State now=service.Status;
            if(now==State.Reading || now==State.Refused || now==State.Different || now==State.SaveError || pref.Paired)service.Retry(false);
            else ToPage("InstallPage");
        }
        void PhoneChanged(){
            View.Dispatcher.BeginInvoke(new Action(delegate{
                if(closed)return;
                writeBack.Stop();writeBack.Start();
                if(View.IsVisible)UpdateControls();
            }));
        }
        void ChangeSound(){
            service.SoundChanged();writeBack.Stop();writeBack.Start();UpdateControls();
        }
        void SetMode(int mode){pref.Mode=mode;ChangeSound();}
        void UpdateControls(){
            string level=pref.Volume+"|"+pref.Muted+"|"+service.Paused;
            if(level!=lastVolume) {
                lastVolume=level;
                binding=true;Get<Slider>("Volume").Value=pref.Volume;binding=false;
                bool quiet=pref.Muted || pref.Volume==0;
                Get<Slider>("Volume").Opacity=quiet?.50:1;
                Label("Percent",quiet?"0%":pref.Volume+"%");
                Get<Path>("VolumeMark").Data=Geometry.Parse(quiet?"M1,7 L5,7 10,3 10,19 5,15 1,15 Z M14,8 L20,14 M20,8 L14,14":"M1,7 L5,7 10,3 10,19 5,15 1,15 Z M14,8 Q17,11 14,14 M17,5 Q23,11 17,17");
                Get<Path>("PlayMark").Data=Geometry.Parse(service.Paused?"M1,0 L14,8 L1,16 Z":"M0,0 H4 V14 H0 Z M9,0 H13 V14 H9 Z");
                string verb=service.Paused?"继续接收":"暂停接收";
                Get<Button>("Pause").ToolTip=verb;AutomationProperties.SetName(Get<Button>("Pause"),verb);
                if(trayToggle!=null)trayToggle.Text=verb;
            }
            string selected=pref.Mode.ToString();
            if(selected!=lastMode){
                lastMode=selected;
                int i=0;foreach(string name in new[]{"Fast","Auto","Stable"}){
                    Button b=Get<Button>(name);bool active=pref.Mode==i++;
                    b.Background=active?Brushes.White:Brushes.Transparent;
                    b.Foreground=(Brush)View.FindResource(active?"Accent":"Subtle");
                    b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                    AutomationProperties.SetName(b,b.Content.ToString()+(active?"，已选择":""));
                }
            }
        }
        void Animate(bool live,int peak) {
            if(!View.IsVisible || page!="")return;
            bool pulse=live && !service.Paused && animate;
            if(pulse && peak>10)phase+=.46;
            for(int i=0;i<9;i++){
                double h=baseline[i];
                if(pulse) {
                    double energy=Math.Min(1,Math.Sqrt(peak/14000.0));
                    double a=Math.Abs(Math.Sin(phase*1.51+i*1.88)*.56+Math.Cos(phase*.68-i*.82)*.44);
                    h=.06+Math.Min(1,energy*1.3)*(.4*baseline[i]+.8*a);
                }else if(live && service.Paused)h=.075;
                double value=levels[i]+(h-levels[i])*.45;
                if(bars[i].Y1==0 || Math.Abs(levels[i]-value)>.002){
                    levels[i]=value;double half=2+26*value;
                    bars[i].Y1=122-half;bars[i].Y2=122+half;
                }
            }
        }
        DateTime lastSound=DateTime.MinValue;
        void Refresh(){
            if(closed)return;
            tick++;State state=service.Status;
            if(previous!=State.Pair && state==State.Pair){
                previous=State.Pair;ToPage("");if(!View.IsVisible && tray!=null){Show();return;}
            }
            bool live=state==State.Live;
            int ms=live && View.IsVisible && page==""?85:View.IsVisible?260:650;
            if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
            if(!View.IsVisible && state==previous && state!=State.Pair && page=="") {
                if(trayToggle!=null){trayToggle.Enabled=live;trayToggle.Text=service.Paused?"继续接收":"暂停接收";}
                return;
            }
            if(page=="Settings" && previous!=state)SetPrefs();
            previous=state;
            if(page=="InstallPage")UpdateInstall();if(page=="Metrics" && tick%2==0)Diagnostics();
            var sound=service.Audio;var speaker=service.Output;Stats info=sound!=null?sound.Snapshot():new Stats();
            string title="等待手机连接",sub="打开手机端「声渡」，轻点「开始串流」",note="";
            string tip=pref.Manual.Length>0?"指定地址  "+pref.Manual:"支持手机热点和同一 Wi-Fi";
            bool isCode=state==State.Pair;
            string button=pref.Paired?"重新查找":"安装手机端";
            bool reading=state==State.Reading || !pref.Ready;
            if(state==State.Waiting && pref.Paired){
                title="正在查找手机";sub="请在手机上开启串流，开启后会自动连接";
                if(pref.Manual.Length==0)tip="配对已保留   ·   支持手机热点和同一 Wi-Fi";
            }
            if(reading){
                title="正在读取配对";sub="暂时无法读取本机设置，正在自动重试";
                tip="请勿删除配对记录";button="立即重试";
            }
            if(!live && Get<Button>("Manual").IsEnabled==reading)Get<Button>("Manual").IsEnabled=!reading;
            if(state==State.Offline){title="等待网络连接";sub="请先连接手机热点，或接入同一个 Wi-Fi";}
            if(state==State.Refused){title="配对已取消";sub="确认两端显示相同的号码后，再允许连接";button="重新连接";}
            if(state==State.Different){title="手机已绑定其他电脑";sub="在手机的更多菜单中忘记旧电脑，再重新连接";button="重新连接";}
            if(state==State.SaveError){title="无法保存配对";sub="请确认当前用户的本地数据目录可写";button="重试";}
            if(state==State.Interrupted){title="等待重新连接";sub="请保持手机端串流开启，网络恢复后将自动连接";}
            if(state==State.Replaced){title="正在查找已配对的手机";sub="发现了其他设备，仍在等待原手机连接";button="重新查找";}
            if(pref.Paired && (state==State.Offline || state==State.Interrupted))tip="配对已保留   ·   联网后自动重连";
            if(isCode){
                string code=service.Code;title=code.Length==6?code.Insert(3,"  "):"正在配对";
                sub="手机  "+service.Address;
            }
            if(live) {
                if(info.Peak>8)lastSound=DateTime.UtcNow;
                bool silent=info.Seconds>6 && (DateTime.UtcNow-lastSound).TotalSeconds>5;
                title=service.Paused?"已暂停":!info.Playing?"正在缓冲":silent?"已连接，等待声音":"正在接收";
                sub=(service.Hotspot?"热点直连":"局域网连接")+"   ·   48 kHz   ·   立体声";
                if(!service.Paused && speaker!=null && speaker.Error!=""){title="播放设备不可用";sub="请检查 Windows 的默认输出设备";}
                else if(!service.Paused && (pref.Muted || pref.Volume==0)){title="已静音";}
                if(service.Paused)sub="连接已保留，点播放按钮继续";
            }
            if(lastTitle!=title){
                var text=Get<TextBlock>("Headline");text.Text=title;text.FontSize=isCode?35:23;
                if(animate && View.IsVisible)text.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.5,1,TimeSpan.FromMilliseconds(165)));
                lastTitle=title;
            }
            Label("Subtitle",sub);Label("Note",note);Label("Tip",tip);Label("MainAction",button);
            Visible("Scan",button=="安装手机端");Visible("First",!live&&!isCode);Visible("Active",live);Visible("Pairing",isCode);
            Visible("UpdatePhone",live&&!service.Modern);
            var scene=Get<Viewbox>("Art");scene.Height=live?184:206;
            scene.Margin=new Thickness(0,live?6:16,0,0);
            Animate(live,info.Peak);UpdateControls();
            if(tray!=null){
                string name=isCode?"等待配对":title;
                if(lastTray!=name){tray.Text="声渡 · "+name;lastTray=name;}
                trayToggle.Enabled=live;
            }
        }
        public void Dispose() {
            service.VolumeChanged-=PhoneChanged;
            timer.Stop();if(writeBack.IsEnabled){writeBack.Stop();pref.Save();}
            ReleaseCode();
            if(tray!=null){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Icon.Dispose();tray.Dispose();tray=null;}
        }
    }
}
