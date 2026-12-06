
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: AssemblyTitle("Link")]
[assembly: AssemblyProduct("Link")]
[assembly: AssemblyVersion("0.1.10.0")]

namespace LinkApp {
sealed class NetworkChoice {
  static readonly string[] virtualMarkers={"virtual","hyper-v","vethernet","vmware","vbox","wsl",
    "docker","vpn","tunnel","wintun","wireguard","tailscale","zerotier","hamachi","openvpn",
    "tap-windows","tap adapter","tun adapter","sing-box","happ tunnel","netbird"};
  public readonly IPAddress Address;
  public readonly string Name;
  readonly NetworkInterfaceType kind;
  readonly bool gateway, virtualAdapter;
  public NetworkChoice(IPAddress address,string name,string description,NetworkInterfaceType kind,bool gateway){
    Address=address;this.kind=kind;this.gateway=gateway;
    string identity=(name??"")+" "+(description??"");
    virtualAdapter=kind==NetworkInterfaceType.Ppp||kind==NetworkInterfaceType.Tunnel||
      virtualMarkers.Any(x=>identity.IndexOf(x,StringComparison.OrdinalIgnoreCase)>=0);
    Name=new string((name??"").Where(c=>!Char.IsControl(c)&&Char.GetUnicodeCategory(c)!=
      System.Globalization.UnicodeCategory.Format).Take(48).ToArray()).Trim();
  }
  bool IsWifi{get{return kind==NetworkInterfaceType.Wireless80211;}}
  bool IsEthernet{get{return kind==NetworkInterfaceType.Ethernet||kind==NetworkInterfaceType.GigabitEthernet||
    kind==NetworkInterfaceType.FastEthernetFx||kind==NetworkInterfaceType.FastEthernetT||
    kind==NetworkInterfaceType.Ethernet3Megabit;}}
  int Rank{
    get{
      if(virtualAdapter||Address.GetAddressBytes()[0]==100)return 4;
      if(IsWifi||IsEthernet)return gateway?0:1;
      return gateway?2:3;
    }
  }
  public override string ToString(){
    string type=virtualAdapter?"VPN / виртуальная":(IsWifi?"Wi-Fi":IsEthernet?"Ethernet":"Сеть");
    return Address+"  ·  "+type+(Name.Length==0||Name.Equals(type,StringComparison.OrdinalIgnoreCase)?"":" ("+Name+")");
  }
  internal static NetworkChoice[] Order(IEnumerable<NetworkChoice> rows){
    return rows.Where(x=>Invitation.Private(x.Address))
      .OrderBy(x=>x.Rank).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)
      .ThenBy(x=>x.Address.ToString(),StringComparer.Ordinal)
      .GroupBy(x=>x.Address).Select(g=>g.First()).ToArray();
  }
  internal static NetworkChoice[] Local(){
    var rows=new List<NetworkChoice>();
    foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
      if(n.OperationalStatus!=OperationalStatus.Up)continue;
      try{
        var props=n.GetIPProperties();
        bool gateway=props.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork&&
          !IPAddress.Any.Equals(g.Address));
        foreach(var unicast in props.UnicastAddresses){
          if(Invitation.Private(unicast.Address))rows.Add(new NetworkChoice(unicast.Address,n.Name,
            n.Description,n.NetworkInterfaceType,gateway));
        }
      }catch(NetworkInformationException){}
    }
    return Order(rows);
  }
  internal static int Selection(NetworkChoice[] choices,IPAddress previous){
    int index=Array.FindIndex(choices,x=>x.Address.Equals(previous));
    return index>=0?index:choices.Length>0?0:-1;
  }
}
static class App {
  [STAThread] static int Main(string[] args){
    AppDomain.CurrentDomain.AssemblyResolve+=ResolveBundledAudio;
    return Start(args);
  }
  static Assembly ResolveBundledAudio(object sender,ResolveEventArgs args){
    string name=new AssemblyName(args.Name).Name;
    if(name!="NAudio.Core"&&name!="NAudio.Wasapi")return null;
    foreach(var loaded in AppDomain.CurrentDomain.GetAssemblies())if(loaded.FullName==args.Name)return loaded;
    using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Link."+name+".dll")){
      if(s==null)return null;
      var bytes=new byte[(int)s.Length];Wire.ReadAll(s,bytes,0,bytes.Length);
      return Assembly.Load(bytes);
    }
  }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  static int Start(string[] args){
    var exe=Assembly.GetExecutingAssembly().Location;
    var root=Path.GetDirectoryName(exe);
    if((args.Length==2||args.Length==3)&&args[0]=="--apply-link-update"){
      int parent;
      return Int32.TryParse(args[1],out parent)&&parent>0 ? LinkUpdate.Apply(exe,parent,args.Length==3&&args[2]=="--test") : 4;
    }
    if(args.Length==2&&args[0]=="--update-check-test"){
      try{File.WriteAllText(args[1],LinkUpdate.Check(root,CancellationToken.None,true));return 0;}
      catch(Exception e){File.WriteAllText(args[1],e.ToString());return 2;}
    }
    if(args.Length==1&&args[0]=="--update-apply-test")return LinkUpdate.StartPending(root,true,false)?0:6;
    if(args.Length==1&&args[0]=="--check-bundled-audio"){
      foreach(var name in new[]{"NAudio.Core","NAudio.Wasapi"}){
        var a=Assembly.Load(name);
        if(a==null||!String.IsNullOrEmpty(a.Location))return 9;
      }
      return 0;
    }
    if(args.Length==2&&args[0]=="--ui-preview"){
      try{Directory.CreateDirectory(args[1]);var item=new Dashboard(Path.Combine(args[1],"appearance-preview.txt"));item.RenderPreviews(args[1]);item.Close();return 0;}
      catch(Exception e){File.WriteAllText(Path.Combine(args[1],"ui-preview-error.txt"),e.ToString());return 2;}
    }
    if(args.Length==2&&args[0]=="--self-test"){
      try{Tests.Run();var test=new Dashboard();test.Measure(new Size(920,660));test.Arrange(new Rect(0,0,920,660));test.UpdateLayout();test.Close();File.WriteAllText(args[1],"PASS: secure pairing, rejected false pins/tokens, no frame before approval, view-only blocks input, synthetic JPEG, UI layout.");return 0;}
      catch(Exception e){File.WriteAllText(args[1],e.ToString());return 2;}
    }
    using(var mutex=new Mutex(true,@"Local\Linc.App.v1",out first)){
      if(!first){MessageBox.Show("Link уже открыт.","Link");return 0;}
      if(args.Length==0&&LinkUpdate.StartPending(root,false,false))return 0;
      var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
      return app.Run(new Dashboard());
    }
  }
  static bool first;
}
sealed class LatestPicture {
  BitmapSource pending;
  int ticket;
  long skipped;
  public long Skipped{get{return Interlocked.Read(ref skipped);}}
  public bool Offer(BitmapSource frame){
    if(Interlocked.Exchange(ref pending,frame)!=null)Interlocked.Increment(ref skipped);
    return Interlocked.Exchange(ref ticket,1)==0;
  }
  public BitmapSource Take(){
    Interlocked.Exchange(ref ticket,0);
    return Interlocked.Exchange(ref pending,null);
  }
  internal static string Summary(bool relay,double? tcpRtt,int width,int height,long skipped){
    string route=relay?"TCP до сервера Link":"TCP до ПК";
    string delay=!tcpRtt.HasValue?"—":tcpRtt.Value<1?"<1 мс":Math.Round(tcpRtt.Value).ToString()+" мс";
    string resolution=width>0&&height>0?"Кадр "+width+"×"+height+"   ·   ":"";
    return route+": "+delay+"   ·   "+resolution+"Не показано кадров: "+skipped;
  }
}
sealed partial class Dashboard:Window {
  [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
  [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref uint value,int size);
  const int UseImmersiveDark=20, BorderColor=34, CaptionColor=35, CaptionTextColor=36;
  const int HotId=8755;
  string stopShortcut;
  internal static string ChooseStopShortcut(Func<uint,bool> bind){return bind(0x4002)?"Ctrl+F10":bind(0x4003)?"Ctrl+Alt+F10":null;}
  static Brush ColorAt(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
  readonly Brush ink=ColorAt("#ECF4FF"), dim=ColorAt("#9CAEC8"), muted=ColorAt("#182336"), teal=ColorAt("#99E9DE"), red=ColorAt("#FFB7B7");
  readonly Grid shell=new Grid();
  readonly ScrollViewer hostScroll, homeScroll;
  readonly DockPanel homeFrame=new DockPanel();
  Button internetSegment,lanSegment;
  int activeTheme;
  readonly TextBlock status, inviteLabel, viewerStatus, hostMode, hostWarning, hostClock;
  readonly StackPanel basePage, hostPage, watchPage, approval;
  readonly TextBox code, invitation;
  readonly ComboBox network, quality, connectionMode, appearance;
  readonly StackPanel localNetworkOptions;
  readonly TextBlock pilotHint;
  readonly LinkRelayEndpoint relayEndpoint;
  bool InternetSelected{get{return relayEndpoint!=null&&connectionMode.SelectedIndex==1;}}
  readonly TextBlock networkHint;
  readonly StackPanel shareOptions;
  readonly Button shareSettings;
  readonly Button hostGo, guestGo, shareCopy, viewApprove, controlApprove, dismiss;
  readonly CheckBox audioApprove;
  readonly Image preview;
  ISessionHost host; Guest guest; CancellationTokenSource life;
  Outbox box; TaskCompletionSource<int> decision;
  int round;
  readonly CheckBox adaptivePicture;
  readonly TextBlock viewerDiagnostics;
  System.Windows.Threading.DispatcherTimer diagnosticsClock;
  bool normalAdaptive=true, nativeAdaptive, settingAdaptive;
  volatile bool closing;
  bool allowedControl, ownsHotkey, holdingLeft,holdingRight, hostLayout, clipboardOwned;
  string copiedInvite;
  System.Windows.Threading.DispatcherTimer invitationClock;
  DateTime expiry;
  double prevWidth,prevHeight;
  IntPtr window;
  WindowStartupLocation initialLocation=WindowStartupLocation.CenterScreen;

  readonly string[] paletteKeys={"LinkWindow","LinkCard","LinkInputBg","LinkButtonBg","LinkBorder","LinkText","LinkDim","LinkAccent","LinkOnAccent","LinkStop","LinkSelected","LinkHover"};
  readonly string[][] palettes={
    new[]{"#1B1C1E","#242527","#1B1C1E","#282A2D","#393B3E","#F1F2F4","#A5A9B0","#ACD597","#18241A","#FFB9C1","#35383B","#26FFFFFF"},
    new[]{"#F5F6F4","#FFFFFF","#F5F7F5","#EBEEEB","#D5DAD5","#202623","#505A54","#467442","#FFFFFF","#FFB9C1","#DCE7DB","#1A000000"}
  };
  static readonly string defaultThemeFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Linc","appearance-v2.txt");
  readonly string themeFile;
  void Palette(int mode){
    activeTheme=mode;
    for(int i=0;i<paletteKeys.Length;i++){
      Brush b=ColorAt(palettes[mode][i]);b.Freeze();Resources[paletteKeys[i]]=b;
    }
  }
  static uint ColorRef(Color c){return (uint)(c.R | c.G<<8 | c.B<<16);}
  uint CaptionBrush(string key){return ColorRef(((SolidColorBrush)Resources[key]).Color);}
  int ApplyCaption(){
    if(window==IntPtr.Zero)return -1;
    uint dark=SystemParameters.HighContrast||activeTheme==1?0u:1u;
    DwmSetWindowAttribute(window,UseImmersiveDark,ref dark,sizeof(uint));
    uint caption=SystemParameters.HighContrast?UInt32.MaxValue:CaptionBrush("LinkCard");
    uint text=SystemParameters.HighContrast?UInt32.MaxValue:CaptionBrush("LinkText");
    uint border=SystemParameters.HighContrast?UInt32.MaxValue:CaptionBrush("LinkBorder");
    int result=DwmSetWindowAttribute(window,CaptionColor,ref caption,sizeof(uint));
    DwmSetWindowAttribute(window,CaptionTextColor,ref text,sizeof(uint));
    DwmSetWindowAttribute(window,BorderColor,ref border,sizeof(uint));
    return result;
  }
  int PreferredTheme(){
    try{
      var file=new FileInfo(themeFile);
      if(file.Exists&&file.Length<8){int mode;if(Int32.TryParse(File.ReadAllText(themeFile),out mode)&&mode>=0&&mode<2)return mode;}
    }catch(IOException){}catch(UnauthorizedAccessException){}
    return 0;
  }
  void StoreTheme(int mode){
    try{Directory.CreateDirectory(Path.GetDirectoryName(themeFile));File.WriteAllText(themeFile,mode.ToString(System.Globalization.CultureInfo.InvariantCulture));}
    catch(IOException){}catch(UnauthorizedAccessException){}
  }
  void SetupAppearance(){
    using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("Link.Themes.xaml"))
      Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(file));
    Palette(PreferredTheme());
    SetResourceReference(BackgroundProperty,"LinkWindow");shell.SetResourceReference(Panel.BackgroundProperty,"LinkWindow");
  }
  static T VisualChild<T>(DependencyObject root) where T:DependencyObject{
    if(root is T)return (T)root;
    for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
      var child=VisualChild<T>(VisualTreeHelper.GetChild(root,i));if(child!=null)return child;
    }
    return null;
  }
  public void RenderPreviews(string dir){
    Directory.CreateDirectory(dir);
    appearance.SelectedIndex=0;
    appearance.SelectedIndex=1;
    if(activeTheme!=1||PreferredTheme()!=1)throw new IOException("Light appearance did not persist.");
    appearance.SelectedIndex=0;
    if(activeTheme!=0||PreferredTheme()!=0)throw new IOException("Dark appearance did not persist.");
    network.Items.Clear();
    network.Items.Add(new NetworkChoice(IPAddress.Parse("192.168.10.24"),"Wi-Fi","",NetworkInterfaceType.Wireless80211,true));network.SelectedIndex=0;
    hostGo.IsEnabled=true;network.IsEnabled=true;
    if((relayEndpoint==null&&connectionMode.Items.Count!=1)||(relayEndpoint!=null&&connectionMode.Items.Count!=2)||InternetSelected!=(relayEndpoint!=null))
      throw new IOException("Pilot visibility or default route changed.");
    if(relayEndpoint!=null){
      if(!InternetSelected||localNetworkOptions.Visibility!=Visibility.Collapsed||
         pilotHint.Visibility!=Visibility.Visible||!hostGo.IsEnabled)
        throw new IOException("Internet pilot controls did not switch.");
      lanSegment.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      if(InternetSelected||localNetworkOptions.Visibility!=Visibility.Visible||pilotHint.Visibility!=Visibility.Collapsed)
        throw new IOException("LAN fallback did not switch.");
      internetSegment.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    SetShareOptions(false);
    if(shareOptions.Visibility!=Visibility.Collapsed||System.Windows.Automation.AutomationProperties.GetName(hostGo)!="Создать код")
      throw new IOException("Default invite controls are not simplified or accessible.");
    shareSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    if(shareOptions.Visibility!=Visibility.Visible)throw new IOException("Share settings cannot be opened.");
    if(palettes.Length!=2||((SolidColorBrush)ColorAt(palettes[0][7])).Color!=(Color)ColorConverter.ConvertFromString("#ACD597")||
       ((SolidColorBrush)ColorAt(palettes[1][0])).Color.R<230)throw new IOException("Design theme fixtures changed.");
    SetShareOptions(false);
    for(int j=0;j<2;j++){
      Palette(j);
      shell.Measure(new Size(648,485));
      shell.Arrange(new Rect(0,0,648,485));shell.UpdateLayout();
      network.ApplyTemplate();quality.ApplyTemplate();hostGo.ApplyTemplate();guestGo.ApplyTemplate();
      if(network.Template.FindName("Field",network)==null||quality.Template.FindName("PART_Popup",quality)==null||
         hostGo.Template.FindName("Surface",hostGo)==null||guestGo.Template.FindName("Outline",guestGo)==null)
        throw new IOException("Styled WPF template missing.");
      var canvas=new RenderTargetBitmap(648,485,96,96,PixelFormats.Pbgra32);
      canvas.Render(shell);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(canvas));
      using(var stream=File.Create(Path.Combine(dir,"theme-"+j+".png")))encoder.Save(stream);
    }
    Palette(0);
    SetShareOptions(true);
    shell.Measure(new Size(648,640));
    shell.Arrange(new Rect(0,0,648,640));shell.UpdateLayout();
    var settingsCanvas=new RenderTargetBitmap(648,640,96,96,PixelFormats.Pbgra32);
    settingsCanvas.Render(shell);
    var settingsPng=new PngBitmapEncoder();settingsPng.Frames.Add(BitmapFrame.Create(settingsCanvas));
    using(var stream=File.Create(Path.Combine(dir,"share-settings.png")))settingsPng.Save(stream);
    SetShareOptions(false);
    shell.Measure(new Size(580,375));shell.Arrange(new Rect(0,0,580,375));shell.UpdateLayout();
    var bar=VisualChild<System.Windows.Controls.Primitives.ScrollBar>(homeScroll);
    if(bar==null)throw new IOException("Missing scroll bar.");
    bar.ApplyTemplate();
    if(bar.Template.FindName("PART_Track",bar)==null||Math.Abs(bar.Width-12)>.01||
       homeScroll.ScrollableHeight<=0||homeScroll.ScrollableWidth>0)
      throw new IOException("Themed scrolling or narrow layout failed.");
    var narrowCanvas=new RenderTargetBitmap(580,375,96,96,PixelFormats.Pbgra32);
    narrowCanvas.Render(shell);
    var narrowPng=new PngBitmapEncoder();narrowPng.Frames.Add(BitmapFrame.Create(narrowCanvas));
    using(var stream=File.Create(Path.Combine(dir,"narrow.png")))narrowPng.Save(stream);
    SetShareOptions(true);
    updateOpen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    shell.Measure(new Size(580,375));shell.Arrange(new Rect(0,0,580,375));shell.UpdateLayout();
    var toggle=VisualChild<CheckBox>(shareOptions);
    if(toggle==null)throw new IOException("Missing update switch.");
    toggle.ApplyTemplate();
    if(toggle.Template.FindName("ToggleTrack",toggle)==null)
      throw new IOException("Update switch style missing.");
    new WindowInteropHelper(this).EnsureHandle();
    var captionChecks=new List<string>();
    for(int j=0;j<2;j++){
      Palette(j);
      int result=ApplyCaption();
      if(Environment.OSVersion.Version.Build>=22000&&result!=0)
        throw new IOException("Window caption rejected by DWM: 0x"+result.ToString("X8"));
      captionChecks.Add("Palette "+j+": DWM status 0x"+result.ToString("X8")+", requested COLORREF 0x"+CaptionBrush("LinkCard").ToString("X6"));
    }
    File.WriteAllLines(Path.Combine(dir,"caption.txt"),captionChecks);
    Palette(0);ApplyCaption();
    Show(hostPage);ClearInvite();Collapse(hostClock);hostMode.Text="Запрос на подключение"; hostWarning.Text="Проверь, что это тот человек, которого ты ждёшь.";Reveal(approval);
    shell.Measure(new Size(648,485));shell.Arrange(new Rect(0,0,648,485));shell.UpdateLayout();
    controlApprove.ApplyTemplate();dismiss.ApplyTemplate();
    if(System.Windows.Automation.AutomationProperties.GetName(viewApprove)!="Только просмотр"||
       System.Windows.Automation.AutomationProperties.GetName(controlApprove)!="Разрешить управление")
      throw new IOException("Approval options not accessible.");
    if(controlApprove.Template.FindName("Surface",controlApprove)==null||dismiss.Template.FindName("Outline",dismiss)==null)
      throw new IOException("Approval buttons not styled.");
    var confirm=new RenderTargetBitmap(648,485,96,96,PixelFormats.Pbgra32);confirm.Render(shell);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(confirm));
    using(var stream=File.Create(Path.Combine(dir,"approval.png")))png.Save(stream);
    // Verify the visible controls without opening a network listener or a user window.
    if(adaptivePicture.IsChecked!=true)throw new IOException("Standard quality must adapt by default.");
    if(quality.Items.Count==4){
      quality.SelectedIndex=3;
      if(adaptivePicture.IsChecked!=false)throw new IOException("Native quality should remain fixed unless enabled.");
      quality.SelectedIndex=1;
      if(adaptivePicture.IsChecked!=true)throw new IOException("Switching profiles lost the standard choice.");
    }
    Show(watchPage);viewerStatus.Text="Только просмотр";
    var frame=RemoteIo.Synthetic();preview.Source=RemoteIo.Decode(frame,frame.Length);
    viewerDiagnostics.Text=LatestPicture.Summary(true,22,320,180,4);Reveal(viewerDiagnostics);
    preview.Height=330;
    shell.Measure(new Size(580,510));shell.Arrange(new Rect(0,0,580,510));shell.UpdateLayout();
    if(viewerDiagnostics.ActualHeight<=0||!viewerDiagnostics.Text.Contains("Не показано кадров: 4"))
      throw new IOException("Viewer diagnostics are not visible.");
    var view=new RenderTargetBitmap(580,510,96,96,PixelFormats.Pbgra32);
    view.Render(shell);
    var viewPng=new PngBitmapEncoder();viewPng.Frames.Add(BitmapFrame.Create(view));
    using(var stream=File.Create(Path.Combine(dir,"viewer-diagnostics.png")))viewPng.Save(stream);
  }
  TextBlock Text(string text,double em,Brush brush,bool bold=false){
    var t=new TextBlock{Text=text,FontSize=em,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
      TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,5)};
    t.SetResourceReference(TextBlock.ForegroundProperty,brush==dim?"LinkDim":brush==teal?"LinkAccent":"LinkText");
    return t;
  }
  static readonly Dictionary<string,Geometry> icons=BuildIcons();
  static Dictionary<string,Geometry> BuildIcons(){
    var data=new Dictionary<string,string>{
      {"gear","M9,3 H15 L15.6,5.4 17.6,6.3 19.9,5.5 21.9,8.9 20.2,10.7 V13.3 L21.9,15.1 19.9,18.5 17.6,17.7 15.6,18.6 15,21 H9 L8.4,18.6 6.4,17.7 4.1,18.5 2.1,15.1 3.8,13.3 V10.7 L2.1,8.9 4.1,5.5 6.4,6.3 8.4,5.4 Z M12,9 A3,3 0 1 1 11.99,9 Z"},
      {"chevron","M9,6 L15,12 9,18"},
      {"plus","M12,5 V19 M5,12 H19"},
      {"arrow","M4,12 H20 M14,6 L20,12 14,18"},
      {"globe","M12,3 A9,9 0 1 1 11.99,3 Z M3,12 H21 M12,3 C6,7 6,17 12,21 C18,17 18,7 12,3"},
      {"chain","M9,15 L15,9 M8,16 L6,18 A3,3 0 0 1 2,14 L7,9 A3,3 0 0 1 11,9 M16,8 L18,6 A3,3 0 0 1 22,10 L17,15 A3,3 0 0 1 13,15"},
      {"screen","M3,5 H21 V16 H3 Z M8,20 H16 M12,16 V20"},
      {"join","M4,5 H12 M4,5 V19 H12 M10,12 H21 M17,8 L21,12 17,16"},
      {"sliders","M4,6 H20 M4,12 H20 M4,18 H20 M8,3 V9 M15,9 V15 M10,15 V21"},
      {"copy","M8,8 H20 V20 H8 Z M16,4 H4 V16"},
      {"stop","M6,6 H18 V18 H6 Z"},
      {"eye","M2,12 C5,7 8,6 12,6 C16,6 19,7 22,12 C19,17 16,18 12,18 C8,18 5,17 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z"},
      {"keys","M3,6 H21 V18 H3 Z M6,10 H8 M11,10 H13 M16,10 H18 M7,14 H17"},
      {"deny","M6,6 L18,18 M18,6 L6,18"},
      {"shield","M12,3 L20,6 V12 C20,16 17,19 12,21 C7,19 4,16 4,12 V6 Z M8,12 L11,15 16,9"}
    };
    var result=new Dictionary<string,Geometry>();
    foreach(var item in data){var g=Geometry.Parse(item.Value);g.Freeze();result.Add(item.Key,g);}
    return result;
  }
  FrameworkElement MakeIcon(string key,int size,string resource="LinkAccent"){
    var symbol=new System.Windows.Shapes.Path{Data=icons[key],Width=size,Height=size,Stretch=Stretch.Uniform,
      StrokeThickness=1.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
      StrokeLineJoin=PenLineJoin.Round,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false,
      SnapsToDevicePixels=true};
    if(resource!=null)symbol.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,resource);
    return symbol;
  }
  void LabelButton(Button button,string label,string key){
    var icon=MakeIcon(key,16,null);
    ((System.Windows.Shapes.Path)icon).SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
      new System.Windows.Data.Binding("Foreground"){Source=button});
    icon.Margin=new Thickness(0,0,9,0);
    var words=new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center};
    button.Content=Row(icon,words);
    System.Windows.Automation.AutomationProperties.SetName(button,label);
  }
  FrameworkElement CardTitle(string text,string key){
    var emblem=new Border{Child=MakeIcon(key,16),Width=27,Height=27,CornerRadius=new CornerRadius(7),
      BorderThickness=new Thickness(1),Margin=new Thickness(0,0,12,0)};
    emblem.SetResourceReference(Border.BackgroundProperty,"LinkInputBg");
    emblem.SetResourceReference(Border.BorderBrushProperty,"LinkBorder");
    var label=Text(text,15,ink,true);label.Margin=new Thickness(0,8,0,3);
    emblem.HorizontalAlignment=HorizontalAlignment.Left;
    var column=new StackPanel();column.Children.Add(emblem);column.Children.Add(label);return column;
  }
  FrameworkElement LocalHint(){
    var symbol=MakeIcon("shield",15);symbol.Margin=new Thickness(0,1,7,0);symbol.VerticalAlignment=VerticalAlignment.Top;
    var description=Text(relayEndpoint==null?"Только локальная сеть или частный VPN. Сеанс начинается после подтверждения.":
      "Управление включается только после разрешения на принимающем ПК.",12,dim);
    description.Margin=new Thickness(0);
    var line=new DockPanel{Margin=new Thickness(0,0,0,2)};
    DockPanel.SetDock(symbol,Dock.Left);line.Children.Add(symbol);line.Children.Add(description);
    var pane=new Border{Child=line,Padding=new Thickness(10,7,10,7),CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1)};
    pane.SetResourceReference(Border.BackgroundProperty,"LinkInputBg");pane.SetResourceReference(Border.BorderBrushProperty,"LinkBorder");
    return pane;
  }
  Button Btn(string label,Action click,bool primary=false,bool end=false){
    var b=new Button{Content=label,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,6,8,4),MinHeight=35,
      FontWeight=FontWeights.SemiBold,HorizontalContentAlignment=HorizontalAlignment.Center};
    b.Style=(Style)FindResource(end?"LinkDanger":primary?"LinkPrimary":"LinkButton");
    b.Click+=(s,e)=>click();return b;
  }
  Border Card(StackPanel p){var b=new Border{Child=p,CornerRadius=new CornerRadius(10),Padding=new Thickness(13),Margin=new Thickness(0,5,0,7),BorderThickness=new Thickness(1)};b.SetResourceReference(Border.BackgroundProperty,"LinkCard");b.SetResourceReference(Border.BorderBrushProperty,"LinkBorder");return b;}
  StackPanel Row(params UIElement[] es){var p=new StackPanel{Orientation=Orientation.Horizontal};foreach(var e in es)p.Children.Add(e);return p;}
  WrapPanel Wrap(params UIElement[] es){var p=new WrapPanel();foreach(var e in es)p.Children.Add(e);return p;}
  void Collapse(UIElement v){v.Visibility=Visibility.Collapsed;}
  void Reveal(UIElement v){v.Visibility=Visibility.Visible;}
  TextBox Input(string name,bool readOnly=false){
    var t=new TextBox{IsReadOnly=readOnly,MaxLength=256,MinHeight=38,Margin=new Thickness(0,7,0,5),Padding=new Thickness(9,7,9,7),
      FontFamily=new FontFamily("Consolas")};
    t.Style=(Style)FindResource("LinkInput");
    System.Windows.Automation.AutomationProperties.SetName(t,name);return t;
  }
  ComboBox Selection(string name){
    var c=new ComboBox{Margin=new Thickness(0,4,0,5),MinHeight=38,HorizontalContentAlignment=HorizontalAlignment.Left};
    c.Style=(Style)FindResource("LinkSelect");System.Windows.Automation.AutomationProperties.SetName(c,name);return c;
  }
  static LinkRelayEndpoint ReadPilotEndpoint(){
    try{return LinkRelayEndpoint.TryLoad();}
    catch(IOException){return null;}
    catch(UnauthorizedAccessException){return null;}
  }
  public Dashboard():this(ReadPilotEndpoint(),defaultThemeFile){}
  internal Dashboard(string previewThemeFile):this(ReadPilotEndpoint(),previewThemeFile){}
  Dashboard(LinkRelayEndpoint endpoint,string appearanceFile){
    themeFile=appearanceFile;
    relayEndpoint=endpoint;
    Title="Link · Удалённая помощь";Width=648;Height=525;MinWidth=420;MinHeight=300;WindowStartupLocation=initialLocation;
    SetupAppearance();FontFamily=new FontFamily("Segoe UI");FontSize=13;UseLayoutRounding=true;
    Content=shell;
    basePage=new StackPanel{Margin=new Thickness(24,18,24,12)};
    homeScroll=new ScrollViewer{Content=basePage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    shell.Children.Add(homeFrame);
    var footer=new DockPanel{LastChildFill=true,MinHeight=58};
    footer.SetResourceReference(Panel.BackgroundProperty,"LinkCard");
    var footerBorder=new Border{Child=footer,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(23,0,23,0)};
    footerBorder.SetResourceReference(Border.BackgroundProperty,"LinkCard");
    footerBorder.SetResourceReference(Border.BorderBrushProperty,"LinkBorder");
    DockPanel.SetDock(footerBorder,Dock.Bottom);homeFrame.Children.Add(footerBorder);homeFrame.Children.Add(homeScroll);
    var how=Btn("Как подключиться",()=>MessageBox.Show(this,
      "На компьютере, которому нужна помощь, создай код. Передай его тому, кому доверяешь. На втором ПК введи код и дождись подтверждения. Без явного согласия экран не передаётся.",
      "Как подключиться · Link",MessageBoxButton.OK,MessageBoxImage.Information));
    LabelButton(how,"Как подключиться","chevron");
    how.VerticalAlignment=VerticalAlignment.Center;how.Margin=new Thickness(10,0,0,0);
    DockPanel.SetDock(how,Dock.Right);footer.Children.Add(how);
    status=Text("Активных сеансов нет",12,dim);status.VerticalAlignment=VerticalAlignment.Center;footer.Children.Add(status);
    var mast=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,14)};
    var settings=new StackPanel{Visibility=Visibility.Collapsed};
    shareSettings=Btn("",()=>SetShareOptions(settings.Visibility!=Visibility.Visible));
    shareSettings.Content=MakeIcon("gear",17,"LinkDim");shareSettings.Width=35;shareSettings.Padding=new Thickness(0);
    shareSettings.Margin=new Thickness(10,0,0,0);shareSettings.VerticalAlignment=VerticalAlignment.Top;
    shareSettings.ToolTip="Настройки Link";
    System.Windows.Automation.AutomationProperties.SetName(shareSettings,"Настройки Link");
    DockPanel.SetDock(shareSettings,Dock.Right);mast.Children.Add(shareSettings);
    var heading=new StackPanel();
    var title=Text("Удалённая помощь",30,ink,true);title.Margin=new Thickness(0);
    heading.Children.Add(title);
    heading.Children.Add(Text("Подключение по одноразовому коду.",13,dim));
    mast.Children.Add(heading);basePage.Children.Add(mast);
    shareOptions=settings;
    var settingsCard=Card(shareOptions);Collapse(settingsCard);basePage.Children.Add(settingsCard);
    appearance=Selection("Тема Link");appearance.Items.Add("Тёмная");appearance.Items.Add("Светлая");
    appearance.SelectedIndex=PreferredTheme();
    appearance.SelectionChanged+=(sender,eventArgs)=>{if(appearance.SelectedIndex>=0){Palette(appearance.SelectedIndex);ApplyCaption();StoreTheme(appearance.SelectedIndex);}};
    shareOptions.Children.Add(Text("Тема",12,dim,true));shareOptions.Children.Add(appearance);
    var routeLabel=Text("Подключение",12,ink,true);basePage.Children.Add(routeLabel);
    connectionMode=Selection("Тип подключения");
    connectionMode.Items.Add("Локальная сеть или частный VPN");
    if(relayEndpoint!=null)connectionMode.Items.Add("Через интернет");
    connectionMode.SelectedIndex=relayEndpoint==null?0:1;
    internetSegment=Btn("Через интернет",()=>connectionMode.SelectedIndex=1);
    LabelButton(internetSegment,"Через интернет","globe");
    if(relayEndpoint==null)Collapse(internetSegment);
    lanSegment=Btn("Локальная сеть",()=>connectionMode.SelectedIndex=0);
    foreach(var segment in new[]{internetSegment,lanSegment}){segment.Margin=new Thickness(0,0,3,0);segment.MinHeight=29;segment.BorderBrush=Brushes.Transparent;}
    var segmentRow=Row(internetSegment,lanSegment);
    var segmentShell=new Border{Child=segmentRow,Padding=new Thickness(3),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),HorizontalAlignment=HorizontalAlignment.Left};
    segmentShell.SetResourceReference(Border.BackgroundProperty,"LinkInputBg");
    segmentShell.SetResourceReference(Border.BorderBrushProperty,"LinkBorder");basePage.Children.Add(segmentShell);
    var home=new Grid{Margin=new Thickness(0,8,0,5)};
    home.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
    home.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});
    home.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
    var share=new StackPanel();
    share.Children.Add(CardTitle("Получить помощь","screen"));
    share.Children.Add(Text("Создай код и отправь его только тому, кому доверяешь.",13,dim));
    hostGo=Btn("Создать код",async()=>await StartHost(),true);
    LabelButton(hostGo,"Создать код","plus");hostGo.Margin=new Thickness(0,8,0,0);
    share.Children.Add(hostGo);
    pilotHint=Text("Используется интернет. Человек у принимающего компьютера всё равно подтверждает доступ.",12,dim);
    if(relayEndpoint!=null)shareOptions.Children.Add(pilotHint);
    localNetworkOptions=new StackPanel();
    shareOptions.Children.Add(localNetworkOptions);
    localNetworkOptions.Children.Add(Text("Частная сеть",12,dim));
    network=Selection("Сеть для входящего приглашения");localNetworkOptions.Children.Add(network);
    network.ToolTip="Выбери Wi-Fi или Ethernet для общей сети, либо адаптер своего VPN.";
    networkHint=Text("Выбери сеть, которая доступна обоим ПК.",12,dim);localNetworkOptions.Children.Add(networkHint);
    var refresh=Btn("Обновить список сетей",RefreshAddresses);refresh.Margin=new Thickness(0,6,0,0);
    localNetworkOptions.Children.Add(refresh);
    shareOptions.Children.Add(Text("Качество основного экрана",12,dim));
    quality=Selection("Качество экрана");
    foreach(var item in new[]{"Экономно · до 540p","Баланс · до 720p","Чётко · до 900p"})quality.Items.Add(item);
    if(relayEndpoint!=null)quality.Items.Add("Исходное разрешение · до 4K");
    quality.SelectedIndex=1;shareOptions.Children.Add(quality);
    adaptivePicture=new CheckBox{Content="Подстраивать картинку при нагрузке",IsChecked=true,Margin=new Thickness(0,7,0,3)};
    adaptivePicture.Style=(Style)FindResource("LinkToggle");
    adaptivePicture.ToolTip="При длительной нагрузке Link временно снижает качество, затем возвращается к выбранному. Для 4K выключено по умолчанию.";
    adaptivePicture.Checked+=(sender,eventArgs)=>SaveAdaptiveChoice();
    adaptivePicture.Unchecked+=(sender,eventArgs)=>SaveAdaptiveChoice();
    quality.SelectionChanged+=(sender,eventArgs)=>{
      settingAdaptive=true;
      adaptivePicture.IsChecked=quality.SelectedIndex==3?nativeAdaptive:normalAdaptive;
      settingAdaptive=false;
    };
    shareOptions.Children.Add(adaptivePicture);
    connectionMode.SelectionChanged+=(sender,eventArgs)=>UpdateConnectionMode();

    var connect=new StackPanel();
    connect.Children.Add(CardTitle("Помочь другому","chain"));
    connect.Children.Add(Text("Введи код, который прислал друг.",13,dim));
    code=Input("Вставить приглашение");code.Margin=new Thickness(0);
    code.MinHeight=35;
    var field=new Grid();
    field.Children.Add(code);
    var cue=Text("Код",14,dim,true);cue.IsHitTestVisible=false;cue.VerticalAlignment=VerticalAlignment.Center;
    cue.Margin=new Thickness(10,0,0,0);field.Children.Add(cue);
    code.TextChanged+=(s,e)=>cue.Visibility=code.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
    guestGo=Btn("",async()=>await StartGuest());guestGo.Content=MakeIcon("arrow",16,"LinkText");
    guestGo.ToolTip="Подключиться";System.Windows.Automation.AutomationProperties.SetName(guestGo,"Подключиться");
    guestGo.Margin=new Thickness(8,0,0,0);guestGo.Width=35;guestGo.Padding=new Thickness(0);
    var entry=new DockPanel{Margin=new Thickness(0,8,0,0)};
    DockPanel.SetDock(guestGo,Dock.Right);entry.Children.Add(guestGo);entry.Children.Add(field);connect.Children.Add(entry);
    code.KeyDown+=(s,e)=>{if(e.Key==Key.Enter&&guestGo.IsEnabled){e.Handled=true;guestGo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
    var shareCard=Card(share);var guestCard=Card(connect);
    Grid.SetColumn(shareCard,0);Grid.SetColumn(guestCard,2);
    home.Children.Add(shareCard);home.Children.Add(guestCard);basePage.Children.Add(home);
    home.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
    home.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
    home.SizeChanged+=(s,e)=>{
      bool narrow=e.NewSize.Width<465;
      Grid.SetRow(guestCard,narrow?1:0);Grid.SetColumn(guestCard,narrow?0:2);
      Grid.SetColumnSpan(shareCard,narrow?3:1);Grid.SetColumnSpan(guestCard,narrow?3:1);
    };
    basePage.Children.Add(LocalHint());

    hostPage=new StackPanel{Margin=new Thickness(24,12,24,10)};Collapse(hostPage);
    hostScroll=new ScrollViewer{Content=hostPage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Visibility=Visibility.Collapsed};
    shell.Children.Add(hostScroll);
    hostMode=Text("Показ экрана · Link",20,ink,true);hostPage.Children.Add(hostMode);
    hostWarning=Text("Никто не видит экран, пока ты не подтвердишь запрос.",13,dim);hostPage.Children.Add(hostWarning);
    hostClock=Text("",12,dim);hostPage.Children.Add(hostClock);
    inviteLabel=Text("Одноразовое приглашение",13,teal,true);hostPage.Children.Add(inviteLabel);
    invitation=Input("Одноразовый код Link",true);hostPage.Children.Add(invitation);
    shareCopy=Btn("Копировать код",CopyInvite,true);LabelButton(shareCopy,"Копировать код","copy");
    var hostStop=Btn("Отключить",()=>Reset("Сеанс завершён."),false,true);
    LabelButton(hostStop,"Отключить","stop");hostPage.Children.Add(Wrap(shareCopy,hostStop));
    approval=new StackPanel{Margin=new Thickness(0,8,0,0)};Collapse(approval);
    var options=new StackPanel();
    options.Children.Add(CardTitle("Что разрешить?","shield"));
    options.Children.Add(Text("Только просмотр показывает экран. Управление также даёт доступ к мыши и клавиатуре.",13,dim));
    viewApprove=Btn("Только просмотр",()=>Grant(1),true);LabelButton(viewApprove,"Только просмотр","eye");
    controlApprove=Btn("Разрешить управление",()=>Grant(2));LabelButton(controlApprove,"Разрешить управление","keys");
    dismiss=Btn("Отклонить",()=>Grant(0));LabelButton(dismiss,"Отклонить","deny");
    audioApprove=new CheckBox{Content="Передавать звук компьютера (не микрофон)",Margin=new Thickness(0,8,0,9),IsChecked=false};
    audioApprove.SetResourceReference(Control.ForegroundProperty,"LinkText");
    audioApprove.Visibility=Visibility.Collapsed;
    options.Children.Add(audioApprove);
    options.Children.Add(Wrap(viewApprove,controlApprove,dismiss));approval.Children.Add(Card(options));hostPage.Children.Add(approval);
    watchPage=new StackPanel{Margin=new Thickness(18,10,18,8)};Collapse(watchPage);shell.Children.Add(watchPage);
    viewerStatus=Text("Подключение",17,ink,true);
    viewerStatus.VerticalAlignment=VerticalAlignment.Center;
    var leave=Btn("Отключиться",()=>Reset("Сеанс завершён."),false,true);
    LabelButton(leave,"Отключиться","stop");leave.Margin=new Thickness(10,4,0,7);
    var viewerBar=new DockPanel{LastChildFill=true};
    DockPanel.SetDock(leave,Dock.Right);viewerBar.Children.Add(leave);viewerBar.Children.Add(viewerStatus);
    watchPage.Children.Add(viewerBar);
    viewerDiagnostics=Text("",12,dim);
    viewerDiagnostics.ToolTip="Оценка времени туда и обратно по TCP до указанного адресата, не задержка изображения. Счётчик учитывает кадры, заменённые новыми до показа на этом ПК, а не потери в сети.";
    viewerDiagnostics.Visibility=Visibility.Collapsed;
    watchPage.Children.Add(viewerDiagnostics);
    preview=new Image{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both,Focusable=true,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top,SnapsToDevicePixels=true};
    var backing=new Border{Child=preview,Background=Brushes.Black,CornerRadius=new CornerRadius(8),Padding=new Thickness(3)};
    watchPage.Children.Add(backing);
    SizeChanged+=(s,e)=>ResizePreview();
    viewerDiagnostics.IsVisibleChanged+=(s,e)=>ResizePreview();
    preview.MouseMove+=(s,e)=>PointEvent(1,e.GetPosition(preview));
    preview.MouseDown+=(s,e)=>{
      if(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Right)return;
      if(PointEvent(e.ChangedButton==MouseButton.Left?(byte)2:(byte)4,e.GetPosition(preview))){
        if(e.ChangedButton==MouseButton.Left)holdingLeft=true;else holdingRight=true;
        preview.Focus();preview.CaptureMouse();e.Handled=true;
      }
    };
    preview.MouseUp+=(s,e)=>{
      if(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Right)return;
      bool was=e.ChangedButton==MouseButton.Left?holdingLeft:holdingRight;
      if(!was)return;
      PointEvent(e.ChangedButton==MouseButton.Left?(byte)3:(byte)5,e.GetPosition(preview),true);e.Handled=true;
      if(e.ChangedButton==MouseButton.Left)holdingLeft=false;else holdingRight=false;
      if(!holdingLeft&&!holdingRight)preview.ReleaseMouseCapture();
    };
    preview.LostMouseCapture+=(s,e)=>{if(holdingLeft||holdingRight)ReleaseControls();};
    preview.MouseWheel+=(s,e)=>{if(allowedControl&&box!=null&&FocusManager.GetFocusedElement(this)==preview){box.Add(RemoteIo.Command(6,Math.Max(-480,Math.Min(480,e.Delta))));e.Handled=true;}};
    preview.PreviewKeyDown+=(s,e)=>KeyEvent(e,false);preview.PreviewKeyUp+=(s,e)=>KeyEvent(e,true);
    preview.LostKeyboardFocus+=(s,e)=>ReleaseControls();Deactivated+=(s,e)=>ReleaseControls();
    StateChanged+=(s,e)=>{if(host!=null&&WindowState==WindowState.Minimized)Dispatcher.BeginInvoke(new Action(()=>{if(host!=null)WindowState=WindowState.Normal;}));};
    SourceInitialized+=(s,e)=>{window=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(window).AddHook(WinProc);ApplyCaption();};
    SystemEvents.SessionSwitch+=OnSession;SystemEvents.DisplaySettingsChanged+=OnDisplays;
    AddUpdates();
    Closing+=(s,e)=>{closing=true;Reset("");SystemEvents.SessionSwitch-=OnSession;SystemEvents.DisplaySettingsChanged-=OnDisplays;};
    RefreshAddresses();
  }
  void SetShareOptions(bool open){
    shareOptions.Visibility=open?Visibility.Visible:Visibility.Collapsed;
    var container=shareOptions.Parent as Border;if(container!=null)container.Visibility=shareOptions.Visibility;
    shareSettings.ToolTip=open?"Скрыть настройки Link":"Настройки Link";
  }
  void UpdateConnectionMode(){
    var internet=InternetSelected;
    localNetworkOptions.Visibility=internet?Visibility.Collapsed:Visibility.Visible;
    pilotHint.Visibility=internet?Visibility.Visible:Visibility.Collapsed;
    LabelButton(hostGo,"Создать код","plus");
    lanSegment.SetResourceReference(Control.BackgroundProperty,internet?"LinkInputBg":"LinkSelected");
    internetSegment.SetResourceReference(Control.BackgroundProperty,internet?"LinkSelected":"LinkInputBg");
    hostGo.IsEnabled=life==null&&(internet||network.SelectedIndex>=0);
  }
  void ResizePreview(){
    preview.Height=Math.Max(65,ActualHeight-(viewerDiagnostics.Visibility==Visibility.Visible?141:112));
  }
  void SaveAdaptiveChoice(){
    if(settingAdaptive)return;
    if(quality.SelectedIndex==3)nativeAdaptive=adaptivePicture.IsChecked==true;
    else normalAdaptive=adaptivePicture.IsChecked==true;
  }
  void RefreshAddresses(){
    var before=network.SelectedItem as NetworkChoice;
    NetworkChoice[] choices;
    try{choices=NetworkChoice.Local();}
    catch(NetworkInformationException){choices=new NetworkChoice[0];}
    network.Items.Clear();
    foreach(var choice in choices)network.Items.Add(choice);
    network.SelectedIndex=NetworkChoice.Selection(choices,before==null?null:before.Address);
    network.IsEnabled=choices.Length>0;
    if(choices.Length==0)SetShareOptions(true);
    UpdateConnectionMode();
    networkHint.Text=choices.Length>0?"Выбери сеть, которая доступна обоим ПК.":
      "Подключись к Wi-Fi, Ethernet или частному VPN и обнови список.";
  }
  [StructLayout(LayoutKind.Sequential)] internal struct ResizeRect { public int Left,Top,Right,Bottom; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out ResizeRect rect);
  [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h,int msg,IntPtr wp,IntPtr lp);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out ResizeRect rect,int size);

  // Expand diagonal grips only; leave native buttons, the middle of every edge, and caption dragging intact.
  internal static int CornerHit(int native,int x,int y,ResizeRect outer,ResizeRect frame,int reach,bool enabled){
    if(!enabled||(native!=1&&native!=10&&native!=11&&native!=12&&native!=15))return 0;
    if(x<outer.Left||x>=outer.Right||y<outer.Top||y>=outer.Bottom)return 0;
    bool left=x<frame.Left+reach,right=x>=frame.Right-reach,top=y<frame.Top+reach,bottom=y>=frame.Bottom-reach;
    if(left&&top)return 13;
    if(right&&top)return 14;
    if(left&&bottom)return 16;
    if(right&&bottom)return 17;
    return 0;
  }
  IntPtr WinProc(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
    if(msg==0x0084&&WindowState==WindowState.Normal&&
       (ResizeMode==ResizeMode.CanResize||ResizeMode==ResizeMode.CanResizeWithGrip)&&watchPage.Visibility!=Visibility.Visible){
      ResizeRect outer,frame;
      if(GetWindowRect(h,out outer)){
        if(DwmGetWindowAttribute(h,9,out frame,Marshal.SizeOf(typeof(ResizeRect)))!=0||frame.Right<=frame.Left||frame.Bottom<=frame.Top)frame=outer;
        var source=HwndSource.FromHwnd(h);
        var transform=source!=null&&source.CompositionTarget!=null?source.CompositionTarget.TransformToDevice:Matrix.Identity;
        int reach=(int)Math.Ceiling(12*transform.M11);
        long packed=lp.ToInt64();
        int hit=CornerHit(DefWindowProc(h,msg,wp,lp).ToInt32(),(short)packed,(short)(packed>>16),outer,frame,reach,true);
        if(hit!=0){handled=true;return new IntPtr(hit);}
      }
    }

    if(msg==0x0312&&wp.ToInt32()==HotId){handled=true;Reset("Доступ остановлен локально.");}
    return IntPtr.Zero;
  }

  void OnSession(object s,SessionSwitchEventArgs e){
    if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.SessionLogoff||e.Reason==SessionSwitchReason.RemoteDisconnect||e.Reason==SessionSwitchReason.ConsoleDisconnect)
      Ui(()=>{if(host!=null||guest!=null)Reset("Сеанс остановлен: Windows заблокирована или отключена.");});
  }
  void OnDisplays(object s,EventArgs e){Ui(()=>{if(host!=null)Reset("Сеанс закрыт: конфигурация экранов изменилась.");});}
  void Ui(Action x){
    if(!closing&&!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{if(!closing)x();}));
  }
  void Show(UIElement page){
    Collapse(homeFrame);Collapse(basePage);Collapse(hostPage);Collapse(hostScroll);Collapse(watchPage);
    Reveal(page);if(page==hostPage)Reveal(hostScroll);if(page==basePage)Reveal(homeFrame);
  }
  void CopyInvite(){
    if(host==null||String.IsNullOrEmpty(invitation.Text))return;
    try{Clipboard.SetText(invitation.Text);copiedInvite=invitation.Text;clipboardOwned=true;LabelButton(shareCopy,"Скопировано","copy");}
    catch(ExternalException){LabelButton(shareCopy,"Выдели и скопируй код","copy");}
  }
  void ClearInvite(){
    invitation.Clear();Collapse(invitation);Collapse(inviteLabel);Collapse(shareCopy);
    if(clipboardOwned){
      try{if(Clipboard.ContainsText()&&Clipboard.GetText()==copiedInvite)Clipboard.Clear();}catch(ExternalException){}
      clipboardOwned=false;copiedInvite=null;
    }
  }
  async Task StartHost(){
    if(life!=null||host!=null||guest!=null)return;
    bool viaRelay=InternetSelected;
    var choice=network.SelectedItem as NetworkChoice;
    if(!viaRelay&&choice==null)return;
    var screen=System.Windows.Forms.Screen.PrimaryScreen;
    if(screen==null){status.Text="Не найден основной экран.";return;}
    var bounds=screen.Bounds;int preset=quality.SelectedIndex==3&&!viaRelay?2:quality.SelectedIndex;
    bool useAdaptive=adaptivePicture.IsChecked==true;
    status.Text="Создаю приглашение…";hostGo.IsEnabled=false;guestGo.IsEnabled=false;
    PauseUpdateCheck();var tokenSource=new CancellationTokenSource();life=tokenSource;int epoch=++round;
    try{
      const int inviteMinutes=5;
      var made=await Task.Run<ISessionHost>(()=>viaRelay
        ? (ISessionHost)new RelayHost(relayEndpoint,TimeSpan.FromMinutes(inviteMinutes),tokenSource.Token)
        : new Host(choice.Address,TimeSpan.FromMinutes(inviteMinutes)));
      if(closing||round!=epoch){made.Stop();await Task.Run(()=>made.Run(x=>0,(v,s,t)=>{}));return;}
      host=made;
      stopShortcut=window==IntPtr.Zero?null:ChooseStopShortcut(mods=>RegisterHotKey(window,HotId,mods,0x79));
      ownsHotkey=stopShortcut!=null;
      Topmost=true;Show(hostPage);
      hostMode.Text=viaRelay?"Жду подключение через интернет":"Жду подключение";
      hostWarning.Text="Основной экран будет виден только после твоего подтверждения.";
      inviteLabel.Text=viaRelay?"Одноразовый код для подключения":"Одноразовое приглашение";
      invitation.Text=made.Invite.Encode();
      LabelButton(shareCopy,"Копировать код","copy");Reveal(inviteLabel);Reveal(invitation);Reveal(shareCopy);Collapse(approval);
      expiry=DateTime.UtcNow.AddMinutes(5);
      hostClock.Text="Код действует 5 минут";
      invitationClock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
      invitationClock.Tick+=(sender,e)=>{
        var remain=expiry-DateTime.UtcNow;
        if(remain<=TimeSpan.Zero){Reset("Приглашение истекло.");return;}
        hostClock.Text="До истечения кода: "+remain.ToString(@"m\:ss");
      };
      invitationClock.Start();
      string summary="Сеанс завершён. Для нового подключения создай другой код.";
      await Task.Run(()=>made.Run(addr=>AskHost(epoch,addr,tokenSource.Token,viaRelay),(mode,s,t)=>{
        if(!closing)Dispatcher.Invoke(new Action(()=>{if(!closing&&round==epoch)SetActiveHost(mode);}));
        if(closing||round!=epoch||t.IsCancellationRequested)return;
        RemoteIo.Serve(s,bounds,mode,preset,t,made.Stop,useAdaptive);
      }));
      if(!closing&&round==epoch)Reset(summary);
    }catch(Exception e){
      if(!closing&&round==epoch)Reset(host!=null?"Сеанс завершён: соединение разорвано.":
        viaRelay?"Не удалось начать интернет-сеанс. Проверь интернет-соединение и повтори.":"Не удалось запустить Link: "+e.Message);
    }
  }
  int AskHost(int epoch,string address,CancellationToken cancel,bool viaRelay){
    var choice=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    Ui(()=>{
      if(round!=epoch||closing){choice.TrySetResult(0);return;}
      decision=choice;ClearInvite();Collapse(hostClock);
      if(invitationClock!=null)invitationClock.Stop();
      hostMode.Text="Запрос на подключение";
      hostWarning.Text=viaRelay?"Через интернет предъявили код. Подтверди только если ждёшь этого человека.":
        "Устройство "+address+" предъявило код. Подтверди только если ждёшь этого человека.";
      audioApprove.IsChecked=false;
      audioApprove.Visibility=viaRelay?Visibility.Visible:Visibility.Collapsed;
      controlApprove.IsEnabled=ownsHotkey;
      controlApprove.ToolTip=ownsHotkey?null:"Ctrl+F10 и Ctrl+Alt+F10 заняты. Для безопасности доступен только просмотр.";
      Reveal(approval);
    });
    try{if(choice.Task.Wait(42000,cancel))return choice.Task.Result;}catch(OperationCanceledException){}
    choice.TrySetResult(0);return 0;
  }
  void Grant(int mode){
    if(mode==2&&!ownsHotkey)return;
    var current=decision;
    int granted=mode!=0&&audioApprove.IsVisible&&audioApprove.IsChecked==true?mode|Wire.AudioGrant:mode;
    if(current!=null&&current.TrySetResult(granted)){
      decision=null;Collapse(approval);
      hostMode.Text=mode==0?"Запрос отклонён":"Устанавливаю соединение…";
    }
  }
  void SetActiveHost(int mode){
    ClearInvite();Collapse(approval);Reveal(hostClock);
    hostClock.Text=ownsHotkey?"Быстрое отключение: "+stopShortcut:"Доступ прекращается при закрытии окна.";
    hostMode.Text=Wire.ControlGrant(mode)==2?"Экран и управление передаются":"Экран виден · управление выключено";
    if((mode&Wire.AudioGrant)!=0)hostMode.Text+=" · звук разрешён";
    hostWarning.Text="Отключить можно в любой момент. Сеанс не дольше 1 часа.";
    prevWidth=Width;prevHeight=Height;hostLayout=true;
    WindowState=WindowState.Normal;Width=570;Height=226;Topmost=true;
  }
  async Task StartGuest(){
    if(life!=null||host!=null||guest!=null)return;
    Invitation invite;
    try{invite=Invitation.Parse(code.Text);}
    catch(FormatException e){status.Text=e.Message;return;}
    if(invite.RelayTicket!=null&&relayEndpoint==null){
      status.Text="Для этого кода нужна версия Link с интернет-режимом на обоих ПК.";
      return;
    }
    code.Clear();
    var local=new Guest();guest=local;
    PauseUpdateCheck();var tokenSource=new CancellationTokenSource();life=tokenSource;
    int epoch=++round;Show(watchPage);viewerStatus.Text="Жду подтверждения на другом ПК…";
    try{
      var verdict=await Task.Run(()=>local.Connect(invite,tokenSource.Token,invite.RelayTicket==null?null:relayEndpoint));
      if(closing||round!=epoch){local.Dispose();return;}
      if(verdict==0){Reset("На другом ПК отказали в доступе или код больше не действует.");return;}
      allowedControl=Wire.ControlGrant(verdict)==2;
      bool audioGranted=(verdict&Wire.AudioGrant)!=0;
      viewerStatus.Text=allowedControl?"Управление разрешено":"Только просмотр";
      var frames=new LatestPicture();
      StartViewerDiagnostics(local,invite.RelayTicket!=null,frames);
      var outbox=new Outbox();box=outbox;
      var send=Task.Run(()=>{try{outbox.WriteLoop(local.Stream,tokenSource.Token);}catch(IOException){local.Dispose();}catch(ObjectDisposedException){}catch(System.Net.Sockets.SocketException){local.Dispose();}});
      try{
        await Task.Run(()=>{
          using(var output=new LinkAudio.PlaybackOutput()){
          bool audio=audioGranted&&output.Start(true,()=>new LinkAudio.WasapiPlayback());
          var h=new byte[5];var data=new byte[Wire.MaxFrame];int n;
          while(!tokenSource.IsCancellationRequested){
            byte type=Wire.Read(local.Stream,h,data,(t,k)=>(t==Wire.Frame&&k>=11)||(t==Wire.Pulse&&k==0)||(audioGranted&&t==Wire.Audio&&k==LinkAudio.Blocks.Frame),out n);
            if(type==Wire.Frame)Present(epoch,frames,RemoteIo.Decode(data,n,invite.RelayTicket!=null));
            else if(type==Wire.Audio&&audio&&!tokenSource.IsCancellationRequested)output.Push(data,n);
          }
          }
        });
      }finally{local.Dispose();tokenSource.Cancel();}
      if(!closing&&round==epoch)Reset("Сеанс завершён.");
    }catch(System.Security.Authentication.AuthenticationException){
      if(!closing&&round==epoch)Reset("Не совпала подпись принимающего ПК. Запроси новое приглашение.");
    }catch(TimeoutException){
      if(!closing&&round==epoch)Reset("ПК не ответил. Проверь локальную сеть и свежесть приглашения.");
    }catch(Exception){
      if(!closing&&round==epoch)Reset("Соединение закрыто или недоступно. Проверь сеть и запроси новый код.");
    }
  }
  void StartViewerDiagnostics(Guest active,bool relay,LatestPicture frames){
    Action refresh=()=>{
      if(guest!=active)return;
      var current=preview.Source as BitmapSource;
      viewerDiagnostics.Text=LatestPicture.Summary(relay,active.TcpRttMilliseconds(),
        current==null?0:current.PixelWidth,current==null?0:current.PixelHeight,frames.Skipped);
    };
    refresh();
    Reveal(viewerDiagnostics);
    diagnosticsClock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    diagnosticsClock.Tick+=(sender,eventArgs)=>refresh();
    diagnosticsClock.Start();
  }
  void Present(int epoch,LatestPicture frames,BitmapSource result){
    if(Volatile.Read(ref round)!=epoch||!frames.Offer(result))return;
    Ui(()=>{
      var latest=frames.Take();
      if(round==epoch&&latest!=null)preview.Source=latest;
    });
  }
  bool PointEvent(byte cmd,Point pt,bool clamp=false){
    var src=preview.Source as BitmapSource;
    if(box==null||!allowedControl||src==null||preview.ActualWidth<=0||preview.ActualHeight<=0)return false;
    double factor=Math.Min(preview.ActualWidth/src.PixelWidth,preview.ActualHeight/src.PixelHeight);
    double sw=src.PixelWidth*factor,sh=src.PixelHeight*factor;
    double x=(pt.X-(preview.ActualWidth-sw)*0.5)/sw,y=(pt.Y-(preview.ActualHeight-sh)*0.5)/sh;
    if(!clamp&&(x<0||x>1||y<0||y>1))return false;
    int a=(int)(Math.Max(0,Math.Min(1,x))*65535),b=(int)(Math.Max(0,Math.Min(1,y))*65535);
    box.Add(RemoteIo.Command(cmd,a,b));return true;
  }
  void KeyEvent(KeyEventArgs e,bool up){
    if(!allowedControl||box==null)return;
    int key=KeyInterop.VirtualKeyFromKey(e.Key==Key.System?e.SystemKey:e.Key);
    if(!RemoteIo.KeyAllowed(key))return;
    box.Add(RemoteIo.Command(up?(byte)8:(byte)7,key));e.Handled=true;
  }
  void ReleaseControls(){
    holdingLeft=holdingRight=false;
    if(allowedControl&&box!=null)box.Add(RemoteIo.Command(9));
    if(preview.IsMouseCaptured)preview.ReleaseMouseCapture();
  }
  void Reset(string note){
    round++;
    if(invitationClock!=null){invitationClock.Stop();invitationClock=null;}
    if(decision!=null){decision.TrySetResult(0);decision=null;}
    ReleaseControls();
    if(life!=null){life.Cancel();life=null;}
    if(host!=null){host.Stop();host=null;}
    if(guest!=null){guest.Dispose();guest=null;}
    if(ownsHotkey){UnregisterHotKey(window,HotId);ownsHotkey=false;}stopShortcut=null;
    if(diagnosticsClock!=null){diagnosticsClock.Stop();diagnosticsClock=null;}
    Collapse(viewerDiagnostics);
    box=null;allowedControl=false;preview.Source=null;
    ClearInvite();Collapse(approval);Reveal(hostClock);Topmost=false;
    if(hostLayout){Width=prevWidth;Height=prevHeight;hostLayout=false;}
    Show(basePage);status.Text=note;UpdateConnectionMode();guestGo.IsEnabled=true;
  }
}
}
