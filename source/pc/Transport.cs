using System;

namespace ShengDu {
    // The commands thread owns transitions. The receive threads only report authenticated frames.
    // During validation TCP remains the only playback source. Both paths share one media timeline.
    internal sealed class Transport {
        internal const int Udp=1, Tcp=2, Pause=3, Trial=4;
        readonly object gate=new object();
        readonly bool supported;
        bool enabled,wasPaused,failed,seen;
        int choice,high=-1,tcpHigh=-1,probeCount,firstTrial,trialReceived,failures;
        long lastGood,probeAt=-1,probeSince,trialStarted,trialFirst=-1,trialLast,eligible,lastReturn=-60000;
        bool badTrial;
        public Transport(bool udp,bool canReturn) {
            supported=canReturn;
            enabled=udp;
            choice=udp?Udp:Tcp;
        }
        public bool Available {get{lock(gate)return enabled;}}
        public bool Reliable {get{lock(gate)return choice!=Udp;}}
        public void Failed(bool permanent) {
            lock(gate){failed=true;if(permanent)enabled=false;}
        }
        public void OnReliable(int seq) {
            lock(gate){if(seq>tcpHigh)tcpHigh=seq;}
        }
        // A packet must be both authentic and recent. Old, reordered, and FEC packets
        // must never count towards validation or extend the loss timer.
        public bool OnDatagram(int seq,long now) {
            lock(gate) {
                if(wasPaused || !enabled)return false;
                if(seq<0 || seq<=high)return choice==Udp;
                high=seq;
                if(choice==Udp){lastGood=now;seen=true;return true;}
                if(!supported || now<eligible || seq<tcpHigh-30 || seq>tcpHigh+60)return false;
                if(choice==Tcp) {
                    if(probeAt<0 || now-probeAt>900){
                        probeCount=1;probeSince=probeAt=now;
                    }else if(now-probeAt>=240){
                        probeCount++;probeAt=now;
                    }
                }else{
                    if(trialFirst<0){firstTrial=seq;trialFirst=now;}
                    else if(now-trialLast>95)badTrial=true;
                    trialLast=now;trialReceived++;
                }
                return false;
            }
        }
        private void ResetProbes(){
            probeCount=trialReceived=0;probeAt=trialFirst=-1;badTrial=false;
        }
        private void Fallback(long now,bool retry){
            choice=Tcp;ResetProbes();
            if(retry)failures=Math.Min(4,failures+1);else failures=0;
            eligible=now+(retry?(1000L<<failures):300L);
        }
        // Only the receiver needs to wake for an outage. This does not increase the phone's control traffic.
        private long Deadline {get{return lastGood+(!seen?860:supported?80:260);}}
        public int WaitTime(long now,long controlDue){
            lock(gate){
                long until=choice==Udp && !wasPaused?Math.Min(controlDue,Deadline):controlDue;
                return (int)Math.Max(0,until-now);
            }
        }
        public int Next(long now,bool paused) {
            lock(gate){
                if(paused!=wasPaused){
                    if(choice==Trial)choice=Tcp;
                    wasPaused=paused;ResetProbes();lastGood=now;seen=false;
                    high=Math.Max(high,tcpHigh);
                }
                if(paused)return Pause;
                if(failed || !enabled){
                    if(choice!=Tcp)Fallback(now,choice==Trial||now-lastReturn<8000);
                    else ResetProbes();
                    failed=false;
                }
                if(choice==Udp){
                    if(seen && now-lastReturn>12000)failures=0;
                    if(now>=Deadline)Fallback(now,now-lastReturn<8000);
                }else if(enabled && supported && choice==Tcp){
                    // A single packet or a delayed burst is not enough to reopen the low latency path.
                    if(probeCount>=4 && probeAt-probeSince>=1050 && now-probeAt<=640) {
                        choice=Trial;trialStarted=now;ResetProbes();
                    }
                }else if(choice==Trial) {
                    if(badTrial || now-trialStarted>1650 || (trialFirst>=0 && now-trialLast>100)) {
                        Fallback(now,true);
                    }else if(trialFirst>=0 && trialLast-trialFirst>=800 && now-trialLast<75){
                        long span=high-firstTrial+1;
                        long duration=trialLast-trialFirst;
                        bool pace=duration*85<=span*500 && span*500<=duration*115;
                        if(trialReceived>=146 && 100L*trialReceived>=96L*span && pace){
                            choice=Udp;lastGood=lastReturn=now;seen=true;ResetProbes();
                        }else Fallback(now,true);
                    }
                }
                return choice;
            }
        }
    }
}
