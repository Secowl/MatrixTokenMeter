using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Reflection;

[assembly: AssemblyVersion("1.1.1.0")]
static class Upgrade {
    internal const string Repo="Secowl/MatrixTokenMeter", FileName="MatrixTokenMeter.exe";
    internal static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
    internal static string Label { get { return Current.ToString(3); } }
    static string Target { get { return Assembly.GetExecutingAssembly().Location; } }
    internal sealed class Asset { public string name,digest; public long size; }
    internal sealed class Release { public string tag_name; public bool draft,prerelease; public Asset[] assets; }
    internal static Version Parse(string tag){
        Version v;
        if(tag==null || !System.Text.RegularExpressions.Regex.IsMatch(tag,@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z")
           || !Version.TryParse(tag.Substring(1)+".0",out v) || "v"+v.ToString(3)!=tag)
            throw new InvalidDataException("Неправильний номер версії.");
        return v;
    }
    static byte[] Fetch(string url,int limit,CancellationToken cancel){
        for(int i=0;i<5;i++){
            var u=new Uri(url);
            if(u.Scheme!="https" || !u.IsDefaultPort || u.UserInfo!="" ||
               !(u.Host=="api.github.com" || u.Host=="github.com" || u.Host=="release-assets.githubusercontent.com" || u.Host=="objects.githubusercontent.com"))
                throw new InvalidDataException("Невідома адреса завантаження.");
            var req=(HttpWebRequest)WebRequest.Create(u);
            req.UserAgent="MatrixTokenMeter/"+Label;
            req.Timeout=20000; req.ReadWriteTimeout=15000; req.AllowAutoRedirect=false;
            req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            cancel.ThrowIfCancellationRequested();
            using(cancel.Register(req.Abort))
            using(var r=(HttpWebResponse)req.GetResponse()){
                if((int)r.StatusCode>=300 && (int)r.StatusCode<400){url=new Uri(u,r.Headers["Location"]).AbsoluteUri;continue;}
                if(r.StatusCode!=HttpStatusCode.OK || r.ContentLength>limit)throw new InvalidDataException("Відповідь GitHub відхилено.");
                using(var s=r.GetResponseStream())
                using(var ms=new MemoryStream()){
                    byte[] buf=new byte[16384];int n;
                    while((n=s.Read(buf,0,buf.Length))>0){
                        cancel.ThrowIfCancellationRequested();
                        if(ms.Length+n>limit)throw new InvalidDataException("Завеликий файл.");
                        ms.Write(buf,0,n);
                    }
                    return ms.ToArray();
                }
            }
        }
        throw new InvalidDataException("Забагато переспрямувань.");
    }
    internal static string Hash(byte[] b){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();
    }
    internal static bool Verified(byte[] b,string digest,string sums){
        var hash=Hash(b);
        return digest=="sha256:"+hash && sums.Trim()==hash+"  "+FileName;
    }
    internal static Release Latest(CancellationToken ct){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var r=new JavaScriptSerializer().Deserialize<Release>(System.Text.Encoding.UTF8.GetString(
            Fetch("https://api.github.com/repos/"+Repo+"/releases/latest",1048576,ct)));
        if(r==null || r.draft || r.prerelease || r.assets==null)throw new InvalidDataException("Немає стабільного випуску.");
        Parse(r.tag_name);
        return r;
    }
    internal static byte[] Download(Release r,CancellationToken ct){
        var asset=r.assets.Single(x=>x.name==FileName);
        var prefix="https://github.com/"+Repo+"/releases/download/"+r.tag_name+"/";
        string sums=System.Text.Encoding.ASCII.GetString(Fetch(prefix+"SHA256SUMS.txt",1024,ct));
        var b=Fetch(prefix+FileName,16777216,ct);
        if(b.Length!=asset.size || !Verified(b,asset.digest,sums))throw new InvalidDataException("SHA-256 не збігається. Встановлення скасовано.");
        return b;
    }
    static string pending,expected;
    internal static void Stage(byte[] bytes,Version version){
        if(version<=Current)throw new InvalidDataException("Версія застаріла.");
        var file=Target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(bytes,0,bytes.Length);
            var asm=AssemblyName.GetAssemblyName(file);
            if(asm.Name!="MatrixTokenMeter" || asm.Version!=version)throw new InvalidDataException("Версія EXE не відповідає тегу.");
            expected=Hash(bytes);pending=file;
        }catch{Clean(file);throw;}
    }
    static void Clean(string path){try{File.Delete(path);}catch{}}
    static Process Launch(string args){return Process.Start(new ProcessStartInfo(Target,args){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Target)});}
    internal static int Finish(){
        if(pending==null)return 0;
        var backup=Target+"."+Guid.NewGuid().ToString("N")+".bak";
        bool moved=false,installed=false;
        try{
            using(var hold=File.Open(pending,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                if(Hash(File.ReadAllBytes(pending))!=expected)throw new InvalidDataException();
                File.Move(Target,backup);moved=true;
                File.Move(pending,Target);installed=true;
                if(Hash(File.ReadAllBytes(Target))!=expected)throw new InvalidDataException();
                string id=Guid.NewGuid().ToString("N");
                using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\MTM-"+id))
                using(var p=Launch("--updated "+id)){
                    for(int i=0;i<120;i++){
                        if(ready.WaitOne(250) && !p.WaitForExit(1000))return 0;
                        if(p.HasExited)break;
                    }
                    if(!p.HasExited){p.Kill();p.WaitForExit(5000);}
                    throw new IOException();
                }
            }
        }catch{
            try{
                if(installed)File.Move(Target,pending);
                if(moved)File.Move(backup,Target);
                Launch("--failed");
            }catch{MessageBox.Show("Не вдалося перезапустити застосунок. Шлях до резервної копії\n"+(moved?backup:Target),"Matrix Token Meter");}
            return 1;
        }finally{Clean(pending);}
    }
    internal static void Started(string[] args,Action<string> status){
        if(args.Length==1 && args[0]=="--failed")status("Оновлення не вдалося. Попередню версію збережено.");
        Guid id;
        if(args.Length==2 && args[0]=="--updated" && Guid.TryParseExact(args[1],"N",out id)){
            try{using(var e=EventWaitHandle.OpenExisting(@"Local\MTM-"+id.ToString("N")))e.Set();
                status("Встановлено версію "+Label);}
            catch(WaitHandleCannotBeOpenedException){}
        }
    }
}
sealed partial class DesktopMeter {
    CancellationTokenSource checking;
    void UpdateStatus(string message){Write("UpdateStatus",message);}
    void SetupUpgrade(){
        Get<Button>("UpgradeNow").Click+=(s,e)=>UpgradeNow();
        UpdateStatus("Версія "+Upgrade.Label);
    }
    async void UpgradeNow(){
        var button=Get<Button>("UpgradeNow");
        if(checking!=null){checking.Cancel();return;}
        checking=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct=checking.Token;
        button.Content="Скасувати";fromTray=false;
        try{
            UpdateStatus("Перевіряю GitHub…");
            var release=await Task.Run(()=>Upgrade.Latest(ct));ct.ThrowIfCancellationRequested();
            var v=Upgrade.Parse(release.tag_name);
            if(v<=Upgrade.Current){UpdateStatus("Версія "+Upgrade.Label+" актуальна");return;}
            if(new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)){
                UpdateStatus("Запустіть без прав адміністратора.");return;
            }
            UpdateStatus("Завантаження "+release.tag_name+"…");
            var bytes=await Task.Run(()=>Upgrade.Download(release,ct));ct.ThrowIfCancellationRequested();
            if(exiting)return;
            Upgrade.Stage(bytes,v);
            Quit();
        }catch(Exception err){
            UpdateStatus(ct.IsCancellationRequested?"Скасовано або час очікування минув.":err is InvalidDataException?err.Message:
               err is UnauthorizedAccessException || err is IOException?"Немає доступу до папки EXE. Перенесіть файл у власну папку.":
               "GitHub недоступний. Спробуйте пізніше.");
        }finally{checking.Dispose();checking=null;button.Content="Оновити застосунок";}
    }
}
