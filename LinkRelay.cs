
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace LinkApp {
sealed class LinkRelayEndpoint {
  public string Hostname {get;private set;}
  public int Port {get;private set;}
  byte[] pin, admission;
  static byte[] Hex(string text) {
    if(text.Length!=64)throw new FormatException();
    var value=new byte[32];
    for(int i=0;i<32;i++)value[i]=Convert.ToByte(text.Substring(i*2,2),16);
    return value;
  }
  public static LinkRelayEndpoint TryLoad(){
    var root=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    var file=new FileInfo(Path.Combine(root,"link-relay.conf"));
    if(!file.Exists)return new LinkRelayEndpoint{Hostname="83.143.112.233",Port=38444,pin=Hex("28e8a17f67d646d1f193b01810a622f44345610a2106a880aa45fb9d8ec0a5fe"),admission=new byte[32]};
    if(file.Length>450)throw new IOException("Некорректная конфигурация интернет-режима.");
    var config=File.ReadAllLines(file.FullName);
    int port;
    if(config.Length!=4||Uri.CheckHostName(config[0])==UriHostNameType.Unknown||config[0].Length>253||
       !Int32.TryParse(config[1],out port)||port<1||port>65535)throw new IOException("Некорректная конфигурация интернет-режима.");
    try{return new LinkRelayEndpoint{Hostname=config[0],Port=port,pin=Hex(config[2]),admission=Hex(config[3])};}
    catch(FormatException){throw new IOException("Некорректный ключ интернет-режима.");}
  }
  internal SslStream Open(TcpClient c,byte role,byte[] ticket,CancellationToken cancel){
    using(cancel.Register(()=>c.Close())){
      var job=c.BeginConnect(Hostname,Port,null,null);
      using(var wait=job.AsyncWaitHandle){if(!wait.WaitOne(6500))throw new TimeoutException("Сервер Link не ответил.");}
      c.EndConnect(job);Wire.Config(c);
      var s=new SslStream(c.GetStream(),false,(obj,cert,chain,errors)=>{
        if(cert==null||!Invitation.Same(pin,Invitation.Hash(cert.GetRawCertData())))return false;
        using(var actual=new X509Certificate2(cert)){
          var now=DateTime.UtcNow;
          return now>=actual.NotBefore.ToUniversalTime()&&now<=actual.NotAfter.ToUniversalTime();
        }
      });
      try{
        s.ReadTimeout=9000;s.WriteTimeout=9000;
        s.AuthenticateAsClient(Hostname,null,SslProtocols.Tls12,false);
        var preface=new byte[65];Buffer.BlockCopy(admission,0,preface,0,32);
        preface[32]=role;Buffer.BlockCopy(ticket,0,preface,33,32);
        try{s.Write(preface,0,preface.Length);}finally{Array.Clear(preface,0,preface.Length);}
        RequireReady(s);
        return s;
      }catch{s.Dispose();throw;}
    }
  }
  internal static void RequireReady(SslStream s){
    if(s.ReadByte()!=(int)'Y')throw new IOException("Код недоступен. Создай новое приглашение Link.");
  }
}

sealed class RelayHost : ISessionHost {
  readonly TcpClient c=new TcpClient();
  readonly CancellationTokenSource stop=new CancellationTokenSource();
  readonly SslStream outer;
  readonly X509Certificate2 cert;
  readonly TimeSpan ttl;
  readonly System.Diagnostics.Stopwatch age=System.Diagnostics.Stopwatch.StartNew();
  int certificateDisposed;
  public Invitation Invite {get;private set;}
  public RelayHost(LinkRelayEndpoint endpoint,TimeSpan ttl,CancellationToken cancel){
    this.ttl=ttl;cert=Wire.NewCert();
    try{
      var ticket=Invitation.Random(32);
      outer=endpoint.Open(c,(byte)'H',ticket,cancel);
      Invite=new Invitation{RelayTicket=ticket,Pin=Invitation.Hash(cert.RawData),Secret=Invitation.Random(Invitation.NonceLength)};
    }catch{c.Close();cert.Dispose();throw;}
  }
  public void Run(Func<string,int> approve,Action<int,SslStream,CancellationToken> session){
    try{
      outer.ReadTimeout=(int)Math.Min(300000,ttl.TotalMilliseconds);
      using(stop.Token.Register(()=>c.Close())){
        LinkRelayEndpoint.RequireReady(outer);
        outer.ReadTimeout=9000;
        using(var inner=Wire.Server(outer,cert)){
          if(!Wire.AuthenticateGuest(inner,Invite.Secret,()=>age.Elapsed<ttl)){
            Wire.Write(inner,Wire.Verdict,new byte[]{0},1);return;
          }
          int verdict=approve("через интернет");
          if(stop.IsCancellationRequested)return;
          if(!Wire.ValidGrant(verdict,true))throw new IOException("Недопустимый режим сеанса.");
          Wire.Write(inner,Wire.Verdict,new byte[]{(byte)verdict},1);
          if(verdict!=0){
            inner.ReadTimeout=8000;inner.WriteTimeout=8000;
            using(var cap=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
              cap.CancelAfter(TimeSpan.FromHours(1));
              using(cap.Token.Register(()=>c.Close()))session(verdict,inner,cap.Token);
            }
          }
        }
      }
    }finally{
      Stop();
      if(Interlocked.Exchange(ref certificateDisposed,1)==0)cert.Dispose();
    }
  }
  public void Stop(){stop.Cancel();c.Close();}
  public void Dispose(){Stop();}
}
}
