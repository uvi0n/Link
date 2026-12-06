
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
[assembly: AssemblyVersion("0.1.6.0")]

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
    if(args.Length==2&&args[0]=="--ui-preview"){
      try{var item=new Dashboard();item.RenderPreviews(args[1]);item.Close();return 0;}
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
  readonly TextBlock status, inviteLabel, viewerStatus, hostMode, hostWarning, hostClock;
  readonly StackPanel basePage, hostPage, watchPage, approval;
  readonly TextBox code, invitation;
  readonly ComboBox network, quality;
  readonly TextBlock networkHint;
  readonly Button hostGo, guestGo, shareCopy, viewApprove, controlApprove, dismiss;
  readonly Image preview;
  Host host; Guest guest; CancellationTokenSource life;
  Outbox box; TaskCompletionSource<int> decision;
  BitmapSource lastFrame; int frameScheduled, round;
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
    new[]{"#0D111B","#161D2B","#0F1521","#232E42","#35415A","#EFF4FF","#A6B3CD","#A4DBFF","#112135","#FFB9C1","#344E6C","#28FFFFFF"},
    new[]{"#0B172C","#132742","#102039","#203D63","#36597F","#EEF6FF","#A5C0DE","#87DAFF","#11233B","#FFB9C1","#2C5276","#28FFFFFF"},
    new[]{"#111312","#1A2320","#111A17","#263831","#436052","#F0F6F2","#ACBEB5","#97E5CB","#122822","#FFB9C1","#345749","#26FFFFFF"}
  };
  static readonly string themeFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Linc","theme.txt");
  void Palette(int mode){
    for(int i=0;i<paletteKeys.Length;i++){
      Brush b=ColorAt(palettes[mode][i]);b.Freeze();Resources[paletteKeys[i]]=b;
    }
  }
  static uint ColorRef(Color c){return (uint)(c.R | c.G<<8 | c.B<<16);}
  uint CaptionBrush(string key){return ColorRef(((SolidColorBrush)Resources[key]).Color);}
  int ApplyCaption(){
    if(window==IntPtr.Zero)return -1;
    uint dark=SystemParameters.HighContrast?0u:1u;
    DwmSetWindowAttribute(window,UseImmersiveDark,ref dark,sizeof(uint));
    uint caption=SystemParameters.HighContrast?UInt32.MaxValue:CaptionBrush("LinkCard");
    uint text=SystemParameters.HighContrast?UInt32.MaxValue:CaptionBrush("LinkText");
    uint border=SystemParameters.HighContrast?UInt32.MaxValue:CaptionBrush("LinkBorder");
    int result=DwmSetWindowAttribute(window,CaptionColor,ref caption,sizeof(uint));
    DwmSetWindowAttribute(window,CaptionTextColor,ref text,sizeof(uint));
    DwmSetWindowAttribute(window,BorderColor,ref border,sizeof(uint));
    return result;
  }
  static int PreferredTheme(){
    try{
      var file=new FileInfo(themeFile);
      if(file.Exists&&file.Length<8){int mode;if(Int32.TryParse(File.ReadAllText(themeFile),out mode)&&mode>=0&&mode<3)return mode;}
    }catch(IOException){}catch(UnauthorizedAccessException){}
    return 0;
  }
  static void StoreTheme(int mode){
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
    network.Items.Clear();
    network.Items.Add(new NetworkChoice(IPAddress.Parse("192.168.10.24"),"Wi-Fi","",NetworkInterfaceType.Wireless80211,true));network.SelectedIndex=0;
    hostGo.IsEnabled=true;
    for(int j=0;j<3;j++){
      Palette(j);
      shell.Measure(new Size(920,640));
      shell.Arrange(new Rect(0,0,920,640));shell.UpdateLayout();
      network.ApplyTemplate();quality.ApplyTemplate();hostGo.ApplyTemplate();guestGo.ApplyTemplate();
      if(network.Template.FindName("Field",network)==null||quality.Template.FindName("PART_Popup",quality)==null||
         hostGo.Template.FindName("Surface",hostGo)==null||guestGo.Template.FindName("Outline",guestGo)==null)
        throw new IOException("Styled WPF template missing.");
      var canvas=new RenderTargetBitmap(920,640,96,96,PixelFormats.Pbgra32);
      canvas.Render(shell);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(canvas));
      using(var stream=File.Create(Path.Combine(dir,"theme-"+j+".png")))encoder.Save(stream);
    }
    Palette(0);
    shell.Measure(new Size(580,375));shell.Arrange(new Rect(0,0,580,375));shell.UpdateLayout();
    var bar=VisualChild<System.Windows.Controls.Primitives.ScrollBar>(homeScroll);
    if(bar==null)throw new IOException("Missing scroll bar.");
    bar.ApplyTemplate();
    if(bar.Template.FindName("PART_Track",bar)==null||Math.Abs(bar.Width-12)>.01||
       homeScroll.ScrollableHeight<=0||homeScroll.ScrollableWidth>0)
      throw new IOException("Themed scrolling or narrow layout failed.");
    updateOpen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    shell.Measure(new Size(580,375));shell.Arrange(new Rect(0,0,580,375));shell.UpdateLayout();
    var toggle=VisualChild<CheckBox>(basePage);
    if(toggle==null)throw new IOException("Missing update switch.");
    toggle.ApplyTemplate();
    if(toggle.Template.FindName("ToggleTrack",toggle)==null)
      throw new IOException("Update switch style missing.");
    new WindowInteropHelper(this).EnsureHandle();
    var captionChecks=new List<string>();
    for(int j=0;j<3;j++){
      Palette(j);
      int result=ApplyCaption();
      if(Environment.OSVersion.Version.Build>=22000&&result!=0)
        throw new IOException("Window caption rejected by DWM: 0x"+result.ToString("X8"));
      captionChecks.Add("Palette "+j+": DWM status 0x"+result.ToString("X8")+", requested COLORREF 0x"+CaptionBrush("LinkCard").ToString("X6"));
    }
    File.WriteAllLines(Path.Combine(dir,"caption.txt"),captionChecks);
    Palette(0);ApplyCaption();
    Show(hostPage);hostMode.Text="Запрос на подключение"; hostWarning.Text="Проверь, что это тот человек, которого ты ждёшь.";Reveal(approval);
    shell.Measure(new Size(920,640));shell.Arrange(new Rect(0,0,920,640));shell.UpdateLayout();
    controlApprove.ApplyTemplate();dismiss.ApplyTemplate();
    if(controlApprove.Template.FindName("Surface",controlApprove)==null||dismiss.Template.FindName("Outline",dismiss)==null)
      throw new IOException("Approval buttons not styled.");
    var confirm=new RenderTargetBitmap(920,640,96,96,PixelFormats.Pbgra32);confirm.Render(shell);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(confirm));
    using(var stream=File.Create(Path.Combine(dir,"approval.png")))png.Save(stream);
  }
  TextBlock Text(string text,double em,Brush brush,bool bold=false){
    var t=new TextBlock{Text=text,FontSize=em,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
      TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,5)};
    t.SetResourceReference(TextBlock.ForegroundProperty,brush==dim?"LinkDim":brush==teal?"LinkAccent":"LinkText");
    return t;
  }
  Button Btn(string label,Action click,bool primary=false,bool end=false){
    var b=new Button{Content=label,Padding=new Thickness(15,9,15,9),Margin=new Thickness(0,6,8,4),MinHeight=38,
      FontWeight=FontWeights.SemiBold,HorizontalContentAlignment=HorizontalAlignment.Center};
    b.Style=(Style)FindResource(end?"LinkDanger":primary?"LinkPrimary":"LinkButton");
    b.Click+=(s,e)=>click();return b;
  }
  Border Card(StackPanel p){var b=new Border{Child=p,CornerRadius=new CornerRadius(15),Padding=new Thickness(19),Margin=new Thickness(0,5,0,7),BorderThickness=new Thickness(1)};b.SetResourceReference(Border.BackgroundProperty,"LinkCard");b.SetResourceReference(Border.BorderBrushProperty,"LinkBorder");return b;}
  StackPanel Row(params UIElement[] es){var p=new StackPanel{Orientation=Orientation.Horizontal};foreach(var e in es)p.Children.Add(e);return p;}
  WrapPanel Wrap(params UIElement[] es){var p=new WrapPanel();foreach(var e in es)p.Children.Add(e);return p;}
  void Collapse(UIElement v){v.Visibility=Visibility.Collapsed;}
  void Reveal(UIElement v){v.Visibility=Visibility.Visible;}
  TextBox Input(string name,bool readOnly=false){
    var t=new TextBox{IsReadOnly=readOnly,MaxLength=100,MinHeight=38,Margin=new Thickness(0,7,0,5),Padding=new Thickness(9,7,9,7),
      FontFamily=new FontFamily("Consolas")};
    t.Style=(Style)FindResource("LinkInput");
    System.Windows.Automation.AutomationProperties.SetName(t,name);return t;
  }
  ComboBox Selection(string name){
    var c=new ComboBox{Margin=new Thickness(0,4,0,5),MinHeight=38,HorizontalContentAlignment=HorizontalAlignment.Left};
    c.Style=(Style)FindResource("LinkSelect");System.Windows.Automation.AutomationProperties.SetName(c,name);return c;
  }
  public Dashboard(){
    Title="Link · Удалённая помощь";Width=920;Height=640;MinWidth=570;MinHeight=185;WindowStartupLocation=initialLocation;
    SetupAppearance();FontFamily=new FontFamily("Segoe UI");FontSize=14;UseLayoutRounding=true;
    Content=shell;
    basePage=new StackPanel{Margin=new Thickness(28,16,28,18)};
    homeScroll=new ScrollViewer{Content=basePage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    shell.Children.Add(homeScroll);
    var mast=new DockPanel{LastChildFill=true};
    var appearance=Selection("Оформление");appearance.MinWidth=148;appearance.Margin=new Thickness(6,0,0,4);
    appearance.Items.Add("Графит");appearance.Items.Add("Синий");appearance.Items.Add("Мята");
    appearance.SelectedIndex=PreferredTheme();
    appearance.SelectionChanged+=(sender,eventArgs)=>{if(appearance.SelectedIndex>=0){Palette(appearance.SelectedIndex);ApplyCaption();StoreTheme(appearance.SelectedIndex);}};
    var choice=Row(Text("Тема",12,dim),appearance);choice.VerticalAlignment=VerticalAlignment.Center;
    DockPanel.SetDock(choice,Dock.Right);mast.Children.Add(choice);mast.Children.Add(Text("LINK   /   "+LinkUpdate.Current.ToString(3)+"  ·  WINDOWS",12,teal,true));
    basePage.Children.Add(mast);
    basePage.Children.Add(Text("Помощь на расстоянии",34,ink,true));
    basePage.Children.Add(Text("Покажи свой экран или подключись к человеку, который прислал приглашение.",15,dim));
    var home=new Grid{Margin=new Thickness(0,10,0,7)};
    home.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
    home.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});
    home.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
    var share=new StackPanel();
    share.Children.Add(Text("Получить помощь",21,ink,true));
    share.Children.Add(Text("Создай одноразовый код и отправь его только тому, кому доверяешь.",14,dim));
    share.Children.Add(Text("Частная сеть",12,dim));
    network=Selection("Сеть для входящего приглашения");share.Children.Add(network);
    network.ToolTip="Выбери Wi-Fi или Ethernet для общей сети, либо адаптер своего VPN.";
    networkHint=Text("Выбери сеть, которая доступна обоим ПК.",12,dim);share.Children.Add(networkHint);
    share.Children.Add(Text("Качество основного экрана",12,dim));
    quality=Selection("Качество экрана");
    foreach(var item in new[]{"Экономно · до 540p","Баланс · до 720p","Чётко · до 900p"})quality.Items.Add(item);
    quality.SelectedIndex=1;share.Children.Add(quality);
    hostGo=Btn("Создать приглашение",async()=>await StartHost(),true);
    share.Children.Add(hostGo);
    var connect=new StackPanel();
    connect.Children.Add(Text("Помочь другому",21,ink,true));
    connect.Children.Add(Text("Вставь код, который показывает Link на другом ПК. Дождись подтверждения.",14,dim));
    connect.Children.Add(Text("Приглашение",12,dim));
    code=Input("Вставить приглашение");connect.Children.Add(code);
    guestGo=Btn("Подключиться",async()=>await StartGuest(),true);connect.Children.Add(guestGo);
    code.KeyDown+=(s,e)=>{if(e.Key==Key.Enter&&guestGo.IsEnabled){e.Handled=true;guestGo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
    var shareCard=Card(share);var guestCard=Card(connect);
    Grid.SetColumn(shareCard,0);Grid.SetColumn(guestCard,2);
    home.Children.Add(shareCard);home.Children.Add(guestCard);basePage.Children.Add(home);
    home.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
    home.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
    home.SizeChanged+=(s,e)=>{
      bool narrow=e.NewSize.Width<610;
      Grid.SetRow(guestCard,narrow?1:0);Grid.SetColumn(guestCard,narrow?0:2);
      Grid.SetColumnSpan(shareCard,narrow?3:1);Grid.SetColumnSpan(guestCard,narrow?3:1);
    };
    status=Text("Входящие подключения выключены",14,teal,true);basePage.Children.Add(status);
    basePage.Children.Add(Text("Одна локальная сеть или уже настроенная частная VPN. Нет облачного ретранслятора, фонового доступа, передачи файлов или буфера обмена.",13,dim));
    basePage.Children.Add(Btn("Обновить список сетей",RefreshAddresses));
    hostPage=new StackPanel{Margin=new Thickness(24,12,24,10)};Collapse(hostPage);
    hostScroll=new ScrollViewer{Content=hostPage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Visibility=Visibility.Collapsed};
    shell.Children.Add(hostScroll);
    hostMode=Text("Показ экрана · Link",20,ink,true);hostPage.Children.Add(hostMode);
    hostWarning=Text("Никто не видит экран, пока ты не подтвердишь запрос.",13,dim);hostPage.Children.Add(hostWarning);
    hostClock=Text("",12,dim);hostPage.Children.Add(hostClock);
    inviteLabel=Text("Одноразовое приглашение",13,teal,true);hostPage.Children.Add(inviteLabel);
    invitation=Input("Одноразовый код Link",true);hostPage.Children.Add(invitation);
    shareCopy=Btn("Копировать код",CopyInvite,true);
    hostPage.Children.Add(Wrap(shareCopy,Btn("Отключить",()=>Reset("Сеанс завершён."),false,true)));
    approval=new StackPanel{Margin=new Thickness(0,8,0,0)};Collapse(approval);
    approval.Children.Add(Text("Что разрешить этому человеку?",17,ink,true));
    viewApprove=Btn("Только просмотр",()=>Grant(1),true);
    controlApprove=Btn("Мышь и клавиатура",()=>Grant(2));
    dismiss=Btn("Отклонить",()=>Grant(0));
    approval.Children.Add(Wrap(viewApprove,controlApprove,dismiss));hostPage.Children.Add(approval);
    watchPage=new StackPanel{Margin=new Thickness(18,10,18,8)};Collapse(watchPage);shell.Children.Add(watchPage);
    viewerStatus=Text("Подключение",17,ink,true);
    watchPage.Children.Add(Row(viewerStatus,Btn("Отключиться",()=>Reset("Сеанс завершён."),false,true)));
    preview=new Image{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.Both,Focusable=true,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top,SnapsToDevicePixels=true};
    var backing=new Border{Child=preview,Background=Brushes.Black,CornerRadius=new CornerRadius(8),Padding=new Thickness(3)};
    watchPage.Children.Add(backing);
    SizeChanged+=(s,e)=>preview.Height=Math.Max(65,ActualHeight-112);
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
  void RefreshAddresses(){
    var before=network.SelectedItem as NetworkChoice;
    NetworkChoice[] choices;
    try{choices=NetworkChoice.Local();}
    catch(NetworkInformationException){choices=new NetworkChoice[0];}
    network.Items.Clear();
    foreach(var choice in choices)network.Items.Add(choice);
    network.SelectedIndex=NetworkChoice.Selection(choices,before==null?null:before.Address);
    network.IsEnabled=choices.Length>0;
    hostGo.IsEnabled=network.SelectedIndex>=0;
    networkHint.Text=choices.Length>0?"Выбери сеть, которая доступна обоим ПК.":
      "Подключись к Wi-Fi, Ethernet или частному VPN и обнови список.";
  }
  IntPtr WinProc(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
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
    Collapse(basePage);Collapse(hostPage);Collapse(hostScroll);Collapse(watchPage);Reveal(page);if(page==hostPage)Reveal(hostScroll);
  }
  void CopyInvite(){
    if(host==null||String.IsNullOrEmpty(invitation.Text))return;
    try{Clipboard.SetText(invitation.Text);copiedInvite=invitation.Text;clipboardOwned=true;shareCopy.Content="Скопировано";}
    catch(ExternalException){shareCopy.Content="Выдели и скопируй код";}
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
    var choice=network.SelectedItem as NetworkChoice;if(choice==null)return;var ip=choice.Address;
    var screen=System.Windows.Forms.Screen.PrimaryScreen;
    if(screen==null){status.Text="Не найден основной экран.";return;}
    var bounds=screen.Bounds;int preset=quality.SelectedIndex;
    status.Text="Создаю приглашение…";hostGo.IsEnabled=false;guestGo.IsEnabled=false;
    PauseUpdateCheck();var tokenSource=new CancellationTokenSource();life=tokenSource;int epoch=++round;
    try{
      var made=await Task.Run(()=>new Host(ip,TimeSpan.FromMinutes(5)));
      if(closing||round!=epoch){made.Stop();await Task.Run(()=>made.Run(x=>0,(v,s,t)=>{}));return;}
      host=made;
      stopShortcut=window==IntPtr.Zero?null:ChooseStopShortcut(mods=>RegisterHotKey(window,HotId,mods,0x79));
      ownsHotkey=stopShortcut!=null;
      Topmost=true;Show(hostPage);
      hostMode.Text="Жду подключение";
      hostWarning.Text="Основной экран будет виден только после твоего подтверждения.";
      invitation.Text=made.Invite.Encode();
      shareCopy.Content="Копировать код";Reveal(inviteLabel);Reveal(invitation);Reveal(shareCopy);Collapse(approval);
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
      await Task.Run(()=>made.Run(addr=>AskHost(epoch,addr,tokenSource.Token),(mode,s,t)=>{
        if(!closing)Dispatcher.Invoke(new Action(()=>{if(!closing&&round==epoch)SetActiveHost(mode);}));
        if(closing||round!=epoch||t.IsCancellationRequested)return;
        RemoteIo.Serve(s,bounds,mode,preset,t,made.Stop);
      }));
      if(!closing&&round==epoch)Reset(summary);
    }catch(Exception e){
      if(!closing&&round==epoch)Reset(host==null?"Не удалось запустить Link: "+e.Message:"Сеанс завершён: соединение разорвано.");
    }
  }
  int AskHost(int epoch,string address,CancellationToken cancel){
    var choice=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    Ui(()=>{
      if(round!=epoch||closing){choice.TrySetResult(0);return;}
      decision=choice;ClearInvite();Collapse(hostClock);
      if(invitationClock!=null)invitationClock.Stop();
      hostMode.Text="Запрос на подключение";
      hostWarning.Text="Устройство "+address+" предъявило код. Подтверди только если ждёшь этого человека.";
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
    if(current!=null&&current.TrySetResult(mode)){
      decision=null;Collapse(approval);
      hostMode.Text=mode==0?"Запрос отклонён":"Устанавливаю соединение…";
    }
  }
  void SetActiveHost(int mode){
    ClearInvite();Collapse(approval);Reveal(hostClock);
    hostClock.Text=ownsHotkey?"Быстрое отключение: "+stopShortcut:"Доступ прекращается при закрытии окна.";
    hostMode.Text=mode==2?"Экран и управление передаются":"Экран виден · управление выключено";
    hostWarning.Text="Отключить можно в любой момент. Сеанс не дольше 1 часа.";
    prevWidth=Width;prevHeight=Height;hostLayout=true;
    WindowState=WindowState.Normal;Width=570;Height=226;Topmost=true;
  }
  async Task StartGuest(){
    if(life!=null||host!=null||guest!=null)return;
    Invitation invite;
    try{invite=Invitation.Parse(code.Text);}
    catch(FormatException e){status.Text=e.Message;return;}
    code.Clear();
    var local=new Guest();guest=local;
    PauseUpdateCheck();var tokenSource=new CancellationTokenSource();life=tokenSource;
    int epoch=++round;Show(watchPage);viewerStatus.Text="Жду подтверждения на другом ПК…";
    try{
      var verdict=await Task.Run(()=>local.Connect(invite,tokenSource.Token));
      if(closing||round!=epoch){local.Dispose();return;}
      if(verdict==0){Reset("На другом ПК отказали в доступе или код больше не действует.");return;}
      allowedControl=verdict==2;
      viewerStatus.Text=allowedControl?"Управление разрешено":"Только просмотр";
      var outbox=new Outbox();box=outbox;
      var send=Task.Run(()=>{try{outbox.WriteLoop(local.Stream,tokenSource.Token);}catch(IOException){local.Dispose();}catch(ObjectDisposedException){}catch(System.Net.Sockets.SocketException){local.Dispose();}});
      try{
        await Task.Run(()=>{
          var h=new byte[5];var data=new byte[Wire.MaxFrame];int n;
          while(!tokenSource.IsCancellationRequested){
            byte type=Wire.Read(local.Stream,h,data,(t,k)=>(t==Wire.Frame&&k>=11)||(t==Wire.Pulse&&k==0),out n);
            if(type==Wire.Frame)Present(epoch,RemoteIo.Decode(data,n));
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
  void Present(int epoch,BitmapSource result){
    if(Volatile.Read(ref round)!=epoch)return;
    Interlocked.Exchange(ref lastFrame,result);
    if(Interlocked.Exchange(ref frameScheduled,1)==0){
      Ui(()=>{
        Interlocked.Exchange(ref frameScheduled,0);
        if(round==epoch){var latest=Interlocked.Exchange(ref lastFrame,null);if(latest!=null)preview.Source=latest;}
      });
    }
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
    box=null;allowedControl=false;Interlocked.Exchange(ref lastFrame,null);preview.Source=null;
    ClearInvite();Collapse(approval);Reveal(hostClock);Topmost=false;
    if(hostLayout){Width=prevWidth;Height=prevHeight;hostLayout=false;}
    Show(basePage);status.Text=note;hostGo.IsEnabled=network.SelectedIndex>=0;guestGo.IsEnabled=true;
  }
}
}
