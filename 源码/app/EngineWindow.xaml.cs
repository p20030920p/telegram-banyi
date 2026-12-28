using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Banyi;

internal partial class EngineWindow : Window
{
    private readonly DeepSeekService engine;
    private readonly CancellationTokenSource cancel=new();
    private bool ready, forget, busy, dismissed;
    private bool editing,importing;
    internal bool SwitchRequired {get;private set;}
    private Provider Model=>Pro.IsChecked==true?Provider.Pro:Flash.IsChecked==true?Provider.Flash:Provider.Local;
    private LocalWeights SelectedLocal=>Qwen.IsChecked==true?LocalWeights.Qwen:LocalWeights.HY;
    private RadioButton PreferredLocal=>LocalWeights.Resolve(engine.Offline)==LocalWeights.Qwen?Qwen:Local;
    private Tone Mode=>StyleChoice.SelectedIndex==1?Tone.Precise:Tone.Natural;

    public EngineWindow(MainWindow main,DeepSeekService service)
    {
        engine=service;
        Owner=main;
        InitializeComponent();
        foreach (string color in new []{"Pane","Ink","Soft","Edge","Hover","Active","Pale","Positive","Warning"})
            Resources[color]=main.Resources[color];
        var area=SystemParameters.WorkArea;
        MaxHeight=Math.Max(MinHeight,area.Height-24);
        MaxWidth=Math.Max(MinWidth,area.Width-20);
        switch(engine.Engine)
        {
            case Provider.Flash: Flash.IsChecked=true;break;
            case Provider.Pro: Pro.IsChecked=true;break;
            default: PreferredLocal.IsChecked=true;break;
        }
        Consent.IsChecked=engine.Online;
        Remember.IsChecked=!engine.HasKey || engine.Remembered;
        Budget.Text=engine.Limit.ToString("0.00##",CultureInfo.InvariantCulture);
        StyleChoice.SelectedIndex=engine.Tone==Tone.Precise?1:0;
        Trial.ToolTip="按所选模型付费翻译这一句\n"+DeepSeekService.TrialSource;
        engine.Changed+=RefreshBill;
        Closing+=(_,e)=>{
            if (!importing) return;
            e.Cancel=true;
            cancel.Cancel();
            ActionStatus.Text="正在取消导入…";
        };
        Closed+=(_,_)=>{
            dismissed=true; ready=false; cancel.Cancel(); cancel.Dispose();
            engine.Changed-=RefreshBill; Secret.Clear();
        };
        ready=true;
        RefreshChoice();
        if (engine.SettingsError!="") ActionStatus.Text=engine.SettingsError;
        else if (engine.Online && engine.Issue!="") ActionStatus.Text=engine.Issue;
        else if (engine.Book.Unavailable) ActionStatus.Text="用量记录暂时无法读取，已暂停云端请求。";
    }
    private void ChoiceChanged(object sender,RoutedEventArgs e)
    {
        if (ready) RefreshChoice();
    }
    private void RefreshChoice()
    {
        bool online=Model!=Provider.Local;
        More.Visibility=Consent.Visibility=Trial.Visibility=online?Visibility.Visible:Visibility.Collapsed;
        Credentials.Visibility=online||engine.HasKey||forget||Secret.Password.Length>0?Visibility.Visible:Visibility.Collapsed;
        LocalInfo.Visibility=online?Visibility.Collapsed:Visibility.Visible;
        ActionStatus.Text="";
        bool hy=LocalWeights.HY.Installed,qwen=LocalWeights.Qwen.Installed;
        HyHint.Text="本机离线 · 免费"+(hy?"":" · 待导入");
        QwenHint.Text="本机离线 · 免费"+(qwen?"":" · 待导入");
        var local=SelectedLocal;
        bool installed=local==LocalWeights.Qwen?qwen:hy;
        LocalStatus.Text=local.Name+(installed?"  ·  已安装":"  ·  缺少完整文件");
        LocalStatus.Foreground=(Brush)Resources[installed?"Ink":"Warning"];
        LocalDetails.Text=installed?
            $"仅在这台电脑上运行，无需 API Key。模型约 {local.Bytes/1e9:0.00} GB，首次翻译时加载。":
            $"请选择 {local.FileName}（约 {local.Bytes/1e9:0.00} GB），导入时会校验 SHA-256。也可将文件放入安装目录下的 runtime\\models。";
        LocalInfo.ToolTip=local.Location;
        ImportModel.Visibility=!installed?Visibility.Visible:Visibility.Collapsed;
        GetModel.Visibility=!installed && local==LocalWeights.Qwen?Visibility.Visible:Visibility.Collapsed;
        ApplyButton.Content=online?(engine.Online && engine.Engine==Model?"保存设置":"保存并启用 DeepSeek"):
            !hy && !qwen && engine.Online?"停用 DeepSeek":$"使用本机 {local.Kind}";
        if (!online && local.Kind!=engine.Offline && !LocalWeights.For(engine.Offline).Installed && installed)
            ActionStatus.Text=$"未找到 {engine.Offline}，可直接使用本机 {local.Kind}。";
        RefreshKey();
        RefreshBill();
        var h=online?774:(Credentials.Visibility==Visibility.Visible?750:620)+(installed?0:45);
        Height=Math.Min(MaxHeight,h);
        if(IsLoaded && Owner!=null && WindowStartupLocation!=WindowStartupLocation.Manual)
            Top=Math.Max(SystemParameters.WorkArea.Top,Math.Min(Owner.Top+(Owner.ActualHeight-Height)/2,SystemParameters.WorkArea.Bottom-Height));
    }
    private void RefreshKey()
    {
        Placeholder.Visibility=Secret.Password.Length==0?Visibility.Visible:Visibility.Hidden;
        Placeholder.Text=engine.HasKey && !forget?(engine.Remembered?"密钥已加密保存，留空沿用":"本次已填写，留空沿用"):"粘贴 DeepSeek API Key";
        ClearKey.IsEnabled=(engine.HasKey && !forget || Secret.Password.Length>0) && !busy;
        if (!busy)
        {
            Connection.Foreground=(Brush)Resources["Soft"];
            Connection.Text=forget && Secret.Password.Length==0?"保存为本机翻译后，将清除已存密钥。":
                Model==Provider.Local?"已选本机翻译，聊天内容不会提交给 DeepSeek。":
                "查询余额不提交聊天内容。试译使用固定英文例句，会消耗少量额度。";
        }
    }
    private void RemoveKey(object sender,RoutedEventArgs e)
    {
        forget=true; Secret.Clear();
        if (Model!=Provider.Local) PreferredLocal.IsChecked=true;
        Consent.IsChecked=false;
        RefreshChoice();
    }
    private void SecretChanged(object sender,RoutedEventArgs e)
    {
        if (ready) { ActionStatus.Text=""; RefreshKey(); }
    }
    private decimal ReadBudget()
    {
        var raw=Budget.Text.Trim().Replace('。','.').Replace('．','.');
        if (!decimal.TryParse(raw,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n) ||
            n<0.01m || n>1000000m || decimal.Round(n,2)!=n)
            throw new TranslationIssue("请输入 0.01 至 1000000 元的金额，最多两位小数。");
        return n;
    }
    private void BudgetChanged(object sender,TextChangedEventArgs e) { if(ready) RefreshBill(); }
    private void TrackSized(object sender,SizeChangedEventArgs e) { if(ready) RefreshBill(); }
    internal void RefreshBill()
    {
        if (!ready || dismissed) return;
        var book=engine.Book;
        var today=book.Today;
        TodayCost.Text=Pricing.Money(today.Cost);
        SessionCost.Text=Pricing.Money(book.Session);
        AllCost.Text=Pricing.Money(book.Total);
        var budget=engine.Limit;
        try { if (Model!=Provider.Local) budget=ReadBudget(); } catch(TranslationIssue) {}
        double percent=budget>0?(double)Math.Clamp((today.Cost+today.Reserved)/budget,0m,1m):0;
        Used.Width=ProgressTrack.ActualWidth*percent;
        Used.Background=(Brush)Resources[percent>=.9?"Warning":"Active"];
        TokenInfo.Text=$"今日 {today.Calls:N0} 次  ·  输入 {today.Hit+today.Miss:N0}（缓存命中 {today.Hit:N0}）  ·  输出 {today.Output:N0} Token";
        Latest.Text=today.Calls==0?"今天还没有已结算的翻译请求。":
            $"最近一笔  {Pricing.Name(today.LastProvider)}  ·  {(today.LastPeak?"高峰":"空闲")}  ·  {today.LastTokens:N0} Token  ·  约 {Pricing.Money(today.Last)}";
        var notes=new List<string>();
        if(book.InFlight>0) notes.Add($"{book.InFlight} 笔请求处理中");
        if(book.UnknownCount>0) notes.Add($"有 {book.UnknownCount} 笔用量待核对");
        if(today.Reserved>0) notes.Add("今日预留 "+Pricing.Money(today.Reserved)+"，未计入支出");
        if(book.Unavailable) notes.Add("费用记录不可用");
        HoldNote.Text=string.Join("  ·  ",notes);
        HoldNote.Visibility=notes.Count==0?Visibility.Collapsed:Visibility.Visible;
        if(Model!=Provider.Local)
        {
            var peak=Pricing.Peak(book.Now); var r=Pricing.Get(Model,peak);
            Prices.Text=$"当前{(peak?"高峰":"空闲")}价  ·  每百万 Token 输入命中 ¥{r.Hit}，未命中 ¥{r.Miss}，输出 ¥{r.Out}";
        }
        else Prices.Text="金额仅汇总本机伴译发起的 DeepSeek 调用。使用本机模型不会产生 API 费用。";
    }

    private void SetBusy(bool value)
    {
        busy=value;
        Check.IsEnabled=Trial.IsEnabled=ApplyButton.IsEnabled=Budget.IsEnabled=
            ImportModel.IsEnabled=GetModel.IsEnabled=Qwen.IsEnabled=
            Local.IsEnabled=Flash.IsEnabled=Pro.IsEnabled=StyleChoice.IsEnabled=!value;
        Secret.IsEnabled=!value;
        ClearKey.IsEnabled=!value && (engine.HasKey && !forget || Secret.Password.Length>0);
    }

    private void DownloadClicked(object sender,RoutedEventArgs e)=>
        Link("https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf");
    private async void ImportClicked(object sender,RoutedEventArgs e)
    {
        if (busy || Model!=Provider.Local) return;
        var local=SelectedLocal;
        if (local.Installed) { RefreshChoice(); return; }
        var picker=new OpenFileDialog {Title="导入 "+local.Name,Filter="GGUF 模型|*.gguf",CheckFileExists=true};
        if (picker.ShowDialog(this)!=true || dismissed) return;
        importing=true;
        SetBusy(true);
        ActionStatus.Text="正在准备导入…";
        var progress=new Progress<int>(n=>{
            if (importing && !cancel.IsCancellationRequested)
                ActionStatus.Text=$"正在复制并校验 {local.Kind}  ·  {n}%";
        });
        try
        {
            await local.ImportAsync(picker.FileName,progress,cancel.Token);
            RefreshChoice();
            ActionStatus.Text=$"校验通过，点击「使用本机 {local.Kind}」切换。";
        }
        catch (OperationCanceledException) {}
        catch (TranslationIssue ex) { ActionStatus.Text=ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ActionStatus.Text="无法导入。请检查文件、磁盘空间和模型目录的写入权限。";
        }
        finally
        {
            importing=false;
            if (cancel.IsCancellationRequested) Close();
            else SetBusy(false);
        }
    }

    private async Task RunAsync(bool trial)
    {
        if (busy) return;
        SetBusy(true);
        ActionStatus.Text="";
        Connection.Foreground=(Brush)Resources["Soft"];
        Connection.Text=trial?"正在翻译固定例句…":"正在查询 DeepSeek 官方账户余额…";
        try
        {
            string result;
            if (trial)
            {
                var amount=ReadBudget();
                if (amount>engine.Limit && engine.Online)
                    throw new TranslationIssue("请先保存提高后的预算，再试译。");
                result="例句译文  "+await engine.TrialAsync(Model,Mode,amount,Secret.Password,forget);
            }
            else result=await engine.QueryBalanceAsync(Secret.Password,forget,cancel.Token);
            if (dismissed) return;
            Connection.Foreground=(Brush)Resources["Positive"];
            Connection.Text=result;
        }
        catch (Exception ex)
        {
            if(dismissed) return;
            Connection.Foreground=(Brush)Resources["Warning"];
            Connection.Text=ex is TranslationIssue?ex.Message:"操作未完成，请检查网络后重试。";
        }
        finally { if (!dismissed) { SetBusy(false); RefreshBill(); } }
    }

    private async void BalanceClicked(object sender,RoutedEventArgs e)=>await RunAsync(false);
    private async void TryTranslation(object sender,RoutedEventArgs e)=>await RunAsync(true);
    private void SaveClick(object sender,RoutedEventArgs e)
    {
        if (busy || editing) return;
        editing=true;
        try
        {
            if (Model!=Provider.Local && Consent.IsChecked!=true)
                throw new TranslationIssue("请先确认发送待译正文和按量付费。");
            decimal budget=Model==Provider.Local?engine.Limit:ReadBudget();
            if (Model!=Provider.Local && forget && Secret.Password.Length==0)
                throw new TranslationIssue("请填写 API Key。");
            if (Model==Provider.Local && !SelectedLocal.Installed &&
                (!(engine.Online || forget) || LocalWeights.HY.Installed || LocalWeights.Qwen.Installed))
                throw new TranslationIssue($"请先导入 {SelectedLocal.Kind} 模型或选择已安装的本机模型。");
            SwitchRequired=engine.Save(Model,Mode,budget,Secret.Password,Remember.IsChecked==true,forget,
                Model==Provider.Local?SelectedLocal.Kind:null);
            DialogResult=true;
        }
        catch(TranslationIssue ex) { ActionStatus.Text=ex.Message; }
        finally { editing=false; }
    }
    private void CancelClicked(object sender,RoutedEventArgs e)=>Close();
    private static void Link(string url)
    {
        try { Process.Start(new ProcessStartInfo(url){UseShellExecute=true}); } catch {}
    }
    private void OpenPricing(object sender,RoutedEventArgs e)=>Link("https://api-docs.deepseek.com/zh-cn/quick_start/pricing/");
    private void OpenKeys(object sender,RoutedEventArgs e)=>Link("https://platform.deepseek.com/api_keys");
}
