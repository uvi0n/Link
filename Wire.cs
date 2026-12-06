
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Linq;
using System.Collections.Generic;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Diagnostics;

namespace LinkApp {
sealed class Invitation {
  public const int NonceLength=24;
  public IPAddress Address; public int Port; public byte[] Pin,Secret,RelayTicket;
  public static bool Private(IPAddress a){
    if(a==null||a.AddressFamily!=AddressFamily.InterNetwork)return false;
    var b=a.GetAddressBytes();
    return b[0]==10 || (b[0]==172&&b[1]>=16&&b[1]<=31) || (b[0]==192&&b[1]==168) ||
      (b[0]==100&&b[1]>=64&&b[1]<=127);
  }
  public static bool Allowed(IPAddress a,bool loopback){return Private(a)||(loopback&&IPAddress.Loopback.Equals(a));}
  public string Encode(){
    if(RelayTicket!=null){
      byte[] rb=new byte[88];
      Buffer.BlockCopy(RelayTicket,0,rb,0,32);
      Buffer.BlockCopy(Pin,0,rb,32,32);
      Buffer.BlockCopy(Secret,0,rb,64,NonceLength);
      return "link2."+Convert.ToBase64String(rb).TrimEnd('=').Replace('+','-').Replace('/','_');
    }
    byte[] b=new byte[62];Buffer.BlockCopy(Address.GetAddressBytes(),0,b,0,4);b[4]=(byte)(Port>>8);b[5]=(byte)Port;
    Buffer.BlockCopy(Pin,0,b,6,32);Buffer.BlockCopy(Secret,0,b,38,NonceLength);
    return "linc1."+Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
  }
  public static Invitation Parse(string text,bool test=false){
    string s=(text??"").Trim();
    if(s.Length==124&&s.StartsWith("link2.",StringComparison.Ordinal)){
      var rr=Convert.FromBase64String(s.Substring(6).Replace('-','+').Replace('_','/')+"==");
      if(rr.Length!=88)throw new FormatException("Неверный размер интернет-приглашения.");
      var other=new Invitation{RelayTicket=rr.Take(32).ToArray(),Pin=rr.Skip(32).Take(32).ToArray(),Secret=rr.Skip(64).ToArray()};
      if(other.Encode()!=s)throw new FormatException("Неверная кодировка приглашения.");
      return other;
    }
    if(s.Length!=89||!s.StartsWith("linc1.",StringComparison.Ordinal))throw new FormatException("Неверный формат приглашения.");
    string code=s.Substring(6);
    foreach(char c in code)if(!((c>='a'&&c<='z')||(c>='A'&&c<='Z')||(c>='0'&&c<='9')||c=='-'||c=='_'))throw new FormatException("Неверный формат приглашения.");
    byte[] r=Convert.FromBase64String(code.Replace('-','+').Replace('_','/')+"=");
    if(r.Length!=62)throw new FormatException("Неверный размер приглашения.");
    var addr=new IPAddress(r.Take(4).ToArray());int port=(r[4]<<8)|r[5];
    if(!Allowed(addr,test)||port<1024)throw new FormatException("Link принимает только адреса частной сети.");
    var i=new Invitation{Address=addr,Port=port,Pin=r.Skip(6).Take(32).ToArray(),Secret=r.Skip(38).ToArray()};
    if(i.Encode()!=s)throw new FormatException("Неверная кодировка приглашения.");
    return i;
  }
  public static bool Same(byte[] a,byte[] b){
    if(a==null||b==null||a.Length!=b.Length)return false;
    int x=0;for(int i=0;i<a.Length;i++)x|=a[i]^b[i];return x==0;
  }
  public static byte[] Hash(byte[] bytes){using(var h=SHA256.Create())return h.ComputeHash(bytes);}
  public static byte[] Random(int n){var b=new byte[n];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(b);return b;}
}
static class Wire {
  public const byte Hello=1,Verdict=2,Frame=3,Pulse=4,Input=5,Audio=6;
  public const int MaxFrame=750000;
  public const int AudioGrant=4;
  public static bool ValidGrant(int v,bool relay){return v==0||v==1||v==2||(relay&&(v==5||v==6));}
  public static int ControlGrant(int v){return v&3;}
  public static X509Certificate2 NewCert(){
    using(var rsa=RSA.Create(2048)){
      var req=new CertificateRequest("CN=Link session",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
      req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
      req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
      var usages=new OidCollection();usages.Add(new Oid("1.3.6.1.5.5.7.3.1"));
      req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages,true));
      var now=DateTimeOffset.UtcNow;
      using(var leaf=req.CreateSelfSigned(now.AddMinutes(-2),now.AddHours(2))){
        string pw=Convert.ToBase64String(Invitation.Random(24));var pfx=leaf.Export(X509ContentType.Pfx,pw);
        try{return new X509Certificate2(pfx,pw,X509KeyStorageFlags.UserKeySet);}
        finally{Array.Clear(pfx,0,pfx.Length);}
      }
    }
  }
  public static void ReadAll(Stream x,byte[] b,int offset,int len) {
    while(len>0){int n=x.Read(b,offset,len);if(n==0)throw new EndOfStreamException();len-=n;offset+=n;}
  }
  public static void Write(Stream s,byte type,byte[] b,int count){
    var header=new byte[]{type,(byte)(count>>24),(byte)(count>>16),(byte)(count>>8),(byte)count};
    s.Write(header,0,5);if(count>0)s.Write(b,0,count);
  }
  public static byte Read(Stream s, byte[] header,byte[] data,Func<byte,int,bool> accept,out int n){
    ReadAll(s,header,0,5);
    n=(header[1]<<24)|(header[2]<<16)|(header[3]<<8)|header[4];
    if(n<0||n>data.Length||!accept(header[0],n))throw new IOException("Недопустимый пакет.");
    ReadAll(s,data,0,n);return header[0];
  }
  internal static bool AuthenticateGuest(Stream s,byte[] secret,Func<bool> fresh){
    var offered=new byte[Invitation.NonceLength];int n;
    try{
      Read(s,new byte[5],offered,(t,k)=>t==Hello&&k==offered.Length,out n);
      return Invitation.Same(offered,secret)&&fresh();
    }finally{Array.Clear(offered,0,offered.Length);}
  }
  public static void Config(TcpClient c){c.NoDelay=true;c.ReceiveTimeout=9000;c.SendTimeout=9000;}
  public static SslStream Client(TcpClient c,Invitation invite){return Client(c.GetStream(),invite);}
  public static SslStream Client(Stream transport,Invitation invite){
    var s=new SslStream(transport,false,(sender,cert,chain,errors)=>{
      return cert!=null&&Invitation.Same(invite.Pin,Invitation.Hash(cert.GetRawCertData()));
    });
    try{s.ReadTimeout=9000;s.WriteTimeout=9000;s.AuthenticateAsClient("Linc session",null,SslProtocols.Tls12,false);
      if(!s.IsEncrypted||!s.IsSigned)throw new AuthenticationException();return s;}
    catch{s.Dispose();throw;}
  }
  public static SslStream Server(TcpClient c,X509Certificate2 cert){return Server(c.GetStream(),cert);}
  public static SslStream Server(Stream transport,X509Certificate2 cert){
    var s=new SslStream(transport,false);
    try{s.ReadTimeout=7000;s.WriteTimeout=7000;s.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
      if(!s.IsEncrypted||!s.IsSigned)throw new AuthenticationException();return s;}
    catch{s.Dispose();throw;}
  }
}
interface ISessionHost : IDisposable {
  Invitation Invite {get;}
  void Stop();
  void Run(Func<string,int> approve,Action<int,SslStream,CancellationToken> session);
}
sealed class Host : ISessionHost {
  readonly TcpListener listen; readonly X509Certificate2 cert;
  readonly CancellationTokenSource stop=new CancellationTokenSource();
  readonly object gate=new object();
  TcpClient peer;
  readonly Stopwatch age=Stopwatch.StartNew();
  readonly TimeSpan ttl;
  readonly bool loopback;
  readonly int maxSeconds;
  public Invitation Invite {get;private set;}
  public Host(IPAddress ip,TimeSpan ttl,bool test=false,int seconds=3600){
    if(!Invitation.Allowed(ip,test))throw new IOException("Нет подходящей локальной сети.");
    this.ttl=ttl;loopback=test;maxSeconds=seconds;
    cert=Wire.NewCert();
    listen=new TcpListener(ip,0);
    try{
      listen.Server.ExclusiveAddressUse=true;listen.Start(2);
      Invite=new Invitation{Address=ip,Port=((IPEndPoint)listen.LocalEndpoint).Port,Pin=Invitation.Hash(cert.RawData),Secret=Invitation.Random(Invitation.NonceLength)};
    }catch{listen.Stop();cert.Dispose();throw;}
  }
  public void Run(Func<string,int> approve,Action<int,SslStream,CancellationToken> session){
    try{
      for(int attempts=0;attempts<6&&!stop.IsCancellationRequested&&age.Elapsed<ttl;){
        if(!listen.Pending()){stop.Token.WaitHandle.WaitOne(120);continue;}
        TcpClient c=listen.AcceptTcpClient();attempts++;
        lock(gate){if(stop.IsCancellationRequested){c.Close();break;}peer=c;}
        bool acceptedToken=false;
        try{
          using(c){
            var ip=((IPEndPoint)c.Client.RemoteEndPoint).Address;
            if(!Invitation.Allowed(ip,loopback))continue;
            Wire.Config(c);
            using(var s=Wire.Server(c,cert)){
              bool auth=Wire.AuthenticateGuest(s,Invite.Secret,()=>age.Elapsed<ttl);
              if(!auth){Wire.Write(s,Wire.Verdict,new byte[]{0},1);continue;}
              acceptedToken=true;listen.Stop();
              int verdict=approve(ip.ToString());
              if(stop.IsCancellationRequested)break;
              Wire.Write(s,Wire.Verdict,new byte[]{(byte)verdict},1);
              if(verdict==1||verdict==2){
                s.ReadTimeout=8000;s.WriteTimeout=8000;
                using(var cap=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
                  cap.CancelAfter(TimeSpan.FromSeconds(maxSeconds));
                  using(cap.Token.Register(()=>c.Close()))session(verdict,s,cap.Token);
                }
              }
              return;
            }
          }
        }catch(IOException){if(acceptedToken)throw;}
         catch(AuthenticationException){if(acceptedToken)throw;}
        finally{lock(gate){if(peer==c)peer=null;}}
      }
    }finally{Stop();cert.Dispose();}
  }
  public void Stop(){
    lock(gate){if(!stop.IsCancellationRequested)stop.Cancel();
      try{listen.Stop();}catch(SocketException){}
      try{if(peer!=null)peer.Close();}catch(SocketException){}
    }
  }
  public void Dispose(){Stop();}
}
sealed class Guest : IDisposable {
  readonly TcpClient c=new TcpClient(AddressFamily.InterNetwork);
  public SslStream Stream {get;private set;}
  internal double? TcpRttMilliseconds(){
    // SIO_TCP_INFO TCP_INFO_v0, measured to the other end of this exact TCP socket.
    // In relay mode that is the relay, not the other user's computer.
    const int tcpInfo=unchecked((int)0xD8000027);
    const int rttUsOffset=20;
    try{
      var socket=c.Client;
      if(socket==null||!socket.Connected)return null;
      var stats=new byte[128];
      int len=socket.IOControl(tcpInfo,new byte[4],stats);
      if(len<rttUsOffset+4)return null;
      uint rttUs=BitConverter.ToUInt32(stats,rttUsOffset);
      return rttUs==0?(double?)null:rttUs/1000.0;
    }catch(SocketException){return null;}
     catch(ObjectDisposedException){return null;}
     catch(PlatformNotSupportedException){return null;}
  }
  public int Connect(Invitation invite,CancellationToken cancel,LinkRelayEndpoint endpoint=null){
    using(cancel.Register(()=>c.Close())){
      if(invite.RelayTicket!=null){
        if(endpoint==null)throw new IOException("Интернет-режим недоступен в этой сборке.");
        Stream=Wire.Client(endpoint.Open(c,(byte)'G',invite.RelayTicket,cancel),invite);
      }else{
      var job=c.BeginConnect(invite.Address,invite.Port,null,null);
      using(var wait=job.AsyncWaitHandle){if(!wait.WaitOne(6500))throw new TimeoutException("ПК не ответил.");}
      c.EndConnect(job);Wire.Config(c);Stream=Wire.Client(c,invite);}
      Wire.Write(Stream,Wire.Hello,invite.Secret,invite.Secret.Length);
      Array.Clear(invite.Secret,0,invite.Secret.Length);
      Stream.ReadTimeout=52000;
      int n;var b=new byte[1];
      Wire.Read(Stream,new byte[5],b,(t,k)=>t==Wire.Verdict&&k==1,out n);
      if(!Wire.ValidGrant(b[0],invite.RelayTicket!=null))throw new IOException("Неверный ответ ПК.");
      Stream.ReadTimeout=8500;Stream.WriteTimeout=8500;
      return b[0];
    }
  }
  public void Dispose(){try{c.Close();}catch(SocketException){}}
}
}
