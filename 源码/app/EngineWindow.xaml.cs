using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Banyi;

internal partial class EngineWindow : Window
{
    private readonly DeepSeekService engine;
    private readonly CancellationTokenSource cancel=new();
    private bool ready, forget, busy, dismissed;
    private bool editing;
    internal bool SwitchRequired {get;private set;}
    private Provider Model=>Pro.IsChecked==true?Provider.Pro:Flash.IsChecked==true?Provider.Flash:Provider.Local;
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
            default: Local.IsChecked=true;break;
        }
        Consent.IsChecked=engine.Online;
        Remember.IsChecked=!engine.HasKey || engine.Remembered;
        Budget.Text=engine.Limit.ToString("0.00##",CultureInfo.InvariantCulture);
        StyleChoice.SelectedIndex=engine.Tone==Tone.Precise?1:0;
        Trial.ToolTip="按所选模型付费翻译这一句\n"+DeepSeekService.TrialSource;
        engine.Changed+=RefreshBill;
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
        ApplyButton.Content=online?(engine.Online && engine.Engine==Model?"保存设置":"保存并启用 DeepSeek"):"使用本机翻译";
        ActionStatus.Text="";
        RefreshKey();
        RefreshBill();
        var h=online?700:(Credentials.Visibility==Visibility.Visible?675:550);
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
        forget=true; Secret.Clear(); Local.IsChecked=true; Consent.IsChecked=false;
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
            Local.IsEnabled=Flash.IsEnabled=Pro.IsEnabled=StyleChoice.IsEnabled=!value;
        Secret.IsEnabled=!value;
        ClearKey.IsEnabled=!value && (engine.HasKey && !forget || Secret.Password.Length>0);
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
            SwitchRequired=engine.Save(Model,Mode,budget,Secret.Password,Remember.IsChecked==true,forget);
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
