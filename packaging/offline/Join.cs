// Banyi 1.1.0 — offline SHA-256 verified reconstruction. Windows x64 / .NET Framework 4.8.
using System;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("伴译 · 离线安装包合并工具")]
[assembly: AssemblyProduct("伴译")]
[assembly: AssemblyCompany("Banyi")]
[assembly: AssemblyDescription("离线合并 8 个原始分卷并核对 MSI 文件，无需网络或账号。")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace BanyiJoin
{
    internal sealed class JoinError : Exception
    {
        internal readonly int ExitCode;
        internal JoinError(int code, string message) : base(message) { ExitCode=code; }
    }

    internal static class Offline
    {
        internal const string Name="Banyi-1.1.0-win-x64.msi";
        private const int BlockSize=262144;
        private const long PartSize=201326592L;
        private const long Total=1550688256L;
        private const string FullDigest="4b78bda4bc731fc957b6418032ecf2509570fe023fac8d02b4652ce9d8d52cb1";
        private static readonly string[] PartDigest={
            "2a96e712be65848ef045d4c5ad093b3b588be6f95d4951b08dc234a57e05d416",
            "e4d5de9fb2b0ae8c46efc1af698d3e8f6d8574ea3e12735d8ff4328b98d54360",
            "1da5fd660da445085f0a6858f9a533efb5cc05f3fe1d2183e1e909b953ff1f55",
            "05987b616f1906b6855ad5effdd12dbf3578f5466a29fb5643b9334b6823daae",
            "c4d84480067d4f38f17898598576fe8ccee228ca1e51c9622e3967f6191eb590",
            "fb634ac6ea2bad8dde060ae90d88efe46fa6cdc350cca29b3e3d5b9b3c96eaa8",
            "6c39b51bad983e7b83107768076e80ed9d7b93f2fafb987ad15b0e30a6220c10",
            "ccc04bce172bcadc5462ee68be82f6d707e6795dc8d2a74a248c009494f03ec9"
        };

        private static string DirectoryName(string value)
        {
            string root=Path.GetFullPath(value);
            if(root.StartsWith(@"\\",StringComparison.Ordinal) ||
               new DriveInfo(Path.GetPathRoot(root)).DriveType==DriveType.Network ||
               !Directory.Exists(root))
                throw new JoinError(2,"请选择本机已有文件夹。");
            return root;
        }

        private static string Digest(SHA256 sha)
        {
            sha.TransformFinalBlock(new byte[0],0,0);
            return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
        }

        private static long Length(int index) { return Math.Min(PartSize,Total-index*PartSize); }

        private static string[] FindParts(string folder)
        {
            var paths=new string[PartDigest.Length];
            for(int i=0;i<paths.Length;i++)
            {
                string filename=Name+"."+(i+1).ToString("000",CultureInfo.InvariantCulture);
                paths[i]=Path.Combine(folder,filename);
                var info=new FileInfo(paths[i]);
                if(!info.Exists) throw new JoinError(3,"缺少 "+filename+"。请把 8 个分卷和合并工具放到同一个文件夹。");
                if((info.Attributes&FileAttributes.ReparsePoint)!=0 || info.Length!=Length(i))
                    throw new JoinError(4,"文件不完整或不是本机常规文件。请重新下载 "+filename+"。");
            }
            return paths;
        }

        private static void Join(string[] paths,Stream output,Action<string,int> report,CancellationToken token)
        {
            long done=0;
            byte[] buffer=new byte[BlockSize];
            using(var full=SHA256.Create())
            {
                for(int index=0; index<paths.Length; index++)
                {
                    string label="合并并校验第 "+(index+1)+" / "+paths.Length+" 卷";
                    long bytes=0;
                    using(var part=SHA256.Create())
                    using(var source=new FileStream(paths[index],FileMode.Open,FileAccess.Read,FileShare.Read,BlockSize,FileOptions.SequentialScan))
                    {
                        while(true)
                        {
                            token.ThrowIfCancellationRequested();
                            int count=source.Read(buffer,0,buffer.Length);
                            if(count==0) break;
                            bytes+=count;
                            if(bytes>Length(index)) throw new JoinError(4,"读取期间分卷大小发生变化，请重新下载。");
                            part.TransformBlock(buffer,0,count,buffer,0);
                            full.TransformBlock(buffer,0,count,buffer,0);
                            output.Write(buffer,0,count);
                            done+=count;
                            report(label,(int)(done*800L/Total));
                        }
                        if(bytes!=Length(index) || Digest(part)!=PartDigest[index])
                            throw new JoinError(5,"分卷 SHA-256 校验失败。请重新下载 "+Path.GetFileName(paths[index])+"。");
                    }
                }
                if(done!=Total || Digest(full)!=FullDigest)
                    throw new JoinError(6,"完整安装包的 SHA-256 校验失败，请核对全部分卷。");
            }
        }

        private static void VerifyDisk(FileStream file,Action<string,int> report,CancellationToken token)
        {
            file.Flush(true);
            file.Position=0;
            var buffer=new byte[BlockSize];
            using(var hash=SHA256.Create())
            {
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    int got=file.Read(buffer,0,buffer.Length);
                    if(got==0) break;
                    hash.TransformBlock(buffer,0,got,buffer,0);
                    report("核验已写入的完整安装包",800+(int)(file.Position*200L/Total));
                }
                if(file.Length!=Total || Digest(hash)!=FullDigest)
                    throw new JoinError(6,"写入后校验失败。请检查磁盘可用空间，再重新合并。");
            }
        }

        internal static string Run(string input,string destination,Action<string,int> report,CancellationToken token)
        {
            string source=DirectoryName(input);
            string target=destination==null ? null : Path.Combine(DirectoryName(destination),Name);
            if(target!=null && (File.Exists(target)||Directory.Exists(target)))
                throw new JoinError(7,"同名安装包已存在，未覆盖。请先移走原文件再试。");
            var parts=FindParts(source);
            if(target==null)
            {
                Join(parts,Stream.Null,report,token);
                return null;
            }
            var drive=new DriveInfo(Path.GetPathRoot(target));
            if(drive.AvailableFreeSpace<Total)
                throw new JoinError(8,"磁盘剩余空间不足。请至少为新安装包预留 1.56 GB。");
            string temporary=target+"."+Guid.NewGuid().ToString("N")+".partial";
            bool owned=false;
            try
            {
                using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,BlockSize))
                {
                    owned=true;
                    Join(parts,output,report,token);
                    VerifyDisk(output,report,token);
                }
                token.ThrowIfCancellationRequested();
                // Rename within the same directory. File.Move never replaces a preexisting file.
                File.Move(temporary,target);
                owned=false;
                return target;
            }
            finally
            {
                if(owned) try { File.Delete(temporary); } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }

        internal static int Test(string[] args)
        {
            if(args.Length>3 || args[0]!="--self-test") return 2;
            try
            {
                string folder=args.Length>1?args[1]:AppDomain.CurrentDomain.BaseDirectory;
                string destination=args.Length>2?args[2]:null;
                Run(folder,destination,delegate{},CancellationToken.None);
                return 0;
            }
            catch(JoinError ex){return ex.ExitCode;}
            catch(Exception){return 9;}
        }
    }

    internal sealed class JoinWindow : Form
    {
        private readonly Label state, percent;
        private readonly ProgressBar progress;
        private readonly TextBox detail;
        private readonly Button button;
        private readonly CancellationTokenSource stop=new CancellationTokenSource();
        private bool pending=true, closing;
        private int last=-1;
        private readonly Color ink=Color.FromArgb(25,48,72), soft=Color.FromArgb(74,96,117), blue=Color.FromArgb(15,107,190);

        private Label TextLabel(string text,int x,int y,int width,int height,int fontSize,Color foreground,bool bold=false)
        {
            var item=new Label {Text=text,Location=new Point(x,y),Size=new Size(width,height),
                Font=new Font("Microsoft YaHei UI",fontSize,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
                ForeColor=foreground,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            Controls.Add(item);
            return item;
        }

        internal JoinWindow()
        {
            SuspendLayout();
            Text="伴译  ·  合并离线安装包";
            Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            BackColor=Color.White;
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(578,316);
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var icon=new PictureBox { Location=new Point(26,22),Size=new Size(52,52),
                Image=new Icon(Icon,64,64).ToBitmap(), SizeMode=PictureBoxSizeMode.Zoom };
            Controls.Add(icon);
            TextLabel("合并伴译离线安装包",91,13,452,39,22,ink,true);
            TextLabel("Windows x64    ·    1.1.0    ·    共 8 个分卷",91,48,450,28,13,soft);
            Controls.Add(new Panel {Location=new Point(28,92),Size=new Size(522,1),BackColor=Color.FromArgb(220,232,241)});
            state=TextLabel("正在检查分卷",28,108,410,30,15,ink,true);
            percent=TextLabel("0%",444,108,106,30,15,blue,true);
            percent.TextAlign=ContentAlignment.MiddleRight;
            progress=new ProgressBar {Minimum=0,Maximum=1000,Location=new Point(28,145),Size=new Size(522,12)};
            Controls.Add(progress);
            detail=new TextBox {ReadOnly=true,BackColor=Color.White,BorderStyle=BorderStyle.None,
                Multiline=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,ForeColor=soft,Location=new Point(29,176),Size=new Size(520,62),TabStop=false,
                Text="正在核对每个分卷及完整安装包的 SHA-256。合并成功后，安装包将保存在此工具所在文件夹。"};
            Controls.Add(detail);
            TextLabel("全程离线，保留所有原始分卷。不会自动安装。",28,250,396,40,13,soft);
            button=new Button {Text="取消",Location=new Point(442,248),Size=new Size(108,40),FlatStyle=FlatStyle.Flat,
                ForeColor=Color.White,BackColor=blue,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderSize=0;
            button.Click+=delegate {if(pending){button.Enabled=false;stop.Cancel();}else Close();};
            CancelButton=button;
            Controls.Add(button);
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(pending){e.Cancel=true;closing=true;stop.Cancel();}};
            Shown+=StartJoin;
            ResumeLayout(false);
        }

        private void Report(string text,int value)
        {
            if(last==value) return;
            last=value;
            BeginInvoke((Action)delegate{
                if(!pending)return;
                state.Text=text;
                progress.Value=value;
                percent.Text=(value/10.0).ToString("0.0",CultureInfo.CurrentCulture)+"%";
            });
        }

        private async void StartJoin(object sender,EventArgs args)
        {
            try
            {
                string folder=AppDomain.CurrentDomain.BaseDirectory;
                string path=await Task.Run(()=>Offline.Run(folder,folder,Report,stop.Token));
                progress.Value=1000;
                percent.Text="100%";
                state.ForeColor=Color.FromArgb(5,125,98);
                state.Text="校验通过，安装包已保存";
                detail.Text=path;
            }
            catch(OperationCanceledException)
            {
                state.Text="已取消";
                detail.Text="没有生成安装包，所有原始分卷均已保留。";
            }
            catch(Exception e)
            {
                state.Text="未完成合并";
                state.ForeColor=Color.FromArgb(168,75,22);
                detail.Text=e is JoinError ? e.Message :
                    "请检查分卷能否读取、文件夹能否写入，并至少为合并预留 1.56 GB 可用空间。";
            }
            finally
            {
                pending=false;
                button.Text="关闭";
                button.Enabled=true;
                stop.Dispose();
                if(closing) Close();
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length!=0) return Offline.Test(args);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new JoinWindow());
            return 0;
        }
    }
}
