using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path=System.IO.Path;

namespace Banyi;

// An in-process stub. No socket or real credential is used in these tests.
internal sealed class VerificationTransport : HttpMessageHandler
{
    internal const string Key="local-test-do-not-use-as-key";
    internal int Code=200, Calls, Queries;
    internal bool NoUsage,Truncated,Timeout;
    internal int Delay=22;
    internal string LastModel="",LastText="";
    internal bool Valid=true;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
    {
        Valid&=req.RequestUri?.Scheme=="https" && req.RequestUri.Host=="api.deepseek.com" && req.RequestUri.IsDefaultPort &&
               req.Headers.Authorization?.Scheme=="Bearer" && req.Headers.Authorization.Parameter==Key;
        if (req.Method==HttpMethod.Get)
        {
            Queries++; Valid&=req.RequestUri?.AbsolutePath=="/user/balance" && req.Content==null;
            return new HttpResponseMessage((HttpStatusCode)Code){Content=new StringContent(
                """{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"12.3400"},{"currency":"USD","total_balance":"1.75"}]}""")};
        }
        Calls++;
        var txt=await req.Content!.ReadAsStringAsync(token);
        var json=JsonDocument.Parse(txt).RootElement;
        var lines=json.GetProperty("messages");
        LastModel=json.GetProperty("model").GetString()!;
        LastText=lines[1].GetProperty("content").GetString()!;
        Valid&=req.Method==HttpMethod.Post && req.RequestUri!.AbsolutePath=="/chat/completions" && lines.GetArrayLength()==2 &&
               lines[0].GetProperty("role").GetString()=="system" && lines[1].GetProperty("role").GetString()=="user" &&
               json.GetProperty("thinking").GetProperty("type").GetString()=="disabled" && !json.GetProperty("stream").GetBoolean() &&
               !txt.Contains(Key) && !txt.Contains("peerId") && !txt.Contains("session") && !txt.Contains("web.telegram.org");
        await Task.Delay(Delay,token);
        if (Timeout) throw new TaskCanceledException();
        string usage=NoUsage?"":""","usage":{"prompt_tokens":250,"prompt_cache_hit_tokens":100,"prompt_cache_miss_tokens":150,"completion_tokens":50,"total_tokens":300}""";
        string answer=LastModel=="deepseek-flash"?"模拟快速译文":"模拟专业译文";
        string raw="{\"choices\":[{\"message\":{\"content\":\""+answer+"\"},\"finish_reason\":\""+(Truncated?"length":"stop")+"\"}]"+usage+"}";
        return new HttpResponseMessage((HttpStatusCode)Code) {Content=new StringContent(raw,Encoding.UTF8,"application/json")};
    }
}

public partial class MainWindow
{
    private async Task CheckBillingAsync()
    {
        var when=new DateTimeOffset(2026,12,28,10,0,0,TimeSpan.FromHours(8));
        string dir=Path.Combine(userDir,"billing-"+Guid.NewGuid().ToString("N"));
        Check(!Pricing.Peak(when.AddHours(-2)) && Pricing.Peak(when.AddHours(-1)) && !Pricing.Peak(when.AddHours(2))
            && Pricing.Peak(when.AddHours(4)) && !Pricing.Peak(when.AddHours(8)) && !Pricing.Peak(when.AddDays(-2))
            && !Pricing.Peak(when.AddDays(4)) && !Pricing.Peak(when.AddDays(39)) && Pricing.Peak(when.ToUniversalTime()),
            "CNY peak boundaries, weekends and China public holidays");
        var tokens=new Tokens(100,150,50);
        Check(Pricing.Get(Provider.Flash,true).Cost(tokens)==.000704m &&
              Pricing.Get(Provider.Flash,false).Cost(tokens)==.000352m &&
              Pricing.Get(Provider.Pro,true).Cost(tokens)==.00273m &&
              Pricing.Get(Provider.Pro,false).Cost(tokens)==.001365m &&
              Pricing.Get(Provider.Local,true).Cost(tokens)==0,"Both price bands, both models, free local mode");
        using var details=JsonDocument.Parse("""{"prompt_tokens":250,"prompt_tokens_details":{"cached_tokens":100},"completion_tokens":50}""");
        using var simple=JsonDocument.Parse("""{"prompt_tokens":250,"completion_tokens":50}""");
        Check(Tokens.Read(details.RootElement)==tokens && Tokens.Read(simple.RootElement)==new Tokens(0,250,50),"Cache accounting and missing-cache fallback");
        Check(DeepSeekService.Sensitive("Login code 63030") && DeepSeekService.Sensitive("sk-synthetickeyforchecks") &&
             !DeepSeekService.Sensitive("Hi, see you at 11."),"Skip common verification codes and secret-like text");
        var fake=new VerificationTransport();
        using var c=new DeepSeekService(dir,fake,()=>when);
        Check(!c.Online && !c.HasKey && c.Offline==LocalModel.HY && c.Limit==1m && fake.Calls==0,"Clean install is local-only");
        var upgrade=Path.Combine(dir,"upgrade");
        DataFile.Save(Path.Combine(upgrade,"translation-engine.json"),new {Engine=0,Tone=1,Limit=2.50m,ProtectedKey=(string?)null});
        using (var legacy=new DeepSeekService(upgrade,new VerificationTransport()))
        {
            Check(!legacy.Online && legacy.Offline==LocalModel.HY && legacy.Tone==Tone.Precise && legacy.Limit==2.50m,
                "Version 1.1 config defaults to HY and preserves budget and tone");
            Check(legacy.Save(Provider.Local,Tone.Precise,2.50m,null,false,false,LocalModel.Qwen),
                "Selecting Qwen alone invalidates prior translations");
        }
        using (var restoredLocal=new DeepSeekService(upgrade,new VerificationTransport()))
            Check(!restoredLocal.HasKey && !restoredLocal.Online && restoredLocal.Offline==LocalModel.Qwen,
                "Offline Qwen preference survives restart without any API key");
        if (!LocalWeights.Qwen.Installed)
            Check(LocalWeights.Resolve(LocalModel.Qwen)==(LocalWeights.HY.Installed?LocalWeights.HY:LocalWeights.Qwen),
                "Missing Qwen falls back to local HY if available, otherwise awaits import");
        const string key=VerificationTransport.Key;
        string balance=await c.QueryBalanceAsync(key,false,CancellationToken.None);
        Check(balance.Contains("¥12.34") && balance.Contains("$1.75") && fake.Calls==0 && c.Book.Total==0,"Account balance is separate from translation cost");
        c.Save(Provider.Flash,Tone.Natural,1m,key,true,false);
        var one=c.TranslateAsync("Synthetic input",CancellationToken.None);
        var two=c.TranslateAsync("Synthetic input",CancellationToken.None);
        await Task.WhenAll(one,two);
        var cached=await c.TranslateAsync("Synthetic input",CancellationToken.None);
        Check(cached.Contains("快速") && fake.Calls==1 && fake.Valid && fake.LastModel=="deepseek-flash" &&
              fake.LastText=="Synthetic input","API contract and concurrent duplicate suppression");
        Check(c.Book.Session==.000704m && c.Book.Today.Hit==100 && c.Book.Today.Miss==150 && c.Book.Today.Output==50 &&
            c.Book.Today.Open==0 && c.Book.Today.Reserved==0,"Per-response CNY cost, tokens and released reservation");
        using(var second=new DeepSeekService(dir,new VerificationTransport(),()=>when))
        {
            Check(second.Engine==Provider.Flash && second.Remembered && second.HasKey && second.Book.Today.Cost==.000704m
                && second.Book.Session==0 && second.Book.Total==.000704m,"DPAPI round-trip and usage survives restart");
        }
        Check(Directory.EnumerateFiles(dir).All(f=>!File.ReadAllText(f).Contains(key) && !File.ReadAllText(f).Contains("Synthetic input") &&
             !File.ReadAllText(f).Contains("模拟快速译文")),"No plaintext API key, message or translation written to disk");
        c.Save(Provider.Pro,Tone.Precise,1m,null,false,false);
        var pro=await c.TranslateAsync("Synthetic input",CancellationToken.None);
        Check(pro.Contains("专业") && fake.LastModel=="deepseek-v4-pro" && c.Book.Today.Last==.00273m && fake.Calls==2,
            "Provider switch invalidates old results and changes model rate");
        using(var sessionOnly=new DeepSeekService(dir,new VerificationTransport(),()=>when))
            Check(!sessionOnly.HasKey && !sessionOnly.Online,"Session-only key is not persisted");
        when=when.AddDays(1);
        Check(c.Book.Today.Cost==0 && c.Book.Total==.003434m && c.Book.Session==.003434m,"Beijing day rollover, launch and lifetime totals");
        c.Save(Provider.Pro,Tone.Natural,.01m,null,true,false);
        try { await c.TranslateAsync(new string('x',4000),CancellationToken.None); } catch(TranslationIssue) {}
        Check(fake.Calls==2 && c.Book.InFlight==0 && c.Issue.Contains("预算"),"Over-budget call blocked before send");
        c.Save(Provider.Flash,Tone.Natural,1m,null,true,false);
        var reserve=new CostBook(Path.Combine(dir,"overlap"),()=>when);
        var t=reserve.Reserve(Provider.Flash,.01m,2550,250);
        bool blocked=false;
        try {reserve.Reserve(Provider.Flash,.01m,2550,250);} catch(TranslationIssue){blocked=true;}
        reserve.Complete(t,tokens); reserve.Complete(t,tokens);
        Check(blocked && reserve.Today.Cost==.000704m && reserve.Today.Calls==1,"Overlapping budget holds and idempotent settlement");
        var before=c.Book.Total;
        foreach(var code in new[]{401,402,429})
        {
            c.AllowRetry(); fake.Code=code;
            int n=fake.Calls;
            try { await c.TranslateAsync("Rejected "+code,CancellationToken.None); } catch(TranslationIssue) {}
            try { await c.TranslateAsync("No retry "+code,CancellationToken.None); } catch(TranslationIssue) {}
            Check(c.Book.Total==before && c.Book.Today.Open==0 && fake.Calls==n+1 && c.Issue.Length>0,
                "Rejected "+code+" is neither billed nor auto-retried");
        }
        fake.Code=200; fake.Truncated=true; c.AllowRetry();
        try { await c.TranslateAsync("test truncated",CancellationToken.None); } catch (TranslationIssue) {}
        Check(c.Book.Today.Calls==1 && c.Book.Total==before+.000704m,"Truncated response with usage is still counted");
        fake.Truncated=false; c.AllowRetry(); fake.Delay=350;
        using var stop=new CancellationTokenSource();
        var sent=c.TranslateAsync("stale after scroll",stop.Token);
        await UntilAsync(()=>c.Book.InFlight==1,5,"test dispatch");
        stop.Cancel(); await sent;
        Check(c.Book.Today.Calls==2 && c.Book.Today.Open==0,"Already sent requests still account for late usage");
        fake.NoUsage=true;
        await c.TranslateAsync("usage missing",CancellationToken.None);
        fake.NoUsage=false; fake.Timeout=true;
        try { await c.TranslateAsync("request interrupted",CancellationToken.None); }catch(TranslationIssue){}
        var restored=new CostBook(dir,()=>when);
        Check(c.Book.UnknownCount==2 && restored.UnknownCount==2 && restored.Today.Reserved>0 && restored.Today.Calls==2,
            "Missing usage and timeouts flagged, no fabricated charge");
        c.Save(Provider.Local,Tone.Natural,1,null,false,true);
        Check(!c.HasKey && !c.Online,"Forget saved key and return to local");
        var bad=Path.Combine(dir,"damaged");
        Directory.CreateDirectory(bad);File.WriteAllText(Path.Combine(bad,"translation-usage.json"),"{");
        var broken=new CostBook(bad,()=>when);
        bool refused=false;
        try { broken.Reserve(Provider.Pro,100,256,200); }catch(TranslationIssue){refused=true;}
        Check(refused && broken.Unavailable,"Damaged ledger blocks paid requests");
    }

    private void CaptureSettings(EngineWindow dialog,string name)
    {
        if (!test || !cloud.Simulated) throw new InvalidOperationException();
        dialog.UpdateLayout();
        var surface=dialog.Surface;
        var bitmap=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(Path.Combine(Checks,name+".png"));png.Save(stream);
    }
    private async Task CheckEngineWindowAsync()
    {
        var fake=new VerificationTransport();
        using var service=new DeepSeekService(Path.Combine(userDir,"ui-"+Guid.NewGuid().ToString("N")),fake);
        EngineWindow Dialog()=>new(this,service){WindowStartupLocation=WindowStartupLocation.Manual,Left=-16000,Top=-16000,ShowActivated=false};
        var dialog=Dialog();
        dialog.Show();
        await Task.Delay(160);
        CaptureSettings(dialog,"engines-local");
        dialog.Qwen.IsChecked=true;
        await Task.Delay(100);
        CaptureSettings(dialog,"engines-qwen");
        Check(!dialog.Trial.IsVisible && !dialog.Consent.IsVisible && dialog.LocalStatus.Text.Contains("Qwen3")
              && dialog.ImportModel.IsVisible==!LocalWeights.Qwen.Installed,"Local Qwen card is free and offers import when absent");
        if (!LocalWeights.Qwen.Installed)
        {
            dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(dialog.ActionStatus.Text.Contains("导入") && service.Offline==LocalModel.HY && !service.Online && fake.Calls==0,
                "Missing Qwen cannot silently enable a paid provider");
        }
        dialog.Flash.IsChecked=true;
        await Task.Delay(190);
        CaptureSettings(dialog,"engines-flash");
        dialog.Pro.IsChecked=true;
        dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!service.Online && fake.Calls==0 && dialog.ActionStatus.Text.Contains("确认"),"Settings require explicit consent");
        dialog.Secret.Password=VerificationTransport.Key;
        dialog.Check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(()=>dialog.Connection.Text.Contains("¥12.34"),8,"balance button");
        Check(fake.Queries==1 && service.Book.Total==0,"Balance button works without a translated message");
        dialog.Trial.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(()=>dialog.Connection.Text.Contains("模拟专业"),8,"trial button");
        Check(fake.LastText==DeepSeekService.TrialSource && fake.Calls==1 && !service.Online && service.Book.Total>0,
            "Opt-in paid trial uses a fixed synthetic sentence, without enabling chat");
        dialog.Close();
        var confirm=Dialog();
        confirm.Loaded+=(_,_)=>Dispatcher.InvokeAsync(()=>{
            confirm.Flash.IsChecked=true;confirm.Secret.Password=VerificationTransport.Key;
            confirm.Consent.IsChecked=true;confirm.Budget.Text="1.25";
            confirm.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(confirm.IsVisible)confirm.Close();
        });
        Check(confirm.ShowDialog()==true && confirm.SwitchRequired && service.Limit==1.25m && service.Engine==Provider.Flash,
            "Native settings save, consent, daily limit and provider");
        if (LocalWeights.Qwen.Installed)
        {
            var offline=Dialog();
            offline.Loaded+=(_,_)=>Dispatcher.InvokeAsync(()=>{
                offline.Qwen.IsChecked=true;
                offline.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(offline.IsVisible)offline.Close();
            });
            Check(offline.ShowDialog()==true && offline.SwitchRequired && service.Offline==LocalModel.Qwen &&
                !service.Online && service.Remembered && service.Limit==1.25m && fake.Calls==1,
                "Qwen selection disables DeepSeek and retains the saved key and daily limit");
        }
    }

    private async Task CheckCloudReaderAsync()
    {
        if (!test || !cloud.Simulated || demo==null) throw new InvalidOperationException();
        demo.SimulateCloud=true;
        cloud.Save(Provider.Flash,Tone.Natural,1,VerificationTransport.Key,false,false);
        demo.ResetEngine();
        await WaitDemo("[...document.querySelectorAll('[data-banyi-line=ok]')].filter(n=>n.shadowRoot.textContent.includes('模拟快速译文')).length>=3",
            "Mock DeepSeek result displayed in the original bubble");
        await UntilAsync(()=>demo.Jobs==0,6,"initial mock results");
        var count=cloud.Book.Today.Calls;
        sampleMode=false;
        Update();
        Check(EngineLabel.Text.Contains("Flash") && cloud.Book.Today.Cost>0 &&
            EngineLabel.Text.Contains(Pricing.Money(cloud.Book.Today.Cost)), "Live toolbar displays the model and updated estimated spend");
        sampleMode=true;
        Update();
        var previousState=WindowState;
        WindowState=WindowState.Minimized;
        await UntilAsync(()=>demo.CloudSuspended,4,"minimize cloud suspension");
        await demo.Core.ExecuteScriptAsync("""
            (()=>{const source=document.querySelector('.bubble:last-child .source');
              source.dataset.beforePause=source.textContent; source.textContent='New message while minimized.';})()
            """);
        await Task.Delay(750);
        Check(demo.Jobs==0 && cloud.Book.InFlight==0 && cloud.Book.Today.Calls==count,
            "Minimized window suspends new paid requests");
        WindowState=previousState;
        await UntilAsync(()=>!demo.CloudSuspended && cloud.Book.Today.Calls>count && demo.Jobs==0,10,"resume after minimize");
        await demo.Core.ExecuteScriptAsync("""
            (()=>{const source=document.querySelector('[data-before-pause]');
              source.textContent=source.dataset.beforePause; delete source.dataset.beforePause;})()
            """);
        await Task.Delay(500);
        Check(cloud.Book.Today.Calls==count+1,"Restore translates only the new message and retains prior results");
        count=cloud.Book.Today.Calls;
        await demo.Core.ExecuteScriptAsync("""
         (()=>{const a=document.querySelector('.bubbles-inner'), b=document.querySelector('.bubble');
           for(const [i,text] of ['Login code 634234','sk-syntheticvalue123456','Far out of view'].entries()){
             const c=b.cloneNode(true); c.querySelectorAll('[data-banyi-line]').forEach(n=>n.remove());
             c.dataset.mid=String(994+i);c.querySelector('.source').textContent=text;
             if(i===2){ c.style.position='absolute';c.style.top='-460px'; } a.append(c);
           }
         })()
         """);
        await Task.Delay(1250);
        Check(cloud.Book.Today.Calls==count && await demo.Core.ExecuteScriptAsync("!document.querySelector('[data-mid=\"994\"] [data-banyi-line],[data-mid=\"995\"] [data-banyi-line],[data-mid=\"996\"] [data-banyi-line]')")=="true",
            "Paid mode ignores off-screen and secret-like messages");
        await demo.Core.ExecuteScriptAsync("[994,995,996].forEach(i=>document.querySelector('[data-mid=\"'+i+'\"]').remove())");
        cloud.Save(Provider.Pro,Tone.Precise,1,null,false,false);
        demo.ResetEngine();
        await WaitDemo("[...document.querySelectorAll('[data-banyi-line=ok]')].filter(n=>n.shadowRoot.textContent.includes('模拟专业译文')).length>=3",
            "Switch to Pro replaces cached Flash translations");
        demo.SimulateCloud=false;
        ApplyEngine(cloud.Save(Provider.Local,Tone.Natural,1,null,false,true,LocalModel.HY));
        await WaitDemo("document.querySelectorAll('[data-banyi-line=ok]').length===4 && ![...document.querySelectorAll('[data-banyi-line]')].some(n=>n.shadowRoot.textContent.includes('模拟专业译文'))",
            "Return to the real local model after cloud simulation");
    }
}
