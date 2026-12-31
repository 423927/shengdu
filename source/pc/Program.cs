using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace ShengDu {
    internal static class Program {
        public static void Dependencies(){
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e){
                if(new AssemblyName(e.Name).Name!="QRCoder")return null;
                return Assembly.Load(InstallLink.Resource("qr.dll"));
            };
        }
        [STAThread] public static int Main(string[] args) {
            Dependencies();
            bool first,newEvent;
            using(var instance=new Mutex(true,@"Local\ShengDu.Audio.Desktop.v1",out first))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ShengDu.Audio.Restore.v1"))
            using(var install=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ShengDu.Audio.Install.v12",out newEvent)){
                if(!first){
                    if(args.Contains("--tray"))return 0;
                    if(newEvent){
                        show.Set();
                        MessageBox.Show("旧版声渡仍在运行。请退出旧版，再打开声渡新版。配对会保留。","声渡",MessageBoxButton.OK,MessageBoxImage.Information);
                    }else if(args.Contains("--install"))install.Set();
                    else show.Set();
                    return 0;
                }
                try{
                    var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
                    var prefs=new Preferences(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShengDu","options.bin"));
                    using(var receiver=new Receiver(prefs,null))
                    using(var ui=new Desktop(receiver,true)){
                        app.MainWindow=ui.View;
                        var callback=ThreadPool.RegisterWaitForSingleObject(show,delegate(object arg,bool timeout){
                            app.Dispatcher.BeginInvoke(new Action(ui.Show));
                        },null,-1,false);
                        var qr=ThreadPool.RegisterWaitForSingleObject(install,delegate(object arg,bool timeout){
                            app.Dispatcher.BeginInvoke(new Action(ui.ShowInstall));
                        },null,-1,false);
                        try {
                            if(args.Contains("--install"))ui.ShowInstall();
                            else if(!args.Contains("--tray"))ui.Show();
                            return app.Run();
                        }finally{callback.Unregister(null);qr.Unregister(null);}
                    }
                } catch(Exception ex){
                    MessageBox.Show("声渡未能启动。请确认 Windows 音频服务可用后重试。\n"+ex.GetBaseException().Message,"声渡",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return 1;
                }finally{instance.ReleaseMutex();}
            }
        }
    }
}
