using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Media;
using D=System.Drawing;
using F=System.Windows.Forms;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class Usage {
    public long input_tokens,cached_input_tokens,output_tokens,total_tokens;
    public long NetInput { get{return Math.Max(0,input_tokens-Math.Max(0,cached_input_tokens));} }
    public long Net {get{return NetInput+Math.Max(0,output_tokens);}}
    public void Add(Usage s){input_tokens+=s.input_tokens;cached_input_tokens+=s.cached_input_tokens;output_tokens+=s.output_tokens;total_tokens+=s.total_tokens;}
}
sealed class Limit {public double used_percent;public long? window_minutes,resets_at;}
sealed class Limits {public Limit primary,secondary; public string limit_id;}
sealed class Info {public Usage total_token_usage,last_token_usage;public long? model_context_window;}
sealed class Payload {public string type,model,response_id,thread_id;public Usage usage,turn_token_usage,thread_token_usage;public Limits rate_limits;public Info info;}
sealed class Row {public string timestamp,type;public Payload payload;}
sealed class Meter{
    public Usage today=new Usage(),last=new Usage(),turn=new Usage(),thread=new Usage();
    public Limits limits;
    public DateTime latest,day,limitTime;
    public string model="Codex";
    public long context;
    public int errors,count;
    public bool Missing;
    public string sourceFile;
    public double Left {get{return context<=12000?0:Math.Round(Math.Max(0,context-12000-Math.Max(0,last.total_tokens-12000))*100.0/(context-12000),MidpointRounding.AwayFromZero);}}
    DateTime modern;
    readonly HashSet<string> review=new HashSet<string>();
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly Dictionary<string,long> offsets=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> responses=new HashSet<string>();

    internal static string DefaultFolder(){
        var home=Environment.GetEnvironmentVariable("CODEX_HOME");
        if(String.IsNullOrWhiteSpace(home))home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
        return home.TrimEnd('\\','/')+@"\sessions";
    }
    public readonly string folder;
    public Meter(string alternate=null){folder=alternate??DefaultFolder();}
    internal static bool Safe(string path,bool exists){
        try{
            if(String.IsNullOrWhiteSpace(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||path.IndexOf(':',2)>=0)return false;
            if(!Path.GetFileName(path).Equals("sessions",StringComparison.OrdinalIgnoreCase))return false;
            var full=Path.GetFullPath(path);
            if(!String.Equals(full,path,StringComparison.OrdinalIgnoreCase))return false;
            var drive=new DriveInfo(full.Substring(0,3));
            if(drive.DriveType!=DriveType.Fixed&&drive.DriveType!=DriveType.Removable)return false;
            string cur=full.Substring(0,3);
            foreach(var name in full.Substring(3).Split('\\')){
                if(name.Length==0||name.EndsWith(" ")||name.EndsWith("."))return false;
                cur=Path.Combine(cur,name);
                if(!Directory.Exists(cur))return !exists;
                if((File.GetAttributes(cur)&FileAttributes.ReparsePoint)!=0)return false;
            }
            return true;
        }catch{return false;}
    }
    IEnumerable<string> Paths(){
        var queue=new Stack<string>();queue.Push(folder);
        while(queue.Count>0){
            var dir=queue.Pop();string[] files;
            try{
                if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                foreach(var child in Directory.GetDirectories(dir))if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0)queue.Push(child);
                files=Directory.GetFiles(dir,"rollout-*.jsonl");
            }catch{errors++;continue;}
            foreach(string path in files){
                if(!path.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase))continue;
                bool ok=false;
                try{ok=(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;}catch{errors++;}
                if(ok)yield return path;
            }
        }
    }

    void Parse(string line,string source,long start){
        if(line.Length>65536)return;
        int i=line.IndexOf("\"type\":\"token_usage_record\"",StringComparison.Ordinal);
        bool usage=i>0&&i<120;
        if(!usage){
            i=line.IndexOf("\"type\":\"event_msg\"",StringComparison.Ordinal);
            if(i<0||i>120||line.IndexOf("\"type\":\"token_count\"",StringComparison.Ordinal)<0)return;
        }
        if(line.Contains("\"__type\""))return;
        Row row=json.Deserialize<Row>(line);
        DateTimeOffset when;
        if(row==null||row.payload==null||!DateTimeOffset.TryParse(row.timestamp,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out when))return;
        DateTime time=when.LocalDateTime;var p=row.payload;
        if(usage&&row.type=="token_usage_record"&&p.usage!=null){
            if((p.model??"").IndexOf("auto-review",StringComparison.OrdinalIgnoreCase)>=0){review.Add(source);return;}
            if(!String.IsNullOrEmpty(p.thread_id)&&!source.EndsWith(p.thread_id+".jsonl",StringComparison.OrdinalIgnoreCase))return;
            if(time.Date==day&&responses.Add(String.IsNullOrEmpty(p.response_id)?source+"@"+start:p.response_id)){today.Add(p.usage);count++;}
            if(time>=modern){
                modern=time;model=p.model!=null&&System.Text.RegularExpressions.Regex.IsMatch(p.model,@"^(?:gpt|o[0-9]|codex)[a-zA-Z0-9._-]{0,48}$")?p.model:"Codex";turn=p.turn_token_usage??p.usage;
                if(sourceFile!=source){context=0;limits=null;limitTime=default(DateTime);sourceFile=source;}
                if(p.thread_token_usage!=null&&context==0){latest=time;thread=p.thread_token_usage;last=p.usage;}
            }
        }else if(row.type=="event_msg"&&p.type=="token_count"){
            if(review.Contains(source)||(modern!=default(DateTime)&&sourceFile!=source))return;
            if(time>=limitTime&&p.rate_limits!=null&&p.rate_limits.primary!=null&&(p.rate_limits.limit_id=="codex"||String.IsNullOrEmpty(p.rate_limits.limit_id))){limits=p.rate_limits;limitTime=time;}
            if(p.info!=null&&(time>=latest||context==0)){
                sourceFile=source;
                latest=time;context=p.info.model_context_window.GetValueOrDefault();
                if(p.info.total_token_usage!=null)thread=p.info.total_token_usage;
                if(p.info.last_token_usage!=null)last=p.info.last_token_usage;
            }
        }
    }
    void Read(string path){
        long start;
        offsets.TryGetValue(path,out start);
        using(var s=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(start>s.Length)start=0;
            if(start==s.Length)return;
            s.Position=start;
            long end=s.Length;
            byte[] buffer=new byte[65536];int n;
            using(var part=new MemoryStream()){
                bool skip=false;
                while(s.Position<end&&(n=s.Read(buffer,0,(int)Math.Min(end-s.Position,buffer.Length)))>0){
                    for(int pos=0;pos<n;){
                        int split=Array.IndexOf(buffer,(byte)10,pos,n-pos);
                        int size=(split<0?n:split)-pos;
                        if(part.Length+size>65536)skip=true;
                        if(!skip)part.Write(buffer,pos,size);
                        if(split<0)break;
                        if(!skip)try{Parse(Encoding.UTF8.GetString(part.GetBuffer(),0,(int)part.Length),path,start);}catch{errors++;}
                        part.SetLength(0);skip=false;pos=split+1;start=s.Position-n+pos;
                    }
                }
                offsets[path]=start;
            }
        }
    }
    public void Refresh(){
        errors=0;Missing=!Safe(folder,true);if(Missing){if(offsets.Count>0){offsets.Clear();responses.Clear();review.Clear();latest=modern=limitTime=day=default(DateTime);limits=null;sourceFile=null;}return;}
        if(sourceFile!=null&&offsets.ContainsKey(sourceFile)&&(!File.Exists(sourceFile)||new FileInfo(sourceFile).Length<offsets[sourceFile])){offsets.Clear();responses.Clear();review.Clear();latest=modern=limitTime=day=default(DateTime);limits=null;sourceFile=null;model="Codex";thread=new Usage();last=new Usage();context=0;}
        if(day!=DateTime.Today){day=DateTime.Today;today=new Usage();count=0;responses.Clear();offsets.Clear();}
        try{
            foreach(string path in Paths()){
                try{var f=new FileInfo(path);long prev;if(f.LastWriteTime.Date<day&&modern!=default(DateTime)&&f.LastWriteTime<modern&&f.LastWriteTime<limitTime)continue;
                    if(!offsets.TryGetValue(path,out prev)||f.Length!=prev)Read(path);
                }catch{errors++;}
            }
        }catch{errors++;}
    }
}
static class DigitIcon{
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr h);
    const int Version=1;
    public static D.Bitmap Pixels(int value,int size,bool context){return Art(value,size,context,Version);}
    // OpenAI Blossom geometry: Simple Icons v13.0.0, icons/openai.svg
    const string Logo="M22.2819 9.8211a5.9847 5.9847 0 0 0-.5157-4.9108 6.0462 6.0462 0 0 0-6.5098-2.9A6.0651 6.0651 0 0 0 4.9807 4.1818a5.9847 5.9847 0 0 0-3.9977 2.9 6.0462 6.0462 0 0 0 .7427 7.0966 5.98 5.98 0 0 0 .511 4.9107 6.051 6.051 0 0 0 6.5146 2.9001A5.9847 5.9847 0 0 0 13.2599 24a6.0557 6.0557 0 0 0 5.7718-4.2058 5.9894 5.9894 0 0 0 3.9977-2.9001 6.0557 6.0557 0 0 0-.7475-7.0729zm-9.022 12.6081a4.4755 4.4755 0 0 1-2.8764-1.0408l.1419-.0804 4.7783-2.7582a.7948.7948 0 0 0 .3927-.6813v-6.7369l2.02 1.1686a.071.071 0 0 1 .038.052v5.5826a4.504 4.504 0 0 1-4.4945 4.4944zm-9.6607-4.1254a4.4708 4.4708 0 0 1-.5346-3.0137l.142.0852 4.783 2.7582a.7712.7712 0 0 0 .7806 0l5.8428-3.3685v2.3324a.0804.0804 0 0 1-.0332.0615L9.74 19.9502a4.4992 4.4992 0 0 1-6.1408-1.6464zM2.3408 7.8956a4.485 4.485 0 0 1 2.3655-1.9728V11.6a.7664.7664 0 0 0 .3879.6765l5.8144 3.3543-2.0201 1.1685a.0757.0757 0 0 1-.071 0l-4.8303-2.7865A4.504 4.504 0 0 1 2.3408 7.872zm16.5963 3.8558L13.1038 8.364 15.1192 7.2a.0757.0757 0 0 1 .071 0l4.8303 2.7913a4.4944 4.4944 0 0 1-.6765 8.1042v-5.6772a.79.79 0 0 0-.407-.667zm2.0107-3.0231l-.142-.0852-4.7735-2.7818a.7759.7759 0 0 0-.7854 0L9.409 9.2297V6.8974a.0662.0662 0 0 1 .0284-.0615l4.8303-2.7866a4.4992 4.4992 0 0 1 6.6802 4.66zM8.3065 12.863l-2.02-1.1638a.0804.0804 0 0 1-.038-.0567V6.0742a4.4992 4.4992 0 0 1 7.3757-3.4537l-.142.0805L8.704 5.459a.7948.7948 0 0 0-.3927.6813zm1.0976-2.3654l2.602-1.4998 2.6069 1.4998v2.9994l-2.5974 1.4997-2.6067-1.4997Z";
    static void Petal(D.Graphics g,D.Color color,int size,int variant){
        var geometry=System.Windows.Media.Geometry.Parse(Logo).GetFlattenedPathGeometry(.015,ToleranceType.Absolute);
        float scale=size/24f;
        using(var fill=new D.SolidBrush(color))
        using(var knot=new D.SolidBrush(D.Color.FromArgb(variant==0?100:variant==1?183:180,65,13,78))){
            bool first=true;
            foreach(var figure in geometry.Figures){
                var points=new List<D.PointF>();
                points.Add(new D.PointF((float)figure.StartPoint.X*scale,(float)figure.StartPoint.Y*scale));
                foreach(var segment in figure.Segments){
                    var poly=segment as PolyLineSegment;
                    if(poly!=null)foreach(var pt in poly.Points)points.Add(new D.PointF((float)pt.X*scale,(float)pt.Y*scale));
                    var line=segment as LineSegment;
                    if(line!=null)points.Add(new D.PointF((float)line.Point.X*scale,(float)line.Point.Y*scale));
                }
                if(points.Count>2)g.FillPolygon(first?fill:knot,points.ToArray());
                first=false;
            }
            using(var center=new GraphicsPath()){
                center.AddEllipse(size*.075f,size*.138f,size*.85f,size*.724f);
                using(var shade=new PathGradientBrush(center)){
                    shade.CenterColor=color;shade.SurroundColors=new[]{D.Color.FromArgb(0,color)};
                    shade.FocusScales=new D.PointF(.70f,.57f);g.FillPath(shade,center);
                }
            }
        }
    }
    public static D.Bitmap Art(int value,int size,bool context,int variant){
        var img=new D.Bitmap(size,size,D.Imaging.PixelFormat.Format32bppArgb);
        var color=value<0?D.Color.FromArgb(219,201,232):value<=10?D.Color.FromArgb(255,180,139):context?D.Color.FromArgb(212,190,255):D.Color.FromArgb(255,172,218);
        using(var g=D.Graphics.FromImage(img))
        using(var ink=new D.SolidBrush(D.Color.FromArgb(17,7,23)))
        using(var plate=new D.SolidBrush(color)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            Petal(g,color,size,variant);
            int pad=Math.Max(2,(int)Math.Round(size*.165)),width=size-2*pad;
            int top=Math.Max(2,(int)Math.Round(size*.245)),height=size-2*top;
            if(value<0){g.FillRectangle(ink,size/4,(size-2)/2,size/2,2);return img;}
            string s=value.ToString(CultureInfo.InvariantCulture);
            int gap=s.Length==3?Math.Max(1,size/16):Math.Max(1,(int)Math.Round(size*.08));
            int digit=s.Length==3?(width-2*gap+1)/3:s.Length==2?(width-gap)/2:size/2;
            int first=s.Length==3?width-2*gap-2*digit:digit;
            int left=s.Length==1?(size-digit)/2:pad;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.SetClip(new D.Rectangle(pad,pad,width,width));
            for(int i=0;i<s.Length;i++){
                int w=i==0?first:digit;
                using(var path=new GraphicsPath())
                using(var font=new D.FontFamily(s[i]=='7'&&variant==2?"Calibri":"Tahoma")){
                    path.AddString(s[i].ToString(),font,(int)D.FontStyle.Bold,128,new D.PointF(0,0),D.StringFormat.GenericTypographic);
                    if(s[i]=='7'&&variant!=2){
                        float thick=variant==1?34:31;
                        path.Reset();
                        path.AddLine(0,0,62,0);
                        path.AddBezier(62,0,46,24,16,55,13,115);
                        if(variant==1){path.Reset();path.AddBezier(0,8,21,0,43,3,63,4);path.AddBezier(63,4,61,31,15,53,18,115);}
                        using(var pen=new D.Pen(D.Color.Black,thick)){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;path.Widen(pen);}
                    }
                    var b=path.GetBounds();
                    float bw=s[i]=='1'&&s.Length!=3?w*.75f:w;
                    float bh=s.Length==3?height-1:height;
                    using(var transform=new D.Drawing2D.Matrix(bw/b.Width,0,0,bh/b.Height,left+(w-bw)/2-b.X*bw/b.Width,(size-bh)/2-b.Y*bh/b.Height)){
                        path.Transform(transform);
                    }
                    using(var edge=new D.Pen(color,size*.094f)){edge.LineJoin=LineJoin.Round;g.DrawPath(edge,path);}
                    g.FillPath(ink,path);
                }
                left+=w+gap;
            }
        }
        return img;
    }
    public static D.Icon Create(int value,bool context){
        using(var img=Pixels(value,Math.Max(16,F.SystemInformation.SmallIconSize.Width),context)){
            var handle=img.GetHicon();
            try{return (D.Icon)D.Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}
        }
    }
}

sealed partial class DesktopMeter {
 const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run",Name="MatrixTokenMeter",Prefs=@"Software\MatrixTokenMeter";
 readonly string exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
 readonly Window win;
 readonly F.NotifyIcon tray=new F.NotifyIcon();
 readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
 Meter data=new Meter();
 bool syncing,context,busy,exiting,fromTray;
 int painted=-2;bool paintedContext;
 DateTime opened;
 D.Icon icon;
 readonly Brush active=(Brush)new BrushConverter().ConvertFromString("#FFACDB"),inactive=(Brush)new BrushConverter().ConvertFromString("#372942");
 T Get<T>(string n)where T:class{return (T)win.FindName(n);}
 void Write(string name,string value){Get<TextBlock>(name).Text=value;}
 static string N(long n){return n.ToString("N0",CultureInfo.GetCultureInfo("uk-UA"));}
 static string Span(Limit l){
    var minutes=l.window_minutes.GetValueOrDefault();
    if(minutes==10080)return "7 днів";
    if(minutes<1)return "Codex";
    return minutes%60==0?(minutes/60)+" год":minutes+" хв";
 }
 static DateTime Next(Limit l){
    long n=l==null?0:l.resets_at.GetValueOrDefault();
    return n<=0||n>253402214400L?DateTime.MinValue:DateTimeOffset.FromUnixTimeSeconds(n).LocalDateTime;
 }
 static int Left(Limit l){
    if(l==null||(Next(l)!=DateTime.MinValue&&Next(l)<=DateTime.Now))return -1;
    return (int)Math.Round(Math.Min(100,Math.Max(0,100-l.used_percent)),MidpointRounding.AwayFromZero);
 }
 static string Percent(int n){return n<0?"—":n+"%";}
 static string ResetText(Limit l){
    DateTime t=Next(l);return t==DateTime.MinValue?"":t<=DateTime.Now?"Очікую на нові дані Codex":"Ліміт оновиться "+t.ToString("dd.MM  HH:mm");
 }
 bool GetAuto(){
    using(var k=Registry.CurrentUser.OpenSubKey(Run)){
       string command=k==null?null:k.GetValue(Name) as string;
       return String.Equals(command,"\""+exe+"\"",StringComparison.OrdinalIgnoreCase)||String.Equals(command,"\""+exe+"\" --silent",StringComparison.OrdinalIgnoreCase);
    }
 }
 void AutoChange(){
    if(syncing)return;
    syncing=true;
    var toggle=Get<CheckBox>("Startup");
    try{
       using(var k=Registry.CurrentUser.CreateSubKey(Run)){
          if(toggle.IsChecked==true)k.SetValue(Name,"\""+exe+"\" --silent");
          else if(GetAuto())k.DeleteValue(Name,false);
       }
       toggle.IsChecked=GetAuto();
    }catch{toggle.IsChecked=toggle.IsChecked!=true;Write("Status","Не вдалося змінити автозапуск. Перевірте права доступу.");}finally{syncing=false;}
 }
 void Mode(bool useContext){if(ShowingLimits)return;
    context=useContext;Highlight();
    if(!busy)Render();
    try{using(var k=Registry.CurrentUser.CreateSubKey(Prefs))k.SetValue("TrayContext",context?1:0);}
    catch{Write("Status","Не вдалося зберегти вибір для наступного запуску.");}
 }
 void Highlight(){
    foreach(string n in new[]{"Quota","Space"}){
       var button=Get<Button>(n);bool pick=(n=="Space")==context;
       button.Background=pick?active:inactive;button.Foreground=pick?inactive:Brushes.White;
       System.Windows.Automation.AutomationProperties.SetHelpText(button,pick?"Вибрано":"Показувати в треї");
    }
 }
 void PaintTray(int q,int c){menuQuota=q;menuSpace=c;if(menu!=null&&menu.IsVisible)SyncMenu();
    bool context=this.context&&!ShowingLimits;int value=context?c:q;
    if(value!=painted||paintedContext!=context){
       D.Icon next=DigitIcon.Create(value,context),old=icon;tray.Icon=next;icon=next;
       if(old!=null)old.Dispose();painted=value;paintedContext=context;
    }
    string text=ShowingLimits?"ChatGPT • Ліміт Codex "+Percent(q):"Codex • Ліміт "+Percent(q)+" • Контекст "+Percent(c);
    if(tray.Text!=text)tray.Text=text;
 }
 void Render(){if(ShowingLimits){RenderOnline();return;}
    bool empty=data.Missing||data.latest==default(DateTime);
    var a=empty||data.limits==null?null:data.limits.primary;
    var b=empty||data.limits==null?null:data.limits.secondary;
    if(b!=null&&b.window_minutes==10080){var tmp=a;a=b;b=tmp;}
    int q=Left(a),c=empty||data.context<=12000?-1:(int)data.Left;
    Write("Model",empty?"Локальні дані":data.model);
    Write("Amount",empty?"—":N(data.thread.Net));
    Write("Input",empty?"—":N(data.thread.NetInput));Write("Cache",empty?"—":N(data.thread.cached_input_tokens));
    Write("Output",empty?"—":N(data.thread.output_tokens));
    Write("Daily",empty||data.count==0?"—":N(data.today.Net));
    Write("Context",Percent(c));Write("WindowSize",c<0?"—":N(data.last.total_tokens)+" / "+N(data.context));
    Write("LimitTitle",a==null?"Ліміт Codex":"Залишок ліміту · "+Span(a));Write("Remaining",Percent(q));
    Get<FrameworkElement>("LimitFill").Width=348*Math.Max(q,0)/100.0;
    Get<FrameworkElement>("ContextFill").Width=348*Math.Max(c,0)/100.0;
    string reset=a==null?"Немає даних про ліміт":ResetText(a);
    if(a!=null)reset+=(reset==""?"":"   ·   ")+"Дані за "+data.limitTime.ToString("dd.MM HH:mm");
    Write("Reset",empty?"Відкрийте Codex і надішліть повідомлення. Дані з’являться автоматично.":reset);
    Get<TextBlock>("Secondary").Visibility=b==null?Visibility.Collapsed:Visibility.Visible;
    if(b!=null)Write("Secondary",Span(b)+"   ·   залишилося "+Percent(Left(b))+(ResetText(b)==""?"":"   ·   "+ResetText(b)));
    Write("Status",data.Missing?"Папку сеансів Codex не знайдено":data.errors>0?"Частина даних недоступна. Оновіть ще раз.":empty?"Очікую на локальні дані Codex":"Запис "+data.latest.ToString("dd.MM HH:mm:ss")+(data.count==0?"":"   ·   Запитів сьогодні — "+N(data.count)));
    PaintTray(q,c);
 }
 async void Update(bool manual=false){
    if(Remote && (DateTime.UtcNow>=nextCheck || (ShowingLimits && manual)))RefreshAccount();
    if(ShowingLimits)return;
    if(busy||exiting)return;busy=true;
    if(manual)Write("Status","Оновлюю дані…");
    var target=data;try{await Task.Run(()=>target.Refresh());if(!ShowingLimits&&!exiting&&target==data){Render();if(manual&&!data.Missing&&data.errors==0&&data.latest!=default(DateTime))Write("Status","Перевірено о "+DateTime.Now.ToString("HH:mm:ss")+"   ·   Останній запис "+data.latest.ToString("HH:mm:ss"));}}
    catch{if(!ShowingLimits&&!exiting){PaintTray(-1,-1);Write("Status","Не вдалося прочитати дані. Натисніть «Дані».");}}
    finally{busy=false;if(target!=data&&!exiting)Update();}
 }
 Window menu;
 int menuQuota=-1,menuSpace=-1;
 T Item<T>(string name) where T:class{return menu.FindName(name) as T;}
 void SyncMenu(){if(menu!=null)Item<Button>("ModeSpace").IsEnabled=!ShowingLimits;
    if(menu==null)return;
    foreach(var name in new[]{"ModeQuota","ModeSpace"}){
        bool selected=(name=="ModeSpace")==(!ShowingLimits&&context);
        var button=Item<Button>(name);
        button.Background=selected?inactive:Brushes.Transparent;
        Item<FrameworkElement>(name+"Tick").Visibility=selected?Visibility.Visible:Visibility.Hidden;
        var label=Percent(name=="ModeSpace"?menuSpace:menuQuota);
        Item<TextBlock>(name+"Pct").Text=label;
        System.Windows.Automation.AutomationProperties.SetHelpText(button,(selected?"Вибрано • ":"")+label);
    }
 }
 void ShowMenu(){
    if(exiting)return;
    if(menu==null){
        using(var stream=typeof(DesktopMeter).Assembly.GetManifestResourceStream("Menu.xaml"))menu=(Window)System.Windows.Markup.XamlReader.Load(stream);
        Item<Button>("Launch").Click+=(s,e)=>{menu.Hide();Popup(false);};
        Item<Button>("ModeQuota").Click+=(s,e)=>{menu.Hide();Mode(false);};
        Item<Button>("ModeSpace").Click+=(s,e)=>{menu.Hide();Mode(true);};
        Item<Button>("StopMeter").Click+=(s,e)=>{menu.Hide();Quit();};
        menu.Deactivated+=(s,e)=>menu.Hide();
        menu.Closing+=(s,e)=>{if(!exiting){e.Cancel=true;menu.Hide();}};
        menu.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;menu.Hide();return;}
            string[] ids={"Launch","ModeQuota","ModeSpace","StopMeter"};
            int index=Array.FindIndex(ids,n=>Item<Button>(n).IsKeyboardFocused);
            switch(e.Key){
              case System.Windows.Input.Key.Down:index=(index+1)%4;break;
              case System.Windows.Input.Key.Up:index=index<0?3:(index+3)%4;break;
              case System.Windows.Input.Key.Home:index=0;break;
              case System.Windows.Input.Key.End:index=3;break;
              default:return;
            }
            e.Handled=true;Item<Button>(ids[index]).Focus();
        };
    }
    SyncMenu();
    var pt=F.Cursor.Position;var area=F.Screen.FromPoint(pt).WorkingArea;
    var handle=new WindowInteropHelper(menu).EnsureHandle();
    var src=HwndSource.FromHwnd(handle);
    var scale=src.CompositionTarget.TransformFromDevice;
    menu.Opacity=0;
    menu.Left=(area.Left+8)*scale.M11;menu.Top=(area.Top+8)*scale.M22;
    menu.Show();menu.UpdateLayout();
    scale=src.CompositionTarget.TransformFromDevice;
    menu.Left=Math.Max((area.Left+6)*scale.M11,Math.Min(pt.X*scale.M11-menu.ActualWidth/2,(area.Right-6)*scale.M11-menu.ActualWidth));
    double top=(pt.Y-8)*scale.M22-menu.ActualHeight;
    if(top<area.Top*scale.M22)top=(pt.Y+8)*scale.M22;
    menu.Top=Math.Max((area.Top+6)*scale.M22,Math.Min(top,(area.Bottom-6)*scale.M22-menu.ActualHeight));
    menu.Opacity=1;menu.Activate();Update();
 }

 void FitHeight(){
    if(!win.IsVisible)return;
    var hwnd=new WindowInteropHelper(win).Handle;
    var area=F.Screen.FromHandle(hwnd).WorkingArea;
    var scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
    win.MaxHeight=Math.Max(160,Math.Floor((area.Bottom-4)*scale.M22-win.Top));
 }
 void Popup(bool trayMode){if(menu!=null)menu.Hide();
    if(exiting)return;
    fromTray=trayMode;opened=DateTime.UtcNow;
    syncing=true;try{Get<CheckBox>("Startup").IsChecked=GetAuto();}catch{Get<CheckBox>("Startup").IsEnabled=false;}finally{syncing=false;}
    if(win.IsVisible){win.Activate();Update();return;}
    var pt=F.Cursor.Position;var area=F.Screen.FromPoint(pt).WorkingArea;
    var h=new WindowInteropHelper(win).EnsureHandle();
    var matrix=HwndSource.FromHwnd(h).CompositionTarget.TransformFromDevice;
    win.Left=(area.Left+8)*matrix.M11;win.Top=(area.Top+8)*matrix.M22;
    win.MaxHeight=Math.Max(160,Math.Floor((area.Height-12)*matrix.M22));
    win.Opacity=0;win.Show();win.UpdateLayout();
    matrix=HwndSource.FromHwnd(h).CompositionTarget.TransformFromDevice;
    win.Left=Math.Max((area.Left+5)*matrix.M11,Math.Min(pt.X*matrix.M11-win.ActualWidth/2,(area.Right-7)*matrix.M11-win.ActualWidth));
    win.Top=Math.Max((area.Top+5)*matrix.M22,Math.Min((pt.Y-8)*matrix.M22-win.ActualHeight,(area.Bottom-7)*matrix.M22-win.ActualHeight));
    FitHeight();win.Opacity=1;win.Activate();Update();
 }
 void Quit(){
    if(exiting)return;exiting=true;if(account!=null){account.Dispose();account=null;}if(checking!=null)checking.Cancel();timer.Stop();tray.Visible=false;tray.Dispose();if(icon!=null)icon.Dispose();Application.Current.Shutdown();
 }

 string alternate="";
 bool custom;
 void SetSource(string path,bool other){
    alternate=path??"";custom=other;
    data=new Meter(custom?alternate:null);
    Get<Button>("Profiles").Content=custom?"Профіль 2":"Основний";
    Write("Amount","—");Write("Model","Читаю…");Write("Remaining","—");
    foreach(string field in new[]{"Input","Output","Cache","WindowSize","Context","Daily","Reset","Secondary"})Write(field,"—");
    Get<FrameworkElement>("LimitFill").Width=0;Get<FrameworkElement>("ContextFill").Width=0;
    PaintTray(-1,-1);
 }
 void ReadSource(){
    string stored;
    try{stored=Registry.GetValue(@"HKEY_CURRENT_USER\"+Prefs,"SessionFolder","") as string??"";}
    catch{stored="!";}
    SetSource(stored.TrimStart('!'),stored.StartsWith("!"));
 }
 void EditSource(bool show){
    Get<FrameworkElement>("Details").Visibility=show?Visibility.Collapsed:Visibility.Visible;
    Get<FrameworkElement>("Settings").Visibility=show?Visibility.Visible:Visibility.Collapsed;
    Get<Button>("Profiles").Visibility=(show||ShowingLimits)?Visibility.Collapsed:Visibility.Visible;
    if(show){
        fromTray=false;
        Get<TextBox>("PathBox").Text=alternate;
        Write("DefaultFolder",Meter.DefaultFolder());
        Write("ProfileMessage",custom?"Вибрано профіль 2":"Вибрано основний профіль");
        Get<TextBox>("PathBox").Focus();
    }
    Get<ScrollViewer>("ContentScroll").ScrollToTop();
 }
 void Commit(bool other,bool forget){
    string path=forget?"":Get<TextBox>("PathBox").Text.Trim().Trim('"').TrimEnd('\\','/').Replace('/','\\');
    if(!String.IsNullOrEmpty(path)&&!path.EndsWith(@"\sessions",StringComparison.OrdinalIgnoreCase))path+=@"\sessions";
    if((other||(!String.IsNullOrEmpty(path)&&path!=alternate))&&!Meter.Safe(path,true)){
       Write("ProfileMessage","Виберіть локальну папку sessions або папку, що її містить. Мережеві шляхи й посилання не підтримуються.");return;
    }
    if(other&&String.Equals(path,Meter.DefaultFolder(),StringComparison.OrdinalIgnoreCase)){
        Write("ProfileMessage","Це основний профіль. Виберіть іншу папку sessions.");return;
    }
    try{using(var key=Registry.CurrentUser.CreateSubKey(Prefs)){
        if(path=="")key.DeleteValue("SessionFolder",false);
        else key.SetValue("SessionFolder",(other?"!":"")+path,RegistryValueKind.String);
    }}catch{Write("ProfileMessage","Не вдалося зберегти вибір у профілі Windows.");return;}
    SetSource(path,other);EditSource(false);Update(true);
 }

 const string RepoDefault="Secowl/MatrixTokenMeter";
 static bool AllowedRepo(string repo){
    return !String.IsNullOrEmpty(repo)&&System.Text.RegularExpressions.Regex.IsMatch(repo,@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_][a-zA-Z0-9._-]{0,99}\z");
 }
 void OpenReleases(){
    var box=Get<TextBox>("Repository");
    string repo=box.Text.Trim().TrimEnd('/');
    const string prefix="https://github.com/";
    if(repo.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))repo=repo.Substring(prefix.Length);
    if(!AllowedRepo(repo)){Write("ProfileMessage","Укажіть адресу https://github.com/owner/repo без параметрів. Не вводьте паролів або ключів.");return;}
    try{
       string url=prefix+repo+"/releases/latest";
       System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});
       using(var key=Registry.CurrentUser.CreateSubKey(Prefs))key.SetValue("ReleasesRepo",repo);
       box.Text=repo;Write("ProfileMessage","Посилання передано браузеру. Перед завантаженням перевірте власника проєкту.");
    }catch{Write("ProfileMessage","Не вдалося відкрити сторінку або зберегти адресу.");}
 }

 void SetupProfiles(){
    Get<Button>("Releases").Click+=(s,e)=>OpenReleases();
    string repo=RepoDefault;
    try{repo=Registry.GetValue(@"HKEY_CURRENT_USER\"+Prefs,"ReleasesRepo",RepoDefault) as string;}catch{}
    Get<TextBox>("Repository").Text=AllowedRepo(repo)?repo:RepoDefault;
    ReadSource();
    Get<Button>("Profiles").Click+=(s,e)=>EditSource(true);
    Get<Button>("CancelSource").Click+=(s,e)=>EditSource(false);
    Get<Button>("DefaultSource").Click+=(s,e)=>{Get<TextBox>("PathBox").Text=alternate;Commit(false,false);};
    Get<Button>("OtherSource").Click+=(s,e)=>Commit(true,false);
    Get<Button>("Forget").Click+=(s,e)=>Commit(false,true);
    Get<Button>("Browse").Click+=(s,e)=>{
        using(var f=new F.FolderBrowserDialog{Description="Папка sessions другого профілю Codex",ShowNewFolderButton=false}){
            if(f.ShowDialog()==F.DialogResult.OK)Get<TextBox>("PathBox").Text=f.SelectedPath;
        }
    };
 }

 DesktopMeter(){
    using(var s=typeof(DesktopMeter).Assembly.GetManifestResourceStream("Window.xaml"))win=(Window)System.Windows.Markup.XamlReader.Load(s);
    Get<Grid>("SnowHost").Children.Add(new WinterSnow());
    try{context=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\"+Prefs,"TrayContext",0))==1;}catch{}
    SetupProfiles();SetupUpgrade();SetupLogin();Highlight();
    Get<Button>("Space").Click+=(s,e)=>Mode(true);
    Get<Button>("Quota").Click+=(s,e)=>Mode(false);
    Get<Button>("Reload").Click+=(s,e)=>Update(true);
    Get<Button>("Exit").Click+=(s,e)=>Quit();
    Get<Button>("HideMeter").Click+=(s,e)=>win.Hide();
    Get<CheckBox>("Startup").Checked+=(s,e)=>AutoChange();Get<CheckBox>("Startup").Unchecked+=(s,e)=>AutoChange();
    Get<DockPanel>("Header").MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==System.Windows.Input.MouseButtonState.Pressed){win.DragMove();FitHeight();}};
    win.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){if(Get<FrameworkElement>("Settings").IsVisible)EditSource(false);else win.Hide();}if(e.Key==System.Windows.Input.Key.F5)Update(true);};
    win.Deactivated+=(s,e)=>{if(fromTray&&(DateTime.UtcNow-opened).TotalMilliseconds>200)win.Hide();};
    win.Closing+=(s,e)=>{if(!exiting){e.Cancel=true;win.Hide();}};
    tray.MouseClick+=(s,e)=>{if(e.Button==F.MouseButtons.Right)ShowMenu();else if(e.Button==F.MouseButtons.Left){if(win.IsVisible)win.Hide();else Popup(true);}};
    PaintTray(-1,-1);tray.Visible=true;
    timer.Tick+=(s,e)=>Update();timer.Start();
 }
 [STAThread]static int Main(string[] args){
    System.Threading.Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("uk-UA");bool first;
    using(var mutex=new System.Threading.Mutex(true,@"Local\MatrixTokenMeter",out first))
    using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\MatrixTokenMeterShow")){
        if(!first){signal.Set();return 0;}
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var meter=new DesktopMeter();
        var wait=System.Threading.ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>app.Dispatcher.BeginInvoke(new Action(()=>{meter.EditSource(false);meter.Popup(false);})),null,-1,false);
        app.Startup+=(s,e)=>{if(args.Contains("--silent"))meter.Update();else meter.Popup(false);Upgrade.Started(args,meter.UpdateStatus);};
        app.SessionEnding+=(s,e)=>meter.Quit();
        app.Run();wait.Unregister(null);
    } return Upgrade.Finish(); } }

// Non-interactive decoration. Only invalidate the snow layer while the popup is visible.
sealed class WinterSnow : FrameworkElement {
    readonly DispatcherTimer tick = new DispatcherTimer(DispatcherPriority.Background);
    readonly System.Diagnostics.Stopwatch elapsed = new System.Diagnostics.Stopwatch();
    readonly SolidColorBrush[] ink = new SolidColorBrush[3];
    readonly Geometry star;
    readonly ImageSource cap=SnowBank(true), baseSnow=SnowBank(false);
    RectangleGeometry mask;
    public WinterSnow(){
        IsHitTestVisible=false; Focusable=false;
        var shape=new GeometryGroup{FillRule=FillRule.Nonzero};
        for(int arm=0;arm<6;arm++){
            var spoke=Geometry.Parse("M-.72,0 L-.61,-3 L-2.6,-5.5 L-.56,-4.2 L0,-8.6 L.56,-4.2 L2.6,-5.5 L.61,-3 L.72,0 Z").Clone();
            spoke.Transform=new RotateTransform(arm*60);
            shape.Children.Add(spoke);
        }
        shape.Freeze();star=shape;
        for(int i=0;i<3;i++){
            ink[i]=new SolidColorBrush(Color.FromArgb((byte)(99+i*59),196,136,255));
            ink[i].Freeze();
        }
        tick.Interval=TimeSpan.FromMilliseconds(33);
        tick.Tick+=(s,e)=>InvalidateVisual();
        IsVisibleChanged+=(s,e)=>Motion();
        Loaded+=(s,e)=>Motion();
        Unloaded+=(s,e)=>Stop();
        SizeChanged+=(s,e)=>{mask=new RectangleGeometry(new Rect(0,16,ActualWidth,Math.Max(0,ActualHeight-16)),27,27);mask.Freeze();InvalidateVisual();};
    }
    void Stop(){tick.Stop();elapsed.Stop();}
    void Motion(){
        if(IsLoaded && IsVisible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast){
            elapsed.Start();tick.Start();
        }else Stop();
    }
    // Build once at 2x resolution. Smoothly fuse overlapping drifts and light their surface normals.
    static double Unit(double v){return Math.Min(1,Math.Max(0,v));}
    static byte Channel(double v){return (byte)Math.Min(255,Math.Max(0,v));}
    static ImageSource SnowBank(bool top){
        const int w=816,h=88;
        var depth=new double[w*h];
        var pixels=new byte[w*h*4];
        var rng=new Random(top?31:83);
        // x, y, horizontal radius, vertical radius, depth
        double[,] lumps=top?new double[,]{
            {12,24,9,7,7},{24,19,17,9,9},{46,16,25,12,13},{62,14,24,12,12},
            {86,18,24,8,9},{113,19,31,6,7},{136,16,21,9,10},{157,17,18,7,8},
            {186,19,34,6,7},{218,18,21,7,7},{241,16,25,9,10},{271,13,32,12,14},
            {296,16,23,11,11},{320,18,24,7,8},{350,16,26,9,10},{373,18,20,8,10},
            {389,20,14,9,8},{398,26,7,8,6},
            {24,22,10,6,10},{75,20,17,7,12},{144,21,12,7,9},{211,21,13,5,7},
            {254,20,14,7,12},{286,22,19,7,12},{367,21,15,6,10}
        }:new double[,]{
            {18,37,24,10,9},{41,38,23,12,11},{65,40,24,9,9},{99,43,31,7,7},
            {139,44,31,5,5},{203,47,96,5,4},{278,44,38,6,6},{307,42,25,7,6},
            {340,39,30,9,9},{366,37,23,11,11},{392,35,20,10,9}
        };
        for(int k=0;k<lumps.GetLength(0);k++){
            double cx=lumps[k,0],cy=lumps[k,1],rx=lumps[k,2],ry=lumps[k,3],rz=lumps[k,4];
            for(int x=Math.Max(0,(int)(2*(cx-rx-2)));x<Math.Min(w,2*(cx+rx+2));x++){
                double u=(x*.5-cx)/rx;
                double rise=.43*Math.Sin(x*.096)+.13*Math.Sin(x*.34)+.11*rng.NextDouble();
                for(int y=0;y<h;y++){
                    double v=(y*.5-cy+rise)/ry;
                    double q=(1-u*u-v*v)*rz*rz;
                    if(q<=0)continue;
                    int i=x+y*w;
                    double a=depth[i],b=Math.Sqrt(q);
                    double f=Math.Max(0,1-Math.Abs(a-b)/3);
                    depth[i]=Math.Max(a,b)+.75*f*f;
                }
            }
        }
        for(int y=0;y<h;y++)for(int x=1;x<w-1;x++){
            int i=x+y*w,p=i*4;
            double z=depth[i];
            if(z<=0){
                if(top && y>8){
                    for(int d=1;d<=Math.Min(y,16);d++)if(depth[i-d*w]>0){
                        pixels[p+3]=(byte)(174*Math.Exp(-d*.18));break;
                    }
                }
                continue;
            }
            double dx=depth[i+1]-depth[i-1],dy=depth[y==h-1?i:i+w]-depth[y==0?i:i-w];
            double light=(.48*dx+.79*dy+.42)/Math.Sqrt(1+dx*dx+dy*dy);
            double shade=Unit((.90-light)*.82),rim=Math.Exp(-z*.9);
            double grain=(rng.NextDouble()-.5)*8+(rng.NextDouble()>.987?38:0);
            double shadow=shade*shade;
            pixels[p+2]=Channel(255-7*shade-63*shadow+grain+rim*25);
            pixels[p+1]=Channel(254-84*shade-52*shadow+grain+rim*33);
            pixels[p]=Channel(255-23*shade-32*shadow+grain+rim*26);
            pixels[p+3]=255;
        }
        var img=System.Windows.Media.Imaging.BitmapSource.Create(w,h,192,192,PixelFormats.Bgra32,null,pixels,w*4);
        img.Freeze();return img;
    }
    protected override void OnRender(DrawingContext dc){
        if(mask==null || ActualHeight<42 || SystemParameters.HighContrast)return;
        dc.PushClip(mask);
        double t=elapsed.Elapsed.TotalSeconds;
        int count=Math.Max(9,(int)(ActualHeight/16));
        for(int j=0;j<count;j++){
            int depth=j%3;
            double y=(ActualHeight*((.318+j*.618033989)%1)+t*(14+7*depth+j%5))%ActualHeight;
            double x=ActualWidth*((.045+j*.381966011+j*j*.037)%1)+11*Math.Sin(t*.73+j*2.43);
            double scale=.52+.21*depth;
            if(j%5==0){
                double side=8.5+2.1*Math.Sin(t*.92+j);
                x=j%2==0?side:ActualWidth-side;
                scale=.88+.10*depth;
            }else scale*=.91;
            var tr=System.Windows.Media.Matrix.Identity;tr.Scale(scale,scale);tr.Rotate(t*(j%2==0?19:-17)+j*41);tr.Translate(x,y);
            dc.PushTransform(new MatrixTransform(tr));
            dc.DrawGeometry(ink[j%5==0 ? 1+j%2 : 0],null,star);
            dc.Pop();
        }
        dc.DrawImage(baseSnow,new Rect(0,ActualHeight-44,ActualWidth,44));dc.Pop();
        dc.DrawImage(cap,new Rect(0,0,ActualWidth,44));
    }
}
