using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace Banyi;

/// <summary>Called only on the UI dispatcher. I/O is asynchronous and the worker never opens a listener.</summary>
internal sealed class LocalTranslator : IDisposable
{
    private readonly Dictionary<uint,TaskCompletionSource<string>> pending = new();
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly SemaphoreSlim capacity = new(5,5);
    private readonly SemaphoreSlim writer = new(1,1);
    private DateTime used = DateTime.UtcNow;
    private Process? process;
    private Task? startTask;
    private int epoch;
    private uint next;
    private bool disposed;
    private DateTime retryAt;
    public string Device { get; private set; } = "idle";
    public event Action? Changed;
    public static string Root => AppContext.BaseDirectory;
    public static string Worker => Path.Combine(Root,"runtime","engine","Banyi.Worker.exe");
    public LocalWeights Model { get; private set; }=LocalWeights.HY;
    public void Select(LocalWeights model)
    {
        if (Model==model) return;
        Stop();
        Model=model;
        Changed?.Invoke();
    }

    public LocalTranslator()
    {
        idle.Tick += (_,_) => {
            if (process!=null && pending.Count==0 && startTask==null && DateTime.UtcNow-used>TimeSpan.FromMinutes(6))
                Stop();
        };
        idle.Start();
    }

    private void SetState(string state)
    {
        if (Device==state) return;
        Device=state;
        Changed?.Invoke();
    }

    // Bound by the native token budget in bytes, not UTF-16 units. Prefer paragraph,
    // sentence and word boundaries over splitting a long post at a fixed character count.
    internal static IEnumerable<(string Text,string Separator)> Split(string text)
    {
        int pos=0;
        while (pos<text.Length)
        {
            int end=pos, usedBytes=0, paragraph=-1, sentence=-1, word=-1;
            while (end<text.Length)
            {
                if (!Rune.TryGetRuneAt(text,end,out Rune rune)) rune=Rune.ReplacementChar;
                if (usedBytes+rune.Utf8SequenceLength>820) break;
                usedBytes+=rune.Utf8SequenceLength;
                end+=rune.Utf16SequenceLength;
                if (usedBytes<300) continue;
                if (rune.Value=='\n') paragraph=end;
                if (rune.Value is '。' or '！' or '？' or '!' or '?' or '؛' or '؟'
                    || (rune.Value=='.' && end<text.Length && char.IsWhiteSpace(text[end]))) sentence=end;
                if (Rune.IsWhiteSpace(rune)) word=end;
            }
            if (end<text.Length)
                end=paragraph>pos?paragraph:sentence>pos?sentence:word>pos?word:end;
            while (end<text.Length && char.IsWhiteSpace(text[end])) end++;
            string raw=text[pos..end];
            pos=end;
            string value=raw.Trim();
            if (value.Length>0)
                yield return (value, pos>=text.Length?"":raw.EndsWith("\n\n",StringComparison.Ordinal)?"\n\n":
                    raw.AsSpan(value.Length).Contains('\n')?"\n":"");
        }
    }

    public async Task<string> TranslateAsync(string text, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length>65536) throw new ArgumentException();
        int started=epoch;
        StringBuilder result = new();
        foreach (var (chunk, separator) in Split(text))
        {
            token.ThrowIfCancellationRequested();
            await capacity.WaitAsync(token);
            try
            {
                if (started!=epoch) throw new OperationCanceledException();
                used=DateTime.UtcNow;
                await EnsureReadyAsync().WaitAsync(token);
                token.ThrowIfCancellationRequested();
                if (started!=epoch) throw new OperationCanceledException();
                var proc=process ?? throw new IOException();
                uint id=++next;
                if (id==0) id=++next;
                var tcs=NewSignal();
                pending.Add(id,tcs);
                try
                {
                    await WriteAsync(proc,id,Encoding.UTF8.GetBytes(chunk));
                    var s=await tcs.Task.WaitAsync(TimeSpan.FromSeconds(95),token);
                    if (string.IsNullOrWhiteSpace(s)) throw new InvalidDataException();
                    result.Append(s.Trim()).Append(separator);
                }
                finally
                {
                    if (pending.Remove(id) && process==proc)
                    {
                        try { await WriteAsync(proc,id,Array.Empty<byte>()); }
                        catch { if (process==proc) CloseWorker(); }
                    }
                }
            }
            finally
            {
                used=DateTime.UtcNow;
                capacity.Release();
            }
        }
        return result.ToString().Trim();
    }

    private static TaskCompletionSource<string> NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task WriteAsync(Process proc,uint id,byte[] data)
    {
        byte[] frame=new byte[data.Length+8];
        BinaryPrimitives.WriteUInt32LittleEndian(frame,id);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4),(uint)data.Length);
        data.CopyTo(frame,8);
        await writer.WaitAsync();
        try
        {
            if (process!=proc) throw new IOException();
            await proc.StandardInput.BaseStream.WriteAsync(frame);
            await proc.StandardInput.BaseStream.FlushAsync();
        }
        finally { writer.Release(); }
    }

    private async Task ReceiveAsync(Process proc,TaskCompletionSource<string> ready)
    {
        try
        {
            var pipe=proc.StandardOutput.BaseStream;
            var header=new byte[8];
            while (proc==process)
            {
                await pipe.ReadExactlyAsync(header);
                uint id=BinaryPrimitives.ReadUInt32LittleEndian(header);
                int n=BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
                if (n<0 || n>16384) throw new InvalidDataException();
                byte[] data=new byte[n];
                if (n>0) await pipe.ReadExactlyAsync(data);
                if (process!=proc) return;
                string translated=Encoding.UTF8.GetString(data);
                if (id==0 && translated is "cpu" or "gpu") ready.TrySetResult(translated);
                else if (pending.Remove(id,out var signal)) signal.TrySetResult(translated);
            }
        }
        catch (Exception)
        {
            ready.TrySetException(new IOException("引擎连接已关闭"));
            if (process==proc)
            {
                CloseWorker();
                if (startTask==null) SetState("error");
            }
        }
    }

    public void AllowRetry() => retryAt=DateTime.MinValue;
    private Task EnsureReadyAsync()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if (startTask!=null) return startTask;
        if (process!=null && Device is "gpu" or "cpu") return Task.CompletedTask;
        if (DateTime.UtcNow<retryAt) throw new IOException();
        return startTask=StartAsync(epoch);
    }

    private async Task StartAsync(int currentEpoch)
    {
        await Task.Yield();
        try
        {
            if (currentEpoch!=epoch) throw new OperationCanceledException();
            SetState("loading");
            if (!File.Exists(Worker) || !Model.Installed)
                throw new FileNotFoundException();
            for (int attempt=0;attempt<2;attempt++)
            {
                if (currentEpoch!=epoch) throw new OperationCanceledException();
                var info=new ProcessStartInfo(Worker) {
                    WorkingDirectory=Path.GetDirectoryName(Worker)!,
                    UseShellExecute=false, CreateNoWindow=true,
                    RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
                    StandardInputEncoding=new UTF8Encoding(false)
                };
                if (Model.Kind==LocalModel.Qwen) info.ArgumentList.Add("--qwen");
                if (attempt==1) info.ArgumentList.Add("--cpu");
                info.Environment.Remove("GGML_BACKEND_PATH");
                try
                {
                    var proc=process=Process.Start(info) ?? throw new IOException();
                    proc.BeginErrorReadLine(); // Drain diagnostics, never write prompt or output logs.
                    var ready=NewSignal();
                    _=ReceiveAsync(proc,ready);
                    string device=await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));
                    if (currentEpoch!=epoch) throw new OperationCanceledException();
                    if (proc!=process) throw new IOException();
                    SetState(device);
                    return;
                }
                catch when (currentEpoch==epoch && attempt==0) { CloseWorker(); }
            }
        }
        catch
        {
            if (currentEpoch==epoch)
            {
                CloseWorker(); SetState("error"); retryAt=DateTime.UtcNow.AddSeconds(20);
            }
            throw;
        }
        finally { if (currentEpoch==epoch) startTask=null; }
    }

    private void CloseWorker()
    {
        var proc=process; process=null;
        foreach (var item in pending.Values) item.TrySetException(new IOException());
        pending.Clear();
        if (proc==null) return;
        try { proc.StandardInput.Close(); } catch {}
        try { if (!proc.HasExited) proc.Kill(); } catch {}
        proc.Dispose();
    }

    public void Stop()
    {
        ++epoch; startTask=null; CloseWorker(); AllowRetry(); SetState("idle");
    }

    public void Dispose() { disposed=true; idle.Stop(); Stop(); }
}
