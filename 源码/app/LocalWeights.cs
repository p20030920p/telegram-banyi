using System.IO;
using System.Security.Cryptography;

namespace Banyi;

internal enum LocalModel { HY, Qwen }

internal sealed record LocalWeights(LocalModel Kind,string Name,string FileName,long Bytes,string Sha256)
{
    internal static readonly LocalWeights HY=new(LocalModel.HY,"HY-MT1.5-1.8B",
        "HY-MT1.5-1.8B-Q6_K.gguf",1474785216L,
        "c3819200ab9a79cb29b9a05ce8920e2eb01ae7ce520094fc5b57356494f3c641");
    internal static readonly LocalWeights Qwen=new(LocalModel.Qwen,"Qwen3-4B-Instruct-2507",
        "Qwen3-4B-Instruct-2507-Q4_K_M.gguf",2497281120L,
        "3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597");
    internal static LocalWeights For(LocalModel kind)=>kind==LocalModel.Qwen?Qwen:HY;
    internal static string Folder=>Path.Combine(LocalTranslator.Root,"runtime","models");
    internal string Location=>Path.Combine(Folder,FileName);
    internal bool Installed
    {
        get
        {
            try { var file=new FileInfo(Location); return file.Exists && file.Length==Bytes; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    // Only fall back to another installed local model. Preserve the saved choice
    // if neither file is present so the UI can offer the correct import.
    internal static LocalWeights Resolve(LocalModel kind)
    {
        var requested=For(kind);
        var other=kind==LocalModel.HY?Qwen:HY;
        return !requested.Installed && other.Installed?other:requested;
    }

    // Read, hash and copy in one pass on a background thread. A cancelled,
    // interrupted or incorrect file must never become the worker's input.
    internal Task ImportAsync(string path,IProgress<int> progress,CancellationToken cancel)=>Task.Run(()=>
    {
        using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.SequentialScan);
        if (source.Length!=Bytes) throw new TranslationIssue($"文件大小不符，请选择 {FileName}。");
        Directory.CreateDirectory(Folder);
        if (File.Exists(Location))
            throw new TranslationIssue("模型目录已有同名文件。如需更换，请先将它移出目录。");
        var drive=new DriveInfo(Path.GetPathRoot(Folder)!);
        if (drive.AvailableFreeSpace<Bytes)
            throw new TranslationIssue($"安装盘空间不足。请至少留出 {Bytes/1e9:0.00} GB 再导入。");
        var temp=Location+"."+Guid.NewGuid().ToString("N")+".part";
        try
        {
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                var buffer=new byte[1024*1024];
                int percent=0;
                while (true)
                {
                    cancel.ThrowIfCancellationRequested();
                    int read=source.Read(buffer);
                    if (read==0) break;
                    hash.AppendData(buffer,0,read);
                    output.Write(buffer,0,read);
                    int next=(int)(output.Position*100/Bytes);
                    if (next>percent) progress.Report(percent=next);
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new TranslationIssue("SHA-256 校验失败，未导入。请重新获取完整的模型文件。");
                output.Flush(true);
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(temp,Location);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
    },cancel);
}
