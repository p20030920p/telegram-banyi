using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Path=System.IO.Path;

namespace Banyi;

public partial class MainWindow : Window
{
    private readonly LocalTranslator translator=new();
    private readonly DeepSeekService cloud;
    private readonly System.Windows.Threading.DispatcherTimer billingTimer=new(){Interval=TimeSpan.FromSeconds(20)};
    private EngineWindow? openSettings;
    private readonly bool test;
    private readonly string userDir;
    private ReaderTab? main, demo, current;
    private Task<CoreWebView2Environment>? environment;
    private bool sampleMode, closed;
    private string version="k";
    private bool EnabledNow => OnSwitch.IsChecked==true;
    private bool Big => Large.IsChecked==true;
    private string PreferencesPath => Path.Combine(userDir,"preferences.json");
    private record Preferences(bool Enabled=true,bool Large=false,string Version="k");

    public MainWindow(bool sample,bool selfTest)
    {
        test=selfTest; sampleMode=sample;
        userDir=test?Path.Combine(LocalTranslator.Root,".build","verifyProfile"):
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Banyi");
        cloud=test ? new DeepSeekService(Path.Combine(userDir,"check-"+Guid.NewGuid().ToString("N")),new VerificationTransport()) :
            new DeepSeekService(userDir);
        translator.Select(LocalWeights.Resolve(cloud.Offline));
        InitializeComponent();
        var screen=SystemParameters.WorkArea;
        Width=Math.Min(Width,screen.Width-38); Height=Math.Min(Height,screen.Height-38);
        if (test) { ShowInTaskbar=false; ShowActivated=false; Left=-16000; Top=-16000; WindowStartupLocation=WindowStartupLocation.Manual; }
        try
        {
            if (!test && File.Exists(PreferencesPath))
            {
                var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PreferencesPath)) ?? new Preferences();
                OnSwitch.IsChecked=p.Enabled; Large.IsChecked=p.Large; version=p.Version=="a"?"a":"k";
            }
        }
        catch { /* Keep defaults if an old preferences file is unusable. */ }
        Theme();
        StateBox.MouseLeftButtonUp+=(_,ev)=>{
            if (current?.CloudMode==true && (cloud.Issue.Length>0 || cloud.Book.Unavailable)) OpenEngine(StateBox,ev);
            else if (current?.CloudMode!=true && (translator.Model.Kind!=cloud.Offline || !translator.Model.Installed)) OpenEngine(StateBox,ev);
            else if (translator.Device=="error" || current?.Failed>0) RetryAll(StateBox,ev);
        };
        translator.Changed+=Update;
        cloud.Changed+=Update;
        billingTimer.Tick+=(_,_)=>{Update(); openSettings?.RefreshBill();};
        billingTimer.Start();
        StateChanged+=(_,_)=>{
            bool minimized=WindowState==WindowState.Minimized;
            main?.SetMinimized(minimized);
            demo?.SetMinimized(minimized);
        };
        SystemEvents.UserPreferenceChanged+=ThemeChanged;
    }
    private void Save()
    {
        if (test) return;
        try
        {
            Directory.CreateDirectory(userDir);
            File.WriteAllText(PreferencesPath,JsonSerializer.Serialize(new Preferences(EnabledNow,Big,version)));
        }
        catch { /* Reading and translation do not require saving preferences. */ }
    }

    private void ThemeChanged(object sender,UserPreferenceChangedEventArgs e)
    {
        if (!closed) Dispatcher.InvokeAsync(Theme);
    }
    private void Theme()
    {
        bool dark=false;
        try { dark=(int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0; }
        catch {}
        string[] names=["Pane","Ink","Soft","Edge","Hover","Active","Pale","Positive","Warning"];
        string[] colors=dark ? ["#1C2937","#EDF4FB","#A8BBCC","#334557","#2B3D50","#59AFEC","#233F54","#49C7A6","#FFB165"]:
          ["#FFFFFF","#1C2C42","#65758A","#DFE6ED","#F0F5FA","#147CCC","#E9F5FF","#129878","#D27621"];
        for (int i=0;i<colors.Length;++i)
            Resources[names[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
        Update();
    }
    private async void LoadedWindow(object sender,RoutedEventArgs e)
    {
        if (test) { await VerifyAsync(); return; }
        await ShowTabAsync(sampleMode);
    }
    private Task<CoreWebView2Environment> EnvironmentAsync()
    {
        if (environment?.IsFaulted==true) environment=null;
        Directory.CreateDirectory(userDir);
        var options=new CoreWebView2EnvironmentOptions { Language="zh-CN" };
        return environment??=CoreWebView2Environment.CreateAsync(null,Path.Combine(userDir,"WebView"),options);
    }
    private void RemoveTab(ReaderTab tab)
    {
        if (tab==current) current=null;
        if (tab==main) main=null;
        if (tab==demo) demo=null;
        BrowserHost.Children.Remove(tab.View);
        tab.Dispose();
    }
    private async Task ShowTabAsync(bool demoMode,bool replace=false)
    {
        if (closed) return;
        SettingsPopup.IsOpen=false;
        sampleMode=demoMode;
        var tab=demoMode?demo:main;
        if (replace && tab!=null) { RemoveTab(tab); tab=null; }
        if (current!=null && current!=tab)
        {
            current.View.Visibility=Visibility.Hidden;
            current.Preferences(false,EnabledNow,Big);
            if (current.Sample && cloud.Online) translator.Stop();
        }
        bool create=tab==null;
        if (create)
        {
            tab=new ReaderTab(demoMode,translator,cloud);
            tab.SetMinimized(WindowState==WindowState.Minimized);
            if (demoMode) demo=tab; else main=tab;
            tab.Changed+=ChangedTab;
            BrowserHost.Children.Add(tab.View);
        }
        current=tab!;
        current.Preferences(true,EnabledNow,Big);
        SetButtons();
        ShowContent();
        if (!create) return;
        try
        {
            var env=await EnvironmentAsync();
            if (closed || (demoMode?demo:main)!=tab) return;
            await tab!.InitializeAsync(env,test);
            if (closed || (demoMode?demo:main)!=tab) return;
            tab.Navigate(version);
        }
        catch (Exception ex)
        {
            if (closed || (demoMode?demo:main)!=tab) return;
            bool visible=current==tab;
            RemoveTab(tab!);
            if (visible)
            {
                Notice.Visibility=Visibility.Visible;
                NoticeTitle.Text="未能启动网页窗口";
                NoticeBody.Text="请确认 Microsoft Edge WebView2 运行时可用，再点击重新连接。"+
                    (ex is WebView2RuntimeNotFoundException?"（未找到 WebView2）":"");
                RetryNavigation.Visibility=Visibility.Visible; TryLocal.Visibility=Visibility.Collapsed;
            }
            if (test) throw;
        }
    }
    private void SetButtons()
    {
        SampleText.Text=sampleMode?"返回 Telegram":"本地试译";
        SampleButton.ToolTip=sampleMode?"打开 Telegram 网页版":"无需登录，用本机 "+translator.Model.Kind+" 免费试译";
        SampleSymbol.Data=Geometry.Parse(sampleMode?"M 7 1 L 1 7 L 7 13 M 1 7 H 16":
            "M1 3Q1 1 3 1H14Q16 1 16 3V10Q16 12 14 12H8L4 15V12H3Q1 12 1 10Z M5 5H12 M5 8H9");
        Title=sampleMode?"伴译  ·  本地试译":"伴译  ·  Telegram 双语阅读  |  web.telegram.org";
        AddressInfo.Text=sampleMode?"本地示例 · 不会发送任何消息":"https://web.telegram.org/"+version+"/";
        ChangeVersion.Content="切换到 Telegram Web "+(version=="k"?"A":"K");
        Responsive(ActualWidth);
    }
    private void ChangedTab(ReaderTab tab)
    {
        if (closed || tab!=current) return;
        if (!tab.Sample && version!=tab.Version && tab.Ready)
        {
            version=tab.Version; Save(); SetButtons();
        }
        ShowContent();
    }
    private void ShowContent()
    {
        if (closed || current==null) return;
        bool show=current.Ready && current.Error==null;
        current.View.Visibility=show?Visibility.Visible:Visibility.Hidden;
        Notice.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        if (!show)
        {
            bool error=current.Error!=null;
            NoticeTitle.Text=error?(sampleMode?"试译页未打开":"暂时无法打开 Telegram"):
                (sampleMode?"正在准备本地试译":"正在打开 Telegram");
            NoticeBody.Text=current.Error??(sampleMode?"加载示例消息…":"正在连接 web.telegram.org，等待时也可以先体验本地试译。");
            RetryNavigation.Visibility=error?Visibility.Visible:Visibility.Collapsed;
            TryLocal.Visibility=sampleMode?Visibility.Collapsed:Visibility.Visible;
        }
        Update();
    }
    private void Update()
    {
        if (closed || StatusText==null) return;
        bool online=cloud.Online && !sampleMode;
        var book=cloud.Book;
        var bill=book.Today;
        string name=cloud.Engine==Provider.Pro?"Pro":"Flash";
        string price=Pricing.Money(bill.Cost);
        var local=translator.Model;
        EngineLabel.Text=online?$"{name} · 今日约 {price}":$"{local.Kind} · 引擎与费用";
        if (online && book.UnknownCount>0) EngineLabel.Text+=" *";
        EngineButton.ToolTip=online?
            $"引擎与费用  ·  {Pricing.Name(cloud.Engine)}\n今日约 {price} / {Pricing.Money(cloud.Limit)}    本次约 {Pricing.Money(book.Session)}\n"+
            (book.UnknownCount>0?$"有 {book.UnknownCount} 笔用量待核对。":"")+"按实际 Token 用量估算，点击查看明细或切换引擎":
            $"{local.Name}  ·  本机免费翻译\n切换 HY、Qwen 或 DeepSeek，查看用量与费用";
        string state="本机翻译",color="Positive";
        if (!EnabledNow) { state="已暂停"; color="Soft"; }
        else if (online && book.Unavailable) { state="用量记录异常"; color="Warning"; }
        else if (online && cloud.Issue.Length!=0 && (current?.Failed>0 || current?.Waiting>0))
        {
            state=cloud.Issue.Contains("预算")?"预算不足":cloud.Issue.Contains("余额")?"余额不足":
               cloud.Issue.Contains("API Key")?"请检查密钥":"云端翻译异常"; color="Warning";
        }
        else if (!online && translator.Device=="error" && !local.Installed) { state="缺少模型，点击导入"; color="Warning"; }
        else if (!online && translator.Device=="error") { state="引擎异常，点击重试"; color="Warning"; }
        else if (!online && local.Kind!=cloud.Offline) { state=$"{cloud.Offline} 缺失，暂用 {local.Kind}"; color="Warning"; }
        else if (!online && translator.Device=="loading") { state="正在加载本地模型"; color="Active"; }
        else if (current?.Waiting>0) { state="翻译中 · "+current.Waiting+" 条待译"; color="Active"; }
        else if (current?.Failed>0) { state=current.Failed+" 条未翻译，点击重试"; color="Warning"; }
        else if (current?.Seen>0) state="本页已译 "+current.Seen+" 条";
        else if (online) state=book.InFlight>0?"正在结算用量":"云端翻译";
        else if (sampleMode) state="本地试译 · 免费";
        StatusText.Text=state; StatusDot.Fill=(Brush)Resources[color];
        string device=translator.Device switch { "gpu"=>"GPU 加速","cpu"=>"CPU 模式","loading"=>"模型加载中","error"=>"请检查模型文件",_=>"本机待命" };
        DeviceInfo.Text=online?Pricing.Name(cloud.Engine)+" · 今日约 "+price:local.Name+" · "+device;
        RetryLabel.Content=online?"重试未翻译的消息（按量计费）":"重新翻译当前页面";
        StateBox.Cursor=color=="Warning"?Cursors.Hand:Cursors.Arrow;
        StateBox.ToolTip=!EnabledNow?"已停止翻译，当前显示原文":online?
            (cloud.Issue.Length>0?cloud.Issue:"当前屏幕可见的待译消息将提交给 DeepSeek") : DeviceInfo.Text+"  ·  译文只在本机生成";
        Responsive(ActualWidth);
    }
    private void OpenEngine(object sender,RoutedEventArgs e)
    {
        SettingsPopup.IsOpen=false;
        if (openSettings!=null) { openSettings.Activate(); return; }
        var dialog=openSettings=new EngineWindow(this,cloud);
        bool saved=dialog.ShowDialog()==true;
        openSettings=null;
        if (!saved || closed) return;
        ApplyEngine(dialog.SwitchRequired);
    }
    private void ApplyEngine(bool changed)
    {
        var selected=LocalWeights.Resolve(cloud.Offline);
        if (changed || translator.Model!=selected || (!cloud.Online && translator.Device=="error"))
        {
            if (translator.Model!=selected) translator.Select(selected);
            else translator.Stop();
            // A new route cancels queued jobs and purges the WebView's language
            // cache and old bubble translations without reloading Telegram.
            main?.ResetEngine();
            demo?.ResetEngine();
        }
        else if (cloud.Online) main?.RetryFailed();
        SetButtons();
        Update();
    }
    private async void ToggleSample(object sender,RoutedEventArgs e) => await ShowTabAsync(!sampleMode);
    private void ShowOptions(object sender,RoutedEventArgs e) { SettingsPopup.IsOpen=!SettingsPopup.IsOpen; }
    private void ChangePreferences(object sender,RoutedEventArgs e)
    {
        main?.Preferences(current==main,EnabledNow,Big);
        demo?.Preferences(current==demo,EnabledNow,Big);
        if (!EnabledNow) {translator.Stop();cloud.ResetCache();}
        Save(); Update();
    }
    private void Sized(object sender,SizeChangedEventArgs e)
    {
        Responsive(e.NewSize.Width);
    }
    private void Responsive(double width)
    {
        if (StateBox==null||Languages==null) return;
        bool paying=cloud.Online&&!sampleMode;
        Languages.Visibility=width<(paying?922:865)?Visibility.Collapsed:Visibility.Visible;
        StateBox.Visibility=width<(paying?1085:1010)?Visibility.Collapsed:Visibility.Visible;
    }
    private async void Reload(object sender,RoutedEventArgs e)
    {
        SettingsPopup.IsOpen=false;
        if (current==null || !current.Initialized || current.Error!=null) { await ShowTabAsync(sampleMode,true); return; }
        try { if (sampleMode) current.Navigate(version); else current.Core.Reload(); }
        catch { await ShowTabAsync(sampleMode,true); }
    }
    private async void SwitchVersion(object sender,RoutedEventArgs e)
    {
        version=version=="k"?"a":"k"; Save();
        await ShowTabAsync(false,true);
    }
    private void RetryAll(object sender,RoutedEventArgs e)
    {
        SettingsPopup.IsOpen=false;
        if (!EnabledNow) { OnSwitch.IsChecked=true; ChangePreferences(sender,e); }
        translator.AllowRetry(); current?.Retry(); Update();
    }
    private void ShowHelp(object sender,RoutedEventArgs e)
    {
        SettingsPopup.IsOpen=false;
        MessageBox.Show(this,
            "登录与使用\n用手机 Telegram 的「设置 → 设备 → 连接桌面设备」扫描官方网页上的二维码。进入聊天、群组或频道，外语原文下方会自动显示简体中文。向上滚动可翻译历史消息。\n\n"+
            "翻译范围\n处理当前页面已加载的消息正文和文字说明。图片内文字、语音、视频、代码和隐藏剧透不参与翻译。机器翻译可能出错，重要内容请核对原文。\n\n"+
            "引擎与费用\n点击顶部「引擎与费用」，选择 HY 或 Qwen 后点击「使用本机」。本机翻译免费，无需联网调用模型。启用 DeepSeek 后，屏幕可见的待译消息正文会提交给其官方接口。费用按实际 Token 用量和人民币价目估算，每日预算按北京时间计算。\n\n"+
            "隐私\n选择记住密钥时，通过当前 Windows 用户加密保存。网页登录状态保存在独立的 WebView2 目录。退出账号请在 Telegram 网页设置中注销，或在手机「设备」中终止会话。\n\n"+
            "本地试译始终使用上次选择的本机模型，不调用 DeepSeek，也不向 Telegram 发送消息。此窗口不继承 Telegram Desktop 的代理或登录状态。\n\n"+
            "个人本地工具 · 非 Telegram 官方产品。本机模型为 HY-MT1.5-1.8B 和 Qwen3-4B-Instruct-2507，腾讯未参与、赞助或背书此程序。HY 许可及使用限制见 runtime\\models\\License.txt。", "关于伴译",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    private void KeyPressed(object sender,KeyEventArgs e)
    {
        if (e.Key==Key.F5) { Reload(sender,e); e.Handled=true; }
        if (e.Key==Key.T && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift))
        {
            OnSwitch.IsChecked=!EnabledNow;
            ChangePreferences(sender,e); e.Handled=true;
        }
    }
    private void ClosedWindow(object? sender,EventArgs e)
    {
        closed=true; SystemEvents.UserPreferenceChanged-=ThemeChanged;
        billingTimer.Stop(); cloud.Changed-=Update;
        demo?.Dispose(); main?.Dispose(); translator.Dispose(); cloud.Dispose();
    }
}
