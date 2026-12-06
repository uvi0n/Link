
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Diagnostics;
using System.Drawing;
using LinkApp;

static class WanProof {
  static void Assert(bool condition,string message){if(!condition)throw new IOException(message);}
  static void Run(LinkRelayEndpoint endpoint,int grant){
    byte[] fixture;
    using(var screen=new Bitmap(3840,2160))
    using(var canvas=Graphics.FromImage(screen))
    using(var encoder=new RemoteIo.BoundedJpeg(87,true)){
      canvas.Clear(Color.White);
      for(int y=12;y<2160;y+=22)canvas.DrawString("Link synthetic desk "+y,SystemFonts.DefaultFont,Brushes.Black,12,y);
      int len;var data=encoder.Encode(screen,out len);
      fixture=new byte[len];Buffer.BlockCopy(data,0,fixture,0,len);
    }
    using(var c=new CancellationTokenSource(20000))
    using(var shown=new ManualResetEventSlim())
    using(var consent=new ManualResetEventSlim())
    using(var host=new RelayHost(endpoint,TimeSpan.FromSeconds(15),c.Token))
    using(var guest=new Guest()){
      var code=host.Invite.Encode();
      var decoded=Invitation.Parse(code);
      Assert(decoded.Encode()==code&&decoded.RelayTicket!=null,"Invite roundtrip");
      var sw=Stopwatch.StartNew();
      var hosting=Task.Run(()=>host.Run(peer=>{
        shown.Set();Assert(consent.Wait(7000,c.Token),"Decision timed out");return grant;
      },(verdict,tls,stop)=>{
        Assert(verdict==grant&&consent.IsSet&&grant>0,"Gate not upheld");
        Wire.Write(tls,Wire.Frame,fixture,fixture.Length);
        if((verdict&Wire.AudioGrant)!=0)Wire.Write(tls,Wire.Audio,new byte[3840],3840);
        Assert(tls.ReadByte()==42,"Fixture confirmation failed");
      }));
      var viewing=Task.Run(()=>guest.Connect(decoded,c.Token,endpoint));
      Assert(shown.Wait(7000,c.Token),"Guest did not reach host");
      Assert(!viewing.Wait(250),"Guest received a verdict before consent");
      consent.Set();
      Assert(viewing.Wait(8000)&&viewing.Result==grant,"Wrong verdict");
      if(grant>0){
        int n;var b=new byte[Wire.MaxFrame];
        Wire.Read(guest.Stream,new byte[5],b,(k,l)=>k==Wire.Frame&&l==fixture.Length,out n);
        var image=RemoteIo.Decode(b,n,true);
        Assert(image.PixelWidth==3840&&image.PixelHeight==2160&&n<=Wire.MaxFrame,"Wrong native image dimensions or cap");
        if((grant&Wire.AudioGrant)!=0){
          var pcm=new byte[3840];
          Wire.Read(guest.Stream,new byte[5],pcm,(k,l)=>k==Wire.Audio&&l==pcm.Length,out n);
          Assert(Array.TrueForAll(pcm,x=>x==0),"Synthetic audio changed");
        }
        guest.Stream.WriteByte(42);
      }
      Assert(hosting.Wait(5500),"Host did not close");
      Console.WriteLine("PASS WAN grant="+grant+"; handled in "+sw.ElapsedMilliseconds+" ms incl. deliberate consent delay (not stream latency).");
    }
  }
  static int Main(){
    try{
      var endpoint=LinkRelayEndpoint.TryLoad();
      Assert(endpoint!=null,"Local pilot configuration unavailable");
      Run(endpoint,0);Run(endpoint,1);Run(endpoint,2);Run(endpoint,6);return 0;
    }catch(Exception e){Console.Error.WriteLine(e.GetType().Name+": "+e.Message);return 1;}
  }
}
