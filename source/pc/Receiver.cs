using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using Microsoft.Win32;

namespace ShengDu {
    internal enum State { Waiting, Offline, Pair, Live, Refused, Different, Interrupted, SaveError, Replaced, Reading }
    internal sealed class Receiver : IDisposable {
        public readonly Preferences Pref;
        public volatile State Status=State.Waiting;
        public volatile string Code="",Address="",LastFailure="";
        public volatile bool Hotspot,Paused,Compatibility,VolumeLinked,Modern,Validating;
        public volatile int Returns;
        public event Action VolumeChanged;
        private sealed class Legacy : Exception { }
        public void SoundChanged(){
            Apply();var update=signal;
            if(update!=null)try{update.Set();}catch(ObjectDisposedException){}
        }
        public volatile Jitter Audio;
        public volatile Speakers Output;
        readonly Func<List<Endpoint>> testEndpoints;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly AutoResetEvent search=new AutoResetEvent(false);
        readonly object gate=new object();
        readonly Thread thread;
        volatile Socket current;
        volatile int epoch;
        volatile bool waitRetry;
        bool disposed;
        long lastWake;
        public Receiver(Preferences pref,Func<List<Endpoint>> endpoints){
            Pref=pref;testEndpoints=endpoints;
            if(!pref.Ready)Status=State.Reading;
            if(endpoints==null){
                try{NetworkChange.NetworkAddressChanged+=AddressChanged;}catch{}
                try{NetworkChange.NetworkAvailabilityChanged+=AvailabilityChanged;}catch{}
                try{SystemEvents.PowerModeChanged+=PowerChanged;}catch{}
            }
            thread=new Thread(Search){Name="Local receiver",IsBackground=true};thread.Start();
        }
        void AddressChanged(object sender,EventArgs e){NetworkReady();}
        void AvailabilityChanged(object sender,NetworkAvailabilityEventArgs e){if(e.IsAvailable)NetworkReady();}
        void PowerChanged(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume)NetworkReady();}
        internal void NetworkReady(){
            lock(gate){
                // Coalesce the burst from DHCP without restarting a working stream
                // or reversing an explicit pairing refusal.
                if(disposed || waitRetry || Status==State.Pair || Status==State.Live)return;
                long now=Stopwatch.GetTimestamp();
                if(lastWake!=0 && now-lastWake<Stopwatch.Frequency/3)return;
                lastWake=now;search.Set();
            }
        }
        public void Apply(){
            var audio=Audio;
            if(audio!=null){
                if(audio.Mode!=Pref.Mode)audio.Mode=Pref.Mode;
                audio.Volume=Pref.Muted?0:Pref.Volume;
            }
        }
        public void Toggle(){
            if(Status!=State.Live)return;
            Paused=!Paused;
            var audio=Audio;if(audio!=null)audio.Flush();
            var commands=signal;if(commands!=null)try{commands.Set();}catch(ObjectDisposedException){}
        }
        public void Retry(bool forget){
            lock(gate) {
                epoch++;waitRetry=false;
                if(forget)Pref.Forget();
                Status=State.Waiting;
                Socket s=current;if(s!=null)try{s.Close();}catch{}
                search.Set();
            }
        }
        public void CancelPair() {
            lock(gate) {
                if(Status!=State.Pair)return;
                epoch++;waitRetry=true;Status=State.Refused;
                var s=current;if(s!=null)try{s.Close();}catch{}
            }
        }
        void Search(){
            int round=0;
            while(!stop.WaitOne(0)){
                int id=epoch;
                try {
                    if(!Pref.TryLoad()){
                        Status=State.Reading;
                        search.WaitOne(850);round=0;continue;
                    }
                    if(Status==State.Reading)Status=State.Waiting;
                    var peers=testEndpoints==null?Route.Find(Pref,round):testEndpoints();
                    if(peers==null){Status=State.Offline;round=0;peers=new List<Endpoint>();}
                    else {
                        round++;
                        if(Status==State.Offline)Status=State.Waiting;
                    }
                    foreach(Endpoint peer in peers){
                        if(stop.WaitOne(0)||id!=epoch)break;
                        bool connected=false;
                        try{
                            for(int version=3;version>=1;version--){
                                try{connected=Run(peer,id,version);break;}
                                catch(Legacy){if(version==1)throw;}
                            }
                        }catch(Exception e){LastFailure=e.GetType().Name+" "+e.HResult.ToString("X8");}
                        finally {
                            current=null;
                            var output=Output;Output=null;if(output!=null)output.Dispose();
                            Audio=null;Paused=false;Compatibility=false;VolumeLinked=false;Modern=false;Validating=false;Code="";
                            if(Status==State.Live || Status==State.Pair) {
                                Status=State.Interrupted;round=0;connected=true;
                            }
                        }
                        if(connected || waitRetry)break;
                    }
                }catch(Exception ex){LastFailure=ex.GetType().Name;}
                if(waitRetry){
                    while(waitRetry && !stop.WaitOne(0))search.WaitOne();
                    round=0;
                }else {
                    int delay=Status==State.Offline?1300:Pref.Paired && round<4?550:Status==State.Interrupted?950:1550;
                    if(search.WaitOne(delay))round=0;
                }
            }
        }
        void Halt(State why,int id){
            lock(gate){if(id==epoch){Status=why;waitRetry=true;}}
        }
        static void Read(Stream stream,byte[] bytes,int offset,int count) {
            while(count>0){int got=stream.Read(bytes,offset,count);if(got<=0)throw new EndOfStreamException();offset+=got;count-=got;}
        }
        static void Byte(Stream stream,int value){stream.WriteByte((byte)value);stream.Flush();}
        static int Number(byte[] bytes){return (bytes[0]<<24)|(bytes[1]<<16)|(bytes[2]<<8)|bytes[3];}
        static string Verification(byte[] certificate,byte[] key){
            byte[] b=new byte[certificate.Length+key.Length];Buffer.BlockCopy(certificate,0,b,0,certificate.Length);
            Buffer.BlockCopy(key,0,b,certificate.Length,key.Length);
            return ((Number(Preferences.Hash(b))&0x7fffffff)%1000000).ToString("D6");
        }
        bool Run(Endpoint target,int id,int version){
            bool linked=version>=2;
            using(Socket tcp=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
                current=tcp;
                if(epoch!=id || stop.WaitOne(0))return false;
                tcp.NoDelay=true;tcp.ReceiveTimeout=4200;tcp.SendTimeout=2500;
                target.Link.Bind(tcp);
                IAsyncResult ar=tcp.BeginConnect(target.Remote,null,null);
                using(var handle=ar.AsyncWaitHandle){
                    if(!handle.WaitOne(1100))return false;
                    tcp.EndConnect(ar);
                }
                byte[] cert=null,pin=null;
                using(var raw=new NetworkStream(tcp,false))
                using(var tls=new SslStream(raw,false,delegate(object sender,X509Certificate x,X509Chain chain,SslPolicyErrors errors){
                    if(x==null)return false;
                    cert=x.GetRawCertData();pin=Preferences.Hash(cert);
                    bool accepted=Pref.KnownOrNew(pin);
                    if(!accepted && x.Subject=="CN=ShengDu" && epoch==id)Status=State.Replaced;
                    return accepted;
                })){
                    tls.AuthenticateAsClient("shengdu.local",null,SslProtocols.Tls12,false);
                    if(cert==null||pin==null || !tls.IsEncrypted || epoch!=id)return false;
                    byte[] token=Pref.KeyFor(pin);if(token==null)return false;
                    Socket udp=null;
                    try{
                        int udpPort=0;
                        try {
                            udp=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
                            target.Link.Bind(udp);udp.ReceiveBufferSize=256*1024;udp.ReceiveTimeout=550;
                            udp.Connect(target.Remote);udpPort=((IPEndPoint)udp.LocalEndPoint).Port;
                        }catch{if(udp!=null)udp.Dispose();udp=null;}
                        byte[] hello=new byte[38];hello[0]=83;hello[1]=68;hello[2]=49;hello[3]=(byte)(48+version);
                        Buffer.BlockCopy(token,0,hello,4,32);hello[36]=(byte)(udpPort>>8);hello[37]=(byte)udpPort;
                        tls.Write(hello,0,hello.Length);tls.Flush();
                        int reply;
                        try{reply=tls.ReadByte();}
                        catch(IOException){if(linked && id==epoch)throw new Legacy();throw;}
                        if(reply<0 && linked)throw new Legacy();
                        Address=target.Peer.ToString();Hotspot=target.IsGateway;
                        if(reply=='P'){
                            Code=Verification(cert,token);Status=State.Pair;tls.ReadTimeout=67000;
                            reply=tls.ReadByte();
                            if(reply=='V'){
                                lock(gate){
                                    if(epoch!=id)return false;
                                    try{Pref.Accept(pin,token,Address);}catch(IOException){Halt(State.SaveError,id);return false;}
                                }
                                Byte(tls,'Y');reply=tls.ReadByte();
                            }
                        }
                        if(reply=='N'){Halt(State.Refused,id);return false;}
                        if(reply=='X'){if(!Pref.Paired){Halt(State.Different,id);}return false;}
                        if(reply!='O' || epoch!=id)return false;
                        tls.ReadTimeout=6500;
                        byte[] key=new byte[16],cookie=new byte[20];
                        Read(tls,key,0,16);Read(tls,cookie,4,16);
                        cookie[0]=83;cookie[1]=68;cookie[2]=80;cookie[3]=49;
                        lock(gate){
                            if(epoch!=id || !Pref.RememberAddress(pin,token,Address))return false;
                        }
                        VolumeLinked=linked;Modern=version>=3;
                        Listen(tls,tcp,udp,key,cookie,id);
                        return true;
                    } finally{if(udp!=null)udp.Close();}
                }
            }
        }
        volatile AutoResetEvent signal;
        sealed class Channel {
            public volatile bool Ended;
            public long Latest;
            public volatile int Acknowledged;
            public readonly Stopwatch Clock=Stopwatch.StartNew();
            public readonly Jitter Playback=new Jitter();
        }
        void Listen(SslStream tls,Socket tcp,Socket udp,byte[] key,byte[] reg,int id) {
            Channel ch=new Channel();Audio=ch.Playback;Apply();
            var path=new Transport(udp!=null,Modern);
            bool canReturn=Modern;
            Returns=0;Validating=false;Paused=false;Compatibility=path.Reliable;Status=State.Live;LastFailure="";Code="";
            var kick=new AutoResetEvent(false);signal=kick;
            Thread data=null;
            if(udp!=null) {
                data=new Thread(delegate(){
                    try{
                        using(NativeGcm decrypt=new NativeGcm(key)){
                            byte[] wire=new byte[1152],pcm=new byte[960];
                            while(!ch.Ended){
                                int length,seq;
                                try{length=udp.Receive(wire);}catch(SocketException e){
                                    if(ch.Ended)break;
                                    if(e.SocketErrorCode==SocketError.TimedOut || e.SocketErrorCode==SocketError.ConnectionReset || e.SocketErrorCode==SocketError.MessageSize)continue;
                                    if(canReturn && TransientNetworkError(e.SocketErrorCode)){
                                        if(!path.Reliable){path.Failed(false);kick.Set();}
                                        Thread.Sleep(150);
                                        continue;
                                    }
                                    break;
                                }
                                if(Paused || !decrypt.Open(wire,length,pcm,out seq))continue;
                                long now=ch.Clock.ElapsedMilliseconds;
                                if(!path.OnDatagram(seq,now))continue;
                                if(seq>=0)Interlocked.Exchange(ref ch.Latest,now);
                                ch.Playback.Push(seq,pcm);
                            }
                        }
                    }catch{}finally{
                        if(!ch.Ended){path.Failed(true);try{kick.Set();}catch(ObjectDisposedException){}}
                    }
                }){IsBackground=true,Name="UDP audio",Priority=ThreadPriority.AboveNormal};
                data.Start();
            }
            Thread commands=new Thread(delegate(){
                try{
                    bool wasPaused=false;
                    long registerAfter=0;
                    byte[] control=new byte[6];
                    while(!ch.Ended && epoch==id && !stop.WaitOne(0)){
                        long ms=ch.Clock.ElapsedMilliseconds;bool paused=Paused;
                        if(wasPaused!=paused){
                            ch.Playback.Flush();Interlocked.Exchange(ref ch.Latest,ms);
                            wasPaused=paused;
                        }
                        long quiet=ms-Interlocked.Read(ref ch.Latest);
                        if(!paused && quiet>6500)break;
                        if(!paused && ms>=registerAfter && path.Available && (canReturn || !path.Reliable)) {
                            try{udp.Send(reg);}catch(SocketException){path.Failed(false);}
                            registerAfter=ms+380;
                        }
                        if(paused)registerAfter=0;
                        int command=path.Next(ms,paused);
                        if(command==Transport.Udp && Compatibility){
                            ch.Playback.RealtimeRestored();Returns++;
                        }
                        Validating=command==Transport.Trial;
                        Compatibility=path.Reliable;
                        if(VolumeLinked){
                            int ack=ch.Acknowledged;
                            control[0]=(byte)command;control[1]=(byte)(Pref.Muted?0:Pref.Volume);
                            control[2]=(byte)(ack>>24);control[3]=(byte)(ack>>16);control[4]=(byte)(ack>>8);control[5]=(byte)ack;
                            tls.Write(control,0,6);tls.Flush();
                        }else Byte(tls,command);

                        if(!paused && Output==null)Output=new Speakers(ch.Playback);
                        if(paused && Output!=null){var s=Output;Output=null;s.Dispose();}
                        long due=ch.Clock.ElapsedMilliseconds+(paused?650:command==Transport.Trial?110:command==Transport.Udp?170:420);
                        while(!ch.Ended){
                            int wait=path.WaitTime(ch.Clock.ElapsedMilliseconds,due);
                            if(wait==0 || kick.WaitOne(wait))break;
                        }
                    }
                }catch{}finally{if(!ch.Ended)try{tcp.Close();}catch{}}
            }){IsBackground=true,Name="Playback state"};
            commands.Start();
            try{
                byte[] header=new byte[4],pcm=new byte[960];
                while(epoch==id && !stop.WaitOne(0)){
                    int kind=tls.ReadByte();
                    if(kind=='H'){
                        int m=tls.ReadByte();
                        if(!path.Reliable && ((m==2 && !canReturn) || (m==5 && canReturn))){path.Failed(false);kick.Set();}
                        if(m<1 || m>(canReturn?5:3))break;
                    }else if(kind=='L' && VolumeLinked){
                        Read(tls,header,0,4);
                        int revision=Number(header),value=tls.ReadByte();
                        if(value<0 || value>100 || revision<=ch.Acknowledged)break;
                        Pref.Muted=false;Pref.Volume=value;
                        ch.Playback.Volume=value;ch.Acknowledged=revision;kick.Set();
                        Action changed=VolumeChanged;if(changed!=null)changed();
                    }else if(kind=='D'){
                        Read(tls,header,0,4);Read(tls,pcm,0,960);
                        int seq=Number(header);if(seq<0)break;
                        if(!Paused){
                            path.OnReliable(seq);
                            Interlocked.Exchange(ref ch.Latest,ch.Clock.ElapsedMilliseconds);
                            ch.Playback.PushReliable(seq,pcm);
                        }
                    }else break;
                }
            } finally{
                ch.Ended=true;signal=null;kick.Set();
                try{if(udp!=null)udp.Close();tcp.Close();}catch{}
                if(commands.Join(2000))kick.Dispose();if(data!=null)data.Join(1000);
            }
        }
        // Some drivers briefly report a network error on a still-open UDP socket during roaming.
        internal static bool TransientNetworkError(SocketError code){
            switch(code){
                case SocketError.NetworkDown:case SocketError.NetworkUnreachable:case SocketError.NetworkReset:
                case SocketError.HostDown:case SocketError.HostUnreachable:case SocketError.AddressNotAvailable:
                case SocketError.NoBufferSpaceAvailable:case SocketError.WouldBlock:case SocketError.TryAgain:return true;
                default:return false;
            }
        }
        public void Dispose(){
            lock(gate){if(disposed)return;disposed=true;}
            if(testEndpoints==null){
                try{NetworkChange.NetworkAddressChanged-=AddressChanged;}catch{}
                try{NetworkChange.NetworkAvailabilityChanged-=AvailabilityChanged;}catch{}
                try{SystemEvents.PowerModeChanged-=PowerChanged;}catch{}
            }
            stop.Set();Retry(false);
            if(thread.Join(2800)){stop.Dispose();search.Dispose();}
        }
    }
}
