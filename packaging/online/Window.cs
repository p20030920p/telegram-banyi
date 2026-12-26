using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BanyiInstaller
{
    internal sealed class Window : Form
    {
        private readonly Color ink = Color.FromArgb(25,48,72), quiet = Color.FromArgb(80,97,116);
        private readonly Color accent = Color.FromArgb(16,108,191);
        private readonly Button online, local, cancel;
        private readonly Label status, detail;
        private readonly ProgressBar bar;
        private readonly string temp;
        private CancellationTokenSource active;
        private bool closing, launched;
        private string modelPartial;
        private string currentLabel = "";
        private int lastPercent = -1;

        private Label AddText(string text,int x,int y,int w,int h,float size,Color color,bool bold=false)
        {
            var label = new Label { Text=text, Location=new Point(x,y), Size=new Size(w,h),
                ForeColor=color, Font=new Font("Microsoft YaHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
                TextAlign=ContentAlignment.MiddleLeft, UseMnemonic=false };
            Controls.Add(label);
            return label;
        }
        private Button AddButton(string text,int x,int y,int width,bool primary,EventHandler handler)
        {
            var btn = new Button { Text=text, Location=new Point(x,y), Size=new Size(width,43),
                BackColor=primary?accent:Color.FromArgb(234,244,253), ForeColor=primary?Color.White:accent,
                Cursor=Cursors.Hand, FlatStyle=FlatStyle.Flat,
                Font=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel) };
            btn.FlatAppearance.BorderSize=0;
            btn.Click+=handler;
            Controls.Add(btn);
            return btn;
        }

        public Window()
        {
            SuspendLayout();
            Text="伴译  ·  安装程序";
            Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            BackColor=Color.White;
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            ClientSize=new Size(634,446);
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var logo=new PictureBox { Location=new Point(29,19),Size=new Size(58,58),
                Image=new Icon(Icon,64,64).ToBitmap(), SizeMode=PictureBoxSizeMode.Zoom };
            Controls.Add(logo);
            AddText("安装伴译",102,14,370,39,24,ink,true);
            AddText("Telegram 双语阅读     ·     Windows x64     ·     1.1.0",103,50,489,27,13,quiet);
            Controls.Add(new Panel {BackColor=Color.FromArgb(220,232,241), Location=new Point(32,95),Size=new Size(570,1)});
            AddText("选择本机翻译模型的来源",32,109,570,32,16,ink,true);
            AddText("可以下载腾讯发布的模型，或使用已有的 HY-MT1.5-1.8B-Q6_K.gguf 文件。\n程序会核对模型与安装包的 SHA-256，通过后才打开 Windows 安装向导。",32,144,572,54,14,quiet);
            online=AddButton("从 Hugging Face 下载并安装",32,213,284,true,(s,e)=>BeginInstall(null));
            local=AddButton("选择本机文件并安装",330,213,272,false,PickFile);
            AddText("在线下载约 1.47 GB。安装前请为临时文件和应用预留 5 GB 空间。",32,264,580,27,13,quiet);
            status=AddText("等待选择",32,309,405,31,14,ink,true);
            detail=AddText("",420,309,180,31,13,quiet);
            detail.TextAlign=ContentAlignment.MiddleRight;
            bar=new ProgressBar { Minimum=0, Maximum=1000, Location=new Point(32,345), Size=new Size(570,10), Style=ProgressBarStyle.Continuous };
            Controls.Add(bar);
            cancel=AddButton("退出",488,379,114,false,CancelClick);
            AddText("此程序无需 Telegram 账号或 API Key。\n模型许可排除欧盟、英国与韩国，请确认适用后继续。",32,374,436,53,13,quiet);
            CancelButton=cancel;
            FormClosing+=OnClosing;
            temp=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BanyiInstaller","1.1.0",Guid.NewGuid().ToString("N"));
            modelPartial=Path.Combine(temp,"local-model.partial");
            ResumeLayout(false);
        }

        private void PickFile(object sender,EventArgs ev)
        {
            using(var picker=new OpenFileDialog { Title="选择 "+Package.ModelName,
                Filter="GGUF 模型文件|*.gguf", Multiselect=false, CheckFileExists=true, RestoreDirectory=true })
            {
                if (picker.ShowDialog(this)==DialogResult.OK) BeginInstall(picker.FileName);
            }
        }

        private void CancelClick(object sender, EventArgs ev)
        {
            if (active != null) { cancel.Enabled=false; active.Cancel(); }
            else Close();
        }

        private void OnClosing(object sender,FormClosingEventArgs e)
        {
            if(active!=null)
            {
                e.Cancel=true; closing=true; active.Cancel();
            }
            else
            {
                // Only our own random staging file. Nothing chosen by the user is removed.
                RemoveDownload();
                try { Directory.Delete(temp,false); } catch { }
            }
        }

        private void RemoveDownload()
        {
            try { if (File.Exists(modelPartial)) File.Delete(modelPartial); } catch { }
        }

        private void Report(string operation,long position,long length)
        {
            int percent=(int)Math.Min(1000L,position*1000L/length);
            if (operation==currentLabel && percent==lastPercent) return;
            currentLabel=operation;
            lastPercent=percent;
            BeginInvoke((Action)delegate{
                if (active==null) return;
                status.Text=operation;
                detail.Text=String.Format("{0:0.0}%    {1:0} MB",percent/10.0,position/1000000.0);
                bar.Value=percent;
            });
        }

        private string Prepare(string source,CancellationToken ct)
        {
            Directory.CreateDirectory(temp);
            if (source==null)
            {
                Package.Download(modelPartial,Report,ct);
                source=modelPartial;
            }
            string intermediate=Path.Combine(temp,Guid.NewGuid().ToString("N")+".partial");
            string setup=Path.Combine(temp,Package.SetupName);
            try
            {
                using (var outFile=new FileStream(intermediate,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,262144))
                {
                    Package.Restore(source,outFile,Report,ct);
                    outFile.Flush(true);
                    Package.VerifySetup(outFile,Report,ct);
                }
                ct.ThrowIfCancellationRequested();
                // Never replace another file, even on a second attempt.
                if(File.Exists(setup)) setup=Path.Combine(temp,Guid.NewGuid().ToString("N")+"-"+Package.SetupName);
                File.Move(intermediate,setup);
                RemoveDownload();
                return setup;
            }
            catch (InvalidDataException)
            {
                if (source==modelPartial) RemoveDownload();
                throw;
            }
            finally
            {
                try { if (File.Exists(intermediate)) File.Delete(intermediate); } catch { }
            }
        }

        private async void BeginInstall(string source)
        {
            if (active!=null) return;
            currentLabel="";lastPercent=-1;
            active=new CancellationTokenSource();
            CancellationToken ct=active.Token;
            online.Enabled=local.Enabled=false;
            cancel.Text="取消";
            status.Text="正在准备…";
            detail.Text="";
            bar.Value=0;
            try
            {
                string file=await Task.Run(()=>Prepare(source,ct));
                if (ct.IsCancellationRequested) throw new OperationCanceledException();
                string program=Path.Combine(Environment.SystemDirectory,"msiexec.exe");
                Process.Start(new ProcessStartInfo(program,"/i \""+file+"\"") {
                    UseShellExecute=false, WorkingDirectory=temp
                });
                launched=true;
            }
            catch(Exception ex)
            {
                status.Text=ct.IsCancellationRequested?"已取消":"未能完成准备";
                detail.Text="";
                if (!ct.IsCancellationRequested)
                {
                    string reason=ex is InvalidDataException?ex.Message:
                        ex is WebException?"暂时无法从 Hugging Face 获取模型。可重试或选择本机文件。":
                        ex is IOException || ex is UnauthorizedAccessException?
                        "请检查本机模型是否可读，并确保临时目录可写且磁盘空间充足。":
                        "请确认系统为 Windows x64，且 Windows Installer 可正常使用。";
                    MessageBox.Show(this,reason,"伴译 · 安装程序",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            }
            finally
            {
                active.Dispose(); active=null;
                online.Enabled=local.Enabled=cancel.Enabled=true;
                cancel.Text="退出";
                if (closing || launched) Close();
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 0) return Package.Test(args);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window());
            return 0;
        }
    }
}
