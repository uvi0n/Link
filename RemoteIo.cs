
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace LinkApp {
sealed class AdaptivePicture {
  readonly int maximum;
  readonly bool enabled;
  int over, healthy;
  long lastStep;
  public int Level {get;private set;}
  public AdaptivePicture(int selected,bool enabled){this.enabled=enabled;maximum=Level=selected;}
  public bool Observe(int target,int activeMs,int writeMs,long now){
    if(!enabled)return false;
    bool overload=activeMs>target+target/4||writeMs>Math.Max(40,target/2);
    bool headroom=activeMs<target*3/4&&writeMs<Math.Min(30,target/3);
    if(overload){over++;healthy=0;}
    else if(headroom){healthy++;over=0;}
    else{over=healthy=0;}
    if(Level>0&&over>=3&&now-lastStep>=1200){Level--;lastStep=now;over=healthy=0;return true;}
    if(Level<maximum&&healthy>=24&&now-lastStep>=8000){Level++;lastStep=now;over=healthy=0;return true;}
    return false;
  }
}
static class RemoteIo {
  [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
  static extern int memcmp([In] byte[] a,[In] byte[] b,UIntPtr count);
  internal static bool SamePixels(byte[] a,byte[] b){
    return a!=null&&b!=null&&a.Length==b.Length&&
      (a.Length==0||Object.ReferenceEquals(a,b)||memcmp(a,b,(UIntPtr)(uint)a.Length)==0);
  }
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr source,int sx,int sy,int rop);
  [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,IntPtr source,int sx,int sy,int sw,int sh,int rop);
  [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
  [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,ref InputNative input,int size);
  [StructLayout(LayoutKind.Sequential)] struct Mouse { public int x,y;public uint data,flags,time;public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct Keyboard { public ushort key,scan;public uint flags,time;public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct NativeUnion{[FieldOffset(0)]public Mouse m;[FieldOffset(0)]public Keyboard k;}
  [StructLayout(LayoutKind.Sequential)] struct InputNative {public uint type;public NativeUnion data;}
  static readonly int Owner=Process.GetCurrentProcess().Id;
  static bool OwnWindow(IntPtr hwnd){
    uint pid;if(hwnd==IntPtr.Zero)return false;
    GetWindowThreadProcessId(GetAncestor(hwnd,2),out pid);return pid==Owner;
  }
  static bool NativeMouse(uint flags,uint data){
    var i=new InputNative{type=0};i.data.m.flags=flags;i.data.m.data=data;
    return SendInput(1,ref i,Marshal.SizeOf(typeof(InputNative)))==1;
  }
  static bool NativeKey(ushort key,bool up){
    var i=new InputNative{type=1};i.data.k.key=key;
    i.data.k.flags=(uint)(up?2:0)|((key>=0x21&&key<=0x2e)?1u:0u);
    return SendInput(1,ref i,Marshal.SizeOf(typeof(InputNative)))==1;
  }
  public static bool KeyAllowed(int k){
    return (k>=0x30&&k<=0x39)||(k>=0x41&&k<=0x5a)||(k>=0x60&&k<=0x6f)||
      (k>=0x70&&k<=0x7b)||(k>=0xba&&k<=0xc0)||(k>=0xdb&&k<=0xde)||
      k==8||k==9||k==13||k==16||k==17||k==18||k==27||k==32||k==0xa0||k==0xa1||k==0xa2||k==0xa3||k==0xa4||k==0xa5||
      (k>=0x21&&k<=0x28)||k==0x2d||k==0x2e;
  }
  public static byte[] Command(byte kind,int a=0,int b=0){
    return new[]{kind,(byte)a,(byte)(a>>8),(byte)b,(byte)(b>>8)};
  }
  public static bool CheckCommand(byte[] cmd){
    if(cmd==null||cmd.Length<5||cmd[0]<1||cmd[0]>9)return false;
    int a=cmd[1]|(cmd[2]<<8),b=cmd[3]|(cmd[4]<<8);
    if(cmd[0]==6)return b==0&&((short)a)>=-480&&((short)a)<=480&&a!=0;
    if(cmd[0]==7||cmd[0]==8)return b==0&&KeyAllowed(a);
    if(cmd[0]==9)return a==0&&b==0;
    return true;
  }
  public static Point PointFor(Rectangle bounds,int x,int y){
    return new Point(bounds.X+(int)((bounds.Width-1)*(long)x/65535),bounds.Y+(int)((bounds.Height-1)*(long)y/65535));
  }
  sealed class Inputs:IDisposable {
    readonly Rectangle area;readonly HashSet<ushort> keys=new HashSet<ushort>();
    bool left,right;
    public Inputs(Rectangle bounds){area=bounds;}
    public void Apply(byte[] cmd){
      int a=cmd[1]|(cmd[2]<<8),b=cmd[3]|(cmd[4]<<8);
      switch(cmd[0]){
        case 1:case 2:case 3:case 4:case 5:
          var p=PointFor(area,a,b);bool deny=OwnWindow(WindowFromPoint(p));
          if(!deny)SetCursorPos(p.X,p.Y);
          if(cmd[0]==2&&!deny&&!left&&NativeMouse(2,0))left=true;
          if(cmd[0]==3&&left){NativeMouse(4,0);left=false;}
          if(cmd[0]==4&&!deny&&!right&&NativeMouse(8,0))right=true;
          if(cmd[0]==5&&right){NativeMouse(16,0);right=false;}
          break;
        case 6:if(!OwnWindow(GetForegroundWindow()))NativeMouse(0x800,unchecked((uint)(int)(short)a));break;
        case 7:if(!OwnWindow(GetForegroundWindow())&&NativeKey((ushort)a,false))keys.Add((ushort)a);break;
        case 8:if(keys.Remove((ushort)a))NativeKey((ushort)a,true);break;
        case 9:Dispose();break;
      }
    }
    public void Dispose(){
      if(left){NativeMouse(4,0);left=false;}
      if(right){NativeMouse(16,0);right=false;}
      foreach(var key in keys)NativeKey(key,true);
      keys.Clear();
    }
  }
  internal static Size NativeFrameLimit(Rectangle bounds){
    return bounds.Height>bounds.Width?new Size(2160,3840):new Size(3840,2160);
  }
  internal static int CapturePeriodMilliseconds(int preset,int idle,int lastFrameBytes){
    if(preset==3){
      if(idle>=8)return 130;
      // Keep at most one frame in flight, and give large frames more time.
      return lastFrameBytes>256*1024?125:83;
    }
    // Back off on still screens without making the first desktop change wait 220 ms.
    if(idle>=8)return preset==0?180:125;
    // Keep the previous cadence for heavy frames instead of increasing peak bandwidth.
    return preset==0?100:lastFrameBytes>128*1024?83:67;
  }
  internal sealed class BoundedJpeg:IDisposable {
    readonly ImageCodecInfo codec=ImageCodecInfo.GetImageEncoders().First(x=>x.FormatID==ImageFormat.Jpeg.Guid);
    readonly MemoryStream encoded=new MemoryStream(128*1024);
    readonly EncoderParameters primary, fallback, emergency, compact, lastResort;
    static EncoderParameters At(int quality){
      var p=new EncoderParameters(1);p.Param[0]=new EncoderParameter(Encoder.Quality,(long)quality);return p;
    }
    public BoundedJpeg(int quality,bool native=false){
      primary=At(quality);fallback=At(quality>68?68:50);emergency=quality>68?At(50):null;
      if(native){compact=At(26);lastResort=At(9);}
    }
    int Encode(Bitmap bitmap,EncoderParameters quality){
      encoded.Position=0;encoded.SetLength(0);bitmap.Save(encoded,codec,quality);return checked((int)encoded.Length);
    }
    public byte[] Encode(Bitmap bitmap,out int size){
      size=Encode(bitmap,primary);
      if(size>Wire.MaxFrame)size=Encode(bitmap,fallback);
      if(size>Wire.MaxFrame&&emergency!=null)size=Encode(bitmap,emergency);
      if(size>Wire.MaxFrame&&compact!=null)size=Encode(bitmap,compact);
      if(size>Wire.MaxFrame&&lastResort!=null)size=Encode(bitmap,lastResort);
      if(size>Wire.MaxFrame&&compact!=null){
        double scale=Math.Min(1,Math.Min(1600.0/bitmap.Width,900.0/bitmap.Height));
        using(var smaller=new Bitmap(bitmap,Math.Max(1,(int)(bitmap.Width*scale)),Math.Max(1,(int)(bitmap.Height*scale)))){
          size=Encode(smaller,primary);
          if(size>Wire.MaxFrame)size=Encode(smaller,emergency);
          if(size>Wire.MaxFrame)size=Encode(smaller,compact);
        }
      }
      if(size>Wire.MaxFrame)throw new IOException("Кадр слишком большой. Попробуй экономный режим.");
      return encoded.GetBuffer();
    }
    public void Dispose(){encoded.Dispose();primary.Dispose();fallback.Dispose();if(emergency!=null)emergency.Dispose();if(compact!=null)compact.Dispose();if(lastResort!=null)lastResort.Dispose();}
  }
  sealed class Capture:IDisposable {
    readonly Rectangle bounds;
    readonly Bitmap bitmap;
    readonly Graphics target;
    byte[] pixels,former;
    bool previousFrame;
    readonly IntPtr source;
    readonly BoundedJpeg encoder;
    readonly bool nativeSize;
    public Capture(Rectangle r,int maxWidth,int maxHeight,int quality,bool native=false){
      bounds=r;
      double scale=Math.Min(1,Math.Min((double)maxWidth/r.Width,(double)maxHeight/r.Height));
      bitmap=new Bitmap(Math.Max(1,(int)(r.Width*scale)),Math.Max(1,(int)(r.Height*scale)),PixelFormat.Format24bppRgb);
      target=Graphics.FromImage(bitmap);
      pixels=new byte[bitmap.Width*3*bitmap.Height];former=new byte[pixels.Length];
      encoder=new BoundedJpeg(quality,native);
      nativeSize=bitmap.Width==r.Width&&bitmap.Height==r.Height;

      source=GetDC(IntPtr.Zero);
      if(source==IntPtr.Zero){Dispose();throw new IOException("Экран недоступен.");}
    }
    public byte[] Next(out int size){
      size=0;
      var h=target.GetHdc();
      try{
        const int srccopy=0x00cc0020;
        bool copied;
        if(nativeSize)copied=BitBlt(h,0,0,bitmap.Width,bitmap.Height,source,bounds.X,bounds.Y,srccopy);
        else{
          SetStretchBltMode(h,4);
          copied=StretchBlt(h,0,0,bitmap.Width,bitmap.Height,source,bounds.X,bounds.Y,bounds.Width,bounds.Height,srccopy);
        }
        if(!copied)throw new IOException("Экран недоступен.");
      }finally{target.ReleaseHdc(h);}
      var p=bitmap.LockBits(new Rectangle(0,0,bitmap.Width,bitmap.Height),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
      try{
        int row=bitmap.Width*3;
        if(p.Stride==row)Marshal.Copy(p.Scan0,pixels,0,pixels.Length);
        else{
          if(Math.Abs(p.Stride)<row)throw new IOException("Некорректный шаг строк кадра.");
          for(int y=0;y<bitmap.Height;y++)Marshal.Copy(IntPtr.Add(p.Scan0,y*p.Stride),pixels,y*row,row);
        }
      }
      finally{bitmap.UnlockBits(p);}
      if(previousFrame&&SamePixels(former,pixels))return null;
      var frame=encoder.Encode(bitmap,out size);
      var swap=former;former=pixels;pixels=swap;previousFrame=true;
      return frame;
    }
    public void Dispose(){
      if(source!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,source);
      encoder.Dispose();target.Dispose();bitmap.Dispose();
    }
  }
  public static bool HostPacket(int verdict,byte kind,int count){return (kind==Wire.Pulse&&count==0)||(verdict==2&&kind==Wire.Input&&count==5);}
  static Capture NewCapture(Rectangle bounds,int preset){
    int maxW=preset==0?960:preset==1?1280:1600,maxH=preset==0?540:preset==1?720:900;
    if(preset==3){var lim=NativeFrameLimit(bounds);maxW=lim.Width;maxH=lim.Height;}
    int quality=preset==0?55:preset==1?68:preset==3?87:82;
    return new Capture(bounds,maxW,maxH,quality,preset==3);
  }
  public static void Serve(SslStream s,Rectangle bounds,int verdict,int preset,CancellationToken cancel,Action onDone,bool adaptive=false){
    bool allowAudio=(verdict&Wire.AudioGrant)!=0;
    int control=Wire.ControlGrant(verdict);
    var read=Task.Run(()=>{
      using(var input=new Inputs(bounds)){
        try {
          byte[] h=new byte[5],b=new byte[5];int n,events=0;var interval=Stopwatch.StartNew();
          while(!cancel.IsCancellationRequested){
            byte type=Wire.Read(s,h,b,(t,k)=>HostPacket(control,t,k),out n);
            if(type==Wire.Input){
              if(interval.ElapsedMilliseconds>1000){interval.Restart();events=0;}
              if(++events>220||!CheckCommand(b))throw new IOException("Недопустимый ввод.");
              if(cancel.IsCancellationRequested)break;
              input.Apply(b);
            }
          }
        }finally{onDone();}
      }
    });
    try{
      var picture=new AdaptivePicture(preset,adaptive);
      var lifetime=Stopwatch.StartNew();
      using(var playback=new LinkAudio.PlaybackCapture()){
        Capture cap=NewCapture(bounds,picture.Level);
        try{
        bool audio=allowAudio&&playback.Start(true,true,()=>new LinkAudio.WasapiRenderTap());
        var pcm=audio?new byte[LinkAudio.Blocks.Frame]:null;
        var heartbeat=Stopwatch.StartNew();int idle=0,lastFrameBytes=0;
        while(!cancel.IsCancellationRequested&&!read.IsCompleted){
          var start=Stopwatch.StartNew();
          int count;var frame=cap.Next(out count);
          int writeMs=0;
          if(frame!=null){
            int beforeWrite=(int)start.ElapsedMilliseconds;
            Wire.Write(s,Wire.Frame,frame,count);
            writeMs=(int)start.ElapsedMilliseconds-beforeWrite;
            heartbeat.Restart();idle=0;lastFrameBytes=count;
          }
          else{
            idle++;
            if(heartbeat.ElapsedMilliseconds>=1100){Wire.Write(s,Wire.Pulse,null,0);heartbeat.Restart();}
          }
          int period=CapturePeriodMilliseconds(picture.Level,idle,lastFrameBytes);
          if(frame!=null&&picture.Observe(period,(int)start.ElapsedMilliseconds,writeMs,lifetime.ElapsedMilliseconds)&&
             !cancel.IsCancellationRequested&&!read.IsCompleted){
            cap.Dispose();cap=null;
            cap=NewCapture(bounds,picture.Level);
            lastFrameBytes=0;
          }
          if(!audio)cancel.WaitHandle.WaitOne(Math.Max(1,period-(int)start.ElapsedMilliseconds));
          else while(!cancel.IsCancellationRequested&&!read.IsCompleted){
            for(int i=0;i<3&&playback.TryTake(pcm)&&!cancel.IsCancellationRequested;i++)Wire.Write(s,Wire.Audio,pcm,pcm.Length);
            int remaining=period-(int)start.ElapsedMilliseconds;
            if(remaining<=0)break;
            cancel.WaitHandle.WaitOne(Math.Min(10,remaining));
          }
        }
        }finally{if(cap!=null)cap.Dispose();}
      }
    }finally{
      onDone();
      try{read.Wait(1000);}catch(AggregateException){}
    }
  }
  public static bool JpegSize(byte[] b,int n,out int width,out int height,bool native=false){
    width=height=0;if(n<11||n>b.Length||b[0]!=255||b[1]!=216)return false;
    for(int p=2;p<n-3;){
      if(b[p++]!=255)return false;
      while(p<n&&b[p]==255)p++;
      if(p+2>=n)return false;
      int marker=b[p++];if(marker==0xda||marker==0xd9)return false;
      int len=(b[p]<<8)|b[p+1];if(len<2||p+len>n)return false;
      if(marker==0xc0){
        if(len<11||b[p+2]!=8)return false;
        height=(b[p+3]<<8)|b[p+4];width=(b[p+5]<<8)|b[p+6];
        bool dimensions=native?Math.Max(width,height)<=3840&&Math.Min(width,height)<=2160:width<=1600&&height<=900;
        return width>=1&&height>=1&&dimensions&&(b[p+7]==1||b[p+7]==3);
      }
      p+=len;
    }
    return false;
  }
  public static BitmapSource Decode(byte[] frame,int n,bool native=false){
    int w,h;if(!JpegSize(frame,n,out w,out h,native))throw new IOException("Некорректный видеокадр.");
    var image=new BitmapImage();
    using(var m=new MemoryStream(frame,0,n,false)){
      image.BeginInit();image.StreamSource=m;image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();
    }
    if(image.PixelWidth!=w||image.PixelHeight!=h)throw new IOException("Некорректный размер видеокадра.");
    image.Freeze();return image;
  }
  public static byte[] Synthetic(){
    using(var b=new Bitmap(320,180))using(var g=Graphics.FromImage(b))using(var m=new MemoryStream()){
      g.Clear(Color.Navy);g.FillRectangle(Brushes.DeepSkyBlue,18,18,284,144);b.Save(m,ImageFormat.Jpeg);return m.ToArray();
    }
  }
}
sealed class Outbox {
  readonly object gate=new object();readonly Queue<byte[]> commands=new Queue<byte[]>();
  byte[] move;
  public void Add(byte[] b){
    lock(gate){
      if(b[0]==1){move=b;return;}
      if(b[0]==9||commands.Count>=96){commands.Clear();move=null;commands.Enqueue(RemoteIo.Command(9));return;}
      commands.Enqueue(b);
    }
  }
  public void WriteLoop(SslStream s,CancellationToken stop){
    var last=Stopwatch.StartNew();
    while(!stop.IsCancellationRequested){
      byte[] b=null;
      lock(gate){
        if(commands.Count>0)b=commands.Dequeue();
        else if(move!=null){b=move;move=null;}
      }
      if(b!=null){Wire.Write(s,Wire.Input,b,b.Length);last.Restart();}
      else if(last.ElapsedMilliseconds>=1700){Wire.Write(s,Wire.Pulse,null,0);last.Restart();}
      if(b==null||b[0]==1)stop.WaitHandle.WaitOne(b==null?20:28);
    }
  }
}
}
