
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LinkApp;
using LinkAudioProof;

// Synthetic, loopback-only harness. It never captures a display, microphone,
// playback or input, and is not compiled into the shipping Windows program.
static class Proof {
  static void Expect(bool ok,string what){if(!ok)throw new IOException(what);}
  static TcpClient Open(int port) {
    var c=new TcpClient(AddressFamily.InterNetwork); c.Connect(IPAddress.Loopback,port); Wire.Config(c); return c;
  }
  static void Join(TcpClient c,byte role,byte[] ticket) {
    var r=c.GetStream(); var header=new byte[33]; header[0]=role;
    Buffer.BlockCopy(ticket,0,header,1,ticket.Length);r.Write(header,0,header.Length);
  }
  static void Ready(TcpClient c) {Expect(c.GetStream().ReadByte()=='Y',"Relay did not match peers");}
  static void Consent(int port,bool allow,bool systemSound) {
    var ticket=Invitation.Random(32);
    using(var cert=Wire.NewCert())
    using(var host=Open(port))
    using(var guest=Open(port))
    using(var offered=new ManualResetEventSlim())
    using(var approve=new ManualResetEventSlim()){
      var invite=new Invitation{Pin=Invitation.Hash(cert.RawData),Secret=Invitation.Random(Invitation.NonceLength)};
      Join(host,(byte)'H',ticket);Ready(host);
      Join(guest,(byte)'G',ticket);
      var payload=Encoding.ASCII.GetBytes("SYNTHETIC_MEDIA_ONLY");
      const byte TestAudio=6,TestEnd=7;
      var pcm=new byte[PcmQueue.PacketBytes];PcmQueue.WriteHeader(pcm,1);
      for(int i=4;i<pcm.Length;i++)pcm[i]=(byte)(i%251);
      var serving=Task.Run(()=>{
        Ready(host);
        using(var tls=Wire.Server(host,cert)){
          Expect(Wire.AuthenticateGuest(tls,invite.Secret,()=>true),"Invalid guest secret");
          offered.Set();
          Expect(approve.Wait(5000),"Owner did not decide");
          Wire.Write(tls,Wire.Verdict,new byte[]{allow?(byte)2:(byte)0},1);
          if(allow){
            Wire.Write(tls,Wire.Frame,payload,payload.Length);
            if(systemSound)Wire.Write(tls,TestAudio,pcm,pcm.Length);
            Wire.Write(tls,TestEnd,null,0);
            // Keep the connection live until the guest verifies the download.
            var ack=new byte[1];Wire.ReadAll(tls,ack,0,1);Expect(ack[0]==42,"Guest acknowledgement");
          }
        }
      });
      byte[] secret=(byte[])invite.Secret.Clone();
      Ready(guest);
      using(var tls=Wire.Client(guest,invite)){
        Wire.Write(tls,Wire.Hello,secret,secret.Length);
        Expect(offered.Wait(5000),"Host did not receive request");
        Expect(guest.Available==0,"Host sent bytes before local consent");
        approve.Set();
        int n;var b=new byte[64];var hdr=new byte[5];
        Wire.Read(tls,hdr,b,(k,l)=>k==Wire.Verdict&&l==1,out n);
        Expect(b[0]==(allow?2:0),"The viewer received the wrong consent result");
        if(allow){
          Wire.Read(tls,hdr,b,(k,l)=>k==Wire.Frame&&l==payload.Length,out n);
          Expect(Encoding.ASCII.GetString(b,0,n)== "SYNTHETIC_MEDIA_ONLY","Media did not arrive intact");
          var queue=new PcmQueue();
          Expect(queue.Enable(allow,systemSound)==systemSound,"Audio must require both approvals");
          if(systemSound){
            var packet=new byte[PcmQueue.PacketBytes];var decoded=new byte[PcmQueue.PcmBytes];
            Wire.Read(tls,hdr,packet,(k,l)=>k==TestAudio&&l==packet.Length,out n);
            Expect(queue.Push(packet,n)&&queue.Pull(decoded),"Synthetic desktop sound did not arrive");
            for(int i=0;i<decoded.Length;i++)Expect(decoded[i]==pcm[i+4],"PCM changed");
          }
          Wire.Read(tls,hdr,b,(k,l)=>k==TestEnd&&l==0,out n);
          queue.Stop();
          tls.WriteByte(42);
        }
        Expect(serving.Wait(6000),"Session did not close");
        if(!allow)Expect(tls.ReadByte()==-1,"Denied session sent additional data");
      }
    }
  }
  static int Main(string[] args){
    try{
      int port;
      if(args.Length!=1||!Int32.TryParse(args[0],out port)||port<1024||port>65535)return 2;
      Consent(port,false,false);Consent(port,true,false);Consent(port,true,true);
      Console.WriteLine("PASS: existing Windows TLS authentication, zero media before consent, denial closes without media, synthetic image and playback-only sound traverse local relay with separate consent.");return 0;
    }catch(Exception e){Console.Error.WriteLine(e);return 1;}
  }
}