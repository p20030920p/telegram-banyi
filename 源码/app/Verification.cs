using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Path=System.IO.Path;

namespace Banyi;

public partial class MainWindow
{
    private readonly Stopwatch clock=new();
    private string Checks => Path.Combine(LocalTranslator.Root,".build","check");
    private void Record(string message)
    {
        File.AppendAllText(Path.Combine(Checks,"results.txt"),
            clock.Elapsed.TotalSeconds.ToString("0.00")+"s  "+message+Environment.NewLine,Encoding.UTF8);
    }
    private void Check(bool condition,string label) {
        if (!condition) throw new InvalidOperationException(label);
        Record("PASS "+label);
    }
    private async Task UntilAsync(Func<bool> check,int seconds,string step) {
        var end=clock.Elapsed+TimeSpan.FromSeconds(seconds);
        while (!check()) {
            if (clock.Elapsed>end) throw new TimeoutException(step+" | "+current?.Error+" | "+StatusText.Text+
                " | Ready "+current?.Ready+" Jobs "+current?.Jobs+" Loading "+current?.Loading);
            await Task.Delay(100);
        }
    }
    private async Task WaitDemo(string expression,string step,int seconds=24)
    {
        if (current!=demo || demo==null) throw new InvalidOperationException("sample only");
        var end=clock.Elapsed+TimeSpan.FromSeconds(seconds);
        while ((await demo.Core.ExecuteScriptAsync("Boolean("+expression+")"))!="true")
        {
            if (clock.Elapsed>end) throw new TimeoutException(step+" | "+StatusText.Text+" | Jobs "+demo.Jobs);
            await Task.Delay(100);
        }
        Record("PASS "+step);
    }

    private async Task CaptureAsync(string name)
    {
        if (current!=demo || demo==null) throw new InvalidOperationException("sample only");
        await Task.Delay(250);
        // Only render the synthetic sample window. Never capture the Telegram web view.
        using var memory=new MemoryStream();
        await demo.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,memory);
        memory.Position=0;
        var web=BitmapFrame.Create(memory,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        var content=(FrameworkElement)Content;
        var dpi=VisualTreeHelper.GetDpi(content);
        var bmp=new RenderTargetBitmap((int)Math.Round(content.ActualWidth*dpi.DpiScaleX),
            (int)Math.Round(content.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        bmp.Render(content);
        var visual=new DrawingVisual();
        var offset=BrowserHost.TranslatePoint(new Point(0,0),content);
        using (var d=visual.RenderOpen()) d.DrawImage(web,new Rect(offset,new Size(BrowserHost.ActualWidth,BrowserHost.ActualHeight)));
        bmp.Render(visual);
        var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var target=File.Create(Path.Combine(Checks,name+".png")); encoder.Save(target);
    }

    private async Task CheckQwenAsync()
    {
        if (!test || !cloud.Simulated || demo==null || current!=demo) throw new InvalidOperationException();
        if (!LocalWeights.Qwen.Installed)
        {
            Record("SKIP Qwen inference: optional weights missing");
            return;
        }
        await demo.Core.ExecuteScriptAsync("document.querySelectorAll('[data-banyi-line]').forEach(n=>n.dataset.previous='1')");
        ApplyEngine(cloud.Save(Provider.Local,Tone.Natural,1,null,false,false,LocalModel.Qwen));
        Check(translator.Model==LocalWeights.Qwen && !cloud.Online && EngineLabel.Text.Contains("Qwen") &&
            demo.Jobs==0,"Switch to local Qwen resets pending jobs and updates the toolbar");
        await WaitDemo("""
            !document.querySelector('[data-previous]') && document.querySelectorAll('[data-banyi-line=ok]').length===4 &&
            [...document.querySelectorAll('[data-banyi-line=ok]')].every(n=>/[\u3400-\u9fff]/.test(n.shadowRoot.querySelector('.line').lastChild.textContent))
            ""","Qwen retranslated four original bubbles in place using Chinese",120);
        Check(translator.Device is "cpu" or "gpu" && cloud.Book.Total==0 && cloud.Book.InFlight==0,
            "Real local Qwen inference, zero paid requests");
        await CaptureAsync("preview-qwen");
        cloud.Save(Provider.Flash,Tone.Natural,1,VerificationTransport.Key,false,false);
        Check(!demo.CloudMode && cloud.Offline==LocalModel.Qwen && EngineLabel.Text.Contains("Qwen"),
            "Even with DeepSeek selected, the sample uses the last offline model");
    }

    // Run via --self-test. All interactive checks run against a separate in-memory example.
    // The two web checks examine only public login form selectors in a new private profile.
    private async Task VerifyAsync()
    {
        Directory.CreateDirectory(Checks);
        File.WriteAllText(Path.Combine(Checks,"results.txt"),"");
        clock.Start();
        int exitCode=0;
        try
        {
            Check(ReaderTab.Official("https://web.telegram.org/k/#123") &&
                ReaderTab.Official("https://web.telegram.org/a/") &&
                !ReaderTab.Official("https://web.telegram.org.test/k/") &&
                !ReaderTab.Official("https://example.org@web.telegram.org/k/") &&
                !ReaderTab.Official("https://web.telegram.org:8888/k/") &&
                !ReaderTab.Official("http://web.telegram.org/k/") &&
                !ReaderTab.Official("https://web.telegram.org/other"),"Web origin restrictions");
            var sample=string.Concat(Enumerable.Repeat("Hello 🌍！日本語で会話する。 This is a longer sentence. ",180));
            var parts=LocalTranslator.Split(sample).ToArray();
            Check(parts.All(x=>x.Text.Length>0 && Encoding.UTF8.GetByteCount(x.Text)<=820 && !x.Text.Contains('�'))
                && string.Concat(parts.Select(x=>x.Text.Replace(" ","")))==sample.Replace(" ",""),"Long post / UTF-8 split integrity");
            await CheckBillingAsync();
            await CheckEngineWindowAsync();
            if(Environment.GetCommandLineArgs().Contains("--billing-only")) { Record("SUCCESS"); return; }
            Check(translator.Model.Installed,"Local model available for inference tests");
            await ShowTabAsync(true);
            Record("sample view initialized");
            await UntilAsync(()=>demo!.Ready || demo.Error!=null,15,"sample navigation");
            Check(demo!.Ready,"WebView sample + injection "+demo.Error);
            var s=demo.Core;
            await WaitDemo("document.querySelectorAll('[data-banyi-line=ok]').length===4","Four translated messages, original Chinese skipped",80);
            await Task.Delay(200);
            Record("sample active: "+StatusText.Text+" | "+DeviceInfo.Text);
            await CaptureAsync("preview");
            await CheckQwenAsync();
            await CheckCloudReaderAsync();
            await WaitDemo("[...document.querySelectorAll('[data-banyi-line]')].every(n=>/[\\u3400-\\u9fff]/.test(n.shadowRoot.querySelector('.line').lastChild.textContent))",
                "Simplified Chinese translation output");
            await WaitDemo("![...document.querySelectorAll('.message')].some(n=>n.textContent.includes('译')) && !document.querySelector('.is-out [data-banyi-line]')",
                "Source text is unchanged");
            await s.ExecuteScriptAsync("document.querySelector('#simulate').click()");
            await WaitDemo("document.querySelectorAll('[data-banyi-line=ok]').length===5","Automatic translation of new messages");
            await s.ExecuteScriptAsync("document.querySelector('.bubble:last-child .source').textContent='The flight was cancelled.'");
            await WaitDemo("document.querySelector('.bubble:last-child [data-banyi-line]')?.shadowRoot.textContent.includes('取消')","Edited message replaced");
            await s.ExecuteScriptAsync("document.querySelector('.bubble:last-child .source').textContent='已经取消了。'");
            await WaitDemo("!document.querySelector('.bubble:last-child [data-banyi-line]')","Recycled bubble clears old output");
            await s.ExecuteScriptAsync("""
              (()=>{const n=document.querySelector('.bubble:last-child .message');
              n.innerHTML='<span class="source">https://example.com</span><span class="time">9:31 AM</span><code>print(0)</code><span class="reply">Quote only</span><span class="spoiler-text">Unknown content</span>';
              document.querySelector('textarea').value='This is a draft.';
              document.querySelector('#simulate').click();})();
              """);
            await WaitDemo("document.querySelector('.bubble:last-child [data-banyi-line=ok]') && !document.querySelector('[data-mid=\"6\"] [data-banyi-line]') && !document.querySelector('textarea [data-banyi-line]')",
                "No translation of links, metadata, quotes, spoilers, code, or draft");
            Large.IsChecked=true; ChangePreferences(this,new RoutedEventArgs());
            await WaitDemo("!!document.querySelector('.bubble:last-child [data-banyi-line]')?.shadowRoot.querySelector('.big')","Large translation font");
            OnSwitch.IsChecked=false; ChangePreferences(this,new RoutedEventArgs());
            await WaitDemo("document.querySelectorAll('[data-banyi-line]').length===0","Pause removes all translations");
            Check(translator.Device=="idle","Pause releases model");
            Large.IsChecked=false; OnSwitch.IsChecked=true; ChangePreferences(this,new RoutedEventArgs());
            await WaitDemo("document.querySelectorAll('[data-banyi-line=ok]').length===5","Resume rescans chat",45);
            await s.ExecuteScriptAsync("""
              (()=>{const list=document.querySelector('.bubbles-inner');
              for (let i=0;i<38;i++) {const item=document.querySelector('.bubble').cloneNode(true);
                item.querySelectorAll('[data-banyi-line]').forEach(x=>x.remove());
                item.dataset.mid=String(100+i);item.querySelector('.source').textContent='Meet at platform '+(100+i)+' tomorrow.';
                list.prepend(item);}
              document.querySelector('.bubbles').scrollTop=0;})();
              """);
            await WaitDemo("!!document.querySelector('[data-mid=\"137\"] [data-banyi-line=ok]')","Scroll to older history",35);
            await s.ExecuteScriptAsync("document.querySelector('.bubbles').scrollTop=1000000");
            await WaitDemo("document.querySelector('.bubbles').scrollTop>1000 && !!document.querySelector('.bubble:last-child [data-banyi-line=ok]')","Scroll to latest");
            await s.ExecuteScriptAsync("""
              (()=>{ const list=document.querySelector('.bubbles-inner');list.innerHTML='<div class="Message" data-message-id="11" data-testid="message"><div class="content-inner"><div class="text-content clearfix">Please close the door.<span class="MessageMeta">2:41 PM</span></div></div></div>';
              const n=list.querySelector('.text-content');
              setTimeout(()=>{n.textContent='The bus has arrived.';},90);})();
              """);
            await WaitDemo("document.querySelector('.text-content [data-banyi-line=ok]')?.shadowRoot.textContent.includes('到')","Web A structure and delayed results");
            await Task.Delay(1000);
            await WaitDemo("document.querySelectorAll('[data-banyi-line]').length===1 && !document.querySelector('[data-banyi-line]').shadowRoot.textContent.includes('关门')","No stale translation across chat switch");
            await s.ExecuteScriptAsync("""
              (()=>{
                const box=document.querySelector('.bubbles-inner'), msg=box.querySelector('.text-content');
                msg.textContent='The park opens at 7 in the morning and closes at sunset. Bring enough drinking water and wear comfortable shoes. '
                +'Walk along the marked path for about two kilometers and then turn right. The trail ends at a small wooden bridge. '
                +'It was repaired last summer, so crossing it is much easier now. In the afternoon we will meet the forest ranger and learn about the local birds. '
                +'Please keep quiet during this part of the tour so that everyone can hear the guide. You may take pictures without flash. '
                +'Do not leave anything in the forest. The group leader will bring an extra bag for rubbish. There is a small cafe near the exit if you need a rest. '
                +'If it rains tomorrow, we will visit the museum instead and walk through the park next weekend. '
                +'After the tour, please return your audio guide to the counter on the left of the main entrance. '
                +'The password for the event is 73926.';
              })()
              """);
            await WaitDemo("document.querySelector('.text-content [data-banyi-line=ok]')?.shadowRoot.textContent.includes('73926')",
                "Long message translated through final number",65);
            await s.ExecuteScriptAsync("""
              (()=>{
                const msg=document.querySelector('.text-content');
                msg.innerHTML='<span>早上好</span><span class="MessageMeta">AM</span>';
                const entry=document.querySelector('textarea');
                entry.value='Do you know where the nearest bus stop is?';entry.dispatchEvent(new Event('input'));
                document.querySelector('form').requestSubmit();
              })()
              """);
            await WaitDemo("document.querySelector('.bubble:last-child [data-banyi-line=ok]')?.shadowRoot.textContent.includes('站') && !document.querySelector('.text-content [data-banyi-line]')",
                "Offline input translation and mixed metadata");
            await s.ExecuteScriptAsync("""
              document.querySelector('.bubble:last-child .source').textContent='The server maintenance starts at 17:00 PST on Friday.';
              """);
            await WaitDemo("document.querySelector('.bubble:last-child [data-banyi-line=ok]')?.shadowRoot.querySelector('.line').textContent.includes('PST')",
                "Time zone shown verbatim even when the model localizes it");
            await s.ExecuteScriptAsync("""
              document.querySelector('.bubble:last-child .source').textContent='Please email alice@example.org and mention @alex.';
              """);
            await WaitDemo("((v)=>v && ((v.includes('alice@example.org') && v.includes('@alex')) || v.includes('核对原文')))(document.querySelector('.bubble:last-child [data-banyi-line=ok]')?.shadowRoot.querySelector('.line').textContent)",
                "Email address and username preservation or warning");
            var originalWidth=Width;
            Width=735;
            await Task.Delay(350);
            Check(!StateBox.IsVisible && SampleButton.IsVisible && OnSwitch.IsVisible,"Compact toolbar");
            await CaptureAsync("narrow");
            Width=originalWidth;
            await Task.Delay(350);

            await VerifyStylesAsync();
            if (!Environment.GetCommandLineArgs().Contains("--local-only"))
            {
                foreach (var target in new[]{"k","a"})
                {
                    version=target;
                    await ShowTabAsync(false,true);
                    await UntilAsync(()=>main!.Ready||main.Error!=null,65,"Web "+target);
                    Check(main!.Ready && ReaderTab.Official(main.Core.Source),"Official Web "+target+" loaded + reader installed. "+main.Error);
                    bool login=false;
                    for (var i=0;i<75;i++)
                    {
                        var ok=await main.Core.ExecuteScriptAsync("""
                          Boolean(document.querySelector('input[type="tel"],.auth-pages,.auth-form,.auth-qr-form,.auth-pages__wrap,#auth-qr-form,.page-signQR,.qr-container,.qr-code,.auth-qr-code,.auth-form-inner') ||
                          /QR code|Log in to Telegram|QR Code|二维码|Telegram 登录|phone number|扫码登录|登录 Telegram/i.test(document.body.innerText))
                          """);
                        if (ok=="true") { login=true; break; }
                        await Task.Delay(350);
                    }
                    Check(login,"Web "+target+" public login page rendered");
                    Check(main.Jobs==0 && main.Seen==0,"Web "+target+" login fields ignored");
                }
            }
            Record("SUCCESS");
        }
        catch(Exception e)
        {
            Record("FAIL "+e.GetType().Name+" "+e.Message+" "+e.StackTrace);
            exitCode=1;
        }
        finally
        {
            Application.Current.Shutdown(exitCode);
        }
    }
}
