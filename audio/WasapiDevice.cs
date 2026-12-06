using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LinkAudio {
  // Construct ONLY on explicit consent in an attended session.
  // Neither factory enumerates capture endpoints or changes Windows audio settings.
  internal sealed class WasapiRenderTap : IRenderTap {
    static readonly Guid Pcm=new Guid("00000001-0000-0010-8000-00aa00389b71");
    static readonly Guid Float=new Guid("00000003-0000-0010-8000-00aa00389b71");
    readonly MMDeviceEnumerator enumerator;
    readonly MMDevice endpoint;
    readonly RenderLoopback capture;
    readonly SampleFormat format;
    int closed;
    public event Action<byte[],int> Samples;
    public event Action<Exception> Ended;
    public SampleFormat Format{get{return format;}}
    // Event-driven shared render loopback requires Windows 10 1703 or newer.
    sealed class RenderLoopback : WasapiCapture {
      public RenderLoopback(MMDevice endpoint) : base(endpoint,true,25){
        ShareMode=AudioClientShareMode.Shared;
      }
      protected override AudioClientStreamFlags GetAudioClientStreamFlags(){
        return base.GetAudioClientStreamFlags()|AudioClientStreamFlags.Loopback;
      }
    }
    public WasapiRenderTap(){
      enumerator=new MMDeviceEnumerator();
      try{
        endpoint=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        capture=new RenderLoopback(endpoint);
        var f=capture.WaveFormat;var ext=f as WaveFormatExtensible;
        bool floating=f.Encoding==WaveFormatEncoding.IeeeFloat||(ext!=null&&ext.SubFormat==Float);
        if(!floating&&f.Encoding!=WaveFormatEncoding.Pcm&&(ext==null||ext.SubFormat!=Pcm))throw new NotSupportedException("Playback endpoint is not PCM");
        format=new SampleFormat(f.SampleRate,f.Channels,f.BitsPerSample,floating);
        if(format.Align!=f.BlockAlign)throw new NotSupportedException("Unexpected playback frame alignment");
        capture.DataAvailable+=Data;
        capture.RecordingStopped+=Stopped;
      }catch{Dispose();throw;}
    }
    public void Start(){capture.StartRecording();}
    void Data(object sender,WaveInEventArgs e){var callback=Samples;if(callback!=null)callback(e.Buffer,e.BytesRecorded);}
    void Stopped(object sender,StoppedEventArgs e){var callback=Ended;if(callback!=null)callback(e.Exception);}
    public void Dispose(){
      if(System.Threading.Interlocked.Exchange(ref closed,1)!=0)return;
      try{
        if(capture!=null){capture.DataAvailable-=Data;capture.RecordingStopped-=Stopped;capture.Dispose();}
      }finally{try{if(endpoint!=null)endpoint.Dispose();}finally{enumerator.Dispose();}}
    }
  }
  internal sealed class WasapiPlayback : IOutput {
    readonly MMDeviceEnumerator enumerator;
    readonly MMDevice endpoint;
    readonly WasapiOut player;
    int closed;
    public event Action<Exception> Ended;
    public WasapiPlayback(){
      enumerator=new MMDeviceEnumerator();
      try{
        endpoint=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        player=new WasapiOut(endpoint,AudioClientShareMode.Shared,true,40);
        player.PlaybackStopped+=Stopped;
      }catch{Dispose();throw;}
    }
    void Stopped(object sender,StoppedEventArgs e){var callback=Ended;if(callback!=null)callback(e.Exception);}
    public void Start(Func<byte[],int,int,int> fill){player.Init(new PCMProvider(fill));player.Play();}
    public void Dispose(){
      if(System.Threading.Interlocked.Exchange(ref closed,1)!=0)return;
      try{
        if(player!=null){player.PlaybackStopped-=Stopped;player.Dispose();}
      }finally{try{if(endpoint!=null)endpoint.Dispose();}finally{enumerator.Dispose();}}
    }
    sealed class PCMProvider : IWaveProvider {
      readonly Func<byte[],int,int,int> fill;
      readonly WaveFormat format=new WaveFormat(48000,16,2);
      public PCMProvider(Func<byte[],int,int,int> fill){this.fill=fill;}
      public WaveFormat WaveFormat{get{return format;}}
      public int Read(byte[] data,int offset,int size){return fill(data,offset,size);}
    }
  }
}
