using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
class Tests
{
    static void Check(bool ok, string name) { Console.WriteLine((ok?"PASS ":"FAIL ")+name); if(!ok) Environment.ExitCode=1; }
    static Build Parse(string args) { return Build.Identify(1,DateTime.Now,@"D:\UE 5\Engine\Binaries\ThirdParty\DotNet\8\dotnet.exe","dotnet \"..\\..\\Engine\\Binaries\\DotNET\\UnrealBuildTool\\UnrealBuildTool.dll\" "+args); }
    static void TestDistributedProgress()
    {
        var job=Parse("ExampleEditor Win64 Development");
        job.Parse("Using Parallel executor to run 500 action(s)");
        job.Parse("1> [bk_ubt_tool] [120/500] cl.exe Module.Example.cpp.obj.rsp");
        Check(job.Dispatched==120 && job.Done==0 && job.Detail=="Module.Example.cpp","dispatch is not completion");
        job.ParseBk("I0123 ubttool.go:587] UBTTool: running : 40, finished : 80, total : 500");
        job.ParseBk("UBTTool: sent cmd:[cl.exe @../Build/Module.Next.cpp.obj.rsp]");
        Check(job.Done==80 && job.Dispatched==121 && job.Detail=="Module.Next.cpp","BK summary and next action");
        job.ParseBk("UBTTool: running : 1, finished : 90, total : 400");
        Check(job.Done==80 && job.Total==500,"ignore unrelated summary");
        job.ParseBk("UBTTool: running : 30, finished : 470, total : 500");
        Check(job.Dispatched==500 && job.Done==470 && !job.Status.HasValue,"last batch still running");
        job.Parse("Result: Failed");
        Check(job.Status==Result.Failed && job.Done==470,"UBT determines final result");
    }

    static void TestLanguages()
    {
        var zh=System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        var en=System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var job=new Build { Start=DateTime.Now.AddSeconds(-10) };
        Ui.Select("auto",zh);
        Check(Ui.Chinese && Ui.Detail(job)=="正在准备构建…" && Ui.Activity(2)=="2 个构建进行中","Chinese system default");
        job.Parse("Creating makefile for Test");
        Ui.Select("en",zh);
        Check(Ui.Detail(job)=="Creating build plan…" && Ui.Activity(1)=="1 active build" && Ui.Activity(2)=="2 active builds","English override and plurals");
        job.Parse("[3/5] Compile [x64] Example.cpp");
        Check(Ui.Detail(job)=="Compile Example.cpp" && Ui.TimeInfo(job)=="<1 min left","English action and ETA");
        Ui.Select("zh-CN",en);
        Check(Ui.Detail(job)=="编译 Example.cpp" && Ui.TimeInfo(job)=="剩余 <1 分","live language switch");
        job.Parse("Result: Succeeded");
        Check(job.Status==Result.Success && Ui.TimeInfo(job).StartsWith("成功"),"Chinese success");
        Ui.Select("auto",en);
        Check(!Ui.Chinese && Ui.TimeInfo(job).StartsWith("Succeeded") && job.Status==Result.Success,"language-independent result");
        job.Parse("Result: Canceled");
        Check(job.Status==Result.Cancelled && Ui.TimeInfo(job).StartsWith("Cancelled"),"cancelled build");
        Ui.Select(null,System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        Check(!Ui.Chinese && Ui.Preference=="auto","fallback language");
    }

    static void Main(string[] args)
    {
        if (args.Length>0 && args[0]=="--fixture")
        {
            string log=args[4].Substring(5);
            File.WriteAllText(log,"[1/3] Compile [x64] "+args[1]+".cpp\n");
            // Keep both logs live until the detector has observed both jobs.
            if (!SpinWait.SpinUntil(()=>File.Exists("finish"),30000)) { Environment.ExitCode=2; return; }
            File.AppendAllText(log,args[1]=="Alpha" ? "[3/3] Link Alpha.dll\nResult: Succeeded\n" : "Result: Failed\n");
            return;
        }
        if (args.Length>0 && args[0]=="--watch")
        {
            using(var detector=new Detector())
            {
                var until=DateTime.Now.AddSeconds(25);
                while(DateTime.Now<until)
                {
                    foreach(var job in detector.Poll())
                    {
                        Console.WriteLine("{0} {1} {2} {3} {4} {5}", job.Id,job.Target,job.Done,job.Total,job.Status,job.Log);
                        if(job.End!=default(DateTime) && job.Target==args[1]) { Check(job.Status==Result.Success && job.Log!=null,"detected real UBT"); return; }
                    }
                    Thread.Sleep(300);
                }
                Check(false,"timeout");
            }
            return;
        }
        TestLanguages();
        TestDistributedProgress();
        var b=Parse("GameEditor Win64 Development -WaitMutex");
        Check(b.Target=="GameEditor" && b.Paths[0]==@"D:\UE 5\Engine\Programs\UnrealBuildTool\Log.txt","bundled dotnet");
        var a=Build.Identify(1,DateTime.Now,@"C:\Program Files\dotnet\dotnet.exe","\"C:\\Program Files\\dotnet\\dotnet.exe\" \"F:\\An Engine\\Engine\\Binaries\\DotNET\\UnrealBuildTool\\UnrealBuildTool.dll\" -Target=\"MyProjEditor Linux Development\" -Target=\"ShaderCompileWorker Win64 Development\"");
        Check(a.Target=="MyProjEditor" && a.Paths[0]==@"F:\An Engine\Engine\Programs\UnrealBuildTool\Log.txt","multiple targets, absolute dll");
        Check(Build.Identify(1,DateTime.Now,null,@"D:\UE\Engine\Binaries\DotNET\UnrealBuildTool.exe UE4Editor Win64 Development").Target=="UE4Editor","native executable");
        Check(Parse("-Mode=QueryTargets")==null && Parse("-ProjectFiles")==null && Parse("-Mode=GenerateProjectFiles")==null,"exclude non-build modes");
        Check(Parse("Game Win64 Development -Log=\"D:\\Logs here\\abc.txt\"").Paths[0]==@"D:\Logs here\abc.txt","quoted log");
        Check(Parse("Game Win64 Development \"-Log=D:\\Logs here\\abc.txt\"").Paths[0]==@"D:\Logs here\abc.txt","quoted argument");
        Check(Parse("Game Win64 Development -Log=D:\\Logs\\abc.txt -Project=\"C:\\Test\\ABC.uproject\"").Paths[0]==@"D:\Logs\abc.txt","unquoted log");
        string temp=Path.GetTempFileName();
        try {
            b.Paths=new[]{temp};
            File.WriteAllText(temp,"Using Unreal Build Accelerator local executor to run 42 action(s)\n[2/42] Compile [x64] A.cpp\n[3/42] Li");
            b.Read(false);
            Check(b.Done==2 && b.Total==42 && b.Detail=="Compile A.cpp","partial line");
            File.AppendAllText(temp,"nk Test.dll [NoUba]\n");
            b.Read(false);
            Check(b.Done==3 && b.Detail=="Link Test.dll","appended action");
            File.WriteAllText(temp,"[1/5] Copy A\nResult: Failed (Error)");
            b.Finish(1);
            Check(b.Status==Result.Failed && b.Done==1 && b.Total==5,"rotation and failure");
            File.WriteAllText(temp,"[5/5] Copy B\n");
            a.Paths=new[]{temp};
            a.Finish(null);
            Check(a.Status==Result.Ended,"no false success");
        } finally {File.Delete(temp);}
        string folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString())).FullName;
        string fixture=Path.Combine(folder,"UnrealBuildTool.exe");
        File.Copy(typeof(Tests).Assembly.Location,fixture);
        using(var detector=new Detector())
        {
            var children=new[]{"Alpha","Beta"}.Select(x=>Process.Start(new ProcessStartInfo(fixture,"--fixture "+x+" Win64 Development -Log=\""+Path.Combine(folder,x+".txt")+"\""){WorkingDirectory=folder,CreateNoWindow=true,UseShellExecute=false})).ToArray();
            var ids=children.Select(x=>x.Id).ToArray();
            bool concurrent=false,success=false,failure=false;
            string finish=Path.Combine(folder,"finish");
            for(int i=0;i<150 && !(success && failure);i++)
            {
                var jobs=detector.Poll().Where(x=>ids.Contains(x.Id)).ToList();
                concurrent|=jobs.Count==2 && jobs.All(x=>x.Done==1 && x.Detail.Contains(x.Target+".cpp"));
                if(concurrent && !File.Exists(finish)) File.WriteAllText(finish,"");
                success|=jobs.Any(x=>x.Target=="Alpha" && x.Status==Result.Success && x.End!=default(DateTime));
                failure|=jobs.Any(x=>x.Target=="Beta" && x.Status==Result.Failed && x.End!=default(DateTime));
                Thread.Sleep(100);
            }
            File.WriteAllText(finish,"");
            foreach(var child in children) { child.WaitForExit(); child.Dispose(); }
            File.Delete(finish);
            Check(concurrent,"concurrent process isolation");
            Check(success && failure,"independent results");
        }
        File.Delete(fixture); File.Delete(Path.Combine(folder,"Alpha.txt")); File.Delete(Path.Combine(folder,"Beta.txt")); Directory.Delete(folder);
        foreach(string file in args)
        {
            b=Parse("Game Win64 Development");
            foreach(var l in File.ReadLines(file)) b.Parse(l);
            Check(b.Done>0 && b.Done==b.Total && b.Status==Result.Success,Path.GetFileName(file)+" "+b.Done+"/"+b.Total);
        }
    }
}
