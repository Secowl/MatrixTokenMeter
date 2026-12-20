using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

using System.Net;
using System.IO.Compression;
using System.Threading;
sealed class MeterAccount : IDisposable {
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MatrixTokenMeter","account");
 Process server;
 bool loginDone;

 readonly CancellationTokenSource stop=new CancellationTokenSource();
 readonly Action<string> report;
 internal MeterAccount(Action<string> progress){report=progress;}
 public void Dispose(){
    stop.Cancel();
    var p=server;server=null;
    if(p!=null){try{p.StandardInput.Close();if(!p.WaitForExit(900))p.Kill();}catch{}p.Dispose();}
 }
 static object Val(Map m,string k){object v;return m!=null && m.TryGetValue(k,out v)?v:null;}
 static Map Obj(Map m,string k){return Val(m,k) as Map;}
 static void Require(bool ok){if(!ok)throw new InvalidDataException();}

 const string FileHash="CA2AD541683B3743E62BC3FB8B4D226BB4B88B555314E902A9851B45DD5FCAF7";
 const string ZipHash="ED468A3DD2E32167BFE9B15908BD7D1CA1644EA6BA75DEA033CD0AAFC535B664";
 const string Asset="codex-x86_64-pc-windows-msvc.exe";
 const string Url="https://github.com/openai/codex/releases/download/rust-v0.173.0/"+Asset+".zip";
 static string Digest(string path){
    using(var sha=SHA256.Create())using(var s=File.OpenRead(path))
        return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
 }
 static void Copy(Stream input,string output,long size,CancellationToken token,Action<int> progress){
    using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
        byte[] buf=new byte[131072]; int n,prev=-1;
        while((n=input.Read(buf,0,buf.Length))>0){
            token.ThrowIfCancellationRequested();Require(file.Length+n<=size);
            file.Write(buf,0,n);
            int pct=(int)(100*file.Length/size);
            if(prev!=pct){prev=pct;progress(pct);}
        }
        Require(file.Length==size);
    }
 }
 internal string Prepare(IProgress<string> status,CancellationToken token){
    Directory.CreateDirectory(root);
    var path=Path.Combine(root,"codex-0.173.0","codex.exe");
    var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    foreach(var f in new[]{path,Path.Combine(local,@"Programs\OpenAI\Codex\bin\codex.exe"),Path.Combine(local,@"MatrixMeterPreview\MatrixLimits\runtime\codex.exe")}){
       token.ThrowIfCancellationRequested();
       if(File.Exists(f)&&new FileInfo(f).Length==395463472 && Digest(f)==FileHash)return f;
    }
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    string tmp=path+"."+Guid.NewGuid().ToString("N"),zip=tmp+".zip";
    try{
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        status.Report("Завантажую Codex від OpenAI · 195 МіБ…");
        var req=(HttpWebRequest)WebRequest.Create(Url);
        req.UserAgent="MatrixTokenMeter/"+Upgrade.Label;req.Timeout=45000;req.ReadWriteTimeout=30000;
        using(token.Register(req.Abort))
        using(var r=(HttpWebResponse)req.GetResponse())
        using(var s=r.GetResponseStream()){
            Require(r.ResponseUri.Scheme=="https" && r.StatusCode==HttpStatusCode.OK);
            Copy(s,zip,204458661,token,p=>status.Report("Завантажую Codex · "+p+"% із 195 МіБ"));
        }
        status.Report("Перевіряю та розпаковую компонент…");
        Require(Digest(zip)==ZipHash);
        using(var file=File.OpenRead(zip))
        using(var z=new ZipArchive(file,ZipArchiveMode.Read)){
            var entry=z.Entries.Single(x=>x.Name==Asset||x.Name=="codex.exe");
            using(var s=entry.Open())Copy(s,tmp,395463472,token,n=>{});
        }
        Require(Digest(tmp)==FileHash);token.ThrowIfCancellationRequested();
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        return path;
    }finally{try{File.Delete(tmp);File.Delete(zip);}catch{}}
 }
 internal async Task Start(){
    var token=stop.Token;
    var progress=new Progress<string>(s=>{if(!token.IsCancellationRequested&&server==null)report(s);});
    var path=await Task.Run(()=>Prepare(progress,token));token.ThrowIfCancellationRequested();
    var home=Path.Combine(root,"profile");

    Directory.CreateDirectory(home);
    var si=new ProcessStartInfo(path,"app-server --listen stdio:// -c cli_auth_credentials_store=ephemeral -c analytics.enabled=false -c feedback.enabled=false -c check_for_update_on_startup=false"){
        CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=home,StandardOutputEncoding=Encoding.UTF8};
    foreach(string key in si.EnvironmentVariables.Keys.Cast<string>().ToArray()){
        if(key.StartsWith("CODEX",StringComparison.OrdinalIgnoreCase)||key.StartsWith("OPENAI",StringComparison.OrdinalIgnoreCase)||key.StartsWith("CHATGPT",StringComparison.OrdinalIgnoreCase))
            si.EnvironmentVariables.Remove(key);
    }
    si.EnvironmentVariables["CODEX_HOME"]=home;
    si.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
    server=Process.Start(si);server.BeginErrorReadLine();
    await Call(1,"initialize",new {clientInfo=new {name="matrix_token_meter",title="Matrix Token Meter",version=Upgrade.Label}});
    server.StandardInput.WriteLine("{\"method\":\"initialized\"}");
    var read=await Call(2,"account/read",new {refreshToken=false});
    Require(read.ContainsKey("account")&&Val(read,"account")==null);
 }
 async Task<Map> Call(int id,string method,object args){
    server.StandardInput.WriteLine(json.Serialize(new {id=id,method=method,@params=args}));
    return await Receive(id,30);
 }
 async Task<Map> Receive(int id,int seconds){
    var p=server;var timeout=Task.Delay(seconds*1000);
    while(true){
        var line=p.StandardOutput.ReadLineAsync();
        if(await Task.WhenAny(line,timeout)!=line)throw new TimeoutException();
        if(p!=server)throw new OperationCanceledException();
        string s=await line;if(s==null)throw new IOException();
        var msg=json.Deserialize<Map>(s);
        if((string)Val(msg,"method")=="account/login/completed"){
            
            if(!Object.Equals(Val(Obj(msg,"params"),"success"),true))throw new OperationCanceledException();
            loginDone=true;if(id==0)return msg;
        }
        if(id>0 && Object.Equals(Val(msg,"id"),id)&&Val(msg,"method")==null){
            if(Val(msg,"error")!=null)throw new InvalidOperationException();
            var result=Obj(msg,"result");Require(result!=null);return result;
        }
    }
 }
 static bool Official(Uri u){return u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&(u.Host=="auth.openai.com"||u.Host=="chatgpt.com"||u.Host=="auth0.openai.com");}

 internal static object LoginOptions(){
    return new {type="chatgpt",useHostedLoginSuccessPage=true,appBrand="codex"};
 }
 internal async Task Login(){
    await Start();
    var login=await Call(3,"account/login/start",LoginOptions());
    var url=new Uri((string)Val(login,"authUrl"));Require(Official(url));
    report("Підтвердьте вхід у браузері. На сторінці буде вказано Codex.");
    Process.Start(new ProcessStartInfo(url.AbsoluteUri){UseShellExecute=true});
    if(!loginDone)await Receive(0,300);
 }
 internal static Limit Window(Map v){
    if(Val(v,"usedPercent")==null)return null;
    double used=Convert.ToDouble(v["usedPercent"]);
    Require(used>=0&&used<=100);
    return new Limit{used_percent=used,window_minutes=Convert.ToInt64(Val(v,"windowDurationMins")),resets_at=Convert.ToInt64(Val(v,"resetsAt"))};
 }
 internal async Task<Limits> Read(){
    var result=await Call(4,"account/rateLimits/read",new {});
    var l=Obj(Obj(result,"rateLimitsByLimitId"),"codex")??Obj(result,"rateLimits");
    var a=Window(Obj(l,"primary"));var b=Window(Obj(l,"secondary"));
    if(a==null||b!=null&&b.window_minutes==10080){var t=a;a=b;b=t;}
    return new Limits{primary=a,secondary=b};
 }
}
sealed partial class DesktopMeter {
 MeterAccount account;
 Limits online;
 DateTime refreshed,nextCheck;
 bool fetching,localView,refreshError;
 bool ShowingLimits {get{return Remote&&!localView;}}
 const string RemoteNote="Ліміти Codex для облікового запису ChatGPT. Сеанс активний до виходу з програми.";
 const string LocalNote="Локальні журнали вибраного профілю Codex. Обліковий запис може відрізнятися.";
 void ToggleView(){
    if(!Remote||online==null)return;
    localView=!localView;
    AccountUI(localView?LocalNote:RemoteNote);
    Get<Button>("SwitchView").Focus();
 }
 bool Remote {get{return account!=null;}}
 void SetupLogin(){
    Get<Button>("SwitchView").Click+=(s,e)=>ToggleView();
    Get<Button>("Login").Click+=(s,e)=>{if(Remote)Disconnect("");else Connect();};
 }
 void AccountUI(string message){
    bool on=ShowingLimits;
    var toggle=Get<Button>("SwitchView");
    toggle.Visibility=Remote&&online!=null?Visibility.Visible:Visibility.Collapsed;
    toggle.Content=localView?"Ліміти ChatGPT":"Статистика Codex";
    toggle.ToolTip=localView?"Повернутися до лімітів без повторного входу":"Переглянути токени, кеш і контекст локального профілю";
    Get<Button>("Login").ToolTip=Remote?(online==null?"Скасувати вхід":"Завершити сеанс ChatGPT"):"Вхід через браузер. За потреби буде завантажено Codex від OpenAI (195 МіБ).";
    foreach(string name in new[]{"LocalTokens","LocalContext","TrayChoice","Profiles"})
        Get<FrameworkElement>(name).Visibility=on?Visibility.Collapsed:Visibility.Visible;
    Get<Button>("Login").Content=!Remote?"Увійти через ChatGPT":online==null?"Скасувати вхід":"Від’єднатися";
    Get<Button>("Reload").IsEnabled=!on||!fetching;
    Get<Button>("Reload").Content=on?"Ліміти":"Дані";
    Get<Button>("UpgradeNow").IsEnabled=!on||online!=null;
    Write("AccountNote",message);
    if(menu!=null)Item<Button>("ModeSpace").IsEnabled=!on;
    if(on)RenderOnline();else Render();
    Get<ScrollViewer>("ContentScroll").ScrollToTop();
    if(win.IsVisible){fromTray=false;Update();}
 }
 void Disconnect(string message){
    var old=account;account=null;online=null;fetching=false;localView=false;refreshError=false;
    if(old!=null)old.Dispose();
    AccountUI(message);Update(true);
 }
 async void Connect(){
    if(checking!=null){Write("AccountNote","Дочекайтеся завершення оновлення.");return;}
    if(new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)){Write("AccountNote","Запустіть без прав адміністратора.");return;}
    if(!Environment.Is64BitOperatingSystem){Write("AccountNote","Для входу потрібна Windows x64.");return;}
    var client=new MeterAccount(msg=>Write("AccountNote",msg));
    account=client;fetching=true;
    AccountUI("Перевіряю компонент OpenAI…");
    try{
        await client.Login();
        if(account!=client)return;
        fetching=false;Write("AccountNote","Вхід підтверджено. Запитую ліміти…");RefreshAccount();
    }catch(Exception e){
        if(account==client&&!exiting)Disconnect(e is TimeoutException?"Час очікування минув. Увійдіть знову.":e is InvalidDataException?"Компонент або відповідь не пройшли перевірку.":e is System.Net.WebException?"Не вдалося завантажити Codex. Перевірте мережу.":"Вхід не завершено. Спробуйте ще раз.");
    }
 }
 async void RefreshAccount(){
    if(fetching||!Remote||exiting)return;
    var client=account;fetching=true;
    if(ShowingLimits){Get<Button>("Reload").IsEnabled=false;Write("Status","Оновлюю ліміти…");}
    try{
        var result=await client.Read();
        if(account!=client||exiting)return;
        bool first=online==null;refreshError=false;online=result;refreshed=DateTime.Now;nextCheck=DateTime.UtcNow.AddMinutes(5);
        fetching=false;
        if(first)AccountUI(RemoteNote);
        else if(ShowingLimits)RenderOnline();
    }catch(Exception){
        if(account!=client||exiting)return;
        if(online==null)Disconnect("Не вдалося отримати ліміти. Перевірте доступ до Codex і повторіть вхід.");
        else{nextCheck=DateTime.UtcNow.AddMinutes(5);fetching=false;refreshError=true;if(ShowingLimits)RenderOnline();}
    }finally{if(account==client&&!exiting)Get<Button>("Reload").IsEnabled=true;}
 }
 void RenderOnline(){
    var a=online==null?null:online.primary;var b=online==null?null:online.secondary;
    int q=Left(a);Write("Model","ChatGPT");Write("LimitTitle",a==null?"Ліміт Codex":"Залишок ліміту · "+Span(a));
    Write("Remaining",Percent(q));Get<FrameworkElement>("LimitFill").Width=348*Math.Max(q,0)/100.0;
    Write("Reset",online==null?"Очікую на вхід…":a==null?"Для цього облікового запису ліміти недоступні.":ResetText(a));
    Get<TextBlock>("Secondary").Visibility=b==null?Visibility.Collapsed:Visibility.Visible;
    if(b!=null)Write("Secondary",Span(b)+" · "+Percent(Left(b))+" · "+ResetText(b));
    Write("Status",online==null?"Локальні дані приховано":"Перевірено о "+refreshed.ToString("HH:mm:ss")+" · Оновлення кожні 5 хв");
    if(refreshError)Write("Status","Дані за "+refreshed.ToString("HH:mm")+" · Оновлення не вдалося. Натисніть «Ліміти».");
    if(fetching&&online!=null)Write("Status","Оновлюю ліміти…");
    PaintTray(q,-1);
 }
}
