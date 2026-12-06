using System;

namespace LinkAudioProof {
  // Synthetic PCM framing; this standalone proof never opens an audio endpoint.
  internal sealed class PcmQueue {
    internal const int Milliseconds=20, Samples=960, PcmBytes=Samples*4, PacketBytes=4+PcmBytes, Slots=3;
    readonly object gate=new object();
    readonly byte[][] slots=new byte[Slots][];
    bool enabled, terminal, seen;
    uint last;
    int head, count;
    internal PcmQueue(){for(int i=0;i<Slots;i++)slots[i]=new byte[PcmBytes];}
    internal int Count{get{lock(gate)return count;}}
    internal bool Enable(bool sessionApproved,bool systemAudioApproved){
      lock(gate){if(terminal||!sessionApproved||!systemAudioApproved)return false;enabled=true;return true;}
    }
    internal static void WriteHeader(byte[] packet,uint seq){
      if(packet==null||packet.Length!=PacketBytes)throw new ArgumentException("bad PCM frame");
      packet[0]=(byte)(seq>>24);packet[1]=(byte)(seq>>16);packet[2]=(byte)(seq>>8);packet[3]=(byte)seq;
    }
    static uint ReadSequence(byte[] packet){
      return ((uint)packet[0]<<24)|((uint)packet[1]<<16)|((uint)packet[2]<<8)|packet[3];
    }
    internal bool Push(byte[] packet,int length){
      if(packet==null||length!=PacketBytes||packet.Length<length)return false;
      lock(gate){
        if(!enabled)return false;
        uint seq=ReadSequence(packet);
        if(seen&&unchecked((int)(seq-last))<=0)return false;
        last=seq;seen=true;
        if(count==Slots){head=(head+1)%Slots;count--;}
        Buffer.BlockCopy(packet,4,slots[(head+count)%Slots],0,PcmBytes);
        count++;
        return true;
      }
    }
    internal bool Pull(byte[] dst){
      if(dst==null||dst.Length!=PcmBytes)throw new ArgumentException("bad playback buffer");
      lock(gate){
        if(!enabled||count==0){Array.Clear(dst,0,dst.Length);return false;}
        byte[] current=slots[head];
        Buffer.BlockCopy(current,0,dst,0,PcmBytes);
        Array.Clear(current,0,current.Length);
        count--;head=(head+1)%Slots;
        return true;
      }
    }
    internal void Stop(){
      lock(gate){
        enabled=false;terminal=true;seen=false;last=0;count=0;head=0;
        foreach(byte[] slot in slots)Array.Clear(slot,0,slot.Length);
      }
    }
  }

  static class Tests {
    static void Check(bool v,string m){if(!v)throw new Exception(m);}
    static byte[] Frame(uint n){
      var b=new byte[PcmQueue.PacketBytes];PcmQueue.WriteHeader(b,n);
      for(int i=4;i<b.Length;i++)b[i]=(byte)(n+i);
      return b;
    }
    static void CheckFrame(byte[] dst,uint n){
      var b=Frame(n);
      for(int i=0;i<dst.Length;i++)Check(dst[i]==b[4+i],"PCM changed");
    }
    public static void Main(){
      var q=new PcmQueue();var dst=new byte[PcmQueue.PcmBytes];
      var d=Frame(0);
      Check(!q.Push(d,d.Length)&&!q.Enable(false,true)&&!q.Enable(true,false),"separate approvals");
      Check(q.Enable(true,true),"enable");
      Check(!q.Push(d,d.Length-1)&&!q.Push(d,d.Length+1),"strict packet size");
      for(uint seq=0;seq<10000;seq++){
        var p=Frame(seq);Check(q.Push(p,p.Length),"push");
      }
      Check(!q.Push(d,d.Length)&&!q.Push(Frame(9999),PcmQueue.PacketBytes),"reject old and repeated sequence");
      Check(q.Count==3,"bounded queue");
      for(uint seq=9997;seq<10000;seq++){Check(q.Pull(dst),"pull");CheckFrame(dst,seq);}
      Check(!q.Pull(dst)&&Array.TrueForAll(dst,x=>x==0),"underflow silence");
      Check(q.Push(Frame(10001),PcmQueue.PacketBytes),"accept after packet loss");
      q.Stop();
      Check(q.Count==0&&!q.Enable(true,true)&&!q.Pull(dst)&&Array.TrueForAll(dst,x=>x==0),"disconnect purge");
      var wrap=new PcmQueue();wrap.Enable(true,true);var x1=Frame(uint.MaxValue);
      Check(wrap.Push(x1,x1.Length)&&wrap.Push(d,d.Length),"sequence wrap");
      Console.WriteLine("PASS: synthetic stereo PCM unchanged; 10,000 frames never exceed 3 x 20 ms; explicit consent, length/sequence checks, underflow silence, and stop purge.");
    }
  }
}
