using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LinkApp {
sealed partial class Dashboard {
  readonly string updateRoot=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
  DispatcherTimer updateTimer;
  CancellationTokenSource updateCheck;
  TextBlock updateResult;
  Button updateOpen, updateRun;
  bool updateEnabled;

  void AddUpdates() {
    updateEnabled=LinkUpdate.Enabled(updateRoot);
    var content=new StackPanel();
    var card=Card(content);Collapse(card);
    updateResult=Text(updateEnabled?"Проверяет в фоне. Новая версия установится при следующем запуске.":"Автообновление выключено.",13,dim);
    content.Children.Add(updateResult);
    var box=new CheckBox{Content="Проверять обновления автоматически",IsChecked=updateEnabled,Margin=new Thickness(0,6,0,6)};
    box.SetResourceReference(Control.ForegroundProperty,"LinkText");
    content.Children.Add(box);
    updateRun=Btn("Проверить сейчас",async()=>await CheckUpdates(true));
    var releases=Btn("Скачать с GitHub",()=>{
      try{Process.Start(new ProcessStartInfo(LinkUpdate.Releases+"/latest/download/Link-Windows-x64.zip"){UseShellExecute=true});}
      catch{updateResult.Text="Не удалось открыть браузер.";}
    });
    var commands=new WrapPanel();commands.Children.Add(updateRun);commands.Children.Add(releases);content.Children.Add(commands);
    updateOpen=Btn("Обновления · "+LinkUpdate.Current.ToString(3),()=>{if(card.Visibility==Visibility.Visible)Collapse(card);else Reveal(card);});
    updateOpen.HorizontalAlignment=HorizontalAlignment.Left;
    basePage.Children.Add(updateOpen);basePage.Children.Add(card);
    bool writing=false;
    box.Click+=(s,e)=>{
      if(writing)return;
      try{
        LinkUpdate.SetEnabled(updateRoot,box.IsChecked==true);
        updateEnabled=box.IsChecked==true;
        if(!updateEnabled&&updateCheck!=null)updateCheck.Cancel();
        updateOpen.Content="Обновления · "+LinkUpdate.Current.ToString(3);
        updateOpen.ClearValue(Control.FontWeightProperty);
        updateResult.Text=updateEnabled?"Автопроверка включена.":"Автообновление выключено.";
        if(updateEnabled&&updateTimer!=null)ScheduleUpdate(TimeSpan.FromSeconds(15));
      }catch(IOException){writing=true;box.IsChecked=updateEnabled;writing=false;updateResult.Text="Не удалось сохранить настройку в папке Link.";}
      catch(UnauthorizedAccessException){writing=true;box.IsChecked=updateEnabled;writing=false;updateResult.Text="У Link нет доступа на запись в эту папку.";}
    };
    Loaded+=(s,e)=>{
      if(updateTimer!=null)return;
      updateTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher);
      updateTimer.Tick+=async(a,b)=>{
        updateTimer.Stop();
        if(life!=null){ScheduleUpdate(TimeSpan.FromMinutes(2));return;}
        if(updateEnabled)await CheckUpdates(false);
        if(!closing)ScheduleUpdate(TimeSpan.FromHours(4));
      };
      ScheduleUpdate(TimeSpan.FromSeconds(20));
    };
    Closed+=(s,e)=>{
      if(updateTimer!=null)updateTimer.Stop();
      if(updateCheck!=null)updateCheck.Cancel();
    };
  }
  void ScheduleUpdate(TimeSpan interval){
    updateTimer.Stop();updateTimer.Interval=interval;updateTimer.Start();
  }
  void PauseUpdateCheck(){
    if(updateCheck!=null)updateCheck.Cancel();
    if(updateTimer!=null&&updateEnabled)ScheduleUpdate(TimeSpan.FromMinutes(2));
  }
  async Task CheckUpdates(bool manual){
    if(closing||updateCheck!=null||(!manual&&!updateEnabled))return;
    if(life!=null){if(manual)updateResult.Text="Проверка доступна после сеанса.";return;}
    var cancel=new CancellationTokenSource();
    updateCheck=cancel;updateRun.IsEnabled=false;
    if(manual)updateResult.Text="Проверяю обновления…";
    try{
      var result=await Task.Run(()=>LinkUpdate.Check(updateRoot,cancel.Token,manual),cancel.Token);
      if(closing||cancel.IsCancellationRequested)return;
      updateResult.Text=result;
      if(result.EndsWith("Установится при следующем запуске.",StringComparison.Ordinal)){
        updateOpen.Content=result.Substring(0,result.IndexOf(" загружен",StringComparison.Ordinal))+" готов к запуску";
        updateOpen.FontWeight=FontWeights.Bold;
      }
    }catch(Exception){
      if(manual&&!closing&&!cancel.IsCancellationRequested)updateResult.Text="Не удалось проверить обновление. Попробуй позже или скачай ZIP с GitHub.";
    }finally{
      updateCheck=null;cancel.Dispose();
      if(!closing)updateRun.IsEnabled=true;
    }
  }
}
}
