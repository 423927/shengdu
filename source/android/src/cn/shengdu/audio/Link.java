package cn.shengdu.audio;

import java.io.*;
import java.net.*;
import java.security.*;
import java.util.*;
import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;
import javax.net.ssl.*;

/** One authenticated receiver. No audio is captured while waiting for a listener. */
final class Link implements Closeable {
    static final int PORT=39186, BLOCK=960, MAGIC=0x53443131, MEDIA=0x53444131;
    static final int UDP=1, TCP=2, PAUSE=3, TRIAL=4;
    static final int LINKED=0x53443132, RECOVERY=0x53443133;
    static final SecureRandom RNG=new SecureRandom();
    interface Callbacks {
        boolean local(InetAddress address);
        int trust(byte[] deviceHash); // 0 first use, 1 paired, -1 different device
        void ask(String code, String address);
        void remember(byte[] deviceHash) throws Exception;
        void state(int mode, String address);
        void error(String why);
        void meter(int peak);
        default int savedLevel(){return 100;}
        default void volume(int value,boolean linked){}
        AudioSource source() throws Exception;
    }
    interface AudioSource extends Closeable { void read(byte[] b) throws Exception; }
    final Callbacks cb;
    final byte[] cert;
    final SSLServerSocket listener;
    final DatagramSocket radio;
    volatile boolean closed;
    volatile SSLSocket current;
    volatile int decision;
    volatile boolean pending;
    volatile boolean registered;
    volatile byte[] cookie;
    volatile int udpPort;
    volatile InetAddress peer;
    volatile int mode;
    volatile long lastControl;
    private volatile Thread capture;
    private volatile long generation;
    private volatile int pauseCount;
    private volatile boolean udpBroken;
    private volatile boolean linked;
    private volatile long lastRegistration;
    private volatile int volume=100,changed,sent;
    private final Object levelLock=new Object();

    void adjust(int desired){
        synchronized(levelLock){
            if(mode==0 || closed)return;
            int value=Math.min(100,Math.max(0,desired));
            if(value!=volume){volume=value;changed++;cb.volume(value,linked);}
        }
    }
    private void syncLevel(int value,int ack){
        synchronized(levelLock){
            if(changed==ack && value!=volume){volume=value;cb.volume(value,true);}
        }
    }
    private void sendLevel(DataOutputStream out)throws IOException {
        if(!linked || changed==sent)return;
        int revision,value;
        synchronized(levelLock){revision=changed;value=volume;}
        synchronized(out){out.write('L');out.writeInt(revision);out.write(value);out.flush();}
        sent=revision;
    }

    Link(SSLContext ctx, byte[] certificate, Callbacks events) throws IOException {
        cb=events; cert=certificate;
        listener=(SSLServerSocket)ctx.getServerSocketFactory().createServerSocket();
        listener.setReuseAddress(true);
        listener.setEnabledProtocols(new String[]{"TLSv1.2"});
        listener.bind(new InetSocketAddress("0.0.0.0",PORT),3);
        DatagramSocket s=null;
        try { s=new DatagramSocket(new InetSocketAddress("0.0.0.0",PORT)); }
        catch (IOException ignored) { /* A filtered or occupied UDP port still permits TLS. */ }
        radio=s;
    }

    static Thread worker(String name, Runnable r) {
        Thread t=new Thread(r,name); t.setDaemon(true); t.start(); return t;
    }
    static int get32(byte[] a,int p) {
        return ((a[p]&255)<<24)|((a[p+1]&255)<<16)|((a[p+2]&255)<<8)|(a[p+3]&255);
    }
    static void put32(byte[] a,int p,int n) {
        a[p]=(byte)(n>>>24); a[p+1]=(byte)(n>>>16); a[p+2]=(byte)(n>>>8); a[p+3]=(byte)n;
    }
    static String code(byte[] cert, byte[] secret) throws Exception {
        MessageDigest sha=MessageDigest.getInstance("SHA-256");
        sha.update(cert);
        return String.format(Locale.US,"%06d",(get32(sha.digest(secret),0)&0x7fffffff)%1000000);
    }
    private void datagrams() {
        byte[] b=new byte[64]; DatagramPacket packet=new DatagramPacket(b,b.length);
        while (!closed) {
            try {
                packet.setLength(b.length); radio.receive(packet);
                int n=packet.getLength();
                InetAddress from=packet.getAddress();
                if(n==12 && get32(b,0)==0x53443f31 && cb.local(from)) {
                    b[2]='!'; radio.send(packet);
                } else if(n==20 && get32(b,0)==0x53445031 && from.equals(peer)) {
                    byte[] c=cookie;
                    if(c==null || packet.getPort()!=udpPort) continue;
                    int diff=0;
                    for(int i=0;i<16;i++) diff|=b[i+4]^c[i];
                    if(diff==0 && c==cookie){
                        lastRegistration=System.nanoTime();registered=true;udpBroken=false;
                    }
                }
            } catch (IOException e) {
                if (closed || radio.isClosed()) break;
                udpBroken=true;
                try {Thread.sleep(150);} catch(InterruptedException ignored) {break;}
            }
        }
    }
    void run() {
        if(radio!=null)worker("Discovery",this::datagrams);
        while(!closed) {
            try(SSLSocket s=(SSLSocket)listener.accept()) {
                if(closed || !cb.local(s.getInetAddress()))continue;
                current=s; s.setSoTimeout(4500); s.setTcpNoDelay(true); s.setSendBufferSize(24576);
                s.startHandshake();
                serve(s);
            } catch(Exception ex) {
                if(!closed && listener.isClosed()) { cb.error("连接服务已关闭，请重新开始"); break; }
            } finally {
                generation++; pending=false; mode=0; registered=false; cookie=null; peer=null;
                Thread t=capture;
                if(t!=null) {
                    t.interrupt();
                    try { t.join(1200); }catch(InterruptedException ignored){}
                    capture=null;
                }
                current=null;
                if(!closed) cb.state(0,"");
            }
        }
    }
    void decide(boolean yes) { if(pending)decision=yes?1:-1; }
    private void serve(final SSLSocket socket) throws Exception {
        DataInputStream in=new DataInputStream(socket.getInputStream());
        final DataOutputStream out=new DataOutputStream(socket.getOutputStream());
        int version=in.readInt();
        if(version!=MAGIC && version!=LINKED && version!=RECOVERY)return;
        final boolean modern=version==RECOVERY;
        byte[] auth=new byte[32]; in.readFully(auth);
        int port=in.readUnsignedShort();
        byte[] keyHash=MessageDigest.getInstance("SHA-256").digest(auth);
        int trust=cb.trust(keyHash);
        final String addr=socket.getInetAddress().getHostAddress();
        if(trust<0) { out.write('X');out.flush();return; }
        if(trust==0) {
            decision=0; pending=true;
            out.write('P');out.flush();
            cb.ask(code(cert,auth),addr);
            long until=System.nanoTime()+60000000000L;
            socket.setSoTimeout(220);
            while(decision==0 && !closed && System.nanoTime()<until){
                try { in.read(); return; }
                catch(SocketTimeoutException waiting) { /* Poll for a local decision or a closed desktop. */ }
            }
            pending=false;
            if(decision!=1 || closed) {out.write('N');out.flush();return;}
            // The desktop must still be listening before we retain this pairing.
            socket.setSoTimeout(4000); out.write('V');out.flush();
            if(in.readUnsignedByte()!='Y')return;
            cb.remember(keyHash);
        }
        final byte[] key=new byte[16],reg=new byte[16]; RNG.nextBytes(key); RNG.nextBytes(reg);
        peer=socket.getInetAddress(); udpPort=port; registered=false;lastRegistration=0;cookie=reg;
        udpBroken=(radio==null || port==0);
        socket.setSoTimeout(6500);
        out.write('O'); out.write(key); out.write(reg);out.flush();
        lastControl=System.nanoTime();
        final long id=++generation;
        linked=version!=MAGIC; changed=sent=0;
        volume=Math.max(0,Math.min(100,cb.savedLevel()));
        while (!closed && id==generation) {
            int next=in.readUnsignedByte();
            if(linked){
                int value=in.readUnsignedByte(),ack=in.readInt();
                if(value>100)return;
                if(mode==0)volume=value;else syncLevel(value,ack);
            }
            if(mode==0)cb.volume(volume,linked);
            if(next!=UDP && next!=TCP && next!=PAUSE && !(modern && next==TRIAL))return;
            boolean refused=next==UDP && udpBroken;
            if(refused)next=TCP;
            lastControl=System.nanoTime();
            if(next!=mode) {
                int before=mode==TRIAL?TCP:mode;
                int after=next==TRIAL?TCP:next;
                if(next==PAUSE)pauseCount++;
                mode=next;
                if(before!=after)cb.state(after,addr);
                if(capture==null) capture=worker("PlaybackCapture",()->pump(socket,out,key,id,modern));
            }
            synchronized(out) {out.write('H');out.write(modern && refused?5:next);out.flush();}
        }
    }
    private void pump(SSLSocket s,DataOutputStream out,byte[] key,long id,boolean modern) {
        // Keep the last 100 ms in memory. A handover can fill the missing slots in the receiver's
        // timeline without a second capture, changing the normal buffer, or resending over UDP.
        byte[][] recent=new byte[modern?21:1][BLOCK];
        byte[] reliable=new byte[5+BLOCK];
        reliable[0]='D';
        int history=0,segment=pauseCount;
        byte[][] parity={new byte[BLOCK],new byte[BLOCK]};
        int sequence=0,peak=0,fullFrom=-1;
        long probed=0;
        float gain=linked?1f:volume*.01f;
        AudioSource source=null;
        try {
            Encoder enc=new Encoder(key,peer,Math.max(1,udpPort));
            while (!closed && generation==id && mode!=0 && sequence<0x7fffff00) {
                if(System.nanoTime()-lastControl>7500000000L) break;
                int m=mode;
                if(segment!=pauseCount){
                    history=0;fullFrom=-1;segment=pauseCount;
                }
                sendLevel(out);
                if(m==PAUSE || (m==UDP && (!registered || (udpBroken && !modern)))) {
                    if(source!=null){source.close();source=null;}
                    cb.meter(0); Thread.sleep(30); continue;
                }
                if(source==null) {
                    try {source=cb.source();}
                    catch(Exception e) {if(!closed && generation==id)cb.error("无法读取媒体声音，请停止其他录屏后重试");break;}
                }
                byte[] pcm=recent[sequence%recent.length];
                try {source.read(pcm);}
                catch(Exception e) {if(!closed && generation==id)cb.error("系统已中断声音采集，请重新开始");break;}
                m=mode;
                if(closed || generation!=id || m==0 || m==PAUSE || segment!=pauseCount)continue;
                if(!linked && (volume!=100 || gain!=1f)){
                    float next=volume*.01f,step=(next-gain)/240f;
                    for(int i=0;i<BLOCK;i+=4){
                        gain+=step;
                        for(int p=i;p<=i+2;p+=2){
                            int sample=(short)((pcm[p]&255)|(pcm[p+1]<<8));
                            int v=Math.round(sample*gain);pcm[p]=(byte)v;pcm[p+1]=(byte)(v>>8);
                        }
                    }
                    gain=next;
                }
                for(int i=0;i<BLOCK;i+=2)peak=Math.max(peak,Math.abs((short)((pcm[i]&255)|(pcm[i+1]<<8))));
                if(sequence%16==0){cb.meter(peak);peak=0;}
                boolean fallback=m!=UDP || udpBroken;
                long registration=lastRegistration;
                boolean probe=modern && m==TCP && registration!=0 && registration!=probed;
                boolean full=(m==UDP || m==TRIAL) && registered && !udpBroken;
                if(!full)fullFrom=-1;
                if(full || probe){
                    try{
                        if(full && fullFrom<0)fullFrom=sequence;
                        // The same counter is used only once. A full-size probe also tests silence over the real MTU.
                        enc.send(sequence,pcm,probe || m==TRIAL);
                        probed=registration;
                        if(full){
                            byte[] p=parity[sequence&1];
                            if(sequence%6<2)Arrays.fill(p,(byte)0);
                            for(int j=0;j<BLOCK;j++)p[j]^=pcm[j];
                            if(sequence%6>=4 && sequence-4>=fullFrom)
                                enc.send(0x80000000|(sequence-4),p,m==TRIAL);
                        }
                    }catch(Exception failure){
                        fullFrom=-1;probed=registration;udpBroken=true;
                        if(modern)fallback=true;
                    }
                }
                if(fallback){
                    synchronized(out){
                        for(int i=sequence-history;i<=sequence && segment==pauseCount && generation==id;i++){
                            put32(reliable,1,i);
                            System.arraycopy(recent[i%recent.length],0,reliable,5,BLOCK);
                            out.write(reliable);
                        }
                    }
                    history=0;
                }else if(history<recent.length-1)history++;
                sequence++;
            }
        } catch(Exception ignored) {
        } finally {
            if(source!=null)try {source.close();} catch(Exception ignored) {}
            if(generation==id)try{s.close();}catch(Exception ignored){}
        }
    }
    final class Encoder {
        final Cipher cipher;
        final SecretKeySpec keySpec;
        final byte[] iv=new byte[12], wire=new byte[8+BLOCK+16];
        final DatagramPacket packet;
        Encoder(byte[] key,InetAddress to,int port)throws Exception{
            cipher=Cipher.getInstance("AES/GCM/NoPadding");
            keySpec=new SecretKeySpec(key,"AES");
            put32(wire,0,MEDIA);put32(iv,4,MEDIA);
            packet=new DatagramPacket(wire,wire.length,to,port);
        }
        void send(int seq,byte[] b,boolean fullSize)throws Exception{
            put32(iv,8,seq);put32(wire,4,seq);
            cipher.init(Cipher.ENCRYPT_MODE,keySpec,new GCMParameterSpec(128,iv));
            int count=fullSize?BLOCK:0;
            if(!fullSize)for(int i=0;i<b.length;i++)if(b[i]!=0){count=BLOCK;break;}
            int len=cipher.doFinal(b,0,count,wire,8);
            packet.setLength(8+len);radio.send(packet);
        }
    }
    @Override public void close() {
        closed=true; generation++; mode=0;
        try{listener.close();}catch(Exception ignored){}
        if(radio!=null)radio.close();
        SSLSocket s=current;
        if(s!=null)worker("Disconnect",()->{try{s.close();}catch(Exception ignored){}});
        Thread t=capture;if(t!=null)t.interrupt();
    }
}
