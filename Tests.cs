
using System;
using System.IO;
using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace LinkApp {
static class Tests {
  static void Require(bool ok,string s){if(!ok)throw new Exception(s);}
  static void Fault(Task t){try{t.Wait(3000);}catch(AggregateException){}}
  static Task RunHost(Host h,Func<string,int> approve,Action<int,System.Net.Security.SslStream,CancellationToken> session){
    return Task.Run(()=>h.Run(approve,session));
  }
  static void NetworkChoices(){
    var wifi=new NetworkChoice(IPAddress.Parse("192.168.10.24"),"Wi-Fi","Intel Wireless",NetworkInterfaceType.Wireless80211,true);
    var lan=new NetworkChoice(IPAddress.Parse("10.2.0.10"),"LAN","Intel Ethernet",NetworkInterfaceType.GigabitEthernet,false);
    var vm=new NetworkChoice(IPAddress.Parse("172.18.0.1"),"vEthernet (WSL)","Hyper-V Virtual Ethernet",NetworkInterfaceType.Ethernet,true);
    var vpn=new NetworkChoice(IPAddress.Parse("100.64.5.12"),"Tail\u202Escale","Wintun",NetworkInterfaceType.Tunnel,true);
    var other=new NetworkChoice(IPAddress.Parse("8.8.8.8"),"Public","Ethernet",NetworkInterfaceType.Ethernet,true);
    var duplicate=new NetworkChoice(wifi.Address,"Hyper-V","Virtual",NetworkInterfaceType.Ethernet,false);
    var choices=NetworkChoice.Order(new[]{vm,vpn,duplicate,other,lan,wifi});
    Require(choices.Length==4&&choices[0]==wifi&&choices[1]==lan,"network order prefers physical gateway and direct LAN");
    Require(choices.Contains(vm)&&choices.Contains(vpn)&&NetworkChoice.Selection(choices,vpn.Address)==Array.IndexOf(choices,vpn),"VPN remains available and chosen address survives refresh");
    Require(NetworkChoice.Selection(choices,other.Address)==0&&NetworkChoice.Selection(new NetworkChoice[0],null)==-1,"network selection fallback");
    Require(wifi.ToString().Contains("192.168.10.24")&&wifi.ToString().Contains("Wi-Fi")&&vpn.ToString().Contains("Tailscale")&&!vpn.ToString().Contains("\u202E"),"network labels are clear and stripped of control characters");
  }
  static void UpdateFeed(){
    var root=Path.Combine(Path.GetTempPath(),"Link-feed-test-"+Guid.NewGuid().ToString("N"));
    var local=Path.Combine(root,"Link.exe");
    Directory.CreateDirectory(root);
    try{
      File.WriteAllBytes(local,new byte[0]);
      var current=new Version(0,1,3,0);
      var visits=new System.Collections.Generic.List<Uri>();
      Func<string,bool,bool> run=(metadata,serveFakeSignature)=>{
        visits.Clear();
        try{
          LinkUpdate.Check(root,CancellationToken.None,true,current,(uri,limit,token,optional,isMetadata)=>{
            visits.Add(uri);
            if(isMetadata){
              Require(uri.Host=="api.github.com"&&uri.AbsolutePath=="/repos/uvi0n/Link/releases/latest"&&
                      uri.Query.StartsWith("?fresh=",StringComparison.Ordinal),"fresh metadata request");
              return System.Text.Encoding.UTF8.GetBytes(metadata);
            }
            if(uri.AbsolutePath.EndsWith("/link-update.txt",StringComparison.Ordinal)){
              return serveFakeSignature?System.Text.Encoding.ASCII.GetBytes("link-update-v1\n0.1.3.0\n"+new string('0',64)+"\n"):null;
            }
            if(uri.AbsolutePath.EndsWith("/link-update.sig",StringComparison.Ordinal))return new byte[384];
            throw new Exception("Untrusted update downloaded an executable");
          });
          return true;
        }catch(IOException){return false;}
      };
      Require(run("{\"tag_name\":\"v0.1.3\"}",false)&&visits.Count==1,"same version skips assets");
      Require(run("{\"tag_name\":\"v0.1.2\"}",false)&&visits.Count==1,"older release skips assets");
      Require(!run("{\"tag_name\":\"macos-v0.1.0-preview\"}",false)&&visits.Count==1,"macOS tags are not Windows downloads");
      Require(!run("{\"tag_name\":\"v0.1.04\"}",false)&&visits.Count==1,"noncanonical release tag rejected");
      Require(!run("{\"assets\":[{\"tag_name\":\"v0.1.4\"}]}",false)&&visits.Count==1,"nested tags do not establish release identity");
      Require(!run("{\"tag_name\":42}",false)&&visits.Count==1,"non-string tag rejected");
      Require(run("{\"tag_name\":\"v0.1.4\"}",false)&&visits.Count==2&&visits[1].AbsolutePath==
        "/uvi0n/Link/releases/download/v0.1.4/link-update.txt","manifest follows exact tag; no unsigned update");
      Require(!run("{\"tag_name\":\"v0.1.4\"}",true)&&visits.Count==3&&visits[2].AbsolutePath==
        "/uvi0n/Link/releases/download/v0.1.4/link-update.sig","stale unsigned manifest rejected before payload");
      Require(!Directory.Exists(Path.Combine(root,".link-update")),"nothing unsafe staged");
    }finally{
      if(File.Exists(local))File.Delete(local);
      Directory.Delete(root);
    }
  }
  static void AdaptiveVideoDiagnostics(){
    var manual=new AdaptivePicture(3,false);
    for(int i=1;i<=8;i++)Require(!manual.Observe(83,230,150,i*1000),"manual native never adapts");
    Require(manual.Level==3,"manual native is retained");
    var adaptive=new AdaptivePicture(2,true);
    Require(!adaptive.Observe(83,170,70,1300)&&!adaptive.Observe(83,84,20,1400)&&
      !adaptive.Observe(83,170,70,1500)&&!adaptive.Observe(83,170,70,1600),"one slow frame does not lower quality");
    Require(adaptive.Observe(83,170,70,1700)&&adaptive.Level==1,"sustained pressure lowers one level");
    for(int i=0;i<30;i++)Require(!adaptive.Observe(83,25,5,2000+i*90),"no rapid upshift");
    Require(adaptive.Observe(83,25,5,10000)&&adaptive.Level==2,"quality recovers to selected ceiling");
    for(int i=0;i<100;i++)Require(!adaptive.Observe(83,8,2,11000+i*90),"no upgrade above selected quality");
    var slot=new LatestPicture();
    var bytes=RemoteIo.Synthetic();
    var old=RemoteIo.Decode(bytes,bytes.Length);
    var latest=RemoteIo.Decode(bytes,bytes.Length);
    Require(slot.Offer(old)&&!slot.Offer(latest)&&slot.Skipped==1&&Object.ReferenceEquals(slot.Take(),latest)&&
      slot.Offer(old)&&slot.Skipped==1,"only replaced presentation frames are counted");
    Require(LatestPicture.Summary(true,12,320,180,1).Contains("TCP до сервера Link")&&
      LatestPicture.Summary(false,null,0,0,0).Contains("TCP до ПК: —"),"RTT exposes true scope and missing data");
  }
  static void WindowCorners(){
    var outer=new Dashboard.ResizeRect{Left=-607,Top=-107,Right=8,Bottom=408};
    var frame=new Dashboard.ResizeRect{Left=-600,Top=-100,Right=0,Bottom=400};
    Require(Dashboard.CornerHit(1,-589,-89,outer,frame,12,true)==13,"larger top-left corner at negative screen coordinates");
    Require(Dashboard.CornerHit(12,-5,-99,outer,frame,12,true)==14,"larger top-right corner");
    Require(Dashboard.CornerHit(15,-601,401,outer,frame,12,true)==16,"larger bottom-left corner covers the native invisible edge");
    Require(Dashboard.CornerHit(1,-12,388,outer,frame,12,true)==17,"larger bottom-right corner");
    Require(Dashboard.CornerHit(1,-13,388,outer,frame,12,true)==0&&Dashboard.CornerHit(1,-13,388,outer,frame,18,true)==17,"DPI-scaled grip and exact limit");
    Require(Dashboard.CornerHit(2,-598,-90,outer,frame,12,true)==0&&Dashboard.CornerHit(20,-2,-90,outer,frame,12,true)==0&&Dashboard.CornerHit(9,-25,-90,outer,frame,12,true)==0,"native caption and caption buttons are untouched");
    Require(Dashboard.CornerHit(1,-2,397,outer,frame,12,false)==0&&Dashboard.CornerHit(15,8,398,outer,frame,12,true)==0&&Dashboard.CornerHit(10,-602,25,outer,frame,12,true)==0,"viewer/maximized, exterior and straight edges are untouched");
  }
  public static void Run(){
    WindowCorners();
    AdaptiveVideoDiagnostics();
    UpdateFeed();
    NetworkChoices();
    var first=new byte[1600*900*3];new Random(9).NextBytes(first);
    var same=(byte[])first.Clone();
    Require(RemoteIo.SamePixels(first,same)&&RemoteIo.SamePixels(new byte[0],new byte[0]),"exact frame equality");
    same[same.Length-1]^=1;
    Require(!RemoteIo.SamePixels(first,same)&&!RemoteIo.SamePixels(first,new byte[1])&&
      !RemoteIo.SamePixels(first,null),"last pixel change, lengths and null");
    Require(Dashboard.ChooseStopShortcut(m=>m==0x4002)=="Ctrl+F10"&&Dashboard.ChooseStopShortcut(m=>m==0x4003)=="Ctrl+Alt+F10"&&Dashboard.ChooseStopShortcut(m=>false)==null,"shortcut and conflict handling");
    Require(Invitation.Private(IPAddress.Parse("192.168.8.2"))&&!Invitation.Private(IPAddress.Loopback)&&!Invitation.Private(IPAddress.Parse("8.8.8.8")),"private address checks");
    Require(Invitation.Private(IPAddress.Parse("100.100.1.2"))&&!Invitation.Private(IPAddress.Parse("100.128.1.1")),"overlay range checks");
    var bytes=RemoteIo.Synthetic();var image=RemoteIo.Decode(bytes,bytes.Length);
    Require(image.PixelWidth==320&&image.PixelHeight==180,"JPEG frame dimensions");
    Require(!RemoteIo.JpegSize(new byte[]{1,2},2,out intW,out intH),"invalid JPEG");
    using(var fourK=new Bitmap(3840,2160))using(var g=Graphics.FromImage(fourK))using(var enc=new RemoteIo.BoundedJpeg(87,true)){
      g.Clear(Color.White);
      for(int y=10;y<2160;y+=22)g.DrawString("Link synthetic fine text / "+y,SystemFonts.DefaultFont,Brushes.Black,12,y);
      int size,w,h;var packet=enc.Encode(fourK,out size);
      Require(!RemoteIo.JpegSize(packet,size,out w,out h),"LAN retains original decode cap");
      var native=RemoteIo.Decode(packet,size,true);
      Require(native.PixelWidth==3840&&native.PixelHeight==2160&&size<=Wire.MaxFrame,"bounded native 4K text");
    }
    Require(RemoteIo.CheckCommand(RemoteIo.Command(5,65535,65535))&&!RemoteIo.CheckCommand(RemoteIo.Command(7,91)),"validate input and block Windows key");
    var p=RemoteIo.PointFor(new Rectangle(-1920,0,1920,1080),65535,65535);
    Require(p.X==-1&&p.Y==1079,"coordinate limits");
    using(var host=new Host(IPAddress.Loopback,TimeSpan.FromSeconds(15),true)){
      var show=new ManualResetEventSlim(false);var allow=new ManualResetEventSlim(false);int grants=0,frames=0;
      var server=RunHost(host,ip=>{Interlocked.Increment(ref grants);show.Set();return allow.Wait(2500)?1:0;},(mode,s,c)=>{
        Require(mode==1,"view grant");Interlocked.Increment(ref frames);Wire.Write(s,Wire.Frame,bytes,bytes.Length);
        // A view-only host accepts no input command. Validate the real framing gate.
        var body=new byte[5];int n;bool blocked=false;
        try{Wire.Read(s,new byte[5],body,(t,k)=>RemoteIo.HostPacket(mode,t,k),out n);}
        catch(IOException){blocked=true;}
        Require(blocked,"view-only rejection");
      });
      var invitation=host.Invite.Encode();
      bool unsafeBlocked=false;try{Invitation.Parse(invitation);}catch(FormatException){unsafeBlocked=true;}
      Require(unsafeBlocked,"loopback blocked in normal use");
      using(var wrong=new Guest()){
        var bad=Invitation.Parse(invitation,true);bad.Pin[0]^=1;bool rejected=false;
        try{wrong.Connect(bad,CancellationToken.None);}catch(AuthenticationException){rejected=true;}catch(IOException){rejected=true;}
        Require(rejected,"certificate mismatch rejected");
      }
      using(var wrong=new Guest()){
        var bad=Invitation.Parse(invitation,true);bad.Secret[0]^=1;
        Require(wrong.Connect(bad,CancellationToken.None)==0,"wrong invitation token rejected");
      }
      Require(grants==0&&frames==0,"invalid peers never request approval");
      using(var valid=new Guest()){
        var c=Task.Run(()=>valid.Connect(Invitation.Parse(invitation,true),CancellationToken.None));
        Require(show.Wait(3500)&&frames==0&&!c.IsCompleted,"no screen before consent");
        allow.Set();Require(c.Wait(3500)&&c.Result==1,"approved viewer connected");
        if(Environment.OSVersion.Version.Build>=22000)Require(valid.TcpRttMilliseconds().GetValueOrDefault(0)>0,
          "actual Windows TCP RTT from the connected loopback socket");
        int n;var b=new byte[Wire.MaxFrame];
        byte tag=Wire.Read(valid.Stream,new byte[5],b,(t,k)=>t==Wire.Frame&&k<=Wire.MaxFrame,out n);
        Require(tag==Wire.Frame&&RemoteIo.Decode(b,n).PixelWidth==320,"encrypted frame arrives");
        var bad=RemoteIo.Command(2,0,0);Wire.Write(valid.Stream,Wire.Input,bad,bad.Length);
      }
      Require(server.Wait(3500)&&frames==1&&grants==1,"session teardown");
      using(var reused=new Guest()){
        bool rejected=false;
        try{reused.Connect(Invitation.Parse(invitation,true),CancellationToken.None);}catch(SocketException){rejected=true;}catch(TimeoutException){rejected=true;}
        Require(rejected,"consumed invite cannot reconnect");
      }
    }
    using(var h=new Host(IPAddress.Loopback,TimeSpan.FromSeconds(15),true)){
      var run=RunHost(h,ip=>0,(m,s,c)=>{throw new Exception("Denied session sent screen.");});
      using(var g=new Guest())Require(g.Connect(Invitation.Parse(h.Invite.Encode(),true),CancellationToken.None)==0,"deny handled");
      Require(run.Wait(2500),"deny closes listener");
    }
  }
  static int intW,intH;
}
}
