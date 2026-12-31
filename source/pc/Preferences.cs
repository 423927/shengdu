using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Reflection;
using System.Threading;

namespace ShengDu {
    internal sealed class Preferences {
        public volatile int Volume=78,Mode=1;
        public volatile bool Muted=false;
        public volatile string Manual="",Last="";
        public readonly string FileName;
        private byte[] pinned,token,provisional;
        private volatile bool ready;
        private Timer retryAddress;
        private int retryDelay;
        readonly object sync=new object();
        public bool Paired {get{lock(sync)return pinned!=null;}}
        public bool Ready {get{return ready;}}
        public Preferences(string path){FileName=path;TryLoad();}
        // A file lock or an unavailable user profile at login must not turn an
        // existing pairing into a first run. Publish the settings as a unit.
        public bool TryLoad(){
            lock(sync){
                if(ready)return true;
                try{
                    byte[] raw=ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser);
                    using(BinaryReader r=new BinaryReader(new MemoryStream(raw),Encoding.UTF8)){
                        if(r.ReadUInt32()!=0x53443131)return false;
                        int vol=Math.Max(0,Math.Min(100,r.ReadInt32())),mode=Math.Max(0,Math.Min(2,r.ReadInt32()));
                        bool mute=r.ReadBoolean();
                        string manual=r.ReadString(),last=r.ReadString();
                        byte[] pin=null,key=null;
                        if(r.ReadBoolean()){
                            pin=r.ReadBytes(32);key=r.ReadBytes(32);
                            if(pin.Length!=32 || key.Length!=32)return false;
                        }
                        Volume=vol;Mode=mode;Muted=mute;Manual=manual;Last=last;
                        pinned=pin;token=key;
                    }
                }catch(FileNotFoundException){}
                catch(DirectoryNotFoundException){}
                catch{return false;}
                ready=true;
                return true;
            }
        }
        public static byte[] Random(int n){
            byte[] b=new byte[n];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);return b;
        }
        public static byte[] Hash(byte[] data){using(SHA256 sha=SHA256.Create())return sha.ComputeHash(data);}
        public static bool Match(byte[] a,byte[] b){
            if(a==null || b==null || a.Length!=b.Length)return false;
            int diff=0;for(int i=0;i<a.Length;i++)diff|=a[i]^b[i];return diff==0;
        }
        public bool KnownOrNew(byte[] pin){
            lock(sync)return ready && (pinned==null || Match(pinned,pin));
        }
        public byte[] KeyFor(byte[] pin) {
            lock(sync){
                if(!ready)return null;
                if(pinned!=null){
                    if(!Match(pinned,pin))return null;
                    return (byte[])token.Clone();
                }
                // Never share a candidate credential across different phones.
                provisional=Random(32);
                return (byte[])provisional.Clone();
            }
        }
        public void Accept(byte[] pin,byte[] candidate,string ip) {
            lock(sync){
                if(!ready)throw new IOException("正在读取配对");
                if(pinned!=null && (!Match(pinned,pin) || !Match(token,candidate)))throw new InvalidDataException();
                if(pinned==null && !Match(provisional,candidate))throw new InvalidDataException();
                byte[] previousPin=pinned,previousKey=token;
                string previousAddress=Last,previousHint=Manual;
                pinned=(byte[])pin.Clone();token=(byte[])candidate.Clone();provisional=null;Last=ip;
                Manual="";
                if(!Save()){
                    pinned=previousPin;token=previousKey;Last=previousAddress;Manual=previousHint;
                    throw new IOException("无法在当前用户目录保存配对");
                }
            }
        }
        // Once the phone is authenticated its current address is just a hint for
        // next time. A busy disk must not stop a working audio session.
        public bool RememberAddress(byte[] pin,byte[] candidate,string ip) {
            lock(sync){
                if(!ready || !Match(pinned,pin) || !Match(token,candidate))return false;
                if(Last==ip && Manual.Length==0)return true;
                Last=ip;Manual="";
                if(!Save() && retryAddress==null){
                    retryDelay=800;
                    retryAddress=new Timer(RetryAddress,null,retryDelay,Timeout.Infinite);
                }
                return true;
            }
        }
        void RetryAddress(object unused){
            lock(sync){
                if(retryAddress==null || Save())return;
                retryDelay=Math.Min(30000,retryDelay*2);
                retryAddress.Change(retryDelay,Timeout.Infinite);
            }
        }
        public void Forget(){lock(sync){pinned=null;token=null;provisional=null;Last="";Manual="";Save();}}
        public bool Save(){
            lock(sync)try{
                if(!ready)return false;
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms,Encoding.UTF8)){
                    w.Write((uint)0x53443131);w.Write(Volume);w.Write(Mode);w.Write(Muted);
                    w.Write(Manual);w.Write(Last);w.Write(pinned!=null);
                    if(pinned!=null){w.Write(pinned);w.Write(token);}
                    w.Flush();
                    string temp=FileName+".new";
                    File.WriteAllBytes(temp,ProtectedData.Protect(ms.ToArray(),null,DataProtectionScope.CurrentUser));
                    if(File.Exists(FileName))File.Replace(temp,FileName,null);else File.Move(temp,FileName);
                }
                if(retryAddress!=null){retryAddress.Dispose();retryAddress=null;}
                return true;
            }catch{return false;}
        }
        public static string AppExe {get{return Assembly.GetExecutingAssembly().Location;}}
        public static bool LaunchAtLogin {
            get{
                try{return StartupLink.Current.Enabled;}catch{return false;}
            }
            set{StartupLink.Current.Set(value);}
        }
    }
}
