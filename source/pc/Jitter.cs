using System;
using System.Diagnostics;

namespace ShengDu {
    internal sealed class Stats {
        public int Target,Queued,Received,Recovered,Lost,Starved,Peak,Trimmed;
        public double Jitter,Seconds;
        public bool Playing;
    }
    // Frames are indexed by media time. A delayed packet cannot append stale sound to the queue.
    internal sealed class Jitter {
        const int Frame=240, Samples=480, Slots=512, Mask=Slots-1;
        sealed class Block {
            public readonly short[] Data=new short[Samples];
            public int Number=-1;
        }
        readonly Block[] audio=new Block[Slots], fec=new Block[Slots];
        readonly object sync=new object();
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        int first=-1,last=-1,mode=1,target=50,minPlayable=0;
        int received,recovered,lost,starved,trimmed,peak,lastBad=-1;
        int lastReal=-1;
        double position,smoothed,drift,level,left,right,jitterMs,lastArrival=-1,lastTrouble,decayAt,peakAt;
        bool started,bridging;
        int blend;
        volatile int gain=80;
        public int Volume {get{return gain;} set{gain=Math.Max(0,Math.Min(100,value));}}
        public Jitter(){
            for(int i=0;i<Slots;i++){audio[i]=new Block();fec[i]=new Block();}
        }
        public int Mode {
            get{lock(sync)return mode;}
            set{lock(sync){mode=Math.Max(0,Math.Min(2,value));target=Floor;drift=0;decayAt=lastTrouble=Now;}}
        }
        int Floor {get{return mode==0?25:mode==2?120:50;}}
        int Max {get{return mode==0?25:400;}}
        double Now {get{return elapsed.Elapsed.TotalMilliseconds;}}
        int Ahead {get{return last<0 ? 0 : Math.Max(0,(int)Math.Round(((last+1.0)*Frame-position)/48.0));}}
        public void Flush() {
            lock(sync){
                for(int i=0;i<Slots;i++)audio[i].Number=fec[i].Number=-1;
                minPlayable=0;first=last=lastReal=lastBad=-1;position=0;started=false;level=left=right=0;
                smoothed=drift=0;bridging=false;lastArrival=-1;peak=0;blend=0;
            }
        }
        public Stats Snapshot() {
            lock(sync)return new Stats{Target=target,Queued=Ahead,Received=received,Recovered=recovered,Lost=lost,
                Starved=starved,Trimmed=trimmed,Peak=Now-peakAt<240?peak:0,Jitter=jitterMs,Playing=started,Seconds=Now/1000};
        }
        public void PushReliable(int sequence,byte[] bytes){
            lock(sync){
                // After a path outage, start on the first available frame rather than playing an empty gap again.
                if(!started && last>=0 && sequence>last && Ahead==0){
                    // The underrun already raised the adaptive target. Do not count the same gap twice.
                    lastArrival=-1;
                    if(sequence>last+1){
                        lost+=sequence-last-1;minPlayable=sequence;
                        first=last=lastReal=-1;smoothed=drift=0;bridging=false;
                    }
                }
                Push(sequence,bytes,Now);
            }
        }
        public void RealtimeRestored(){
            lock(sync){
                // Preserve the selected profile, timeline and PCM queue across a successful handover.
                int next=Math.Max(Floor,target-20);
                target=Math.Min(target,Math.Max(next,Ahead-35));decayAt=Now;
            }
        }
        public void Push(int sequence,byte[] bytes){Push(sequence,bytes,Now);}
        public void Push(int sequence,byte[] bytes,double ms){
            lock(sync){
                int id=sequence&0x7fffffff;
                if(id>0x7fffff00 || (last>=0 && id<last-Slots+8))return;
                if(sequence<0) {
                    if((id%6)>1 || id+4<minPlayable)return;
                    Block parity=fec[id&Mask];parity.Number=id;
                    Buffer.BlockCopy(bytes,0,parity.Data,0,960);Repair(id);return;
                }
                if(id<minPlayable || audio[id&Mask].Number==id)return;
                Block block=audio[id&Mask];block.Number=id;
                Buffer.BlockCopy(bytes,0,block.Data,0,960);received++;
                if(id>lastReal){
                    if(lastArrival>=0) {
                        double gap=ms-lastArrival;
                        double deviation=Math.Abs(gap-5.0*(id-lastReal));
                        jitterMs+=.035*(Math.Min(400,deviation)-jitterMs);
                        if(gap>Math.Max(32,target-10) && id-lastReal<=4 && gap<1200 && mode!=0) {
                            Raise(ms,(int)gap+20);
                        }
                    }
                    lastArrival=ms;lastReal=id;
                }
                Mark(id);
                Repair(id-id%6+(id&1));
                if(ms-lastTrouble>25000 && ms-decayAt>6500 && target>Floor) {
                    target=Math.Max(Floor,target-(target>150?25:10));decayAt=ms;
                }
            }
        }
        void Mark(int n){
            if(n>last)last=n;
            if(first<0 || (!started && n<first && n>=minPlayable)){first=n;position=(double)n*Frame;}
        }
        void Raise(double ms,int desired) {
            target=Math.Max(target, Math.Min(Max,((desired+9)/10)*10));
            lastTrouble=ms;
        }
        void Repair(int group) {
            Block p=fec[group&Mask];if(p.Number!=group)return;
            int missing=-1;
            for(int i=group;i<=group+4;i+=2) {
                if(audio[i&Mask].Number!=i){if(missing!=-1)return;missing=i;}
            }
            if(missing<minPlayable || missing<0)return;
            Block dst=audio[missing&Mask];
            if(dst.Number>missing)return;
            Array.Copy(p.Data,dst.Data,Samples);
            for(int i=group;i<=group+4;i+=2)if(i!=missing){
                short[] b=audio[i&Mask].Data;
                for(int j=0;j<Samples;j++)dst.Data[j]^=b[j];
            }
            dst.Number=missing;recovered++;Mark(missing);
        }
        static short Clamp(double n){return (short)(n>32767?32767:n< -32768?-32768:n);}
        public void Pull(short[] dst,int frames){Pull(dst,frames,Now);}
        public void Pull(short[] dst,int frames,double now){
            lock(sync){
                int queued=Ahead;
                if(!started) {
                    if(queued<target || last<0){
                        Array.Clear(dst,0,frames*2);return;
                    }
                    started=true;smoothed=queued;drift=0;blend=96;
                }
                if(queued>target+Math.Max(55,target/2) || queued>480) {
                    // Account for the output block consumed immediately below after a catch-up burst.
                    int reserve=mode==0?Math.Min(10,frames/48):0;
                    position=Math.Max(position, (last+1.0)*Frame-(target+reserve)*48.0);
                    smoothed=target;queued=Ahead;blend=160;trimmed++;
                }
                // Slow resampling follows the device clocks. Fast correction is reserved for large queue changes.
                smoothed+=Math.Min(.15,frames/48000.0*.85)*(queued-smoothed);
                double delta=smoothed-target;
                // Normal one-packet timing uncertainty must not continuously resample the signal.
                delta=Math.Sign(delta)*Math.Max(0,Math.Abs(delta)-3.0);
                double wanted=Math.Max(-.003,Math.Min(.003,delta*.00016));
                if(Math.Abs(delta)>20)wanted=delta>0?.008:-.006;
                drift+=.06*(wanted-drift);
                double step=1.0+drift,volume=gain/100.0;
                int top=0;
                for(int i=0;i<frames;i++){
                    int id=(int)(position/Frame);
                    int offset=(int)(position-(double)id*Frame);
                    if(id>last){
                        started=false;starved++;
                        minPlayable=last+1;position=(double)minPlayable*Frame;
                        if(mode!=0)Raise(now,target+Math.Max(20,target/4));
                        int n=Math.Min(100,frames-i);
                        for(int k=0;k<n;k++){
                            double scale=(n-1-k)/(double)n;
                            dst[(i+k)*2]=Clamp(left*scale*level);
                            dst[(i+k)*2+1]=Clamp(right*scale*level);
                        }
                        Array.Clear(dst,2*(i+n),2*(frames-i-n));
                        left=right=0;peak=0;return;
                    }
                    Block a=audio[id&Mask];
                    if(a.Number==id) {
                        if(bridging){bridging=false;blend=72;}
                        int at=offset*2;
                        double x=a.Data[at],y=a.Data[at+1];
                        double fraction=position-Math.Floor(position);
                        if(fraction>1e-7){
                            Block b=offset==Frame-1?audio[(id+1)&Mask]:a;
                            int j=offset==Frame-1?0:at+2;
                            if(b.Number==(offset==Frame-1?id+1:id)){
                                x+=(b.Data[j]-x)*fraction;y+=(b.Data[j+1]-y)*fraction;
                            }
                        }
                        if(blend>0){
                            double factor=1.0/Math.Max(1,blend*.18);
                            x=left+(x-left)*factor;y=right+(y-right)*factor;blend--;
                        }
                        left=x;right=y;
                    } else {
                        if(id!=lastBad){lost++;lastBad=id;}
                        bridging=true;left*=.968;right*=.968;
                        if(Math.Abs(left)<.5)left=0;if(Math.Abs(right)<.5)right=0;
                    }
                    level+=(volume-level)*.012;
                    if(Math.Abs(volume-level)<.00001)level=volume;
                    int abs=(int)Math.Max(Math.Abs(left),Math.Abs(right));if(abs>top)top=abs;
                    dst[i*2]=Clamp(left*level);dst[i*2+1]=Clamp(right*level);
                    position+=step;
                }
                minPlayable=(int)(position/Frame);
                if(now-peakAt>100)peak=top;else peak=Math.Max(peak,top);
                if(now-peakAt>100)peakAt=now;
            }
        }
    }
}
