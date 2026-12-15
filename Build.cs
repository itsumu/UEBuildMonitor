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
    internal int Id, Done, Total, Dispatched;
    int bkPid, sent;
    string bkLog;
    long bkOffset;
    static readonly Regex BkCounts = new Regex(@"UBTTool:\s*running\s*:\s*(\d+),\s*finished\s*:\s*(\d+),\s*total\s*:\s*(\d+)");
    static readonly Regex ResponseFile = new Regex(@"([^\\/\s""]+?)(?:\.obj)?\.rsp\b",RegexOptions.IgnoreCase);
    static readonly Regex BkConsole = new Regex(@"^\s*(?:\d+>\s*)?\[bk_ubt_tool\]\s*\[(\d+)/(\d+)\]\s+(.+)");
    internal DateTime Start, End;
    internal string Target, Detail, Log;
    internal Result? Status;
    internal Phase Stage;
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
        if(line.IndexOf("[bk_ubt_tool]",StringComparison.Ordinal)>=0)
        {
            var console=BkConsole.Match(line);
            int current, count;
            if(console.Success && Int32.TryParse(console.Groups[1].Value,out current)
                && Int32.TryParse(console.Groups[2].Value,out count) && current<=count && count>0)
            {
                Total=count;
                Dispatch(current,console.Groups[3].Value);
                return;
            }
        }
        var m = ActionLine.Match(line);
        int n, total;
        if (m.Success && Int32.TryParse(m.Groups[1].Value, out n) && Int32.TryParse(m.Groups[2].Value, out total) && total > 0 && n <= total)
        {
            Done=n; Total=total; Dispatched=0;
            Detail=Regex.Replace(m.Groups[3].Value, @"\[(?:x64|x86|arm64|NoUba)\]\s*", "", RegexOptions.IgnoreCase).Trim();
            return;
        }
        m = ResultLine.Match(line);
        if (m.Success)
        {
            var result = m.Groups[1].Value.ToLowerInvariant();
            Status = result.StartsWith("succeeded") || result=="uptodate" ? Result.Success : result.StartsWith("cancel") ? Result.Cancelled : Result.Failed;
            return;
        }
        if (Total != 0) return;
        m = CountLine.Match(line);
        if (m.Success && Int32.TryParse(m.Groups[1].Value, out total)) { Total=total; if(total>0) Stage=Phase.Scheduling; }
        else if (line.StartsWith("Parsing headers") || line.StartsWith("Running Internal UnrealHeaderTool")) Stage=Phase.Headers;
        else if (line.StartsWith("Creating makefile")) Stage=Phase.Planning;
        else if (line.StartsWith("Target is up to date")) Stage=Phase.UpToDate;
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
                    if (stream.Length < Offset) { Offset=0; pending=""; Done=Total=Dispatched=0; Status=null; Detail=null; Stage=Phase.Preparing; }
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
    void Dispatch(int number,string command)
    {
        if(number<Dispatched || number>Total) return;
        Dispatched=number;
        var file=ResponseFile.Match(command);
        if(file.Success) Detail=file.Groups[1].Value;
    }

    // BK prints dispatched actions to stdout, but only its own INFO log reports completions.
    internal void ParseBk(string line)
    {
        if(line.Contains("UBTTool: sent cmd:"))
        {
            Dispatch(++sent,line);
            return;
        }
        if(!line.Contains("UBTTool: running")) return;
        var counts=BkCounts.Match(line);
        int running,finished,total;
        if(!counts.Success || !Int32.TryParse(counts.Groups[1].Value,out running)
            || !Int32.TryParse(counts.Groups[2].Value,out finished)
            || !Int32.TryParse(counts.Groups[3].Value,out total)
            || total<=0 || (Total!=0 && total!=Total) || running>total-finished) return;
        Total=total;
        Done=Math.Max(Done,finished);
        sent=running+finished;
        Dispatched=Math.Max(Dispatched,Math.Min(sent,total));
    }

    internal void ReadBk(int child)
    {
        if(child==0 || Status.HasValue) return;
        try
        {
            if(child!=bkPid)
            {
                bkPid=child; bkLog=null; bkOffset=0; sent=0;
            }
            if(bkLog==null)
            {
                string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".bk_dist","logs");
                if(!Directory.Exists(dir)) return;
                bkLog=Directory.EnumerateFiles(dir,"bk-ubt-tool*.log.INFO.*."+child)
                    .Where(f=>f.EndsWith("."+child,StringComparison.Ordinal) && File.GetCreationTime(f)>=Start.AddSeconds(-2))
                    .OrderByDescending(File.GetCreationTimeUtc).FirstOrDefault();
                if(bkLog==null) return;
            }
            using(var stream=File.Open(bkLog,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                // Open handles may have fresh data even when the directory still reports zero bytes.
                long length=stream.Length;
                if(length==bkOffset) return;
                if(length<bkOffset) { bkOffset=0; sent=0; }
                // Recent summaries contain absolute counters, so late attachment only needs the tail.
                long start=Math.Max(bkOffset,length-524288);
                stream.Position=start;
                byte[] bytes=new byte[(int)(length-start)];
                int size=stream.Read(bytes,0,bytes.Length);
                int begin=0;
                for(int i=0;i<size;i++)
                {
                    if(bytes[i]!=10) continue;
                    if(begin!=0 || start==bkOffset) ParseBk(Encoding.UTF8.GetString(bytes,begin,i-begin));
                    begin=i+1;
                }
                bkOffset=start+begin;
            }
        }
        catch(IOException) { bkLog=null; }
        catch(UnauthorizedAccessException) {}
    }

    internal void Finish(int? code)
    {
        Read(true);
        End=DateTime.Now;
        if (Status==null) Status=code==0 ? Result.Success : code.HasValue ? Result.Unsuccessful : Result.Ended;
        if (Status==Result.Success) Done=Total;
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
    static List<int> Candidates(Dictionary<int,int> children)
    {
        var ids = new List<int>();
        using (var snapshot=CreateToolhelp32Snapshot(2,0))
        {
            var entry=new ProcessEntry { Size=(uint)Marshal.SizeOf(typeof(ProcessEntry)) };
            if (snapshot.IsInvalid || !Process32First(snapshot,ref entry)) return ids;
            do {
                if(String.Equals(entry.File,"bk-ubt-tool.exe",StringComparison.OrdinalIgnoreCase))
                    children[(int)entry.Parent]=(int)entry.Pid;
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
        var children=new Dictionary<int,int>();
        var pending=Candidates(children).Where(id=>!seen.ContainsKey(id)).ToArray();
        if(pending.Length>0)
        {
            string query="SELECT ProcessId,ExecutablePath,CommandLine FROM Win32_Process WHERE SessionId="+session+
                " AND ("+String.Join(" OR ",pending.Select(id=>"ProcessId="+id))+")";
            try
            {
                using(var search=new ManagementObjectSearcher(query))
                using(var results=search.Get())
                foreach(ManagementObject item in results)
                using(item)
                {
                    Process p=null;
                    bool keep=false;
                    try
                    {
                        p=Process.GetProcessById(Convert.ToInt32(item["ProcessId"]));
                        var b=Build.Identify(p.Id,p.StartTime,item["ExecutablePath"] as string,item["CommandLine"] as string);
                        if(b!=null) { var handle=p.Handle; active.Add(p.Id,b); }
                        seen.Add(p.Id,p); keep=true;
                    }
                    catch(Exception e) { Debug.WriteLine(e); }
                    finally { if(!keep && p!=null) p.Dispose(); }
                }
            }
            catch(ManagementException e) { Debug.WriteLine(e); }
        }
        foreach (var b in active.Values)
        {
            b.Read(false);
            int child;
            if(children.TryGetValue(b.Id,out child)) b.ReadBk(child);
            updates.Add(b.Snapshot());
        }
        return updates;
    }
    public void Dispose() { foreach(var p in seen.Values) p.Dispose(); }
}
