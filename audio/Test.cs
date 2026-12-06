using System;
using System.IO;
using System.Reflection;
using System.Threading;
using LinkAudio;

static class Test {
  sealed class FakeTap : IRenderTap {
    public SampleFormat Format{get;set;}
    public event Action<byte[],int> Samples;
    public event Action<Exception> Ended;
    public int Opened,Closed;
    public bool Fail;
    public void Start(){Opened++;if(Fail)throw new IOException("start failed");}
    public void Send(byte[] packet){var s=Samples;if(s!=null)s(packet,packet.Length);}
    public void Error(){var s=Ended;if(s!=null)s(new IOException("device unavailable"));}
    public void Dispose(){Interlocked.Increment(ref Closed);}
  }
  sealed class FakeOutput : IOutput {
    public Func<byte[],int,int,int> Fill;
    public event Action<Exception> Ended;
    public int Closed;
    public void Start(Func<byte[],int,int,int> fill){Fill=fill;}
    public void Error(){var s=Ended;if(s!=null)s(new IOException("device unavailable"));}
    public void Dispose(){Interlocked.Increment(ref Closed);}
  }
  static void Check(bool test,string msg){if(!test)throw new Exception(msg);}
  static byte[] Frame(byte value){var bytes=new byte[Blocks.Frame];for(int i=0;i<bytes.Length;i++)bytes[i]=value;return bytes;}
  static bool All(byte[] b,int s,int n,byte expected){for(int i=s;i<s+n;i++)if(b[i]!=expected)return false;return true;}
  static void TestNoDevices(){
    var tap=new FakeTap{Format=new SampleFormat(48000,2,16,false)};
    var capture=new PlaybackCapture();
    Func<IRenderTap> open=()=>tap;
    Check(!capture.Start(false,true,open)&&!capture.Start(true,false,open)&&tap.Opened==0,"capture must require two consents");
    Check(capture.Start(true,true,open)&&tap.Opened==1,"capture startup");
    for(byte i=1;i<=5;i++)tap.Send(Frame(i));
    var packet=new byte[Blocks.Frame];
    for(byte i=3;i<=5;i++)Check(capture.TryTake(packet)&&All(packet,0,packet.Length,i),"drop old and preserve PCM");
    Check(!capture.TryTake(packet)&&All(packet,0,packet.Length,0),"empty capture");
    tap.Send(Frame(40));capture.Dispose();capture.Dispose();
    Check(tap.Closed==1&&!capture.TryTake(packet)&&All(packet,0,packet.Length,0)&&!capture.Start(true,true,open),"capture terminal");
    var broken=new FakeTap{Fail=true,Format=tap.Format};
    using(var c=new PlaybackCapture()){Check(!c.Start(true,true,()=>broken)&&broken.Closed==1&&c.Failure!=null,"cleanup failed start");}

    var floatTap=new FakeTap{Format=new SampleFormat(44100,1,32,true)};
    using(var c=new PlaybackCapture()){
      Check(c.Start(true,true,()=>floatTap),"44.1k float mono startup");
      var mono=new byte[3528+4];var one=BitConverter.GetBytes(.25f);
      for(int i=0;i<mono.Length;i+=4)Buffer.BlockCopy(one,0,mono,i,4);
      var first=new byte[1000];Buffer.BlockCopy(mono,0,first,0,1000);
      var second=new byte[mono.Length-1000];Buffer.BlockCopy(mono,1000,second,0,second.Length);
      floatTap.Send(first);floatTap.Send(second);
      Check(c.TryTake(packet),"resampled frame");
      for(int i=0;i<packet.Length;i+=2)Check(BitConverter.ToInt16(packet,i)==8192,"resample and mono duplicate");
      floatTap.Error();Check(!c.TryTake(packet)&&c.Failure!=null,"capture device loss");
      Check(SpinWait.SpinUntil(()=>floatTap.Closed==1,1000),"capture disposed off event thread");
    }

    var playback=new PlaybackOutput();var device=new FakeOutput();
    Check(!playback.Start(false,()=>{throw new Exception("opened unauthorized device");}),"playback opt in");
    Check(playback.Start(true,()=>device),"playback startup");
    Check(!playback.Push(packet,packet.Length-1),"reject invalid output packet");
    Check(playback.Push(Frame(1),Blocks.Frame),"first audio frame");
    var half=new byte[1920];device.Fill(half,0,half.Length);
    Check(All(half,0,half.Length,1),"partial playback");
    for(byte i=2;i<=5;i++)playback.Push(Frame(i),Blocks.Frame);
    device.Fill(half,0,half.Length);Check(All(half,0,half.Length,1),"retain current partial frame");
    device.Fill(packet,0,packet.Length);Check(All(packet,0,packet.Length,4),"drop oldest whole queued frame");
    device.Fill(packet,0,packet.Length);Check(All(packet,0,packet.Length,5),"retain newest frame");
    device.Fill(packet,0,packet.Length);Check(All(packet,0,packet.Length,0),"render underrun silence");
    playback.Push(Frame(10),Blocks.Frame);device.Error();
    device.Fill(packet,0,packet.Length);Check(All(packet,0,packet.Length,0)&&!playback.Push(packet,packet.Length)&&playback.Failure!=null,"render device loss");
    playback.Dispose();Check(SpinWait.SpinUntil(()=>device.Closed==1,1000),"output disposed once");
  }
  public static void Main(){
    TestNoDevices();
    Console.WriteLine("PASS: synthetic capture and output, default-off permissions, native PCM, 44.1 kHz float mono, bounded queues, start-failure cleanup and terminal device-loss silence. No physical endpoints used.");
  }
}
