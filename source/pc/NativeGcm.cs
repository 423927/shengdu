using System;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ShengDu {
    // Windows CNG authenticates each independent UDP datagram, including the counter in the nonce.
    internal sealed unsafe class NativeGcm : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct AuthInfo {
            public uint size,version;
            public byte* nonce; public uint nonceLen;
            public byte* aad; public uint aadLen;
            public byte* tag; public uint tagLen;
            public byte* macContext; public uint macLen;
            public uint aadProcessed; public ulong bytes; public uint flags;
        }
        [DllImport("bcrypt.dll", CharSet=CharSet.Unicode)]
        static extern int BCryptOpenAlgorithmProvider(out IntPtr alg,string name,string impl,int flags);
        [DllImport("bcrypt.dll", CharSet=CharSet.Unicode)]
        static extern int BCryptSetProperty(IntPtr obj,string prop,byte[] input,int cb,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptGenerateSymmetricKey(IntPtr alg,out IntPtr key,IntPtr obj,int size,byte[] secret,int length,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptDecrypt(IntPtr key,byte* input,int length,ref AuthInfo info,IntPtr iv,int ivLen,byte* output,int cap,out int result,int flags);
        [DllImport("bcrypt.dll")]static extern int BCryptDestroyKey(IntPtr key);
        [DllImport("bcrypt.dll")]static extern int BCryptCloseAlgorithmProvider(IntPtr alg,int flags);
        IntPtr algo, handle;
        static void Check(int rc){if(rc!=0)throw new CryptographicException(rc);}
        public NativeGcm(byte[] key){
            try {
                Check(BCryptOpenAlgorithmProvider(out algo,"AES",null,0));
                byte[] mode=Encoding.Unicode.GetBytes("ChainingModeGCM\0");
                Check(BCryptSetProperty(algo,"ChainingMode",mode,mode.Length,0));
                Check(BCryptGenerateSymmetricKey(algo,out handle,IntPtr.Zero,0,key,key.Length,0));
            } catch { Dispose();throw; }
        }
        public bool Open(byte[] packet,int n,byte[] buffer,out int seq){
            seq=0;
            if((n!=984 && n!=24) || packet[0]!=83 || packet[1]!=68 || packet[2]!=65 || packet[3]!=49)return false;
            byte* nonce=stackalloc byte[12];
            for(int i=0;i<4;i++)nonce[i]=0;
            for(int i=0;i<8;i++)nonce[i+4]=packet[i];
            fixed(byte* p=packet, dst=buffer){
                AuthInfo info=new AuthInfo();
                info.size=(uint)sizeof(AuthInfo);info.version=1;
                info.nonce=nonce;info.nonceLen=12;
                info.tag=p+n-16;info.tagLen=16;
                int got;
                int rc=BCryptDecrypt(handle,p+8,n-24,ref info,IntPtr.Zero,0,dst,buffer.Length,out got,0);
                if(rc!=0 || got!=n-24)return false;
                if(got==0)Array.Clear(buffer,0,960);
                seq=(packet[4]<<24)|(packet[5]<<16)|(packet[6]<<8)|packet[7];
                return true;
            }
        }
        public void Dispose(){
            if(handle!=IntPtr.Zero){BCryptDestroyKey(handle);handle=IntPtr.Zero;}
            if(algo!=IntPtr.Zero){BCryptCloseAlgorithmProvider(algo,0);algo=IntPtr.Zero;}
        }
    }
}
