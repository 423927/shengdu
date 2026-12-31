using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace ShengDu {
    // Create a normal current-user Shell shortcut, also visible in Windows startup settings.
    internal sealed class StartupLink {
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string LegacyName="ShengDuAudio";
        const string Arguments="--tray";
        readonly string target,link;
        public StartupLink(string path,string directory) {
            target=Path.GetFullPath(path);
            if(String.IsNullOrWhiteSpace(directory))throw new DirectoryNotFoundException();
            link=Path.Combine(Path.GetFullPath(directory),"声渡.lnk");
        }
        public static StartupLink Current {
            get{return new StartupLink(Preferences.AppExe,Environment.GetFolderPath(Environment.SpecialFolder.Startup));}
        }
        [ComImport,Guid("00021401-0000-0000-C000-000000000046")] class ShellLink {}
        [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ILink {
            void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int size,IntPtr data,uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory,int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
            void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int size,out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file,int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file,uint reserved);
            void Resolve(IntPtr window,uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
        static bool Same(string left,string right){
            return String.Equals(left,right,StringComparison.OrdinalIgnoreCase);
        }
        bool Matches(string file) {
            if(!File.Exists(file))return false;
            var shell=(ILink)new ShellLink();
            try {
                ((IPersistFile)shell).Load(file,0);
                var path=new StringBuilder(32768);
                var args=new StringBuilder(32768);
                shell.GetPath(path,path.Capacity,IntPtr.Zero,4);
                shell.GetArguments(args,args.Capacity);
                return Same(path.ToString(),target) && args.ToString()==Arguments;
            }finally{Marshal.FinalReleaseComObject(shell);}
        }
        bool IsOurs(RegistryKey key){
            return key!=null && Same(key.GetValue(LegacyName) as string,"\""+target+"\" "+Arguments);
        }
        public bool Legacy {
            get{using(var key=Registry.CurrentUser.OpenSubKey(RunKey,false))return IsOurs(key);}
        }
        public bool Linked {get{return Matches(link);}}
        public bool Enabled {get{return Linked || Legacy;}}
        public void SetShortcut(bool on) {
            if(!on){
                if(Linked)File.Delete(link);
                return;
            }
            if(!File.Exists(target))throw new FileNotFoundException();
            if(Linked)return;
            // Never overwrite an unrelated shortcut. Verify the new file before publishing it.
            if(File.Exists(link))throw new IOException("已存在同名启动快捷方式");
            string folder=Path.GetDirectoryName(link);
            Directory.CreateDirectory(folder);
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try{
                var shell=(ILink)new ShellLink();
                try {
                    shell.SetPath(target);
                    shell.SetArguments(Arguments);
                    shell.SetWorkingDirectory(Path.GetDirectoryName(target));
                    shell.SetDescription("声渡 · 登录后在托盘等待手机连接");
                    shell.SetIconLocation(target,0);
                    ((IPersistFile)shell).Save(temp,true);
                }finally{Marshal.FinalReleaseComObject(shell);}
                if(!Matches(temp))throw new IOException("启动快捷方式写入失败");
                File.Move(temp,link);
                if(!Linked)throw new IOException("无法读取启动快捷方式");
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        public void Set(bool on){
            SetShortcut(on);
            if(!Legacy)return;
            using(var key=Registry.CurrentUser.OpenSubKey(RunKey,true)){
                if(IsOurs(key))key.DeleteValue(LegacyName,false);
            }
            if(Legacy)throw new IOException("未能移除旧启动项");
        }
    }
}
