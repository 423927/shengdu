package cn.shengdu.audio;

import java.net.*;
import java.util.*;

final class Network {
    private static InterfaceAddress[] nets=new InterfaceAddress[0];
    private static long refreshed;
    static boolean privateV4(InetAddress a) {
        if(!(a instanceof Inet4Address))return false;
        byte[] b=a.getAddress();
        return a.isSiteLocalAddress() || a.isLinkLocalAddress() ||
            ((b[0]&255)==100 && (b[1]&0xc0)==64);
    }
    private static int rank(InterfaceAddress i) {
        try{
            String n=NetworkInterface.getByInetAddress(i.getAddress()).getName().toLowerCase(Locale.US);
            if(n.contains("ap") || n.contains("swlan"))return 0;
            if(n.contains("wlan") || n.contains("wifi"))return 1;
            if(n.contains("rndis") || n.contains("usb") || n.contains("eth"))return 2;
        }catch(Exception ignored){}
        return 3;
    }
    static synchronized InterfaceAddress[] addresses() {
        long now=System.nanoTime();if(refreshed!=0 && now-refreshed<2500000000L)return nets;
        ArrayList<InterfaceAddress> found=new ArrayList<>();
        try{
            Enumeration<NetworkInterface> it=NetworkInterface.getNetworkInterfaces();
            while(it!=null && it.hasMoreElements()){
                NetworkInterface ni=it.nextElement();String name=ni.getName().toLowerCase(Locale.US);
                if(name.startsWith("rmnet")||name.startsWith("ccmni")||name.startsWith("pdp")||
                   name.startsWith("tun")||name.startsWith("v4-")||name.startsWith("clat")||name.startsWith("dummy")) continue;
                for(InterfaceAddress item:ni.getInterfaceAddresses()) {
                    if(privateV4(item.getAddress()) && item.getNetworkPrefixLength()>0 &&
                       item.getNetworkPrefixLength()<=31)found.add(item);
                }
            }
            Collections.sort(found,(a,b)->Integer.compare(rank(a),rank(b)));
        }catch(Exception ignored){}
        refreshed=now; nets=found.toArray(new InterfaceAddress[0]); return nets;
    }
    static String display() {
        StringBuilder b=new StringBuilder();
        for(InterfaceAddress net:addresses()){
            if(b.length()!=0)b.append("   /   ");
            b.append(net.getAddress().getHostAddress());
        }
        return b.toString();
    }
    static boolean local(InetAddress from){
        if(from.isLoopbackAddress()) return true;
        if(!privateV4(from))return false;
        int addr=Link.get32(from.getAddress(),0); InterfaceAddress[] all=addresses();
        for(InterfaceAddress ip:all){
            int mask=-1<<(32-ip.getNetworkPrefixLength());
            if((addr&mask)==(Link.get32(ip.getAddress().getAddress(),0)&mask))return true;
        }
        // Some OEM builds omit the tethering interface from unprivileged enumeration.
        // Only an authenticated connection can start playback, even on those devices.
        return all.length==0 && from.isSiteLocalAddress();
    }
}
