using System;
using System.IO;
using System.Web.Script.Serialization;
class Checks{
 [STAThread] static int Main(){
    using(var stream=typeof(Checks).Assembly.GetManifestResourceStream("Window.xaml")){
        var w=(System.Windows.Window)System.Windows.Markup.XamlReader.Load(stream);
        var host=w.FindName("SnowHost") as System.Windows.Controls.Grid;
        var snow=new WinterSnow();
        if(host==null||snow.IsHitTestVisible||snow.Focusable)return 16;
        host.Children.Add(snow);
        w.Close();
        Console.WriteLine("Passed: winter popup loads and snow ignores input.");
    }
    if(Upgrade.Parse("v1.10.0")<=Upgrade.Parse("v1.9.9"))return 10;
    foreach(var tag in new[]{"../v1.0.0","v1.2.3-beta","1.0.0","v0.01.2","v1.0.0/evil"}){
        try{Upgrade.Parse(tag);return 11;}catch(InvalidDataException){}
    }
    var data=new byte[]{1,2,3};string hash=Upgrade.Hash(data),sum=hash+"  MatrixTokenMeter.exe";
    if(!Upgrade.Verified(data,"sha256:"+hash,sum)||Upgrade.Verified(data,"sha256:"+hash,sum+"x")||Upgrade.Verified(new byte[]{4},"sha256:"+hash,sum))return 12;
    Console.WriteLine("Passed: version ordering, tag validation and SHA-256 checks.");
    var serializer=new JavaScriptSerializer();
    var login=serializer.Deserialize<System.Collections.Generic.Dictionary<string,object>>(serializer.Serialize(MeterAccount.LoginOptions()));
    if(!Object.Equals(login["type"],"chatgpt")||!Object.Equals(login["useHostedLoginSuccessPage"],true)||!Object.Equals(login["appBrand"],"codex"))return 15;
    Console.WriteLine("Passed: hosted login success page requested.");
    var sample=new System.Collections.Generic.Dictionary<string,object>{{"usedPercent",30},{"windowDurationMins",10080},{"resetsAt",1798321861L}};
    var limit=MeterAccount.Window(sample);
    if(limit.used_percent!=30||limit.window_minutes!=10080||limit.resets_at!=1798321861L||MeterAccount.Window(null)!=null)return 13;
    sample["usedPercent"]=101;
    try{MeterAccount.Window(sample);return 14;}catch(InvalidDataException){}
    Console.WriteLine("Passed: ChatGPT limit parsing and out-of-range rejection.");
    var temp=Path.Combine(Path.GetTempPath(),"meter-"+Guid.NewGuid().ToString("N"));
    string a=Path.Combine(temp,"A","sessions"),b=Path.Combine(temp,"B","sessions");
    Directory.CreateDirectory(a);Directory.CreateDirectory(b);
    var log=Path.Combine(a,"rollout-sample.jsonl");
    try{
        if(Meter.Safe(@"\\invalid\path\sessions",false)||Meter.Safe("sessions",true))return 1;
        var test=new Meter(a);
        test.Refresh();if(test.latest!=default(DateTime))return 2;
        var evt=new {timestamp=DateTime.UtcNow.ToString("o"),type="event_msg",payload=new {type="token_count",info=new {model_context_window=258400,last_token_usage=new {total_tokens=134320},total_token_usage=new {input_tokens=1000,cached_input_tokens=200,output_tokens=40}}}};
        File.WriteAllText(log,new JavaScriptSerializer().Serialize(evt)+"\n");
        test.Refresh();test.Refresh();
        if(test.thread.Net!=840||test.Left!=50||test.errors>0)return 3;
        var other=new Meter(b);other.Refresh();
        if(other.thread.Net!=0||other.latest!=default(DateTime))return 4;
        File.Delete(log);test.Refresh();if(test.latest!=default(DateTime))return 5;
        Console.WriteLine("Passed: local folder validation, counters, refresh, profile isolation, missing logs.");
        return 0;
    }finally{
        if(File.Exists(log))File.Delete(log);
        Directory.Delete(a);Directory.Delete(b);Directory.Delete(Path.GetDirectoryName(a));Directory.Delete(Path.GetDirectoryName(b));Directory.Delete(temp);
    }
 }
}