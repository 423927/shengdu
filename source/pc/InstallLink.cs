using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace ShengDu {
    internal sealed class InstallLink : IDisposable {
        readonly TcpListener server;
        readonly Route route;
        readonly string path;
        readonly byte[] apk;
        public readonly string Url;
        readonly Thread listener;
        readonly DateTime until;
        volatile bool closed;
        public volatile bool Downloaded;
        public static byte[] Resource(string name) {
            using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
                if(stream==null)throw new FileNotFoundException(name);
                using(var m=new MemoryStream()){stream.CopyTo(m);return m.ToArray();}
            }
        }
        public InstallLink(Route network) {
            route=network;apk=Resource("app.apk");
            server=new TcpListener(route.Local,0);server.Start(3);
            path="/sd/"+BitConverter.ToString(Preferences.Random(16)).Replace("-","").ToLowerInvariant()+"/ShengDu.apk";
            Url="http://"+server.LocalEndpoint+path;
            until=DateTime.UtcNow.AddMinutes(5);
            listener=new Thread(Serve){IsBackground=true,Name="Local APK transfer"};listener.Start();
        }
        public int Remaining {get{return Math.Max(0,(int)Math.Ceiling((until-DateTime.UtcNow).TotalSeconds));}}
        public static BitmapSource Draw(string url) {
            using(var gen=new QRCodeGenerator())
            using(var code=gen.CreateQrCode(url,QRCodeGenerator.ECCLevel.M)){
                int m=code.ModuleMatrix.Count,n=m*5;
                byte[] pixels=new byte[n*n];
                for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                    pixels[y*n+x]=(byte)(code.ModuleMatrix[y/5][x/5]?22:255);
                BitmapSource b=BitmapSource.Create(n,n,96,96,PixelFormats.Gray8,null,pixels,n);b.Freeze();return b;
            }
        }
        void Serve(){
            try{
                while(!closed && Remaining>0){
                    if(!server.Pending()){Thread.Sleep(80);continue;}
                    using(var c=server.AcceptTcpClient())try{
                        IPAddress peer=((IPEndPoint)c.Client.RemoteEndPoint).Address;
                        if(!route.OnLink(peer) && !route.Local.Equals(peer))continue;
                        c.ReceiveTimeout=2200;c.SendTimeout=3500;
                        using(NetworkStream stream=c.GetStream()){
                            byte[] head=new byte[6144];int end=0;
                            while(end<head.Length && !closed){
                                int n=stream.Read(head,end,head.Length-end);if(n==0)break;end+=n;
                                if(Encoding.ASCII.GetString(head,0,end).Contains("\r\n\r\n"))break;
                            }
                            if(closed || Remaining<=0)break;
                            string request=Encoding.ASCII.GetString(head,0,end);
                            string[] first=request.Split('\n')[0].Trim().Split(' ');
                            bool ok=first.Length==3 && first[1]==path && (first[0]=="GET"||first[0]=="HEAD");
                            string header=ok?"HTTP/1.1 200 OK\r\nContent-Type: application/vnd.android.package-archive\r\nContent-Disposition: attachment; filename=\"ShengDu.apk\"\r\nContent-Length: "+apk.Length+"\r\nCache-Control: no-store\r\n":"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n";
                            byte[] bytes=Encoding.ASCII.GetBytes(header+"Connection: close\r\n\r\n");stream.Write(bytes,0,bytes.Length);
                            if(ok && first[0]=="GET"){
                                stream.Write(apk,0,apk.Length);stream.Flush();Downloaded=true;
                            }
                        }
                    }catch{}
                }
            }catch{}finally{try{server.Stop();}catch{}}
        }
        public void Dispose(){closed=true;try{server.Stop();}catch{}}
    }
}
