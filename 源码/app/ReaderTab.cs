using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Banyi;

internal sealed class ReaderTab(bool sample, LocalTranslator translator,DeepSeekService cloud) : IDisposable
{
    private static string Resource(string name)
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Banyi.Web."+name)
                         ?? throw new FileNotFoundException(name);
        using var reader=new StreamReader(stream,Encoding.UTF8);
        return reader.ReadToEnd();
    }
    private static readonly string Script=Resource("reader.js");
    private static readonly string Demo=Resource("sample.html");
    private const string DemoUrl="https://sample.banyi.invalid/";
    private readonly Dictionary<int,CancellationTokenSource> tasks=new();
    private bool disposed,enabled=true,large,selected;
    private bool sampleTest, minimized;
    private string session="";
    private string route=Guid.NewGuid().ToString("N");
    internal bool SimulateCloud {get;set;}
    public bool CloudMode=>cloud.Online && (!sample || (sampleTest && cloud.Simulated && SimulateCloud));
    public bool CloudSuspended=>minimized && CloudMode;
    private ulong navigation;
    public bool Sample => sample;
    public bool Initialized {get;private set;}
    public bool Ready {get;private set;}
    public bool Loading {get;private set;}=true;
    public string? Error {get;private set;}
    public string Version {get;private set;}="k";
    public int Seen {get;private set;}
    public int Waiting {get;private set;}
    public int Failed {get;private set;}
    public int Jobs => tasks.Count;
    public WebView2 View {get;}=new();
    public CoreWebView2 Core => View.CoreWebView2;
    public event Action<ReaderTab>? Changed;

    // Never dispatch a bridge message to a frame, a new window, another site or another document.
    internal static bool Official(string? address)
    {
        if (!Uri.TryCreate(address,UriKind.Absolute,out var uri) || uri.Scheme!=Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.UserInfo.Length!=0 || uri.IdnHost!="web.telegram.org") return false;
        string path=uri.AbsolutePath;
        return path=="/k" || path=="/a" || path.StartsWith("/k/",StringComparison.Ordinal)
            || path.StartsWith("/a/",StringComparison.Ordinal);
    }
    private bool Accept(string? address) => sample ? address==DemoUrl : Official(address);
    private bool Trusted => !disposed && Initialized && Accept(Core.Source);
    private void Notify() { if (!disposed) Changed?.Invoke(this); }
    private void CancelPending()
    {
        foreach (var pending in tasks.Values.ToArray()) pending.Cancel();
        tasks.Clear();
        Waiting=Seen=Failed=0;
    }
    private void Clear()
    {
        session=""; Ready=false; Error=null;
        CancelPending();
    }

    internal async Task InitializeAsync(CoreWebView2Environment env,bool privateTest)
    {
        sampleTest=sample && privateTest;
        var controller=env.CreateCoreWebView2ControllerOptions();
        controller.IsInPrivateModeEnabled=privateTest || sample;
        if (sample) controller.ProfileName="BanyiSample";
        await View.EnsureCoreWebView2Async(env,controller);
        if (disposed) return;
        var core=Core;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=true;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.IsBuiltInErrorPageEnabled=false;
        core.Settings.IsStatusBarEnabled=!sample;
        core.Settings.IsSwipeNavigationEnabled=false;
        core.Settings.AreBrowserAcceleratorKeysEnabled=false;
        if (sample)
        {
            // A fixed, non-resolving origin served from the assembly. No network fallback.
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested+=(_,e)=>{
                if (e.Request.Uri.StartsWith("data:",StringComparison.Ordinal)) return;
                bool page=e.Request.Uri==DemoUrl && e.ResourceContext==CoreWebView2WebResourceContext.Document;
                e.Response=env.CreateWebResourceResponse(
                    new MemoryStream(page?Encoding.UTF8.GetBytes(Demo):Array.Empty<byte>()),
                    page?200:404,page?"OK":"Not Found","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            };
        }
        core.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
        core.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if (!sample && e.IsUserInitiated) OpenExternal(e.Uri);
        };
        core.NavigationStarting+=(_,e)=>{
            if (!Accept(e.Uri))
            {
                e.Cancel=true;
                if (!sample && e.IsUserInitiated) OpenExternal(e.Uri);
                return;
            }
            navigation=e.NavigationId;
            Clear(); Loading=true;
            if (!sample) Version=new Uri(e.Uri).AbsolutePath.StartsWith("/a",StringComparison.Ordinal)?"a":"k";
            Notify();
        };
        core.NavigationCompleted+=async (_,e)=>{
            if (disposed || e.NavigationId!=navigation) return;
            if (!e.IsSuccess || !Trusted)
            {
                Loading=false;
                Error=sample?"试译页面加载失败，请重试。":
                      "无法连接 web.telegram.org。请检查系统网络或代理设置，也可以切换网页版本。";
                Notify(); return;
            }
            await AttachAsync(e.NavigationId);
        };
        core.ProcessFailed+=(_,e)=>{
            if (disposed || e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
            Clear(); Loading=false; Error="网页进程已停止。请点击重新连接。"; Notify();
        };
        core.WebMessageReceived+=OnMessage;
        Initialized=true;
    }
    private static void OpenExternal(string? value)
    {
        if (!Uri.TryCreate(value,UriKind.Absolute,out var uri) ||
            uri.Scheme is not ("https" or "http") || string.IsNullOrEmpty(uri.Host) ||
            uri.UserInfo.Length>0) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true}); }
        catch { /* Optional external link. No fallback to arbitrary schemes or commands. */ }
    }

    public void Navigate(string version)
    {
        if (disposed || !Initialized) return;
        Clear(); Loading=true;
        try
        {
            if (sample) Core.Navigate(DemoUrl);
            else Core.Navigate(version=="a"?"https://web.telegram.org/a/":"https://web.telegram.org/k/");
        }
        catch { Loading=false; Error="无法打开页面。请重新连接。"; }
        Notify();
    }

    private async Task AttachAsync(ulong id)
    {
        if (disposed || !Trusted) return;
        Clear();
        string nonce=session=Guid.NewGuid().ToString("N");
        try
        {
            var config=JsonSerializer.Serialize(new {session, route, cloud=CloudMode, paused=CloudSuspended, sample, sampleTest, enabled=enabled&&selected, large});
            var ok=await Core.ExecuteScriptAsync(Script.Replace("__BANYI_CONFIG__",config,StringComparison.Ordinal));
            if (disposed || navigation!=id || session!=nonce) return;
            Ready=ok=="true" && Trusted;
            if (!Ready) Error="未能启用气泡翻译。请刷新页面或切换网页版本。";
        }
        catch
        {
            if (disposed || navigation!=id || session!=nonce) return;
            Error="网页加载时出现问题。请重新连接。";
        }
        Loading=false;
        if (Ready) Preferences(selected,enabled,large);
        Notify();
    }

    public void Preferences(bool visible,bool translate,bool big)
    {
        bool changed=selected!=visible || enabled!=translate || large!=big;
        selected=visible; enabled=translate; large=big;
        if (changed && (!selected || !enabled)) CancelPending();
        if (Ready) Post(new {session,route,cloud=CloudMode,paused=CloudSuspended,type="preferences",enabled=enabled&&selected,large});
    }
    public void SetMinimized(bool value)
    {
        if (value==minimized || disposed) return;
        minimized=value;
        if (!CloudMode) return;
        if (minimized) CancelPending();
        Preferences(selected,enabled,large);
    }
    public void ResetEngine()
    {
        route=Guid.NewGuid().ToString("N");
        CancelPending();
        Preferences(selected,enabled,large);
    }
    public void RetryFailed()
    {
        if (Ready) Post(new {session,type="retry"});
    }
    public void Retry()
    {
        translator.AllowRetry();
        if (!Ready || !Trusted) return;
        if (CloudMode) { cloud.AllowRetry(); RetryFailed(); return; }
        CancelPending();
        Post(new {session,route,cloud=CloudMode,type="preferences",enabled=false,large});
        Post(new {session,route,cloud=CloudMode,type="preferences",enabled=enabled&&selected,large});
    }

    private void Post(object message)
    {
        try
        {
            if (Trusted && Ready && session.Length>0)
                Core.PostWebMessageAsJson(JsonSerializer.Serialize(message));
        }
        catch (InvalidOperationException) { /* document closed */ }
        catch (System.Runtime.InteropServices.COMException) { /* process changed */ }
    }

    private static int Number(JsonElement obj,string key) =>
        obj.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.Number &&
        value.TryGetInt32(out int number) && number>0 ? number:0;
    private void OnMessage(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (disposed || !selected || !enabled || CloudSuspended || session.Length==0 || !Trusted || !Accept(e.Source)) return;
        try
        {
            var raw=e.WebMessageAsJson;
            if (raw.Length>420000) return;
            using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=4});
            var obj=doc.RootElement;
            if (obj.ValueKind!=JsonValueKind.Object || !obj.TryGetProperty("session",out var key) ||
                key.GetString()!=session || !obj.TryGetProperty("route",out var clientRoute) || clientRoute.GetString()!=route
                || !obj.TryGetProperty("type",out var kind)) return;
            int id=Number(obj,"id");
            switch (kind.GetString())
            {
                case "state":
                    Seen=Number(obj,"seen"); Waiting=Number(obj,"waiting"); Failed=Number(obj,"failures");
                    Notify(); break;
                case "translate" when id>0 && !tasks.ContainsKey(id) && tasks.Count<5:
                    if (!obj.TryGetProperty("text",out var val) || val.ValueKind!=JsonValueKind.String) break;
                    var s=val.GetString();
                    if (string.IsNullOrWhiteSpace(s) || s.Length>65536) break;
                    var cts=new CancellationTokenSource();
                    tasks.Add(id,cts);
                    _=TranslateAsync(id,s,session,cts);
                    break;
                case "cancel" when id>0:
                    if (tasks.Remove(id,out var pending)) pending.Cancel();
                    break;
                case "retry":
                    if (CloudMode) cloud.AllowRetry(); else translator.AllowRetry(); break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or FormatException) {}
    }

    private async Task TranslateAsync(int id,string source,string nonce,CancellationTokenSource cancellation)
    {
        string? output=null;
        string? error=null;
        var initialRoute=route;
        try
        {
            output=CloudMode ? await cloud.TranslateAsync(source,cancellation.Token) :
                await translator.TranslateAsync(source,cancellation.Token);
        }
        catch (OperationCanceledException) {}
        catch (TranslationIssue ex) { error=ex.Message; }
        catch (Exception) { /* A single bad line should not block other messages. */ }
        finally
        {
            if (!disposed && session==nonce && route==initialRoute && tasks.TryGetValue(id,out var current) && current==cancellation)
            {
                tasks.Remove(id);
                if (selected && enabled && !cancellation.IsCancellationRequested)
                    Post(new {session,route,type="result",id,value=output,error});
            }
            cancellation.Dispose();
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        Clear(); View.Dispose();
    }
}
