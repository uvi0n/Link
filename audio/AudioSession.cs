using System;

namespace LinkAudio {
  internal sealed class SampleFormat {
    internal readonly int Rate, Channels, Bits, Align;
    internal readonly bool Float;
    internal SampleFormat(int rate,int channels,int bits,bool floating){
      if(rate<8000||rate>192000||(channels!=1&&channels!=2)||
         (floating?bits!=32:(bits!=16&&bits!=24&&bits!=32)))throw new NotSupportedException("Unsupported playback mix format");
      Rate=rate;Channels=channels;Bits=bits;Float=floating;Align=channels*(bits/8);
    }
  }
  internal interface IRenderTap : IDisposable {
    SampleFormat Format {get;}
    event Action<byte[],int> Samples;
    event Action<Exception> Ended;
    void Start();
  }
  internal interface IOutput : IDisposable {
    event Action<Exception> Ended;
    void Start(Func<byte[],int,int,int> fill);
  }

  // Bounded 48 kHz stereo PCM16 frames. No I/O ever occurs on an audio callback.
  internal sealed class Blocks {
    internal const int Rate=48000, Frame=3840, MaxFrames=3;
    readonly byte[][] slots=new byte[MaxFrames][];
    int head,size,readOffset;
    internal Blocks(){for(int i=0;i<MaxFrames;i++)slots[i]=new byte[Frame];}
    internal int Count{get{return size;}}
    internal void Enqueue(byte[] bytes,int off){
      if(size==MaxFrames){
        if(readOffset!=0){
          // Do not truncate a packet already being played. Drop the next complete packet.
          Buffer.BlockCopy(slots[(head+2)%MaxFrames],0,slots[(head+1)%MaxFrames],0,Frame);
          size--;
        }else{head=(head+1)%MaxFrames;size--;}
      }
      Buffer.BlockCopy(bytes,off,slots[(head+size)%MaxFrames],0,Frame);size++;
    }
    internal int Copy(byte[] bytes,int off,int count){
      int done=0;
      while(done<count && size>0){
        int n=Math.Min(Frame-readOffset,count-done);
        Buffer.BlockCopy(slots[head],readOffset,bytes,off+done,n);
        done+=n;readOffset+=n;
        if(readOffset==Frame){ Array.Clear(slots[head],0,Frame);readOffset=0;head=(head+1)%MaxFrames;size--; }
      }
      return done;
    }
    internal void Clear(){ foreach(var slot in slots)Array.Clear(slot,0,Frame);head=size=readOffset=0; }
  }

  internal sealed class PlaybackCapture : IDisposable {
    readonly object gate=new object();
    readonly Blocks frames=new Blocks();
    readonly byte[] work=new byte[Blocks.Frame];
    IRenderTap tap;
    bool stopped, initialized;
    SampleFormat format;
    int pos, phase;
    float prevL,prevR;
    internal Exception Failure {get{lock(gate)return failure;}}
    Exception failure;

    internal bool Start(bool approvedScreen,bool approvedAudio,Func<IRenderTap> open){
      if(!approvedScreen||!approvedAudio)return false;
      lock(gate){
        if(stopped||tap!=null)return false;
        try{
          tap=open();format=tap.Format;
          tap.Samples+=Data;tap.Ended+=OnEnded;tap.Start();
          return !stopped;
        }catch(Exception e){failure=e;}
      }
      Dispose();return false;
    }
    internal bool TryTake(byte[] packet){
      if(packet==null||packet.Length!=Blocks.Frame)throw new ArgumentException("Expected one PCM block");
      lock(gate){
        if(!stopped&&frames.Count>0)return frames.Copy(packet,0,packet.Length)==packet.Length;
        Array.Clear(packet,0,packet.Length);return false;
      }
    }
    void Data(byte[] bytes,int length){
      lock(gate){
        if(stopped||tap==null)return;
        if(bytes==null||length<0||length>bytes.Length||length%format.Align!=0||length>format.Align*format.Rate/2){
          OnEnded(new ArgumentException("Invalid audio callback"));return;
        }
        int width=format.Bits/8;
        for(int p=0;p<length;p+=format.Align){
          float l=Sample(bytes,p),r=format.Channels==1?l:Sample(bytes,p+width);
          if(format.Rate==Blocks.Rate)Emit(l,r);
          else if(!initialized){prevL=l;prevR=r;initialized=true;phase=0;}
          else{
            // Phase is a bounded rational accumulator and survives fragmented callbacks.
            while(phase<Blocks.Rate){
              float ratio=phase/(float)Blocks.Rate;
              Emit(prevL+(l-prevL)*ratio,prevR+(r-prevR)*ratio);
              phase+=format.Rate;
            }
            phase-=Blocks.Rate;prevL=l;prevR=r;
          }
        }
      }
    }
    float Sample(byte[] bytes,int offset){
      if(format.Float){var value=BitConverter.ToSingle(bytes,offset);return Single.IsNaN(value)||Single.IsInfinity(value)?0:value;}
      if(format.Bits==16)return BitConverter.ToInt16(bytes,offset)/32768f;
      if(format.Bits==24){int x=bytes[offset]|bytes[offset+1]<<8|bytes[offset+2]<<16;return (x<<8>>8)/8388608f;}
      return BitConverter.ToInt32(bytes,offset)/2147483648f;
    }
    void Emit(float l,float r){
      Set16(work,pos,l);Set16(work,pos+2,r);pos+=4;
      if(pos==work.Length){frames.Enqueue(work,0);pos=0;}
    }
    static void Set16(byte[] b,int at,float value){
      int n=(int)Math.Round(Math.Min(1,Math.Max(-1,value))*32768.0);
      if(n>32767)n=32767;
      b[at]=(byte)n;b[at+1]=(byte)(n>>8);
    }
    void OnEnded(Exception error){
      IRenderTap d=Close(error);
      if(d!=null)System.Threading.ThreadPool.QueueUserWorkItem(_=>Release(d));
    }
    IRenderTap Close(Exception error){
      lock(gate){
        if(stopped)return null;
        stopped=true;if(error!=null)failure=error;
        var d=tap;tap=null;frames.Clear();Array.Clear(work,0,work.Length);pos=0;phase=0;prevL=prevR=0;
        return d;
      }
    }
    void Release(IRenderTap d){
      try{d.Samples-=Data;d.Ended-=OnEnded;d.Dispose();}
      catch(Exception e){lock(gate){if(failure==null)failure=e;}}
    }
    public void Dispose(){var d=Close(null);if(d!=null)Release(d);}
  }

  internal sealed class PlaybackOutput : IDisposable {
    readonly object gate=new object();
    readonly Blocks frames=new Blocks();
    IOutput output;
    bool stopped;
    Exception failure;
    internal Exception Failure {get{lock(gate)return failure;}}
    internal bool Start(bool localEnabled,Func<IOutput> open){
      if(!localEnabled)return false;
      lock(gate){
        if(stopped||output!=null)return false;
        try{output=open();output.Ended+=OnEnded;output.Start(Fill);return !stopped;}
        catch(Exception e){failure=e;}
      }
      Dispose();return false;
    }
    internal bool Push(byte[] packet,int len){
      if(packet==null||len!=Blocks.Frame||packet.Length<len)return false;
      lock(gate){
        if(stopped||output==null)return false;
        frames.Enqueue(packet,0);return true;
      }
    }
    int Fill(byte[] buffer,int offset,int count){
      lock(gate){
        int done=stopped?0:frames.Copy(buffer,offset,count);
        Array.Clear(buffer,offset+done,count-done);
        return count;
      }
    }
    void OnEnded(Exception error){
      var d=Close(error);
      if(d!=null)System.Threading.ThreadPool.QueueUserWorkItem(_=>Release(d));
    }
    IOutput Close(Exception error){
      lock(gate){
        if(stopped)return null;
        stopped=true;if(error!=null)failure=error;
        var d=output;output=null;frames.Clear();return d;
      }
    }
    void Release(IOutput d){
      try{d.Ended-=OnEnded;d.Dispose();}
      catch(Exception e){lock(gate){if(failure==null)failure=e;}}
    }
    public void Dispose(){var d=Close(null);if(d!=null)Release(d);}
  }
}
