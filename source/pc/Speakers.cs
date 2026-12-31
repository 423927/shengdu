using System;
using System.Threading;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ShengDu {
    // Shared event-mode WASAPI, follows the default multimedia endpoint without changing system volume.
    internal sealed class Speakers : IDisposable {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnum {
            void Skip0();
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice d);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid id,uint ctx,IntPtr args,[MarshalAs(UnmanagedType.IUnknown)]out object instance);
            void OpenPropertyStore(uint mode,out IProps store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
        }
        [StructLayout(LayoutKind.Sequential)] struct PropertyKey {public Guid fmt;public uint pid;}
        [StructLayout(LayoutKind.Explicit,Size=24)] struct Variant {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr text;
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IProps {
            void Skip0();void Skip1();void GetValue(ref PropertyKey key,out Variant v);
        }
        [DllImport("ole32.dll")]static extern int PropVariantClear(ref Variant v);
        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudio {
            void Initialize(uint mode,uint flags,long duration,long period,ref Format fmt,IntPtr session);
            void GetBufferSize(out uint size);
            void GetStreamLatency(out long hns);
            void GetCurrentPadding(out uint value);
            void Skip4();
            void GetMixFormat(out IntPtr fmt);
            void GetDevicePeriod(out long normal,out long min);
            void Start();void Stop();void Reset();
            void SetEventHandle(IntPtr evt);
            void GetService(ref Guid riid,[MarshalAs(UnmanagedType.IUnknown)]out object svc);
        }
        [ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudio3 {
            void V0();void V1();void V2();void V3();void V4();void V5();void V6();void V7();
            void V8();void V9();void V10();void V11();void V12();void V13();void V14();
            void Period(IntPtr fmt,out uint def,out uint fundamental,out uint min,out uint max);
            void V16();
            void Init(uint flags,uint period,IntPtr fmt,IntPtr session);
        }
        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IRender {void GetBuffer(uint frames,out IntPtr addr);void ReleaseBuffer(uint frames,uint flags);}
        [StructLayout(LayoutKind.Sequential,Pack=2)]
        struct Format { public ushort tag,ch; public uint rate,avg; public ushort align,bits,size;}
        [DllImport("avrt.dll",CharSet=CharSet.Unicode)]static extern IntPtr AvSetMmThreadCharacteristics(string name,ref uint task);
        [DllImport("avrt.dll")]static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
        const uint Events=0x40000u,NoPersist=0x80000u,ConvertPcm=0x80000000u,Quality=0x08000000u;
        readonly Jitter queue;
        readonly Thread thread;
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        volatile bool stopped;
        public volatile string Device="",Error="";
        public volatile int EngineFrames,BufferFrames,Rendered;
        public volatile bool Running;
        public Speakers(Jitter source){
            queue=source;
            thread=new Thread(Run){IsBackground=true,Name="Audio output",Priority=ThreadPriority.AboveNormal};
            thread.SetApartmentState(ApartmentState.MTA);thread.Start();
        }
        static void Free(object c){if(c!=null && Marshal.IsComObject(c))try{Marshal.ReleaseComObject(c);}catch{}}
        static string NameOf(IDevice d){
            IProps store=null;
            try{
                d.OpenPropertyStore(0,out store);
                PropertyKey key=new PropertyKey{fmt=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),pid=14};
                Variant value;store.GetValue(ref key,out value);
                try{if(value.vt==31)return Marshal.PtrToStringUni(value.text);}finally{PropVariantClear(ref value);}
            }catch{}finally{Free(store);}
            return "系统默认设备";
        }
        static bool Same(IEnum devices,string id){
            IDevice other=null;
            try{devices.GetDefaultAudioEndpoint(0,1,out other);string value;other.GetId(out value);return value==id;}
            finally{Free(other);}
        }
        void Run(){
            uint task=0;IntPtr av=IntPtr.Zero;
            try{
                try{av=AvSetMmThreadCharacteristics("Audio",ref task);}catch{}
                bool compat=false;
                while(!stopped){
                    try{Play(compat);compat=false;}
                    catch(Exception e) {
                        Running=false;
                        if(!compat){compat=true;continue;}
                        Error="未能打开默认播放设备 ("+e.HResult.ToString("X8")+")";
                        wake.WaitOne(1800);
                    }
                }
            }finally{
                if(av!=IntPtr.Zero)AvRevertMmThreadCharacteristics(av);
                Running=false;
            }
        }
        void Play(bool compat) {
            IEnum devices=null;IDevice endpoint=null;IAudio client=null;IRender render=null;
            bool playing=false;
            try {
                devices=(IEnum)new Enumerator();
                devices.GetDefaultAudioEndpoint(0,1,out endpoint);
                string id;endpoint.GetId(out id);
                Device=NameOf(endpoint);
                Guid guid=typeof(IAudio).GUID;object obj;
                endpoint.Activate(ref guid,23,IntPtr.Zero,out obj);client=(IAudio)obj;
                bool isFloat=false;int periodFrames=0;
                if(!compat) {
                    IAudio3 fast=(IAudio3)client;
                    IntPtr mix;client.GetMixFormat(out mix);
                    try{
                        Format fmt=(Format)Marshal.PtrToStructure(mix,typeof(Format));
                        int sub=fmt.tag==65534 && fmt.size>=22?Marshal.ReadInt32(mix,24):fmt.tag;
                        if(fmt.ch!=2 || fmt.rate!=48000 || !((sub==3 && fmt.bits==32)||(sub==1 && fmt.bits==16)))throw new NotSupportedException();
                        isFloat=sub==3;
                        uint def,step,min,max;fast.Period(mix,out def,out step,out min,out max);
                        uint frames=step==0?def:Math.Max(min,Math.Min(def,((240+step-1)/step)*step));
                        fast.Init(Events,frames,mix,IntPtr.Zero);periodFrames=(int)frames;
                    }finally{Marshal.FreeCoTaskMem(mix);}
                } else {
                    Format fmt=new Format{tag=1,ch=2,rate=48000,avg=192000,align=4,bits=16,size=0};
                    long normal,min;client.GetDevicePeriod(out normal,out min);
                    periodFrames=(int)Math.Max(1,(normal*48+9999)/10000);
                    client.Initialize(0,Events|NoPersist|ConvertPcm|Quality,0,0,ref fmt,IntPtr.Zero);
                }
                client.SetEventHandle(wake.SafeWaitHandle.DangerousGetHandle());
                uint capacity;client.GetBufferSize(out capacity);BufferFrames=(int)capacity;EngineFrames=periodFrames;
                guid=typeof(IRender).GUID;client.GetService(ref guid,out obj);render=(IRender)obj;
                int limit=Math.Min((int)capacity,periodFrames*2);
                if(limit<1)throw new InvalidOperationException();
                short[] pcm=new short[2*limit];float[] floats=isFloat?new float[2*limit]:null;
                IntPtr data;render.GetBuffer((uint)limit,out data);render.ReleaseBuffer((uint)limit,2);
                client.Start();playing=true;Running=true;Error="";
                Stopwatch poll=Stopwatch.StartNew();
                int idle=0;
                while(!stopped) {
                    if(!wake.WaitOne(500)){if(++idle>=3)throw new TimeoutException();continue;}
                    if(stopped)break;
                    idle=0;
                    uint padding;client.GetCurrentPadding(out padding);
                    int count=limit-(int)padding;
                    if(count>0) {
                        queue.Pull(pcm,count);
                        render.GetBuffer((uint)count,out data);
                        if(isFloat){
                            for(int i=0;i<count*2;i++)floats[i]=pcm[i]/32768f;
                            Marshal.Copy(floats,0,data,count*2);
                        }else Marshal.Copy(pcm,0,data,count*2);
                        render.ReleaseBuffer((uint)count,0);Rendered+=count;
                    }
                    if(poll.ElapsedMilliseconds>=1800) {if(!Same(devices,id))break;poll.Restart();}
                }
            }finally{
                Running=false;
                if(playing && client!=null)try{client.Stop();}catch{}
                Free(render);Free(client);Free(endpoint);Free(devices);
            }
        }
        public void Dispose(){
            if(stopped)return;
            stopped=true;wake.Set();
            if(thread.Join(1500))wake.Dispose();
        }
    }
}
