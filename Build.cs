using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal sealed class Build
{
    internal int Id, Done, Total;
    internal DateTime Start, End;
    internal string Target, Detail = "正在准备构建…", Log, Status;
    internal string[] Paths;
    internal long Offset;
    internal Build Snapshot() { return (Build)MemberwiseClone(); }
    string pending = "";
    static readonly Regex ActionLine = new Regex(@"^\s*(?:\d+>)?\[\s*(\d+)\s*/\s*(\d+)\]\s+(.+)");
    static readonly Regex CountLine = new Regex(@"(?:run|Building|Executing|Performing)\s+(\d+)\s+actions?\b", RegexOptions.IgnoreCase);
    static readonly Regex ResultLine = new Regex(@"^Result:\s*(\S+)", RegexOptions.IgnoreCase);

    internal static Build Identify(int pid, DateTime start, string exe, string cmd)
    {
        if (String.IsNullOrEmpty(cmd)) return null;
        var ubt = Regex.Match(cmd, @"(?:^|[\\/""\s])UnrealBuildTool\.(dll|exe)""?(?:\s+|$)", RegexOptions.IgnoreCase);
        if (!ubt.Success) return null;
        string args = cmd.Substring(ubt.Index + ubt.Length);
        if (Regex.IsMatch(args, @"(?:^|\s)-(?:Mode=(?!Build\b)|ProjectFiles\b|GenerateProjectFiles\b|Clean\b|Help\b|Version\b|QueryTargets\b|WriteProjectFiles\b)", RegexOptions.IgnoreCase)) return null;
        var name = Regex.Match(args, @"(?:^|\s)(?:-Target(?:Name)?=)?""?([\w.+-]+)\s+(?:Win\d+|Mac|Linux\w*|Android|IOS|TVOS|VisionOS|Xbox\w*|PS\d|Switch\w*)\b", RegexOptions.IgnoreCase);
        if (!name.Success) name = Regex.Match(args, @"(?:^|\s)-Target(?:Name)?=""?([\w.]+)", RegexOptions.IgnoreCase);
        var project = Regex.Match(args, @"(?:^|[\\/= ""])([^\\/""\r\n]+)\.uproject\b", RegexOptions.IgnoreCase);
        string target = name.Success ? name.Groups[1].Value : project.Success ? project.Groups[1].Value : "Unreal Build";
        var paths = new List<string>();
        var log = Regex.Match(args, @"(?:^|\s)(?:""-Log(?:File)?=([^""]+)""|-Log(?:File)?=(?:""([^""]+)""|(\S+)))", RegexOptions.IgnoreCase);
        string root = null;
        foreach (var s in new[]{cmd.Substring(0, ubt.Index).Replace('/','\\'), (exe ?? "").Replace('/','\\')})
        {
            var m = Regex.Match(s, @"([A-Za-z]:\\[^""]*?|\\\\[^""]*?)\\Engine\\Binaries\\", RegexOptions.IgnoreCase|RegexOptions.RightToLeft);
            if (m.Success) { root = m.Groups[1].Value; break; }
        }
        if (log.Success)
        {
            var path = log.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
            if (Path.IsPathRooted(path)) paths.Add(path);
            else if (root != null) paths.Add(Path.GetFullPath(Path.Combine(root, @"Engine\Source", path)));
        }
        if (root != null) paths.Add(DefaultLog(root));
        paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"UnrealBuildTool\Log.txt"));
        if (root == null)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Epic Games\Unreal Engine\Builds"))
                if (key != null) foreach (var k in key.GetValueNames())
                {
                    var dir = key.GetValue(k) as string;
                    if (!String.IsNullOrWhiteSpace(dir)) paths.Add(DefaultLog(dir));
                }
        }
        return new Build { Id=pid, Start=start, Target=target, Paths=paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() };
    }

    static string DefaultLog(string root) { return Path.Combine(root, @"Engine\Programs\UnrealBuildTool\Log.txt"); }

    internal void Parse(string line)
    {
        var m = ActionLine.Match(line);
        int n, total;
        if (m.Success && Int32.TryParse(m.Groups[1].Value, out n) && Int32.TryParse(m.Groups[2].Value, out total) && total > 0 && n <= total)
        {
            Done=n; Total=total;
            Detail=Regex.Replace(m.Groups[3].Value, @"\[(?:x64|x86|arm64|NoUba)\]\s*", "", RegexOptions.IgnoreCase).Trim();
            return;
        }
        m = ResultLine.Match(line);
        if (m.Success)
        {
            var result = m.Groups[1].Value.ToLowerInvariant();
            Status = result.StartsWith("succeeded") || result=="uptodate" ? "成功" : result.StartsWith("cancel") ? "已取消" : "失败";
            return;
        }
        if (Total != 0) return;
        m = CountLine.Match(line);
        if (m.Success && Int32.TryParse(m.Groups[1].Value, out total)) { Total=total; Detail="正在分配编译任务…"; }
        else if (line.StartsWith("Parsing headers") || line.StartsWith("Running Internal UnrealHeaderTool")) Detail="正在生成反射代码…";
        else if (line.StartsWith("Creating makefile")) Detail="正在生成构建计划…";
        else if (line.StartsWith("Target is up to date")) Detail="已是最新版本";
        else if (line.StartsWith("Building ") && line.EndsWith("...")) Target=line.Substring(9,line.Length-12);
    }

    internal void Read(bool final)
    {
        foreach (string file in Log == null ? Paths : new[]{Log})
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < Start.ToUniversalTime().AddSeconds(-1)) continue;
                using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite|FileShare.Delete))
                {
                    if (stream.Length == 0) continue;
                    if (!final && stream.Length==Offset) return;
                    if (Log == null)
                    {
                        byte[] head = new byte[65536];
                        string header = Encoding.UTF8.GetString(head,0,stream.Read(head,0,head.Length));
                        var command = Regex.Match(header, @"(?im)^Command line: (.*)$");
                        if (command.Success && Target!="Unreal Build" && command.Value.IndexOf(Target,StringComparison.OrdinalIgnoreCase)<0) continue;
                        var stamp = Regex.Match(header, @"Log started at .*?\((\d{4}-\d\d-\d\dT[\d:]+Z)\)");
                        DateTime created;
                        if (stamp.Success && DateTime.TryParse(stamp.Groups[1].Value,out created) && created < Start.AddSeconds(-1)) continue;
                        Log=file;
                    }
                    if (stream.Length < Offset) { Offset=0; pending=""; Done=Total=0; Status=null; }
                    stream.Position=Offset;
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string data = pending + reader.ReadToEnd();
                        Offset=stream.Position;
                        string[] lines=data.Split('\n');
                        pending=lines[lines.Length-1];
                        for (int i=0;i<lines.Length-1;i++) Parse(lines[i].TrimEnd('\r'));
                        if (final && pending.Length>0) { Parse(pending.TrimEnd('\r')); pending=""; }
                    }
                    return;
                }
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }
    internal void Finish(int? code)
    {
        Read(true);
        End=DateTime.Now;
        if (Status==null) Status=code==0 ? "成功" : code.HasValue ? "未成功" : "已结束";
        if (Status=="成功") Done=Total;
    }
    internal string TimeInfo
    {
        get {
            double seconds=Math.Max(0,((End==default(DateTime)?DateTime.Now:End)-Start).TotalSeconds);
            string time=String.Format("{0:00}:{1:00}",(int)seconds/60,(int)seconds%60);
            if (Status!=null) return Status+"  ·  "+time;
            if (Done<3 || seconds<5 || Done>=Total) return "已用 "+time;
            double left=seconds*(Total-Done)/Done;
            return left<60 ? "剩余 <1 分" : "剩余约 "+Math.Ceiling(left/60)+" 分";
        }
    }
}

internal sealed class Detector : IDisposable
{
    // Avoid enumerating every process's threads twice per idle tick.
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public UIntPtr Heap;
        public uint Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string File;
    }
    [DllImport("kernel32.dll")] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
    static List<int> Candidates()
    {
        var ids = new List<int>();
        using (var snapshot=CreateToolhelp32Snapshot(2,0))
        {
            var entry=new ProcessEntry { Size=(uint)Marshal.SizeOf(typeof(ProcessEntry)) };
            if (snapshot.IsInvalid || !Process32First(snapshot,ref entry)) return ids;
            do {
                if (String.Equals(entry.File,"dotnet.exe",StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(entry.File,"UnrealBuildTool.exe",StringComparison.OrdinalIgnoreCase))
                    ids.Add((int)entry.Pid);
            } while (Process32Next(snapshot,ref entry));
        }
        return ids;
    }
    readonly int session = Process.GetCurrentProcess().SessionId;
    readonly Dictionary<int,Process> seen = new Dictionary<int,Process>();
    readonly Dictionary<int,Build> active = new Dictionary<int,Build>();
    internal IEnumerable<Build> Poll()
    {
        var updates = new List<Build>();
        foreach (var pair in seen.ToArray())
        {
            bool exited;
            try { exited=pair.Value.HasExited; } catch { exited=true; }
            if (!exited) continue;
            Build b;
            if (active.TryGetValue(pair.Key,out b))
            {
                int? code=null;
                try { code=pair.Value.ExitCode; } catch {}
                b.Finish(code); updates.Add(b.Snapshot()); active.Remove(pair.Key);
            }
            pair.Value.Dispose(); seen.Remove(pair.Key);
        }
        foreach (var pid in Candidates())
        {
            if (seen.ContainsKey(pid)) continue;
            Process p=null;
            bool keep=false;
            try
            {
                p=Process.GetProcessById(pid);
                if (p.SessionId!=session) continue;
                var start=p.StartTime;
                using (var item = new ManagementObject("Win32_Process.Handle='"+p.Id+"'"))
                {
                    item.Get();
                    var b=Build.Identify(p.Id,start,item["ExecutablePath"] as string,item["CommandLine"] as string);
                    if (b!=null) { var handle=p.Handle; active.Add(p.Id,b); }
                    seen.Add(p.Id,p); keep=true;
                }
            }
            catch (Exception e) { Debug.WriteLine(e); }
            finally { if (!keep && p!=null) p.Dispose(); }
        }
        foreach (var b in active.Values) { b.Read(false); updates.Add(b.Snapshot()); }
        return updates;
    }
    public void Dispose() { foreach(var p in seen.Values) p.Dispose(); }
}
