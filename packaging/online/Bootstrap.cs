// Builds the pinned Windows installer from the native program payload in this
// resource and the unchanged publisher model. No API keys or account state.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("伴译 · Windows 联网安装程序")]
[assembly: AssemblyProduct("伴译")]
[assembly: AssemblyCompany("Banyi")]
[assembly: AssemblyDescription("从本机模型文件或官方下载的模型还原 Windows 安装包")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace BanyiInstaller
{
    internal static class Package
    {
        internal const string ModelName = "HY-MT1.5-1.8B-Q6_K.gguf";
        internal const string SetupName = "Banyi-1.1.0-win-x64.msi";
        internal const string ModelUrl = "https://huggingface.co/tencent/HY-MT1.5-1.8B-GGUF/resolve/265b2e615a7dc9b06c435dc878829ad99a512ba2/HY-MT1.5-1.8B-Q6_K.gguf";
        internal const string ModelDigest = "c3819200ab9a79cb29b9a05ce8920e2eb01ae7ce520094fc5b57356494f3c641";
        internal const string SetupDigest = "4b78bda4bc731fc957b6418032ecf2509570fe023fac8d02b4652ce9d8d52cb1";
        internal const long ModelBytes = 1474785216L;
        internal const long SetupBytes = 1550688256L;
        private const int BufferBytes = 262144;

        private static string Hex(byte[] hash)
        {
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        private static void AssertBytes(bool test)
        {
            if (!test) throw new InvalidDataException("安装资源不完整，请重新下载伴译安装程序。");
        }

        private static void Verify(Stream source, long length, string expected, string label, string error, Action<string,long,long> progress, CancellationToken ct)
        {
            if (source.Length != length) throw new InvalidDataException(error);
            using (var sha = SHA256.Create())
            {
                var buffer = new byte[BufferBytes];
                source.Position = 0;
                for (;;)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = source.Read(buffer, 0, buffer.Length);
                    if (n == 0) break;
                    sha.TransformBlock(buffer, 0, n, buffer, 0);
                    progress(label, source.Position, length);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                if (source.Position != length || Hex(sha.Hash) != expected) throw new InvalidDataException(error);
                source.Position = 0;
            }
        }

        internal static void VerifySetup(Stream source, Action<string,long,long> progress, CancellationToken ct)
        {
            Verify(source, SetupBytes, SetupDigest, "核对安装包", "安装包校验失败。请重新获取原始文件。", progress, ct);
        }

        private static void CopyBytes(Stream source, Stream target, byte[] buffer, int count, CancellationToken ct)
        {
            while (count > 0)
            {
                ct.ThrowIfCancellationRequested();
                int got = source.Read(buffer, 0, Math.Min(count, buffer.Length));
                AssertBytes(got > 0);
                target.Write(buffer, 0, got);
                count -= got;
            }
        }

        internal static void Restore(string model, Stream output, Action<string,long,long> progress, CancellationToken ct)
        {
            using (var input = new FileStream(model, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes))
            {
                Verify(input, ModelBytes, ModelDigest, "核对模型文件",
                    "文件不匹配，请选用原始的 " + ModelName + "。如使用官方下载，请重新下载。", progress, ct);
                using (Stream embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream("InstallerData"))
                using (var source = new GZipStream(embedded, CompressionMode.Decompress))
                using (var reader = new BinaryReader(source))
                using (var sha = SHA256.Create())
                using (var target = new CryptoStream(output, sha, CryptoStreamMode.Write, true))
                {
                    AssertBytes(Encoding.ASCII.GetString(reader.ReadBytes(8)) == "BANYI01\0");
                    var buffer = new byte[BufferBytes];
                    long written = 0, modelWritten = 0;
                    for (;;)
                    {
                        ct.ThrowIfCancellationRequested();
                        int literal = reader.ReadInt32();
                        int offset = reader.ReadInt32();
                        int count = reader.ReadInt32();
                        AssertBytes(literal >= 0 && offset >= 0 && count >= 0 && (long)offset+count <= ModelBytes);
                        AssertBytes(written + literal + count <= SetupBytes);
                        CopyBytes(source, target, buffer, literal, ct);
                        written += literal;
                        if (count == 0) break;
                        if (input.Position != offset) input.Position = offset;
                        CopyBytes(input, target, buffer, count, ct);
                        modelWritten += count;
                        written += count;
                        progress("还原安装包", written, SetupBytes);
                    }
                    target.FlushFinalBlock();
                    AssertBytes(written == SetupBytes && modelWritten == ModelBytes && source.ReadByte() < 0 && Hex(sha.Hash) == SetupDigest);
                }
            }
        }

        private static bool AllowedSource(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
                return false;
            string host = uri.IdnHost.ToLowerInvariant();
            return host == "huggingface.co" || host.EndsWith(".huggingface.co", StringComparison.Ordinal)
                || host == "hf.co" || host.EndsWith(".hf.co", StringComparison.Ordinal);
        }

        // No browser profile, API token or custom TLS validation. Refuse non-HTTPS and third-party redirects.
        private static void FetchRange(Stream destination, Action<string,long,long> progress, CancellationToken ct)
        {
            var uri = new Uri(ModelUrl);
            long begin = destination.Length;
            long end = Math.Min(begin + 64L*1024*1024, ModelBytes)-1;
            for (int redirects = 0; redirects < 8; redirects++)
            {
                if (!AllowedSource(uri)) throw new InvalidDataException("模型下载跳转地址发生变化，请改用本机模型文件。");
                ct.ThrowIfCancellationRequested();
                var req = (HttpWebRequest)WebRequest.Create(uri);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.Credentials = null;
                req.Timeout = 35000;
                req.ReadWriteTimeout = 45000;
                req.UserAgent = "BanyiSetup/1.1.0 (Windows)";
                req.AddRange(begin, end);
                using (ct.Register(req.Abort))
                using (var response = (HttpWebResponse)req.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                    {
                        string location = response.Headers[HttpResponseHeader.Location];
                        if (String.IsNullOrEmpty(location)) throw new WebException();
                        uri = new Uri(uri, location);
                        continue;
                    }
                    if (status == 206)
                    {
                        string range = response.Headers[HttpResponseHeader.ContentRange];
                        string expected = String.Format(CultureInfo.InvariantCulture, "bytes {0}-{1}/{2}", begin, end, ModelBytes);
                        if (!String.Equals(range, expected, StringComparison.OrdinalIgnoreCase)) throw new WebException();
                    }
                    else if (status == 200 && response.ContentLength == ModelBytes)
                    {
                        destination.SetLength(0);
                        begin = 0;
                        end = ModelBytes-1;
                    }
                    else throw new WebException();

                    destination.Position = begin;
                    using (var data = response.GetResponseStream())
                    {
                        var buffer = new byte[BufferBytes];
                        while (destination.Position <= end)
                        {
                            ct.ThrowIfCancellationRequested();
                            int n = data.Read(buffer, 0, (int)Math.Min(buffer.Length, 1+end-destination.Position));
                            if (n == 0) throw new WebException();
                            destination.Write(buffer, 0, n);
                            progress("下载本机模型",destination.Position,ModelBytes);
                        }
                    }
                    return;
                }
            }
            throw new WebException();
        }

        internal static void Download(string path, Action<string,long,long> progress, CancellationToken ct)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, BufferBytes))
            {
                if (file.Length > ModelBytes) throw new InvalidDataException("临时文件异常，请改用本机模型文件。");
                int attempts = 0;
                while (file.Length < ModelBytes)
                {
                    ct.ThrowIfCancellationRequested();
                    progress("下载本机模型",file.Length,ModelBytes);
                    try { FetchRange(file,progress,ct); attempts = 0; }
                    catch (WebException)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (++attempts > 3) throw;
                        progress("网络中断，正在重试",file.Length,ModelBytes);
                        ct.WaitHandle.WaitOne(1500 * attempts);
                    }
                }
                file.Flush(true);
            }
        }

        // Offline tests only. No network, no profile access and no execution of the resulting file.
        internal static int Test(string[] args)
        {
            if ((args.Length != 2 && args.Length != 3) || args[0] != "--self-test") return 2;
            try
            {
                Action<string,long,long> quiet = delegate { };
                if (args.Length == 2) Restore(args[1],Stream.Null,quiet,CancellationToken.None);
                else
                {
                    if (!args[2].EndsWith(".msi",StringComparison.OrdinalIgnoreCase)) return 2;
                    using (var output = new FileStream(args[2],FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferBytes))
                    {
                        Restore(args[1],output,quiet,CancellationToken.None);
                        output.Flush(true);
                        VerifySetup(output,quiet,CancellationToken.None);
                    }
                }
                return 0;
            }
            catch (InvalidDataException) { return 3; }
            catch (IOException) { return 4; }
            catch (Exception) { return 5; }
        }
    }
}
