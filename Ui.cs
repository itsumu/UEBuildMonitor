using System;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

internal enum Result { Success, Failed, Cancelled, Unsuccessful, Ended }
internal enum Phase { Preparing, Scheduling, Headers, Planning, UpToDate }

internal static class Ui
{
    const string Key=@"Software\UEBuildMonitor";
    internal static string Preference { get; private set; }
    internal static bool Chinese { get; private set; }

    internal static void Select(string preference, CultureInfo culture)
    {
        Preference=preference=="zh-CN" || preference=="en" ? preference : "auto";
        Chinese=Preference=="zh-CN" || (Preference=="auto" && culture.TwoLetterISOLanguageName=="zh");
    }

    internal static void Load()
    {
        string value=null;
        try { value=Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,"Language",null) as string; }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
        catch (System.Security.SecurityException) {}
        Select(value,CultureInfo.CurrentUICulture);
    }

    internal static void Save()
    {
        using(var key=Registry.CurrentUser.CreateSubKey(Key))
            if(Preference=="auto") key.DeleteValue("Language",false);
            else key.SetValue("Language",Preference);
    }

    internal static string T(string en,string zh) { return Chinese ? zh : en; }

    internal static string Activity(int count)
    {
        if(count==0) return T("Waiting for UE builds","等待 UE 编译");
        return count+T(count==1 ? " active build" : " active builds"," 个构建进行中");
    }

    internal static string Status(Result result)
    {
        switch(result)
        {
            case Result.Success: return T("Succeeded","成功");
            case Result.Failed: return T("Failed","失败");
            case Result.Cancelled: return T("Cancelled","已取消");
            case Result.Unsuccessful: return T("Unsuccessful","未成功");
            default: return T("Ended","已结束");
        }
    }

    internal static string Detail(Build job)
    {
        if(job.End!=default(DateTime) && job.Status!=Result.Success && job.Log!=null)
            return T("Double-click to open the build log","双击查看构建日志");
        if(job.Dispatched>0 && !job.Status.HasValue)
            return String.Format(T("Sent {0:N0}  ·  {1}","已派发 {0:N0}  ·  {1}"),job.Dispatched,job.Detail ?? "BK");
        if(job.Detail!=null)
        {
            if(!Chinese) return job.Detail;
            int i=job.Detail.IndexOf(' ');
            string action=i<0 ? job.Detail : job.Detail.Substring(0,i);
            string tail=i<0 ? "" : job.Detail.Substring(i);
            switch(action)
            {
                case "Compile": return "编译"+tail;
                case "Link": return "链接"+tail;
                case "Copy": return "复制"+tail;
                case "WriteMetadata": return "写入元数据"+tail;
                case "Resource": return "编译资源"+tail;
                default: return job.Detail;
            }
        }
        if(job.End!=default(DateTime) && job.Stage!=Phase.UpToDate && job.Status.HasValue)
            return Status(job.Status.Value);
        switch(job.Stage)
        {
            case Phase.Scheduling: return T("Scheduling actions…","正在分配编译任务…");
            case Phase.Headers: return T("Generating reflection code…","正在生成反射代码…");
            case Phase.Planning: return T("Creating build plan…","正在生成构建计划…");
            case Phase.UpToDate: return T("Target is up to date","已是最新版本");
            default: return T("Preparing build…","正在准备构建…");
        }
    }

    internal static string TimeInfo(Build job)
    {
        double seconds=Math.Max(0,((job.End==default(DateTime)?DateTime.Now:job.End)-job.Start).TotalSeconds);
        string time=String.Format("{0:00}:{1:00}",(int)seconds/60,(int)seconds%60);
        if(job.Status.HasValue) return Status(job.Status.Value)+"  ·  "+time;
        if(job.Done<3 || seconds<5 || job.Done>=job.Total) return T("Elapsed ","已用 ")+time;
        double left=seconds*(job.Total-job.Done)/job.Done;
        if(left<60) return T("<1 min left","剩余 <1 分");
        return String.Format(T("~{0} min left","剩余约 {0} 分"),Math.Ceiling(left/60));
    }
}
