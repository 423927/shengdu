using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;

namespace ShengDu {
    internal sealed class Route {
        public const int Port=39186;
        public IPAddress Local,Gateway,Mask;
        public int Index;
        public bool Wifi;
        public string Name;
        public static bool Private(IPAddress a){
            if(a==null || a.AddressFamily!=AddressFamily.InterNetwork)return false;
            byte[] b=a.GetAddressBytes();
            return b[0]==10 || b[0]==192 && b[1]==168 || b[0]==172 && b[1]>=16 && b[1]<32 ||
                   b[0]==169 && b[1]==254 || b[0]==100 && b[1]>=64 && b[1]<=127;
        }
        public static bool Valid(string value,out IPAddress addr){
            addr=null;IPAddress a;
            if(string.IsNullOrWhiteSpace(value)||!IPAddress.TryParse(value.Trim(),out a)||a.ToString()!=value.Trim()||!Private(a))return false;
            addr=a;return true;
        }
        public IPAddress Broadcast {
            get{
                byte[] b=Local.GetAddressBytes(),mask=Mask.GetAddressBytes();
                for(int i=0;i<4;i++)b[i]|=(byte)~mask[i];
                return new IPAddress(b);
            }
        }
        public bool OnLink(IPAddress peer) {
            if(peer==null || Local.Equals(peer) || !Private(peer))return false;
            byte[] a=peer.GetAddressBytes(), b=Local.GetAddressBytes(),m=Mask.GetAddressBytes();
            bool host=false;
            for(int i=0;i<4;i++){
                if((a[i]&m[i])!=(b[i]&m[i]))return false;
                if((a[i]&~m[i])!=0)host=true;
            }
            return host && !Broadcast.Equals(peer);
        }
        public static List<Route> All(){
            List<Route> routes=new List<Route>();
            try{
                foreach(NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces()){
                    try{
                        bool wifi=nic.NetworkInterfaceType==NetworkInterfaceType.Wireless80211;
                        if(nic.OperationalStatus!=OperationalStatus.Up ||
                            (!wifi && nic.NetworkInterfaceType!=NetworkInterfaceType.Ethernet &&
                            nic.NetworkInterfaceType!=NetworkInterfaceType.GigabitEthernet))continue;
                        string desc=(nic.Name+" "+nic.Description).ToLowerInvariant();
                        if(new[]{"virtual","hyper-v","vmware","vpn","wintun","wireguard","tap-windows","tailscale","zerotier","loopback","clash","bluetooth","vethernet"}.Any(w=>desc.Contains(w)))continue;
                        IPInterfaceProperties info=nic.GetIPProperties();
                        int num=info.GetIPv4Properties().Index;
                        foreach(UnicastIPAddressInformation ip in info.UnicastAddresses) {
                            if(!Private(ip.Address) || ip.IPv4Mask==null || ip.IPv4Mask.Equals(IPAddress.Any))continue;
                            Route r=new Route{Wifi=wifi,Local=ip.Address,Index=num,Mask=ip.IPv4Mask,Name=nic.Name};
                            r.Gateway=info.GatewayAddresses.Select(z=>z.Address).FirstOrDefault(z=>r.OnLink(z));
                            routes.Add(r);
                        }
                    }catch{}
                }
            }catch{}
            return routes.OrderByDescending(x=>(x.Wifi?2:0)+(x.Gateway!=null?1:0)).ToList();
        }
        public void Bind(Socket socket) {
            if(Index!=0)try{socket.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(Index));}catch(SocketException){}
            socket.Bind(new IPEndPoint(Local,0));
        }
        // No interface yet (null) is different from a usable interface with no replies.
        public static List<Endpoint> Find(Preferences pref,int round){
            var routes=All();
            return routes.Count==0?null:Candidates(pref,round,routes,Discover);
        }
        internal static List<Endpoint> Candidates(Preferences pref,int round,IEnumerable<Route> routes,
                Func<Route,List<IPAddress>,List<IPAddress>> discover){
            var responses=new List<Endpoint>();var direct=new List<Endpoint>();
            if(!pref.Ready)return responses;
            IPAddress manual,last; Valid(pref.Manual,out manual);Valid(pref.Last,out last);
            bool paired=pref.Paired;
            // A manual address restricts first pairing. For a remembered phone it is
            // a hint only. A stale address must not block a different hotspot.
            bool onlyManual=manual!=null && !paired;
            foreach(Route route in routes) {
                bool hasManual=route.OnLink(manual),hasLast=route.OnLink(last);
                if(onlyManual && !hasManual)continue;
                var targets=new List<IPAddress>();
                if(hasManual)targets.Add(manual);
                if(!onlyManual){
                    if(hasLast && !targets.Contains(last))targets.Add(last);
                    if(route.OnLink(route.Gateway) && !targets.Contains(route.Gateway))targets.Add(route.Gateway);
                    targets.Add(route.Broadcast);
                }
                var found=discover(route,targets);
                foreach(var addr in found.Distinct()){
                    if(route.OnLink(addr) && (!onlyManual || addr.Equals(manual)))
                        responses.Add(new Endpoint(route,addr,Port));
                }
                // Give a responding phone priority over an old DHCP address.
                // On networks with no UDP discovery, also try known local addresses directly.
                foreach(var dest in targets){
                    if(!route.OnLink(dest) || found.Contains(dest))continue;
                    bool early=paired && round<4 && (dest.Equals(last) || !hasLast);
                    if(dest.Equals(manual) || early || round%4==0 || paired && dest.Equals(last) && round%2==0)
                        direct.Add(new Endpoint(route,dest,Port));
                }
            }
            Func<Endpoint,int> rank=z=>z.Peer.Equals(manual)?2:z.Peer.Equals(last)?1:0;
            return responses.OrderByDescending(rank).Concat(direct.OrderByDescending(rank)).ToList();
        }
        static List<IPAddress> Discover(Route route,List<IPAddress> targets){
            var found=new List<IPAddress>();
            try{
                using(Socket s=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){
                    route.Bind(s);s.EnableBroadcast=true;
                    try{s.IOControl((IOControlCode)(-1744830452),new byte[4],null);}catch{}
                    byte[] req=Preferences.Random(12);
                    req[0]=83;req[1]=68;req[2]=63;req[3]=49;
                    foreach(IPAddress ip in targets)try{s.SendTo(req,new IPEndPoint(ip,Port));}catch{}
                    req[2]=33;
                    byte[] reply=new byte[64];EndPoint from=new IPEndPoint(IPAddress.Any,0);
                    Stopwatch wait=Stopwatch.StartNew();
                    while(wait.ElapsedMilliseconds<320 && s.Poll(80000,SelectMode.SelectRead)){
                        int length=s.ReceiveFrom(reply,ref from);
                        IPEndPoint remote=(IPEndPoint)from;
                        if(length!=12 || remote.Port!=Port || !route.OnLink(remote.Address))continue;
                        bool right=true;for(int j=0;j<12;j++)if(req[j]!=reply[j])right=false;
                        if(right && !found.Contains(remote.Address))found.Add(remote.Address);
                    }
                }
            }catch{}
            return found;
        }
    }

    internal sealed class Endpoint {
        public readonly Route Link;
        public readonly IPAddress Peer;
        public readonly int Port;
        public Endpoint(Route route,IPAddress peer,int port){Link=route;Peer=peer;Port=port;}
        public bool IsGateway {get{return Peer.Equals(Link.Gateway);}}
        public IPEndPoint Remote {get{return new IPEndPoint(Peer,Port);}}
    }
}
